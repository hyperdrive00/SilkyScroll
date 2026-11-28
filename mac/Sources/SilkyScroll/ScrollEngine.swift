import Foundation
import CoreGraphics
import AppKit

/// Milliseconds on a monotonic clock.
func nowMs() -> Double { Double(DispatchTime.now().uptimeNanoseconds) / 1_000_000 }

/// What the settings window shows about a device's last scroll.
struct DeviceStats {
    var speed = 0.0, multiplier = 1.0, lines = 0.0
    var atMs = -1e9, glideAtMs = -1e9, glideMs = 0.0
    var braked = false
    var classic = false        // the last click went to a whole-notch app (whole lines instead of smooth steps)
    var target = ""            // name of the app under the pointer (only looked up while the whole-notch list is not empty)
}

struct EngineStats {
    var mouse = DeviceStats()
    var knob = DeviceStats()
    var knobSeenMs = -1e9
}

/// One finished gesture (a run of clicks in one direction), used by the calibration window.
struct RunInfo {
    var knob = false
    var dir = 0                    // +1 up, -1 down
    var clicks = 0
    var durationMs = 0.0
    var avgSpeed = 0.0
    var peakSpeed = 0.0
    var releaseSpeed = 0.0
    var glideSpeed = 0.0           // top speed during the gesture, as the engine measures it: what the glide rule uses
    var times: [Double] = []       // click times (ms) for the live chart
    var splitMs = 0.0              // two-part session (calibration step 1): part two starts this long after the first click; 0 = one part
}

/// Turns wheel clicks into smooth pixel scrolling. A port of windows/src/ScrollEngine.cs:
///  - each click adds a distance (lines per click x speed boost) that eases out over SmoothMs
///    (or lands at once when "Smooth" is off),
///  - continuous fast scrolling settles quickly when you stop,
///  - a short fast flick glides on and slows to a stop; a click the other way brakes it,
///  - apps in the whole-notch list get whole lines (line-based scroll events) instead of smooth pixel steps.
/// All state lives on one serial queue. A timer runs at about 120 Hz only while something moves or is due.
final class ScrollEngine {
    /// Marks the scroll events we post ("KNOB"), so the event tap lets them through.
    static let tag: Int64 = 0x4B4E_4F42
    /// How long a click waits for the keypad's report (knob profile only).
    static let classifyMs = 8.0
    private static let tickMs = 1000.0 / 120.0
    private static let velocityTauMs = 60.0   // smoothing of the measured on-screen speed
    private static let calibrationGapMs = 600.0
    private static let maxRunTimes = 4000

    struct Click {
        var t: Double
        var dir: Int              // +1 or -1: the sign of the original event's delta
        var horizontal: Bool
        var shift: Bool
        var original: CGEvent?    // kept only when the click may have to pass through unchanged
        var classic = false       // set by the engine: the app under the pointer is in the whole-notch list
        var target = ""           // set by the engine: that app's name
    }

    private struct TargetApp {
        var display = ""          // the app's name as macOS shows it
        var names: [String] = []  // lowercased app name, executable name and bundle name
    }

    private let queue = DispatchQueue(label: "io.github.silkyscroll.engine", qos: .userInteractive)
    private var timer: DispatchSourceTimer?
    private var settings = AppSettings()
    private var pending: [Click] = []
    private var lastKnobReportMs = -1e9
    private var stats = EngineStats()

    // Motion still to send, in pixels. The sign follows the original event (+ = up, or left).
    private var smoothRemaining = 0.0
    private var smoothCarry = 0.0          // fraction of a pixel not sent yet
    private var lineRemaining = 0          // whole lines still to send (whole-notch apps)
    private var lineCarry = 0.0            // glide distance (px) not yet a whole line (whole-notch apps)
    private var horizontal = false
    private var shift = false
    private var emitVel = 0.0              // measured speed actually sent, px per ms (signed)
    private var peakVel = 0.0              // highest recent |emitVel| in this run, fading over ~150 ms
    private var curSmoothMs = 120          // smoothing time of the device that clicked last (0 = instant)
    private var lastTick = 0.0
    private var idle = true

