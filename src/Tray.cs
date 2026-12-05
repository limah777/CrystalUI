using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace CrystalUI
{
    internal class TrayApp
    {
        public string Exe;
        public string Name;
    }

    internal static class Tray
    {
        static readonly HashSet<string> ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe", "SecurityHealthSystray.exe", "CrystalUI.exe",
        };

        public static List<TrayApp> RunningApps()
        {
            var running = RunningExePaths();
            var result = new List<TrayApp>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return result;
                    foreach (var id in root.GetSubKeyNames())
                    {
                        using (var k = root.OpenSubKey(id))
                        {
                            if (k == null) continue;
                            var exe = Shell.ExpandKnownFolder(k.GetValue("ExecutablePath") as string);
                            if (string.IsNullOrEmpty(exe) || !running.Contains(exe) || !seen.Add(exe)) continue;
                            if (ignored.Contains(Path.GetFileName(exe))) continue;
                            var tip = (k.GetValue("InitialTooltip") as string ?? "").Split('\n')[0].Trim();
                            result.Add(new TrayApp { Exe = exe, Name = Pretty(exe, tip) });
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Write("tray: " + ex.Message); }
            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            return result;
        }

        static string Pretty(string exe, string tooltip)
        {
            try
            {
                var d = FileVersionInfo.GetVersionInfo(exe).FileDescription;
                if (!string.IsNullOrWhiteSpace(d)) return d.Trim();
            }
            catch { }
            return string.IsNullOrEmpty(tooltip) ? Path.GetFileNameWithoutExtension(exe) : tooltip;
        }

        static HashSet<string> RunningExePaths()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.SessionId == 0) continue;
                    var path = Native.ProcessPath((uint)p.Id);
                    if (path != null) set.Add(path);
                }
                catch { }
                finally { p.Dispose(); }
            }
            return set;
        }
    }
}
