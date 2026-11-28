import AppKit
import SwiftUI

// Calibration: a port of windows/src/Calibration.cs.
//  Step 1 (normal scrolling) is a timed two-part session per direction: precise clicks, then the fastest
//         speed that should still not be boosted (RunInfo.splitMs marks where part two starts).
//  Step 2 (fast continuous) is a timed session per direction: one RunInfo holding every click of the session.
//  Step 3 (flick) is counted: one RunInfo per try.

/// Turns measured gestures into suggested settings, and describes them.
enum Calibration {
    struct Suggestion {
        var accelStart = 0.0, accelFull = 0.0, glideStart = 0.0
        var glideMinClicks = 0, glideMaxMs = 0
        var glideFastSpeed = 0.0
        var notes: [String] = []
    }

    struct Summary {
        var count = 0
        var speedLow = 0.0, speedTypical = 0.0, speedHigh = 0.0, peak = 0.0, clicks = 0.0, durationMs = 0.0
    }

    /// Gaps longer than this restart the speed estimate. 250 ms matches the engine (fast scrolling);
    /// slow scrolling uses 1.5 s, since its clicks are often 200-300 ms apart.
    static let fastResetMs = 250.0
    static let slowResetMs = 1500.0

    /// Math.Round in C# rounds halves to even; keep that, so the suggestions match the Windows version.
    static func cround(_ v: Double) -> Double { v.rounded(.toNearestOrEven) }

    static func pct(_ v: [Double], _ p: Double) -> Double {
        if v.isEmpty { return 0 }
        let s = v.sorted()
        let idx = p * Double(s.count - 1)
        let lo = Int(idx.rounded(.down)), hi = Int(idx.rounded(.up))
        return s[lo] + (s[hi] - s[lo]) * (idx - Double(lo))
    }

    static func ofDir(_ runs: [RunInfo], _ dir: Int) -> [RunInfo] {
        runs.filter { $0.dir.signum() == dir }
    }

    /// Turning speed (clicks/s) after each click, smoothed exactly like the engine's speed estimate:
    /// this is the speed the boost and the glide react to.
    static func speedSeries(_ t: [Double], _ resetMs: Double = fastResetMs) -> [Double] {
        var v: [Double] = []
        if t.count < 2 { return v }
        var sp = 0.0
        for i in 1..<t.count {
            let gap = t[i] - t[i - 1]
            if gap > resetMs {   // a pause restarts the estimate, as in the engine
                sp = 0
                continue
            }
            let inst = 1000 / max(gap, 2)
            sp = sp <= 0 ? inst : sp * 0.6 + inst * 0.4
            v.append(sp)
        }
        return v
    }

    static func sessionSeries(_ sessions: [RunInfo], _ resetMs: Double = fastResetMs) -> [Double] {
        var all: [Double] = []
        for s in sessions { all += speedSeries(s.times, resetMs) }
        return all
    }

    /// One part of a two-part session: part one (precise clicks) or part two (fastest normal speed).
    /// A one-part session counts as both.
    static func part(_ r: RunInfo, _ second: Bool) -> [Double] {
        if r.times.isEmpty || r.splitMs <= 0 { return r.times }
        let cut = r.times[0] + r.splitMs
        return r.times.filter { ($0 >= cut) == second }
    }

    /// Speeds during one part of the normal-scrolling sessions (precise clicks are far apart, so a long reset gap).
    static func partSeries(_ sessions: [RunInfo], _ second: Bool) -> [Double] {
        var all: [Double] = []
        for s in sessions { all += speedSeries(part(s, second), slowResetMs) }
        return all
    }

    static func summarizePart(_ sessions: [RunInfo], _ second: Bool) -> Summary {
        var s = Summary()
        s.count = sessions.count
        let v = partSeries(sessions, second)
        if v.isEmpty { return s }
        s.speedLow = pct(v, 0.1)
        s.speedTypical = pct(v, 0.5)
        s.speedHigh = pct(v, 0.9)
        s.peak = pct(v, 1.0)
        var clicks = 0.0, dur = 0.0
        for r in sessions {
            let t = part(r, second)
            clicks += Double(t.count)
            if t.count > 1 { dur += t[t.count - 1] - t[0] }
        }
        s.clicks = clicks / Double(sessions.count)
        s.durationMs = dur / Double(sessions.count)
        return s
    }

    /// Builds one gesture record from click times.
    static func fromTimes(_ t: [Double], _ dir: Int, _ knob: Bool) -> RunInfo {
        var r = RunInfo()
        r.knob = knob
        r.dir = dir
        r.clicks = t.count
        r.times = t
        r.durationMs = t.count > 1 ? t[t.count - 1] - t[0] : 0
        r.avgSpeed = t.count > 1 && r.durationMs > 0 ? Double(t.count - 1) * 1000 / r.durationMs : 0
        var peak = r.avgSpeed
        for i in stride(from: 3, to: t.count, by: 1) {
            let span = t[i] - t[i - 3]
            if span > 0 { peak = max(peak, 3000 / max(span, 1)) }
        }
        r.peakSpeed = peak
        let s = speedSeries(t)
        r.releaseSpeed = s.last ?? 0
        r.glideSpeed = s.max() ?? 0
        return r
    }

    /// Splits a session into the bursts the engine would see (pauses longer than gapMs end a burst).
    static func splitBursts(_ session: RunInfo, _ gapMs: Double) -> [RunInfo] {
        var out: [RunInfo] = []
        let t = session.times
        if t.isEmpty { return out }
        var start = 0
        for i in 1...t.count {
            if i == t.count || t[i] - t[i - 1] > gapMs {
                out.append(fromTimes(Array(t[start..<i]), session.dir, session.knob))
                start = i
            }
        }
        return out
    }

    static func summarize(_ runs: [RunInfo]) -> Summary {
        var s = Summary()
        s.count = runs.count
        if runs.isEmpty { return s }
        let sp = runs.map { $0.avgSpeed }
        s.speedLow = pct(sp, 0.1)
        s.speedTypical = pct(sp, 0.5)
        s.speedHigh = pct(sp, 0.9)
        s.peak = pct(runs.map { $0.peakSpeed }, 0.9)
        s.clicks = pct(runs.map { Double($0.clicks) }, 0.5)
        s.durationMs = pct(runs.map { $0.durationMs }, 0.5)
        return s
    }

    /// For a timed session: the speeds you were at while scrolling (median, 10th-90th percentile), the peak,
    /// the total clicks and the session length.
    static func summarizeSession(_ sessions: [RunInfo], slow: Bool = false) -> Summary {
        var s = Summary()
        s.count = sessions.count
        let v = sessionSeries(sessions, slow ? slowResetMs : fastResetMs)
        if v.isEmpty { return s }
        s.speedLow = pct(v, 0.1)
        s.speedTypical = pct(v, 0.5)
        s.speedHigh = pct(v, 0.9)
        s.peak = pct(sessions.map { $0.peakSpeed }, 0.9)
        var clicks = 0.0, dur = 0.0
        for r in sessions {
            clicks += Double(r.clicks)
            dur += r.durationMs
        }
        s.clicks = clicks / Double(sessions.count)
        s.durationMs = dur / Double(sessions.count)
        return s
    }

