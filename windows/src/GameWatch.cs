using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SilkyScroll
{
    // Decides whether SilkyScroll should step aside because a game (or another listed program) is in front.
    internal static class GameWatch
    {
        static readonly Dictionary<uint, string> names = new Dictionary<uint, string>();
        static readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;

        // Returns true and a short reason when SilkyScroll should pause.
        public static bool ShouldPause(Settings s, HashSet<string> pauseApps, out string reason)
        {
            reason = "";
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            uint pid;
            Native.GetWindowThreadProcessId(fg, out pid);
            if (pid == 0 || pid == ownPid) return false;
            string name = ProcessName(pid);

            if (name.Length > 0 && pauseApps.Contains(name)) { reason = L.F("{0} is in front", name); return true; }
            if (!s.PauseInFullscreen) return false;

            // Exclusive full-screen Direct3D (classic "full screen" mode in games).
            int state;
            if (Native.SHQueryUserNotificationState(out state) == 0 && state == Native.QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                reason = L.F("{0} is full screen", name.Length > 0 ? name : L.T("a game"));
                return true;
            }

            // Borderless full screen: a window without a title bar that covers its whole monitor.
            if (fg == Native.GetShellWindow() || fg == Native.GetDesktopWindow() || !Native.IsWindowVisible(fg)) return false;
            StringBuilder cls = new StringBuilder(64);
            Native.GetClassName(fg, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd") return false;
            if ((Native.GetWindowLong32(fg, Native.GWL_STYLE) & Native.WS_CAPTION) == Native.WS_CAPTION) return false;
            Native.RECT r;
            if (!Native.GetWindowRect(fg, out r)) return false;
            Native.MONITORINFO mi = new Native.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(mi);
            if (!Native.GetMonitorInfo(Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST), ref mi)) return false;
            bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                          r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
            if (covers) reason = L.F("{0} is full screen", name.Length > 0 ? name : L.T("an app"));
            return covers;
        }

        static string ProcessName(uint pid)
        {
            string name;
            lock (names) { if (names.TryGetValue(pid, out name)) return name; }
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
            lock (names)
            {
                if (names.Count > 256) names.Clear();
                names[pid] = name;
            }
            return name;
        }
    }
}
