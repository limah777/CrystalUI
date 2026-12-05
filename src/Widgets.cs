using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CrystalUI
{
    // Glass cards on the wallpaper: clock, what's playing, the PC, the weather.
    // The window is owned by the desktop and pinned to the bottom of the z-order,
    // so it stays behind every app and survives "show desktop".
    internal class DesktopWidgets : Window
    {
        const double W = 320;
        static DesktopWidgets instance;

        readonly Config cfg;
        IntPtr hwnd;
        readonly DispatcherTimer timer;
        int tick;
        long lastIdle, lastTotal;
        bool mediaBusy;

        TextBlock time, date;
        Border mediaCard, weatherCard;
        TextBlock mediaTitle, mediaArtist, playGlyph;
        TextBlock weatherPlace, weatherTemp, weatherText, weatherRange, weatherGlyph;
        StackPanel systemRows;

        public static void Apply(Config c)
        {
            if (c.Widgets)
            {
                if (instance == null) { instance = new DesktopWidgets(c); instance.Show(); }
                instance.Build();
            }
            else Stop();
        }

        public static void Stop()
        {
            if (instance == null) return;
            instance.timer.Stop();
            instance.Close();
            instance = null;
        }

        DesktopWidgets(Config config)
        {
            cfg = config;
            Title = "CrystalUI.Widgets";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Width = W;
            SizeToContent = SizeToContent.Height;
            FontFamily = Theme.Font;
            Foreground = Theme.Text;
            UseLayoutRounding = true;
            Left = -10000;
            SourceInitialized += (s, e) =>
            {
                hwnd = new WindowInteropHelper(this).Handle;
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(Native.ExStyle(hwnd) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
                var desktop = Native.FindWindow("Progman", null);
                if (desktop != IntPtr.Zero) Native.SetWindowLongPtr(hwnd, -8, desktop); // GWLP_HWNDPARENT: owner
                HwndSource.FromHwnd(hwnd).AddHook(WndProc);
                ToBottom();
            };
            SizeChanged += (s, e) => Place();
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            Weather.Updated += ShowWeather;
            SystemParameters.StaticPropertyChanged += OnSystemChanged;
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x46) // WM_WINDOWPOSCHANGING: never come above other windows
            {
                var pos = (Native.WINDOWPOS)Marshal.PtrToStructure(l, typeof(Native.WINDOWPOS));
                if ((pos.flags & Native.SWP_NOZORDER) == 0)
                {
                    pos.hwndInsertAfter = new IntPtr(1); // HWND_BOTTOM
                    Marshal.StructureToPtr(pos, l, false);
                }
            }
            else if (msg == 0x21) // WM_MOUSEACTIVATE
            {
                handled = true;
                return new IntPtr(3); // MA_NOACTIVATE
            }
            return IntPtr.Zero;
        }

        void ToBottom()
        {
            if (hwnd != IntPtr.Zero) Native.SetWindowPos(hwnd, new IntPtr(1), 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        void Place()
        {
            var wa = SystemParameters.WorkArea;
            Left = cfg.WidgetSide == "left" ? wa.Left + 28 : wa.Right - W - 28;
            Top = wa.Top + 28;
        }

        // Layout
        void Build()
        {
            Theme.Apply(cfg);
            var stack = new StackPanel();
            mediaCard = weatherCard = null;
            systemRows = null;

            if (cfg.WidgetClock)
            {
                var sp = new StackPanel();
                time = Theme.Heading("", 64, true);
                time.LineHeight = 70;
                sp.Children.Add(time);
                date = Theme.Label("", Tokens.TypeBody, Theme.Muted);
                date.Margin = new Thickness(2, 2, 0, 0);
                sp.Children.Add(date);
                stack.Children.Add(Card(sp));
            }
            else time = date = null;

            if (cfg.WidgetMedia)
            {
                var sp = new StackPanel();
                sp.Children.Add(Caption("", Lang.T("Tocando agora", "Now playing")));
                mediaTitle = Theme.Label("", 16, Theme.Text, true);
                mediaTitle.TextWrapping = TextWrapping.NoWrap;
                mediaTitle.TextTrimming = TextTrimming.CharacterEllipsis;
                mediaTitle.Margin = new Thickness(0, 10, 0, 2);
                sp.Children.Add(mediaTitle);
                mediaArtist = Theme.Label("", Tokens.TypeCaption, Theme.Muted);
                mediaArtist.TextWrapping = TextWrapping.NoWrap;
                mediaArtist.TextTrimming = TextTrimming.CharacterEllipsis;
                sp.Children.Add(mediaArtist);
                var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 12, 0, 0) };
                controls.Children.Add(RoundButton("", () => Media.Send(-1, RefreshMediaSoon), false));
                TextBlock g;
                controls.Children.Add(RoundButton("", () => Media.Send(0, RefreshMediaSoon), true, out g));
                playGlyph = g;
                controls.Children.Add(RoundButton("", () => Media.Send(1, RefreshMediaSoon), false));
                sp.Children.Add(controls);
                mediaCard = Card(sp);
                mediaCard.Visibility = Visibility.Collapsed;
                stack.Children.Add(mediaCard);
            }

            if (cfg.WidgetSystem)
            {
                var sp = new StackPanel();
                sp.Children.Add(Caption("", Lang.T("Este computador", "This PC")));
                systemRows = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
                sp.Children.Add(systemRows);
                var card = Card(sp);
                card.Cursor = Cursors.Hand;
                card.ToolTip = Theme.MakeToolTip(Lang.T("Abrir o Gerenciador de Tarefas", "Open Task Manager"));
                card.MouseLeftButtonUp += (s, e) => Shell.Run("taskmgr.exe");
                stack.Children.Add(card);
            }

            if (cfg.WidgetWeather && !string.IsNullOrEmpty(cfg.WeatherPlace))
            {
                var sp = new StackPanel();
                weatherPlace = Theme.Label(cfg.WeatherPlace, Tokens.TypeCaption, Theme.Muted);
                sp.Children.Add(weatherPlace);
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
                weatherGlyph = Theme.Glyph("", 30, Theme.Accent);
                weatherGlyph.Margin = new Thickness(0, 0, 14, 0);
                row.Children.Add(weatherGlyph);
                weatherTemp = Theme.Heading("", 40, true);
                row.Children.Add(weatherTemp);
                sp.Children.Add(row);
                weatherText = Theme.Label("", Tokens.TypeBody, Theme.Text);
                weatherText.Margin = new Thickness(0, 4, 0, 0);
                sp.Children.Add(weatherText);
                weatherRange = Theme.Label("", Tokens.TypeCaption, Theme.Muted);
                sp.Children.Add(weatherRange);
                weatherCard = Card(sp);
                weatherCard.Visibility = Visibility.Collapsed;
                stack.Children.Add(weatherCard);
            }

            Content = stack;
            Visibility = stack.Children.Count > 0 ? Visibility.Visible : Visibility.Hidden;
            Place();
            tick = 0;
            Tick();
            ShowWeather();
            Weather.Refresh(Dispatcher);
        }

        static Border Card(UIElement child)
        {
            return new Border
            {
                CornerRadius = new CornerRadius(14),
                Background = Theme.Solid(Theme.WithA(Tokens.BgSecondary, 0.66)),
                BorderBrush = Theme.Solid(Theme.WithA(Colors.White, 0.08)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(20, 16, 20, 18),
                Margin = new Thickness(0, 0, 0, 12),
                Child = child,
            };
        }

        static UIElement Caption(string glyph, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var g = Theme.Glyph(glyph, 13, Theme.Accent);
            g.Margin = new Thickness(0, 1, 8, 0);
            sp.Children.Add(g);
            sp.Children.Add(Theme.Label(text, Tokens.TypeCaption, Theme.Muted, true));
            return sp;
        }

        static Border RoundButton(string glyph, Action click, bool primary)
        {
            TextBlock g;
            return RoundButton(glyph, click, primary, out g);
        }

        static Border RoundButton(string glyph, Action click, bool primary, out TextBlock g)
        {
            g = Theme.Glyph(glyph, primary ? 15 : 13, primary ? Theme.OnAccent : Theme.Text);
            var normal = primary ? Theme.Accent : Brushes.Transparent;
            var b = new Border
            {
                Width = 36, Height = 36,
                CornerRadius = new CornerRadius(18),
                Background = normal,
                Margin = new Thickness(0, 0, 6, 0),
                Child = g,
                Cursor = Cursors.Hand,
            };
            if (!primary)
            {
                b.MouseEnter += (s, e) => b.Background = Theme.Hover;
                b.MouseLeave += (s, e) => b.Background = normal;
            }
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            return b;
        }

        static UIElement Meter(string label, string value, double fraction)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var top = new Grid();
            top.Children.Add(Theme.Label(label, Tokens.TypeCaption, Theme.Text));
            var v = Theme.Label(value, Tokens.TypeCaption, Theme.Muted);
            v.HorizontalAlignment = HorizontalAlignment.Right;
            top.Children.Add(v);
            sp.Children.Add(top);
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 6, 0, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Theme.Track });
            var fill = new Border { CornerRadius = new CornerRadius(2), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
            bar.Children.Add(fill);
            bar.SizeChanged += (s, e) => fill.Width = Math.Max(0, Math.Min(1, fraction)) * bar.ActualWidth;
            sp.Children.Add(bar);
            return sp;
        }

        // Updates
        void Tick()
        {
            var now = DateTime.Now;
            if (time != null)
            {
                time.Text = now.ToString("HH:mm");
                var d = now.ToString(Lang.Pt ? "dddd, d 'de' MMMM" : "dddd, MMMM d", Lang.Culture);
                date.Text = char.ToUpper(d[0], Lang.Culture) + d.Substring(1);
            }
            if (systemRows != null && tick % 3 == 0) ShowSystem();
            if (mediaCard != null && tick % 2 == 0) RefreshMedia();
            if (tick % 600 == 0 && tick > 0) Weather.Refresh(Dispatcher);
            if (tick % 30 == 0) ToBottom();
            tick++;
        }

        void ShowSystem()
        {
            systemRows.Children.Clear();
            long idle, kernel, user;
            if (Native.GetSystemTimes(out idle, out kernel, out user))
            {
                long total = kernel + user;
                if (lastTotal > 0 && total > lastTotal)
                {
                    double busy = 1 - (double)(idle - lastIdle) / (total - lastTotal);
                    systemRows.Children.Add(Meter(Lang.T("Processador", "Processor"), Math.Round(busy * 100) + "%", busy));
                }
                lastIdle = idle;
                lastTotal = total;
            }
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                double used = 1 - (double)mem.ullAvailPhys / mem.ullTotalPhys;
                systemRows.Children.Add(Meter(Lang.T("Memória", "Memory"), Math.Round(used * 100) + "%", used));
            }
            Native.SYSTEM_POWER_STATUS ps;
            if (Native.GetSystemPowerStatus(out ps) && ps.BatteryFlag != 128 && ps.BatteryFlag != 255 && ps.BatteryLifePercent <= 100)
            {
                string v = ps.BatteryLifePercent + "%" + (ps.ACLineStatus == 1 ? Lang.T(" · carregando", " · charging") : "");
                systemRows.Children.Add(Meter(Lang.T("Bateria", "Battery"), v, ps.BatteryLifePercent / 100.0));
            }
            try
            {
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                if (d.IsReady)
                {
                    double used = 1 - (double)d.AvailableFreeSpace / d.TotalSize;
                    systemRows.Children.Add(Meter(Lang.T("Disco", "Disk"), Math.Round(d.AvailableFreeSpace / 1073741824.0) + Lang.T(" GB livres", " GB free"), used));
                }
            }
            catch { }
        }

        void RefreshMediaSoon()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                t.Tick += (s, e) => { t.Stop(); RefreshMedia(); };
                t.Start();
            }));
        }

        void RefreshMedia()
        {
            if (mediaBusy) return;
            mediaBusy = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var info = Media.Read();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    mediaBusy = false;
                    if (mediaCard == null) return;
                    mediaCard.Visibility = info == null ? Visibility.Collapsed : Visibility.Visible;
                    if (info == null) return;
                    mediaTitle.Text = info.Title;
                    mediaArtist.Text = info.Artist ?? "";
                    mediaArtist.Visibility = string.IsNullOrEmpty(info.Artist) ? Visibility.Collapsed : Visibility.Visible;
                    playGlyph.Text = info.Playing ? "" : "";
                }));
            });
        }

        void ShowWeather()
        {
            var w = Weather.Last;
            if (weatherCard == null) return;
            weatherCard.Visibility = w == null ? Visibility.Collapsed : Visibility.Visible;
            if (w == null) return;
            weatherPlace.Text = cfg.WeatherPlace;
            weatherGlyph.Text = Weather.Glyph(w.Code);
            weatherTemp.Text = Math.Round(w.Temp) + "°";
            weatherText.Text = Weather.Describe(w.Code);
            weatherRange.Text = Lang.T("Máx ", "High ") + Math.Round(w.Max) + "° · " + Lang.T("mín ", "low ") + Math.Round(w.Min) + "°";
        }

        void OnSystemChanged(object s, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "WorkArea") Place();
        }

        protected override void OnClosed(EventArgs e)
        {
            Weather.Updated -= ShowWeather;
            SystemParameters.StaticPropertyChanged -= OnSystemChanged;
            base.OnClosed(e);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength, dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    }
}
