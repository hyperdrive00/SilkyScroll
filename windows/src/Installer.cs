using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;

namespace SilkyScroll
{
    // Per-user install, no administrator rights: the single exe is copied to %LOCALAPPDATA%\Programs\SilkyScroll,
    // a Start menu shortcut and an entry in Windows Settings → Apps are added, and it starts with Windows in the tray.
    // Settings stay in %APPDATA%\SilkyScroll (uninstalling keeps them).
    internal static class Installer
    {
        public const string Version = "1.0.9";
        public const string InstanceMutex = @"Local\SilkyScroll.Instance";
        public const string ShowEvent = @"Local\SilkyScroll.Show";
        public const string ExitEvent = @"Local\SilkyScroll.Exit";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SilkyScroll";

        // Set by the running tray copy: it holds the single-instance lock, so there is no other copy to close.
        public static bool InsideRunningApp;

        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SilkyScroll"); }
        }
        public static string InstalledExe { get { return Path.Combine(InstallDir, "SilkyScroll.exe"); } }
        public static string ShortcutPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SilkyScroll.lnk"); }
        }

        public static bool IsInstalled { get { return File.Exists(InstalledExe); } }

        public static bool RunningInstalled { get { return SamePath(Application.ExecutablePath, InstalledExe); } }

        public static bool SamePath(string a, string b)
        {
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // The first time it is started from somewhere else (for example Downloads), it offers to install itself.
        public static bool ShouldOffer(Settings s, bool tray)
        {
            return !tray && !s.InstallAsked && !IsInstalled && !RunningInstalled;
        }

        // Asks the running tray copy (any location, any version) to close, and waits until it has.
        // Older versions without the exit signal are ended after a few seconds.
        public static void CloseRunningCopy()
        {
            if (InsideRunningApp) return;
            CloseCopy(InstanceMutex, ExitEvent, "SilkyScroll");
        }

        static void CloseCopy(string instanceMutex, string exitEvent, string processName)
        {
            EventWaitHandle exit;
            bool signalled = EventWaitHandle.TryOpenExisting(exitEvent, out exit);
            if (signalled) { exit.Set(); exit.Dispose(); }
            bool gone = false;
            using (Mutex m = new Mutex(false, instanceMutex))
            {
                try { gone = m.WaitOne(signalled ? 4000 : 500); }
                catch (AbandonedMutexException) { gone = true; }
                if (gone) m.ReleaseMutex();
            }
            if (gone) return;
            int me = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName(processName))
            {
                try { if (p.Id != me) { p.Kill(); p.WaitForExit(3000); } }
                catch { }
                finally { p.Dispose(); }
            }
        }

        // ---- the earlier name ----
        // Up to version 1.5 this app was called KnobScroll. The renamed app takes over from it: a running
        // KnobScroll is closed (two copies would both catch the wheel), its settings move over, and installing
        // removes its program folder, Start menu shortcut, startup entry and Apps entry.
        const string OldName = "KnobScroll";
        public static string OldInstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", OldName); }
        }
        public static string OldSettingsFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), OldName); }
        }

        // At every start: close a running KnobScroll and move its settings over (once).
        public static void TakeOverFromOldName()
        {
            try { CloseCopy(@"Local\" + OldName + ".Instance", @"Local\" + OldName + ".Exit", OldName); } catch { }
            try { MoveOldSettings(); } catch { }
        }

        static void MoveOldSettings()
        {
            string old = OldSettingsFolder;
            if (!Directory.Exists(old)) return;
            if (File.Exists(Settings.FilePath)) { Directory.Delete(old, true); return; } // already moved
            Directory.CreateDirectory(Settings.FolderPath);
            foreach (string f in Directory.GetFiles(old))
            {
                string to = Path.Combine(Settings.FolderPath, Path.GetFileName(f));
                if (!File.Exists(to)) File.Move(f, to);
            }
            Directory.Delete(old, true);
        }

        // When installing: also remove KnobScroll's program folder, shortcut, startup and Apps entries.
        static void RemoveOldInstall()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    if (k != null && k.GetValue(OldName) != null) k.DeleteValue(OldName);
            }
            catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName, false); } catch { }
            try
            {
                string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldName + ".lnk");
                if (File.Exists(lnk)) File.Delete(lnk);
            }
            catch { }
            for (int i = 0; i < 10 && Directory.Exists(OldInstallDir); i++)
            {
                try { Directory.Delete(OldInstallDir, true); }
                catch { Thread.Sleep(300); }
            }
        }

        public static bool OldNameLeft()
        {
            bool runKey;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                runKey = k != null && k.GetValue(OldName) != null;
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + OldName, false))
                runKey |= k != null;
            return runKey || Directory.Exists(OldInstallDir) || Directory.Exists(OldSettingsFolder)
                || File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), OldName + ".lnk"));
        }

        // Copies this exe into place (replacing an older copy) and adds the Start menu shortcut and the Apps entry.
        // Start with Windows is only turned on when asked; an update keeps whatever was chosen before.
        // Throws on failure.
        public static void Install(bool startWithWindows)
        {
            TakeOverFromOldName();
            RemoveOldInstall();
            Directory.CreateDirectory(InstallDir);
            if (!RunningInstalled)
            {
                CloseRunningCopy();
                CopyWithRetry(Application.ExecutablePath, InstalledExe);
            }
            try { CreateShortcut(); } catch { /* the shortcut is a convenience; the install still works */ }
            try { RegisterApp(); } catch { }
            if (startWithWindows || Startup.IsEnabled()) Startup.Set(true); // also points an existing entry here
        }

        // Starts the installed copy in its own folder, so it never keeps another folder (such as a download or
        // project folder) in use while it runs.
        public static void StartInstalled(string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(InstalledExe, args);
            psi.WorkingDirectory = InstallDir;
            psi.UseShellExecute = false;
            Process.Start(psi).Dispose();
        }

        static void CopyWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (i >= 10) throw; Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { if (i >= 10) throw; Thread.Sleep(300); }
            }
        }

        // deleteSettings: also move the settings and saved profiles to the Recycle Bin (only when asked).
        public static void Uninstall(bool deleteSettings)
        {
            try { Startup.Set(false); } catch { }
            try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            if (RunningInstalled)
            {
                // A running exe can't delete itself: a hidden command keeps trying (up to a minute)
                // and removes the folder as soon as this copy has exited.
                CloseRunningCopy();
                string dir = "\"" + InstallDir + "\"";
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/c for /l %i in (1,1,60) do @(if exist " + dir + " (rmdir /s /q " + dir + " 2>nul & ping -n 2 127.0.0.1 >nul))");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process.Start(psi);
            }
            else
            {
                CloseRunningCopy();
                for (int i = 0; i < 10 && Directory.Exists(InstallDir); i++)
                {
                    try { Directory.Delete(InstallDir, true); }
                    catch { Thread.Sleep(300); }
                }
            }
            if (deleteSettings && Directory.Exists(Settings.FolderPath))
            {
                try { FileSystem.DeleteDirectory(Settings.FolderPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
                catch { }
            }
        }

        // Everything SilkyScroll puts on this PC, for Settings → General. Each row: what, where, a path to open ("" = none).
        public static System.Collections.Generic.List<string[]> Locations()
        {
            System.Collections.Generic.List<string[]> l = new System.Collections.Generic.List<string[]>();
            const string hkcu = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\";
            if (IsInstalled) l.Add(new[] { L.T("Program"), InstalledExe, InstalledExe });
            if (!RunningInstalled) l.Add(new[] { L.T("Running from (not installed)"), Application.ExecutablePath, Application.ExecutablePath });
            l.Add(new[] { L.T("Settings"), Settings.FilePath, File.Exists(Settings.FilePath) ? Settings.FilePath : Settings.FolderPath });
            l.Add(new[] { L.T("Saved profiles"), Profiles.Folder, Directory.Exists(Profiles.Folder) ? Profiles.Folder : "" });
            l.Add(new[] { L.T("Start menu shortcut"), File.Exists(ShortcutPath) ? ShortcutPath : L.T("none"), File.Exists(ShortcutPath) ? ShortcutPath : "" });
            bool startup = false;
            try { startup = Startup.IsEnabled(); } catch { }
            l.Add(new[] { L.T("Start with Windows"), startup ? hkcu + @"Run → SilkyScroll" : L.T("off (no entry)"), "" });
            bool apps = false;
            try { apps = AppRegistered(); } catch { }
            l.Add(new[] { L.T("Windows Settings → Apps entry"), apps ? hkcu + @"Uninstall\SilkyScroll" : L.T("none"), "" });
            return l;
        }

        // Entry in Windows Settings → Apps (per user), so it can be uninstalled like any other app.
        static void RegisterApp()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "SilkyScroll");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "SilkyScroll");
                k.SetValue("DisplayIcon", InstalledExe + ",0");
                k.SetValue("InstallLocation", InstallDir);
                k.SetValue("UninstallString", "\"" + InstalledExe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + InstalledExe + "\" --uninstall --quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                long kb = 0;
                try { kb = (new FileInfo(InstalledExe).Length + 1023) / 1024; } catch { }
                k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }
        }

        public static bool AppRegistered()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey, false)) return k != null;
        }

        // Start menu shortcut, made through the Windows Script Host shell object (no extra files needed).
        static void CreateShortcut()
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            try
            {
                object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { ShortcutPath });
                try
                {
                    Type lt = link.GetType();
                    lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { InstalledExe });
                    lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { InstallDir });
                    lt.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { "SilkyScroll – smooth scrolling" });
                    lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { InstalledExe + ",0" });
                    lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
                }
                finally { Marshal.ReleaseComObject(link); }
            }
            finally { Marshal.ReleaseComObject(shell); }
        }

        // Asked once. Returns true when it installed, so the caller starts the installed copy and quits.
        public static bool Offer(Settings s)
        {
            DialogResult r;
            bool startup;
            using (InstallDialog d = new InstallDialog())
            {
                r = d.ShowDialog();
                startup = d.StartWithWindows;
            }
            s.InstallAsked = true;
            try { s.Save(); } catch { }
            if (r != DialogResult.Yes) return false;
            try { Install(startup); return true; }
            catch (Exception ex)
            {
                MessageBox.Show(L.T("Could not install SilkyScroll: ") + ex.Message, "SilkyScroll", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
