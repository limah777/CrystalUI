using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Media;

namespace CrystalUI
{
    // Windows 11 lets any app color another window's border and title bar through DWM.
    // The active window gets the accent; the rest a quiet gray. Nothing is written to disk:
    // the colors go back to default when CrystalUI turns this off or quits.
    internal static class WindowFrames
    {
        const int BorderColor = 34, CaptionColor = 35, TextColor = 36;
        const uint Default = 0xFFFFFFFF;
        const long WS_CAPTION = 0xC00000;

        static readonly uint selfPid = (uint)Process.GetCurrentProcess().Id;
        static readonly HashSet<IntPtr> painted = new HashSet<IntPtr>();
        static Native.WinEventProc proc;
        static IntPtr fgHook, showHook, active;
        static bool on, captions;

        public static bool Supported { get { return Environment.OSVersion.Version.Build >= 22000; } }

        public static void Apply(Config c)
        {
            bool want = c.WindowFrames && Supported;
            if (want && !on)
            {
                proc = OnEvent;
                fgHook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
                showHook = Native.SetWinEventHook(Native.EVENT_OBJECT_SHOW, Native.EVENT_OBJECT_SHOW, IntPtr.Zero, proc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS);
                on = true;
            }
            else if (!want && on)
            {
                Stop();
                return;
            }
            if (!on) return;
            if (captions && !c.DarkCaptions) ResetAll();
            captions = c.DarkCaptions;
            active = Native.GetForegroundWindow();
            Native.EnumWindows((h, l) => { Paint(h); return true; }, IntPtr.Zero);
        }

        public static void Stop()
        {
            if (!on) return;
            on = false;
            if (fgHook != IntPtr.Zero) Native.UnhookWinEvent(fgHook);
            if (showHook != IntPtr.Zero) Native.UnhookWinEvent(showHook);
            fgHook = showHook = IntPtr.Zero;
            ResetAll();
        }

        static void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || hwnd == IntPtr.Zero) return;
            if (evt == Native.EVENT_SYSTEM_FOREGROUND)
            {
                var old = active;
                active = hwnd;
                if (old != IntPtr.Zero && old != hwnd) Paint(old);
            }
            Paint(hwnd);
        }

        static bool Eligible(IntPtr h)
        {
            if (!Native.IsWindowVisible(h)) return false;
            long style = Native.Style(h);
            if ((style & WS_CAPTION) != WS_CAPTION || (style & Native.WS_CHILD) != 0) return false;
            if ((Native.ExStyle(h) & Native.WS_EX_TOOLWINDOW) != 0) return false;
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid != selfPid;
        }

        static void Paint(IntPtr h)
        {
            if (!Eligible(h)) return;
            uint border = Ref(h == active ? Theme.AccentColor : Tokens.BorderActive);
            Native.DwmSetWindowAttributeUInt(h, BorderColor, ref border, 4);
            if (captions)
            {
                uint caption = Ref(Tokens.BgSecondary), text = Ref(h == active ? Tokens.TextPrimary : Tokens.TextSecondary);
                Native.DwmSetWindowAttributeUInt(h, CaptionColor, ref caption, 4);
                Native.DwmSetWindowAttributeUInt(h, TextColor, ref text, 4);
            }
            if (painted.Add(h) && painted.Count > 400) painted.RemoveWhere(w => !Native.IsWindow(w));
        }

        static void ResetAll()
        {
            foreach (var h in painted)
            {
                if (!Native.IsWindow(h)) continue;
                uint d = Default;
                Native.DwmSetWindowAttributeUInt(h, BorderColor, ref d, 4);
                d = Default;
                Native.DwmSetWindowAttributeUInt(h, CaptionColor, ref d, 4);
                d = Default;
                Native.DwmSetWindowAttributeUInt(h, TextColor, ref d, 4);
            }
            painted.Clear();
        }

        static uint Ref(Color c) { return (uint)(c.R | (c.G << 8) | (c.B << 16)); }
    }
}