    // The current run of clicks (same device, same direction, no long pause).
    private var lastClickMs = -1e9
    private var lastDir = 0
    private var lastHorizontal = false
    private var runKnob = false
    private var speed = 0.0                // clicks per second, smoothed
    private var runClicks = 0
    private var lastSign = 0.0
    private var lastClassic = false
    private var runStartMs = 0.0
    private var runPeakSpeed = 0.0         // a flick slows down on its last click, so judge it by its top speed
    private var runOpen = false
    private var settling = false           // continuous fast scrolling just stopped: finish the leftover quickly
    private var runTimes: [Double] = []    // click times of the current run (for the calibration window)
    private var finishedRuns: [RunInfo] = []

    // Calibration: report every finished gesture, keep runs together across longer pauses, never glide.
    private var calib = false

    // Glide: speed falls as v0 * (1 - t/T)^2 and reaches zero at T.
    private var glideArmed = false
    private var gliding = false
    private var glideClassic = false
    private var glideStartMs = 0.0, glideV0 = 0.0, glideT = 0.0, glideLenMs = 1.0

    // Whole-notch apps: the list, and a short-lived cache of the app under the pointer.
    private var classicSet = Set<String>()
    private var pidNames: [pid_t: TargetApp] = [:]
    private var targetPoint = CGPoint(x: -1e9, y: -1e9)
    private var targetAtMs = -1e9
    private var targetCache = TargetApp()

    // MARK: input (any thread)

    func update(_ s: AppSettings) {
        let classicNames = s.classicAppSet
        queue.async {
            let modeChanged = s.knobProfile != self.settings.knobProfile
            self.settings = s
            if classicNames != self.classicSet {
                self.classicSet = classicNames
                self.targetAtMs = -1e9
            }
            if !s.enabled || modeChanged { self.halt() }
        }
    }

    func click(_ c: Click) {
        queue.async {
            var item = c
            if !self.classicSet.isEmpty {
                let app = self.targetApp()
                item.target = app.display
                item.classic = app.names.contains { self.classicSet.contains($0) }
            }
            self.pending.append(item)
            self.tick()
            if self.settings.knobProfile {
                // A mouse click waits for the keypad's report; look again as soon as the wait is over.
                self.queue.asyncAfter(deadline: .now() + .microseconds(8_500)) { self.tick() }
            }
        }
    }

    /// The keypad just sent an input report.
    func noteKnobReport(at t: Double) {
        queue.async {
            self.lastKnobReportMs = t
            self.stats.knobSeenMs = t
            if !self.pending.isEmpty { self.tick() }
        }
    }

    func snapshot() -> EngineStats { queue.sync { stats } }

    /// While true (the calibration window is measuring): a run ends only after 600 ms without clicks,
    /// every finished run is kept for `takeRuns()`, and nothing glides.
    var calibrating: Bool {
        get { queue.sync { calib } }
        set {
            queue.async {
                self.calib = newValue
                self.finishedRuns.removeAll()
            }
        }
    }

    /// Finished gestures since the last call (only collected while calibrating).
    func takeRuns() -> [RunInfo] {
        queue.sync { () -> [RunInfo] in
            let out = finishedRuns
            finishedRuns.removeAll()
            return out
        }
    }

    /// Click times of the gesture in progress (nil if none), for the calibration window's live chart.
    func liveRunTimes() -> (times: [Double], knob: Bool, dir: Int)? {
        queue.sync { () -> (times: [Double], knob: Bool, dir: Int)? in
            guard runOpen, !runTimes.isEmpty, !lastHorizontal else { return nil }
            return (times: runTimes, knob: runKnob, dir: lastDir)
        }
    }

    // MARK: processing (engine queue)

    private func halt() {
        pending.removeAll()
        stopAll()
        speed = 0
        runClicks = 0
        runOpen = false
    }

    private func withStats(_ knob: Bool, _ change: (inout DeviceStats) -> Void) {
        if knob { change(&stats.knob) } else { change(&stats.mouse) }
    }

    private func runGapMs() -> Double { calib ? Self.calibrationGapMs : Double(settings.resetGapMs) }

    /// Reports the run that just ended (to the calibration window, while it measures).
    private func finishRun() {
        runOpen = false
        guard calib, !runTimes.isEmpty, !lastHorizontal else { return }
        var r = RunInfo()
        r.knob = runKnob
        r.dir = lastDir
        r.clicks = runTimes.count
        r.durationMs = runTimes[runTimes.count - 1] - runTimes[0]
        r.avgSpeed = r.clicks >= 2 && r.durationMs > 0 ? Double(r.clicks - 1) * 1000 / r.durationMs : 0
        var peak = r.avgSpeed
        for i in stride(from: 3, to: runTimes.count, by: 1) {
            let span = runTimes[i] - runTimes[i - 3]
            if span > 0 { peak = max(peak, 3000 / max(span, 1)) }
        }
        r.peakSpeed = peak
        r.releaseSpeed = speed
        r.glideSpeed = runPeakSpeed
        r.times = runTimes
        if finishedRuns.count > 200 { finishedRuns.removeFirst() }
        finishedRuns.append(r)
    }

