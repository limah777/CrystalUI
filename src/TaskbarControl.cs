using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CrystalUI
{
    internal static class TaskbarControl
    {
        static bool hidden;
        static int originalState = -1;
        static IntPtr showHook;
        static Native.WinEventProc showProc; // keep the delegate alive

        static string StateFile { get { return Path.Combine(Config.Dir, "taskbar_state.txt"); } }

        static IntPtr Tray { get { return Native.FindWindow("Shell_TrayWnd", null); } }

        public static bool IsHidden { get { return hidden; } }

        static int GetState(IntPtr tray)
        {
            var abd = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = tray };
            return (int)Native.SHAppBarMessage(Native.ABM_GETSTATE, ref abd).ToUInt32();
        }

        static void SetState(IntPtr tray, int state)
        {
            var abd = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = tray, lParam = new IntPtr(state) };
            Native.SHAppBarMessage(Native.ABM_SETSTATE, ref abd);
        }

        public static void Persist(IntPtr appbarHwnd)
        {
            try { File.WriteAllText(StateFile, originalState + "|" + appbarHwnd.ToInt64()); }
            catch (Exception ex) { Log.Write("persist: " + ex.Message); }
        }

        public static void Hide(IntPtr appbarHwnd)
        {
            IntPtr tray = Tray;
            if (tray == IntPtr.Zero) return;
            if (originalState < 0)
            {
                originalState = GetState(tray);
                Persist(appbarHwnd); // written before any change
            }
            hidden = true;
            // auto-hide gives back the space the native bar reserved
            if ((GetState(tray) & Native.ABS_AUTOHIDE) == 0) SetState(tray, originalState | Native.ABS_AUTOHIDE);
            Native.ShowWindow(tray, Native.SW_HIDE);
            WatchExplorer(tray);
        }

        static void WatchExplorer(IntPtr tray)
        {
            if (showHook != IntPtr.Zero) { Native.UnhookWinEvent(showHook); showHook = IntPtr.Zero; }
            uint pid;
            Native.GetWindowThreadProcessId(tray, out pid);
            if (pid == 0) return;
            showProc = (hook, evt, hwnd, idObject, idChild, thread, time) =>
            {
                if (hidden && !peeking && idObject == 0 && hwnd == Tray && Native.IsWindowVisible(hwnd))
                    Native.ShowWindow(hwnd, Native.SW_HIDE);
            };
            showHook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, showProc, pid, 0, Native.WINEVENT_OUTOFCONTEXT);
        }

        static bool peeking;
        public static bool IsPeeking { get { return peeking; } }

        public static void Peek()
        {
            if (!hidden) return;
            peeking = true;
            IntPtr tray = Tray;
            Native.ShowWindow(tray, Native.SW_SHOWNA);
        }

        public static void EndPeek()
        {
            if (!peeking) return;
            peeking = false;
            if (hidden) Native.ShowWindow(Tray, Native.SW_HIDE);
        }

        public static void Reapply(IntPtr appbarHwnd)
        {
            if (!hidden) return;
            hidden = false;
            Hide(appbarHwnd);
        }

        public static void Restore()
        {
            try
            {
                hidden = false;
                peeking = false;
                if (showHook != IntPtr.Zero) { Native.UnhookWinEvent(showHook); showHook = IntPtr.Zero; }
                IntPtr tray = Tray;
                if (tray != IntPtr.Zero)
                {
                    if (originalState >= 0) SetState(tray, originalState);
                    Native.ShowWindow(tray, Native.SW_SHOWNA);
                }
                originalState = -1;
                if (File.Exists(StateFile)) File.Delete(StateFile);
            }
            catch (Exception ex) { Log.Write("restore: " + ex.Message); }
        }

        public static void RepairFromDisk()
        {
            try
            {
                if (!File.Exists(StateFile)) return;
                var parts = File.ReadAllText(StateFile).Split('|');
                int state;
                long bar;
                IntPtr tray = Tray;
                if (parts.Length > 1 && long.TryParse(parts[1], out bar) && bar != 0)
                {
                    var abd = new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = new IntPtr(bar) };
                    Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
                }
                if (tray != IntPtr.Zero)
                {
                    if (int.TryParse(parts[0], out state) && state >= 0) SetState(tray, state);
                    Native.ShowWindow(tray, Native.SW_SHOWNA);
                }
                File.Delete(StateFile);
                Log.Write("taskbar repaired from a previous session");
            }
            catch (Exception ex) { Log.Write("repair: " + ex.Message); }
        }

        // guardian
        public const string GuardianFlag = "--guardian";

        static bool guardianStarted;

        public static void SpawnGuardian()
        {
            if (guardianStarted) return;
            guardianStarted = true;
            try
            {
                var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, GuardianFlag + " " + Process.GetCurrentProcess().Id)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                Process.Start(psi);
            }
            catch (Exception ex) { Log.Write("guardian: " + ex.Message); }
        }

        public static void RunGuardian(string pidText)
        {
            uint pid;
            if (!uint.TryParse(pidText, out pid)) return;
            IntPtr h = Native.OpenProcess(Native.SYNCHRONIZE, false, pid);
            if (h != IntPtr.Zero)
            {
                Native.WaitForSingleObject(h, 0xFFFFFFFF);
                Native.CloseHandle(h);
            }
            RepairFromDisk();
        }
    }
}
