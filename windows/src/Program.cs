using System;
using System.Threading;
using System.Windows.Forms;

namespace SilkyScroll
{
    internal static class Program
    {
        // --render-ui --defaults: pictures for the docs (default settings, no personal paths).
        public static bool DocsMode;

        // Arguments:
        //   --tray                start without opening the settings window (used for "start with Windows")
        //   --install [--startup] [--quiet]   install for this Windows user and start the installed copy in the tray
        //                         (--startup: also start with Windows; an update keeps the current choice)
        //   --uninstall [--quiet] remove the installed copy (asks first; settings are kept unless you choose otherwise)
        //   --exit                close the running copy
        //   --takeover            close the running copy and run this one instead
        //   --selftest            run built-in checks and print results (no input is sent)
        //   --export-icon <path>  write the app icon as .ico (used by build.ps1)
        [STAThread]
        static int Main(string[] args)
        {
            if (Has(args, "--selftest")) return SelfTest.Run();
            int renderArg = Array.IndexOf(args, "--render-ui");
            if (renderArg >= 0 && renderArg + 1 < args.Length) return RenderUi(args[renderArg + 1], Has(args, "--defaults"));
            int iconArg = Array.IndexOf(args, "--export-icon");
            if (iconArg >= 0 && iconArg + 1 < args.Length) { IconArt.WriteIco(args[iconArg + 1]); return 0; }

            bool quiet = Has(args, "--quiet");
            if (Has(args, "--install")) return InstallCommand(quiet, Has(args, "--startup"));
            if (Has(args, "--uninstall")) return UninstallCommand(quiet);
            if (Has(args, "--exit")) { Installer.CloseRunningCopy(); return 0; }

            bool tray = Has(args, "--tray");
            // --takeover: close the copy that is running now (an older build, or the uninstalled one) and replace it.
            bool takeover = Has(args, "--takeover");
            if (takeover) Installer.CloseRunningCopy();

            bool created;
            Mutex single = new Mutex(true, Installer.InstanceMutex, out created);
            if (!created && takeover)
            {
                try { created = single.WaitOne(5000); }
                catch (AbandonedMutexException) { created = true; }
            }
            if (!created)
            {
                // Already running: ask that copy to open its settings window.
                EventWaitHandle other;
                if (!tray && EventWaitHandle.TryOpenExisting(Installer.ShowEvent, out other)) { other.Set(); other.Dispose(); }
                single.Dispose();
                return 0;
            }

            try
            {
                Native.SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // Don't keep whatever folder it was started from in use (it could not be renamed or deleted).
                try { Environment.CurrentDirectory = System.IO.Path.GetDirectoryName(Application.ExecutablePath); } catch { }

                // Renamed from KnobScroll: close a KnobScroll that is still running and move its settings over.
                Installer.TakeOverFromOldName();

                bool firstRun = !Settings.Exists;
                Settings settings = Settings.Load();
                L.Use(settings.Language);

                // First start from a download folder: offer to install, then hand over to the installed copy.
                if (Installer.ShouldOffer(settings, tray) && Installer.Offer(settings))
                {
                    single.ReleaseMutex();
                    single.Dispose();
                    single = null;
                    Installer.StartInstalled("");
                    return 0;
                }

                Installer.InsideRunningApp = true;
                using (ScrollEngine engine = new ScrollEngine(settings, null))
                using (InputHooks hooks = CreateHooks(engine, settings))
                using (EventWaitHandle show = new EventWaitHandle(false, EventResetMode.AutoReset, Installer.ShowEvent))
                using (EventWaitHandle exit = new EventWaitHandle(false, EventResetMode.AutoReset, Installer.ExitEvent))
                {
                    TrayApp app = new TrayApp(engine, hooks, firstRun || !tray);
                    // One small waiting thread: "open the settings window" from a second start, "exit" from the installer.
                    Thread listener = new Thread(delegate()
                    {
                        WaitHandle[] both = { show, exit };
                        try
                        {
                            while (true)
                            {
                                int which = WaitHandle.WaitAny(both);
                                if (which == 0) app.ShowSettingsFromAnyThread();
                                else { app.ExitFromAnyThread(); return; }
                            }
                        }
                        catch (ObjectDisposedException) { /* app is closing */ }
                    });
                    listener.IsBackground = true;
                    listener.Start();
                    Application.Run(app);
                    app.Dispose();
                }
            }
            finally
            {
                if (single != null)
                {
                    try { single.ReleaseMutex(); } catch { }
                    single.Dispose();
                }
            }
            return 0;
        }

