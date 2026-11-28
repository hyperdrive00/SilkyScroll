using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace SilkyScroll
{
    // Turns measured gestures into suggested settings, and describes them.
    //  Step 0 (normal scrolling) is a timed two-part session per direction: precise clicks, then the fastest
    //        speed that should still not be boosted (RunInfo.SplitMs marks where part two starts).
    //  Step 1 (fast continuous) is a timed session per direction: one RunInfo holding every click of the session.
    //  Step 2 (flick) is counted: one RunInfo per try.
    internal static class Calibration
    {
        public sealed class Suggestion
        {
            public double AccelStart, AccelFull, GlideStart;
            public int GlideMinClicks, GlideMaxMs;
            public double GlideFastSpeed;
            public readonly List<string> Notes = new List<string>();
        }

        public sealed class Summary
        {
            public int Count;
            public double SpeedLow, SpeedTypical, SpeedHigh, Peak, Clicks, DurationMs;
        }

        public static double Pct(List<double> v, double p)
        {
            if (v.Count == 0) return 0;
            List<double> s = new List<double>(v);
            s.Sort();
            double idx = p * (s.Count - 1);
            int lo = (int)Math.Floor(idx), hi = (int)Math.Ceiling(idx);
            return s[lo] + (s[hi] - s[lo]) * (idx - lo);
        }

        static List<double> Pick(List<RunInfo> runs, Func<RunInfo, double> f)
        {
            List<double> l = new List<double>();
            foreach (RunInfo r in runs) l.Add(f(r));
            return l;
        }

        public static List<RunInfo> OfDir(List<RunInfo> runs, int dir)
        {
            List<RunInfo> l = new List<RunInfo>();
            foreach (RunInfo r in runs) if (Math.Sign(r.Dir) == dir) l.Add(r);
            return l;
        }

        // Gaps longer than this restart the speed estimate. 250 ms matches the engine (fast scrolling);
        // slow scrolling uses 1.5 s, since its clicks are often 200-300 ms apart.
        public const double FastResetMs = 250, SlowResetMs = 1500;

        // Turning speed (clicks/s) after each click, smoothed exactly like the engine's speed estimate:
        // this is the speed the boost and the glide react to.
        public static List<double> SpeedSeries(double[] t, double resetMs = FastResetMs)
        {
            List<double> v = new List<double>();
            if (t == null || t.Length < 2) return v;
            double sp = 0;
            for (int i = 1; i < t.Length; i++)
            {
                double gap = t[i] - t[i - 1];
                if (gap > resetMs) { sp = 0; continue; } // a pause restarts the estimate, as in the engine
                double inst = 1000.0 / Math.Max(gap, 2.0);
                sp = sp <= 0 ? inst : sp * 0.6 + inst * 0.4;
                v.Add(sp);
            }
            return v;
        }

        static List<double> SessionSeries(List<RunInfo> sessions, double resetMs = FastResetMs)
        {
            List<double> all = new List<double>();
            foreach (RunInfo s in sessions) all.AddRange(SpeedSeries(s.Times, resetMs));
            return all;
        }

        // One part of a two-part session: part one (precise clicks) or part two (fastest normal speed).
        // A one-part session counts as both.
        public static double[] Part(RunInfo r, bool second)
        {
            if (r.Times == null || r.Times.Length == 0 || r.SplitMs <= 0) return r.Times ?? new double[0];
            double cut = r.Times[0] + r.SplitMs;
            List<double> l = new List<double>();
            foreach (double t in r.Times) if ((t >= cut) == second) l.Add(t);
            return l.ToArray();
        }

        // Speeds during one part of the normal-scrolling sessions (precise clicks are far apart, so a long reset gap).
        public static List<double> PartSeries(List<RunInfo> sessions, bool second)
        {
            List<double> all = new List<double>();
            foreach (RunInfo s in sessions) all.AddRange(SpeedSeries(Part(s, second), SlowResetMs));
            return all;
        }

        public static Summary SummarizePart(List<RunInfo> sessions, bool second)
        {
            Summary s = new Summary();
            s.Count = sessions.Count;
            List<double> v = PartSeries(sessions, second);
            if (v.Count == 0) return s;
            s.SpeedLow = Pct(v, 0.1);
            s.SpeedTypical = Pct(v, 0.5);
            s.SpeedHigh = Pct(v, 0.9);
            s.Peak = Pct(v, 1.0);
            double clicks = 0, dur = 0;
            foreach (RunInfo r in sessions)
            {
                double[] t = Part(r, second);
                clicks += t.Length;
                if (t.Length > 1) dur += t[t.Length - 1] - t[0];
            }
            s.Clicks = clicks / sessions.Count;
            s.DurationMs = dur / sessions.Count;
            return s;
        }

        // Builds one gesture record from click times.
        public static RunInfo FromTimes(double[] t, int dir, bool knob)
        {
            RunInfo r = new RunInfo();
            r.Knob = knob; r.Dir = dir; r.Clicks = t.Length; r.Times = t;
            r.DurationMs = t.Length > 1 ? t[t.Length - 1] - t[0] : 0;
            r.AvgSpeed = t.Length > 1 && r.DurationMs > 0 ? (t.Length - 1) * 1000.0 / r.DurationMs : 0;
            double peak = r.AvgSpeed;
            for (int i = 3; i < t.Length; i++) { double span = t[i] - t[i - 3]; if (span > 0) peak = Math.Max(peak, 3000.0 / Math.Max(span, 1)); }
            r.PeakSpeed = peak;
            List<double> s = SpeedSeries(t);
            r.ReleaseSpeed = s.Count > 0 ? s[s.Count - 1] : 0;
            double top = 0;
            foreach (double v in s) top = Math.Max(top, v);
            r.GlideSpeed = top;
            return r;
        }

        // Splits a session into the bursts the engine would see (pauses longer than gapMs end a burst).
        public static List<RunInfo> Bursts(RunInfo session, double gapMs)
        {
            List<RunInfo> l = new List<RunInfo>();
            double[] t = session.Times;
            if (t == null || t.Length == 0) return l;
            int start = 0;
            for (int i = 1; i <= t.Length; i++)
            {
                if (i == t.Length || t[i] - t[i - 1] > gapMs)
                {
                    double[] part = new double[i - start];
                    Array.Copy(t, start, part, 0, part.Length);
                    l.Add(FromTimes(part, session.Dir, session.Knob));
                    start = i;
                }
            }
            return l;
        }

        public static Summary Summarize(List<RunInfo> runs)
        {
            Summary s = new Summary();
            s.Count = runs.Count;
            if (runs.Count == 0) return s;
            List<double> sp = Pick(runs, r => r.AvgSpeed);
            s.SpeedLow = Pct(sp, 0.1);
            s.SpeedTypical = Pct(sp, 0.5);
            s.SpeedHigh = Pct(sp, 0.9);
            s.Peak = Pct(Pick(runs, r => r.PeakSpeed), 0.9);
            s.Clicks = Pct(Pick(runs, r => r.Clicks), 0.5);
            s.DurationMs = Pct(Pick(runs, r => r.DurationMs), 0.5);
            return s;
        }

        // For a timed session: the speeds you were at while scrolling (median, 10th-90th percentile), the peak,
        // the total clicks and the session length.
        public static Summary SummarizeSession(List<RunInfo> sessions, bool slow = false)
        {
            Summary s = new Summary();
            s.Count = sessions.Count;
            List<double> v = SessionSeries(sessions, slow ? SlowResetMs : FastResetMs);
            if (v.Count == 0) return s;
            s.SpeedLow = Pct(v, 0.1);
            s.SpeedTypical = Pct(v, 0.5);
            s.SpeedHigh = Pct(v, 0.9);
            s.Peak = Pct(Pick(sessions, r => r.PeakSpeed), 0.9);
            double clicks = 0, dur = 0;
            foreach (RunInfo r in sessions) { clicks += r.Clicks; dur += r.DurationMs; }
            s.Clicks = clicks / sessions.Count;
            s.DurationMs = dur / sessions.Count;
            return s;
        }

        public static Suggestion Suggest(List<RunInfo> slow, List<RunInfo> cont, List<RunInfo> flick, Profile current, bool knob = false)
        {
            Suggestion g = new Suggestion();

            // Boost starts just above the fastest speed you still want plain, unboosted scrolling (90th percentile
            // of part two of step 1, plus 10%), and well above your precise clicks (part one), so those always
            // move exactly one step per click.
            List<double> precise = PartSeries(slow, false), normal = PartSeries(slow, true);
            double preciseTop = precise.Count > 0 ? Pct(precise, 0.9) : 0;
            double normalTop = normal.Count > 0 ? Pct(normal, 0.9) : 0;
            g.AccelStart = normalTop > 0 ? Math.Round(normalTop * 1.1) : current.AccelStart;
            g.AccelStart = Math.Max(Math.Max(2, g.AccelStart), Math.Ceiling(preciseTop * 1.3));

            // Full boost at the speeds you actually reach while scrolling fast (75th percentile of the
            // speed you were at), so the fast parts of continuous scrolling get the full boost.
            List<double> contSpeeds = SessionSeries(cont);
            double contPeak = contSpeeds.Count > 0 ? Pct(contSpeeds, 0.95) : 0;
            double full = contSpeeds.Count > 0 ? Pct(contSpeeds, 0.75) : current.AccelFull;
            g.AccelFull = Math.Round(Math.Max(g.AccelStart + 10, full));

            if (flick.Count > 0)
            {
                double flickLow = Pct(Pick(flick, r => r.GlideSpeed), 0.1);     // your lighter flicks (top speed)
                double flickLong = Pct(Pick(flick, r => r.DurationMs), 0.9);    // your longer flicks

                // Flick needed. If your flicks are clearly faster than your fast continuous scrolling (typical
                // for a free-spinning mouse wheel), the bar sits halfway between the two. If they are not (typical
                // for a knob with detents, which can't spin faster in a flick), speed can't tell them apart; the
                // length rule below does, so the bar just sits a little under your lighter flicks.
                if (contPeak > 0 && flickLow > contPeak * 1.1) g.GlideStart = Math.Round((contPeak + flickLow) / 2);
                else g.GlideStart = Math.Floor(flickLow * 0.82);
                // Normal scrolling never glides: the bar stays above your fastest normal speed (but never above
                // your lighter flicks, which must still glide).
                if (normalTop > 0) g.GlideStart = Math.Max(g.GlideStart, Math.Min(Math.Ceiling(normalTop * 1.2), Math.Floor(flickLow)));
                g.GlideStart = Math.Max(3, g.GlideStart);
                g.GlideMinClicks = Math.Max(2, (int)Math.Floor(Pct(Pick(flick, r => r.Clicks), 0.1)) - 1);

                // Max flick length: about twice your longer flicks (at least 40 ms more, at most 0.4 s).
                double cut = Math.Min(Math.Max(flickLong * 2, flickLong + 40), 400);
                g.GlideMaxMs = (int)(Math.Round(Math.Max(30, cut) / 10) * 10);

                // Check against your real fast scrolling: split each session into the bursts the engine would see
                // and make sure none of them would glide. If some would, tighten the length or the speed rule,
                // whichever still leaves room for your flicks.
                List<RunInfo> bursts = new List<RunInfo>();
                foreach (RunInfo s in cont) bursts.AddRange(Bursts(s, FastResetMs));
                foreach (RunInfo s in slow) bursts.AddRange(Bursts(FromTimes(Part(s, true), s.Dir, s.Knob), FastResetMs));
                List<RunInfo> gliding = GlidingBursts(bursts, g, current);
                if (gliding.Count > 0)
                {
                    double shortest = double.MaxValue, fastest = 0;
                    foreach (RunInfo b in gliding) { shortest = Math.Min(shortest, b.DurationMs); fastest = Math.Max(fastest, b.GlideSpeed); }
                    if (shortest - 10 >= flickLong + 10) g.GlideMaxMs = (int)(Math.Floor((shortest - 10) / 10) * 10);
                    else if (fastest + 1 <= flickLow) g.GlideStart = Math.Ceiling(fastest + 1);
                    gliding = GlidingBursts(bursts, g, current);
                    if (gliding.Count > 0)
                        g.Notes.Add(L.F("{0} of {1} bursts of your fast scrolling would still glide: they were as short and as fast as your flicks. Keep going without lifting your finger when you scroll continuously, or flick harder.", gliding.Count, bursts.Count));
                }

                // Faster flick, longer glide: your hardest flicks (90th percentile) get the longest glide.
                double fast = Pct(Pick(flick, r => r.GlideSpeed), 0.9);
                g.GlideFastSpeed = Math.Round(Math.Max(g.GlideStart + 5, fast));
            }
            else
            {
                g.GlideStart = current.GlideStart;
                g.GlideMinClicks = current.GlideMinClicks;
                g.GlideMaxMs = current.GlideMaxMs;
                g.GlideFastSpeed = current.GlideFastSpeed;
            }

            // Notes when up and down differ a lot.
            string[] names = { L.T("Normal scrolling"), L.T("Fast continuous scrolling"), L.T(knob ? "Quick spin" : "Quick flick") };
            for (int i = 0; i < 3; i++)
            {
                double su, sd;
                if (i <= 1)
                {
                    // timed sessions (normal: its fastest-normal part; continuous): compare the speeds during each
                    List<double> u = i == 0 ? PartSeries(OfDir(slow, 1), true) : SessionSeries(OfDir(cont, 1));
                    List<double> d = i == 0 ? PartSeries(OfDir(slow, -1), true) : SessionSeries(OfDir(cont, -1));
                    if (u.Count < 5 || d.Count < 5) continue;
                    su = Pct(u, 0.5); sd = Pct(d, 0.5);
                }
                else
                {
                    List<RunInfo> u = OfDir(flick, 1), d = OfDir(flick, -1);
                    if (u.Count < 3 || d.Count < 3) continue;
                    su = Pct(Pick(u, r => r.AvgSpeed), 0.5); sd = Pct(Pick(d, r => r.AvgSpeed), 0.5);
                }
                if (sd <= 0 || su <= 0) continue;
                if (su < sd * 0.75) g.Notes.Add(L.F("{0}: up is {1:0}% slower than down.", names[i], (1 - su / sd) * 100));
                else if (sd < su * 0.75) g.Notes.Add(L.F("{0}: up is {1:0}% faster than down.", names[i], (su / sd - 1) * 100));
            }
            return g;
        }

        // Bursts that would glide with the suggested glide rule.
        static List<RunInfo> GlidingBursts(List<RunInfo> bursts, Suggestion g, Profile current)
        {
            Profile p = current.Clone();
            p.GlideEnabled = true;
            p.GlideStart = g.GlideStart;
            p.GlideMinClicks = g.GlideMinClicks;
            p.GlideMaxMs = g.GlideMaxMs;
            List<RunInfo> l = new List<RunInfo>();
            string why;
            foreach (RunInfo b in bursts) if (WouldGlide(b, p, out why)) l.Add(b);
            return l;
        }

        // Would this gesture glide with these settings? (Same rule as the engine.)
        public static bool WouldGlide(RunInfo r, Profile p, out string why)
        {
            why = "";
            if (!p.GlideEnabled) { why = L.T("glide is off"); return false; }
            if (r.DurationMs > p.GlideMaxMs) { why = L.F("too long ({0})", Dur(r.DurationMs)); return false; }
            if (r.GlideSpeed < p.GlideStart) { why = L.F("too slow (needs {0:0})", p.GlideStart); return false; }
            if (r.Clicks < p.GlideMinClicks) { why = L.F("too few clicks (needs {0})", p.GlideMinClicks); return false; }
            return true;
        }

        // A one-line verdict for one try (or one timed session) of a calibration step, under the current settings.
        public static string Verdict(int stage, RunInfo r, Profile p, out bool good)
        {
            string why;
            if (stage == 0)
            {
                // Precise clicks and your fastest normal speed should both stay unboosted, and never glide.
                int bursts = 0, gliding = 0;
                foreach (RunInfo b in Bursts(r, 250)) { bursts++; if (WouldGlide(b, p, out why)) gliding++; }
                double normalHigh = Pct(SpeedSeries(Part(r, true), SlowResetMs), 0.9);
                double preciseHigh = Pct(SpeedSeries(Part(r, false), SlowResetMs), 0.9);
                double top = Math.Max(normalHigh, preciseHigh);
                double boost = Accel.Multiplier(top, p);
                good = gliding == 0 && boost < 1.05;
                if (gliding > 0) return L.F("✗ {0} of {1} bursts would glide", gliding, bursts);
                return boost < 1.05 ? L.F("✓ no boost up to {0:0} clicks/s", top)
                                    : L.F("boost ×{0:0.0} at your fastest normal speed (starts too early)", boost);
            }
            if (stage == 1)
            {
                // Continuous scrolling should be boosted but never glide. Check every burst the engine would see.
                int bursts = 0, gliding = 0;
                foreach (RunInfo b in Bursts(r, 250)) { bursts++; if (WouldGlide(b, p, out why)) gliding++; }
                List<double> v = SpeedSeries(r.Times);
                double typical = Pct(v, 0.5), high = Pct(v, 0.9);
                good = gliding == 0;
                if (gliding > 0) return L.F("✗ {0} of {1} bursts would glide", gliding, bursts);
                return L.F("✓ boost ×{0:0.0} typical, ×{1:0.0} fast, no glide", Accel.Multiplier(typical, p), Accel.Multiplier(high, p));
            }
            bool glides = WouldGlide(r, p, out why);
            good = glides;
            return glides ? L.F("✓ glides {0:0.0} s", p.GlideTimeFor(r.GlideSpeed) / 1000) : L.T("✗ no glide: ") + why;
        }

        public static string Dur(double ms) { return ms < 1000 ? L.F("{0:0} ms", ms) : L.F("{0:0.0} s", ms / 1000); }

        // ---- synthetic gestures for the self-test and the layout preview ----

        static double[] Clicks(int n, Func<int, double> gapMs)
        {
            double[] t = new double[n];
            for (int i = 1; i < n; i++) t[i] = t[i - 1] + gapMs(i);
            return t;
        }

        static double[] For(double seconds, Func<int, double> gapMs)
        {
            List<double> t = new List<double>();
            double x = 0;
            for (int i = 0; x <= seconds * 1000; i++) { t.Add(x); x += gapMs(i + 1); }
            return t.ToArray();
        }

        // A two-part normal-scrolling session: `seconds` of precise clicks, then `seconds` at the fastest normal speed.
        static RunInfo TwoPart(double seconds, Func<int, double> preciseGap, Func<int, double> normalGap, int dir, bool knob)
        {
            List<double> t = new List<double>();
            double x = 0, split = seconds * 1000;
            for (int i = 0; x < split; i++) { t.Add(x); x += preciseGap(i + 1); }
            for (int i = 0; x <= 2 * split; i++) { t.Add(x); x += normalGap(i + 1); }
            RunInfo r = FromTimes(t.ToArray(), dir, knob);
            r.SplitMs = split;
            return r;
        }

        // Knob-like: steady turning. Normal (precise ~2.5, fastest normal ~9 clicks/s) and fast are one 5 s session
        // per direction; flicks are 10 down + 10 up; up a bit slower.
        public static List<RunInfo>[] Sample()
        {
            List<RunInfo>[] s = { new List<RunInfo>(), new List<RunInfo>(), new List<RunInfo>() };
            Random rnd = new Random(7);
            for (int j = 0; j < 20; j++)
            {
                int i = j / 2, dir = j % 2 == 0 ? -1 : 1;
                double flickCps = (50.0 + i * 1.5) * (dir > 0 ? 0.85 : 1.0);
                s[2].Add(FromTimes(Clicks(6 + i % 3, n => 1000 / flickCps * (0.9 + 0.2 * rnd.NextDouble())), dir, true));
            }
            for (int dir = -1; dir <= 1; dir += 2)
            {
                double k = dir > 0 ? 0.85 : 1.0;
                s[0].Add(TwoPart(5, n => 1000 / (2.5 * k * (0.8 + 0.4 * rnd.NextDouble())), n => 1000 / (9 * k * (0.88 + 0.24 * rnd.NextDouble())), dir, true));
                s[1].Add(FromTimes(For(5, n => 1000 / (31 * k * (0.92 + 0.16 * rnd.NextDouble()))), dir, true));
            }
            return s;
        }

        // Mouse-like, from a real recording: continuous scrolling comes in bursts (~80 clicks/s with short pauses),
        // flicks are 5-8 notches at 120-200 clicks/s.
        public static List<RunInfo>[] MouseSample()
        {
            List<RunInfo>[] s = { new List<RunInfo>(), new List<RunInfo>(), new List<RunInfo>() };
            Random rnd = new Random(11);
            for (int dir = -1; dir <= 1; dir += 2) // normal: precise 3-5 clicks/s, then fastest normal 14-20 clicks/s
                s[0].Add(TwoPart(5, n => 1000 / (3 + 2 * rnd.NextDouble()), n => 1000 / (14 + 6 * rnd.NextDouble()), dir, false));
            for (int j = 0; j < 20; j++)
            {
                int dir = j % 2 == 0 ? -1 : 1;
                s[2].Add(dir < 0
                    ? FromTimes(Clicks(8, n => 1000 / (170 + 50 * rnd.NextDouble())), dir, false)
                    : FromTimes(Clicks(5, n => 1000 / (115 + 30 * rnd.NextDouble())), dir, false));
            }
            for (int dir = -1; dir <= 1; dir += 2)
            {
                // bursts of 6 notches ~12 ms apart, then a 200-320 ms pause to move the finger back
                // (pauses over 250 ms make each burst its own short run, which could glide if the bar is too low)
                s[1].Add(FromTimes(For(5, n => n % 6 == 0 ? 200 + 120 * rnd.NextDouble() : 1000 / (70 + 25 * rnd.NextDouble())), dir, false));
            }
            return s;
        }
    }

    // Live chart of turning speed over time for one calibration step: earlier tries faint (down blue, up purple),
    // the current one bold, and dashed lines where the boost starts, reaches full, and where a glide begins.
    internal sealed class SpeedChart : Control
    {
        public readonly List<double[]> Done = new List<double[]>();
        public readonly List<int> DoneDir = new List<int>();
        public double[] Live;
        public int LiveDir = -1;
        public double MinSpanMs = 1500;
        public double ResetMs = Calibration.FastResetMs; // the normal-scrolling step uses a longer gap before restarting
        public double SplitMs;                            // step 1: where part two (fastest normal) starts; 0 = none
        public Profile Profile;

        static readonly Color DownColor = Color.FromArgb(40, 90, 230);
        static readonly Color UpColor = Color.FromArgb(150, 60, 200);
        static Color ColorOf(int dir) { return dir > 0 ? UpColor : DownColor; }

        public SpeedChart()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Window;
        }

        // Speed after each click (as the engine sees it) against time since the first click.
        public static List<PointF> Series(double[] t, double resetMs)
        {
            List<PointF> pts = new List<PointF>();
            if (t == null || t.Length < 2) return pts;
            double sp = 0;
            for (int i = 1; i < t.Length; i++)
            {
                double gap = t[i] - t[i - 1];
                if (gap > resetMs) { sp = 0; pts.Add(new PointF((float)(t[i] - t[0]), 0)); continue; }
                double inst = 1000.0 / Math.Max(gap, 2.0);
                sp = sp <= 0 ? inst : sp * 0.6 + inst * 0.4;
                pts.Add(new PointF((float)(t[i] - t[0]), (float)sp));
            }
            return pts;
        }

        static double Nice(double v)
        {
            // Axis tops whose quarters are round numbers (5, 10, 15, 20, 25, 30, 40, 50, 60, 80, 100, ...).
            double[] steps = { 20, 40, 60, 80, 100, 120, 160, 200, 240, 320, 400, 600, 800 };
            foreach (double s in steps) if (v <= s) return s;
            return Math.Ceiling(v / 400) * 400;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Font f = Font;
            List<List<PointF>> done = new List<List<PointF>>();
            foreach (double[] t in Done) done.Add(Series(t, ResetMs));
            List<PointF> live = Series(Live, ResetMs);

            double maxT = MinSpanMs, maxV = 10;
            foreach (List<PointF> s in done) foreach (PointF p in s) { maxT = Math.Max(maxT, p.X); maxV = Math.Max(maxV, p.Y); }
            foreach (PointF p in live) { maxT = Math.Max(maxT, p.X); maxV = Math.Max(maxV, p.Y); }
            Profile pr = Profile;
            if (pr != null) maxV = Math.Max(maxV, Math.Max(pr.AccelFull, pr.GlideStart) * 1.05);
            maxV = Nice(maxV * 1.08);
            maxT = Math.Ceiling(maxT * 1.02 / 250) * 250;

            int left = (int)(f.Height * 2.4), bottom = f.Height + 6, top = 6, right = (int)(f.Height * 5.5);
            Rectangle plot = new Rectangle(left, top, Math.Max(20, Width - left - right), Math.Max(20, Height - top - bottom));
            Func<double, float> X = v => plot.Left + (float)(v / maxT * plot.Width);
            Func<double, float> Y = v => plot.Bottom - (float)(Math.Min(v, maxV) / maxV * plot.Height);

            using (Pen grid = new Pen(Color.FromArgb(35, SystemColors.WindowText)))
            using (SolidBrush lab = new SolidBrush(SystemColors.GrayText))
            {
                double stepV = maxV / 4;
                for (int i = 0; i <= 4; i++)
                {
                    double v = stepV * i;
                    g.DrawLine(grid, plot.Left, Y(v), plot.Right, Y(v));
                    string s = v.ToString("0");
                    SizeF sz = g.MeasureString(s, f);
                    g.DrawString(s, f, lab, plot.Left - sz.Width - 2, Y(v) - sz.Height / 2);
                }
                double stepT = maxT <= 1000 ? 250 : maxT <= 3000 ? 500 : 1000;
                for (double t = 0; t <= maxT + 1; t += stepT)
                {
                    g.DrawLine(grid, X(t), plot.Top, X(t), plot.Bottom);
                    string s = (t / 1000).ToString(stepT < 1000 ? "0.00" : "0.0") + "s";
                    SizeF sz = g.MeasureString(s, f);
                    g.DrawString(s, f, lab, X(t) - sz.Width / 2, plot.Bottom + 2);
                }
                g.DrawString(L.T("clicks/s"), f, lab, plot.Left + 2, plot.Top);
                float lx = plot.Left + 2 + g.MeasureString(L.T("clicks/s") + "   ", f).Width;
                using (SolidBrush db = new SolidBrush(DownColor)) g.DrawString(L.T("↓ down"), f, db, lx, plot.Top);
                lx += g.MeasureString(L.T("↓ down") + "  ", f).Width;
                using (SolidBrush ub = new SolidBrush(UpColor)) g.DrawString(L.T("↑ up"), f, ub, lx, plot.Top);
            }

            if (pr != null)
            {
                RefLine(g, plot, Y(pr.AccelStart), Color.FromArgb(230, 140, 20), L.T("boost starts"), f);
                RefLine(g, plot, Y(pr.AccelFull), Color.FromArgb(200, 60, 60), L.T("full boost"), f);
                if (pr.GlideEnabled) RefLine(g, plot, Y(pr.GlideStart), Color.FromArgb(30, 150, 80), L.T("glide needs"), f);
            }

            if (SplitMs > 0 && SplitMs < maxT)
            {
                float sx = X(SplitMs);
                using (Pen sp = new Pen(Color.FromArgb(150, SystemColors.WindowText), 1.2f))
                {
                    sp.DashStyle = DashStyle.Dot;
                    g.DrawLine(sp, sx, plot.Top + f.Height + 2, sx, plot.Bottom);
                }
                using (SolidBrush lb = new SolidBrush(SystemColors.GrayText))
                {
                    string a = L.T("← precise"), b = L.T("fastest normal →");
                    float y = plot.Top + f.Height + 4;
                    g.DrawString(a, f, lb, sx - g.MeasureString(a, f).Width - 3, y);
                    g.DrawString(b, f, lb, sx + 3, y);
                }
            }

            using (Pen oldDown = new Pen(Color.FromArgb(70, DownColor), 1.5f))
            using (Pen oldUp = new Pen(Color.FromArgb(70, UpColor), 1.5f))
                for (int i = 0; i < done.Count; i++)
                    DrawSeries(g, done[i], i < DoneDir.Count && DoneDir[i] > 0 ? oldUp : oldDown, X, Y);

            if (live.Count > 0)
            {
                Color lc = ColorOf(LiveDir);
                using (Pen cur = new Pen(lc, 2.2f)) DrawSeries(g, live, cur, X, Y);
                PointF lastP = live[live.Count - 1];
                float cx = X(lastP.X), cy = Y(lastP.Y);
                using (SolidBrush dot = new SolidBrush(lc)) g.FillEllipse(dot, cx - 4, cy - 4, 8, 8);
                double peak = 0;
                foreach (PointF p in live) peak = Math.Max(peak, p.Y);
                string txt = (LiveDir > 0 ? "↑ " : "↓ ") + L.F("now {0:0} · peak {1:0} clicks/s · {2} clicks", lastP.Y, peak, Live.Length);
                using (Font bold = new Font(f, FontStyle.Bold))
                using (SolidBrush b = new SolidBrush(lc))
                {
                    SizeF sz = g.MeasureString(txt, bold);
                    g.DrawString(txt, bold, b, plot.Right - sz.Width, plot.Top);
                }
            }
            using (Pen border = new Pen(Color.FromArgb(70, SystemColors.WindowText))) g.DrawRectangle(border, plot);
        }

        static void DrawSeries(Graphics g, List<PointF> s, Pen pen, Func<double, float> X, Func<double, float> Y)
        {
            if (s.Count == 1) { g.DrawEllipse(pen, X(s[0].X) - 2, Y(s[0].Y) - 2, 4, 4); return; }
            PointF[] pts = new PointF[s.Count];
            for (int i = 0; i < s.Count; i++) pts[i] = new PointF(X(s[i].X), Y(s[i].Y));
            g.DrawLines(pen, pts);
        }

        static void RefLine(Graphics g, Rectangle plot, float y, Color c, string label, Font f)
        {
            if (y < plot.Top || y > plot.Bottom) return;
            using (Pen p = new Pen(Color.FromArgb(170, c), 1.2f))
            {
                p.DashStyle = DashStyle.Dash;
                g.DrawLine(p, plot.Left, y, plot.Right, y);
            }
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(label, f, b, plot.Right + 3, y - f.Height / 2f);
        }
    }

    // Guided test for one device:
    //   1. normal scrolling, down and up: precise clicks for a set time (3/5/10 s), then the same time at the
    //      fastest speed that should still not be boosted;
    //   2. fast continuous scrolling for a set time, down and up;
    //   3. quick flicks, 10 up and 10 down.
    // Live chart, a verdict per try, a summary per step, then suggested settings you can try before applying.
    internal sealed class CalibrationForm : System.Windows.Forms.Form
    {
        const int Reps = 10;
        static readonly int[] StageMinClicks = { 2, 0, 2 };
        static readonly double[] StageSpan = { 3000, 5000, 600 };
        static readonly int[] Lengths = { 3, 5, 10 };

        readonly TrayApp app;
        readonly bool knob;
        readonly Action<Settings> applied;
        readonly Action<bool> calibrateOther; // opens the calibration for the other device (knob <-> mouse)
        Button other;
        readonly List<RunInfo>[] runs = { new List<RunInfo>(), new List<RunInfo>(), new List<RunInfo>() };
        int stage;
        Calibration.Suggestion suggestion;
        Settings suggestedSettings;
        bool appliedDone;

        // Timed sessions (steps 1 and 2): start time and collected click times per direction (index 0 = up, 1 = down).
        readonly double[] sessStart = { double.NaN, double.NaN };
        readonly List<double>[] sessTimes = { new List<double>(), new List<double>() };
        int seconds = 5;

        Label step, instr, counter, phase, hint, stepResult, notes;
        ProgressBar bar;
        ComboBox cboLength;
        Label lblLength;
        ListView tries, gestures, suggest;
        SpeedChart chart;
        TestPad pad, resultPad;
        RadioButton rbCurrent, rbSuggested;
        Button redo, next, apply, close;
        TableLayoutPanel measurePanel, resultsPanel;
        FlowLayoutPanel progressRow;
        Timer poll;

        string StageTitle(int i)
        {
            return i == 0 ? L.T("Normal scrolling") : i == 1 ? L.T("Fast continuous scrolling") : L.T(knob ? "Quick spin" : "Quick flick");
        }

        // Step 1 has two parts per direction (precise, then fastest normal), each `seconds` long.
        int SessionSec(int st) { return st == 0 ? 2 * seconds : seconds; }

        int Count(int st, int dir) { return Calibration.OfDir(runs[st], dir).Count; }
        static int Idx(int dir) { return dir > 0 ? 0 : 1; }
        bool SessionDone(int dir) { return Count(stage, dir) > 0; }

        public CalibrationForm(TrayApp app, bool knob, Action<Settings> applied, Action<bool> calibrateOther = null)
        {
            this.app = app;
            this.knob = knob;
            this.applied = applied;
            this.calibrateOther = calibrateOther;
            Text = L.T(knob ? "Calibrate the knob" : "Calibrate the mouse wheel");
            Font = L.UiFont();
            AutoScaleMode = AutoScaleMode.None;
            int em = Font.Height;
            Icon = IconArt.MakeIcon(32, true);
            StartPosition = FormStartPosition.CenterParent;
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(em * 62, work.Width - 40), Math.Min(em * 45, work.Height - 60));
            MinimumSize = new Size(em * 46, em * 32);
            BuildUi(em);
            app.Engine.Calibrating = true;
            app.Engine.TakeRuns(); // drop anything from before
            poll = new Timer();
            poll.Interval = 50;
            poll.Tick += delegate { Poll(); };
            poll.Start();
            ShowStage();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            poll.Stop();
            app.Engine.Calibrating = false;
            app.EndPreview(); // closing without Apply puts your settings back
            base.OnFormClosed(e);
        }

        public bool NoActivate; // for --render-ui
        protected override bool ShowWithoutActivation { get { return NoActivate; } }

        static ListView Table(int em, params object[] cols)
        {
            ListView v = new ListView();
            v.View = View.Details;
            v.FullRowSelect = true;
            v.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            v.Dock = DockStyle.Fill;
            v.MultiSelect = false;
            for (int i = 0; i < cols.Length; i += 2) v.Columns.Add((string)cols[i], (int)(em * (double)cols[i + 1]));
            return v;
        }

        static GroupBox Box(string title, Control inner)
        {
            GroupBox b = new GroupBox();
            b.Text = title;
            b.Dock = DockStyle.Fill;
            b.Controls.Add(inner);
            return b;
        }

        void BuildUi(int em)
        {
            step = new Label();
            step.AutoSize = true;
            step.ForeColor = SystemColors.GrayText;
            step.Margin = new Padding(0, 0, 0, 2);
            instr = new Label();
            instr.AutoSize = true;
            instr.MaximumSize = new Size(em * 58, 0);
            instr.Font = new Font(Font.FontFamily, Font.Size * 1.2f, FontStyle.Regular);
            instr.Margin = new Padding(0, 0, 0, 6);

            counter = new Label();
            counter.AutoSize = true;
            counter.Font = new Font(Font.FontFamily, Font.Size * 1.5f, FontStyle.Bold);
            bar = new ProgressBar();
            bar.Width = em * 14;
            bar.Height = em;
            bar.Margin = new Padding(12, em / 2, 12, 0);
            phase = new Label();
            phase.AutoSize = true;
            phase.Font = new Font(Font.FontFamily, Font.Size * 1.15f, FontStyle.Bold);
            phase.Margin = new Padding(0, em / 3, 12, 0);
            lblLength = new Label();
            lblLength.Text = L.T("Length:");
            lblLength.AutoSize = true;
            lblLength.Margin = new Padding(0, em / 2, 2, 0);
            cboLength = new ComboBox();
            cboLength.DropDownStyle = ComboBoxStyle.DropDownList;
            cboLength.Width = em * 5;
            cboLength.Margin = new Padding(0, em / 3, 12, 0);
            foreach (int s in Lengths) cboLength.Items.Add(L.F("{0} s", s));
            cboLength.SelectedIndex = Array.IndexOf(Lengths, seconds);
            cboLength.SelectedIndexChanged += delegate
            {
                seconds = Lengths[Math.Max(0, cboLength.SelectedIndex)];
                ResetSessions();
                ShowStage();
            };
            stepResult = new Label();
            stepResult.AutoSize = true;
            stepResult.MaximumSize = new Size(em * 34, 0);
            stepResult.Font = new Font(Font, FontStyle.Bold);
            stepResult.ForeColor = Color.FromArgb(0, 120, 60);
            stepResult.Margin = new Padding(0, em / 4, 0, 0);
            progressRow = new FlowLayoutPanel();
            progressRow.AutoSize = true;
            progressRow.WrapContents = false;
            progressRow.Controls.Add(counter);
            progressRow.Controls.Add(bar);
            progressRow.Controls.Add(phase);
            progressRow.Controls.Add(lblLength);
            progressRow.Controls.Add(cboLength);
            progressRow.Controls.Add(stepResult);

            hint = new Label();
            hint.AutoSize = true;
            hint.MaximumSize = new Size(em * 58, 0);
            hint.ForeColor = Color.FromArgb(190, 90, 0);
            hint.Margin = new Padding(0, 2, 0, 2);

            // Measuring: live chart over the list of tries, try area on the right.
            chart = new SpeedChart();
            chart.Dock = DockStyle.Fill;
            tries = Table(em, "#", 2.0, "↕", 2.0, L.T("Clicks"), 3.5, L.T("Average"), 5.5, L.T("Peak"), 4.5, L.T("Time"), 4.5, L.T("Result"), 16.0);
            pad = new TestPad();
            pad.Dock = DockStyle.Fill;
            TableLayoutPanel leftCol = new TableLayoutPanel();
            leftCol.Dock = DockStyle.Fill;
            leftCol.Margin = new Padding(0);
            leftCol.RowCount = 2;
            leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            leftCol.Controls.Add(Box(L.T("Live speed"), chart), 0, 0);
            leftCol.Controls.Add(Box(L.T("Your tries"), tries), 0, 1);
            measurePanel = new TableLayoutPanel();
            measurePanel.Dock = DockStyle.Fill;
            measurePanel.ColumnCount = 2;
            measurePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
            measurePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
            measurePanel.Controls.Add(leftCol, 0, 0);
            measurePanel.Controls.Add(Box(L.T("Try it here"), pad), 1, 0);

            // Results: two tables and notes on the left; try area with Current / Suggested on the right.
            gestures = Table(em, L.T("Step"), 12.0, L.T("Typical"), 6.0, L.T("Range"), 6.0, L.T("Peak"), 4.5, L.T("Clicks"), 4.0, L.T("Time"), 4.5);
            suggest = Table(em, L.T("Setting"), 13.0, L.T("Now"), 7.5, L.T("Suggested"), 7.5);
            notes = new Label();
            notes.AutoSize = true;
            notes.MaximumSize = new Size(em * 38, 0);
            notes.ForeColor = Color.FromArgb(190, 90, 0);
            TableLayoutPanel resLeft = new TableLayoutPanel();
            resLeft.Dock = DockStyle.Fill;
            resLeft.RowCount = 3;
            resLeft.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            resLeft.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            resLeft.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            resLeft.Controls.Add(Box(L.T("How you scroll"), gestures), 0, 0);
            resLeft.Controls.Add(Box(L.T("Suggested settings"), suggest), 0, 1);
            resLeft.Controls.Add(notes, 0, 2);

            resultPad = new TestPad();
            resultPad.Dock = DockStyle.Fill;
            rbSuggested = new RadioButton();
            rbSuggested.Text = L.T("Suggested settings");
            rbSuggested.AutoSize = true;
            rbSuggested.Checked = true;
            rbCurrent = new RadioButton();
            rbCurrent.Text = L.T("Current settings");
            rbCurrent.AutoSize = true;
            rbSuggested.CheckedChanged += delegate { UpdatePreview(); };
            FlowLayoutPanel which = new FlowLayoutPanel();
            which.AutoSize = true;
            which.Dock = DockStyle.Top;
            which.Padding = new Padding(2, 2, 2, 4);
            Label tryLbl = new Label();
            tryLbl.Text = L.T("Try:");
            tryLbl.AutoSize = true;
            tryLbl.Margin = new Padding(3, 5, 3, 0);
            which.Controls.Add(tryLbl);
            which.Controls.Add(rbSuggested);
            which.Controls.Add(rbCurrent);
            Panel tryInner = new Panel();
            tryInner.Dock = DockStyle.Fill;
            tryInner.Controls.Add(resultPad);
            tryInner.Controls.Add(which);
            resultsPanel = new TableLayoutPanel();
            resultsPanel.Dock = DockStyle.Fill;
            resultsPanel.ColumnCount = 2;
            resultsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            resultsPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            resultsPanel.Controls.Add(resLeft, 0, 0);
            resultsPanel.Controls.Add(Box(L.T("Try it here"), tryInner), 1, 0);
            resultsPanel.Visible = false;

            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Dock = DockStyle.Fill;
            buttons.AutoSize = true;
            close = MakeButton(L.T("Cancel"), delegate { Close(); });
            next = MakeButton(L.T("Skip this step"), delegate { Advance(); });
            redo = MakeButton(L.T("Redo this step"), delegate { ResetSessions(); ShowStage(); });
            apply = MakeButton(L.T(knob ? "Apply to Knob tab" : "Apply to Mouse tab"), delegate { Apply(); });
            apply.Visible = false;
            other = MakeButton(L.T(knob ? "Calibrate the mouse →" : "Calibrate the knob →"), delegate
            {
                Action<bool> open = calibrateOther;
                bool target = !knob;
                Close();
                if (open != null) open(target);
            });
            other.Visible = false;
            buttons.Controls.Add(close);
            buttons.Controls.Add(other);
            buttons.Controls.Add(apply);
            buttons.Controls.Add(next);
            buttons.Controls.Add(redo);
            CancelButton = close;

            TableLayoutPanel main = new TableLayoutPanel();
            main.Dock = DockStyle.Fill;
            main.Padding = new Padding(14, 12, 14, 8);
            main.ColumnCount = 1;
            main.RowCount = 7;
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.Controls.Add(step, 0, 0);
            main.Controls.Add(instr, 0, 1);
            main.Controls.Add(progressRow, 0, 2);
            main.Controls.Add(hint, 0, 3);
            main.Controls.Add(measurePanel, 0, 4);
            main.Controls.Add(resultsPanel, 0, 5);
            main.Controls.Add(buttons, 0, 6);
            Controls.Add(main);
        }

        Button MakeButton(string text, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Click += click;
            return b;
        }

        Profile Current { get { return app.Engine.Settings.For(knob); } }

        // Slow and fast scrolling are timed sessions; flicks are counted.
        static bool Timed(int st) { return st == 0 || st == 1; }

        // Clears the current step's results (and any session in progress).
        void ResetSessions()
        {
            runs[stage].Clear();
            ClearSessionState();
        }

        void ClearSessionState()
        {
            for (int i = 0; i < 2; i++) { sessStart[i] = double.NaN; sessTimes[i].Clear(); }
        }

        void ShowStage()
        {
            if (stage >= 3) { ShowResults(); return; }
            step.Text = L.F("Step {0} of 3 — {1}", stage + 1, StageTitle(stage));
            if (stage == 0)
                instr.Text = L.F(knob ? "Turn the knob down in two parts of {0} seconds: first precisely, one click at a time, as when you line up a line; then, when the prompt changes, as fast as you still want plain scrolling without a boost. Then the same up. The timer starts with your first click."
                                      : "Scroll down in two parts of {0} seconds: first precisely, one click at a time, as when you line up a line; then, when the prompt changes, as fast as you still want plain scrolling without a boost. Then the same up. The timer starts with your first click.", seconds);
            else if (stage == 1)
                instr.Text = L.F(knob ? "Spin the knob fast and keep going without stopping, as when you move through a long page: {0} seconds down, then {0} seconds up. The timer starts with your first click."
                                      : "Scroll fast and keep going without stopping, as when you move through a long page: {0} seconds down, then {0} seconds up. The timer starts with your first click.", seconds);
            else
                instr.Text = L.T(knob ? "Give the knob one short, quick spin — the kind you want to glide — then let go and pause. Do this 10 times up and 10 times down."
                                      : "Give the wheel one short, quick flick — the kind you want to glide — then let go and pause. Do this 10 times up and 10 times down.");
            lblLength.Visible = cboLength.Visible = Timed(stage);
            hint.Text = "";
            chart.MinSpanMs = Timed(stage) ? SessionSec(stage) * 1000 : StageSpan[stage];
            chart.SplitMs = stage == 0 ? seconds * 1000 : 0;
            chart.ResetMs = stage == 0 ? Calibration.SlowResetMs : Calibration.FastResetMs;
            chart.Profile = Current;
            chart.Done.Clear();
            chart.DoneDir.Clear();
            chart.Live = null;
            tries.Items.Clear();
            for (int i = 0; i < runs[stage].Count; i++) AddTry(i + 1, runs[stage][i]);
            UpdateProgress();
            chart.Invalidate();
        }

        void AddTry(int n, RunInfo r)
        {
            bool good;
            string verdict = Calibration.Verdict(stage, r, Current, out good);
            double avg = r.AvgSpeed;
            if (stage == 0) avg = Calibration.Pct(Calibration.SpeedSeries(Calibration.Part(r, true), Calibration.SlowResetMs), 0.5);
            else if (Timed(stage)) avg = Calibration.Pct(Calibration.SpeedSeries(r.Times, Calibration.FastResetMs), 0.5);
            ListViewItem it = new ListViewItem(n.ToString());
            it.SubItems.Add(r.Dir > 0 ? "↑" : "↓");
            it.SubItems.Add(r.Clicks.ToString());
            it.SubItems.Add(L.F("{0:0} clicks/s", avg));
            it.SubItems.Add(L.F("{0:0}", r.PeakSpeed));
            it.SubItems.Add(Calibration.Dur(r.DurationMs));
            it.SubItems.Add(verdict);
            it.ForeColor = good ? SystemColors.WindowText : Color.FromArgb(190, 90, 0);
            tries.Items.Add(it);
            it.EnsureVisible();
            if (r.Times != null) { chart.Done.Add(r.Times); chart.DoneDir.Add(Math.Sign(r.Dir)); }
        }

        string DirSummary(int dir)
        {
            List<RunInfo> l = Calibration.OfDir(runs[stage], dir);
            if (l.Count == 0) return "";
            if (stage == 0)
            {
                Calibration.Summary a = Calibration.SummarizePart(l, false), b = Calibration.SummarizePart(l, true);
                return L.F("{0} precise {1:0.0} clicks/s; fastest normal {2:0} clicks/s (up to {3:0}), {4:0} clicks",
                    L.T(dir > 0 ? "↑ Up:" : "↓ Down:"), a.SpeedTypical, b.SpeedTypical, b.SpeedHigh, a.Clicks + b.Clicks);
            }
            Calibration.Summary s = Timed(stage) ? Calibration.SummarizeSession(l) : Calibration.Summarize(l);
            return L.F("{0} typical {1:0} clicks/s ({2:0}–{3:0}), peak {4:0}, {5:0} clicks, {6}",
                L.T(dir > 0 ? "↑ Up:" : "↓ Down:"), s.SpeedTypical, s.SpeedLow, s.SpeedHigh, s.Peak, s.Clicks, Calibration.Dur(s.DurationMs));
        }

        double Elapsed(int dir)
        {
            int len = SessionSec(stage);
            if (SessionDone(dir)) return len;
            double st = sessStart[Idx(dir)];
            return double.IsNaN(st) ? 0 : Math.Min(len, (app.Engine.NowMs - st) / 1000.0);
        }

        void UpdateProgress()
        {
            bool doneStep;
            if (Timed(stage))
            {
                double up = Elapsed(1), down = Elapsed(-1);
                counter.Text = L.F("↓ {0:0.0}/{2} s   ↑ {1:0.0}/{2} s", down, up, SessionSec(stage));
                bar.Maximum = 2 * SessionSec(stage) * 10;
                bar.Value = Math.Min(bar.Maximum, (int)((up + down) * 10));
                doneStep = SessionDone(1) && SessionDone(-1);
                cboLength.Enabled = double.IsNaN(sessStart[0]) && double.IsNaN(sessStart[1]) && runs[stage].Count == 0;
            }
            else
            {
                int up = Math.Min(Count(stage, 1), Reps), down = Math.Min(Count(stage, -1), Reps);
                counter.Text = L.F("↑ {0}/{2}   ↓ {1}/{2}", up, down, Reps);
                bar.Maximum = 2 * Reps;
                bar.Value = up + down;
                doneStep = up >= Reps && down >= Reps;
            }
            UpdatePhase(doneStep);
            next.Text = doneStep ? L.T("Next →") : L.T("Skip this step");
            if (doneStep)
            {
                stepResult.Text = L.T("Step result:") + "\n" + DirSummary(1) + "\n" + DirSummary(-1);
                AcceptButton = next;
            }
            else
            {
                stepResult.Text = "";
                AcceptButton = null;
            }
        }

        // Step 1: which part to do now, for the direction in progress.
        void UpdatePhase(bool doneStep)
        {
            phase.Visible = stage == 0 && !doneStep;
            if (!phase.Visible) return;
            int dir = 0;
            for (int d = -1; d <= 1; d += 2) if (!double.IsNaN(sessStart[Idx(d)]) && !SessionDone(d)) dir = d;
            bool second = dir != 0 && Elapsed(dir) >= seconds;
            string text = dir == 0 ? L.T("First: precise, one click at a time")
                        : second ? L.T("Now: as fast as you still want it unboosted")
                        : L.T("Now: precise, one click at a time");
            if (phase.Text != text) phase.Text = text;
            phase.ForeColor = second ? Color.FromArgb(200, 100, 0) : Color.FromArgb(40, 90, 230);
        }

        void Poll()
        {
            if (stage >= 3) { app.Engine.TakeRuns(); return; }
            bool liveKnob;
            int liveDir;
            double[] live = app.Engine.LiveRunTimes(out liveKnob, out liveDir);
            if (live != null && liveKnob != knob) live = null;
            List<RunInfo> finished = app.Engine.TakeRuns();
            if (Timed(stage)) PollSession(live, liveDir, finished);
            else PollCounted(live, liveDir, finished);
        }

        void PollCounted(double[] live, int liveDir, List<RunInfo> finished)
        {
            if (!SameSeries(live, chart.Live) || chart.LiveDir != liveDir) { chart.Live = live; chart.LiveDir = liveDir; chart.Invalidate(); }
            foreach (RunInfo r in finished)
            {
                int dir = Math.Sign(r.Dir);
                if (r.Knob != knob) { WrongDevice(r); continue; }
                if (r.Clicks < StageMinClicks[stage]) { hint.Text = L.T("Too short — use at least two clicks."); continue; }
                if (Count(stage, dir) >= Reps)
                {
                    if (Count(stage, -dir) < Reps) hint.Text = L.T(dir > 0 ? "Up is done — now scroll down." : "Down is done — now scroll up.");
                    continue;
                }
                hint.Text = "";
                runs[stage].Add(r);
                AddTry(runs[stage].Count, r);
                chart.Live = null;
                chart.Invalidate();
                UpdateProgress();
            }
        }

        void WrongDevice(RunInfo r)
        {
            hint.Text = L.T(r.Knob ? "That was the knob. Please use the mouse wheel for this test." : "That was the mouse wheel. Please use the knob for this test.");
        }

        // Timed session (slow or fast): collect every click in each direction for `seconds` from the first click.
        void PollSession(double[] live, int liveDir, List<RunInfo> finished)
        {
            double now = app.Engine.NowMs;
            foreach (RunInfo r in finished)
            {
                if (r.Knob != knob) { WrongDevice(r); continue; }
                int dir = Math.Sign(r.Dir);
                if (SessionDone(dir) || r.Times == null || r.Times.Length == 0)
                {
                    if (SessionDone(dir) && !SessionDone(-dir)) hint.Text = L.T(dir > 0 ? "Up is done — now scroll down." : "Down is done — now scroll up.");
                    continue;
                }
                int i = Idx(dir);
                if (double.IsNaN(sessStart[i])) sessStart[i] = r.Times[0];
                List<double> merged = Merge(sessTimes[i], r.Times, sessStart[i] + SessionSec(stage) * 1000);
                sessTimes[i].Clear();
                sessTimes[i].AddRange(merged);
                hint.Text = "";
            }

            // The direction being scrolled right now.
            if (live != null && !SessionDone(liveDir))
            {
                int i = Idx(liveDir);
                if (double.IsNaN(sessStart[i])) sessStart[i] = live[0];
            }

            // Finish a direction once its time is up.
            for (int dir = -1; dir <= 1; dir += 2)
            {
                int i = Idx(dir);
                if (SessionDone(dir) || double.IsNaN(sessStart[i]) || now - sessStart[i] < SessionSec(stage) * 1000) continue;
                List<double> all = Merge(sessTimes[i], live != null && liveDir == dir ? live : null, sessStart[i] + SessionSec(stage) * 1000);
                if (all.Count < 2) { sessStart[i] = double.NaN; sessTimes[i].Clear(); continue; }
                // A session starts at its first click, so part two starts `seconds` after it.
                double[] times = all.ToArray();
                RunInfo session = Calibration.FromTimes(times, dir, knob);
                if (stage == 0) session.SplitMs = sessStart[i] + seconds * 1000 - times[0];
                runs[stage].Add(session);
                AddTry(runs[stage].Count, session);
                if (!SessionDone(-dir))
                    hint.Text = stage == 0
                        ? L.F(dir > 0 ? "Up is done — now down: {0} seconds precise, then {0} seconds as fast as you still want it unboosted." : "Down is done — now up: {0} seconds precise, then {0} seconds as fast as you still want it unboosted.", seconds)
                        : L.F(dir > 0 ? "Up is done — now scroll down for {0} seconds." : "Down is done — now scroll up for {0} seconds.", seconds);
                else hint.Text = "";
            }

            // Live chart: the whole session so far in the direction being scrolled.
            double[] show = null;
            int showDir = liveDir;
            if (live != null && !SessionDone(liveDir))
            {
                int i = Idx(liveDir);
                show = Merge(sessTimes[i], live, sessStart[i] + SessionSec(stage) * 1000).ToArray();
            }
            if (!SameSeries(show, chart.Live) || chart.LiveDir != showDir) { chart.Live = show; chart.LiveDir = showDir; chart.Invalidate(); }
            UpdateProgress();
        }

        // Session clicks so far plus the gesture in progress (up to `limit`), without duplicates, in time order.
        static List<double> Merge(List<double> collected, double[] live, double limit)
        {
            HashSet<double> seen = new HashSet<double>(collected);
            List<double> all = new List<double>(collected);
            if (live != null) foreach (double t in live) if (t <= limit && seen.Add(t)) all.Add(t);
            all.Sort();
            return all;
        }

        static bool SameSeries(double[] a, double[] b)
        {
            if (a == null || b == null) return a == b;
            return a.Length == b.Length && (a.Length == 0 || a[a.Length - 1] == b[b.Length - 1]);
        }

        void Advance()
        {
            ClearSessionState();
            stage++;
            ShowStage();
        }

        void ShowResults()
        {
            Profile cur = Current;
            suggestion = Calibration.Suggest(runs[0], runs[1], runs[2], cur, knob);
            Calibration.Suggestion g = suggestion;
            step.Text = L.T("Results");
            instr.Text = L.T(knob ? "Here is how you use the knob, and the settings that fit it. Try them on the right before you apply them."
                                  : "Here is how you use the mouse wheel, and the settings that fit it. Try them on the right before you apply them.");
            progressRow.Visible = false;
            measurePanel.Visible = false;
            hint.Text = "";

            gestures.Items.Clear();
            // Rows: precise and fastest normal (the two parts of step 1), fast continuous, flicks; up and down each.
            for (int j = 0; j < 8; j++)
            {
                int row = j / 2, dir = j % 2 == 0 ? 1 : -1;
                int i = Math.Max(0, row - 1);
                List<RunInfo> l = Calibration.OfDir(runs[i], dir);
                string title = row == 0 ? L.T("Precise") : row == 1 ? L.T("Fastest normal") : StageTitle(i);
                ListViewItem it = new ListViewItem(title + (dir > 0 ? "  ↑" : "  ↓"));
                if (l.Count == 0)
                {
                    it.SubItems.Add(L.T("skipped"));
                    it.ForeColor = SystemColors.GrayText;
                }
                else
                {
                    Calibration.Summary s = row <= 1 ? Calibration.SummarizePart(l, row == 1)
                                          : Timed(i) ? Calibration.SummarizeSession(l) : Calibration.Summarize(l);
                    it.SubItems.Add(L.F("{0:0} clicks/s", s.SpeedTypical));
                    it.SubItems.Add(L.F("{0:0}–{1:0}", s.SpeedLow, s.SpeedHigh));
                    it.SubItems.Add(L.F("{0:0}", s.Peak));
                    it.SubItems.Add(L.F("{0:0}", s.Clicks));
                    it.SubItems.Add(Calibration.Dur(s.DurationMs));
                }
                gestures.Items.Add(it);
            }

            suggest.Items.Clear();
            AddSuggestion(L.T("Speed boost starts at"), L.F("{0:0} clicks/s", cur.AccelStart), L.F("{0:0} clicks/s", g.AccelStart));
            AddSuggestion(L.T("Full boost at"), L.F("{0:0} clicks/s", cur.AccelFull), L.F("{0:0} clicks/s", g.AccelFull));
            AddSuggestion(L.T(knob ? "Spin needed to glide" : "Flick needed to glide"), L.F("{0:0} clicks/s", cur.GlideStart), L.F("{0:0} clicks/s", g.GlideStart));
            AddSuggestion(L.T("Clicks needed"), cur.GlideMinClicks.ToString(), g.GlideMinClicks.ToString());
            AddSuggestion(L.T(knob ? "Max spin length" : "Max flick length"), Calibration.Dur(cur.GlideMaxMs), Calibration.Dur(g.GlideMaxMs));
            AddSuggestion(L.T("Longest glide at"), L.F("{0:0} clicks/s", cur.GlideFastSpeed), L.F("{0:0} clicks/s", g.GlideFastSpeed));
            notes.Text = string.Join("\n", g.Notes.ToArray());

            suggestedSettings = BuildSuggested();
            TableLayoutPanel main = (TableLayoutPanel)resultsPanel.Parent;
            main.RowStyles[4] = new RowStyle(SizeType.Absolute, 0);
            main.RowStyles[5] = new RowStyle(SizeType.Percent, 100);
            resultsPanel.Visible = true;
            redo.Visible = false;
            next.Visible = false;
            apply.Visible = true;
            other.Visible = calibrateOther != null;
            AcceptButton = apply;
            close.Text = L.T("Close");
            UpdatePreview();
        }

        Settings BuildSuggested()
        {
            Settings s = app.SavedSettings.Clone();
            Profile p = s.For(knob);
            Calibration.Suggestion g = suggestion;
            p.AccelStart = g.AccelStart;
            p.AccelFull = g.AccelFull;
            if (runs[2].Count > 0)
            {
                p.GlideStart = g.GlideStart;
                p.GlideMinClicks = g.GlideMinClicks;
                p.GlideMaxMs = g.GlideMaxMs;
                p.GlideFastSpeed = g.GlideFastSpeed;
            }
            s.Sanitize();
            return s;
        }

        // While the results are shown, the try area uses the suggested or the current settings.
        void UpdatePreview()
        {
            if (appliedDone || suggestedSettings == null || stage < 3) return;
            app.Engine.Calibrating = false; // behave exactly as in normal use (glide on) while trying
            if (rbSuggested.Checked) app.Preview(suggestedSettings);
            else app.EndPreview();
        }

        void AddSuggestion(string name, string now, string sugg)
        {
            ListViewItem it = new ListViewItem(name);
            it.SubItems.Add(now);
            it.SubItems.Add(sugg);
            if (now != sugg) it.Font = new Font(suggest.Font, FontStyle.Bold);
            suggest.Items.Add(it);
        }

        void Apply()
        {
            app.EndPreview();
            Settings s = BuildSuggested();
            app.Apply(s);
            appliedDone = true;
            if (applied != null) applied(s);
            apply.Enabled = false;
            apply.Text = L.T("Applied ✓");
            rbSuggested.Enabled = rbCurrent.Enabled = false;
        }

        // For --render-ui: jump to a stage with sample data (and an optional live gesture).
        public void PreviewStage(int st, List<RunInfo>[] sample, double[] live, int liveDir)
        {
            poll.Stop();
            for (int i = 0; i < 3; i++) { runs[i].Clear(); if (sample != null) runs[i].AddRange(sample[i]); }
            stage = st;
            ShowStage();
            if (st < 3) { chart.Live = live; chart.LiveDir = liveDir; chart.Invalidate(); }
        }
    }
}