    private func processPending(_ now: Double) {
        while let c = pending.first {
            var knob = false
            if settings.knobProfile {
                // The keypad's report may come just before or just after the wheel event.
                knob = lastKnobReportMs >= c.t - Self.classifyMs
                if !knob && now - c.t < Self.classifyMs { break }
            }
            pending.removeFirst()
            processClick(c, knob: knob)
        }
    }

    private func processClick(_ c: Click, knob: Bool) {
        let p = settings.profile(knob)
        if !p.enabled {
            // This device is not smoothed: send its click on as it came in.
            if let ev = c.original {
                ev.setIntegerValueField(.eventSourceUserData, value: Self.tag)
                ev.post(tap: .cghidEventTap)
            }
            return
        }
        let sign: Double = p.reverse ? Double(-c.dir) : Double(c.dir)

        // A click against a running glide only brakes it.
        if gliding && ((glideV0 > 0) != (sign > 0) || c.horizontal != horizontal) {
            if runOpen { finishRun() }
            stopAll()
            speed = 0
            runClicks = 0
            lastClickMs = c.t
            lastDir = c.dir
            lastHorizontal = c.horizontal
            runKnob = knob
            withStats(knob) { $0.braked = true; $0.atMs = c.t }
            return
        }

        let gap = c.t - lastClickMs
        let sameRun = c.dir == lastDir && c.horizontal == lastHorizontal && knob == runKnob
            && gap <= runGapMs()
        if !sameRun {
            if runOpen { finishRun() }
            speed = 0
        } else {
            let instant = 1000 / max(gap, 2)
            speed = speed <= 0 ? instant : speed * 0.6 + instant * 0.4
        }
        runClicks = sameRun ? runClicks + 1 : 1
        if runClicks == 1 {
            peakVel = 0
            runStartMs = c.t
            runPeakSpeed = 0
            runTimes.removeAll(keepingCapacity: true)
        }
        runPeakSpeed = max(runPeakSpeed, speed)
        if runTimes.count < Self.maxRunTimes { runTimes.append(c.t) }
        runOpen = true
        settling = false
        runKnob = knob
        lastClickMs = c.t
        lastDir = c.dir
        lastHorizontal = c.horizontal

        let mult = p.boost(speed)
        let lines = p.linesPerClick * mult
        let px = lines * settings.pixelsPerLine

        // A change of direction or axis drops whatever was still queued, so reversing feels instant.
        let cancel = c.horizontal != horizontal
            || (smoothRemaining != 0 && (smoothRemaining > 0) != (sign > 0))
            || (lineRemaining != 0 && (lineRemaining > 0) != (sign > 0))
            || (smoothCarry != 0 && (smoothCarry > 0) != (sign > 0))
        if cancel { stopAll() }
        horizontal = c.horizontal
        shift = c.shift
        curSmoothMs = p.smooth ? p.smoothMs : 0
        if c.classic {
            // Whole-notch app: the click goes out as whole lines, all at once (boost included).
            lineRemaining += (sign > 0 ? 1 : -1) * max(1, Int(lines.rounded()))
        } else {
            smoothRemaining += sign * px
        }
        lastSign = sign
        lastClassic = c.classic

        // Only a short burst is a flick. Once the run lasts longer than glideMaxMs it is continuous
        // scrolling: boost only, and it stops when you stop. Nothing glides while calibrating.
        glideArmed = !calib && p.glideEnabled && runClicks >= p.glideMinClicks && runPeakSpeed >= p.glideStart
            && c.t - runStartMs <= Double(p.glideMaxMs)

        let currentSpeed = speed
        let classic = c.classic
        let target = c.target
        withStats(knob) {
            $0.speed = currentSpeed
            $0.multiplier = mult
            $0.lines = lines
            $0.atMs = c.t
            $0.braked = false
            $0.classic = classic
            $0.target = target
        }
    }

    private func stopAll() {
        smoothRemaining = 0
        smoothCarry = 0
        lineRemaining = 0
        lineCarry = 0
        gliding = false
        glideArmed = false
        peakVel = 0
    }

