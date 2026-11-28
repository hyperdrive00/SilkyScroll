using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace SilkyScroll
{
    // One thing the knob sent while recording: a wheel notch (with its direction) or a key, and the device it came from.
    internal sealed class RecordedInput
    {
        public bool IsKey;
        public string Device = "";
        public int Sign;   // wheel: +1 = wheel up, -1 = wheel down
        public int Vk;     // key: virtual-key code

        public static RecordedInput Wheel(string device, int sign) { RecordedInput r = new RecordedInput(); r.Device = device; r.Sign = sign; return r; }
        public static RecordedInput Key(string device, int vk) { RecordedInput r = new RecordedInput(); r.IsKey = true; r.Device = device; r.Vk = vk; return r; }

        public string Signature { get { return (IsKey ? "K" + Vk : "W" + Sign) + "@" + Device; } }

        public string Describe()
        {
            string what = IsKey ? L.F("key {0}", KnobInputs.KeyName(Vk)) : L.T(Sign > 0 ? "wheel up" : "wheel down");
            return L.F("{0} from {1}", what, KnobInputs.DeviceLabel(Device));
        }
    }

    internal static class KnobInputs
    {
        static readonly Regex VidPid = new Regex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);

        // "\\?\HID#VID_514C&PID_8850&MI_01#..." -> "VID_514C&PID_8850". Other devices keep their own name.
        public static string IdFromDevicePath(string path)
        {
            Match m = VidPid.Match(path ?? "");
            if (m.Success) return ("VID_" + m.Groups[1].Value + "&PID_" + m.Groups[2].Value).ToUpperInvariant();
            return (path ?? "").Trim();
        }

        // "VID_514C&PID_8850" -> "USB device 514C:8850".
        public static string DeviceLabel(string id)
        {
            Match m = VidPid.Match(id ?? "");
            if (m.Success) return L.F("USB device {0}:{1}", m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value.ToUpperInvariant());
            return string.IsNullOrEmpty(id) ? L.T("an unknown device") : L.T("a built-in device");
        }

        public static string KeyName(int vk)
        {
            string n = ((Keys)vk).ToString();
            return n == vk.ToString() ? "0x" + vk.ToString("X2") : n;
        }

        // Keys a normal keyboard doesn't have (F13-F24) are safe to take over. Any other key would also scroll when
        // pressed on the keyboard, so the recorder says so.
        public static bool IsSpareKey(int vk) { return vk >= 0x7C && vk <= 0x87; }

        // What the settings say the knob sends, in a few words.
        public static string Describe(Settings s)
        {
            if (s.KnobInput == "keys" && (s.KnobUpKey != 0 || s.KnobDownKey != 0))
                return L.F("Keys {0} (up) and {1} (down)", KeyName(s.KnobUpKey), KeyName(s.KnobDownKey));
            if (s.KnobInput == "wheel" && s.KnobDevice.Length > 0)
                return L.F("Wheel notches from {0}", DeviceLabel(s.KnobDevice));
            return L.T("Not recorded yet");
        }
    }

    // Record the knob: turn it up, then down. SilkyScroll only listens; it never changes the knob or the keypad's
    // own software.
    internal sealed class KnobRecordDialog : SimpleDialog
    {
        readonly InputHooks hooks;
        readonly Label stepLabel, detail, warning;
        readonly Button use, again;
        readonly Timer timer = new Timer();
        readonly List<RecordedInput> got = new List<RecordedInput>();
        RecordedInput up, down;
        int step; // 0 = up, 1 = down, 2 = done
        DateTime lastInput = DateTime.MinValue;

        // The result, once "Use this" is clicked.
        public string ResultInput = "wheel", ResultDevice = "";
        public bool ResultFlip;
        public int ResultUp, ResultDown;

        public KnobRecordDialog(InputHooks hooks) : base(L.T("Record the knob"))
        {
            this.hooks = hooks;
            StartPosition = FormStartPosition.CenterParent;
            stepLabel = AddText("", true);
            detail = AddText("");
            warning = AddText("");
            warning.ForeColor = Color.FromArgb(190, 90, 0);
            AddText(L.T("Use only the knob while recording. SilkyScroll only listens: it doesn't change the knob or the keypad's own software."), false, true);
            Button cancel = AddButton(L.T("Cancel"), DialogResult.Cancel);
            again = AddButton(L.T("Record again"), DialogResult.None);
            again.Click += delegate { Restart(); };
            use = AddButton(L.T("Use this"), DialogResult.OK);
            CancelButton = cancel;
            AcceptButton = use;
            timer.Interval = 100;
            timer.Tick += delegate { Tick(); };
            Shown += delegate { hooks.StartRecording(OnInput); timer.Start(); };
            FormClosed += delegate { timer.Stop(); hooks.StopRecording(); };
            Restart();
        }

        void Restart()
        {
            got.Clear();
            up = down = null;
            step = 0;
            ShowStep();
        }

        void ShowStep()
        {
            stepLabel.Text = step == 0 ? L.T("1. Turn the knob a few clicks in the direction that should scroll up.")
                           : step == 1 ? L.T("2. Now turn it a few clicks the other way (to scroll down).")
                           : L.T("Done.");
            if (step < 2) detail.Text = L.T("Waiting for the knob…");
            if (step < 2) warning.Text = "";
            use.Enabled = step == 2 && warning.Tag == null;
            again.Enabled = step > 0 || got.Count > 0;
        }

        // On the hook thread: hand over to the window.
        void OnInput(RecordedInput r)
        {
            try { BeginInvoke((MethodInvoker)delegate { Add(r); }); } catch (InvalidOperationException) { }
        }

        void Add(RecordedInput r)
        {
            if (step >= 2) return;
            got.Add(r);
            lastInput = DateTime.Now;
            detail.Text = L.F("Got: {0} ({1}×)", r.Describe(), got.Count);
            again.Enabled = true;
        }

        // A step is done once the knob has sent at least two things and then stayed still for a moment.
        void Tick()
        {
            if (step >= 2 || got.Count < 2 || (DateTime.Now - lastInput).TotalMilliseconds < 700) return;
            RecordedInput most = Most(got);
            got.Clear();
            if (step == 0) { up = most; step = 1; ShowStep(); return; }
            down = most;
            step = 2;
            Finish();
        }

        static RecordedInput Most(List<RecordedInput> list)
        {
            Dictionary<string, int> n = new Dictionary<string, int>();
            RecordedInput best = list[0];
            int bestCount = 0;
            foreach (RecordedInput r in list)
            {
                int c;
                n.TryGetValue(r.Signature, out c);
                n[r.Signature] = ++c;
                if (c > bestCount) { bestCount = c; best = r; }
            }
            return best;
        }

        void Finish()
        {
            warning.Tag = null;
            string problem = null;
            if (up.IsKey != down.IsKey) problem = L.T("Up and down sent different kinds of input. Please record again and use only the knob.");
            else if (!up.IsKey && up.Device != down.Device) problem = L.T("Up and down came from different devices. Please record again and use only the knob.");
            else if (!up.IsKey && up.Sign == down.Sign) problem = L.T("Both directions sent the same wheel direction, so SilkyScroll can't tell them apart.");
            else if (up.IsKey && up.Vk == down.Vk) problem = L.T("Both directions sent the same key, so SilkyScroll can't tell them apart.");

            detail.Text = L.F("Up: {0}\nDown: {1}", up.Describe(), down.Describe());
            if (problem != null)
            {
                warning.Text = problem;
                warning.Tag = "bad";
            }
            else if (up.IsKey && (!KnobInputs.IsSpareKey(up.Vk) || !KnobInputs.IsSpareKey(down.Vk)))
            {
                warning.Text = L.F("While the knob is on, {0} and {1} also scroll when you press them on any keyboard, because Windows can't tell keyboards apart in time. To avoid that, set the knob to keys you don't use (for example F13 and F14) in the keypad's own software, then record again.",
                    KnobInputs.KeyName(up.Vk), KnobInputs.KeyName(down.Vk));
            }
            else warning.Text = "";

            if (problem == null)
            {
                ResultInput = up.IsKey ? "keys" : "wheel";
                ResultDevice = up.Device;
                ResultFlip = !up.IsKey && up.Sign < 0;
                ResultUp = up.IsKey ? up.Vk : 0;
                ResultDown = up.IsKey ? down.Vk : 0;
            }
            ShowStep();
        }
    }
}