    static func suggest(_ slow: [RunInfo], _ cont: [RunInfo], _ flick: [RunInfo], _ current: Profile, knob: Bool) -> Suggestion {
        var g = Suggestion()

        // Boost starts just above the fastest speed you still want plain, unboosted scrolling (90th percentile
        // of part two of step 1, plus 10%), and well above your precise clicks (part one), so those always
        // move exactly one step per click.
        let precise = partSeries(slow, false)
        let normal = partSeries(slow, true)
        let preciseTop = precise.isEmpty ? 0 : pct(precise, 0.9)
        let normalTop = normal.isEmpty ? 0 : pct(normal, 0.9)
        g.accelStart = normalTop > 0 ? cround(normalTop * 1.1) : current.accelStart
        g.accelStart = max(max(2, g.accelStart), (preciseTop * 1.3).rounded(.up))

        // Full boost at the speeds you actually reach while scrolling fast (75th percentile of the
        // speed you were at), so the fast parts of continuous scrolling get the full boost.
        let contSpeeds = sessionSeries(cont)
        let contPeak = contSpeeds.isEmpty ? 0 : pct(contSpeeds, 0.95)
        let full = contSpeeds.isEmpty ? current.accelFull : pct(contSpeeds, 0.75)
        g.accelFull = cround(max(g.accelStart + 10, full))

        if !flick.isEmpty {
            let flickLow = pct(flick.map { $0.glideSpeed }, 0.1)     // your lighter flicks (top speed)
            let flickLong = pct(flick.map { $0.durationMs }, 0.9)    // your longer flicks

            // Flick needed. If your flicks are clearly faster than your fast continuous scrolling (typical
            // for a free-spinning mouse wheel), the bar sits halfway between the two. If they are not (typical
            // for a knob with detents, which can't spin faster in a flick), speed can't tell them apart; the
            // length rule below does, so the bar just sits a little under your lighter flicks.
            if contPeak > 0 && flickLow > contPeak * 1.1 {
                g.glideStart = cround((contPeak + flickLow) / 2)
            } else {
                g.glideStart = (flickLow * 0.82).rounded(.down)
            }
            // Normal scrolling never glides: the bar stays above your fastest normal speed (but never above
            // your lighter flicks, which must still glide).
            if normalTop > 0 {
                g.glideStart = max(g.glideStart, min((normalTop * 1.2).rounded(.up), flickLow.rounded(.down)))
            }
            g.glideStart = max(3, g.glideStart)
            g.glideMinClicks = max(2, Int(pct(flick.map { Double($0.clicks) }, 0.1).rounded(.down)) - 1)

            // Max flick length: about twice your longer flicks (at least 40 ms more, at most 0.4 s).
            let cut = min(max(flickLong * 2, flickLong + 40), 400)
            g.glideMaxMs = Int(cround(max(30, cut) / 10) * 10)

            // Check against your real fast scrolling: split each session into the bursts the engine would see
            // and make sure none of them would glide. If some would, tighten the length or the speed rule,
            // whichever still leaves room for your flicks.
            var bursts: [RunInfo] = []
            for s in cont { bursts += splitBursts(s, fastResetMs) }
            for s in slow { bursts += splitBursts(fromTimes(part(s, true), s.dir, s.knob), fastResetMs) }
            var gliding = glidingBursts(bursts, g, current)
            if !gliding.isEmpty {
                var shortest = Double.greatestFiniteMagnitude
                var fastest = 0.0
                for b in gliding {
                    shortest = min(shortest, b.durationMs)
                    fastest = max(fastest, b.glideSpeed)
                }
                if shortest - 10 >= flickLong + 10 {
                    g.glideMaxMs = Int(((shortest - 10) / 10).rounded(.down) * 10)
                } else if fastest + 1 <= flickLow {
                    g.glideStart = (fastest + 1).rounded(.up)
                }
                gliding = glidingBursts(bursts, g, current)
                if !gliding.isEmpty {
                    g.notes.append(L.f("{0} of {1} bursts of your fast scrolling would still glide: they were as short and as fast as your flicks. Keep going without lifting your finger when you scroll continuously, or flick harder.",
                                       String(gliding.count), String(bursts.count)))
                }
            }

            // Faster flick, longer glide: your hardest flicks (90th percentile) get the longest glide.
            let fast = pct(flick.map { $0.glideSpeed }, 0.9)
            g.glideFastSpeed = cround(max(g.glideStart + 5, fast))
        } else {
            g.glideStart = current.glideStart
            g.glideMinClicks = current.glideMinClicks
            g.glideMaxMs = current.glideMaxMs
            g.glideFastSpeed = current.glideFastSpeed
        }

        // Notes when up and down differ a lot.
        let names = [L.t("Normal scrolling"), L.t("Fast continuous scrolling"), L.t(knob ? "Quick spin" : "Quick flick")]
        for i in 0..<3 {
            var su = 0.0, sd = 0.0
            if i <= 1 {
                // timed sessions (normal: its fastest-normal part; continuous): compare the speeds during each
                let u = i == 0 ? partSeries(ofDir(slow, 1), true) : sessionSeries(ofDir(cont, 1))
                let d = i == 0 ? partSeries(ofDir(slow, -1), true) : sessionSeries(ofDir(cont, -1))
                if u.count < 5 || d.count < 5 { continue }
                su = pct(u, 0.5)
                sd = pct(d, 0.5)
            } else {
                let u = ofDir(flick, 1), d = ofDir(flick, -1)
                if u.count < 3 || d.count < 3 { continue }
                su = pct(u.map { $0.avgSpeed }, 0.5)
                sd = pct(d.map { $0.avgSpeed }, 0.5)
            }
            if sd <= 0 || su <= 0 { continue }
            if su < sd * 0.75 {
                g.notes.append(L.f("{0}: up is {1}% slower than down.", names[i], fmt((1 - su / sd) * 100, 0)))
            } else if sd < su * 0.75 {
                g.notes.append(L.f("{0}: up is {1}% faster than down.", names[i], fmt((su / sd - 1) * 100, 0)))
            }
        }
        return g
    }

    /// Bursts that would glide with the suggested glide rule.
    static func glidingBursts(_ bursts: [RunInfo], _ g: Suggestion, _ current: Profile) -> [RunInfo] {
        var p = current
        p.glideEnabled = true
        p.glideStart = g.glideStart
        p.glideMinClicks = g.glideMinClicks
        p.glideMaxMs = g.glideMaxMs
        return bursts.filter { wouldGlide($0, p).glides }
    }

    /// Would this gesture glide with these settings? (Same rule as the engine.)
    static func wouldGlide(_ r: RunInfo, _ p: Profile) -> (glides: Bool, why: String) {
        if !p.glideEnabled { return (glides: false, why: L.t("glide is off")) }
        if r.durationMs > Double(p.glideMaxMs) { return (glides: false, why: L.f("too long ({0})", dur(r.durationMs))) }
        if r.glideSpeed < p.glideStart { return (glides: false, why: L.f("too slow (needs {0})", fmt(p.glideStart, 0))) }
        if r.clicks < p.glideMinClicks { return (glides: false, why: L.f("too few clicks (needs {0})", String(p.glideMinClicks))) }
        return (glides: true, why: "")
    }

