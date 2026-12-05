using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace CrystalUI
{
    internal static class WindowActions
    {
        public static bool Focus(IntPtr h)
        {
            if (!Native.IsWindow(h)) return false;
            if (Native.IsIconic(h))
            {
                // async so a hung app can't block us. elevated windows ignore it (see below)
                Native.ShowWindowAsync(h, Native.SW_RESTORE);
            }

            Native.DummyInput();
            if (Native.SetForegroundWindow(h) && Native.GetForegroundWindow() == h) return true;

            IntPtr fg = Native.GetForegroundWindow();
            uint dummy;
            uint fgThread = fg == IntPtr.Zero ? 0 : Native.GetWindowThreadProcessId(fg, out dummy);
            uint me = Native.GetCurrentThreadId();
            bool attached = fgThread != 0 && fgThread != me && Native.AttachThreadInput(me, fgThread, true);
            try
            {
                Native.BringWindowToTop(h);
                Native.SetForegroundWindow(h);
            }
            finally
            {
                if (attached) Native.AttachThreadInput(me, fgThread, false);
            }
            if (Native.GetForegroundWindow() == h) return true;

            Native.SwitchToThisWindow(h, true);
            return true;
        }

        public static void Minimize(IntPtr h)
        {
            if (!Native.ShowWindowAsync(h, Native.SW_MINIMIZE))
                Native.PostMessage(h, Native.WM_SYSCOMMAND, new IntPtr(Native.SC_MINIMIZE), IntPtr.Zero);
        }

        public static void Close(IntPtr h)
        {
            Native.PostMessage(h, Native.WM_SYSCOMMAND, new IntPtr(Native.SC_CLOSE), IntPtr.Zero);
        }

        public static void Toggle(IntPtr h, IntPtr lastActive)
        {
            if (h == lastActive && !Native.IsIconic(h) && Native.GetForegroundWindow() == h) Minimize(h);
            else Focus(h);
        }

        // background (tray-only) apps

        public static bool BringUpProcess(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            var pids = PidsOf(exePath);
            if (pids.Count == 0) return false;

            IntPtr visible = IntPtr.Zero, hiddenMain = IntPtr.Zero;
            Native.EnumWindows((h, l) =>
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid)) return true;
                if (WindowTracker.IsTaskbarWindow(h)) { visible = h; return false; }
                if (hiddenMain == IntPtr.Zero && !Native.IsWindowVisible(h) && Native.GetWindow(h, Native.GW_OWNER) == IntPtr.Zero
                    && Native.GetWindowTextLength(h) > 0 && (Native.ExStyle(h) & Native.WS_EX_TOOLWINDOW) == 0)
                {
                    Native.RECT r;
                    if (Native.GetWindowRect(h, out r) && r.Right - r.Left > 200 && r.Bottom - r.Top > 150) hiddenMain = h;
                }
                return true;
            }, IntPtr.Zero);

            if (visible != IntPtr.Zero) { Focus(visible); return true; }

            foreach (var pid in pids) Native.AllowSetForegroundWindow((int)pid);
            try
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exePath) });
                return true;
            }
            catch (Exception ex) { Log.Write("relaunch " + exePath + ": " + ex.Message); }

            if (hiddenMain != IntPtr.Zero)
            {
                Native.ShowWindow(hiddenMain, Native.SW_SHOW);
                Focus(hiddenMain);
                return true;
            }
            return false;
        }

        public static HashSet<uint> PidsOf(string exePath)
        {
            var set = new HashSet<uint>();
            string name = Path.GetFileNameWithoutExtension(exePath);
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = Native.ProcessPath((uint)p.Id);
                    if (path != null && string.Equals(path, exePath, StringComparison.OrdinalIgnoreCase)) set.Add((uint)p.Id);
                }
                finally { p.Dispose(); }
            }
            return set;
        }

        public static void CloseProcessWindows(string exePath)
        {
            var pids = PidsOf(exePath);
            Native.EnumWindows((h, l) =>
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pids.Contains(pid) && Native.GetWindow(h, Native.GW_OWNER) == IntPtr.Zero)
                    Native.PostMessage(h, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return true;
            }, IntPtr.Zero);
        }

        public static void KillProcess(string exePath)
        {
            foreach (var pid in PidsOf(exePath))
            {
                try { using (var p = Process.GetProcessById((int)pid)) p.Kill(); }
                catch (Exception ex) { Log.Write("kill " + exePath + ": " + ex.Message); }
            }
        }
    }
}
