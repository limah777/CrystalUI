using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CrystalUI
{
    internal static class Program
    {
        const string DockTitle = "CrystalUI.Dock";      // DockWindow.WindowTitle (no WPF load here)
        const uint MsgShowSettings = 0x8000 + 0x52;     // DockWindow.MsgShowSettings
        public const int StartMenuCode = 100;            // wParam: toggle the start menu instead

        [STAThread]
        static int Main(string[] args)
        {
            // Guardian / repair modes never load WPF: a few MB of memory.
            if (args.Length >= 2 && args[0] == TaskbarControl.GuardianFlag)
            {
                TaskbarControl.RunGuardian(args[1]);
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--export-brand")
            {
                // Regenerates the icon / symbol assets from the vector geometry in Brand.cs.
                Brand.Export(args[1]);
                return 0;
            }
            if (args.Length >= 1 && args[0] == "--restore")
            {
                TaskbarControl.RepairFromDisk();
                Native.ShowWindow(Native.FindWindow("Shell_TrayWnd", null), Native.SW_SHOWNA);
                return 0;
            }
            if (args.Length >= 2 && args[0] == "--after")
            {
                int pid;
                if (int.TryParse(args[1], out pid))
                {
                    try { using (var p = Process.GetProcessById(pid)) p.WaitForExit(10000); }
                    catch { }
                }
            }

            bool created;
            using (var mutex = new Mutex(true, @"Local\CrystalUI.Dock", out created))
            {
                if (!created)
                {
                    // Already running: opening the exe again opens the settings.
                    IntPtr dock = Native.FindWindow(null, DockTitle);
                    if (dock != IntPtr.Zero)
                    {
                        uint pid;
                        Native.GetWindowThreadProcessId(dock, out pid);
                        Native.AllowSetForegroundWindow((int)pid); // we were started by the user: pass the right to come to the front
                        int pageIndex = args.Length >= 1 && args[0] == "--start" ? StartMenuCode
                                      : args.Length >= 2 && args[0] == "--settings" ? SettingsWindow.PageIndex(args[1]) : 0;
                        Native.PostMessage(dock, MsgShowSettings, new IntPtr(pageIndex), IntPtr.Zero);
                    }
                    return 0;
                }
                CloseOldWinLima();
                Config.MigrateFromWinLima();
                TaskbarControl.RepairFromDisk(); // a previous run that was killed
                int code = RunApp();
                GC.KeepAlive(mutex);
                return code;
            }
        }

        static void CloseOldWinLima()
        {
            IntPtr old = Native.FindWindow(null, "WinLima");
            if (old == IntPtr.Zero) return;
            uint pid;
            Native.GetWindowThreadProcessId(old, out pid);
            // old dock only (explorer on a "WinLima" folder has the same title)
            var path = Native.ProcessPath(pid);
            if (path == null || !path.EndsWith(@"\WinLima.exe", StringComparison.OrdinalIgnoreCase)) return;
            Native.PostMessage(old, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            try { using (var p = Process.GetProcessById((int)pid)) p.WaitForExit(5000); }
            catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int RunApp()
        {
            var app = new App();
            return app.Run();
        }
    }

    internal class App : Application
    {
        public static Config Config;
        public static DockWindow Dock;
        public static Audio Audio;
        static SettingsWindow settings;
        static DispatcherTimer applyTimer, saveTimer;
        static int cleaned;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Embedded.Hook();
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            AppDomain.CurrentDomain.UnhandledException += (s, a) =>
            {
                Log.Write("fatal: " + a.ExceptionObject);
                Cleanup();
            };
            DispatcherUnhandledException += (s, a) =>
            {
                Log.Write("ui error: " + a.Exception);
                a.Handled = true; // keep the bar alive
            };
            SessionEnding += (s, a) => Cleanup();

            Config = Config.Load();
            if (!Config.PinsImported)
            {
                Config.Pins = Shell.ImportTaskbarPins();
                Config.PinsImported = true;
                Config.Save();
            }
            // The old Run entry (WinLima) points at an exe that no longer exists.
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    if (k != null && k.GetValue("WinLima") != null) { k.DeleteValue("WinLima", false); StartsWithWindows = true; }
            }
            catch { }

            Theme.Apply(Config);
            applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            applyTimer.Tick += (s, a) => { applyTimer.Stop(); ApplyNow(); };
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            saveTimer.Tick += (s, a) => { saveTimer.Stop(); Config.Save(); };

            Audio = new Audio();
            Dock = new DockWindow(Config, Audio);
            Dock.Show();
            StartMenu.ApplyConfig(Config);
            Dispatcher.BeginInvoke(new Action(ApplySystem), DispatcherPriority.ApplicationIdle);
            var demo = Environment.GetEnvironmentVariable("CRYSTALUI_DEMO");
            if (!string.IsNullOrEmpty(demo))
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
                // several at once: CRYSTALUI_DEMO=chips,switcher
                var parts = new List<string>(demo.Split(','));
                t.Tick += (s, a) =>
                {
                    t.Stop();
                    if (parts.Contains("chips")) Dock.DemoChips();
                    if (parts.Contains("ai")) AiUsage.SignIn();
                    if (parts.Contains("volume")) Osd.Demo();
                    if (parts.Contains("switcher")) Switcher.Demo();
                };
                t.Start();
            }
            Dispatcher.BeginInvoke(new Action(() => AppCatalog.Refresh(Dispatcher)), DispatcherPriority.ApplicationIdle);

            if (!Config.SetupDone)
            {
                Config.SetupDone = true;
                Config.Save();
                Dispatcher.BeginInvoke(new Action(ShowSettings), DispatcherPriority.ApplicationIdle);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Cleanup();
            base.OnExit(e);
        }

        // settings
        public static void ShowSettings() { ShowSettings(null); }

        public static void ShowSettings(string page)
        {
            if (settings == null)
            {
                settings = new SettingsWindow(Config);
                settings.Closed += (s, e) => settings = null;
                settings.Show();
            }
            if (page != null) settings.ShowPage(page);
            if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
            settings.Activate();
        }

        public static void ConfigChanged()
        {
            Theme.Apply(Config);
            applyTimer.Stop();
            applyTimer.Start();
            saveTimer.Stop();
            saveTimer.Start();
        }

        static void ApplyNow()
        {
            if (Dock == null) return;
            if (Dock.Layered != Config.UsesLayeredWindow)
            {
                // AllowsTransparency can't change after creation, so recreate the bar
                var old = Dock;
                Dock = new DockWindow(Config, Audio);
                Dock.Show();
                old.Retire();
            }
            else Dock.ApplyConfig();
            StartMenu.ApplyConfig(Config);
            ApplySystem();
        }

        // Alt+Tab, volume pop-up, widgets
        static void ApplySystem()
        {
            Try("keys", () => SystemKeys.Apply(Config));
            Try("osd", () => Osd.Apply(Config));
            Try("widgets", () => DesktopWidgets.Apply(Config));
            Try("ai", () => AiUsage.Apply(Config));
        }

        static void Try(string what, Action a)
        {
            try { a(); }
            catch (Exception ex) { Log.Write(what + ": " + ex); }
        }

        public static void SetHideTaskbar(bool hide)
        {
            Config.HideTaskbar = hide;
            Config.Save();
            if (hide) TaskbarControl.Hide(Dock.Hwnd);
            else
            {
                TaskbarControl.Restore();
                TaskbarControl.Persist(Dock.Hwnd);
            }
            Dock.ApplyConfig();
        }

        // lifetime
        public static void Cleanup()
        {
            if (Interlocked.Exchange(ref cleaned, 1) == 1) return;
            try { WinKeyHook.Enable(false); } catch { }
            try { SystemKeys.Stop(); } catch { }
            try { Osd.Stop(); } catch { }
            try { DesktopWidgets.Stop(); } catch { }
            try { AiUsage.Stop(); } catch { }
            try { if (saveTimer != null && saveTimer.IsEnabled) Config.Save(); } catch { }
            try { if (Dock != null) Dock.RemoveAppBar(); } catch { }
            TaskbarControl.Restore();
        }

        public static void Quit()
        {
            Cleanup();
            Current.Shutdown();
        }

        public static void Restart()
        {
            try
            {
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false });
            }
            catch (Exception ex) { Log.Write("restart: " + ex.Message); }
            Quit();
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue("CrystalUI") != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("CrystalUI", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\"");
                    else k.DeleteValue("CrystalUI", false);
                }
            }
        }
    }
}