    /// A one-line verdict for one try (or one timed session) of a calibration step, under the given settings.
    static func verdict(_ stage: Int, _ r: RunInfo, _ p: Profile) -> (text: String, good: Bool) {
        if stage == 0 {
            // Precise clicks and your fastest normal speed should both stay unboosted, and never glide.
            var bursts = 0, gliding = 0
            for b in splitBursts(r, 250) {
                bursts += 1
                if wouldGlide(b, p).glides { gliding += 1 }
            }
            let normalHigh = pct(speedSeries(part(r, true), slowResetMs), 0.9)
            let preciseHigh = pct(speedSeries(part(r, false), slowResetMs), 0.9)
            let top = max(normalHigh, preciseHigh)
            let boost = p.boost(top)
            let good = gliding == 0 && boost < 1.05
            if gliding > 0 { return (text: L.f("✗ {0} of {1} bursts would glide", String(gliding), String(bursts)), good: good) }
            if boost < 1.05 { return (text: L.f("✓ no boost up to {0} clicks/s", fmt(top, 0)), good: good) }
            return (text: L.f("boost ×{0} at your fastest normal speed (starts too early)", fmt(boost, 1)), good: good)
        }
        if stage == 1 {
            // Continuous scrolling should be boosted but never glide. Check every burst the engine would see.
            var bursts = 0, gliding = 0
            for b in splitBursts(r, 250) {
                bursts += 1
                if wouldGlide(b, p).glides { gliding += 1 }
            }
            let v = speedSeries(r.times)
            let typical = pct(v, 0.5), high = pct(v, 0.9)
            if gliding > 0 { return (text: L.f("✗ {0} of {1} bursts would glide", String(gliding), String(bursts)), good: false) }
            return (text: L.f("✓ boost ×{0} typical, ×{1} fast, no glide", fmt(p.boost(typical), 1), fmt(p.boost(high), 1)), good: true)
        }
        let w = wouldGlide(r, p)
        if w.glides { return (text: L.f("✓ glides {0} s", fmt(p.glideTime(r.glideSpeed) / 1000, 1)), good: true) }
        return (text: L.t("✗ no glide: ") + w.why, good: false)
    }

    static func dur(_ ms: Double) -> String {
        ms < 1000 ? L.f("{0} ms", fmt(ms, 0)) : L.f("{0} s", fmt(ms / 1000, 1))
    }

    /// The calibrated values written into a profile (the glide ones only when the flick step was done).
    static func apply(_ g: Suggestion, to p: inout Profile, glide: Bool) {
        p.accelStart = g.accelStart
        p.accelFull = g.accelFull
        if glide {
            p.glideStart = g.glideStart
            p.glideMinClicks = g.glideMinClicks
            p.glideMaxMs = g.glideMaxMs
            p.glideFastSpeed = g.glideFastSpeed
        }
        p.sanitize()
    }
}

// MARK: - live chart

enum CalibColors {
    static let down = Color(red: 40.0 / 255, green: 90.0 / 255, blue: 230.0 / 255)
    static let up = Color(red: 150.0 / 255, green: 60.0 / 255, blue: 200.0 / 255)
    static let boostStart = Color(red: 230.0 / 255, green: 140.0 / 255, blue: 20.0 / 255)
    static let fullBoost = Color(red: 200.0 / 255, green: 60.0 / 255, blue: 60.0 / 255)
    static let glide = Color(red: 30.0 / 255, green: 150.0 / 255, blue: 80.0 / 255)
    static func of(_ dir: Int) -> Color { dir > 0 ? up : down }
}

/// Turning speed over time for one calibration step: earlier tries faint (down blue, up purple), the current
/// one bold, and dashed lines where the boost starts, reaches full, and where a glide begins.
struct CalibSpeedChart: View {
    let done: [[Double]]
    let doneDir: [Int]
    let live: [Double]?
    let liveDir: Int
    let minSpanMs: Double
    let resetMs: Double
    let splitMs: Double            // step 1: where part two (fastest normal) starts; 0 = none
    let profile: Profile?

    var body: some View {
        Canvas { context, size in
            render(&context, size)
        }
    }

    /// Speed after each click (as the engine sees it) against time since the first click.
    static func series(_ times: [Double]?, _ resetMs: Double) -> [CGPoint] {
        guard let t = times, t.count >= 2 else { return [] }
        var pts: [CGPoint] = []
        var sp = 0.0
        for i in 1..<t.count {
            let gap = t[i] - t[i - 1]
            if gap > resetMs {
                sp = 0
                pts.append(CGPoint(x: t[i] - t[0], y: 0))
                continue
            }
            let inst = 1000 / max(gap, 2)
            sp = sp <= 0 ? inst : sp * 0.6 + inst * 0.4
            pts.append(CGPoint(x: t[i] - t[0], y: sp))
        }
        return pts
    }

    /// Axis tops whose quarters are round numbers (5, 10, 15, 20, 25, 30, 40, 50, 60, 80, 100, ...).
    static func nice(_ v: Double) -> Double {
        for s in [20.0, 40, 60, 80, 100, 120, 160, 200, 240, 320, 400, 600, 800] where v <= s { return s }
        return (v / 400).rounded(.up) * 400
    }

