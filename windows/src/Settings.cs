using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace SilkyScroll
{
    // Scrolling behaviour for one device (the mouse or the knob).
    internal sealed class Profile
    {
        public bool Enabled = true;          // smooth this device at all; off = its notches pass through unchanged

        // Scrolling
        public double LinesPerClick = 3.0;   // lines scrolled by one slow click
        public bool Smooth = true;           // spread each click over SmoothMs; off = each click lands at once
                                             // (boost and glide work either way, and a glide is always smooth)
        public int SmoothMs = 120;           // time over which one click is spread out
        public bool Reverse = false;

        // Speed boost: 1x up to AccelStart, rising in a straight line to AccelMax at AccelFull, then flat.
        public double AccelStart = 8.0;      // clicks per second where the boost begins
        public double AccelFull = 100.0;     // clicks per second where the top boost is reached
        public double AccelMax = 6.0;        // top boost (1 = off)
        public int AccelStrength = 50;       // no longer used (older curve); kept so old settings files load

        // Glide after a short, fast flick. Continuous fast scrolling (longer than GlideMaxMs) never glides.
        public bool GlideEnabled = true;
        public double GlideStart = 60.0;     // clicks per second at release
        public int GlideMinClicks = 4;       // quick clicks in a row
        public int GlideMaxMs = 150;         // a burst longer than this is continuous scrolling, not a flick
        public int GlideMs = 600;            // glide time for a flick just over the bar (shortest glide)
        public int GlideLongMs = 1800;       // glide time for your fastest flicks (longest glide)
        public double GlideFastSpeed = 200;  // clicks per second where the longest glide is reached
        public int GlideStrength = 100;      // % of the on-screen speed at release that the glide starts with

        // Faster flick, longer glide: a straight line from GlideMs at the bar to GlideLongMs at GlideFastSpeed.
        public double GlideTimeFor(double clicksPerSec)
        {
            double span = Math.Max(1.0, GlideFastSpeed - GlideStart);
            double x = (clicksPerSec - GlideStart) / span;
            if (x < 0) x = 0;
            if (x > 1) x = 1;
            return GlideMs + (GlideLongMs - GlideMs) * x;
        }

        public static Profile MouseDefaults() { return new Profile(); }

        // The knob tops out near 60 clicks/s and a quick turn takes longer than a wheel flick,
        // so it gets a lower glide bar, a lower full-boost speed, and a longer flick window.
        public static Profile KnobDefaults()
        {
            Profile p = new Profile();
            p.AccelFull = 45;
            p.GlideStart = 25;
            p.GlideMinClicks = 5;
            p.GlideMaxMs = 300;
            p.GlideFastSpeed = 60;
            return p;
        }

        public Profile Clone() { return (Profile)MemberwiseClone(); }

        public void Sanitize()
        {
            LinesPerClick = Settings.Clamp(LinesPerClick, 0.25, 50);
            SmoothMs = (int)Settings.Clamp(SmoothMs, 10, 1000);
            AccelStrength = (int)Settings.Clamp(AccelStrength, 0, 100);
            AccelStart = Settings.Clamp(AccelStart, 1, 300);
            AccelFull = Settings.Clamp(AccelFull, AccelStart + 1, 500);
            AccelMax = Settings.Clamp(AccelMax, 1, 50);
            GlideMaxMs = (int)Settings.Clamp(GlideMaxMs, 20, 3000);
            GlideStart = Settings.Clamp(GlideStart, 3, 500);
            GlideMinClicks = (int)Settings.Clamp(GlideMinClicks, 2, 50);
            GlideMs = (int)Settings.Clamp(GlideMs, 100, 5000);
            GlideLongMs = (int)Settings.Clamp(GlideLongMs, GlideMs, 8000);
            GlideFastSpeed = Settings.Clamp(GlideFastSpeed, GlideStart + 1, 1000);
            GlideStrength = (int)Settings.Clamp(GlideStrength, 5, 150);
        }
    }

    // All user settings, saved to %APPDATA%\SilkyScroll\settings.ini as key=value lines
    // (profile values as "Mouse.LinesPerClick=3" and "Knob.LinesPerClick=3").
    // The engine reads one Settings object at a time; the UI edits a copy and swaps it in.
    internal sealed class Settings
    {
        public bool Enabled = true;
        public string Language = "auto";     // "auto" (follow Windows), "en" or "zh"
        public Profile Mouse = Profile.MouseDefaults();
        public Profile Knob = Profile.KnobDefaults();

        public int ResetGapMs = 250;         // a pause longer than this starts a new run (speed estimate resets)
        public bool ShiftHorizontal = false; // hold Shift to scroll sideways


        public string ClassicApps = "";      // comma-separated process names that get whole notches

        // Pause while gaming: all hooks are removed while one of these is in front
        public bool PauseInFullscreen = true;
        public string PauseApps = "";

        public bool InstallAsked = false;    // the "install SilkyScroll?" question was answered once

        // Most people only need the mouse settings. With KnobProfile on ("I use a scroll knob"), a knob gets its own
        // settings. What the knob sends is recorded in Settings > Knob > Record: either wheel notches from its own
        // device (KnobInput "wheel", KnobDevice "VID_xxxx&PID_xxxx", KnobFlip when turning up sends wheel-down)
        // or two keys (KnobInput "keys", KnobUpKey / KnobDownKey are virtual-key codes).
        public bool KnobProfile = false;
        public string KnobInput = "wheel";
        public string KnobDevice = "";
        public bool KnobFlip = false;
        public int KnobUpKey = 0;
        public int KnobDownKey = 0;
        public string ActiveProfile = "";    // the saved profile loaded or saved last ("" = none)
        public string ProfilesFolder = "";   // where profiles are kept: set by saving one in another folder ("" = %APPDATA%\SilkyScroll\profiles)

        // Closing the settings window: keep running in the tray (scrolling stays smooth) or quit.
        public bool CloseToTray = true;
        public bool TrayHintShown = false;   // told once that closing the window keeps it running

        public Profile For(bool knob) { return knob && KnobProfile ? Knob : Mouse; }

        // Wheel notches are caught when a device SilkyScroll handles is turned on.
        public bool CatchWheel { get { return Mouse.Enabled || (KnobProfile && Knob.Enabled); } }

        public Settings Clone()
        {
            Settings c = (Settings)MemberwiseClone();
            c.Mouse = Mouse.Clone();
            c.Knob = Knob.Clone();
            return c;
        }

        public static string FolderPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SilkyScroll"); }
        }
        public static string FilePath { get { return Path.Combine(FolderPath, "settings.ini"); } }
        public static bool Exists { get { return File.Exists(FilePath); } }

        // Until they are moved over, the settings of the app's earlier name (KnobScroll) are used.
        public static Settings Load()
        {
            if (!File.Exists(FilePath))
            {
                string old = Path.Combine(Installer.OldSettingsFolder, "settings.ini");
                if (File.Exists(old)) return LoadFrom(old);
            }
            return LoadFrom(FilePath);
        }

        public static Settings LoadFrom(string path)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(path)) return s;
                Dictionary<string, string> kv = ReadKv(path);
                Apply(s, kv, "");
                // Settings from before the knob profile was optional: keep using it, with the keypad it was made for.
                if (!kv.ContainsKey("KnobProfile")) s.KnobProfile = true;
                if (s.KnobProfile && !kv.ContainsKey("KnobDevice") && !kv.ContainsKey("KnobInput")) s.KnobDevice = "VID_514C&PID_8850";
                bool hasProfiles = false;
                foreach (string k in kv.Keys) if (k.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase)) { hasProfiles = true; break; }
                if (hasProfiles)
                {
                    Apply(s.Mouse, kv, "Mouse.");
                    Apply(s.Knob, kv, "Knob.");
                    MigrateSmooth(s.Mouse, kv, "Mouse.");
                    MigrateSmooth(s.Knob, kv, "Knob.");
                }
                else
                {
                    // Settings from the earlier one-profile version: the old values apply to both devices.
                    Apply(s.Mouse, kv, "");
                    Apply(s.Knob, kv, "");
                    string v;
                    if (kv.TryGetValue("KnobGlideStart", out v)) TrySet(s.Knob, "GlideStart", v);
                    else s.Knob.GlideStart = Profile.KnobDefaults().GlideStart;
                    if (kv.TryGetValue("KnobGlideMinClicks", out v)) TrySet(s.Knob, "GlideMinClicks", v);
                    else s.Knob.GlideMinClicks = Profile.KnobDefaults().GlideMinClicks;
                    if (kv.TryGetValue("CaptureAllWheels", out v)) s.Mouse.Enabled = v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1";
                    MigrateSmooth(s.Mouse, kv, "");
                    MigrateSmooth(s.Knob, kv, "");
                }
            }
            catch { /* unreadable file: use defaults */ }
            s.Sanitize();
            return s;
        }

        // Before "Smooth" was its own switch, smoothness 0 meant "instant".
        static Dictionary<string, string> ReadKv(string path)
        {
            Dictionary<string, string> kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                int eq = line.IndexOf('=');
                if (eq > 0) kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return kv;
        }

        // ---- saved profiles: just the Mouse.* and Knob.* values, in the same format on Windows and Mac ----

        public string ProfileText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# SilkyScroll profile (mouse and knob settings). Works on Windows and Mac.");
            Write(sb, Mouse, "Mouse.");
            Write(sb, Knob, "Knob.");
            return sb.ToString();
        }

        // Replaces the mouse and knob settings with those in a profile file. False if the file holds none.
        public bool LoadProfile(string path)
        {
            Dictionary<string, string> kv = ReadKv(path);
            bool any = false;
            foreach (string k in kv.Keys)
                if (k.StartsWith("Mouse.", StringComparison.OrdinalIgnoreCase) || k.StartsWith("Knob.", StringComparison.OrdinalIgnoreCase)) { any = true; break; }
            if (!any) return false;
            Profile m = Profile.MouseDefaults(), kn = Profile.KnobDefaults();
            Apply(m, kv, "Mouse.");
            Apply(kn, kv, "Knob.");
            MigrateSmooth(m, kv, "Mouse.");
            MigrateSmooth(kn, kv, "Knob.");
            Mouse = m;
            Knob = kn;
            Sanitize();
            return true;
        }

        static void MigrateSmooth(Profile p, Dictionary<string, string> kv, string prefix)
        {
            if (kv.ContainsKey(prefix + "Smooth") || p.SmoothMs > 0) return;
            p.Smooth = false;
            p.SmoothMs = Profile.MouseDefaults().SmoothMs;
        }

        public void Save()
        {
            Directory.CreateDirectory(FolderPath);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, ToText(), Encoding.UTF8);
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
        }

        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# SilkyScroll settings. Edit in the app, or here while the app is closed.");
            Write(sb, this, "");
            Write(sb, Mouse, "Mouse.");
            Write(sb, Knob, "Knob.");
            return sb.ToString();
        }

        public void Sanitize()
        {
            if (Mouse == null) Mouse = Profile.MouseDefaults();
            if (Knob == null) Knob = Profile.KnobDefaults();
            Mouse.Sanitize();
            Knob.Sanitize();
            ResetGapMs = (int)Clamp(ResetGapMs, 50, 2000);
            if (ClassicApps == null) ClassicApps = "";
            if (PauseApps == null) PauseApps = "";
            if (ActiveProfile == null) ActiveProfile = "";
            try { ProfilesFolder = string.IsNullOrWhiteSpace(ProfilesFolder) ? "" : Profiles.SettingFor(ProfilesFolder.Trim()); }
            catch { ProfilesFolder = ""; } // not a usable path: back to the default folder
            if (KnobInput != "keys") KnobInput = "wheel";
            if (KnobDevice == null) KnobDevice = "";
            KnobDevice = KnobDevice.Trim();
            KnobUpKey = (int)Clamp(KnobUpKey, 0, 254);
            KnobDownKey = (int)Clamp(KnobDownKey, 0, 254);
            if (Language != "en" && Language != "zh") Language = "auto";
        }

        public HashSet<string> ClassicAppSet() { return NameSet(ClassicApps); }
        public HashSet<string> PauseAppSet() { return NameSet(PauseApps); }

        static HashSet<string> NameSet(string list)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (list ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string p = part.Trim();
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) p = p.Substring(0, p.Length - 4);
                if (p.Length > 0) set.Add(p);
            }
            return set;
        }

        internal static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v)) return lo;
            return v < lo ? lo : v > hi ? hi : v;
        }

        // ---- key=value persistence for plain public fields ----

        static IEnumerable<FieldInfo> PlainFields(object o)
        {
            foreach (FieldInfo f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.FieldType == typeof(bool) || f.FieldType == typeof(int) || f.FieldType == typeof(double) || f.FieldType == typeof(string))
                    yield return f;
        }

        static void Apply(object target, Dictionary<string, string> kv, string prefix)
        {
            foreach (FieldInfo f in PlainFields(target))
            {
                string v;
                if (kv.TryGetValue(prefix + f.Name, out v)) TrySet(target, f.Name, v);
            }
        }

        static void TrySet(object target, string field, string v)
        {
            FieldInfo f = target.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (f == null) return;
            try
            {
                object val;
                if (f.FieldType == typeof(bool)) val = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
                else if (f.FieldType == typeof(int)) val = (int)Math.Round(double.Parse(v, CultureInfo.InvariantCulture));
                else if (f.FieldType == typeof(double)) val = double.Parse(v, CultureInfo.InvariantCulture);
                else val = v;
                f.SetValue(target, val);
            }
            catch { /* keep the default for a bad value */ }
        }

        static void Write(StringBuilder sb, object o, string prefix)
        {
            foreach (FieldInfo f in PlainFields(o))
            {
                object v = f.GetValue(o);
                string text = v is IFormattable ? ((IFormattable)v).ToString(null, CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture);
                sb.Append(prefix).Append(f.Name).Append('=').AppendLine(text);
            }
        }
    }
}
