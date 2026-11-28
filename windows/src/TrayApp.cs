using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace SilkyScroll
{
    // Tray icon, settings window, saving. Runs on the UI thread.
    // Kept light: the settings window only exists while it is open, and memory is handed back to Windows
    // after startup and whenever the window closes.
    internal sealed class TrayApp : ApplicationContext
    {
        public readonly ScrollEngine Engine;
        public InputHooks Hooks { get { return hooks; } }
        readonly InputHooks hooks;
        readonly NotifyIcon tray;
        readonly ToolStripMenuItem statusItem, enabledItem, startupItem, settingsItem, exitItem, profileItem;
        readonly Control invoker;
        readonly Timer saveTimer;
        readonly Timer gameTimer;
        readonly Timer trimTimer;
        Icon iconOn, iconOff;
        SettingsForm form;
        System.Collections.Generic.HashSet<string> pauseApps;
        string pauseReason = "";

        readonly bool preview;

        // preview: no tray icon, no hooks, nothing saved (used by --render-ui to draw the window into images).
        public TrayApp(ScrollEngine engine, InputHooks hooks, bool showSettings, bool preview = false)
        {
            Engine = engine;
            Profiles.CustomFolder = engine.Settings.ProfilesFolder;
            this.hooks = hooks;
            this.preview = preview;
            invoker = new Control();
            invoker.CreateControl();

            int sz = SystemInformation.SmallIconSize.Width;
            iconOn = IconArt.MakeIcon(sz, true);
            iconOff = IconArt.MakeIcon(sz, false);

            // Right-click menu: what it is doing now, open settings, quick on/off, start with Windows, exit.
            ContextMenuStrip menu = new ContextMenuStrip();
            statusItem = new ToolStripMenuItem();
            statusItem.Enabled = false;
            settingsItem = new ToolStripMenuItem();
            settingsItem.Font = new Font(settingsItem.Font, FontStyle.Bold);
            settingsItem.Click += delegate { ShowSettings(); };
            enabledItem = new ToolStripMenuItem();
            enabledItem.Click += delegate { ToggleEnabled(); };
            startupItem = new ToolStripMenuItem();
            startupItem.Click += delegate { ToggleStartup(); };
            profileItem = new ToolStripMenuItem();
            profileItem.DropDownItems.Add(new ToolStripMenuItem("…")); // filled when the menu opens
            exitItem = new ToolStripMenuItem();
            exitItem.Click += delegate { Exit(); };
            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(settingsItem);
            menu.Items.Add(enabledItem);
            menu.Items.Add(profileItem);
            menu.Items.Add(startupItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);
            menu.Opening += delegate { UpdateTray(); FillProfileMenu(); };

            tray = new NotifyIcon();
            tray.ContextMenuStrip = menu;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) ShowSettings(); };
            tray.Visible = !preview;

            saveTimer = new Timer();
            saveTimer.Interval = 600;
            saveTimer.Tick += delegate { saveTimer.Stop(); SaveNow(); };

            trimTimer = new Timer();
            trimTimer.Tick += delegate { trimTimer.Stop(); TrimMemory(); };

            // Pause while gaming: checked once per second (a cheap look at the window in front).
            pauseApps = engine.Settings.PauseAppSet();
            gameTimer = new Timer();
            gameTimer.Interval = 1000;
            gameTimer.Tick += delegate { CheckGame(); };
            if (!preview)
            {
                gameTimer.Start();
                CheckGame();
            }

            UpdateTray();
            if (showSettings) ShowSettings();
            else TrimSoon(3000);
        }

        // ---- memory ----

        void TrimSoon(int ms)
        {
            if (preview) return;
            trimTimer.Stop();
            trimTimer.Interval = ms;
            trimTimer.Start();
        }

        // Frees what the settings window used and lets Windows take back pages that are not in use.
        static void TrimMemory()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            try { Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1)); } catch { }
        }

        // ---- pause while gaming ----

        void CheckGame()
        {
            string reason;
            bool pause = false;
            try { pause = GameWatch.ShouldPause(Engine.Settings, pauseApps, out reason); }
            catch { reason = ""; }
            pauseReason = pause ? reason : "";
            if (pause == Engine.Paused) return;
            Engine.Paused = pause;
            if (pause) Engine.Halt();
            if (hooks != null) hooks.Reconfigure(); // removes the hooks completely while paused
            UpdateTray();
        }

        // ---- settings ----

        // Try settings without saving them (calibration results). EndPreview puts the saved settings back.
        Settings beforePreview;
        public bool Previewing { get { return beforePreview != null; } }
        public Settings SavedSettings { get { return beforePreview ?? Engine.Settings; } }

        public void Preview(Settings s)
        {
            if (beforePreview == null) beforePreview = Engine.Settings;
            Engine.Settings = s;
            if (hooks != null) hooks.Reconfigure();
        }

        public void EndPreview()
        {
            if (beforePreview == null) return;
            Engine.Settings = beforePreview;
            beforePreview = null;
            if (hooks != null) hooks.Reconfigure();
        }

        public void Apply(Settings s)
        {
            beforePreview = null;
            Engine.Settings = s;
            Profiles.CustomFolder = s.ProfilesFolder;
            pauseApps = s.PauseAppSet();
            if (hooks != null) hooks.Reconfigure();
            UpdateTray();
            saveTimer.Stop();
            saveTimer.Start();
        }

        public bool SkipSave; // set while uninstalling with "delete my settings"

        public void SaveNow()
        {
            saveTimer.Stop();
            if (preview || SkipSave) return;
            try { SavedSettings.Save(); }
            catch (Exception ex) { tray.ShowBalloonTip(4000, "SilkyScroll", L.T("Could not save settings: ") + ex.Message, ToolTipIcon.Warning); }
        }

        void ToggleEnabled()
        {
            Settings s = SavedSettings.Clone();
            s.Enabled = !s.Enabled;
            Apply(s);
            if (form != null && !form.IsDisposed) form.LoadFromSettings(s);
        }

        // ---- saved profiles ----

        // Loads a saved profile's mouse and knob settings. False if it could not be read.
        public bool LoadProfile(string name)
        {
            Settings s = SavedSettings.Clone();
            if (!Profiles.Load(name, s)) return false;
            s.ActiveProfile = name;
            Apply(s);
            if (form != null && !form.IsDisposed) form.LoadFromSettings(s);
            return true;
        }

        void FillProfileMenu()
        {
            profileItem.Text = L.T("Profile");
            profileItem.DropDownItems.Clear();
            Settings s = SavedSettings;
            System.Collections.Generic.List<string> names = Profiles.Names();
            foreach (string name in names)
            {
                string n = name;
                ToolStripMenuItem it = new ToolStripMenuItem(n);
                it.Checked = string.Equals(n, s.ActiveProfile, StringComparison.OrdinalIgnoreCase);
                it.Click += delegate
                {
                    if (!LoadProfile(n)) tray.ShowBalloonTip(4000, "SilkyScroll", L.F("Could not load the profile \"{0}\".", n), ToolTipIcon.Warning);
                };
                profileItem.DropDownItems.Add(it);
            }
            if (names.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem(L.T("No saved profiles yet"));
                none.Enabled = false;
                profileItem.DropDownItems.Add(none);
            }
            profileItem.DropDownItems.Add(new ToolStripSeparator());
            ToolStripMenuItem manage = new ToolStripMenuItem(L.T("Manage profiles…"));
            manage.Click += delegate { ShowSettings(); if (form != null) form.SelectProfilesTab(); };
            profileItem.DropDownItems.Add(manage);
        }

        void ToggleStartup()
        {
            try { Startup.Set(!Startup.IsEnabled()); }
            catch (Exception ex) { tray.ShowBalloonTip(4000, "SilkyScroll", L.T("Could not change the startup setting: ") + ex.Message, ToolTipIcon.Warning); }
            UpdateTray();
            if (form != null && !form.IsDisposed) form.LoadFromSettings(SavedSettings);
        }

        void UpdateTray()
        {
            Settings s = Engine.Settings;
            bool paused = Engine.Paused;
            tray.Icon = s.Enabled && !paused ? iconOn : iconOff;
            bool knob = s.KnobProfile && s.Knob.Enabled;
            string mode = s.Mouse.Enabled && knob ? L.T("mouse + knob") : s.Mouse.Enabled ? L.T("mouse") : knob ? L.T("knob") : L.T("nothing selected");
            string state = !s.Enabled ? L.T("off") : paused ? L.F("paused ({0})", pauseReason) : L.F("on ({0})", mode);
            string text = "SilkyScroll – " + state;
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
            statusItem.Text = text;
            settingsItem.Text = L.T("Settings…");
            enabledItem.Text = L.T("SilkyScroll on");
            enabledItem.Checked = s.Enabled;
            startupItem.Text = L.T("Start with Windows");
            bool startup = false;
            try { startup = Startup.IsEnabled(); } catch { }
            startupItem.Checked = startup;
            exitItem.Text = L.T("Exit");
            profileItem.Text = L.T("Profile");
        }

        public string StatusText()
        {
            Settings s = Engine.Settings;
            if (!s.Enabled) return L.T("SilkyScroll is off: the mouse wheel and the knob work as usual.");
            if (Engine.Paused) return L.F("Paused while {0}. Nothing is hooked; it resumes when you switch away.", pauseReason);
            if (hooks != null && hooks.LastError.Length > 0) return hooks.LastError;
            if (!s.CatchWheel) return L.T("SilkyScroll handles neither the mouse wheel nor the knob (see their tabs).");
            return L.T("Running. Closing this window keeps SilkyScroll in the tray.");
        }

        // ---- settings window ----

        // Rebuilds the settings window (after a language change) at the same place and tab.
        bool reopening;

        public void ReopenSettings(SettingsForm old)
        {
            invoker.BeginInvoke((MethodInvoker)delegate
            {
                Point loc = old.Location;
                int tab = old.CurrentTab;
                reopening = true;
                try { old.Close(); }
                finally { reopening = false; }
                UpdateTray();
                NewForm();
                form.StartPosition = FormStartPosition.Manual;
                form.Location = loc;
                form.SelectTab(tab);
                ShowSettings();
            });
        }

        void NewForm()
        {
            SettingsForm created = new SettingsForm(this);
            created.FormClosed += delegate
            {
                if (form == created) form = null;
                if (!reopening && !preview) AfterWindowClosed();
                TrimSoon(2000); // give the window's memory back once it is gone
            };
            form = created;
        }

        // Closing the window either quits (if chosen) or keeps running in the tray; the first time, say so once.
        void AfterWindowClosed()
        {
            if (exiting) return;
            Settings s = SavedSettings;
            if (!s.CloseToTray) { Exit(); return; }
            if (!s.TrayHintShown)
            {
                tray.ShowBalloonTip(8000, "SilkyScroll",
                    L.T("SilkyScroll keeps running here in the tray, so scrolling stays smooth. Right-click the icon to quit, or choose in Settings → General what closing the window does."),
                    ToolTipIcon.Info);
                Settings c = s.Clone();
                c.TrayHintShown = true;
                Apply(c);
            }
        }

        public void ShowSettings()
        {
            trimTimer.Stop();
            if (form == null || form.IsDisposed) NewForm();
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
            form.BringToFront();
        }

        // Called by a second copy of the app that was started while this one runs.
        public void ShowSettingsFromAnyThread()
        {
            try { invoker.BeginInvoke((MethodInvoker)ShowSettings); } catch (InvalidOperationException) { }
        }

        // Called by the installer (or uninstaller) to close this copy.
        public void ExitFromAnyThread()
        {
            try { invoker.BeginInvoke((MethodInvoker)Exit); } catch (InvalidOperationException) { }
        }

        bool exiting;

        public void Exit()
        {
            if (exiting) return;
            exiting = true;
            if (form != null && !form.IsDisposed)
            {
                form.Close();
                if (form != null && !form.IsDisposed && form.Visible) { exiting = false; return; } // "Keep editing" was chosen
            }
            SaveNow();
            tray.Visible = false;
            ExitThread();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tray.Visible = false;
                tray.Dispose();
                iconOn.Dispose();
                iconOff.Dispose();
                saveTimer.Dispose();
                gameTimer.Dispose();
                trimTimer.Dispose();
                invoker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
