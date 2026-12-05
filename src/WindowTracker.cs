using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace CrystalUI
{
    internal class WinInfo
    {
        public IntPtr Hwnd;
        public string Title;
        public uint Pid;
        public string Exe;
        public string Aumid;
    }

    internal class AppGroup
    {
        public string Key;
        public Pin Pin;
        public string Exe;
        public string Aumid;
        public string Name;
        public readonly List<WinInfo> Windows = new List<WinInfo>();
        public bool Running { get { return Windows.Count > 0; } }
    }

    internal static class WindowTracker
    {
        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        static readonly Dictionary<uint, string> exeCache = new Dictionary<uint, string>();
        static readonly Dictionary<IntPtr, string> aumidCache = new Dictionary<IntPtr, string>();
        static readonly Dictionary<string, string> nameCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static readonly HashSet<string> skipClasses = new HashSet<string>
        {
            "Windows.UI.Core.CoreWindow", "ApplicationManager_ImmersiveShellWindow", "Progman", "WorkerW",
            "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.Internal.Shell.TabProxyWindow",
        };

        public static bool IsTaskbarWindow(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            long ex = Native.ExStyle(h);
            bool appWindow = (ex & Native.WS_EX_APPWINDOW) != 0;
            if (!appWindow)
            {
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return false;
                if ((ex & Native.WS_EX_NOACTIVATE) != 0) return false;
                if (Native.GetWindow(h, Native.GW_OWNER) != IntPtr.Zero) return false;
            }
            if (Native.IsCloaked(h)) return false;
            if (Native.GetWindowTextLength(h) == 0) return false;
            if (skipClasses.Contains(Native.GetClass(h))) return false;
            return true;
        }

        public static List<WinInfo> Enumerate()
        {
            var list = new List<WinInfo>();
            var alive = new HashSet<IntPtr>();
            Native.EnumWindows((h, l) =>
            {
                if (!IsTaskbarWindow(h)) return true;
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == selfPid) return true;
                alive.Add(h);
                var w = new WinInfo { Hwnd = h, Pid = pid, Title = Native.GetText(h) };
                w.Exe = ExeOf(pid);
                string aumid;
                if (!aumidCache.TryGetValue(h, out aumid)) { aumid = Native.WindowAumid(h); aumidCache[h] = aumid; }
                w.Aumid = aumid;
                // UWP apps live inside ApplicationFrameHost: find the real process for icon / name.
                if (w.Exe != null && w.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    Native.EnumChildWindows(h, (c, l2) =>
                    {
                        uint cpid;
                        Native.GetWindowThreadProcessId(c, out cpid);
                        if (cpid != pid) { w.Exe = ExeOf(cpid) ?? w.Exe; return false; }
                        return true;
                    }, IntPtr.Zero);
                }
                list.Add(w);
                return true;
            }, IntPtr.Zero);

            // forget closed windows
            var stale = new List<IntPtr>();
            foreach (var k in aumidCache.Keys) if (!alive.Contains(k)) stale.Add(k);
            foreach (var k in stale) aumidCache.Remove(k);
            if (exeCache.Count > 300) exeCache.Clear();
            return list;
        }

        static string ExeOf(uint pid)
        {
            string p;
            if (exeCache.TryGetValue(pid, out p)) return p;
            p = Native.ProcessPath(pid);
            exeCache[pid] = p;
            return p;
        }

        public static bool Matches(Pin pin, WinInfo w)
        {
            bool aumidBoth = pin.Aumid != null && w.Aumid != null;
            if (aumidBoth) return string.Equals(pin.Aumid, w.Aumid, StringComparison.OrdinalIgnoreCase);
            return pin.Target != null && w.Exe != null && string.Equals(pin.Target, w.Exe, StringComparison.OrdinalIgnoreCase);
        }

        public static string KeyOf(WinInfo w) { return (w.Aumid ?? w.Exe ?? ("hwnd:" + w.Hwnd)).ToLowerInvariant(); }
        public static string KeyOf(Pin p) { return (p.Aumid ?? p.Target ?? p.Path ?? "").ToLowerInvariant(); }

        public static List<AppGroup> Group(List<Pin> pins, List<WinInfo> windows)
        {
            var result = new List<AppGroup>();
            var used = new HashSet<WinInfo>();
            foreach (var pin in pins)
            {
                var g = new AppGroup { Key = "pin:" + KeyOf(pin), Pin = pin, Exe = pin.Target, Aumid = pin.Aumid, Name = Shell.NameOf(pin) };
                foreach (var w in windows)
                    if (!used.Contains(w) && Matches(pin, w)) { g.Windows.Add(w); used.Add(w); }
                result.Add(g);
            }
            var byKey = new Dictionary<string, AppGroup>();
            foreach (var w in windows)
            {
                if (used.Contains(w)) continue;
                string key = KeyOf(w);
                AppGroup g;
                if (!byKey.TryGetValue(key, out g))
                {
                    g = new AppGroup { Key = key, Exe = w.Exe, Aumid = w.Aumid, Name = AppName(w) };
                    byKey[key] = g;
                    result.Add(g);
                }
                g.Windows.Add(w);
            }
            return result;
        }

        public static string AppName(WinInfo w)
        {
            if (w.Exe == null) return w.Title;
            string n;
            if (nameCache.TryGetValue(w.Exe, out n)) return n ?? w.Title;
            try
            {
                var fvi = FileVersionInfo.GetVersionInfo(w.Exe);
                n = !string.IsNullOrWhiteSpace(fvi.FileDescription) ? fvi.FileDescription.Trim() : Path.GetFileNameWithoutExtension(w.Exe);
            }
            catch { n = null; }
            // Hosts (UWP frame, java, etc.) say nothing useful: use the window title.
            if (n != null && (n.IndexOf("Application Frame Host", StringComparison.OrdinalIgnoreCase) >= 0)) n = null;
            nameCache[w.Exe] = n;
            return n ?? w.Title;
        }
    }
}