    /// How long without a click counts as "the flick stopped": a bit under two click intervals.
    private func stopGapMs() -> Double {
        let interval = speed > 0 ? 1000 / speed : 100
        return min(max(interval * 1.8, 20), 120)
    }

    /// Starts a glide once a fast flick has stopped.
    private func maybeLaunchGlide(_ now: Double) {
        guard glideArmed, pending.isEmpty, now - lastClickMs >= stopGapMs() else { return }
        glideArmed = false
        let p = settings.profile(runKnob)
        guard p.enabled, p.glideEnabled else { return }

        // Faster flick, longer glide. Start at the speed the page was cruising at during the flick (times
        // glideStrength), and fold in what the last clicks still had to scroll.
        let T = p.glideTime(runPeakSpeed)
        let moving = max(peakVel, abs(emitVel)) * Double(p.glideStrength) / 100
        var v0 = lastSign * (moving + 3 * abs(smoothRemaining) / T)
        smoothRemaining = 0
        if gliding {
            let cur = glideSpeed(now - glideStartMs)
            if abs(cur) > abs(v0) { v0 = cur }
        }
        let wasGliding = gliding
        gliding = true
        glideClassic = lastClassic
        glideV0 = v0
        glideLenMs = T
        glideStartMs = now
        glideT = 0
        // Quick (unsmoothed) clicks: nothing has moved since the last click landed. Start the glide where
        // the next click would have landed, so the page carries straight on instead of pausing first.
        if curSmoothMs <= 0 && !wasGliding && speed > 0 {
            let due = lastClickMs + (settings.knobProfile ? Self.classifyMs : 0) + 1000 / speed
            if due < now { glideStartMs = max(due, now - 60) }
        }
        withStats(runKnob) { $0.glideAtMs = now; $0.glideMs = T }
    }

    private func glideSpeed(_ t: Double) -> Double {
        if t >= glideLenMs { return 0 }
        let r = 1 - t / glideLenMs
        return glideV0 * r * r
    }

    private func glideDistance(_ t: Double) -> Double {
        let r = 1 - min(t, glideLenMs) / glideLenMs
        return glideV0 * glideLenMs / 3 * (1 - r * r * r)
    }

    private func tick() {
        let now = nowMs()
        processPending(now)
        maybeLaunchGlide(now)
        // Continuous fast scrolling that stopped without a glide: finish the leftover quickly.
        if !settling && !gliding && !glideArmed && runOpen && pending.isEmpty && runClicks >= 3
            && now - lastClickMs >= stopGapMs() && speed > settings.profile(runKnob).accelStart {
            settling = true
        }
        if runOpen && pending.isEmpty && now - lastClickMs > runGapMs() { finishRun() }

        if smoothRemaining != 0 || lineRemaining != 0 || gliding {
            if idle {
                idle = false
                lastTick = now - Self.tickMs   // the first step goes out right away
            }
            let dt = now - lastTick
            if dt >= 0.25 { step(now, min(dt, 50)) }
        } else {
            idle = true
            if !glideArmed { emitVel = 0 }
        }

        if smoothRemaining != 0 || lineRemaining != 0 || gliding || !pending.isEmpty || glideArmed || runOpen {
            startTimer()
        } else {
            stopTimer()   // nothing moving and nothing due: no timer at all
        }
    }

    private func step(_ now: Double, _ dt: Double) {
        lastTick = now
        let ppl = settings.pixelsPerLine
        var px = 0.0
        if smoothRemaining != 0 {
            // Ease out: each tick sends a share of what is left, so ~95% is sent within SmoothMs.
            let tau = Double(settling ? min(curSmoothMs, 24) : curSmoothMs) / 3
            var part = tau <= 0 ? smoothRemaining : smoothRemaining * (1 - exp(-dt / tau))
            if abs(smoothRemaining - part) < 0.5 { part = smoothRemaining }
            smoothRemaining -= part
            px += part
        }
        if gliding {
            let t = now - glideStartMs
            let d = glideDistance(t) - glideDistance(glideT)
            glideT = t
            if t >= glideLenMs { gliding = false }
            if glideClassic {
                // Whole-notch app: the glide goes out as whole lines too.
                lineCarry += d
                let whole = (lineCarry / ppl).rounded(.towardZero)
                lineRemaining += Int(whole)
                lineCarry -= whole * ppl
            } else {
                px += d
            }
        }
        let lines = lineRemaining
        lineRemaining = 0
        let want = px + smoothCarry
        let send = want.rounded(.towardZero)
        smoothCarry = want - send
        let sent = send + Double(lines) * ppl
        emitVel += (1 - exp(-dt / Self.velocityTauMs)) * (sent / dt - emitVel)
        if !gliding { peakVel = max(peakVel * exp(-dt / 150), abs(emitVel)) }
        if lines != 0 { postLines(Int32(max(-10_000, min(10_000, lines)))) }
        if send != 0 { post(Int32(max(-30_000, min(30_000, send)))) }
    }

