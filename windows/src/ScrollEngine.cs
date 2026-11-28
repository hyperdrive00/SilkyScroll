using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SilkyScroll
{
    internal static class Accel
    {
        // Scroll multiplier for a turning speed in clicks per second:
        // 1 up to AccelStart, then a straight line up to AccelMax at AccelFull, then flat.
        public static double Multiplier(double clicksPerSec, Profile p)
        {
            if (p.AccelMax <= 1 || clicksPerSec <= p.AccelStart) return 1.0;
            double x = (clicksPerSec - p.AccelStart) / Math.Max(1.0, p.AccelFull - p.AccelStart);
            if (x > 1) x = 1;
            return 1.0 + (p.AccelMax - 1.0) * x;
        }
    }

    // One finished gesture (a run of clicks in one direction), used by the calibration window.
    internal sealed class RunInfo
    {
        public bool Knob;
        public int Dir, Clicks;
        public double DurationMs, AvgSpeed, PeakSpeed, ReleaseSpeed;
        public double GlideSpeed; // top speed during the gesture, as the engine measures it: what the glide rule uses
        public double[] Times; // click times (ms) for the live chart
        public double SplitMs; // two-part session (calibration step 1): part two starts this long after the first click; 0 = one part
    }

    // What the settings window shows about a device's last scroll.
    internal sealed class DeviceStats
    {
        public double Speed, Peak, Multiplier, Lines, AtMs = -1e9, GlideAtMs = -1e9, GlideLines, GlideMs, RunMs;
        public int RunClicks, Dir;
        public bool Braked, Classic;
        public string Target = "";
    }

    // Turns wheel/knob clicks into scrolling.
    //  - Each click is first classified as knob or mouse (the keypad sends its own raw report with every
    //    knob click; a click with no keypad report within ClassifyMs is the mouse). That device's Profile applies.
    //  - Each click adds a distance (lines per click x speed boost), sent as many small wheel events that
    //    ease out over SmoothMs.
    //  - Glide: when a fast flick stops, scrolling carries on at the on-screen speed and slows to a stop over
    //    GlideMs. A click the other way stops it; more clicks the same way add to it.
    internal sealed class ScrollEngine : IDisposable
    {
        public static readonly IntPtr Signature = new IntPtr(0x4B4E4F42); // marks wheel events we inject ("KNOB")
        public static bool Trace;                                          // self-test diagnostics
        public delegate void WheelSender(int amount, bool horizontal);

        const double TickMs = 8.0;        // about 125 updates per second while scrolling
        const double VelocityTauMs = 60;  // smoothing of the measured on-screen scrolling speed
        public const double ClassifyMs = 8; // how long a click waits for the keypad's report

        struct Pending
        {
            public double T;
            public int Dir;
            public bool Sideways, Classic;
            public bool FromKnobKey; // one of the knob's recorded keys: certainly the knob
            public bool Unsure; // the keypad listener was just switched on, so this click's own report may have been missed
            public string Target;
        }

        readonly object gate = new object();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly WheelSender sender;
        readonly Thread thread;
        readonly Queue<Pending> pending = new Queue<Pending>();
        readonly Dictionary<uint, string> pidNames = new Dictionary<uint, string>();
        volatile bool running = true;
        volatile Settings settings;
        volatile HashSet<string> classicApps;

        // Motion still to send. Sign follows Windows: + = up (or right for sideways).
        double smoothRemaining;   // wheel units (120 = one classic notch)
        double smoothCarry;       // fraction of a unit not sent yet
        int notchRemaining;       // whole notches for apps in the classic list
        double notchCarry;        // glide distance not yet a whole notch (classic apps)
        int passNotches;          // notches of a device whose smoothing is off, passed through as they are
        bool horizontal;
        double emitVel;           // measured scrolling speed actually sent, wheel units per ms (signed)
        double peakVel;           // highest recent |emitVel| in this run, fading over ~150 ms: the "cruising" speed
        int curSmoothMs = 120;    // smoothing time of the device that clicked last

        // The current run of clicks (same device, same direction, no long pause).
        double lastClickMs = -1e9;
        int lastDir;
        bool runKnob;
        bool runGuessed;          // the run's first click had no device yet; the next sure click decides it
        bool lastSureKnob;        // device of the last click whose device was known
        double speed;
        int runClicks;
        int lastSign;
        bool lastClassic;
        double runStartMs;
        double runPeakSpeed;      // top speed in this run: a flick slows down on its last notch, so judge it by its top
        bool runOpen;             // a run is in progress (not yet reported)
        bool settling;            // continuous fast scrolling just stopped: finish the leftover quickly
        readonly List<double> runTimes = new List<double>(); // click times of the current run (for gesture stats)
        readonly Queue<RunInfo> finishedRuns = new Queue<RunInfo>();

        // Calibration: report every finished gesture, keep runs together across longer pauses, never glide.
        public volatile bool Calibrating;
        const double CalibrationGapMs = 600;

        // Glide. Speed falls as v0 * (1 - t/T)^2 and reaches zero at T = GlideMs.
        bool glideArmed;
        bool gliding;
        bool glideClassic;
        double glideStartMs, glideV0, glideT, glideLenMs;

        // Knob detection
        double lastKnobReportMs = -1e9;

        public readonly DeviceStats MouseStats = new DeviceStats();
        public readonly DeviceStats KnobStats = new DeviceStats();
        public volatile bool Paused;          // a game is in front; hooks are removed meanwhile
        public double KnobSeenMs = -1e9;      // last time the keypad reported (for the Knob tab)
        public bool Gliding { get { return gliding; } }
        public bool GlidingKnob { get { return runKnob; } }

        public ScrollEngine(Settings s, WheelSender send)
        {
            settings = s;
            classicApps = s.ClassicAppSet();
            sender = send ?? SendWheel;
            if (!timerOptOut) { Native.KeepTimerResolution(); timerOptOut = true; }
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "SilkyScroll engine";
            thread.Priority = ThreadPriority.AboveNormal;
            thread.Start();
        }

        public Settings Settings
        {
            get { return settings; }
            set { classicApps = value.ClassicAppSet(); settings = value; }
        }

        public double NowMs { get { return clock.Elapsed.TotalMilliseconds; } }

        public DeviceStats StatsFor(bool knob) { return knob ? KnobStats : MouseStats; }

        // ---------- input (called from the hook thread; kept short) ----------

        // One wheel or knob click. dir: +1 = scroll up, -1 = scroll down.
        // deviceUnsure: the knob listener was off until this click (it only runs while the wheel is in use).
        // fromKnobKey: the click came from one of the knob's recorded keys.
        public void Click(int dir, bool sideways, bool deviceUnsure = false, bool fromKnobKey = false)
        {
            Pending c = new Pending();
            c.T = NowMs;
            c.Dir = dir;
            c.Sideways = sideways;
            c.Unsure = deviceUnsure;
            c.FromKnobKey = fromKnobKey;
            c.Target = "";
            HashSet<string> classicSet = classicApps;
            if (classicSet.Count > 0)
            {
                c.Target = TargetProcess();
                c.Classic = classicSet.Contains(c.Target);
            }
            lock (gate) pending.Enqueue(c);
            wake.Set();
        }

        // The keypad just sent a report. Called from the raw-input listener.
        public void NoteKnobReport()
        {
            double now = NowMs;
            lock (gate) lastKnobReportMs = now;
            KnobSeenMs = now;
            wake.Set();
        }

        // A knob key was pressed (for the "Knob recognized" line).
        public void NoteKnobSeen() { KnobSeenMs = NowMs; }

        public void Halt()
        {
            lock (gate)
            {
                pending.Clear();
                StopAll();
                passNotches = 0;
                speed = 0; runClicks = 0; runOpen = false;
            }
        }

        // Finished gestures since the last call (only collected while Calibrating).
        public List<RunInfo> TakeRuns()
        {
            List<RunInfo> list = new List<RunInfo>();
            lock (gate) { while (finishedRuns.Count > 0) list.Add(finishedRuns.Dequeue()); }
            return list;
        }

        double RunGapMs(Settings s) { return Calibrating ? CalibrationGapMs : s.ResetGapMs; }

        // Click times of the gesture in progress (null if none), for the calibration live chart.
        public double[] LiveRunTimes(out bool knob, out int dir)
        {
            lock (gate)
            {
                knob = runKnob;
                dir = lastDir;
                return runOpen && runTimes.Count > 0 ? runTimes.ToArray() : null;
            }
        }

        // Reports the run that just ended (caller holds the lock).
        void FinishRun()
        {
            runOpen = false;
            if (!Calibrating || runTimes.Count == 0) return;
            RunInfo r = new RunInfo();
            r.Knob = runKnob;
            r.Dir = lastDir;
            r.Clicks = runTimes.Count;
            r.DurationMs = runTimes[runTimes.Count - 1] - runTimes[0];
            r.AvgSpeed = r.Clicks >= 2 && r.DurationMs > 0 ? (r.Clicks - 1) * 1000.0 / r.DurationMs : 0;
            double peak = r.AvgSpeed;
            for (int i = 3; i < runTimes.Count; i++)
            {
                double span = runTimes[i] - runTimes[i - 3];
                if (span > 0) peak = Math.Max(peak, 3000.0 / Math.Max(span, 1));
            }
            r.PeakSpeed = peak;
            r.ReleaseSpeed = speed;
            r.GlideSpeed = runPeakSpeed;
            r.Times = runTimes.ToArray();
            if (finishedRuns.Count > 200) finishedRuns.Dequeue();
            finishedRuns.Enqueue(r);
        }

        // ---------- processing (engine thread, under the lock) ----------

        void ProcessPending(double now, Settings s)
        {
            while (pending.Count > 0)
            {
                Pending c = pending.Peek();
                // Without a knob every click is the mouse: no waiting. A knob that sends its own wheel notches is
                // told apart by its device's report; a knob that sends keys is known at once.
                bool separate = s.KnobProfile;
                bool wheelKnob = separate && s.KnobInput == "wheel" && s.KnobDevice.Length > 0;
                bool knob = separate && (c.FromKnobKey || (wheelKnob && lastKnobReportMs >= c.T - 2));
                if (wheelKnob && !knob && now - c.T < ClassifyMs) break; // wait a little longer for the knob's report
                pending.Dequeue();
                // The first click after a quiet spell may have lost its knob report: assume the device used last;
                // the next click (whose report does arrive) settles it without splitting the run.
                bool guessed = wheelKnob && !knob && c.Unsure;
                if (guessed) knob = lastSureKnob;
                if (knob && !c.FromKnobKey && s.KnobFlip) c.Dir = -c.Dir; // recorded: turning "up" sends wheel-down
                ProcessClick(c, knob, guessed, s);
            }
        }

        void ProcessClick(Pending c, bool knob, bool guessed, Settings s)
        {
            if (!guessed) lastSureKnob = knob;
            Profile p = s.For(knob);
            DeviceStats st = StatsFor(knob);

            if (!p.Enabled)
            {
                passNotches += c.Dir; // smoothing off for this device: one plain notch, as it came in
                return;
            }

            int sign = p.Reverse ? -c.Dir : c.Dir;
            if (c.Sideways) sign = -sign; // "up" scrolls left, "down" scrolls right

            // A click against a running glide only brakes it.
            if (gliding && (Math.Sign(glideV0) != sign || c.Sideways != horizontal))
            {
                if (runOpen) FinishRun();
                StopAll();
                speed = 0; runClicks = 0;
                lastClickMs = c.T; lastDir = c.Dir; runKnob = knob; runGuessed = guessed;
                st.Braked = true; st.AtMs = c.T;
                return;
            }

            double gap = c.T - lastClickMs;
            bool sameRun = c.Dir == lastDir && (knob == runKnob || runGuessed) && gap <= RunGapMs(s);
            if (!sameRun)
            {
                if (runOpen) FinishRun();
                speed = 0;
            }
            else
            {
                double instant = 1000.0 / Math.Max(gap, 2.0);
                speed = speed <= 0 ? instant : speed * 0.6 + instant * 0.4;
            }
            runClicks = sameRun ? runClicks + 1 : 1;
            runGuessed = sameRun ? runGuessed && guessed : guessed;
            if (runClicks == 1) { peakVel = 0; runStartMs = c.T; runTimes.Clear(); runPeakSpeed = 0; }
            runPeakSpeed = Math.Max(runPeakSpeed, speed);
            if (runTimes.Count < 500) runTimes.Add(c.T);
            runOpen = true;
            settling = false;
            runKnob = knob;
            lastClickMs = c.T;
            lastDir = c.Dir;

            double mult = Accel.Multiplier(speed, p);
            double lines = p.LinesPerClick * mult;
            double units = lines * 120.0 / SystemWheelLines();

            // A change of direction or axis drops whatever was still queued, so reversing feels instant.
            bool cancel = c.Sideways != horizontal
                || (smoothRemaining != 0 && Math.Sign(smoothRemaining) != sign)
                || (notchRemaining != 0 && Math.Sign(notchRemaining) != sign)
                || (smoothCarry != 0 && Math.Sign(smoothCarry) != sign);
            if (cancel) StopAll();
            horizontal = c.Sideways;
            curSmoothMs = p.Smooth ? p.SmoothMs : 0; // 0: the whole click lands on the next step

            if (c.Classic) notchRemaining += sign * Math.Max(1, (int)Math.Round(units / 120.0));
            else smoothRemaining += sign * units;

            lastSign = sign;
            lastClassic = c.Classic;
            // Only a short burst is a flick. Once the run lasts longer than GlideMaxMs it is continuous
            // scrolling: boost only, and it stops when you stop.
            glideArmed = p.GlideEnabled && !Calibrating
                && runClicks >= p.GlideMinClicks && runPeakSpeed >= p.GlideStart
                && c.T - runStartMs <= p.GlideMaxMs;

            st.Speed = speed; st.Peak = runPeakSpeed; st.Multiplier = mult; st.Lines = lines; st.AtMs = c.T;
            st.RunClicks = runClicks; st.Dir = c.Dir; st.Braked = false; st.Classic = c.Classic; st.Target = c.Target ?? "";
            st.RunMs = c.T - runStartMs;
        }

        void StopAll()
        {
            smoothRemaining = 0; smoothCarry = 0; notchRemaining = 0; notchCarry = 0;
            gliding = false; glideArmed = false; peakVel = 0;
        }

        // How long without a click counts as "the flick stopped": a bit under two click intervals.
        double StopGapMs()
        {
            double interval = speed > 0 ? 1000.0 / speed : 100;
            return Math.Min(Math.Max(interval * 1.8, 20), 120);
        }

        // Starts a glide once a fast flick has stopped.
        void MaybeLaunchGlide(double now, Settings s)
        {
            if (!glideArmed || pending.Count > 0 || now - lastClickMs < StopGapMs()) return;
            glideArmed = false;
            Profile p = s.For(runKnob);
            if (!p.Enabled || !p.GlideEnabled) return;

            // Faster flick, longer glide. Start at the speed the page was cruising at during the flick (times
            // GlideStrength), and fold in what the last clicks still had to scroll, so the motion carries on
            // instead of stacking a second push.
            double T = p.GlideTimeFor(runPeakSpeed);
            double moving = Math.Max(peakVel, Math.Abs(emitVel)) * p.GlideStrength / 100.0; // units per ms
            double v0 = lastSign * (moving + 3.0 * Math.Abs(smoothRemaining) / T);
            smoothRemaining = 0;
            if (gliding)
            {
                double cur = GlideSpeedAt(now - glideStartMs);
                if (Math.Abs(cur) > Math.Abs(v0)) v0 = cur;
            }
            if (Trace) Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "      [trace] glide at +{0:0} ms after last click: speed {1:0} c/s, now {2:0.00} u/ms, peak {3:0.00} u/ms, v0 {4:0.00} u/ms",
                now - lastClickMs, speed, emitVel, peakVel, v0));
            bool wasGliding = gliding;
            gliding = true;
            glideClassic = lastClassic;
            glideV0 = v0;
            glideLenMs = T;
            glideStartMs = now;
            glideT = 0;
            // Quick (unsmoothed) clicks: nothing has moved since the last click landed. Start the glide where the
            // next click would have landed, so the page carries straight on instead of pausing first.
            if (curSmoothMs <= 0 && !wasGliding && speed > 0)
            {
                double due = lastClickMs + ClassifyMs + 1000.0 / speed;
                if (due < now) glideStartMs = Math.Max(due, now - 60);
            }
            DeviceStats st = StatsFor(runKnob);
            st.GlideLines = Math.Abs(v0) * T / 3.0 / 120.0 * SystemWheelLines();
            st.GlideAtMs = now;
            st.GlideMs = T;
        }

        double GlideSpeedAt(double t)
        {
            if (t >= glideLenMs) return 0;
            double r = 1 - t / glideLenMs;
            return glideV0 * r * r;
        }

        double GlideDistanceAt(double t)
        {
            if (t >= glideLenMs) t = glideLenMs;
            double r = 1 - t / glideLenMs;
            return glideV0 * glideLenMs / 3.0 * (1 - r * r * r);
        }

        // The 1 ms timer resolution (smooth 8 ms steps) is only requested while something is moving or about to;
        // when the engine is idle it is released, so the system keeps its normal, power-saving timer.
        bool fineTimer;
        static bool timerOptOut;
        void FineTimer(bool on)
        {
            if (on == fineTimer) return;
            if (on) Native.timeBeginPeriod(1); else Native.timeEndPeriod(1);
            fineTimer = on;
        }

        void Run()
        {
            try
            {
                double last = NowMs;
                while (running)
                {
                    double now = NowMs;
                    Settings s = settings;
                    int waitMs = int.MinValue; // MinValue = there is motion to send now
                    lock (gate)
                    {
                        ProcessPending(now, s);
                        MaybeLaunchGlide(now, s);
                        // Continuous fast scrolling that stopped without a glide: finish the leftover quickly,
                        // so the page stops when you stop.
                        if (!settling && !gliding && !glideArmed && runOpen && pending.Count == 0 && runClicks >= 3
                            && now - lastClickMs >= StopGapMs() && speed > s.For(runKnob).AccelStart)
                            settling = true;
                        if (runOpen && pending.Count == 0 && now - lastClickMs > RunGapMs(s)) FinishRun();
                        bool active = smoothRemaining != 0 || notchRemaining != 0 || passNotches != 0 || gliding;
                        if (!active)
                        {
                            double until = double.MaxValue;
                            if (pending.Count > 0) until = pending.Peek().T + ClassifyMs;
                            if (glideArmed) until = Math.Min(until, lastClickMs + StopGapMs());
                            if (runOpen) until = Math.Min(until, lastClickMs + RunGapMs(s) + 1);
                            if (!glideArmed) emitVel = 0;
                            waitMs = until == double.MaxValue ? Timeout.Infinite : (int)Math.Max(1, Math.Ceiling(until - now));
                        }
                    }
                    if (waitMs != int.MinValue)
                    {
                        FineTimer(waitMs != Timeout.Infinite); // short waits (a click or glide due) stay precise
                        wake.WaitOne(waitMs);
                        if (!running) break;
                        last = NowMs - TickMs; // the first step goes out right away
                        continue;
                    }

                    FineTimer(true);
                    double dt = now - last;
                    if (dt < 0.25) { wake.WaitOne(1); continue; } // woken right after a tick: nothing to send yet
                    dt = Math.Min(dt, 50.0);
                    last = now;
                    int sendNotch = 0, sendSmooth = 0, sendPass = 0;
                    bool horiz;
                    double nextDue = double.MaxValue;
                    lock (gate)
                    {
                        horiz = horizontal;
                        double units = 0;

                        if (passNotches != 0) { sendPass = passNotches * 120; passNotches = 0; }

                        if (smoothRemaining != 0)
                        {
                            // Ease out: each tick sends a share of what is left, so ~95% is sent within SmoothMs.
                            double tau = (settling ? Math.Min(curSmoothMs, 24) : curSmoothMs) / 3.0;
                            double step = tau <= 0 ? smoothRemaining : smoothRemaining * (1.0 - Math.Exp(-dt / tau));
                            if (Math.Abs(smoothRemaining - step) < 1.0) step = smoothRemaining;
                            smoothRemaining -= step;
                            units += step;
                        }

                        if (gliding)
                        {
                            double t = now - glideStartMs;
                            double d = GlideDistanceAt(t) - GlideDistanceAt(glideT);
                            glideT = t;
                            if (t >= glideLenMs) gliding = false;
                            if (glideClassic)
                            {
                                notchCarry += d;
                                while (Math.Abs(notchCarry) >= 120) { int n = Math.Sign(notchCarry); notchRemaining += n; notchCarry -= n * 120; }
                            }
                            else units += d;
                        }

                        if (notchRemaining != 0)
                        {
                            int n = Math.Sign(notchRemaining);
                            notchRemaining -= n;
                            sendNotch = n * 120;
                        }

                        double want = units + smoothCarry;
                        sendSmooth = (int)Math.Truncate(want);
                        smoothCarry = want - sendSmooth;
                        double a = 1.0 - Math.Exp(-dt / VelocityTauMs);
                        emitVel += a * ((sendSmooth + sendNotch) / dt - emitVel);
                        if (!gliding) peakVel = Math.Max(peakVel * Math.Exp(-dt / 150.0), Math.Abs(emitVel));
                        if (pending.Count > 0) nextDue = pending.Peek().T + ClassifyMs;
                    }
                    try
                    {
                        if (sendPass != 0) sender(sendPass, false);
                        if (sendNotch != 0) sender(sendNotch, horiz);
                        if (sendSmooth != 0) sender(sendSmooth, horiz);
                    }
                    catch { }
                    // Wait for the next tick (or a pending click falling due). Always at least 1 ms, so the
                    // loop never spins; a new click or keypad report wakes it early.
                    double after = NowMs;
                    double wait = Math.Min(TickMs - (after - now), nextDue - after);
                    wake.WaitOne(Math.Max(1, (int)Math.Ceiling(wait)));
                }
            }
            finally { FineTimer(false); }
        }

        static readonly int InputSize = Marshal.SizeOf(typeof(Native.INPUT));

        static void SendWheel(int amount, bool horizontal)
        {
            Native.INPUT[] input = new Native.INPUT[1];
            input[0].type = Native.INPUT_MOUSE;
            input[0].u.mi.dwFlags = horizontal ? Native.MOUSEEVENTF_HWHEEL : Native.MOUSEEVENTF_WHEEL;
            input[0].u.mi.mouseData = unchecked((uint)amount);
            input[0].u.mi.dwExtraInfo = Signature;
            Native.SendInput(1, input, InputSize);
        }

        // Lines Windows scrolls per wheel notch (Settings > Mouse). Defaults to 3 when set to "one screen".
        public static int SystemWheelLines()
        {
            int v;
            if (Native.SystemParametersInfo(Native.SPI_GETWHEELSCROLLLINES, 0, out v, 0) && v > 0 && v <= 100) return v;
            return 3;
        }

        // Process name of the window under the mouse pointer (where Windows delivers the wheel).
        string TargetProcess()
        {
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return "";
            IntPtr w = Native.WindowFromPoint(p);
            if (w == IntPtr.Zero) return "";
            IntPtr root = Native.GetAncestor(w, Native.GA_ROOT);
            if (root != IntPtr.Zero) w = root;
            uint pid;
            Native.GetWindowThreadProcessId(w, out pid);
            string name;
            lock (pidNames) { if (pidNames.TryGetValue(pid, out name)) return name; }
            name = "";
            IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h != IntPtr.Zero)
            {
                try
                {
                    StringBuilder sb = new StringBuilder(1024);
                    int len = sb.Capacity;
                    if (Native.QueryFullProcessImageName(h, 0, sb, ref len)) name = Path.GetFileNameWithoutExtension(sb.ToString());
                }
                finally { Native.CloseHandle(h); }
            }
            lock (pidNames)
            {
                if (pidNames.Count > 256) pidNames.Clear();
                pidNames[pid] = name;
            }
            return name;
        }

        public void Dispose()
        {
            running = false;
            wake.Set();
            thread.Join(500);
        }
    }
}