        // --install [--quiet]: installs this exe for the current user and starts the installed copy in the tray.
        static int InstallCommand(bool quiet, bool startup)
        {
            try
            {
                L.Use(Settings.Load().Language);
                Installer.Install(startup);
                Installer.StartInstalled("--tray");
                if (!quiet) MessageBox.Show(L.F("SilkyScroll is installed in {0} and running in the tray.", Installer.InstallDir), "SilkyScroll", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(L.T("Could not install SilkyScroll: ") + ex.Message, "SilkyScroll", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }

        // --uninstall [--quiet]: used by Windows Settings → Apps. Asks first (unless --quiet), closes the running copy
        // and removes the program; the settings are only deleted when the user ticks that.
        static int UninstallCommand(bool quiet)
        {
            L.Use(Settings.Load().Language);
            Application.EnableVisualStyles();
            bool deleteSettings = false;
            if (!quiet)
            {
                using (UninstallDialog d = new UninstallDialog())
                {
                    if (d.ShowDialog() != DialogResult.OK) return 0;
                    deleteSettings = d.DeleteSettings;
                }
            }
            try { Installer.Uninstall(deleteSettings); }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show(ex.Message, "SilkyScroll", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            if (!quiet) MessageBox.Show(deleteSettings ? L.T("SilkyScroll was uninstalled, and your settings were moved to the Recycle Bin.")
                                                       : L.F("SilkyScroll was uninstalled. Your settings are kept in {0}.", Settings.FolderPath),
                                        "SilkyScroll", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        // --render-ui <folder>: draws every settings tab and the calibration window, in English and Chinese
        // (en_tab0.png, zh_cal1.png, ...), without hooks and without taking focus. Uses the saved settings;
        // saves nothing. Prints any text that has no Chinese translation.
        // defaults: draw with default settings instead of the saved ones (for screenshots in the docs).
        static int RenderUi(string folder, bool defaults)
        {
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            System.IO.Directory.CreateDirectory(folder);
            DocsMode = defaults;
            Settings s = defaults ? new Settings() : Settings.Load();
            foreach (string lang in new[] { "en", "zh" })
            {
                L.Use(lang);
                using (ScrollEngine engine = new ScrollEngine(s, delegate(int a, bool h) { }))
                {
                    TrayApp app = new TrayApp(engine, null, false, true);
                    SettingsForm f = new SettingsForm(app);
                    Offscreen(f);
                    f.NoActivate = true;
                    f.Show();
                    for (int i = 0; i < f.TabCount; i++)
                    {
                        f.SelectTab(i);
                        Snap(f, folder, lang + "_tab" + i);
                    }
                    // The calibration window: a step in progress (with a gesture under way), and the results page.
                    // Mouse-like sample (like your recording): timed step with "down" done and "up" under way,
                    // a finished flick step, and the results page.
                    System.Collections.Generic.List<RunInfo>[] sample = Calibration.MouseSample();
                    System.Collections.Generic.List<RunInfo> downOnly = Calibration.OfDir(sample[1], -1);
                    System.Collections.Generic.List<RunInfo>[] partial = { sample[0], downOnly, new System.Collections.Generic.List<RunInfo>() };
                    double[] up = Calibration.OfDir(sample[1], 1)[0].Times;
                    double[] livePart = new double[up.Length * 3 / 5];
                    Array.Copy(up, livePart, livePart.Length);
                    CalibrationForm c = new CalibrationForm(app, false, null, defaults ? null : (Action<bool>)delegate(bool k) { });
                    Offscreen(c);
                    c.NoActivate = true;
                    c.Show();
                    // Slow step: "down" done, "up" under way.
                    System.Collections.Generic.List<RunInfo>[] slowPart = { Calibration.OfDir(sample[0], -1), new System.Collections.Generic.List<RunInfo>(), new System.Collections.Generic.List<RunInfo>() };
                    double[] slowUp = Calibration.OfDir(sample[0], 1)[0].Times;
                    double[] slowLive = new double[slowUp.Length / 2];
                    Array.Copy(slowUp, slowLive, slowLive.Length);
                    c.PreviewStage(0, slowPart, slowLive, 1);
                    Snap(c, folder, lang + "_calslow");
                    c.PreviewStage(1, partial, livePart, 1);
                    Snap(c, folder, lang + "_cal0");
                    c.PreviewStage(2, sample, null, -1);
                    Snap(c, folder, lang + "_cal1");
                    c.PreviewStage(3, sample, null, -1);
                    Snap(c, folder, lang + "_cal2");
                    c.Close();
                    f.Close();
                    app.Dispose();
                }
            }
            Console.WriteLine("rendered");
            if (L.Missing.Count > 0)
            {
                Console.WriteLine("missing Chinese text:");
                foreach (string m in L.Missing) Console.WriteLine("  " + m);
            }
            return 0;
        }

        static void Offscreen(Form f)
        {
            f.ShowInTaskbar = false;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new System.Drawing.Point(-32000, -32000);
        }

        static void Snap(Form f, string folder, string name)
        {
            for (int k = 0; k < 5; k++) { Application.DoEvents(); Thread.Sleep(40); }
            using (System.Drawing.Bitmap b = new System.Drawing.Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(b, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                b.Save(System.IO.Path.Combine(folder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        // If a game is already in front at startup, start paused so no hook is installed even briefly.
        static InputHooks CreateHooks(ScrollEngine engine, Settings settings)
        {
            string reason;
            try { engine.Paused = GameWatch.ShouldPause(settings, settings.PauseAppSet(), out reason); } catch { }
            return new InputHooks(engine);
        }

        static bool Has(string[] args, string flag)
        {
            foreach (string a in args) if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