    private func render(_ g: inout GraphicsContext, _ size: CGSize) {
        let doneSeries = done.map { Self.series($0, resetMs) }
        let liveSeries = Self.series(live, resetMs)

        var maxT = minSpanMs
        var maxV = 10.0
        for s in doneSeries {
            for p in s {
                maxT = max(maxT, Double(p.x))
                maxV = max(maxV, Double(p.y))
            }
        }
        for p in liveSeries {
            maxT = max(maxT, Double(p.x))
            maxV = max(maxV, Double(p.y))
        }
        if let pr = profile { maxV = max(maxV, max(pr.accelFull, pr.glideStart) * 1.05) }
        let vMax = Self.nice(maxV * 1.08)
        let tMax = max(250, (maxT * 1.02 / 250).rounded(.up) * 250)

        let left: CGFloat = 34, right: CGFloat = 80, top: CGFloat = 4, bottom: CGFloat = 18
        let plot = CGRect(x: left, y: top, width: max(20, size.width - left - right), height: max(20, size.height - top - bottom))
        let X: (Double) -> CGFloat = { v in plot.minX + CGFloat(v / tMax) * plot.width }
        let Y: (Double) -> CGFloat = { v in plot.maxY - CGFloat(min(v, vMax) / vMax) * plot.height }

        let gridColor = Color.primary.opacity(0.12)
        let labelColor = Color.secondary

        // Speed grid and labels.
        let stepV = vMax / 4
        for i in 0...4 {
            let v = stepV * Double(i)
            var path = Path()
            path.move(to: CGPoint(x: plot.minX, y: Y(v)))
            path.addLine(to: CGPoint(x: plot.maxX, y: Y(v)))
            g.stroke(path, with: .color(gridColor), lineWidth: 1)
            g.draw(Text(fmt(v, 0)).font(.caption2).foregroundColor(labelColor),
                   at: CGPoint(x: plot.minX - 4, y: Y(v)), anchor: .trailing)
        }

        // Time grid: as many labels as fit.
        let maxLabels = max(2.0, Double(plot.width) / 46)
        var stepT = 250.0
        for s in [250.0, 500, 1000, 2000, 5000, 10000] {
            stepT = s
            if tMax / s <= maxLabels { break }
        }
        var t = 0.0
        while t <= tMax + 1 {
            var path = Path()
            path.move(to: CGPoint(x: X(t), y: plot.minY))
            path.addLine(to: CGPoint(x: X(t), y: plot.maxY))
            g.stroke(path, with: .color(gridColor), lineWidth: 1)
            let label = (stepT < 1000 ? fmt(t / 1000, 2) : fmt(t / 1000, 0)) + "s"
            g.draw(Text(label).font(.caption2).foregroundColor(labelColor),
                   at: CGPoint(x: X(t), y: plot.maxY + 2), anchor: .top)
            t += stepT
        }

        // Legend.
        let legend = Text(L.t("clicks/s") + "   ").foregroundColor(labelColor)
            + Text(L.t("↓ down") + "  ").foregroundColor(CalibColors.down)
            + Text(L.t("↑ up")).foregroundColor(CalibColors.up)
        g.draw(legend.font(.caption), at: CGPoint(x: plot.minX + 4, y: plot.minY + 3), anchor: .topLeading)

        // Where the boost starts, where it is full, and what a glide needs.
        if let pr = profile {
            refLine(&g, plot, Y(pr.accelStart), CalibColors.boostStart, L.t("boost starts"))
            refLine(&g, plot, Y(pr.accelFull), CalibColors.fullBoost, L.t("full boost"))
            if pr.glideEnabled { refLine(&g, plot, Y(pr.glideStart), CalibColors.glide, L.t("glide needs")) }
        }

        // Step 1: where part two starts.
        if splitMs > 0 && splitMs < tMax {
            let sx = X(splitMs)
            let y0 = plot.minY + 20
            var path = Path()
            path.move(to: CGPoint(x: sx, y: y0))
            path.addLine(to: CGPoint(x: sx, y: plot.maxY))
            g.stroke(path, with: .color(Color.primary.opacity(0.55)), style: StrokeStyle(lineWidth: 1.2, dash: [2, 3]))
            g.draw(Text(L.t("← precise")).font(.caption2).foregroundColor(labelColor),
                   at: CGPoint(x: sx - 3, y: y0), anchor: .topTrailing)
            g.draw(Text(L.t("fastest normal →")).font(.caption2).foregroundColor(labelColor),
                   at: CGPoint(x: sx + 3, y: y0), anchor: .topLeading)
        }

        // Earlier tries, faint.
        for (i, s) in doneSeries.enumerated() {
            let dir = i < doneDir.count ? doneDir[i] : -1
            drawSeries(&g, s, CalibColors.of(dir).opacity(0.3), 1.5, X, Y)
        }

        // The gesture in progress, bold, with its numbers.
        if let last = liveSeries.last {
            let lc = CalibColors.of(liveDir)
            drawSeries(&g, liveSeries, lc, 2.2, X, Y)
            let cx = X(Double(last.x)), cy = Y(Double(last.y))
            g.fill(Path(ellipseIn: CGRect(x: cx - 4, y: cy - 4, width: 8, height: 8)), with: .color(lc))
            var peak = 0.0
            for p in liveSeries { peak = max(peak, Double(p.y)) }
            let clicks = live?.count ?? 0
            let text = (liveDir > 0 ? "↑ " : "↓ ")
                + L.f("now {0} · peak {1} clicks/s · {2} clicks", fmt(Double(last.y), 0), fmt(peak, 0), String(clicks))
            g.draw(Text(text).font(.caption.bold()).foregroundColor(lc),
                   at: CGPoint(x: plot.maxX - 4, y: plot.minY + 3), anchor: .topTrailing)
        }

        g.stroke(Path(plot), with: .color(Color.primary.opacity(0.3)), lineWidth: 1)
    }

    private func drawSeries(_ g: inout GraphicsContext, _ s: [CGPoint], _ color: Color, _ width: CGFloat,
                            _ X: (Double) -> CGFloat, _ Y: (Double) -> CGFloat) {
        guard let first = s.first else { return }
        if s.count == 1 {
            let r = CGRect(x: X(Double(first.x)) - 2, y: Y(Double(first.y)) - 2, width: 4, height: 4)
            g.stroke(Path(ellipseIn: r), with: .color(color), lineWidth: width)
            return
        }
        var path = Path()
        path.move(to: CGPoint(x: X(Double(first.x)), y: Y(Double(first.y))))
        for p in s.dropFirst() { path.addLine(to: CGPoint(x: X(Double(p.x)), y: Y(Double(p.y)))) }
        g.stroke(path, with: .color(color), style: StrokeStyle(lineWidth: width, lineJoin: .round))
    }

    private func refLine(_ g: inout GraphicsContext, _ plot: CGRect, _ y: CGFloat, _ color: Color, _ label: String) {
        if y < plot.minY || y > plot.maxY { return }
        var path = Path()
        path.move(to: CGPoint(x: plot.minX, y: y))
        path.addLine(to: CGPoint(x: plot.maxX, y: y))
        g.stroke(path, with: .color(color.opacity(0.75)), style: StrokeStyle(lineWidth: 1.2, dash: [5, 3]))
        g.draw(Text(label).font(.caption2).foregroundColor(color), at: CGPoint(x: plot.maxX + 4, y: y), anchor: .leading)
    }
}

// MARK: - session state

/// Everything the calibration window measures and shows. Lives on the main thread; polls the engine every 50 ms.
final class CalibrationSession: ObservableObject {
    static let reps = 10
    static let stageMinClicks = [2, 0, 2]
    static let stageSpan: [Double] = [3000, 5000, 600]
    static let lengths = [3, 5, 10]

    struct TryRow: Identifiable {
        let id: Int
        let up: Bool
        let clicks: Int
        let average: Double
        let peak: Double
        let durationMs: Double
        let verdict: String
        let good: Bool
    }

    struct HowRow: Identifiable {
        let id: Int
        let title: String
        let skipped: Bool
        let typical: String
        let range: String
        let peak: String
        let clicks: String
        let time: String
    }

    struct SuggestRow: Identifiable {
        let id: Int
        let name: String
        let tip: String
        let now: String
        let suggested: String
    }

    let model: AppModel
    @Published private(set) var knob: Bool
    @Published private(set) var stage = 0
    @Published private(set) var seconds = 5
    @Published private(set) var runs: [[RunInfo]] = [[], [], []]
    @Published private(set) var hint = ""
    @Published private(set) var live: [Double]? = nil
    @Published private(set) var liveDir = -1
    @Published private(set) var clock = nowMs()
    // Timed steps: start time and collected click times per direction (index 0 = up, 1 = down).
    @Published private(set) var sessStart: [Double] = [Double.nan, Double.nan]
    @Published private(set) var trySuggested = true
    @Published private(set) var appliedDone = false
    @Published private(set) var suggestion: Calibration.Suggestion? = nil
    private var suggested: AppSettings?
    private var sessTimes: [[Double]] = [[], []]
    private var timer: Timer?
    private var active = false

    init(model: AppModel, knob: Bool) {
        self.model = model
        self.knob = knob
    }

    deinit {
        timer?.invalidate()
        if active {
            model.engine.calibrating = false
            model.preview(nil)
        }
    }

    /// The settings in use for this device (what the tries are checked against).
    var current: Profile { model.applied.profile(knob) }

    // MARK: start and stop

