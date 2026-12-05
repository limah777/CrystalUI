using System;
using System.Runtime.InteropServices;

namespace CrystalUI
{
    // One low-level keyboard hook for the keys CrystalUI takes over: Alt+Tab and the volume keys.
    // Everything else passes straight through.
    internal static class SystemKeys
    {
        static IntPtr hook;
        static Native.LowLevelKeyboardProc proc;
        static bool altTab, volume;

        public static void Apply(Config c)
        {
            altTab = c.AltTab;
            volume = c.VolumeOsd;
            bool want = altTab || volume;
            if (want && hook == IntPtr.Zero)
            {
                proc = Proc;
                hook = Native.SetWindowsHookEx(13, proc, Native.GetModuleHandle(null), 0); // WH_KEYBOARD_LL
                if (hook == IntPtr.Zero) Log.Write("system keys hook failed: " + Marshal.GetLastWin32Error());
            }
            else if (!want) Stop();
        }

        public static void Stop()
        {
            if (hook == IntPtr.Zero) return;
            Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        static IntPtr Proc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                int msg = wParam.ToInt32();
                bool down = msg == 0x100 || msg == 0x104;
                bool injected = (k.flags & 0x10) != 0, alt = (k.flags & 0x20) != 0;
                try
                {
                    if (volume && Osd.Key(k.vkCode, down)) return new IntPtr(1);
                    if (altTab && !injected && Switcher.Key(k.vkCode, down, alt)) return new IntPtr(1);
                }
                catch (Exception ex) { Log.Write("keys: " + ex.Message); }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        public static bool IsDown(int vk) { return Native.GetAsyncKeyState(vk) < 0; }

        // A key nobody uses, so an Alt that was held for something else doesn't open the app's menu bar.
        public static void Swallow()
        {
            var list = new Native.INPUT[2];
            list[0].type = list[1].type = 1;
            list[0].u.ki.wVk = list[1].u.ki.wVk = 0xE8;
            list[1].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            Native.SendInput(2, list, Marshal.SizeOf(typeof(Native.INPUT)));
        }
    }
}