    private func startTimer() {
        guard timer == nil else { return }
        let t = DispatchSource.makeTimerSource(flags: .strict, queue: queue)
        t.schedule(deadline: .now() + .microseconds(8_333), repeating: .microseconds(8_333), leeway: .microseconds(500))
        t.setEventHandler { [weak self] in self?.tick() }
        t.resume()
        timer = t
    }

    private func stopTimer() {
        timer?.cancel()
        timer = nil
    }

    /// Posts one pixel-based scroll event, tagged so our own event tap passes it through.
    private func post(_ amount: Int32) {
        guard let ev = CGEvent(scrollWheelEvent2Source: nil, units: .pixel, wheelCount: 2,
                               wheel1: horizontal ? 0 : amount, wheel2: horizontal ? amount : 0, wheel3: 0) else { return }
        ev.setIntegerValueField(.eventSourceUserData, value: Self.tag)
        // Keep Shift on a vertical scroll, so apps that turn Shift+wheel sideways still do.
        ev.flags = shift && !horizontal ? .maskShift : []
        ev.post(tap: .cghidEventTap)
    }

    /// Posts whole lines as one line-based scroll event (whole-notch apps), tagged like the others.
    private func postLines(_ lines: Int32) {
        guard let ev = CGEvent(scrollWheelEvent2Source: nil, units: .line, wheelCount: 2,
                               wheel1: horizontal ? 0 : lines, wheel2: horizontal ? lines : 0, wheel3: 0) else { return }
        ev.setIntegerValueField(.eventSourceUserData, value: Self.tag)
        ev.flags = shift && !horizontal ? .maskShift : []
        ev.post(tap: .cghidEventTap)
    }

    // MARK: whole-notch apps (engine queue)

    /// The app whose window is under the mouse pointer: the topmost visible window at layer 0 that contains
    /// the pointer, then its owner. The answer is reused for half a second while the pointer stays put, and
    /// for 0.1 s in any case, so a fast scroll with a moving pointer looks at the window list at most 10 times a second.
    private func targetApp() -> TargetApp {
        guard let point = CGEvent(source: nil)?.location else { return TargetApp() }
        let now = nowMs()
        let still = abs(point.x - targetPoint.x) < 2 && abs(point.y - targetPoint.y) < 2
        if now - targetAtMs < 100 || (still && now - targetAtMs < 500) {
            return targetCache
        }
        targetPoint = point
        targetAtMs = now
        targetCache = TargetApp()
        guard let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly], kCGNullWindowID) as? [[String: Any]] else {
            return targetCache
        }
        // The list runs from the frontmost window to the backmost.
        for w in windows {
            guard (w[kCGWindowLayer as String] as? NSNumber)?.intValue == 0,
                  ((w[kCGWindowAlpha as String] as? NSNumber)?.doubleValue ?? 1) > 0,
                  let bounds = w[kCGWindowBounds as String] as? [String: Any],
                  let rect = CGRect(dictionaryRepresentation: bounds as CFDictionary),
                  rect.contains(point),
                  let pid = (w[kCGWindowOwnerPID as String] as? NSNumber)?.int32Value else { continue }
            targetCache = appNames(pid)
            break
        }
        return targetCache
    }

    private func appNames(_ pid: pid_t) -> TargetApp {
        if let known = pidNames[pid] { return known }
        var app = TargetApp()
        if let running = NSRunningApplication(processIdentifier: pid) {
            app.display = running.localizedName ?? ""
            let candidates: [String?] = [
                running.localizedName,
                running.executableURL?.lastPathComponent,
                running.bundleURL?.deletingPathExtension().lastPathComponent,
            ]
            for case let name? in candidates where !name.isEmpty {
                let lower = name.lowercased()
                if !app.names.contains(lower) { app.names.append(lower) }
            }
        }
        if pidNames.count > 256 { pidNames.removeAll() }
        pidNames[pid] = app
        return app
    }
}