    func start() {
        guard !active else { return }
        active = true
        model.engine.calibrating = stage < 3
        _ = model.engine.takeRuns()   // drop anything from before
        let t = Timer(timeInterval: 0.05, repeats: true) { [weak self] _ in self?.poll() }
        RunLoop.main.add(t, forMode: .common)
        timer = t
        if stage >= 3 { updatePreview() }
    }

    /// Closing without Apply puts your settings back.
    func stop() {
        guard active else { return }
        active = false
        timer?.invalidate()
        timer = nil
        model.engine.calibrating = false
        model.preview(nil)
    }

    // MARK: helpers

    static func timed(_ st: Int) -> Bool { st == 0 || st == 1 }
    static func idx(_ dir: Int) -> Int { dir > 0 ? 0 : 1 }

    /// Step 1 has two parts per direction (precise, then fastest normal), each `seconds` long.
    func sessionSec(_ st: Int) -> Int { st == 0 ? 2 * seconds : seconds }

    func countOf(_ st: Int, _ dir: Int) -> Int {
        st >= 0 && st < runs.count ? Calibration.ofDir(runs[st], dir).count : 0
    }

    func sessionDone(_ dir: Int) -> Bool { countOf(stage, dir) > 0 }

    func stageTitle(_ i: Int) -> String {
        i == 0 ? L.t("Normal scrolling") : (i == 1 ? L.t("Fast continuous scrolling") : L.t(knob ? "Quick spin" : "Quick flick"))
    }

    func elapsed(_ dir: Int) -> Double {
        let len = Double(sessionSec(stage))
        if sessionDone(dir) { return len }
        let st = sessStart[Self.idx(dir)]
        return st.isNaN ? 0 : min(len, (clock - st) / 1000)
    }

    var stepDone: Bool {
        guard stage < 3 else { return false }
        if Self.timed(stage) { return sessionDone(1) && sessionDone(-1) }
        return countOf(stage, 1) >= Self.reps && countOf(stage, -1) >= Self.reps
    }

    var lengthEditable: Bool { sessStart[0].isNaN && sessStart[1].isNaN && runs[stage].isEmpty }

    var progress: Double {
        guard stage < 3 else { return 1 }
        if Self.timed(stage) {
            let total = 2 * Double(sessionSec(stage))
            return min(1, (elapsed(1) + elapsed(-1)) / total)
        }
        let n = min(countOf(stage, 1), Self.reps) + min(countOf(stage, -1), Self.reps)
        return Double(n) / Double(2 * Self.reps)
    }

    var counterText: String {
        if Self.timed(stage) {
            return L.f("↓ {0}/{2} s   ↑ {1}/{2} s", fmt(elapsed(-1), 1), fmt(elapsed(1), 1), String(sessionSec(stage)))
        }
        let up = min(countOf(stage, 1), Self.reps), down = min(countOf(stage, -1), Self.reps)
        return "↑ \(up)/\(Self.reps)   ↓ \(down)/\(Self.reps)"
    }

    /// Step 1: which part to do now, for the direction in progress.
    var phase: (text: String, second: Bool)? {
        guard stage == 0, !stepDone else { return nil }
        var dir = 0
        for d in [-1, 1] where !sessStart[Self.idx(d)].isNaN && !sessionDone(d) { dir = d }
        let second = dir != 0 && elapsed(dir) >= Double(seconds)
        let text: String
        if dir == 0 {
            text = L.t("First: precise, one click at a time")
        } else if second {
            text = L.t("Now: as fast as you still want it unboosted")
        } else {
            text = L.t("Now: precise, one click at a time")
        }
        return (text: text, second: second)
    }

    var stepLine: String {
        stage >= 3 ? L.t("Results") : L.f("Step {0} of 3 — {1}", String(stage + 1), stageTitle(stage))
    }

    var instruction: String {
        switch stage {
        case 0:
            return L.f(knob ? "Turn down, then up: {0} s precise, then {0} s as fast as you want it unboosted."
                            : "Scroll down, then up: {0} s precise, then {0} s as fast as you want it unboosted.", String(seconds))
        case 1:
            return L.f(knob ? "Spin the knob fast without stopping: {0} s down, then {0} s up."
                            : "Scroll fast without stopping: {0} s down, then {0} s up.", String(seconds))
        case 2:
            return L.t(knob ? "Give the knob a quick spin and let go: 10 times up, 10 times down."
                            : "Flick the wheel quickly and let go: 10 times up, 10 times down.")
        default:
            return L.t("Try the suggested settings on the right, then apply them.")
        }
    }

    var instructionTip: String {
        switch stage {
        case 0:
            return L.f(knob ? "Turn the knob down in two parts of {0} seconds: first precisely, one click at a time, as when you line up a line; then, when the prompt changes, as fast as you still want plain scrolling without a boost. Then the same up. The timer starts with your first click."
                            : "Scroll down in two parts of {0} seconds: first precisely, one click at a time, as when you line up a line; then, when the prompt changes, as fast as you still want plain scrolling without a boost. Then the same up. The timer starts with your first click.", String(seconds))
        case 1:
            return L.f(knob ? "Spin the knob fast and keep going without stopping, as when you move through a long page: {0} seconds down, then {0} seconds up. The timer starts with your first click."
                            : "Scroll fast and keep going without stopping, as when you move through a long page: {0} seconds down, then {0} seconds up. The timer starts with your first click.", String(seconds))
        case 2:
            return L.t(knob ? "Give the knob one short, quick spin — the kind you want to glide — then let go and pause. Do this 10 times up and 10 times down."
                            : "Give the wheel one short, quick flick — the kind you want to glide — then let go and pause. Do this 10 times up and 10 times down.")
        default:
            return L.t(knob ? "Here is how you use the knob, and the settings that fit it. Try them on the right before you apply them."
                            : "Here is how you use the mouse wheel, and the settings that fit it. Try them on the right before you apply them.")
        }
    }

    func dirSummary(_ dir: Int) -> String {
        guard stage < 3 else { return "" }
        let l = Calibration.ofDir(runs[stage], dir)
        if l.isEmpty { return "" }
        let label = L.t(dir > 0 ? "↑ Up:" : "↓ Down:")
        if stage == 0 {
            let a = Calibration.summarizePart(l, false), b = Calibration.summarizePart(l, true)
            return L.f("{0} precise {1} clicks/s; fastest normal {2} clicks/s (up to {3}), {4} clicks",
                       label, fmt(a.speedTypical, 1), fmt(b.speedTypical, 0), fmt(b.speedHigh, 0), fmt(a.clicks + b.clicks, 0))
        }
        let s = Self.timed(stage) ? Calibration.summarizeSession(l) : Calibration.summarize(l)
        return L.f("{0} typical {1} clicks/s ({2}–{3}), peak {4}, {5} clicks, {6}",
                   label, fmt(s.speedTypical, 0), fmt(s.speedLow, 0), fmt(s.speedHigh, 0), fmt(s.peak, 0),
                   fmt(s.clicks, 0), Calibration.dur(s.durationMs))
    }

