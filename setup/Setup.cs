using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

[assembly: AssemblyTitle("CrystalUI Setup")]
[assembly: AssemblyProduct("CrystalUI")]
[assembly: AssemblyVersion(CrystalSetup.Setup.Version + ".0")]
[assembly: AssemblyFileVersion(CrystalSetup.Setup.Version + ".0")]

namespace CrystalSetup
{
    static class Setup
    {
        public const string Version = "3.1.0";
        public const string Repo = "https://github.com/limah777/CrystalUI";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CrystalUI";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CrystalUI");
        public static string Exe { get { return System.IO.Path.Combine(Dir, "CrystalUI.exe"); } }
        public static string Uninstaller { get { return System.IO.Path.Combine(Dir, "uninstall.exe"); } }
        static string StartShortcut { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "CrystalUI.lnk"); } }
        static string DesktopShortcut { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CrystalUI.lnk"); } }

        public static bool Pt = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "pt";
        public static string T(string en, string pt) { return Pt ? pt : en; }

        public static bool Installed { get { return File.Exists(Exe); } }

        [STAThread]
        static int Main(string[] args)
        {
            var lang = args.FirstOrDefault(a => a.StartsWith("/lang=", StringComparison.OrdinalIgnoreCase));
            if (lang != null) Pt = lang.Substring(6).StartsWith("pt", StringComparison.OrdinalIgnoreCase);
            bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
            bool quiet = args.Any(a => a.Equals("/quiet", StringComparison.OrdinalIgnoreCase));

            // the uninstaller lives in the folder it deletes, so it reruns itself from %TEMP%
            if (uninstall && !args.Contains("/temp"))
            {
                var self = System.IO.Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                if (self.StartsWith(System.IO.Path.GetFullPath(Dir), StringComparison.OrdinalIgnoreCase))
                {
                    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CrystalUI-uninstall.exe");
                    File.Copy(self, tmp, true);
                    Process.Start(tmp, string.Join(" ", args) + " /temp");
                    return 0;
                }
            }

            if (quiet)
            {
                try { if (uninstall) Uninstall(false); else Install(true, false, false); return 0; }
                catch { return 1; }
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            return app.Run(new SetupWindow(uninstall));
        }

        public static void Install(bool startup, bool desktop, bool launch, Action<string, double> progress = null)
        {
            Report(progress, T("Closing CrystalUI…", "Fechando o CrystalUI…"), 0.1);
            CloseRunning();

            Report(progress, T("Copying files…", "Copiando arquivos…"), 0.35);
            Directory.CreateDirectory(Dir);
            using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("CrystalUI.exe"))
            using (var f = File.Create(Exe)) res.CopyTo(f);
            var self = Assembly.GetExecutingAssembly().Location;
            if (!string.Equals(self, Uninstaller, StringComparison.OrdinalIgnoreCase)) File.Copy(self, Uninstaller, true);

            Report(progress, T("Creating shortcuts…", "Criando atalhos…"), 0.6);
            Shortcut(StartShortcut, Exe);
            if (desktop) Shortcut(DesktopShortcut, Exe);
            else if (File.Exists(DesktopShortcut)) File.Delete(DesktopShortcut);

            Report(progress, T("Registering…", "Registrando…"), 0.8);
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "CrystalUI");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "CrystalUI");
                k.SetValue("DisplayIcon", Exe);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("URLInfoAbout", Repo);
                k.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + Uninstaller + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)(new FileInfo(Exe).Length / 1024 + new FileInfo(Uninstaller).Length / 1024), RegistryValueKind.DWord);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startup) k.SetValue("CrystalUI", "\"" + Exe + "\"");
                else k.DeleteValue("CrystalUI", false);
            }

            Report(progress, T("Done", "Pronto"), 1);
            if (launch) Process.Start(new ProcessStartInfo(Exe) { UseShellExecute = true, WorkingDirectory = Dir });
        }

        public static void Uninstall(bool removeSettings, Action<string, double> progress = null)
        {
            Report(progress, T("Closing CrystalUI…", "Fechando o CrystalUI…"), 0.15);
            CloseRunning();

            Report(progress, T("Removing files…", "Removendo arquivos…"), 0.45);
            foreach (var lnk in new[] { StartShortcut, DesktopShortcut }) if (File.Exists(lnk)) File.Delete(lnk);
            for (int i = 0; i < 10 && Directory.Exists(Dir); i++)
            {
                try { Directory.Delete(Dir, true); }
                catch (IOException) { System.Threading.Thread.Sleep(300); }
                catch (UnauthorizedAccessException) { System.Threading.Thread.Sleep(300); }
            }

            Report(progress, T("Cleaning up…", "Limpando…"), 0.8);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null) k.DeleteValue("CrystalUI", false);
            if (removeSettings)
            {
                var data = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrystalUI");
                try { if (Directory.Exists(data)) Directory.Delete(data, true); } catch { }
            }
            Report(progress, T("Done", "Pronto"), 1);

            // delete the temp copy of ourselves once we exit
            var self = Assembly.GetExecutingAssembly().Location;
            if (self.StartsWith(System.IO.Path.GetTempPath(), StringComparison.OrdinalIgnoreCase))
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & del \"" + self + "\"") { CreateNoWindow = true, UseShellExecute = false });
        }

        static void Report(Action<string, double> p, string text, double v) { if (p != null) p(text, v); }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

        // WM_CLOSE lets CrystalUI give the Windows taskbar back before it exits
        static void CloseRunning()
        {
            var h = FindWindow(null, "CrystalUI.Dock");
            if (h != IntPtr.Zero) PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero);
            var deadline = DateTime.Now.AddSeconds(6);
            while (DateTime.Now < deadline)
            {
                var running = Process.GetProcessesByName("CrystalUI").Where(IsOurs).ToList();
                if (running.Count == 0) return;
                System.Threading.Thread.Sleep(200);
            }
            foreach (var p in Process.GetProcessesByName("CrystalUI").Where(IsOurs))
                try { p.Kill(); p.WaitForExit(3000); } catch { }
        }

        static bool IsOurs(Process p)
        {
            try { return p.MainModule.FileName.StartsWith(Dir, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        static void Shortcut(string path, string target)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            try
            {
                dynamic lnk = shell.CreateShortcut(path);
                lnk.TargetPath = target;
                lnk.WorkingDirectory = System.IO.Path.GetDirectoryName(target);
                lnk.IconLocation = target + ",0";
                lnk.Description = "CrystalUI";
                lnk.Save();
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }

    class SetupWindow : Window
    {
        static readonly Color Bg = Color.FromRgb(0x11, 0x14, 0x18), Raised = Color.FromRgb(0x1A, 0x1F, 0x25),
            Line = Color.FromRgb(0x2A, 0x31, 0x38), Text = Color.FromRgb(0xE6, 0xE9, 0xEE), Muted = Color.FromRgb(0xA7, 0xB0, 0xB8),
            Accent = Color.FromRgb(0x71, 0xE1, 0xD6);

        readonly bool uninstall;
        readonly Grid page = new Grid();
        bool optStartup = true, optDesktop = false, optLaunch = true, optRemoveSettings = false;
        bool busy;

        public SetupWindow(bool uninstall)
        {
            this.uninstall = uninstall;
            Title = uninstall ? Setup.T("Uninstall CrystalUI", "Desinstalar o CrystalUI") : Setup.T("CrystalUI Setup", "Instalação do CrystalUI");
            Width = 540; Height = 420;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            Background = new SolidColorBrush(Bg);
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            Icon = LoadImage("icon.png");

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            root.RowDefinitions.Add(new RowDefinition());
            var bar = new Grid { Background = Brushes.Transparent };
            bar.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
            var close = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = new SolidColorBrush(Muted), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var closeBtn = new Border { Width = 46, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Child = close, CornerRadius = new CornerRadius(0, 8, 0, 0) };
            closeBtn.MouseEnter += (s, e) => closeBtn.Background = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C));
            closeBtn.MouseLeave += (s, e) => closeBtn.Background = Brushes.Transparent;
            closeBtn.MouseLeftButtonUp += (s, e) => { if (!busy) Close(); };
            bar.Children.Add(closeBtn);
            root.Children.Add(bar);
            Grid.SetRow(page, 1);
            root.Children.Add(page);
            Content = root;

            SourceInitialized += (s, e) =>
            {
                var h = new WindowInteropHelper(this).Handle;
                int v = 1; DwmSetWindowAttribute(h, 20, ref v, 4);
                v = 2; DwmSetWindowAttribute(h, 33, ref v, 4);
            };
            if (uninstall) ShowUninstall(); else ShowWelcome();
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

        static BitmapImage LoadImage(string name)
        {
            var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
            if (s == null) return null;
            var b = new BitmapImage();
            b.BeginInit(); b.StreamSource = s; b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 256; b.EndInit(); b.Freeze();
            return b;
        }

        StackPanel Frame(string title, string subtitle)
        {
            page.Children.Clear();
            var sp = new StackPanel { Margin = new Thickness(40, 0, 40, 32) };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 22) };
            var img = new Image { Source = LoadImage("icon.png"), Width = 60, Height = 60 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            head.Children.Add(img);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            t.Children.Add(new TextBlock { Text = title, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Text), FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") });
            t.Children.Add(new TextBlock { Text = subtitle, FontSize = 13, Foreground = new SolidColorBrush(Muted), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 360 });
            head.Children.Add(t);
            sp.Children.Add(head);
            page.Children.Add(sp);
            return sp;
        }

        FrameworkElement Check(string label, bool value, Action<bool> set)
        {
            var box = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1.5) };
            var mark = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = new SolidColorBrush(Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            box.Child = mark;
            Action paint = () =>
            {
                box.Background = value ? new SolidColorBrush(Accent) : Brushes.Transparent;
                box.BorderBrush = new SolidColorBrush(value ? Accent : Color.FromRgb(0x4A, 0x55, 0x60));
                mark.Visibility = value ? Visibility.Visible : Visibility.Hidden;
            };
            paint();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = label, FontSize = 14, Foreground = new SolidColorBrush(Text), Margin = new Thickness(12, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
            row.MouseLeftButtonUp += (s, e) => { value = !value; set(value); paint(); };
            return row;
        }

        Border Button(string text, bool primary, Action click)
        {
            var b = new Border
            {
                Height = 38, MinWidth = 110, Padding = new Thickness(20, 0, 20, 0), CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(primary ? Accent : Raised),
                BorderThickness = new Thickness(primary ? 0 : 1), BorderBrush = new SolidColorBrush(Line),
                Margin = new Thickness(10, 0, 0, 0),
                Child = new TextBlock { Text = text, FontSize = 14, FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal, Foreground = new SolidColorBrush(primary ? Bg : Text), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center },
            };
            b.MouseEnter += (s, e) => b.Opacity = 0.88;
            b.MouseLeave += (s, e) => b.Opacity = 1;
            b.MouseLeftButtonUp += (s, e) => click();
            return b;
        }

        void Buttons(params Border[] list)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 32, 28) };
            foreach (var b in list) sp.Children.Add(b);
            page.Children.Add(sp);
        }

        void ShowWelcome()
        {
            bool update = Setup.Installed;
            var sp = Frame("CrystalUI", Setup.T("A light, floating dock for Windows 10 and 11.", "Uma dock leve e flutuante para Windows 10 e 11.") + "  v" + Setup.Version);
            sp.Children.Add(Check(Setup.T("Start with Windows", "Iniciar com o Windows"), optStartup, v => optStartup = v));
            sp.Children.Add(Check(Setup.T("Create a desktop shortcut", "Criar atalho na área de trabalho"), optDesktop, v => optDesktop = v));
            sp.Children.Add(Check(Setup.T("Open CrystalUI when setup finishes", "Abrir o CrystalUI ao terminar"), optLaunch, v => optLaunch = v));
            sp.Children.Add(new TextBlock
            {
                Text = Setup.T("Installs to ", "Instala em ") + @"%LOCALAPPDATA%\Programs\CrystalUI" + Setup.T(". No admin rights needed.", ". Não precisa de administrador."),
                FontSize = 12, Foreground = new SolidColorBrush(Muted), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            });
            Buttons(Button(Setup.T("Cancel", "Cancelar"), false, Close),
                    Button(update ? Setup.T("Update", "Atualizar") : Setup.T("Install", "Instalar"), true, RunInstall));
        }

        void ShowUninstall()
        {
            var sp = Frame(Setup.T("Uninstall", "Desinstalar"), Setup.T("CrystalUI will be closed and removed. Your Windows taskbar comes back as it was.", "O CrystalUI será fechado e removido. A barra do Windows volta ao normal."));
            sp.Children.Add(Check(Setup.T("Also delete my settings and pins", "Apagar também minhas configurações e fixados"), optRemoveSettings, v => optRemoveSettings = v));
            Buttons(Button(Setup.T("Cancel", "Cancelar"), false, Close), Button(Setup.T("Uninstall", "Desinstalar"), true, RunUninstall));
        }

        void Progress(string title, Func<Action<string, double>, Task> work, Action done)
        {
            busy = true;
            var sp = Frame(title, "");
            var status = (TextBlock)((StackPanel)((StackPanel)sp.Children[0]).Children[1]).Children[1];
            var track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Line), Margin = new Thickness(0, 30, 0, 0) };
            var fill = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Accent), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            var g = new Grid(); g.Children.Add(track); g.Children.Add(fill);
            sp.Children.Add(g);
            Action<string, double> report = (text, v) => Dispatcher.BeginInvoke(new Action(() =>
            {
                status.Text = text;
                fill.Width = Math.Max(6, track.ActualWidth * v);
            }));
            work(report).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
            {
                busy = false;
                if (t.Exception != null)
                {
                    var err = Frame(Setup.T("Something went wrong", "Algo deu errado"), t.Exception.GetBaseException().Message);
                    Buttons(Button(Setup.T("Close", "Fechar"), true, Close));
                }
                else done();
            })));
        }

        void RunInstall()
        {
            Progress(Setup.T("Installing…", "Instalando…"), r => Task.Run(() => Setup.Install(optStartup, optDesktop, false, r)), () =>
            {
                Frame(Setup.T("All set", "Tudo pronto"), Setup.T("CrystalUI is installed. You'll find it in the Start menu.", "O CrystalUI foi instalado. Ele está no menu Iniciar."));
                Buttons(Button(Setup.T("Finish", "Concluir"), true, () =>
                {
                    if (optLaunch) Process.Start(new ProcessStartInfo(Setup.Exe) { UseShellExecute = true, WorkingDirectory = Setup.Dir });
                    Close();
                }));
            });
        }

        void RunUninstall()
        {
            Progress(Setup.T("Removing…", "Removendo…"), r => Task.Run(() => Setup.Uninstall(optRemoveSettings, r)), () =>
            {
                Frame(Setup.T("Removed", "Removido"), Setup.T("CrystalUI was uninstalled. Thanks for trying it.", "O CrystalUI foi desinstalado. Valeu por testar."));
                Buttons(Button(Setup.T("Close", "Fechar"), true, Close));
            });
        }
    }
}
