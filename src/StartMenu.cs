using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CrystalUI
{
    internal class AppEntry
    {
        public string Name, Parsing, Folded;
        public ImageSource Icon;
        public bool Packaged { get { return Parsing.Contains("!"); } }
        public string ShellPath { get { return "shell:AppsFolder\\" + Parsing; } }

        public string Exe
        {
            get
            {
                var p = Shell.ExpandKnownFolder(Parsing);
                return p != null && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(p) ? p : null;
            }
        }

        public Pin StartPin() { return new Pin { Name = Name, Path = ShellPath, Aumid = Parsing }; }

        public Pin TaskbarPin()
        {
            var exe = Exe;
            if (exe != null) return new Pin { Name = Name, Path = exe, Target = exe };
            return new Pin { Name = Name, Aumid = Parsing };
        }
    }

    internal static class AppCatalog
    {
        static List<AppEntry> apps;
        static DateTime loadedAt;
        static bool loading;
        public static event Action Loaded;

        public static List<AppEntry> Apps { get { return apps; } }

        public static void Refresh(Dispatcher ui)
        {
            if (loading || (apps != null && (DateTime.Now - loadedAt).TotalSeconds < 60)) return;
            loading = true;
            var t = new Thread(() =>
            {
                List<AppEntry> list = null;
                try { list = Enumerate(); }
                catch (Exception ex) { Log.Write("apps: " + ex.Message); }
                ui.BeginInvoke(new Action(() =>
                {
                    loading = false;
                    if (list == null) return;
                    apps = list;
                    loadedAt = DateTime.Now;
                    if (Loaded != null) Loaded();
                }));
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static readonly string[] skipExt = { ".url", ".txt", ".chm", ".pdf", ".htm", ".html", ".rtf", ".ini", ".log", ".msc" };

        static List<AppEntry> Enumerate()
        {
            var result = new List<AppEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            try
            {
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name, path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrEmpty(path)) continue;
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    if (skipExt.Any(e => path.EndsWith(e, StringComparison.OrdinalIgnoreCase))) continue;
                    if (!seen.Add(name)) continue;
                    result.Add(new AppEntry { Name = name, Parsing = path, Folded = Fold(name) });
                }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
            var culture = CultureInfo.CurrentCulture;
            result.Sort((a, b) => string.Compare(a.Name, b.Name, culture, CompareOptions.IgnoreCase));
            foreach (var a in result) a.Icon = Shell.Icon(a.ShellPath, 48);
            return result;
        }

        public static string Fold(string s)
        {
            var d = (s ?? "").Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var c in d) if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }
    }

    internal static class WinKeyHook
    {
        static IntPtr hook;
        static Native.LowLevelKeyboardProc proc;
        static bool winDown, other;
        public static Action Pressed;

        public static void Enable(bool on)
        {
            if (on && hook == IntPtr.Zero)
            {
                proc = Proc;
                hook = Native.SetWindowsHookEx(13, proc, Native.GetModuleHandle(null), 0); // WH_KEYBOARD_LL
                if (hook == IntPtr.Zero) Log.Write("windows key hook failed: " + Marshal.GetLastWin32Error());
            }
            else if (!on && hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            }
        }

        static IntPtr Proc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                bool injected = (k.flags & 0x10) != 0;
                int msg = wParam.ToInt32();
                bool down = msg == 0x100 || msg == 0x104, up = msg == 0x101 || msg == 0x105;
                bool win = k.vkCode == 0x5B || k.vkCode == 0x5C;
                if (!injected)
                {
                    if (win && down) { if (!winDown) { winDown = true; other = false; } }
                    else if (win && up)
                    {
                        bool alone = winDown && !other;
                        winDown = false;
                        if (alone && Pressed != null)
                        {
                            Cancel((ushort)k.vkCode);
                            Pressed();
                            return new IntPtr(1);
                        }
                    }
                    else if (winDown && down) other = true;
                }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        static void Cancel(ushort winVk)
        {
            var list = new Native.INPUT[3];
            for (int i = 0; i < 3; i++) list[i].type = 1;
            list[0].u.ki.wVk = 0xE8;                                          // unassigned key: "something" between Win down and up
            list[1].u.ki.wVk = 0xE8; list[1].u.ki.dwFlags = Native.KEYEVENTF_KEYUP;
            list[2].u.ki.wVk = winVk; list[2].u.ki.dwFlags = Native.KEYEVENTF_KEYUP | Native.KEYEVENTF_EXTENDEDKEY;
            Native.SendInput(3, list, Marshal.SizeOf(typeof(Native.INPUT)));
        }
    }

    internal class RecentItem
    {
        public string Name, Path, Folder;
        public DateTime When;
        public ImageSource Icon;
        public string Folded;
    }

    internal static class RecentFiles
    {
        static List<RecentItem> items;
        static DateTime loadedAt;
        static bool loading;
        public static event Action Loaded;
        public static List<RecentItem> Items { get { return items; } }

        public static void Refresh(Dispatcher ui)
        {
            if (loading || (items != null && (DateTime.Now - loadedAt).TotalSeconds < 20)) return;
            loading = true;
            var t = new Thread(() =>
            {
                List<RecentItem> list = null;
                try { list = Enumerate(); }
                catch (Exception ex) { Log.Write("recent: " + ex.Message); }
                ui.BeginInvoke(new Action(() =>
                {
                    loading = false;
                    if (list == null) return;
                    items = list;
                    loadedAt = DateTime.Now;
                    if (Loaded != null) Loaded();
                }));
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        static List<RecentItem> Enumerate()
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Recent");
            var result = new List<RecentItem>();
            // for screenshots: show the files of a folder instead of the real recent list
            var fake = Environment.GetEnvironmentVariable("CRYSTALUI_RECENT_DIR");
            if (!string.IsNullOrEmpty(fake) && Directory.Exists(fake))
            {
                foreach (var f in new DirectoryInfo(fake).GetFiles().OrderByDescending(f => f.LastWriteTime))
                    result.Add(new RecentItem { Name = f.Name, Path = f.FullName, When = f.LastWriteTime, Folded = AppCatalog.Fold(f.Name), Folder = "Documents", Icon = Shell.Icon(f.FullName, 48) });
                return result;
            }
            if (!Directory.Exists(dir)) return result;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in new DirectoryInfo(dir).GetFiles("*.lnk").OrderByDescending(f => f.LastWriteTime).Take(60))
            {
                var pin = Shell.PinFromShortcut(f.FullName);
                var target = pin.Target;
                if (string.IsNullOrEmpty(target) || !File.Exists(target) || !seen.Add(target)) continue;
                var name = System.IO.Path.GetFileName(target);
                result.Add(new RecentItem
                {
                    Name = name, Path = target, When = f.LastWriteTime, Folded = AppCatalog.Fold(name),
                    Folder = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(target)),
                    Icon = Shell.Icon(target, 48),
                });
                if (result.Count >= 24) break;
            }
            return result;
        }

        public static string Ago(DateTime t)
        {
            var d = DateTime.Now - t;
            if (d.TotalMinutes < 1) return Lang.T("agora", "just now");
            if (d.TotalMinutes < 60) return Lang.T("há " + (int)d.TotalMinutes + " min", (int)d.TotalMinutes + " min ago");
            if (t.Date == DateTime.Today) return Lang.T("há " + (int)d.TotalHours + " h", (int)d.TotalHours + " h ago");
            if (t.Date == DateTime.Today.AddDays(-1)) return Lang.T("ontem", "yesterday");
            int days = (int)Math.Ceiling((DateTime.Today - t.Date).TotalDays);
            if (days < 7) return Lang.T("há " + days + " dias", days + " days ago");
            return t.ToString(Lang.Pt ? "d MMM" : "MMM d", Lang.Culture).Replace(".", "");
        }
    }

    internal class StartMenu : Window
    {
        static StartMenu instance;
        public static bool IsOpen { get { return instance != null && instance.IsVisible; } }

        public static void Toggle()
        {
            if (instance == null) instance = new StartMenu(App.Config);
            if (instance.IsVisible) { instance.HideMenu(); return; }
            if ((DateTime.Now - instance.hiddenAt).TotalMilliseconds < 250) return; // the click that just closed it
            instance.Open();
        }

        public static void CloseMenu() { if (IsOpen) instance.HideMenu(); }

        public static void ApplyConfig(Config cfg)
        {
            WinKeyHook.Pressed = () => Application.Current.Dispatcher.BeginInvoke(new Action(Toggle));
            WinKeyHook.Enable(cfg.CustomStart && cfg.WinKeyStart);
        }

        public static void OpenWindowsStart()
        {
            CloseMenu();
            Native.SendKeys(Native.VK_LWIN);
        }

        const double W = 860, MenuH = 650, Pad = 26, Side = 256;
        readonly Config cfg;
        IntPtr hwnd;
        DateTime hiddenAt;
        string view = "pinned";
        TextBox search;
        TextBlock placeholder;
        Grid body;
        readonly List<Border> results = new List<Border>();
        readonly List<Action> resultActions = new List<Action>();
        int selected;
        readonly TranslateTransform slide = new TranslateTransform();
        Border root;

        StartMenu(Config config)
        {
            cfg = config;
            Title = "CrystalUI.Start";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = W;
            Background = Brushes.Transparent;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            Left = -10000;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(Native.ExStyle(hwnd) | Native.WS_EX_TOOLWINDOW));
            };
            Deactivated += (s, e) => HideMenu();
            PreviewKeyDown += OnKey;
            AppCatalog.Loaded += () => { if (IsVisible && view != "pinned") ShowView(view); };
            RecentFiles.Loaded += () => { if (IsVisible && (view == "pinned" || view == "search")) ShowView(view); };
        }

        // Open / close
        void Open()
        {
            AppCatalog.Refresh(Dispatcher);
            RecentFiles.Refresh(Dispatcher);
            if (cfg.StartPins == null) SeedPins();
            Theme.Apply(cfg);
            Build();
            Height = Math.Min(MenuH, SystemParameters.PrimaryScreenHeight - 120);
            Position();
            Show();
            ApplyBackdrop();
            Activate();
            if (!IsActive && hwnd != IntPtr.Zero) WindowActions.Focus(hwnd);
            search.Focus();
            Keyboard.Focus(search);
            if (Theme.Animate)
            {
                root.Opacity = 0;
                slide.Y = App.Dock != null && App.Dock.AtTopEdge ? -16 : 16;
                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                root.BeginAnimation(OpacityProperty, new DoubleAnimation(1, Theme.Dur(170)));
                slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, Theme.Dur(220)) { EasingFunction = ease });
            }
        }

        void HideMenu()
        {
            if (!IsVisible) return;
            hiddenAt = DateTime.Now;
            Flyout.CloseAll();
            Hide();
        }

        void Position()
        {
            double sw = SystemParameters.PrimaryScreenWidth, sh = SystemParameters.PrimaryScreenHeight;
            Rect bar = App.Dock != null ? App.Dock.Bounds : new Rect((sw - W) / 2, sh - 64, W, 56);
            bool top = App.Dock != null && App.Dock.AtTopEdge;
            // centred over the bar, like a launcher
            Left = Math.Round(Math.Max(8, Math.Min(sw - W - 8, bar.Left + bar.Width / 2 - W / 2)));
            Top = Math.Round(top ? bar.Bottom + 12 : Math.Max(8, bar.Top - Height - 12));
        }

        string MenuBlur { get { return cfg.Style == "dock" ? "strong" : cfg.Blur; } }

        bool Glass { get { return Theme.TransparencyEnabled && MenuBlur != "none"; } }

        void ApplyBackdrop()
        {
            if (hwnd == IntPtr.Zero) return;
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            int corner = 2; // DWM rounds (and clips the blur) at 8 px
            Native.DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
            uint border = 0xFFFFFFFE;
            Native.DwmSetWindowAttributeUInt(hwnd, 34, ref border, 4);
            int state = !Glass ? 0 : MenuBlur == "soft" ? 3 : 4;
            var t = Tokens.BgSecondary;
            var accent = new Native.ACCENTPOLICY { AccentState = state, AccentFlags = 2, GradientColor = state == 4 ? (0x01 << 24) | (t.B << 16) | (t.G << 8) | t.R : 0 };
            int size = Marshal.SizeOf(accent);
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var data = new Native.WINDOWCOMPOSITIONATTRIBDATA { Attrib = 19, pvData = p, cbData = size };
                Native.SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // Layout
        void Build()
        {
            view = "pinned";
            // keep it readable over anything
            double opacity = !Glass ? 1 : Math.Max(0.72, Math.Min(0.9, cfg.Opacity / 100.0 + 0.15));
            root = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(Tokens.BorderWidth),
                BorderBrush = new LinearGradientBrush(Color.FromRgb(0x4A, 0x55, 0x60), Tokens.BorderDefault, 90),
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Theme.WithA(Color.FromRgb(0x1C, 0x22, 0x29), opacity), 0),
                    new GradientStop(Theme.WithA(Tokens.BgSecondary, opacity), 0.4),
                    new GradientStop(Theme.WithA(Tokens.BgBase, opacity), 1),
                }, 90),
                RenderTransform = slide,
            };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            grid.Children.Add(Header());

            var box = SearchBox();
            Grid.SetRow(box, 1);
            grid.Children.Add(box);

            var main = new Grid { Margin = new Thickness(Pad - 8, 0, Pad, Pad - 4) };
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Side) });
            body = new Grid();
            main.Children.Add(body);
            var side = SidePanel();
            Grid.SetColumn(side, 2);
            main.Children.Add(side);
            Grid.SetRow(main, 2);
            grid.Children.Add(main);

            root.Child = grid;
            Content = root;
            ShowView("pinned");
        }

        // header: account, greeting, date, places, power
        FrameworkElement Header()
        {
            var g = new Grid { Margin = new Thickness(Pad, Pad - 4, Pad - 8, 16) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string name = UserName();
            var who = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            who.Children.Add(Avatar(name, 46));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            var first = name.Split(' ')[0];
            if (first.Length > 0) first = char.ToUpper(first[0], CultureInfo.CurrentCulture) + first.Substring(1);
            text.Children.Add(Theme.Heading(Greeting() + ", " + first, 21, true));
            var c = Lang.Culture;
            var date = DateTime.Now.ToString(Lang.Pt ? "dddd, d 'de' MMMM" : "dddd, MMMM d", c);
            date = char.ToUpper(date[0], c) + date.Substring(1);
            var sub = Theme.Label(date, Tokens.TypeCaption, Theme.Muted);
            sub.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(sub);
            who.Children.Add(text);
            var whoBtn = new Border { Child = who, Background = Brushes.Transparent, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Theme.MakeToolTip(Lang.T("Sua conta", "Your account")) };
            whoBtn.MouseLeftButtonUp += (s, e) => { e.Handled = true; HideMenu(); Shell.Run("ms-settings:yourinfo"); };
            g.Children.Add(whoBtn);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(HeaderButton(Theme.Glyph("", 16), Lang.T("Explorador de Arquivos", "File Explorer"), () => Shell.Run("explorer.exe")));
            right.Children.Add(HeaderButton(Theme.Glyph("", 16), Lang.T("Configurações do Windows", "Windows settings"), () => Shell.Run("ms-settings:")));
            right.Children.Add(HeaderButton(Brand.Symbol(18, Theme.AccentColor), Lang.T("Configurações do CrystalUI", "CrystalUI settings"), App.ShowSettings));
            DockButton power = null;
            power = HeaderButton(Theme.Glyph("", 16), Lang.T("Energia", "Power"), null);
            power.Clicked += b => { if (b == MouseButton.Left) PowerMenu(power); };
            right.Children.Add(power);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        static string Greeting()
        {
            int h = DateTime.Now.Hour;
            if (!Lang.Pt) return h < 5 ? "Good evening" : h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening";
            if (!Lang.Pt) return h < 5 ? "Good evening" : h < 12 ? "Good morning" : h < 18 ? "Good afternoon" : "Good evening";
            return h < 5 ? "Boa noite" : h < 12 ? "Bom dia" : h < 18 ? "Boa tarde" : "Boa noite";
        }

        static FrameworkElement Avatar(string name, double size)
        {
            var pic = AccountPicture();
            var ring = new Border
            {
                Width = size + 4, Height = size + 4, CornerRadius = new CornerRadius((size + 4) / 2),
                BorderThickness = new Thickness(2), BorderBrush = Theme.Solid(Theme.WithA(Theme.AccentColor, 0.55)),
            };
            if (pic != null)
                ring.Child = new Ellipse { Width = size - 4, Height = size - 4, Fill = new ImageBrush(pic) { Stretch = Stretch.UniformToFill } };
            else
                ring.Child = new Border
                {
                    CornerRadius = new CornerRadius(size / 2), Background = Theme.Accent,
                    Child = new TextBlock { Text = name.Substring(0, 1).ToUpper(), FontFamily = Theme.Display, FontWeight = FontWeights.Bold, FontSize = size * 0.42, Foreground = Theme.OnAccent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            return ring;
        }

        static ImageSource accountPicture;
        static bool accountPictureLoaded;

        static ImageSource AccountPicture()
        {
            if (accountPictureLoaded) return accountPicture;
            accountPictureLoaded = true;
            try
            {
                var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
                using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AccountPicture\Users\" + sid))
                {
                    if (key == null) return null;
                    foreach (var v in new[] { "Image192", "Image240", "Image96" })
                    {
                        var path = key.GetValue(v) as string;
                        if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                        var bmp = new System.Windows.Media.Imaging.BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 128;
                        bmp.UriSource = new Uri(path);
                        bmp.EndInit();
                        bmp.Freeze();
                        // the default Windows silhouette is grey: the initial looks better than it
                        if (IsGrey(bmp)) return null;
                        return accountPicture = bmp;
                    }
                }
            }
            catch (Exception ex) { Log.Write("account picture: " + ex.Message); }
            return null;
        }

        static bool IsGrey(System.Windows.Media.Imaging.BitmapSource bmp)
        {
            var c = new System.Windows.Media.Imaging.FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = c.PixelWidth, h = c.PixelHeight;
            var px = new byte[w * h * 4];
            c.CopyPixels(px, w * 4, 0);
            for (int i = 0; i < px.Length; i += 4 * 7)
                if (Math.Abs(px[i] - px[i + 1]) > 14 || Math.Abs(px[i + 1] - px[i + 2]) > 14) return false;
            return true;
        }

        DockButton HeaderButton(UIElement content, string tip, Action click)
        {
            var b = new DockButton(content, 40, 40) { ToolTip = Theme.MakeToolTip(tip) };
            if (click != null) b.Clicked += btn => { if (btn == MouseButton.Left) { HideMenu(); click(); } };
            return b;
        }

        // search box
        FrameworkElement SearchBox()
        {
            search = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Theme.Text,
                CaretBrush = Theme.Accent,
                SelectionBrush = Theme.Accent,
                FontFamily = Theme.Font,
                FontSize = 16,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(0),
            };
            placeholder = Theme.Label(Lang.T("Pesquisar apps e arquivos recentes", "Search apps and recent files"), 16, Theme.Faint);
            placeholder.IsHitTestVisible = false;
            var field = new Grid { Margin = new Thickness(14, 0, 14, 0) };
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            field.Children.Add(Theme.Glyph("", 17, Theme.Muted));
            Grid.SetColumn(search, 1);
            Grid.SetColumn(placeholder, 1);
            field.Children.Add(search);
            field.Children.Add(placeholder);
            var hint = new Border
            {
                Child = Theme.Label("Esc", 11, Theme.Faint), Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1), BorderBrush = Theme.Solid(Tokens.BorderDefault), VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(hint, 2);
            field.Children.Add(hint);
            var box = new Border
            {
                Height = 48,
                CornerRadius = new CornerRadius(12),
                Background = Theme.Solid(Theme.WithA(Tokens.BgBase, 0.55)),
                BorderThickness = new Thickness(Tokens.BorderWidth),
                BorderBrush = Theme.Solid(Tokens.BorderDefault),
                Child = field,
                Margin = new Thickness(Pad, 0, Pad, 20),
                Cursor = Cursors.IBeam,
            };
            box.MouseLeftButtonDown += (s, e) => search.Focus();
            search.GotKeyboardFocus += (s, e) => box.BorderBrush = Theme.Solid(Theme.WithA(Theme.AccentColor, 0.7));
            search.LostKeyboardFocus += (s, e) => box.BorderBrush = Theme.Solid(Tokens.BorderDefault);
            search.TextChanged += (s, e) =>
            {
                placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                ShowView(search.Text.Trim().Length > 0 ? "search" : "pinned");
            };
            return box;
        }

        void ShowView(string v)
        {
            view = v;
            body.Children.Clear();
            results.Clear();
            resultActions.Clear();
            selected = 0;
            if (v == "all") body.Children.Add(AllView());
            else if (v == "search") body.Children.Add(SearchView(search.Text.Trim()));
            else body.Children.Add(PinnedView());
        }

        static FrameworkElement SectionHeader(string title, string action, Action click, bool back = false)
        {
            var g = new Grid { Margin = new Thickness(8, 0, 2, 10), Height = 28 };
            var t = Theme.Heading(title, 15, true);
            t.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(t);
            if (action != null)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                var gl = Theme.Glyph(back ? "" : "", 10, Theme.Muted);
                var lb = Theme.Label(action, 12.5, Theme.Muted);
                if (back) { gl.Margin = new Thickness(0, 1, 8, 0); sp.Children.Add(gl); sp.Children.Add(lb); }
                else { gl.Margin = new Thickness(8, 1, 0, 0); sp.Children.Add(lb); sp.Children.Add(gl); }
                var btn = new Border
                {
                    Child = sp, Padding = new Thickness(12, 4, 12, 5), CornerRadius = new CornerRadius(14),
                    Background = Theme.Solid(Theme.WithA(Colors.White, 0.05)), BorderBrush = Theme.Solid(Theme.WithA(Colors.White, 0.07)),
                    BorderThickness = new Thickness(Tokens.BorderWidth), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand,
                };
                btn.MouseEnter += (s, e) => { btn.Background = Theme.Solid(Theme.WithA(Colors.White, 0.1)); lb.Foreground = Theme.Text; gl.Foreground = Theme.Text; };
                btn.MouseLeave += (s, e) => { btn.Background = Theme.Solid(Theme.WithA(Colors.White, 0.05)); lb.Foreground = Theme.Muted; gl.Foreground = Theme.Muted; };
                btn.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
                g.Children.Add(btn);
            }
            return g;
        }

        static Border Card(UIElement content, Thickness margin)
        {
            return new Border
            {
                Child = content,
                Margin = margin,
                Padding = new Thickness(14, 12, 14, 14),
                CornerRadius = new CornerRadius(12),
                Background = Theme.Solid(Theme.WithA(Colors.White, 0.035)),
                BorderThickness = new Thickness(1),
                BorderBrush = Theme.Solid(Theme.WithA(Colors.White, 0.06)),
            };
        }

        // pinned + recent
        FrameworkElement PinnedView()
        {
            var dp = new DockPanel { LastChildFill = true };
            var header = SectionHeader(Lang.T("Fixados", "Pinned"), Lang.T("Todos os apps", "All apps"), () => ShowView("all"));
            DockPanel.SetDock(header, Dock.Top);
            dp.Children.Add(header);
            var wrap = new WrapPanel();
            foreach (var pin in cfg.StartPins) wrap.Children.Add(Tile(pin));
            if (cfg.StartPins.Count == 0)
            {
                var empty = Theme.Label(Lang.T("Nada fixado ainda. Em \"Todos os apps\", clique com o botão direito num app e escolha \"Fixar no Iniciar\".", "Nothing pinned yet. In \"All apps\", right-click an app and choose \"Pin to Start\"."), Tokens.TypeCaption, Theme.Muted);
                empty.Margin = new Thickness(8, 8, 8, 0);
                empty.TextWrapping = TextWrapping.Wrap;
                wrap.Children.Add(empty);
            }
            var pins = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, MaxHeight = 2 * 96 };
            DockPanel.SetDock(pins, Dock.Top);
            dp.Children.Add(pins);

            var rh = SectionHeader(Lang.T("Recentes", "Recent"), Lang.T("Mais", "More"), () => { HideMenu(); Shell.Run("shell:recent"); });
            rh.Margin = new Thickness(8, 14, 2, 8);
            DockPanel.SetDock(rh, Dock.Top);
            dp.Children.Add(rh);

            var items = RecentFiles.Items;
            if (items == null) dp.Children.Add(Note(Lang.T("Carregando arquivos recentes…", "Loading recent files…")));
            else if (items.Count == 0) dp.Children.Add(Note(Lang.T("Os arquivos que você abrir vão aparecer aqui.", "Files you open will show up here.")));
            else
            {
                var recent = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
                int pinRows = Math.Max(1, Math.Min(2, (cfg.StartPins.Count + 5) / 6));
                foreach (var r in items.Take(pinRows == 1 ? 8 : 6)) recent.Children.Add(RecentRow(r));
                dp.Children.Add(recent);
            }
            return dp;
        }

        static UIElement Note(string text)
        {
            var l = Theme.Label(text, Tokens.TypeCaption, Theme.Muted);
            l.Margin = new Thickness(8, 4, 8, 0);
            l.TextWrapping = TextWrapping.Wrap;
            l.VerticalAlignment = VerticalAlignment.Top;
            return l;
        }

        static ImageSource IconFor(Pin p, int px)
        {
            if (!string.IsNullOrEmpty(p.Path)) { var i = Shell.Icon(p.Path, px); if (i != null) return i; }
            if (!string.IsNullOrEmpty(p.Aumid)) return Shell.Icon("shell:AppsFolder\\" + p.Aumid, px);
            return null;
        }

        FrameworkElement Tile(Pin pin)
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var img = new Image { Source = IconFor(pin, 96), Width = 42, Height = 42, Margin = new Thickness(0, 0, 0, 8) };
            img.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.3, Direction = 270 };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock
            {
                Text = Shell.NameOf(pin), FontSize = 12, Foreground = Theme.Text, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 82, HorizontalAlignment = HorizontalAlignment.Center,
            });
            var tile = new DockButton(sp, 88, 92) { ToolTip = Theme.MakeToolTip(Shell.NameOf(pin)), Margin = new Thickness(0, 0, 0, 4) };
            tile.Clicked += b =>
            {
                if (b == MouseButton.Left) Launch(pin, false);
                else if (b == MouseButton.Right) PinnedMenu(tile, pin);
            };
            return tile;
        }

        void PinnedMenu(UIElement anchor, Pin pin)
        {
            var f = NewFlyout(anchor, 230);
            f.AddHeader(Shell.NameOf(pin));
            f.AddItem(Lang.T("Abrir", "Open"), () => Launch(pin, false), glyph: "");
            if (CanElevate(pin)) f.AddItem(Lang.T("Executar como administrador", "Run as administrator"), () => Launch(pin, true), glyph: "");
            int i = cfg.StartPins.IndexOf(pin);
            if (i > 0) f.AddItem(Lang.T("Mover para o início", "Move to front"), () => { cfg.StartPins.Remove(pin); cfg.StartPins.Insert(0, pin); SavePins(); }, glyph: "");
            f.AddItem(Lang.T("Desafixar do Iniciar", "Unpin from Start"), () => { cfg.StartPins.Remove(pin); SavePins(); }, glyph: "");
            f.Show();
        }

        // rows (apps, files, actions)
        Border ResultRow(ImageSource icon, string glyph, string title, string subtitle, Action open, Action<Border> menu, double height = 0)
        {
            var g = new Grid { Margin = new Thickness(10, 0, 10, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Left };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                g.Children.Add(img);
            }
            else
            {
                var gl = Theme.Glyph(glyph ?? "", 18, Theme.Muted);
                gl.HorizontalAlignment = HorizontalAlignment.Left;
                gl.Margin = new Thickness(5, 0, 0, 0);
                g.Children.Add(gl);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, FontSize = 14, Foreground = Theme.Text, TextTrimming = TextTrimming.CharacterEllipsis });
            if (subtitle != null) text.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 1, 0, 0) });
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var row = new Border
            {
                Child = g, Height = height > 0 ? height : subtitle != null ? 52 : 42, CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = title.Length > 30 ? Theme.MakeToolTip(title) : null,
            };
            int index = results.Count;
            row.MouseEnter += (s, e) => { if (view != "search" || index != selected) row.Background = Theme.Hover; };
            row.MouseLeave += (s, e) => Paint();
            row.MouseLeftButtonUp += (s, e) => { e.Handled = true; open(); };
            if (menu != null) row.MouseRightButtonUp += (s, e) => { e.Handled = true; menu(row); };
            results.Add(row);
            resultActions.Add(open);
            return row;
        }

        Border AppRow(AppEntry a, string subtitle = null)
        {
            return ResultRow(a.Icon, null, a.Name, subtitle, () => Launch(a.StartPin(), false), row => AppMenu(row, a));
        }

        Border RecentRow(RecentItem r)
        {
            string sub = RecentFiles.Ago(r.When) + (string.IsNullOrEmpty(r.Folder) ? "" : " · " + r.Folder);
            return ResultRow(r.Icon, "", r.Name, sub, () => { HideMenu(); Shell.Run(r.Path); }, row => FileMenu(row, r), 54);
        }

        void FileMenu(UIElement anchor, RecentItem r)
        {
            var f = NewFlyout(anchor, 250);
            f.AddHeader(r.Name);
            f.AddItem(Lang.T("Abrir", "Open"), () => { HideMenu(); Shell.Run(r.Path); }, glyph: "");
            f.AddItem(Lang.T("Abrir local do arquivo", "Open file location"), () => { HideMenu(); Shell.Run("explorer.exe", "/select,\"" + r.Path + "\""); }, glyph: "");
            f.AddItem(Lang.T("Copiar caminho", "Copy path"), () => { try { Clipboard.SetText(r.Path); } catch { } }, glyph: "");
            f.Show();
        }

        void AppMenu(UIElement anchor, AppEntry a)
        {
            var f = NewFlyout(anchor, 240);
            f.AddHeader(a.Name);
            f.AddItem(Lang.T("Abrir", "Open"), () => Launch(a.StartPin(), false), glyph: "");
            if (a.Exe != null) f.AddItem(Lang.T("Executar como administrador", "Run as administrator"), () => Launch(a.TaskbarPin(), true), glyph: "");
            var existing = cfg.StartPins.FirstOrDefault(p => string.Equals(p.Aumid, a.Parsing, StringComparison.OrdinalIgnoreCase));
            if (existing == null) f.AddItem(Lang.T("Fixar no Iniciar", "Pin to Start"), () => { cfg.StartPins.Add(a.StartPin()); SavePins(); }, glyph: "");
            else f.AddItem(Lang.T("Desafixar do Iniciar", "Unpin from Start"), () => { cfg.StartPins.Remove(existing); SavePins(); }, glyph: "");
            var tp = a.TaskbarPin();
            bool onBar = cfg.Pins.Any(p => (tp.Target != null && string.Equals(p.Target, tp.Target, StringComparison.OrdinalIgnoreCase))
                                         || (tp.Aumid != null && string.Equals(p.Aumid, tp.Aumid, StringComparison.OrdinalIgnoreCase)));
            if (!onBar) f.AddItem(Lang.T("Fixar na barra", "Pin to the bar"), () => { cfg.Pins.Add(tp); App.ConfigChanged(); }, glyph: "");
            f.Show();
        }

        // all apps
        FrameworkElement AllView()
        {
            var dp = new DockPanel();
            var header = SectionHeader(Lang.T("Todos os apps", "All apps"), Lang.T("Voltar", "Back"), () => ShowView("pinned"), true);
            DockPanel.SetDock(header, Dock.Top);
            dp.Children.Add(header);
            var list = new StackPanel();
            var apps = AppCatalog.Apps;
            if (apps == null) list.Children.Add(Note(Lang.T("Carregando a lista de apps…", "Loading apps…")));
            else
            {
                string last = null;
                foreach (var a in apps)
                {
                    string letter = Letter(a);
                    if (letter != last)
                    {
                        last = letter;
                        list.Children.Add(new TextBlock { Text = letter, FontFamily = Theme.Display, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Theme.Accent, Margin = new Thickness(14, list.Children.Count == 0 ? 0 : 12, 0, 4) });
                    }
                    list.Children.Add(AppRow(a));
                }
            }
            dp.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false });
            return dp;
        }

        static string Letter(AppEntry a)
        {
            var c = a.Folded.Length > 0 ? char.ToUpperInvariant(a.Folded[0]) : '#';
            return c >= 'A' && c <= 'Z' ? c.ToString() : "#";
        }

        // search
        FrameworkElement SearchView(string query)
        {
            var list = new StackPanel();
            string q = AppCatalog.Fold(query);
            var apps = AppCatalog.Apps;
            list.Children.Add(SectionHeader("Apps", null, null));
            if (apps == null) list.Children.Add(Note(Lang.T("Carregando a lista de apps…", "Loading apps…")));
            else
            {
                var hits = apps.Select(a => new { a, rank = Rank(a.Folded, q) }).Where(x => x.rank > 0)
                               .OrderByDescending(x => x.rank).ThenBy(x => x.a.Name.Length).Take(8).ToList();
                for (int i = 0; i < hits.Count; i++) list.Children.Add(AppRow(hits[i].a, i == 0 ? Lang.T("Aplicativo · Enter para abrir", "App · Enter to open") : null));
                if (hits.Count == 0) list.Children.Add(Note(Lang.T("Nenhum app encontrado.", "No apps found.")));
            }
            var files = RecentFiles.Items;
            if (files != null)
            {
                var fh = files.Select(r => new { r, rank = Rank(r.Folded, q) }).Where(x => x.rank > 0)
                              .OrderByDescending(x => x.rank).ThenByDescending(x => x.r.When).Take(5).ToList();
                if (fh.Count > 0)
                {
                    var h = SectionHeader(Lang.T("Arquivos recentes", "Recent files"), null, null);
                    h.Margin = new Thickness(8, 14, 2, 8);
                    list.Children.Add(h);
                    foreach (var x in fh) list.Children.Add(RecentRow(x.r));
                }
            }
            // always offer the Windows search for files, settings and the web
            Action searchWindows = () => { HideMenu(); Native.SendKeys(Native.VK_LWIN, (ushort)'S'); };
            var web = ResultRow(null, "", Lang.T(Lang.T("Pesquisar “" + query + "” no Windows", "Search Windows for “" + query + "”"), "Search Windows for “" + query + "”"), Lang.T("Arquivos, configurações e web", "Files, settings and the web"), searchWindows, null);
            web.Margin = new Thickness(0, 8, 0, 0);
            list.Children.Add(web);
            Paint();
            return new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
        }

        static int Rank(string name, string q)
        {
            if (q.Length == 0) return 0;
            if (name.StartsWith(q, StringComparison.Ordinal)) return 3;
            int i = name.IndexOf(q, StringComparison.Ordinal);
            if (i < 0) return 0;
            return i > 0 && !char.IsLetterOrDigit(name[i - 1]) ? 2 : 1;
        }

        void Paint()
        {
            for (int i = 0; i < results.Count; i++)
                results[i].Background = view == "search" && i == selected ? Theme.AccentSoft : Brushes.Transparent;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (search.Text.Length > 0) search.Text = "";
                else if (view == "all") ShowView("pinned");
                else HideMenu();
                e.Handled = true;
            }
            else if (view == "search" && results.Count > 0)
            {
                if (e.Key == Key.Down) { selected = Math.Min(results.Count - 1, selected + 1); Paint(); results[selected].BringIntoView(); e.Handled = true; }
                else if (e.Key == Key.Up) { selected = Math.Max(0, selected - 1); Paint(); results[selected].BringIntoView(); e.Handled = true; }
                else if (e.Key == Key.Enter) { resultActions[selected](); e.Handled = true; }
            }
        }

        // side: folders + this PC
        FrameworkElement SidePanel()
        {
            var sp = new StackPanel();

            var folders = new StackPanel();
            var fh = Theme.Heading(Lang.T("Pastas", "Folders"), 14, true);
            fh.Margin = new Thickness(2, 0, 0, 8);
            folders.Children.Add(fh);
            var fg = new UniformGrid { Columns = 3 };
            fg.Children.Add(Folder(Lang.T("Documentos", "Documents"), "shell:Personal", ""));
            fg.Children.Add(Folder("Downloads", "shell:Downloads", ""));
            fg.Children.Add(Folder(Lang.T("Imagens", "Pictures"), "shell:My Pictures", ""));
            fg.Children.Add(Folder(Lang.T("Músicas", "Music"), "shell:My Music", ""));
            fg.Children.Add(Folder(Lang.T("Vídeos", "Videos"), "shell:My Video", ""));
            fg.Children.Add(Folder(Lang.T("Área de trabalho", "Desktop"), "shell:Desktop", ""));
            folders.Children.Add(fg);
            sp.Children.Add(Card(folders, new Thickness(0, 0, 0, 12)));

            var pc = new StackPanel();
            var ph = Theme.Heading(Lang.T("Este computador", "This PC"), 14, true);
            ph.Margin = new Thickness(2, 0, 0, 12);
            pc.Children.Add(ph);
            try
            {
                var sysDrive = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
                var d = new DriveInfo(sysDrive);
                if (d.IsReady)
                {
                    double used = 1 - (double)d.AvailableFreeSpace / d.TotalSize;
                    pc.Children.Add(Meter("", Lang.T("Disco (", "Disk (") + sysDrive.TrimEnd('\\') + ")", Gb(d.AvailableFreeSpace) + Lang.T(" livres de ", " free of ") + Gb(d.TotalSize), used));
                }
            }
            catch { }
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                ulong usedMem = mem.ullTotalPhys - mem.ullAvailPhys;
                pc.Children.Add(Meter("", Lang.T("Memória", "Memory"), Gb((long)usedMem) + Lang.T(" de ", " of ") + Gb((long)mem.ullTotalPhys) + Lang.T(" em uso", " used"), (double)usedMem / mem.ullTotalPhys));
            }
            Native.SYSTEM_POWER_STATUS ps;
            if (Native.GetSystemPowerStatus(out ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255 && ps.BatteryLifePercent <= 100)
            {
                bool charging = ps.ACLineStatus == 1;
                pc.Children.Add(Meter(charging ? "" : "", Lang.T("Bateria", "Battery"), ps.BatteryLifePercent + "%" + (charging ? Lang.T(" · carregando", " · charging") : ""), ps.BatteryLifePercent / 100.0, true));
            }
            var up = TimeSpan.FromMilliseconds(GetTickCount64());
            var upText = up.TotalDays >= 1 ? (int)up.TotalDays + " d " + up.Hours + " h" : up.Hours > 0 ? up.Hours + " h " + up.Minutes + " min" : up.Minutes + " min";
            var upRow = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            var upl = new StackPanel { Orientation = Orientation.Horizontal };
            var upg = Theme.Glyph("", 13, Theme.Muted);
            upg.Margin = new Thickness(0, 1, 8, 0);
            upl.Children.Add(upg);
            upl.Children.Add(Theme.Label(Lang.T("Ligado há", "Up for"), 12.5, Theme.Muted));
            upRow.Children.Add(upl);
            var upv = Theme.Label(upText, 12.5, Theme.Text);
            upv.HorizontalAlignment = HorizontalAlignment.Right;
            upRow.Children.Add(upv);
            pc.Children.Add(upRow);
            var pcCard = Card(pc, new Thickness(0));
            pcCard.Cursor = Cursors.Hand;
            pcCard.ToolTip = Theme.MakeToolTip(Lang.T("Abrir o Gerenciador de Tarefas", "Open Task Manager"));
            pcCard.MouseLeftButtonUp += (s, e) => { e.Handled = true; HideMenu(); Shell.Run("taskmgr.exe"); };
            sp.Children.Add(pcCard);
            return sp;
        }

        FrameworkElement Folder(string name, string shellPath, string glyph)
        {
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var icon = Shell.Icon(shellPath, 64);
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 30, Height = 30, Margin = new Thickness(0, 0, 0, 6) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                sp.Children.Add(img);
            }
            else
            {
                var gl = Theme.Glyph(glyph, 20, Theme.Accent);
                gl.Margin = new Thickness(0, 4, 0, 8);
                sp.Children.Add(gl);
            }
            sp.Children.Add(new TextBlock { Text = name, FontSize = 11.5, Foreground = Theme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 68, HorizontalAlignment = HorizontalAlignment.Center });
            var b = new DockButton(sp, 70, 66) { ToolTip = Theme.MakeToolTip(name), Margin = new Thickness(0) };
            b.Clicked += btn => { if (btn == MouseButton.Left) { HideMenu(); Shell.Run(shellPath); } };
            return b;
        }

        static FrameworkElement Meter(string glyph, string label, string value, double fraction, bool battery = false)
        {
            fraction = Math.Max(0, Math.Min(1, fraction));
            var sp = new StackPanel { Margin = new Thickness(2, 0, 2, 12) };
            var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            var g = Theme.Glyph(glyph, 13, Theme.Muted);
            g.Margin = new Thickness(0, 1, 8, 0);
            top.Children.Add(g);
            top.Children.Add(Theme.Label(label, 13, Theme.Text));
            sp.Children.Add(top);
            var bar = new Grid { Height = 6 };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, fraction), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - fraction), GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(3), Background = Theme.Solid(Theme.WithA(Colors.White, 0.08)) };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bool warn = battery ? fraction < 0.2 : fraction > 0.9;
            bar.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(3),
                Background = warn ? Theme.Solid(Tokens.AccentAmber)
                           : (Brush)new LinearGradientBrush(Theme.WithA(Theme.AccentColor, 0.55), Theme.AccentColor, 0),
            });
            sp.Children.Add(bar);
            var v = Theme.Label(value, 11.5, Theme.Muted);
            v.Margin = new Thickness(0, 5, 0, 0);
            sp.Children.Add(v);
            return sp;
        }

        static string Gb(long bytes)
        {
            double gb = bytes / 1073741824.0;
            return (gb >= 100 ? gb.ToString("0", CultureInfo.CurrentCulture) : gb.ToString("0.0", CultureInfo.CurrentCulture)) + " GB";
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();

        void PowerMenu(UIElement anchor)
        {
            var f = NewFlyout(anchor, 230);
            f.AddItem(Lang.T("Bloquear", "Lock"), () => { HideMenu(); Native.LockWorkStation(); }, glyph: "");
            f.AddItem(Lang.T("Suspender", "Sleep"), () => { HideMenu(); Native.SetSuspendState(false, false, false); }, glyph: "");
            f.AddItem(Lang.T("Reiniciar", "Restart"), () => { HideMenu(); Shell.Run("shutdown.exe", "/r /t 0"); }, glyph: "");
            f.AddItem(Lang.T("Desligar", "Shut down"), () => { HideMenu(); Shell.Run("shutdown.exe", "/s /hybrid /t 0"); }, glyph: "");
            f.AddItem(Lang.T("Sair da conta", "Sign out"), () => { HideMenu(); Native.ExitWindowsEx(0, 0); }, glyph: "");
            f.AddSeparator();
            f.AddItem(Lang.T("Abrir o Iniciar do Windows", "Open Windows Start"), OpenWindowsStart, glyph: "");
            f.Show();
        }

        static string UserName()
        {
            // CRYSTALUI_DEMO_NAME: a stand-in name for screenshots
            var demo = Environment.GetEnvironmentVariable("CRYSTALUI_DEMO_NAME");
            if (!string.IsNullOrEmpty(demo)) return demo;
            try
            {
                var sb = new StringBuilder(256);
                uint size = 256;
                if (Native.GetUserNameEx(3, sb, ref size) && sb.Length > 0) return sb.ToString(); // NameDisplay
            }
            catch { }
            var n = Environment.UserName;
            return string.IsNullOrEmpty(n) ? Lang.T("Usuário", "User") : n;
        }

        // Actions
        Flyout NewFlyout(UIElement anchor, double width)
        {
            bool saved = Flyout.Above;
            Flyout.Above = anchor.TranslatePoint(new Point(), this).Y > ActualHeight / 2;
            var f = new Flyout(anchor, width);
            Flyout.Above = saved;
            return f;
        }

        static bool CanElevate(Pin p)
        {
            var path = p.Path ?? "";
            return path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
        }

        void Launch(Pin pin, bool admin)
        {
            HideMenu();
            if (!Shell.Launch(pin, admin) && pin.Aumid != null && pin.Path != null)
                Shell.Launch(new Pin { Name = pin.Name, Aumid = pin.Aumid }, admin);
        }

        void SavePins()
        {
            cfg.Save();
            if (IsVisible && view == "pinned") ShowView("pinned");
        }

        void SeedPins()
        {
            cfg.StartPins = new List<Pin>();
            foreach (var p in cfg.Pins) cfg.StartPins.Add(new Pin { Name = p.Name, Path = p.Path, Target = p.Target, Aumid = p.Aumid, Args = p.Args });
            const string settings = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
            cfg.StartPins.Add(new Pin { Name = Lang.T("Configurações", "Settings"), Path = "shell:AppsFolder\\" + settings, Aumid = settings });
            cfg.Save();
        }
    }
}