    var tryRows: [TryRow] {
        guard stage < 3 else { return [] }
        let p = current
        var rows: [TryRow] = []
        for (i, r) in runs[stage].enumerated() {
            let v = Calibration.verdict(stage, r, p)
            var avg = r.avgSpeed
            if stage == 0 {
                avg = Calibration.pct(Calibration.speedSeries(Calibration.part(r, true), Calibration.slowResetMs), 0.5)
            } else if Self.timed(stage) {
                avg = Calibration.pct(Calibration.speedSeries(r.times, Calibration.fastResetMs), 0.5)
            }
            rows.append(TryRow(id: i + 1, up: r.dir > 0, clicks: r.clicks, average: avg, peak: r.peakSpeed,
                               durationMs: r.durationMs, verdict: v.text, good: v.good))
        }
        return rows
    }

    /// Results: precise and fastest normal (the two parts of step 1), fast continuous, flicks; up and down each.
    var howRows: [HowRow] {
        var rows: [HowRow] = []
        for j in 0..<8 {
            let row = j / 2, dir = j % 2 == 0 ? 1 : -1
            let i = max(0, row - 1)
            let l = Calibration.ofDir(runs[i], dir)
            let name = row == 0 ? L.t("Precise") : (row == 1 ? L.t("Fastest normal") : stageTitle(i))
            let title = name + (dir > 0 ? "  ↑" : "  ↓")
            if l.isEmpty {
                rows.append(HowRow(id: j, title: title, skipped: true, typical: L.t("skipped"), range: "", peak: "", clicks: "", time: ""))
                continue
            }
            let s = row <= 1 ? Calibration.summarizePart(l, row == 1)
                : (Self.timed(i) ? Calibration.summarizeSession(l) : Calibration.summarize(l))
            rows.append(HowRow(id: j, title: title, skipped: false,
                               typical: L.f("{0} clicks/s", fmt(s.speedTypical, 0)),
                               range: fmt(s.speedLow, 0) + "–" + fmt(s.speedHigh, 0),
                               peak: fmt(s.peak, 0),
                               clicks: fmt(s.clicks, 0),
                               time: Calibration.dur(s.durationMs)))
        }
        return rows
    }

    var suggestRows: [SuggestRow] {
        guard let g = suggestion else { return [] }
        let cur = current
        func cps(_ v: Double) -> String { L.f("{0} clicks/s", fmt(v, 0)) }
        return [
            SuggestRow(id: 0, name: L.t("Speed boost starts at"),
                       tip: L.t("Just above the fastest speed you still want unboosted, and well above your precise clicks."),
                       now: cps(cur.accelStart), suggested: cps(g.accelStart)),
            SuggestRow(id: 1, name: L.t("Full boost at"),
                       tip: L.t("The speed you usually reach when you scroll fast."),
                       now: cps(cur.accelFull), suggested: cps(g.accelFull)),
            SuggestRow(id: 2, name: L.t(knob ? "Spin needed to glide" : "Flick needed to glide"),
                       tip: L.t("Set so that your flicks glide and your normal and fast scrolling do not."),
                       now: cps(cur.glideStart), suggested: cps(g.glideStart)),
            SuggestRow(id: 3, name: L.t("Clicks needed"),
                       tip: L.t("One less than your shorter flicks."),
                       now: String(cur.glideMinClicks), suggested: String(g.glideMinClicks)),
            SuggestRow(id: 4, name: L.t(knob ? "Max spin length" : "Max flick length"),
                       tip: L.t("About twice your longer flicks, and shorter than the bursts of your fast scrolling."),
                       now: Calibration.dur(Double(cur.glideMaxMs)), suggested: Calibration.dur(Double(g.glideMaxMs))),
            SuggestRow(id: 5, name: L.t("Longest glide at"),
                       tip: L.t("Your hardest flicks get the longest glide."),
                       now: cps(cur.glideFastSpeed), suggested: cps(g.glideFastSpeed)),
        ]
    }

    var notes: String { suggestion?.notes.joined(separator: "\n") ?? "" }

    // MARK: actions

    func setSeconds(_ s: Int) {
        guard s != seconds, stage < 3 else { return }
        seconds = s
        resetSessions()
    }

    func redo() {
        guard stage < 3 else { return }
        resetSessions()
    }

    func advance() {
        clearSessionState()
        stage += 1
        if stage >= 3 { showResults() }
    }

    func setTry(_ suggested: Bool) {
        trySuggested = suggested
        updatePreview()
    }

    func apply() {
        guard let g = suggestion, !appliedDone else { return }
        model.preview(nil)
        let k = knob
        let glide = !runs[2].isEmpty
        model.changeApplied { s in
            var p = s.profile(k)
            Calibration.apply(g, to: &p, glide: glide)
            if k { s.knob = p } else { s.mouse = p }
        }
        appliedDone = true
    }

    /// Starts over for the other device (only offered while the knob has its own profile).
    func switchDevice() {
        model.preview(nil)
        knob.toggle()
        stage = 0
        runs = [[], [], []]
        clearSessionState()
        suggestion = nil
        suggested = nil
        trySuggested = true
        appliedDone = false
        if active {
            model.engine.calibrating = true
            _ = model.engine.takeRuns()
        }
        let title = L.t(knob ? "Calibrate the knob" : "Calibrate the mouse wheel")
        for w in NSApp.windows where w.contentViewController is NSHostingController<CalibrationView> { w.title = title }
    }

    private func resetSessions() {
        runs[stage] = []
        clearSessionState()
    }

    private func clearSessionState() {
        sessStart = [Double.nan, Double.nan]
        sessTimes = [[], []]
        hint = ""
        live = nil
    }

    private func showResults() {
        let g = Calibration.suggest(runs[0], runs[1], runs[2], current, knob: knob)
        suggestion = g
        suggested = buildSuggested(g)
        // Behave exactly as in normal use (glide on) while trying.
        model.engine.calibrating = false
        updatePreview()
    }

    private func buildSuggested(_ g: Calibration.Suggestion) -> AppSettings {
        var s = model.applied
        var p = s.profile(knob)
        Calibration.apply(g, to: &p, glide: !runs[2].isEmpty)
        if knob { s.knob = p } else { s.mouse = p }
        s.sanitize()
        return s
    }

    /// While the results are shown, scrolling uses the suggested or the current settings.
    private func updatePreview() {
        guard active, !appliedDone, stage >= 3, let s = suggested else { return }
        model.preview(trySuggested ? s : nil)
    }

    // MARK: polling

    private func poll() {
        let engine = model.engine
        if stage >= 3 {
            _ = engine.takeRuns()
            return
        }
        var liveTimes: [Double]? = nil
        var liveDirection = 0
        if let l = engine.liveRunTimes() {
            liveDirection = l.dir
            if l.knob == knob { liveTimes = l.times }
        }
        let finished = engine.takeRuns()
        if Self.timed(stage) {
            pollSession(liveTimes, liveDirection, finished)
        } else {
            pollCounted(liveTimes, liveDirection, finished)
        }
    }

    private func pollCounted(_ liveTimes: [Double]?, _ liveDirection: Int, _ finished: [RunInfo]) {
        if !Self.same(liveTimes, live) || liveDir != liveDirection {
            live = liveTimes
            liveDir = liveDirection
        }
        for r in finished {
            let dir = r.dir.signum()
            if r.knob != knob {
                wrongDevice(r)
                continue
            }
            if r.clicks < Self.stageMinClicks[stage] {
                hint = L.t("Too short — use at least two clicks.")
                continue
            }
            if countOf(stage, dir) >= Self.reps {
                if countOf(stage, -dir) < Self.reps {
                    hint = L.t(dir > 0 ? "Up is done — now scroll down." : "Down is done — now scroll up.")
                }
                continue
            }
            hint = ""
            runs[stage].append(r)
            live = nil
        }
    }

