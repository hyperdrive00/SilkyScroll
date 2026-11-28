using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SilkyScroll
{
    // Quick checks run with "SilkyScroll.exe --selftest | Out-String". No real input is sent.
    internal static class SelfTest
    {
        static int failures;

        static void Check(bool ok, string what)
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
            if (!ok) failures++;
        }


        public static int Run()
        {
            L.Use("en");
            System.Collections.Generic.List<string> badText = L.CheckPlaceholders();
            Check(badText.Count == 0, string.Format("all {0} Chinese texts keep their {{0}} fields{1}", L.Count,
                badText.Count == 0 ? "" : ": " + string.Join(" | ", badText.ToArray())));

            // Struct layout used by SendInput must match Windows exactly.
            int inputSize = Marshal.SizeOf(typeof(Native.INPUT));
            Check(inputSize == (IntPtr.Size == 8 ? 40 : 28), "INPUT struct size " + inputSize);

            // Boost curve: 1 below the start speed, rising, never above the top boost.
            Profile p = Profile.MouseDefaults();
            Check(Accel.Multiplier(0, p) == 1.0 && Accel.Multiplier(p.AccelStart, p) == 1.0, "no boost below start speed");
            double prev = 1, worst = 0;
            bool rising = true;
            for (double v = 0; v <= 300; v += 0.5)
            {
                double m = Accel.Multiplier(v, p);
                if (m < prev - 1e-9) rising = false;
                worst = Math.Max(worst, m);
                prev = m;
            }
            Check(rising, "boost never drops as speed rises");
            Check(worst <= p.AccelMax + 1e-9, "boost stays at or below top boost (" + worst.ToString("0.00") + " <= " + p.AccelMax + ")");
            Profile off = p.Clone(); off.AccelMax = 1;
            Check(Accel.Multiplier(50, off) == 1.0, "top boost x1 turns boost off");
            Profile lin = p.Clone(); lin.AccelStart = 10; lin.AccelFull = 50; lin.AccelMax = 5;
            Check(Math.Abs(Accel.Multiplier(30, lin) - 3.0) < 1e-9 && Math.Abs(Accel.Multiplier(20, lin) - 2.0) < 1e-9
                  && Math.Abs(Accel.Multiplier(50, lin) - 5.0) < 1e-9 && Math.Abs(Accel.Multiplier(90, lin) - 5.0) < 1e-9,
                "boost rises in a straight line: x2 at 20, x3 at 30, x5 at 50 and above (start 10, full 50, top x5)");

            // Settings: profiles round-trip, and a settings file from the earlier version carries over.
            string tmp = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest.ini");
            File.WriteAllLines(tmp, new[] { "LinesPerClick=4", "GlideMs=1870", "GlideStart=60", "KnobGlideStart=22", "CaptureAllWheels=True" });
            Settings old = Settings.LoadFrom(tmp);
            Check(old.Mouse.LinesPerClick == 4 && old.Knob.LinesPerClick == 4 && old.Mouse.GlideMs == 1870 && old.Knob.GlideMs == 1870
                  && old.Mouse.GlideStart == 60 && old.Knob.GlideStart == 22 && old.Mouse.Enabled,
                "old settings file: shared values go to both tabs, knob keeps its own glide bar");
            File.WriteAllLines(tmp, new[] { "Mouse.LinesPerClick=2.5", "Knob.LinesPerClick=7", "Knob.GlideStart=30", "Mouse.Enabled=False" });
            Settings prof = Settings.LoadFrom(tmp);
            Check(prof.Mouse.LinesPerClick == 2.5 && prof.Knob.LinesPerClick == 7 && prof.Knob.GlideStart == 30 && !prof.Mouse.Enabled && prof.Knob.Enabled,
                "per-device settings load separately");
            File.Delete(tmp);

            int lines = ScrollEngine.SystemWheelLines();

            // Mouse: slow clicks send exactly lines x 120 / Windows lines, spread over several small steps, no glide.
            Settings slowS = new Settings(); slowS.Mouse.SmoothMs = 80;
            EngineRun slow = Drive(slowS, 3, 300, 1, 600, false);
            double expect = 3 * slowS.Mouse.LinesPerClick * 120.0 / lines;
            Check(Math.Abs(slow.Total - expect) <= 1.0, string.Format("3 slow mouse clicks send {0} units (expected {1:0.#}), no glide", slow.Total, expect));
            Check(slow.Events >= 9 && slow.Max < 120, string.Format("each click is split into small steps ({0} events, largest {1})", slow.Events, slow.Max));

            // Smoothing is its own switch: off, each click lands at once (boost and glide still work).
            Settings quickS = new Settings(); quickS.Mouse.Smooth = false;
            EngineRun quick = Drive(quickS, 3, 300, 1, 600, false);
            Check(Math.Abs(quick.Total - expect) <= 1.0 && quick.Events <= 6 && quick.Max >= 0.9 * expect / 3,
                string.Format("smoothing off: each click lands at once ({0} events for 3 clicks, {1} units)", quick.Events, quick.Total));
            Settings quickGlide = new Settings(); quickGlide.Mouse.Smooth = false; quickGlide.Mouse.GlideMs = 900; quickGlide.Mouse.GlideLongMs = 900;
            EngineRun qf = Drive(quickGlide, 8, 4, -1, 1500, false);
            double qAfter = qf.LastMs - qf.LastClickMs, qGap = 0;
            lock (qf) for (int i = 1; i < qf.At.Count; i++)
                if (qf.At[i] > qf.LastClickMs && qf.At[i] < qf.LastClickMs + 400) qGap = Math.Max(qGap, qf.At[i] - qf.At[i - 1]);
            Check(qAfter > 600 && qGap < 30,
                string.Format("smoothing off: a flick still glides ({0:0} ms), smoothly from the last click (longest pause {1:0} ms)", qAfter, qGap));

            // Settings from before the switch: smoothness 0 meant "instant".
            string oldIni = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest-smooth.ini");
            File.WriteAllText(oldIni, "Mouse.SmoothMs=0\r\nKnob.SmoothMs=150\r\n");
            Settings migrated = Settings.LoadFrom(oldIni);
            File.Delete(oldIni);
            Check(!migrated.Mouse.Smooth && migrated.Mouse.SmoothMs > 0 && migrated.Knob.Smooth && migrated.Knob.SmoothMs == 150,
                "old settings: smoothness 0 becomes smoothing off (other values unchanged)");
            Check(slow.FirstMs - slow.FirstClickMs < 12,
                string.Format("without a knob profile a click starts scrolling {0:0.0} ms after it arrives (no wait for a keypad report)", slow.FirstMs - slow.FirstClickMs));
            Settings waitS = new Settings(); waitS.KnobProfile = true; waitS.KnobDevice = "VID_514C&PID_8850"; waitS.Mouse.SmoothMs = 80;
            EngineRun waited = Drive(waitS, 1, 0, 1, 300, false);
            Check(waited.FirstMs - waited.FirstClickMs < ScrollEngine.ClassifyMs + 12,
                string.Format("with a knob profile a mouse click starts {0:0.0} ms after it arrives (waits up to {1} ms for a keypad report)", waited.FirstMs - waited.FirstClickMs, ScrollEngine.ClassifyMs));

            // Knob: its own profile applies (here 6 lines per click instead of 3).
            Settings perDev = new Settings(); perDev.Knob.LinesPerClick = 6; perDev.Knob.SmoothMs = 80;
            EngineRun knobSlow3 = Drive(perDev, 3, 300, 1, 600, true);
            Check(Math.Abs(knobSlow3.Total - 2 * expect) <= 1.0, string.Format("knob clicks use the knob's own lines per click ({0} units, expected {1:0.#})", knobSlow3.Total, 2 * expect));
            Settings perDevOff = perDev.Clone(); perDevOff.KnobProfile = false;
            EngineRun knobAsMouse = Drive(perDevOff, 3, 300, 1, 600, true, false);
            Check(Math.Abs(knobAsMouse.Total - expect) <= 1.0, string.Format("without a knob profile the knob uses the mouse settings ({0} units, expected {1:0.#})", knobAsMouse.Total, expect));

            // A knob recorded as keys: its clicks are the knob at once (own settings, no waiting).
            Settings keyKnob = perDev.Clone(); keyKnob.KnobInput = "keys"; keyKnob.KnobUpKey = 0x7C; keyKnob.KnobDownKey = 0x7D; keyKnob.KnobDevice = "";
            EngineRun kk = new EngineRun();
            System.Diagnostics.Stopwatch kkClock = System.Diagnostics.Stopwatch.StartNew();
            using (ScrollEngine ke = new ScrollEngine(keyKnob, Recorder(kk, kkClock)))
            {
                for (int i = 0; i < 3; i++) { kk.LastClickMs = kkClock.Elapsed.TotalMilliseconds; ke.Click(1, false, false, true); Thread.Sleep(300); }
                Thread.Sleep(300);
            }
            Check(Math.Abs(kk.Total - 2 * expect) <= 1.0, string.Format("knob recorded as keys: its clicks use the knob's settings ({0} units, expected {1:0.#})", kk.Total, 2 * expect));
            // A knob recorded with "up" sending wheel-down: its direction is turned around.
            Settings flipKnob = perDev.Clone(); flipKnob.KnobFlip = true;
            EngineRun flipped = Drive(flipKnob, 3, 300, 1, 600, true);
            Check(Math.Abs(flipped.Total + 2 * expect) <= 1.0, string.Format("knob recorded the other way round: wheel-up notches scroll down ({0} units)", flipped.Total));

            // Smoothing off for the mouse: its notches pass through as plain 120-unit notches.
            Settings pass = new Settings(); pass.Mouse.Enabled = false;
            EngineRun passed = Drive(pass, 3, 200, -1, 300, false);
            Check(passed.Total == -360 && passed.Events == 3 && passed.Max == 120, string.Format("mouse not handled by SilkyScroll: notches pass through unchanged ({0} events, {1} units)", passed.Events, passed.Total));

            // Boost (glide off to measure it alone).
            Settings fastS = new Settings(); fastS.Mouse.SmoothMs = 80; fastS.Mouse.GlideEnabled = false;
            EngineRun fast = Drive(fastS, 12, 25, 1, 600, false);
            double plain = 12 * fastS.Mouse.LinesPerClick * 120.0 / lines;
            Check(fast.Total > plain * 1.5, string.Format("12 fast clicks are boosted ({0} units vs {1:0} without boost)", fast.Total, plain));
            Check(fast.LastMs - fast.LastClickMs < 450, string.Format("without glide, scrolling stops soon after the last click ({0:0} ms)", fast.LastMs - fast.LastClickMs));

            // Glide thresholds: mouse 60 clicks/s, knob 25 clicks/s by default; up and down alike.
            EngineRun normal = Drive(new Settings(), 12, 25, 1, 900, false);
            Check(normal.LastMs - normal.LastClickMs < 450, string.Format("mouse at 40 clicks/s does not glide (stops {0:0} ms after the last click)", normal.LastMs - normal.LastClickMs));
            Settings fixedGlide = new Settings(); fixedGlide.Mouse.GlideMs = 900; fixedGlide.Mouse.GlideLongMs = 900;
            EngineRun flick = Drive(fixedGlide, 8, 4, -1, 1500, false);
            double flickAfter = flick.LastMs - flick.LastClickMs;
            Check(flickAfter > 600 && flickAfter < 900 + 300,
                string.Format("a full-speed mouse flick glides for {0:0} ms (glide time 900 ms)", flickAfter));

            // Faster flick, longer glide: a straight line from the shortest glide at the bar to the longest at "Longest glide at".
            Profile gt = Profile.MouseDefaults(); gt.GlideStart = 100; gt.GlideFastSpeed = 200; gt.GlideMs = 400; gt.GlideLongMs = 1200;
            Check(gt.GlideTimeFor(90) == 400 && gt.GlideTimeFor(100) == 400 && gt.GlideTimeFor(150) == 800 && gt.GlideTimeFor(200) == 1200 && gt.GlideTimeFor(300) == 1200,
                "glide time: 0.4 s at the bar, 0.8 s halfway, 1.2 s at and above 'Longest glide at'");
            Settings lightS = new Settings(); lightS.Mouse = gt.Clone(); lightS.Mouse.SmoothMs = 80;
            EngineRun lightFlick = Drive(lightS, 7, 8, -1, 1700, false);   // ~125 clicks/s, just over the bar
            EngineRun hardFlick = Drive(lightS, 9, 4, -1, 1700, false);    // ~250 clicks/s, as hard as it gets
            double lightT = lightFlick.LastMs - lightFlick.LastClickMs, hardT = hardFlick.LastMs - hardFlick.LastClickMs;
            Check(hardT > lightT * 1.6 && hardT > 1000 && lightT < 800,
                string.Format("a harder flick glides longer: {0:0} ms vs {1:0} ms for a lighter one", hardT, lightT));
            Check(hardFlick.Total < 0 && Math.Abs(hardFlick.Total) > Math.Abs(lightFlick.Total) * 1.8,
                string.Format("...and farther: {0} vs {1} units", Math.Abs(hardFlick.Total), Math.Abs(lightFlick.Total)));

            // Your recorded up flicks that used to miss: the wheel slows on the last notch (17-38 ms), so the speed
            // at the last click fell under the bar (70-99). Judged by the flick's top speed, all of them glide.
            double[][] misses = {
                new double[] { 14, 10, 9, 8, 9, 11, 21 }, new double[] { 11, 9, 8, 8, 9, 11, 17 }, new double[] { 6, 8, 8, 9, 9, 12, 23 },
                new double[] { 10, 10, 8, 9, 8, 12, 25 }, new double[] { 10, 9, 8, 8, 9, 13, 38 }, new double[] { 11, 9, 8, 9, 9, 14 },
                new double[] { 12, 10, 8, 8, 10, 16 }, new double[] { 12, 8, 7, 6, 7, 7, 10, 28 }, new double[] { 12, 9, 7, 7, 8, 8, 16 },
                new double[] { 12, 9, 8, 7, 8, 9, 15 } };
            Profile yourMouse = Profile.MouseDefaults(); yourMouse.GlideStart = 100; yourMouse.GlideMinClicks = 4; yourMouse.GlideMaxMs = 110;
            int nowGlide = 0, lastClickPassed = 0;
            foreach (double[] gaps in misses)
            {
                double[] t = new double[gaps.Length + 1];
                for (int i = 0; i < gaps.Length; i++) t[i + 1] = t[i] + gaps[i];
                RunInfo f = Calibration.FromTimes(t, 1, false);
                string reason;
                if (Calibration.WouldGlide(f, yourMouse, out reason)) nowGlide++;
                if (f.ReleaseSpeed >= 100) lastClickPassed++;
            }
            Check(nowGlide == misses.Length && lastClickPassed <= 2,
                string.Format("your 10 missed up flicks: {0} glide now (judged by the speed at the last click: {1})", nowGlide, lastClickPassed));
            Settings ms100 = new Settings(); ms100.Mouse = yourMouse.Clone(); ms100.Mouse.SmoothMs = 80;
            EngineRun replay = DriveGaps(ms100, misses[4], 1, 1500);   // the slowest miss: last notch 38 ms
            Check(replay.LastMs - replay.LastClickMs > 600, string.Format("engine replay of your slowest missed flick glides ({0:0} ms)", replay.LastMs - replay.LastClickMs));
            EngineRun lightUp = Drive(new Settings(), 5, 12, 1, 1300, false);
            EngineRun lightDown = Drive(new Settings(), 5, 12, -1, 1300, false);
            Check(lightUp.LastMs - lightUp.LastClickMs > 600 && lightDown.LastMs - lightDown.LastClickMs > 600,
                string.Format("a lighter mouse flick glides both up ({0:0} ms) and down ({1:0} ms)", lightUp.LastMs - lightUp.LastClickMs, lightDown.LastMs - lightDown.LastClickMs));
            EngineRun knobFast = Drive(new Settings(), 12, 25, -1, 1300, true);
            Check(knobFast.LastMs - knobFast.LastClickMs > 600, string.Format("knob spin at 40 clicks/s glides ({0:0} ms after the last click)", knobFast.LastMs - knobFast.LastClickMs));
            EngineRun knobSlow = Drive(new Settings(), 6, 80, -1, 900, true);
            Check(knobSlow.LastMs - knobSlow.LastClickMs < 450, string.Format("slow knob turning does not glide ({0:0} ms)", knobSlow.LastMs - knobSlow.LastClickMs));

            // Gestures: a short quick knob spin glides; spinning fast for longer is continuous scrolling:
            // boost only, and it stops quickly when you stop.
            EngineRun knobFlick = Drive(new Settings(), 6, 20, 1, 1300, true);
            Check(knobFlick.LastMs - knobFlick.LastClickMs > 600, string.Format("knob: a short quick spin (6 clicks in 0.1 s) glides ({0:0} ms)", knobFlick.LastMs - knobFlick.LastClickMs));
            // The keypad listener only runs while the wheel is in use, so the first knob click after a quiet spell
            // can lose its report. It must still count toward the spin: 1 unknown + 4 knob clicks = a 5-click spin.
            EngineRun late = DriveUnsureFirst(5, 20, 1300);
            Check(late.LastMs - late.LastClickMs > 600, string.Format("knob: a spin whose first click lost its keypad report still glides ({0:0} ms)", late.LastMs - late.LastClickMs));
            EngineRun knobCont = Drive(new Settings(), 30, 25, 1, 900, true);
            double contStop = knobCont.LastMs - knobCont.LastClickMs;
            Check(contStop < 160, string.Format("knob: 0.75 s of fast continuous spinning does not glide and stops {0:0} ms after the last click", contStop));
            Check(knobCont.Total > 30 * 3 * 120.0 / lines * 1.5, string.Format("knob: continuous fast spinning is boosted ({0} units)", knobCont.Total));

            // Gesture measurement (used by calibration): one run of 5 clicks, 20 ms apart.
            RunInfo measured = MeasureOneRun(5, 20);
            Check(measured != null && measured.Clicks == 5 && Math.Abs(measured.DurationMs - 80) < 25 && measured.AvgSpeed > 35 && measured.AvgSpeed < 70,
                measured == null ? "gesture measurement: no run reported" :
                string.Format("gesture measurement: {0} clicks, {1:0} ms, {2:0} clicks/s", measured.Clicks, measured.DurationMs, measured.AvgSpeed));

            // Calibration with a knob-like sample (steady spinning).
            System.Collections.Generic.List<RunInfo>[] sample = Calibration.Sample();
            Calibration.Suggestion sug = Calibration.Suggest(sample[0], sample[1], sample[2], Profile.KnobDefaults(), true);
            Check(Calibration.OfDir(sample[2], 1).Count == 10 && Calibration.OfDir(sample[2], -1).Count == 10 && sample[0].Count == 2 && sample[1].Count == 2,
                "calibration: slow and fast are one timed session per direction, flicks 10 up + 10 down");
            Calibration.Summary precSum = Calibration.SummarizePart(sample[0], false), normSum = Calibration.SummarizePart(sample[0], true);
            Check(precSum.SpeedTypical >= 1.8 && precSum.SpeedTypical <= 3.2 && normSum.SpeedTypical >= 7 && normSum.SpeedTypical <= 10.5,
                string.Format("calibration step 1: precise clicks ({0:0.0} clicks/s) and fastest normal turning ({1:0.0} clicks/s) are measured apart", precSum.SpeedTypical, normSum.SpeedTypical));
            Check(sug.AccelStart >= 9 && sug.AccelStart <= 13 && sug.AccelStart > precSum.SpeedHigh * 1.3,
                "knob calibration: boost starts just above your fastest normal turning (" + sug.AccelStart + " clicks/s), far above precise clicks");
            bool earlyOk, tunedOk;
            Profile earlyBoost = Profile.KnobDefaults(); earlyBoost.AccelStart = 6;
            Profile tunedStart = Profile.KnobDefaults(); tunedStart.AccelStart = sug.AccelStart;
            string earlyV = Calibration.Verdict(0, sample[0][0], earlyBoost, out earlyOk), tunedV = Calibration.Verdict(0, sample[0][0], tunedStart, out tunedOk);
            Check(!earlyOk && tunedOk, "calibration step 1 verdict: boost from 6 clicks/s is too early (" + earlyV + "); the suggestion is not (" + tunedV + ")");
            Check(sug.AccelFull >= 26 && sug.AccelFull <= 36, "knob calibration: full boost at the speed you spin at (" + sug.AccelFull + " clicks/s)");
            Check(sug.GlideStart >= 33 && sug.GlideStart <= 45, "knob calibration: spin needed between continuous spinning and spins (" + sug.GlideStart + " clicks/s)");
            Check(sug.GlideMaxMs >= 200 && sug.GlideMaxMs <= 400, "knob calibration: max spin length about 2x your spins (" + sug.GlideMaxMs + " ms)");
            Check(sug.GlideMinClicks == 5, "knob calibration: clicks needed one under the shortest spins (" + sug.GlideMinClicks + ")");
            Calibration.Suggestion sugSlowUp = Calibration.Suggest(SlowUp(sample[0]), sample[1], sample[2], Profile.KnobDefaults(), true);
            Check(sugSlowUp.Notes.Count == 1, "calibration: a note when up is much slower than down (" + string.Join(" | ", sugSlowUp.Notes.ToArray()) + ")");

            // Calibration with your real knob numbers: slow 4-6 clicks/s; fast continuous ~40 clicks/s (35-55) for 5 s
            // without lifting; spins 9 clicks at 41-48 clicks/s (~170 ms). Spins are NOT faster than continuous
            // turning, so the length rule must separate them, with no warning.
            Random rnd = new Random(3);
            System.Collections.Generic.List<RunInfo> kSlow = new System.Collections.Generic.List<RunInfo>(), kCont = new System.Collections.Generic.List<RunInfo>(), kSpin = new System.Collections.Generic.List<RunInfo>();
            for (int dir = -1; dir <= 1; dir += 2)
            {
                kSlow.Add(Calibration.FromTimes(Times(5000, i => 1000 / (4 + 2 * rnd.NextDouble())), dir, true));
                kCont.Add(Calibration.FromTimes(Times(5000, i => 1000 / (35 + 20 * rnd.NextDouble())), dir, true));
                for (int k = 0; k < 10; k++) kSpin.Add(Calibration.FromTimes(Clicks(9, i => 1000 / (41 + 7 * rnd.NextDouble())), dir, true));
            }
            Calibration.Suggestion ks = Calibration.Suggest(kSlow, kCont, kSpin, Profile.KnobDefaults(), true);
            Check(ks.Notes.Count == 0, "your knob: no warning, since spins are short and continuous turning is long (" + string.Join(" | ", ks.Notes.ToArray()) + ")");
            Check(ks.GlideStart >= 31 && ks.GlideStart <= 38, "your knob: spin needed a bit under your lighter spins (" + ks.GlideStart + " clicks/s)");
            Check(ks.GlideMinClicks >= 6 && ks.GlideMinClicks <= 8, "your knob: clicks needed under your 9-click spins (" + ks.GlideMinClicks + ")");
            Check(ks.GlideMaxMs >= 250 && ks.GlideMaxMs <= 400, "your knob: max spin length about twice your spins (" + ks.GlideMaxMs + " ms)");
            Check(ks.GlideFastSpeed >= 44 && ks.GlideFastSpeed <= 50, "your knob: longest glide at your harder spins (" + ks.GlideFastSpeed + " clicks/s)");
            Profile kp = Profile.KnobDefaults();
            kp.GlideStart = ks.GlideStart; kp.GlideMinClicks = ks.GlideMinClicks; kp.GlideMaxMs = ks.GlideMaxMs; kp.GlideFastSpeed = ks.GlideFastSpeed;
            int spinsGlide = 0; bool contOk = true;
            foreach (RunInfo r in kSpin) { string reason; if (Calibration.WouldGlide(r, kp, out reason)) spinsGlide++; }
            foreach (RunInfo r in kCont) { bool ok; Calibration.Verdict(1, r, kp, out ok); contOk &= ok; }
            Check(spinsGlide >= 18 && contOk, "your knob: with the suggestion your spins glide (" + spinsGlide + " of 20) and continuous turning does not");

            // If fast scrolling comes in short bursts (finger lifted >250 ms) that are as fast as flicks but longer,
            // the suggestion tightens the length rule instead of letting those bursts glide.
            System.Collections.Generic.List<RunInfo> tCont = new System.Collections.Generic.List<RunInfo>();
            for (int dir = -1; dir <= 1; dir += 2)
                tCont.Add(Calibration.FromTimes(Times(5000, i => i % 12 == 0 ? 300 : 1000 / (44 + 4 * rnd.NextDouble())), dir, true));
            Calibration.Suggestion ts = Calibration.Suggest(kSlow, tCont, kSpin, Profile.KnobDefaults(), true);
            Check(ts.Notes.Count == 0 && ts.GlideMaxMs >= 190 && ts.GlideMaxMs <= 240,
                "bursty fast turning: max spin length tightened below the bursts (" + ts.GlideMaxMs + " ms), no warning needed");
            // If bursts are exactly like flicks, nothing can separate them: then (and only then) a warning.
            System.Collections.Generic.List<RunInfo> sameCont = new System.Collections.Generic.List<RunInfo>();
            for (int dir = -1; dir <= 1; dir += 2)
                sameCont.Add(Calibration.FromTimes(Times(5000, i => i % 9 == 0 ? 300 : 1000 / (41 + 7 * rnd.NextDouble())), dir, true));
            Calibration.Suggestion ss = Calibration.Suggest(kSlow, sameCont, kSpin, Profile.KnobDefaults(), true);
            Check(ss.Notes.Count == 1, "bursts identical to flicks: a warning with the real count (" + string.Join(" | ", ss.Notes.ToArray()) + ")");

            // Calibration with a mouse-like sample built from your recording: continuous scrolling in bursts of
            // ~80 clicks/s, flicks at 120-200 clicks/s. Full boost must follow the burst speeds, not a long average.
            System.Collections.Generic.List<RunInfo>[] ms = Calibration.MouseSample();
            Profile oldMouse = Profile.MouseDefaults(); oldMouse.AccelStart = 8; oldMouse.AccelFull = 100; oldMouse.GlideStart = 36; oldMouse.GlideMaxMs = 150;
            Calibration.Suggestion msug = Calibration.Suggest(ms[0], ms[1], ms[2], oldMouse, false);
            Check(msug.AccelStart >= 17 && msug.AccelStart <= 25, "mouse calibration: boost starts just above your fastest normal scrolling (" + msug.AccelStart + " clicks/s)");
            Check(msug.AccelFull >= 60 && msug.AccelFull <= 90, "mouse calibration: full boost at your burst speed, not the average (" + msug.AccelFull + " clicks/s)");
            Check(msug.GlideStart >= 90 && msug.GlideStart <= 115, "mouse calibration: flick needed between bursts and flicks (" + msug.GlideStart + " clicks/s)");
            Check(msug.GlideMaxMs >= 80 && msug.GlideMaxMs <= 150, "mouse calibration: max flick length about 2x your flicks (" + msug.GlideMaxMs + " ms)");
            Profile tuned = oldMouse.Clone();
            tuned.AccelStart = msug.AccelStart; tuned.AccelFull = msug.AccelFull; tuned.GlideStart = msug.GlideStart;
            tuned.GlideMinClicks = msug.GlideMinClicks; tuned.GlideMaxMs = msug.GlideMaxMs;
            bool okOld, okNew;
            Calibration.Verdict(1, ms[1][0], oldMouse, out okOld);
            Calibration.Verdict(1, ms[1][0], tuned, out okNew);
            Check(!okOld && okNew, "mouse calibration: with the old flick bar (36) continuous bursts would glide; with the suggestion they don't");
            int flicksGlide = 0;
            foreach (RunInfo f in ms[2]) { string reason; if (Calibration.WouldGlide(f, tuned, out reason)) flicksGlide++; }
            Check(flicksGlide >= 18, "mouse calibration: with the suggestion, your flicks glide (" + flicksGlide + " of 20)");

            // A fast spin carries on after the last click, then stops within the glide time.
            Settings glideS = new Settings(); glideS.Mouse.SmoothMs = 80; glideS.Mouse.GlideMs = 800; glideS.Mouse.GlideLongMs = 800; glideS.Mouse.GlideStart = 10; glideS.Mouse.GlideMaxMs = 2000;
            ScrollEngine.Trace = Environment.GetEnvironmentVariable("SILKYSCROLL_TRACE") == "1";
            EngineRun glide = Drive(glideS, 12, 25, 1, 1600, false);
            ScrollEngine.Trace = false;
            double after = glide.LastMs - glide.LastClickMs;
            Check(glide.Total > fast.Total * 1.3, string.Format("a fast spin glides on ({0} units vs {1} without glide)", glide.Total, fast.Total));
            Check(after > 500 && after < glideS.Mouse.GlideMs + 300, string.Format("the glide ends {0:0} ms after the last click (glide time {1} ms)", after, glideS.Mouse.GlideMs));

            // A click the other way brakes the glide without scrolling back.
            EngineRun brake = DriveBrake();
            Check(brake.AfterBrake == 0, "one click back stops the glide (" + brake.AfterBrake + " units after braking)");
            Check(brake.Total > 0, "braking does not scroll backwards (net " + brake.Total + ")");

            // Reversing drops what was still queued.
            EngineRun rev = DriveReverse();
            Check(rev.Total < 0, "turning back right away scrolls the other way at once (net " + rev.Total + ")");

            // Pause-while-gaming: list parsing, and a read-only look at the window in front right now.
            Settings ps = new Settings(); ps.PauseApps = "Valorant.exe, cs2;  eldenring";
            System.Collections.Generic.HashSet<string> pset = ps.PauseAppSet();
            Check(pset.Count == 3 && pset.Contains("valorant") && pset.Contains("CS2") && pset.Contains("eldenring"), "pause list parses names with or without .exe");
            Settings spaced = new Settings(); spaced.PauseApps = "Microsoft Word, notepad.exe";
            Check(spaced.PauseAppSet().Contains("microsoft word") && spaced.PauseAppSet().Contains("notepad") && spaced.PauseAppSet().Count == 2,
                "app lists keep names with spaces (\"Microsoft Word\")");
            string why;
            bool nowPaused = GameWatch.ShouldPause(new Settings(), new System.Collections.Generic.HashSet<string>(), out why);
            Console.WriteLine("      right now SilkyScroll would be " + (nowPaused ? "PAUSED (" + why + ")" : "active (no full-screen app in front)"));

            // Lightweight defaults and the install location (read-only: nothing is installed or changed).
            Settings fresh = new Settings();
            Check(!fresh.KnobProfile && fresh.For(true) == fresh.Mouse, "new users: one profile (mouse); the knob profile is opt-in");
            Check(!fresh.InstallAsked, "a new user is asked once whether to install");
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            Check(Installer.InstallDir.StartsWith(local, StringComparison.OrdinalIgnoreCase) && Installer.InstallDir.EndsWith(@"Programs\SilkyScroll"),
                "installs per user, without admin rights: " + Installer.InstallDir);
            Check(Installer.InstalledExe.EndsWith(@"Programs\SilkyScroll\SilkyScroll.exe"), "installed exe path " + Installer.InstalledExe);
            Check(!Installer.InstallDir.StartsWith(Settings.FolderPath, StringComparison.OrdinalIgnoreCase),
                "settings live apart from the program folder (uninstall keeps them)");
            Check(Installer.SamePath(@"C:\A\b\..\SilkyScroll.exe", @"c:\a\SilkyScroll.EXE") && !Installer.SamePath(@"C:\A\SilkyScroll.exe", @"C:\B\SilkyScroll.exe"),
                "path comparison ignores case and ..\\");
            // New defaults: closing the window keeps it running (the user can choose to quit instead).
            Check(fresh.CloseToTray && fresh.ActiveProfile == "", "closing the window keeps SilkyScroll running unless you choose otherwise; no profile active");
            // Settings files from before the knob profile was optional keep it on.
            string olderIni = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest-knob.ini");
            File.WriteAllText(olderIni, "Enabled=True\r\nMouse.LinesPerClick=3\r\nKnob.LinesPerClick=5\r\n");
            Settings older = Settings.LoadFrom(olderIni);
            File.WriteAllText(olderIni, "Enabled=True\r\nKnobProfile=False\r\n");
            Settings newer = Settings.LoadFrom(olderIni);
            File.Delete(olderIni);
            Check(older.KnobProfile && older.For(true).LinesPerClick == 5 && older.KnobDevice == "VID_514C&PID_8850" && !newer.KnobProfile,
                "existing settings keep their knob profile and the keypad it was made for; a saved choice is respected");

            // Recording a knob: device names, key names, what is safe to take over.
            Check(KnobInputs.IdFromDevicePath(@"\\?\HID#VID_514c&PID_8850&MI_01#7&2a1b&0&0000#{378de44c-56ef-11d1-bc8c-00a0c91405dd}") == "VID_514C&PID_8850"
                  && KnobInputs.DeviceLabel("VID_514C&PID_8850") == "USB device 514C:8850",
                "recorded knob: a device is remembered by its USB vendor and product (514C:8850)");
            Check(KnobInputs.IsSpareKey(0x7C) && KnobInputs.IsSpareKey(0x87) && !KnobInputs.IsSpareKey(0xAF) && !KnobInputs.IsSpareKey(0x26)
                  && KnobInputs.KeyName(0x7C) == "F13" && KnobInputs.KeyName(0xAF) == "VolumeUp",
                "recorded knob: F13-F24 are spare keys; volume and arrow keys get a warning");
            Settings noKnob = new Settings(), keysKnob = new Settings(), wheelKnob = new Settings();
            keysKnob.KnobProfile = true; keysKnob.KnobInput = "keys"; keysKnob.KnobUpKey = 0x7C; keysKnob.KnobDownKey = 0x7D;
            wheelKnob.KnobProfile = true; wheelKnob.KnobDevice = "VID_514C&PID_8850";
            Check(KnobInputs.Describe(noKnob) == "Not recorded yet" && KnobInputs.Describe(keysKnob) == "Keys F13 (up) and F14 (down)"
                  && KnobInputs.Describe(wheelKnob) == "Wheel notches from USB device 514C:8850",
                "recorded knob: the Knob tab says what the knob sends");
            // Profiles: only the device settings, and a round trip gives the same values.
            Settings ps1 = new Settings(); ps1.Mouse.LinesPerClick = 7.5; ps1.Mouse.Smooth = false; ps1.Knob.GlideStart = 33; ps1.Language = "zh";
            string profFile = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest-profile.ini");
            File.WriteAllText(profFile, ps1.ProfileText());
            Settings ps2 = new Settings(); ps2.Language = "en";
            bool loadedProfile = ps2.LoadProfile(profFile);
            File.WriteAllText(profFile, "Language=zh\r\nEnabled=False\r\n");
            Settings ps3 = new Settings();
            bool notAProfile = !ps3.LoadProfile(profFile);
            File.Delete(profFile);
            Check(loadedProfile && ps2.ProfileText() == ps1.ProfileText() && ps2.Language == "en" && notAProfile && ps3.Enabled,
                "profiles: mouse and knob settings round-trip; language and other options are untouched; a non-profile file is refused");
            Check(Profiles.Problem("Gaming") == null && Profiles.Problem("Work 2") == null && Profiles.Problem("") != null
                  && Profiles.Problem("a/b") != null && Profiles.Problem("CON") != null && Profiles.Problem("x.") != null,
                "profile names: normal names pass; empty, slashes, reserved names and a trailing dot are refused");
            // Profiles folder: a folder of the user's own is kept in the settings file (not in profiles); the default is "".
            Settings pf = new Settings(); pf.ProfilesFolder = @"D:\Sync\SilkyScroll profiles\";
            pf.Sanitize();
            File.WriteAllText(tmp, pf.ToText());
            Settings pf2 = Settings.LoadFrom(tmp);
            File.Delete(tmp);
            Settings pfDefault = new Settings(); pfDefault.ProfilesFolder = Profiles.DefaultFolder.ToUpperInvariant() + "\\";
            pfDefault.Sanitize();
            Check(pf2.ProfilesFolder == @"D:\Sync\SilkyScroll profiles" && !pf.ProfileText().Contains("ProfilesFolder") && pfDefault.ProfilesFolder == ""
                  && new Settings().ProfilesFolder == "" && Profiles.SameFolder(@"C:\A\b\", @"c:\a\B"),
                "profiles folder: a chosen folder is saved in the settings; the default folder is saved as \"\"; folders compare without case or a trailing \\");
            // In a folder of the user's own, only profile files are listed; moving keeps a profile whose name is taken.
            string fa = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest-a"), fb = Path.Combine(Path.GetTempPath(), "silkyscroll-selftest-b");
            foreach (string d in new[] { fa, fb }) { if (Directory.Exists(d)) Directory.Delete(d, true); Directory.CreateDirectory(d); }
            File.WriteAllText(Path.Combine(fa, "Work.ini"), ps1.ProfileText());
            File.WriteAllText(Path.Combine(fa, "Game.ini"), ps1.ProfileText());
            File.WriteAllText(Path.Combine(fa, "other app.ini"), "[Window]\r\nWidth=800\r\n");
            string hidden = Path.Combine(fa, "desktop.ini");
            File.WriteAllText(hidden, "Mouse.Enabled=True\r\n");
            File.SetAttributes(hidden, FileAttributes.Hidden | FileAttributes.System);
            File.WriteAllText(Path.Combine(fb, "Game.ini"), ps1.ProfileText());
            string listed = string.Join(",", Profiles.NamesIn(fa).ToArray());
            string stayed = string.Join(",", Profiles.Move(new[] { "Work", "Game" }, fa, fb).ToArray());
            bool moved = File.Exists(Path.Combine(fb, "Work.ini")) && !File.Exists(Path.Combine(fa, "Work.ini")) && File.Exists(Path.Combine(fa, "Game.ini"));
            File.SetAttributes(hidden, FileAttributes.Normal);
            foreach (string d in new[] { fa, fb }) Directory.Delete(d, true);
            Check(listed == "Game,Work" && stayed == "Game" && moved,
                "profiles in a chosen folder: other .ini files and desktop.ini are not listed; moving skips a name the new folder already has (listed " + listed + ", stayed " + stayed + ")");
            Check(fresh.ToText() == fresh.Clone().ToText() && ps1.ToText() != fresh.ToText(), "changed settings are detected (for the Apply button)");
            // Tooltips: long explanations are wrapped into short lines, without losing words (English and Chinese).
            string en = "Only a short, quick flick glides; scrolling fast for longer than \"Max flick length\" is continuous scrolling: boost only, and it stops when you stop.";
            string zh = "只有短促快速的拨动才会惯性滑动；快速滚动超过“拨动时长上限”视为连续滚动：只加速，停手即停。";
            string wen = Info.Wrap(en), wzh = Info.Wrap(zh);
            bool shortLines = true;
            foreach (string line in (wen + "\n" + wzh).Split('\n'))
            {
                int cols = 0;
                foreach (char ch in line) cols += ch >= 0x2E80 ? 2 : 1;
                if (cols > 61) shortLines = false;
            }
            Check(shortLines && wen.Replace("\n", " ") == en && wzh.Replace("\n", "") == zh && wen.Contains("\n") && wzh.Contains("\n"),
                "tooltips wrap long English and Chinese text into short lines without losing words");
            Settings asked = new Settings(); asked.InstallAsked = true;
            Check(!Installer.ShouldOffer(fresh, true), "never asks to install when started in the tray (start with Windows)");
            Check(!Installer.ShouldOffer(asked, false), "asks to install only once");
            Check(Installer.OldInstallDir.EndsWith(@"Programs\KnobScroll") && Installer.OldSettingsFolder.EndsWith(@"\KnobScroll")
                  && !Installer.SamePath(Installer.OldInstallDir, Installer.InstallDir) && !Installer.SamePath(Installer.OldSettingsFolder, Settings.FolderPath),
                "renamed: the old KnobScroll folders are found, and are not the new ones");
            Console.WriteLine("      old name (KnobScroll) left on this PC: " + (Installer.OldNameLeft() ? "yes" : "no"));
            Console.WriteLine("      install state: " + (Installer.IsInstalled ? "installed in " + Installer.InstallDir : "not installed")
                + (Installer.IsInstalled ? (Installer.AppRegistered() ? ", listed in Windows Settings > Apps" : ", NOT listed in Apps") : "")
                + ", start with Windows " + (Startup.IsEnabled() ? "on" : "off"));

            Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
            return failures == 0 ? 0 : 1;
        }

        sealed class EngineRun
        {
            public int Total, Events, Max, AfterBrake;
            public double LastMs, FirstMs = -1, FirstClickMs, LastClickMs, BrakeMs = double.MaxValue;
            public readonly System.Collections.Generic.List<double> At = new System.Collections.Generic.List<double>();
        }

        static ScrollEngine.WheelSender Recorder(EngineRun r, System.Diagnostics.Stopwatch clock)
        {
            return delegate(int amount, bool h)
            {
                lock (r)
                {
                    r.Total += amount; r.Events++; r.Max = Math.Max(r.Max, Math.Abs(amount));
                    r.LastMs = clock.Elapsed.TotalMilliseconds;
                    if (r.FirstMs < 0) r.FirstMs = r.LastMs;
                    r.At.Add(r.LastMs);
                    if (r.LastMs > r.BrakeMs + 30) r.AfterBrake += amount;
                }
            };
        }

        // Plays clicks with the given gaps (ms) through the engine, as the mouse would deliver them.
        static EngineRun DriveGaps(Settings s, double[] gaps, int dir, int settleMs)
        {
            EngineRun r = new EngineRun();
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            using (ScrollEngine e = new ScrollEngine(s, Recorder(r, clock)))
            {
                double start = clock.Elapsed.TotalMilliseconds, due = 0;
                for (int i = 0; i <= gaps.Length; i++)
                {
                    while (clock.Elapsed.TotalMilliseconds - start < due) Thread.SpinWait(50);
                    e.Click(dir, false);
                    r.LastClickMs = clock.Elapsed.TotalMilliseconds;
                    if (i == 0) r.FirstClickMs = r.LastClickMs;
                    if (i < gaps.Length) due += gaps[i];
                }
                Thread.Sleep(settleMs);
            }
            return r;
        }

        static EngineRun Drive(Settings s, int clicks, int gapMs, int dir, int settleMs, bool knob, bool knobProfile = true)
        {
            if (knob && knobProfile) { s.KnobProfile = true; if (s.KnobDevice.Length == 0) s.KnobDevice = "VID_514C&PID_8850"; }
            EngineRun r = new EngineRun();
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            using (ScrollEngine e = new ScrollEngine(s, Recorder(r, clock)))
            {
                for (int i = 0; i < clicks; i++)
                {
                    double t = clock.Elapsed.TotalMilliseconds;
                    e.Click(dir, false);
                    if (knob) e.NoteKnobReport(); // the keypad's report for this click
                    if (i == 0) r.FirstClickMs = t;
                    r.LastClickMs = t;
                    if (i < clicks - 1) Thread.Sleep(gapMs);
                }
                Thread.Sleep(settleMs);
            }
            return r;
        }

        static EngineRun DriveUnsureFirst(int clicks, int gapMs, int settleMs)
        {
            EngineRun r = new EngineRun();
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            Settings ks = new Settings(); ks.KnobProfile = true; ks.KnobDevice = "VID_514C&PID_8850";
            using (ScrollEngine e = new ScrollEngine(ks, Recorder(r, clock)))
            {
                for (int i = 0; i < clicks; i++)
                {
                    double t = clock.Elapsed.TotalMilliseconds;
                    e.Click(1, false, i == 0);   // first click: listener just switched on, no report
                    if (i > 0) e.NoteKnobReport();
                    if (i == 0) r.FirstClickMs = t;
                    r.LastClickMs = t;
                    if (i < clicks - 1) Thread.Sleep(gapMs);
                }
                Thread.Sleep(settleMs);
            }
            return r;
        }

        static EngineRun DriveBrake()
        {
            EngineRun r = new EngineRun();
            Settings s = new Settings(); s.Mouse.SmoothMs = 80; s.Mouse.GlideMs = 1500; s.Mouse.GlideStart = 10; s.Mouse.GlideMaxMs = 2000;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            using (ScrollEngine e = new ScrollEngine(s, Recorder(r, clock)))
            {
                for (int i = 0; i < 12; i++) { e.Click(1, false); Thread.Sleep(25); }
                Thread.Sleep(300);                       // glide is running now
                lock (r) r.BrakeMs = clock.Elapsed.TotalMilliseconds;
                e.Click(-1, false);                      // brake
                Thread.Sleep(600);
            }
            return r;
        }

        // The same slow tries, with every up try at half speed.
        // Click times: n clicks with the given gaps, or as many as fit in a time span.
        static double[] Clicks(int n, Func<int, double> gapMs)
        {
            double[] t = new double[n];
            for (int i = 1; i < n; i++) t[i] = t[i - 1] + gapMs(i);
            return t;
        }

        static double[] Times(double spanMs, Func<int, double> gapMs)
        {
            System.Collections.Generic.List<double> t = new System.Collections.Generic.List<double>();
            double x = 0;
            for (int i = 0; x <= spanMs; i++) { t.Add(x); x += gapMs(i + 1); }
            return t.ToArray();
        }

        // The same slow sessions, with the up session at half speed (click gaps doubled).
        static System.Collections.Generic.List<RunInfo> SlowUp(System.Collections.Generic.List<RunInfo> runs)
        {
            System.Collections.Generic.List<RunInfo> l = new System.Collections.Generic.List<RunInfo>();
            foreach (RunInfo r in runs)
            {
                if (r.Dir < 0) { l.Add(r); continue; }
                double[] t = new double[r.Times.Length];
                for (int i = 0; i < t.Length; i++) t[i] = r.Times[0] + (r.Times[i] - r.Times[0]) * 2;
                RunInfo slowed = Calibration.FromTimes(t, r.Dir, r.Knob);
                slowed.SplitMs = r.SplitMs * 2;
                l.Add(slowed);
            }
            return l;
        }

        static RunInfo MeasureOneRun(int clicks, int gapMs)
        {
            using (ScrollEngine e = new ScrollEngine(new Settings(), delegate(int a, bool h) { }))
            {
                e.Calibrating = true;
                for (int i = 0; i < clicks; i++) { e.Click(-1, false); if (i < clicks - 1) Thread.Sleep(gapMs); }
                Thread.Sleep(900); // a run ends after 600 ms without clicks while calibrating
                System.Collections.Generic.List<RunInfo> runs = e.TakeRuns();
                return runs.Count == 1 ? runs[0] : null;
            }
        }

        static EngineRun DriveReverse()
        {
            EngineRun r = new EngineRun();
            Settings s = new Settings();
            s.Mouse.SmoothMs = 300;
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            using (ScrollEngine e = new ScrollEngine(s, Recorder(r, clock)))
            {
                e.Click(1, false);
                Thread.Sleep(10);
                e.Click(-1, false);
                Thread.Sleep(1400);
            }
            return r;
        }
    }
}