    private func wrongDevice(_ r: RunInfo) {
        hint = L.t(r.knob ? "That was the knob. Please use the mouse wheel for this test."
                          : "That was the mouse wheel. Please use the knob for this test.")
    }

    /// Timed session (normal or fast): collect every click in each direction for its time from the first click.
    private func pollSession(_ liveTimes: [Double]?, _ liveDirection: Int, _ finished: [RunInfo]) {
        let now = nowMs()
        let lenMs = Double(sessionSec(stage)) * 1000
        for r in finished {
            if r.knob != knob {
                wrongDevice(r)
                continue
            }
            let dir = r.dir.signum()
            if sessionDone(dir) || r.times.isEmpty {
                if sessionDone(dir) && !sessionDone(-dir) {
                    hint = L.t(dir > 0 ? "Up is done — now scroll down." : "Down is done — now scroll up.")
                }
                continue
            }
            let i = Self.idx(dir)
            if sessStart[i].isNaN { sessStart[i] = r.times[0] }
            sessTimes[i] = Self.merge(sessTimes[i], r.times, sessStart[i] + lenMs)
            hint = ""
        }

        // The direction being scrolled right now.
        if let l = liveTimes, !sessionDone(liveDirection) {
            let i = Self.idx(liveDirection)
            if sessStart[i].isNaN { sessStart[i] = l[0] }
        }

        // Finish a direction once its time is up.
        for dir in [-1, 1] {
            let i = Self.idx(dir)
            if sessionDone(dir) || sessStart[i].isNaN || now - sessStart[i] < lenMs { continue }
            let all = Self.merge(sessTimes[i], liveDirection == dir ? liveTimes : nil, sessStart[i] + lenMs)
            if all.count < 2 {
                sessStart[i] = Double.nan
                sessTimes[i] = []
                continue
            }
            // A session starts at its first click, so part two starts `seconds` after it.
            var session = Calibration.fromTimes(all, dir, knob)
            if stage == 0 { session.splitMs = sessStart[i] + Double(seconds) * 1000 - all[0] }
            runs[stage].append(session)
            if !sessionDone(-dir) {
                if stage == 0 {
                    hint = L.f(dir > 0 ? "Up is done — now down: {0} seconds precise, then {0} seconds as fast as you still want it unboosted."
                                       : "Down is done — now up: {0} seconds precise, then {0} seconds as fast as you still want it unboosted.", String(seconds))
                } else {
                    hint = L.f(dir > 0 ? "Up is done — now scroll down for {0} seconds." : "Down is done — now scroll up for {0} seconds.", String(seconds))
                }
            } else {
                hint = ""
            }
        }

        // Live chart: the whole session so far in the direction being scrolled.
        var show: [Double]? = nil
        if let l = liveTimes, !sessionDone(liveDirection) {
            let i = Self.idx(liveDirection)
            show = Self.merge(sessTimes[i], l, sessStart[i] + lenMs)
        }
        if !Self.same(show, live) || liveDir != liveDirection {
            live = show
            liveDir = liveDirection
        }

        // The clock only matters while a direction is running.
        var running = false
        for d in [-1, 1] where !sessStart[Self.idx(d)].isNaN && !sessionDone(d) { running = true }
        if running { clock = now }
    }

    /// Session clicks so far plus the gesture in progress (up to `limit`), without duplicates, in time order.
    static func merge(_ collected: [Double], _ live: [Double]?, _ limit: Double) -> [Double] {
        var seen = Set(collected)
        var all = collected
        if let l = live {
            for t in l where t <= limit {
                if seen.insert(t).inserted { all.append(t) }
            }
        }
        all.sort()
        return all
    }

    static func same(_ a: [Double]?, _ b: [Double]?) -> Bool {
        switch (a, b) {
        case (nil, nil):
            return true
        case let (x?, y?):
            return x.count == y.count && (x.isEmpty || x[x.count - 1] == y[y.count - 1])
        default:
            return false
        }
    }
}

// MARK: - views

/// A small (i) that explains something when you hover over it.
struct CalibInfoIcon: View {
    let text: String
    init(_ text: String) { self.text = text }

    var body: some View {
        Image(systemName: "info.circle")
            .foregroundColor(.secondary)
            .help(text)
    }
}

/// Somewhere to scroll: numbered lines, starting in the middle so both directions have room.
struct CalibTestPad: View {
    var body: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(1...2000, id: \.self) { i in
                        Text(L.f("Line {0}", String(i)))
                            .font(.callout)
                            .monospacedDigit()
                            .padding(.leading, 6)
                            .frame(maxWidth: .infinity, minHeight: 22, alignment: .leading)
                            .background(i % 10 == 0 ? Color.accentColor.opacity(0.15)
                                                    : (i % 2 == 0 ? Color.primary.opacity(0.04) : Color.clear))
                            .id(i)
                    }
                }
            }
            .onAppear {
                DispatchQueue.main.async { proxy.scrollTo(1000, anchor: .top) }
            }
        }
    }
}

/// The calibration window: three measuring steps, then results with suggested settings to try and apply.
struct CalibrationView: View {
    @StateObject private var session: CalibrationSession
    private let onClose: () -> Void

    init(model: AppModel, knob: Bool, onClose: @escaping () -> Void) {
        _session = StateObject(wrappedValue: CalibrationSession(model: model, knob: knob))
        self.onClose = onClose
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            header
            if session.stage < 3 {
                measuring
            } else {
                results
            }
            buttons
        }
        .padding(16)
        .frame(minWidth: 700, idealWidth: 760, maxWidth: .infinity,
               minHeight: 560, idealHeight: 620, maxHeight: .infinity, alignment: .topLeading)
        .onAppear { session.start() }
        .onDisappear { session.stop() }
    }

    // MARK: header

    private var header: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(session.stepLine)
                .font(.subheadline)
                .foregroundColor(.secondary)
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text(session.instruction)
                    .font(.title3)
                    .fixedSize(horizontal: false, vertical: true)
                CalibInfoIcon(session.instructionTip)
            }
        }
    }

    // MARK: measuring

    private var measuring: some View {
        VStack(alignment: .leading, spacing: 8) {
            progressRow
            Text(session.hint.isEmpty ? " " : session.hint)
                .font(.callout)
                .foregroundColor(.orange)
                .lineLimit(2)
            HStack(alignment: .top, spacing: 12) {
                VStack(spacing: 10) {
                    GroupBox {
                        chart.frame(minHeight: 170, maxHeight: .infinity)
                    } label: {
                        boxLabel(L.t("Live speed"), L.t("Your speed after each click, as SilkyScroll measures it. Dashed lines: where the boost starts, where it is full, and the speed a glide needs."))
                    }
                    GroupBox {
                        triesTable.frame(minHeight: 100, maxHeight: .infinity)
                    } label: {
                        boxLabel(L.t("Your tries"), L.t("Each try is checked against your current settings."))
                    }
                }
                .frame(maxWidth: .infinity)
                GroupBox {
                    CalibTestPad()
                } label: {
                    boxLabel(L.t("Try it here"), L.t("Point here and scroll with the mouse or the knob."))
                }
                .frame(width: 170)
            }
            .frame(maxHeight: .infinity)
            if session.stepDone { stepResult }
        }
        .frame(maxHeight: .infinity)
    }

    private var progressRow: some View {
        HStack(spacing: 12) {
            Text(session.counterText)
                .font(.title3.bold())
                .monospacedDigit()
            ProgressView(value: session.progress)
                .frame(width: 140)
            if let ph = session.phase {
                Text(ph.text)
                    .bold()
                    .foregroundColor(ph.second ? .orange : CalibColors.down)
            }
            Spacer()
            if CalibrationSession.timed(session.stage) {
                Picker(L.t("Length:"), selection: lengthBinding) {
                    ForEach(CalibrationSession.lengths, id: \.self) { s in
                        Text(L.f("{0} s", String(s))).tag(s)
                    }
                }
                .pickerStyle(.menu)
                .frame(width: 150)
                .disabled(!session.lengthEditable)
            }
        }
    }

    private var lengthBinding: Binding<Int> {
        Binding(get: { session.seconds }, set: { session.setSeconds($0) })
    }

    private var chart: some View {
        let st = session.stage
        let rs = session.runs[st]
        return CalibSpeedChart(
            done: rs.map { $0.times },
            doneDir: rs.map { $0.dir.signum() },
            live: session.live,
            liveDir: session.liveDir,
            minSpanMs: CalibrationSession.timed(st) ? Double(session.sessionSec(st)) * 1000 : CalibrationSession.stageSpan[st],
            resetMs: st == 0 ? Calibration.slowResetMs : Calibration.fastResetMs,
            splitMs: st == 0 ? Double(session.seconds) * 1000 : 0,
            profile: session.current)
    }

    private var triesTable: some View {
        let rows = session.tryRows
        return ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 3) {
                        GridRow {
                            head("#")
                            head("↕")
                            head(L.t("Clicks"))
                            head(L.t("Average"))
                            head(L.t("Peak"))
                            head(L.t("Time"))
                            head(L.t("Result"))
                        }
                        Divider().gridCellUnsizedAxes(.horizontal)
                        ForEach(rows) { r in
                            let color: Color = r.good ? .primary : .orange
                            GridRow {
                                cell(String(r.id), color)
                                cell(r.up ? "↑" : "↓", color)
                                cell(String(r.clicks), color)
                                cell(L.f("{0} clicks/s", fmt(r.average, 0)), color)
                                cell(fmt(r.peak, 0), color)
                                cell(Calibration.dur(r.durationMs), color)
                                cell(r.verdict, color)
                            }
                        }
                    }
                    .padding(4)
                    Color.clear.frame(height: 1).id("end")
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .onChange(of: rows.count) { _ in
                proxy.scrollTo("end", anchor: .bottom)
            }
        }
    }

    private var stepResult: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(L.t("Step result:")).bold()
            Text(session.dirSummary(1))
            Text(session.dirSummary(-1))
        }
        .font(.callout)
        .foregroundColor(.green)
        .fixedSize(horizontal: false, vertical: true)
    }

    // MARK: results

    private var results: some View {
        HStack(alignment: .top, spacing: 12) {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    GroupBox {
                        howTable
                    } label: {
                        Text(L.t("How you scroll"))
                    }
                    GroupBox {
                        suggestTable
                    } label: {
                        Text(L.t("Suggested settings"))
                    }
                    if !session.notes.isEmpty {
                        Text(session.notes)
                            .font(.callout)
                            .foregroundColor(.orange)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxWidth: .infinity)
            GroupBox {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 6) {
                        Text(L.t("Try:"))
                        Picker(L.t("Try:"), selection: tryBinding) {
                            Text(L.t("Suggested")).tag(true)
                            Text(L.t("Current")).tag(false)
                        }
                        .labelsHidden()
                        .pickerStyle(.segmented)
                        CalibInfoIcon(L.t("Suggested: the settings on the left are used everywhere until you apply them or close this window. Current: your settings as they are."))
                    }
                    .disabled(session.appliedDone)
                    CalibTestPad()
                }
            } label: {
                boxLabel(L.t("Try it here"), L.t("Point here and scroll with the mouse or the knob."))
            }
            .frame(width: 240)
        }
        .frame(maxHeight: .infinity)
    }

    private var tryBinding: Binding<Bool> {
        Binding(get: { session.trySuggested }, set: { session.setTry($0) })
    }

    private var howTable: some View {
        Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 4) {
            GridRow {
                head(L.t("Step"))
                head(L.t("Typical"))
                head(L.t("Range"))
                head(L.t("Peak"))
                head(L.t("Clicks"))
                head(L.t("Time"))
            }
            Divider().gridCellUnsizedAxes(.horizontal)
            ForEach(session.howRows) { r in
                let color: Color = r.skipped ? .secondary : .primary
                GridRow {
                    cell(r.title, color)
                    cell(r.typical, color)
                    cell(r.range, color)
                    cell(r.peak, color)
                    cell(r.clicks, color)
                    cell(r.time, color)
                }
            }
        }
        .padding(4)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var suggestTable: some View {
        Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 4) {
            GridRow {
                head(L.t("Setting"))
                head(L.t("Now"))
                head(L.t("Suggested"))
            }
            Divider().gridCellUnsizedAxes(.horizontal)
            ForEach(session.suggestRows) { r in
                GridRow {
                    HStack(spacing: 4) {
                        Text(r.name)
                        CalibInfoIcon(r.tip)
                    }
                    Text(r.now)
                        .monospacedDigit()
                    Text(r.suggested)
                        .fontWeight(r.now != r.suggested ? .bold : .regular)
                        .monospacedDigit()
                }
            }
        }
        .padding(4)
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    // MARK: buttons

    private var buttons: some View {
        HStack(spacing: 10) {
            if session.stage < 3 {
                Button(L.t("Redo this step")) { session.redo() }
                Spacer()
                Button(L.t("Cancel")) { onClose() }
                    .keyboardShortcut(.cancelAction)
                if session.stepDone {
                    Button(L.t("Next →")) { session.advance() }
                        .keyboardShortcut(.defaultAction)
                } else {
                    Button(L.t("Skip this step")) { session.advance() }
                }
            } else {
                if session.model.applied.knobProfile {
                    Button(L.t(session.knob ? "Calibrate the mouse →" : "Calibrate the knob →")) { session.switchDevice() }
                }
                Spacer()
                Button(L.t("Close")) { onClose() }
                    .keyboardShortcut(.cancelAction)
                Button(session.appliedDone ? L.t("Applied ✓") : L.t(session.knob ? "Apply to Knob tab" : "Apply to Mouse tab")) {
                    session.apply()
                }
                .keyboardShortcut(.defaultAction)
                .disabled(session.appliedDone)
            }
        }
    }

    // MARK: small parts

    private func boxLabel(_ title: String, _ tip: String) -> some View {
        HStack(spacing: 4) {
            Text(title)
            CalibInfoIcon(tip)
        }
    }

    private func head(_ s: String) -> some View {
        Text(s)
            .font(.caption)
            .foregroundColor(.secondary)
    }

    private func cell(_ s: String, _ color: Color) -> some View {
        Text(s)
            .monospacedDigit()
            .foregroundColor(color)
    }
}
