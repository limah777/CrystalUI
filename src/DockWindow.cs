using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CrystalUI
{
    internal class DockWindow : Window
    {
        public const string WindowTitle = "CrystalUI.Dock";
        public const uint MsgShowSettings = 0x8000 + 0x52;
        const uint AppBarMsg = 0x8000 + 0x51;
        const int HotkeyRestore = 1;

        readonly Config cfg;
        readonly Audio audio;

        IntPtr hwnd;
        public IntPtr Hwnd { get { return hwnd; } }
        uint shellMsg, taskbarCreatedMsg;
        int reservedEdgePx;
        bool fullscreenHidden, retiring;
        IntPtr lastActive;
        readonly HashSet<IntPtr> flashing = new HashSet<IntPtr>();
        readonly Dictionary<string, AppButton> buttons = new Dictionary<string, AppButton>();
        readonly Dictionary<string, ImageSource> windowIcons = new Dictionary<string, ImageSource>();
        readonly List<string> runningOrder = new List<string>();
        List<AppGroup> groups = new List<AppGroup>();

        // metrics (DIPs)
        double H, Btn, IconSize, Gap, Radius, ShadowM, Headroom, SideRoom, MaxZoom = 1;
        public readonly bool Layered;
        Border slab, nameLabel, catcher;
        TextBlock nameText;
        Canvas labelLayer;
        StackPanel leftPanel, rightPanel;
        readonly TranslateTransform leftShift = new TranslateTransform(), rightShift = new TranslateTransform();
        bool AtTop { get { return cfg.Position == "top"; } }
        public bool AtTopEdge { get { return AtTop; } }
        public Rect Bounds
        {
            get
            {
                if (bar == null || !bar.IsLoaded) return new Rect(Left, Top, ActualWidth, ActualHeight);
                var p = bar.TranslatePoint(new Point(), this);
                return new Rect(Left + p.X, Top + p.Y, bar.ActualWidth, bar.ActualHeight);
            }
        }
        bool SystemBlur { get { return Theme.TransparencyEnabled && cfg.Blur != "none"; } }
        bool Reserve { get { return cfg.ReserveSpace && cfg.AutoHide == "never"; } }

        Border bar;
        StackPanel appsPanel;
        DockButton searchBtn, trayBtn, volumeBtn, netBtn, batteryBtn, clockBtn;
        TextBlock volumeGlyph, netGlyph, batteryGlyph, timeText, dateText;
        ToolTip volumeTip, netTip, batteryTip, clockTip;

        Chip mediaChip, aiChip, cpuChip;
        bool mediaBusy;
        long cpuIdle, cpuTotal;
        Action aiHandler;
        readonly DispatcherTimer chipTimer;

        readonly DispatcherTimer refreshTimer, safetyTimer, clockTimer, peekTimer, slideTimer, edgeTimer, leaveTimer;
        readonly List<IntPtr> winEventHooks = new List<IntPtr>();
        Native.WinEventProc winEventProc;
        Action<bool> audioHandler;
        NetworkAddressChangedEventHandler netAddrHandler;
        NetworkAvailabilityChangedEventHandler netAvailHandler;
        PowerModeChangedEventHandler powerHandler;
        Action flyoutsClosedHandler;

        public DockWindow(Config config, Audio sharedAudio)
        {
            cfg = config;
            audio = sharedAudio;

            Title = WindowTitle;
            WindowStyle = WindowStyle.None;
            Layered = cfg.UsesLayeredWindow;
            AllowsTransparency = Layered;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            ShowActivated = false;
            Background = Brushes.Transparent;
            FontFamily = Theme.Font;
            UseLayoutRounding = true;
            Left = -10000; // positioned once the size is known

            refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            refreshTimer.Tick += (s, e) => { refreshTimer.Stop(); Refresh(); };
            safetyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            safetyTimer.Tick += (s, e) => Refresh();
            clockTimer = new DispatcherTimer();
            chipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            chipTimer.Tick += (s, e) => UpdateChips();
            aiHandler = () => Dispatcher.BeginInvoke(new Action(UpdateAi));
            AiUsage.Changed += aiHandler;
            clockTimer.Tick += (s, e) => { UpdateClock(); UpdateBattery(); };
            peekTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            peekTimer.Tick += (s, e) => CheckPeek();
            slideTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
            slideTimer.Tick += (s, e) => SlideStep();
            edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            edgeTimer.Tick += (s, e) => CheckEdge();
            leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            leaveTimer.Tick += (s, e) => { leaveTimer.Stop(); EvaluateAutoHide(); };

            BuildUi();

            SourceInitialized += OnSourceInitialized;
            SizeChanged += (s, e) => { Reposition(); ApplyRegion(); };
            ContentRendered += OnFirstRender;
            MouseEnter += (s, e) => leaveTimer.Stop();
            MouseLeave += (s, e) => { leaveTimer.Interval = TimeSpan.FromMilliseconds(600); leaveTimer.Start(); if (Layered) { magTarget = 0; StepMagnify(true); } };
            MouseMove += (s, e) => { if (Layered) TrackMagnify(e); };
        }

        double Scale
        {
            get
            {
                var src = PresentationSource.FromVisual(this);
                return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1.0;
            }
        }

        // UI
        void ComputeMetrics()
        {
            IconSize = cfg.IconSize;
            Gap = cfg.EdgeGap;
            if (Layered)
            {
                double pad = Math.Round(IconSize * 0.16 + 4);
                Btn = IconSize + pad;                 // one app slot
                H = IconSize + pad * 2;               // slab height
                MaxZoom = 1 + 0.9 * cfg.Magnify / 100.0;
                ShadowM = 24;
                Headroom = Math.Ceiling(Math.Max(IconSize * (MaxZoom - 1), cfg.BounceOnLaunch ? IconSize * 0.5 : 0) + 40); // + name label
                SideRoom = Math.Ceiling(Btn * (MaxZoom - 1) * 1.7);
            }
            else
            {
                Btn = IconSize + 16;
                H = IconSize + 24;
                MaxZoom = 1;
                ShadowM = Headroom = SideRoom = 0;
            }
        }

        public void ApplyConfig()
        {
            BuildUi();
            if (hwnd == IntPtr.Zero) return;
            ApplyBackdrop();
            Refresh();
            UpdateClock();
            UpdateVolume();
            UpdateNetwork();
            UpdateBattery();
            UpdateAppBarPos();
            EvaluateAutoHide();
        }

        void BuildUi()
        {
            ComputeMetrics();
            Flyout.Above = !AtTop;
            buttons.Clear();
            magStrength = 0;
            magTarget = 0;

            bool glass = Theme.TransparencyEnabled;
            if (Layered) Radius = Math.Min(cfg.CornerRadius, H / 2);
            // DWM only clips the blur with its own corners (4/8px). no blur = any radius
            else Radius = SystemBlur ? (cfg.CornerRadius == 0 ? 0 : cfg.CornerRadius < 6 ? 4 : 8) : Math.Min(cfg.CornerRadius, H / 2);

            // glass. bar: tint over the DWM blur. dock: we draw it ourselves since
            // layered windows can't get DWM blur
            double op = glass ? cfg.Opacity / 100.0 : 1;
            slab = new Border { SnapsToDevicePixels = true, CornerRadius = new CornerRadius(Radius) };
            if (Layered)
            {
                slab.Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Theme.WithA(Color.FromRgb(0x2B, 0x32, 0x3A), op), 0),
                    new GradientStop(Theme.WithA(Tokens.BgRaised, op), 0.45),
                    new GradientStop(Theme.WithA(Color.FromRgb(0x12, 0x16, 0x1A), op), 1),
                }, 90);
                slab.Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = AtTop ? 90 : 270, Opacity = 0.5, Color = Colors.Black };
            }
            else slab.Background = Theme.Solid(glass ? Theme.WithA(Tokens.BgRaised, op) : Tokens.BgSecondary);
            if (cfg.ShowBorder)
            {
                slab.BorderThickness = new Thickness(Tokens.BorderWidth);
                // a fine light edge on top, like the cut edge of a glass sheet
                Color lit = Layered ? Theme.WithA(Colors.White, 0.26) : Color.FromRgb(0x4A, 0x55, 0x60);
                Color dim = Layered ? Theme.WithA(Colors.White, 0.07) : Tokens.BorderDefault;
                slab.BorderBrush = new LinearGradientBrush(AtTop ? dim : lit, AtTop ? lit : dim, 90);
            }
            var sheen = new Border
            {
                CornerRadius = new CornerRadius(Radius),
                IsHitTestVisible = false,
                Margin = new Thickness(1),
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Theme.WithA(Colors.White, Layered ? 0.07 : 0.035), 0),
                    new GradientStop(Theme.WithA(Colors.White, 0), 0.5),
                }, 90),
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = cfg.FullWidth ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            double pad = Layered ? Math.Round((H - IconSize) / 2 * 0.8) : Math.Max(4, (H - Btn) / 2);
            double ctl = Layered ? Math.Round(IconSize * 0.82) : Btn;   // start / search / system buttons
            double ctlIcon = Layered ? Math.Round(IconSize * 0.36) : Math.Round(IconSize * 0.62);

            // left: launcher (crystal C) + search
            leftPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(pad, 0, 0, 0), RenderTransform = leftShift };
            UIElement logo = Layered ? (UIElement)Brand.Symbol(Math.Round(IconSize * 0.98), Theme.AccentColor, true) : Brand.Symbol(Math.Round(IconSize * 0.95), Theme.AccentColor);
            var startBtn = new DockButton(logo, Layered ? Btn : ctl, Layered ? H : ctl) { ToolTip = Theme.MakeToolTip(Lang.T("Iniciar", "Start")), Plain = Layered };
            if (Layered) startBtn.Margin = new Thickness(0);
            startBtn.Clicked += b =>
            {
                if (b == MouseButton.Left) { if (cfg.CustomStart) StartMenu.Toggle(); else Native.SendKeys(Native.VK_LWIN); }
                else if (b == MouseButton.Right) Native.SendKeys(Native.VK_LWIN, (ushort)'X');
            };
            leftPanel.Children.Add(startBtn);
            searchBtn = new DockButton(Theme.Glyph("", ctlIcon, Theme.Muted), ctl, ctl) { ToolTip = Theme.MakeToolTip(Lang.T("Pesquisar", "Search")) };
            searchBtn.Clicked += b => { if (b == MouseButton.Left) Native.SendKeys(Native.VK_LWIN, (ushort)'S'); };
            searchBtn.Visibility = Vis(cfg.ShowSearch);
            leftPanel.Children.Add(searchBtn);
            leftPanel.Children.Add(Divider());
            grid.Children.Add(leftPanel);

            // center: apps
            appsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = cfg.FullWidth && cfg.AppsAlign == "center" ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                Background = Brushes.Transparent,
            };
            Grid.SetColumn(appsPanel, 1);
            grid.Children.Add(appsPanel);

            // right: tray, network, volume, battery, clock
            rightPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, pad, 0), RenderTransform = rightShift };
            rightPanel.Children.Add(Divider());
            double small = Layered ? Math.Round(ctl * 0.86) : Math.Round(Btn * 0.8);
            double glyph = Layered ? ctlIcon : Math.Round(IconSize * 0.6);
            BuildChips(ctl, Layered ? Math.Max(12, Math.Min(14, Math.Round(IconSize * 0.3))) : Math.Max(11.5, Math.Round(IconSize * 0.52, 1)));

            trayBtn = new DockButton(Theme.Glyph("", glyph * 0.75, Theme.Muted), small, ctl) { ToolTip = Theme.MakeToolTip(Lang.T("Aplicativos em segundo plano", "Background apps")) };
            trayBtn.Clicked += b => { if (b == MouseButton.Left) ShowTray(); };
            trayBtn.Visibility = Vis(cfg.ShowTray);
            rightPanel.Children.Add(trayBtn);

            netGlyph = Theme.Glyph("", glyph);
            netTip = Theme.MakeToolTip();
            netBtn = new DockButton(netGlyph, small, ctl) { ToolTip = netTip, Visibility = Vis(cfg.ShowNetwork) };
            netBtn.Clicked += b => { if (b == MouseButton.Left) Native.SendKeys(Native.VK_LWIN, (ushort)'A'); };
            rightPanel.Children.Add(netBtn);

            volumeGlyph = Theme.Glyph("", glyph);
            volumeTip = Theme.MakeToolTip();
            volumeBtn = new DockButton(volumeGlyph, small, ctl) { ToolTip = volumeTip, Visibility = Vis(cfg.ShowVolume) };
            volumeBtn.Clicked += b =>
            {
                if (b == MouseButton.Left) ShowVolume();
                else if (b == MouseButton.Middle) { audio.Muted = !audio.Muted; UpdateVolume(); }
            };
            volumeBtn.MouseWheel += (s, e) =>
            {
                audio.Volume = audio.Volume + (e.Delta > 0 ? 0.02f : -0.02f);
                if (audio.Muted && e.Delta > 0) audio.Muted = false;
                UpdateVolume();
                e.Handled = true;
            };
            rightPanel.Children.Add(volumeBtn);

            batteryGlyph = Theme.Glyph("", glyph);
            batteryTip = Theme.MakeToolTip();
            batteryBtn = new DockButton(batteryGlyph, small, ctl) { ToolTip = batteryTip };
            batteryBtn.Clicked += b => { if (b == MouseButton.Left) Shell.Run("ms-settings:batterysaver"); };
            rightPanel.Children.Add(batteryBtn);

            double clockSize = Layered ? Math.Max(12, Math.Min(14, Math.Round(IconSize * 0.3))) : Math.Max(11.5, Math.Round(IconSize * 0.52, 1));
            timeText = new TextBlock { Foreground = Theme.Text, FontSize = clockSize, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right };
            dateText = new TextBlock { Foreground = Theme.Muted, FontSize = clockSize - 1, HorizontalAlignment = HorizontalAlignment.Right, Visibility = Vis(cfg.ShowDate) };
            var clockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            clockStack.Children.Add(timeText);
            clockStack.Children.Add(dateText);
            clockTip = Theme.MakeToolTip();
            clockBtn = new DockButton(clockStack, double.NaN, ctl) { ToolTip = clockTip, Visibility = Vis(cfg.ShowClock) };
            clockBtn.Clicked += b =>
            {
                if (b == MouseButton.Left) Native.SendKeys(Native.VK_LWIN, (ushort)'N');
                else if (b == MouseButton.Right) ShowDockMenu(clockBtn);
            };
            rightPanel.Children.Add(clockBtn);
            Grid.SetColumn(rightPanel, 2);
            grid.Children.Add(rightPanel);

            // slab + sheen behind the content; the host takes the empty-space right click
            bar = new Border { Height = H, Background = Brushes.Transparent };
            var host = new Grid();
            host.Children.Add(slab);
            host.Children.Add(sheen);
            host.Children.Add(grid);
            bar.Child = host;
            bar.MouseRightButtonUp += (s, e) => { if (!e.Handled) { ShowDockMenu(appsPanel); e.Handled = true; } };

            if (Layered)
            {
                // extra room for the shadow, magnified icons and the name label
                bar.Margin = new Thickness(SideRoom + ShadowM, AtTop ? ShadowM : Headroom, SideRoom + ShadowM, AtTop ? Headroom : ShadowM);
                bar.VerticalAlignment = AtTop ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                nameText = new TextBlock { Foreground = Theme.Text, FontSize = 13, FontFamily = Theme.Font };
                nameLabel = new Border
                {
                    Child = nameText,
                    Background = Theme.FlyoutBg,
                    BorderBrush = Theme.Solid(Theme.WithA(Colors.White, 0.12)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(11, 4, 11, 5),
                    Opacity = 0,
                    IsHitTestVisible = false,
                };
                labelLayer = new Canvas { IsHitTestVisible = false };
                labelLayer.Children.Add(nameLabel);
                // 1-alpha layer so the gaps between magnified icons are not click-through
                catcher = new Border { Background = Theme.Solid(Color.FromArgb(1, 0, 0, 0)), Visibility = Visibility.Collapsed };
                var root = new Grid();
                root.Children.Add(catcher);
                root.Children.Add(bar);
                root.Children.Add(labelLayer);
                Height = H + Headroom + ShadowM;
                SizeToContent = SizeToContent.Width;
                Content = root;
                return;
            }

            Height = H;
            if (cfg.FullWidth)
            {
                SizeToContent = SizeToContent.Manual;
                var mi = PrimaryMonitor();
                double s = hwnd == IntPtr.Zero ? 1 : Scale;
                Width = Math.Round((mi.rcMonitor.Right - mi.rcMonitor.Left) / s - Gap * 2);
            }
            else SizeToContent = SizeToContent.Width;
            Content = bar;
        }

        static Visibility Vis(bool v) { return v ? Visibility.Visible : Visibility.Collapsed; }

        UIElement Divider()
        {
            return new Border { Width = 1, Height = Math.Round(H * (Layered ? 0.5 : 0.42)), Background = Layered ? Theme.Solid(Theme.WithA(Colors.White, 0.14)) : Theme.Separator, Margin = new Thickness(Layered ? 8 : 6, 0, Layered ? 8 : 6, 0), VerticalAlignment = VerticalAlignment.Center };
        }

        // Dock magnification (macOS): icons near the cursor grow, neighbours move aside,
        // the slab widens with them; the point under the cursor stays put.
        double magX, magStrength, magTarget;
        DispatcherTimer magTimer;
        DateTime magLast;

        void TrackMagnify(MouseEventArgs e)
        {
            if (appsPanel == null || bar == null) return;
            var p = e.GetPosition(appsPanel);
            var q = e.GetPosition(bar);
            double reach = Headroom - 12; // the zone grows towards the screen centre with the icons
            bool inY = AtTop ? q.Y >= 0 && q.Y <= H + reach * magStrength : q.Y <= H && q.Y >= -reach * magStrength;
            bool inX = p.X >= -Btn * 0.25 && p.X <= appsPanel.ActualWidth + Btn * 0.25;
            bool on = inX && inY && !dragMoved && cfg.Magnify > 0 && appsPanel.Children.Count > 0;
            if (on) magX = Math.Max(0, Math.Min(appsPanel.ActualWidth, p.X));
            magTarget = on ? 1 : 0;
            StepMagnify(true);
        }

        void StepMagnify(bool input)
        {
            if (!Layered) return;
            if (magTimer == null)
            {
                magTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(12) };
                magTimer.Tick += (s, e) => StepMagnify(false);
            }
            var now = DateTime.Now;
            double dt = input ? 0 : Math.Min(0.05, (now - magLast).TotalSeconds);
            magLast = now;
            if (!Theme.Animate) magStrength = magTarget;
            else if (dt > 0) magStrength += (magTarget - magStrength) * Math.Min(1, dt * 14);
            if (Math.Abs(magTarget - magStrength) < 0.005) { magStrength = magTarget; magTimer.Stop(); }
            else if (!magTimer.IsEnabled) magTimer.Start();
            if (catcher != null) catcher.Visibility = magTarget > 0 || magStrength > 0.05 ? Visibility.Visible : Visibility.Collapsed;
            ApplyMagnify();
        }

        void ApplyMagnify()
        {
            var btns = appsPanel.Children.OfType<AppButton>().ToList();
            double slot = Btn, k = (MaxZoom - 1) * magStrength;
            var extra = new double[btns.Count];
            double total = 0, beforeCursor = 0;
            for (int i = 0; i < btns.Count; i++)
            {
                double d = (magX - (i + 0.5) * slot) / slot;
                double sc = 1 + k * Math.Exp(-d * d / 2.4);
                extra[i] = slot * (sc - 1);
                total += extra[i];
                beforeCursor += extra[i] * Math.Max(0, Math.Min(1, (magX - i * slot) / slot));
            }
            if (magStrength <= 0) beforeCursor = total = 0;
            double cum = 0;
            AppButton hovered = null;
            double hoveredScale = 1, hoveredX = 0;
            for (int i = 0; i < btns.Count; i++)
            {
                double sc = 1 + extra[i] / slot;
                double offset = cum + extra[i] / 2 - beforeCursor;
                cum += extra[i];
                btns[i].SetMagnify(sc, offset);
                if (magTarget > 0 && magX >= i * slot && magX < (i + 1) * slot) { hovered = btns[i]; hoveredScale = sc; hoveredX = (i + 0.5) * slot + offset; }
            }
            leftShift.X = -beforeCursor;
            rightShift.X = total - beforeCursor;
            slab.Margin = new Thickness(-beforeCursor, 0, -(total - beforeCursor), 0);
            UpdateNameLabel(hovered, hoveredScale, hoveredX);
        }

        void UpdateNameLabel(AppButton b, double scale, double centerInApps)
        {
            if (nameLabel == null) return;
            if (b == null || string.IsNullOrEmpty(b.Label) || magStrength < 0.3 || Flyout.IsAnyOpen)
            {
                nameLabel.Opacity = magStrength <= 0.01 ? 0 : Math.Max(0, nameLabel.Opacity - 0.25);
                return;
            }
            if (nameText.Text != b.Label) { nameText.Text = b.Label; nameLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); }
            var origin = appsPanel.TranslatePoint(new Point(centerInApps, 0), labelLayer);
            double w = nameLabel.DesiredSize.Width, h = nameLabel.DesiredSize.Height;
            double iconTop = (H - IconSize) / 2 + IconSize * (1 - scale); // top of the grown icon, from the slab's top
            double barTop = AtTop ? ShadowM : Headroom;
            double y = AtTop ? barTop + H + IconSize * (scale - 1) + 10 : barTop + iconTop - h - 10;
            Canvas.SetLeft(nameLabel, Math.Round(origin.X - w / 2));
            Canvas.SetTop(nameLabel, Math.Round(y));
            nameLabel.Opacity = Math.Min(1, magStrength * 1.4);
        }

        // Window setup
        void OnSourceInitialized(object sender, EventArgs e)
        {
            hwnd = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            source.AddHook(WndProc);

            long ex = Native.ExStyle(hwnd) | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
            Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex));
            if (cfg.FullWidth) BuildUi(); // the width needs the real DPI
            ApplyBackdrop();

            shellMsg = Native.RegisterWindowMessage("SHELLHOOK");
            taskbarCreatedMsg = Native.RegisterWindowMessage("TaskbarCreated");
            Native.RegisterShellHookWindow(hwnd);
            if (!Native.RegisterHotKey(hwnd, HotkeyRestore, Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT | Native.MOD_NOREPEAT, 'R'))
                Log.Write("Ctrl+Alt+Shift+R is already taken by another app");

            winEventProc = OnWinEvent;
            foreach (var range in new[] { new[] { Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND },
                                          new[] { Native.EVENT_SYSTEM_MINIMIZESTART, Native.EVENT_SYSTEM_MINIMIZEEND },
                                          new[] { Native.EVENT_OBJECT_CLOAKED, Native.EVENT_OBJECT_UNCLOAKED } })
                winEventHooks.Add(Native.SetWinEventHook(range[0], range[1], IntPtr.Zero, winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT | Native.WINEVENT_SKIPOWNPROCESS));

            RegisterAppBar();

            audioHandler = device => Dispatcher.BeginInvoke(new Action(() => { if (device) audio.Bind(); UpdateVolume(); }));
            audio.Changed += audioHandler;
            netAddrHandler = (s, a) => Dispatcher.BeginInvoke(new Action(UpdateNetwork));
            netAvailHandler = (s, a) => Dispatcher.BeginInvoke(new Action(UpdateNetwork));
            NetworkChange.NetworkAddressChanged += netAddrHandler;
            NetworkChange.NetworkAvailabilityChanged += netAvailHandler;
            powerHandler = (s, a) => Dispatcher.BeginInvoke(new Action(UpdateBattery));
            SystemEvents.PowerModeChanged += powerHandler;
            flyoutsClosedHandler = () => { leaveTimer.Interval = TimeSpan.FromMilliseconds(600); leaveTimer.Start(); };
            Flyout.AllClosed += flyoutsClosedHandler;

            Refresh();
            UpdateClock();
            UpdateVolume();
            UpdateNetwork();
            UpdateBattery();
            safetyTimer.Start();
        }

        void OnFirstRender(object sender, EventArgs e)
        {
            ContentRendered -= OnFirstRender;
            Reposition();
            // The native bar is only hidden once our bar is really on screen.
            if (cfg.HideTaskbar) TaskbarControl.Hide(hwnd);
            UpdateAppBarPos();
            EvaluateAutoHide();
            TaskbarControl.SpawnGuardian();
            Dispatcher.BeginInvoke(new Action(() => Native.SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1))), DispatcherPriority.ApplicationIdle);
        }

        void ApplyBackdrop()
        {
            if (Layered) return; // the dock draws its own glass (and DWM effects do not apply to layered windows)
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);  // DWMWA_USE_IMMERSIVE_DARK_MODE
            // blur on -> DWM corners (8 round / 4 small), otherwise the region
            int corner = !SystemBlur || Radius == 0 ? 1 : Radius < 6 ? 3 : 2;
            Native.DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
            uint border = 0xFFFFFFFE;
            Native.DwmSetWindowAttributeUInt(hwnd, 34, ref border, 4); // no DWM border: we draw the 1 px edge

            // accent states: 2 = clear, 3 = blur, 4 = acrylic. tint is drawn by WPF
            int accentState = !Theme.TransparencyEnabled ? 0 : cfg.Blur == "none" ? 2 : cfg.Blur == "soft" ? 3 : 4;
            var t = Tokens.BgRaised;
            int gradient = accentState == 4 ? (0x01 << 24) | (t.B << 16) | (t.G << 8) | t.R : 0;
            var accent = new Native.ACCENTPOLICY { AccentState = accentState, AccentFlags = 2, GradientColor = gradient };
            int size = Marshal.SizeOf(accent);
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var data = new Native.WINDOWCOMPOSITIONATTRIBDATA { Attrib = 19, pvData = p, cbData = size }; // WCA_ACCENT_POLICY
                Native.SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
            ApplyRegion();
        }

        void ApplyRegion()
        {
            if (hwnd == IntPtr.Zero || ActualWidth <= 0 || Layered) return;
            // only the opaque fallback needs a region, otherwise the corners
            // get painted black
            if (Theme.TransparencyEnabled) { Native.SetWindowRgn(hwnd, IntPtr.Zero, true); return; }
            double s = Scale;
            int w = (int)Math.Round(ActualWidth * s), h = (int)Math.Round(ActualHeight * s);
            int d = (int)Math.Round(Radius * 2 * s);
            IntPtr rgn = d > 1 ? Native.CreateRoundRectRgn(0, 0, w + 1, h + 1, d, d) : Native.CreateRectRgn(0, 0, w, h);
            if (Native.SetWindowRgn(hwnd, rgn, true) == 0) Native.DeleteObject(rgn);
        }

        // App bar (reserved space) & position
        Native.APPBARDATA NewAbd()
        {
            return new Native.APPBARDATA { cbSize = Marshal.SizeOf(typeof(Native.APPBARDATA)), hWnd = hwnd, uCallbackMessage = AppBarMsg, uEdge = AtTop ? 1u : Native.ABE_BOTTOM };
        }

        void RegisterAppBar()
        {
            var abd = NewAbd();
            Native.SHAppBarMessage(Native.ABM_NEW, ref abd);
            TaskbarControl.Persist(hwnd);
        }

        public void RemoveAppBar()
        {
            if (hwnd == IntPtr.Zero) return;
            var abd = NewAbd();
            Native.SHAppBarMessage(Native.ABM_REMOVE, ref abd);
        }

        static Native.MONITORINFO PrimaryMonitor()
        {
            var mi = new Native.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            Native.GetMonitorInfo(Native.MonitorFromPoint(new Native.POINT(), Native.MONITOR_DEFAULTTOPRIMARY), ref mi);
            return mi;
        }

        void UpdateAppBarPos()
        {
            if (hwnd == IntPtr.Zero) return;
            var mi = PrimaryMonitor();
            var abd = NewAbd();
            abd.rc = mi.rcMonitor;
            int thickness = Reserve ? (int)Math.Round((H + Gap * 2) * Scale) : 0;
            if (AtTop) abd.rc.Bottom = abd.rc.Top + thickness; else abd.rc.Top = abd.rc.Bottom - thickness;
            Native.SHAppBarMessage(Native.ABM_QUERYPOS, ref abd);
            if (AtTop) abd.rc.Bottom = abd.rc.Top + thickness; else abd.rc.Top = abd.rc.Bottom - thickness;
            Native.SHAppBarMessage(Native.ABM_SETPOS, ref abd);
            reservedEdgePx = Reserve ? (AtTop ? abd.rc.Top : abd.rc.Bottom) : 0;
            Reposition();
        }

        void Reposition()
        {
            if (hwnd == IntPtr.Zero || ActualWidth <= 0) return;
            double s = Scale;
            var mi = PrimaryMonitor();
            double monLeft = mi.rcMonitor.Left / s, monWidth = (mi.rcMonitor.Right - mi.rcMonitor.Left) / s;
            double winH = H + Headroom + ShadowM;
            double travel = Gap + H + ShadowM + 4;
            Left = Math.Round(monLeft + (monWidth - ActualWidth) / 2);
            if (AtTop)
            {
                double edge = Reserve && reservedEdgePx != 0 ? reservedEdgePx / s : mi.rcWork.Top / s;
                Top = Math.Round(edge + Gap - ShadowM - hideOffset * travel);
            }
            else
            {
                double edge = Reserve && reservedEdgePx != 0 ? reservedEdgePx / s : mi.rcWork.Bottom / s;
                Top = Math.Round(edge - Gap + ShadowM - winH + hideOffset * travel);
            }
        }

        // Auto-hide & fullscreen
        double hideOffset, slideFrom, slideTo;
        DateTime slideStart, revealedUntil;
        bool autoHidden;

        void SlideTo(double target)
        {
            if (Math.Abs(slideTo - target) < 0.001 && (slideTimer.IsEnabled || Math.Abs(hideOffset - target) < 0.001)) return;
            autoHidden = target > 0.5;
            if (autoHidden) edgeTimer.Start(); else edgeTimer.Stop();
            UpdateVisibility(true);
            slideFrom = hideOffset;
            slideTo = target;
            if (!Theme.Animate) { hideOffset = target; Reposition(); UpdateVisibility(false); return; }
            slideStart = DateTime.Now;
            slideTimer.Start();
        }

        void SlideStep()
        {
            double t = Math.Min(1, (DateTime.Now - slideStart).TotalMilliseconds / 200.0);
            double eased = 1 - Math.Pow(1 - t, 3);
            hideOffset = slideFrom + (slideTo - slideFrom) * eased;
            Reposition();
            if (t >= 1) { slideTimer.Stop(); UpdateVisibility(false); }
        }

        void UpdateVisibility(bool sliding)
        {
            bool visible = !fullscreenHidden && (sliding || !autoHidden);
            bool now = Native.IsWindowVisible(hwnd);
            if (visible != now) Native.ShowWindow(hwnd, visible ? Native.SW_SHOWNA : Native.SW_HIDE);
        }

        void EvaluateAutoHide()
        {
            if (hwnd == IntPtr.Zero) return;
            if (cfg.AutoHide == "never") { SlideTo(0); return; }
            if (DateTime.Now < revealedUntil || IsMouseOver || Flyout.IsAnyOpen || StartMenu.IsOpen || dragMoved) return;
            SlideTo(cfg.AutoHide == "always" || ForegroundMaximized() ? 1 : 0);
        }

        static bool ForegroundMaximized()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg == IntPtr.Zero || !Native.IsZoomed(fg) || !WindowTracker.IsTaskbarWindow(fg)) return false;
            return Native.MonitorFromWindow(fg, Native.MONITOR_DEFAULTTONEAREST) == Native.MonitorFromPoint(new Native.POINT(), Native.MONITOR_DEFAULTTOPRIMARY);
        }

        void CheckEdge()
        {
            if (!autoHidden) { edgeTimer.Stop(); return; }
            Native.POINT p;
            if (!Native.GetCursorPos(out p)) return;
            var mi = PrimaryMonitor();
            bool inX = p.X >= mi.rcMonitor.Left && p.X < mi.rcMonitor.Right;
            bool atEdge = AtTop ? p.Y <= mi.rcMonitor.Top + 1 : p.Y >= mi.rcMonitor.Bottom - 2;
            if (inX && atEdge)
            {
                revealedUntil = DateTime.Now.AddMilliseconds(1200);
                SlideTo(0);
                leaveTimer.Interval = TimeSpan.FromMilliseconds(1300);
                leaveTimer.Start();
            }
        }

        void SetFullscreen(bool on)
        {
            if (on)
            {
                // ABN_FULLSCREENAPP lies sometimes, double check the fg window
                IntPtr fg = Native.GetForegroundWindow();
                string cls = fg == IntPtr.Zero ? "" : Native.GetClass(fg);
                if (cls == "Progman" || cls == "WorkerW" || fg == IntPtr.Zero) return;
                Native.RECT r;
                var mi = PrimaryMonitor();
                if (!Native.GetWindowRect(fg, out r) || r.Left > mi.rcMonitor.Left || r.Top > mi.rcMonitor.Top || r.Right < mi.rcMonitor.Right || r.Bottom < mi.rcMonitor.Bottom) return;
            }
            if (fullscreenHidden == on) return;
            fullscreenHidden = on;
            Flyout.CloseAll();
            UpdateVisibility(false);
        }

        void KeepOnTop()
        {
            if (!fullscreenHidden)
                Native.SetWindowPos(hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        // Messages & events
        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x21) // WM_MOUSEACTIVATE: never take focus from the user's app
            {
                handled = true;
                return new IntPtr(3); // MA_NOACTIVATE
            }
            if (shellMsg != 0 && msg == (int)shellMsg)
            {
                OnShellHook(w.ToInt32(), l);
            }
            else if (taskbarCreatedMsg != 0 && msg == (int)taskbarCreatedMsg)
            {
                Log.Write("Explorer restarted");
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RegisterAppBar();
                    TaskbarControl.Reapply(hwnd);
                    UpdateAppBarPos();
                    ScheduleRefresh();
                }));
            }
            else if (msg == AppBarMsg)
            {
                uint code = (uint)w.ToInt64();
                if (code == Native.ABN_POSCHANGED) Dispatcher.BeginInvoke(new Action(UpdateAppBarPos));
                else if (code == Native.ABN_FULLSCREENAPP) { bool on = l != IntPtr.Zero; Dispatcher.BeginInvoke(new Action(() => SetFullscreen(on))); }
            }
            else if (msg == MsgShowSettings)
            {
                handled = true;
                if (w.ToInt32() == Program.StartMenuCode) Dispatcher.BeginInvoke(new Action(StartMenu.Toggle));
                else
                {
                    string page = SettingsWindow.PageAt(w.ToInt32());
                    Dispatcher.BeginInvoke(new Action(() => App.ShowSettings(page)));
                }
            }
            else if (msg == Native.WM_HOTKEY && w.ToInt32() == HotkeyRestore)
            {
                Log.Write("Ctrl+Alt+Shift+R: restore and quit");
                App.Quit();
            }
            else if (msg == 0x7E || msg == 0x02E0) // WM_DISPLAYCHANGE, WM_DPICHANGED
            {
                Dispatcher.BeginInvoke(new Action(() => { if (cfg.FullWidth) BuildUi(); UpdateAppBarPos(); Refresh(); }), DispatcherPriority.Background);
            }
            else if (msg == 0x1A) // WM_SETTINGCHANGE
            {
                string area = l != IntPtr.Zero ? Marshal.PtrToStringUni(l) : null;
                if (area == "ImmersiveColorSet" || area == "WindowsThemeElement") Dispatcher.BeginInvoke(new Action(() => { Theme.Apply(cfg); ApplyConfig(); }));
                if (area == "intl") Dispatcher.BeginInvoke(new Action(() => { CultureInfo.CurrentCulture.ClearCachedData(); UpdateClock(); }));
            }
            return IntPtr.Zero;
        }

        void OnShellHook(int code, IntPtr l)
        {
            switch (code)
            {
                case Native.HSHELL_WINDOWACTIVATED:
                case Native.HSHELL_RUDEAPPACTIVATED:
                    if (l != IntPtr.Zero && l != hwnd) { lastActive = l; flashing.Remove(l); }
                    KeepOnTop();
                    ScheduleRefresh();
                    break;
                case Native.HSHELL_FLASH:
                    if (l != IntPtr.Zero && l != Native.GetForegroundWindow()) flashing.Add(l);
                    ScheduleRefresh();
                    break;
                case Native.HSHELL_WINDOWCREATED:
                case Native.HSHELL_WINDOWDESTROYED:
                case Native.HSHELL_REDRAW:
                case Native.HSHELL_WINDOWREPLACED:
                case Native.HSHELL_MONITORCHANGED:
                    ScheduleRefresh();
                    break;
            }
        }

        void OnWinEvent(IntPtr hook, uint evt, IntPtr h, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0 || idChild != 0) return;
            if (evt == Native.EVENT_SYSTEM_FOREGROUND && h != IntPtr.Zero)
            {
                lastActive = h;
                flashing.Remove(h);
            }
            ScheduleRefresh();
        }

        void ScheduleRefresh()
        {
            if (!refreshTimer.IsEnabled) refreshTimer.Start();
        }

        // Apps
        AppButton dragging;
        Point dragStart;
        bool dragMoved;

        void Refresh()
        {
            if (dragMoved) return;
            List<WinInfo> wins;
            try { wins = WindowTracker.Enumerate(); }
            catch (Exception ex) { Log.Write("enumerate: " + ex.Message); return; }
            groups = WindowTracker.Group(cfg.Pins, wins);

            // Running (unpinned) apps keep the order they appeared in.
            var unpinned = groups.Where(g => g.Pin == null).ToList();
            runningOrder.RemoveAll(k => !unpinned.Any(g => g.Key == k));
            foreach (var g in unpinned) if (!runningOrder.Contains(g.Key)) runningOrder.Add(g.Key);
            var ordered = groups.Where(g => g.Pin != null).Concat(unpinned.OrderBy(g => runningOrder.IndexOf(g.Key))).ToList();
            groups = ordered;

            var alive = new HashSet<IntPtr>(wins.Select(x => x.Hwnd));
            flashing.RemoveWhere(x => !alive.Contains(x));
            IntPtr fg = Native.GetForegroundWindow();

            var wanted = new List<AppButton>();
            var keep = new HashSet<string>();
            foreach (var g in ordered)
            {
                AppButton b;
                if (!buttons.TryGetValue(g.Key, out b))
                {
                    b = CreateAppButton();
                    buttons[g.Key] = b;
                }
                keep.Add(g.Key);
                b.Update(g, g.Windows.Any(x => x.Hwnd == fg), g.Windows.Any(x => flashing.Contains(x.Hwnd)));
                SetIcon(b, g);
                wanted.Add(b);
            }
            foreach (var k in buttons.Keys.Where(k => !keep.Contains(k)).ToList()) buttons.Remove(k);

            bool same = appsPanel.Children.Count == wanted.Count;
            for (int i = 0; same && i < wanted.Count; i++) same = appsPanel.Children[i] == wanted[i];
            if (!same)
            {
                appsPanel.Children.Clear();
                foreach (var b in wanted) appsPanel.Children.Add(b);
            }
            EvaluateAutoHide();
        }

        int IconPixels
        {
            get
            {
                int need = (int)Math.Ceiling(IconSize * Math.Max(1.15, MaxZoom) * Scale);
                foreach (int s in new[] { 32, 48, 64, 96, 128, 256 }) if (s >= need) return s;
                return 256;
            }
        }

        static bool IsPackaged(AppGroup g)
        {
            return g.Aumid != null && (g.Exe == null || g.Exe.IndexOf(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) >= 0
                || g.Exe.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase));
        }

        ImageSource IconOf(AppGroup g, int px, out string source)
        {
            ImageSource img = null;
            source = null;
            if (g.Pin != null && g.Pin.Path != null && g.Pin.Path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
            { source = g.Pin.Path; img = Shell.Icon(source, px); }
            if (img == null && IsPackaged(g))
            { source = "shell:AppsFolder\\" + g.Aumid; img = Shell.Icon(source, px); }
            if (img == null && g.Exe != null)
            { source = g.Exe; img = Shell.Icon(source, px); }
            if (img == null && g.Aumid != null)
            { source = "shell:AppsFolder\\" + g.Aumid; img = Shell.Icon(source, px); }
            if (img == null && g.Windows.Count > 0)
            {
                source = "win:" + g.Key;
                if (!windowIcons.TryGetValue(g.Key, out img)) { img = Shell.WindowIcon(g.Windows[0].Hwnd); if (img != null) windowIcons[g.Key] = img; }
            }
            return img;
        }

        void SetIcon(AppButton b, AppGroup g)
        {
            string src;
            var img = IconOf(g, IconPixels, out src);
            b.SetIcon(img, src);
        }

        AppButton CreateAppButton()
        {
            var b = new AppButton(Btn, Layered ? H : Btn, IconSize, cfg.Indicator, AtTop, cfg.HoverZoom, Layered);
            b.Clicked += btn => OnAppClick(b, btn);
            b.PreviewMouseLeftButtonDown += (s, e) =>
            {
                if (b.Group != null && b.Group.Pin != null) { dragging = b; dragStart = e.GetPosition(this); dragMoved = false; }
            };
            b.PreviewMouseMove += (s, e) =>
            {
                if (dragging != b || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(this);
                if (!dragMoved && Math.Abs(p.X - dragStart.X) < 8) return;
                if (!dragMoved)
                {
                    dragMoved = true;
                    b.CaptureMouse();
                    b.Opacity = 0.85;
                    Panel.SetZIndex(b, 10);
                    foreach (var o in appsPanel.Children.OfType<AppButton>()) o.ResetZoom();
                    if (Layered) { magTarget = magStrength = 0; ApplyMagnify(); }
                }
                b.Translate.X = p.X - dragStart.X;
            };
            b.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (dragging != b) return;
                dragging = null;
                if (!dragMoved) return;
                dragMoved = false;
                b.ReleaseMouseCapture();
                b.SuppressClick = true;
                b.Opacity = 1;
                Panel.SetZIndex(b, 0);
                DropPinned(b);
            };
            b.LostMouseCapture += (s, e) =>
            {
                if (dragging == b && dragMoved) { dragMoved = false; dragging = null; b.Translate.X = 0; b.Opacity = 1; Panel.SetZIndex(b, 0); }
            };
            return b;
        }

        void DropPinned(AppButton b)
        {
            int from = cfg.Pins.IndexOf(b.Group.Pin);
            double slot = b.ActualWidth + b.Margin.Left + b.Margin.Right;
            int to = from + (int)Math.Round(b.Translate.X / slot);
            b.Translate.X = 0;
            to = Math.Max(0, Math.Min(cfg.Pins.Count - 1, to));
            if (from >= 0 && to != from)
            {
                var pin = cfg.Pins[from];
                cfg.Pins.RemoveAt(from);
                cfg.Pins.Insert(to, pin);
                cfg.Save();
            }
            Refresh();
        }

        void OnAppClick(AppButton b, MouseButton button)
        {
            var g = b.Group;
            if (g == null) return;
            Flyout.CloseAll();
            var wins = g.Windows.Where(x => Native.IsWindow(x.Hwnd)).ToList();
            if (button == MouseButton.Right) { ShowAppMenu(b, wins); return; }
            if (button == MouseButton.Middle) { if (LaunchGroup(g, false) && cfg.BounceOnLaunch) b.Bounce(); return; }
            if (button != MouseButton.Left) return;

            if (wins.Count == 0)
            {
                // app is in the tray: bring its window back instead of starting a 2nd copy
                string exe = g.Pin != null ? g.Pin.Target : g.Exe;
                if (exe != null && !IsPackaged(g) && WindowActions.PidsOf(exe).Count > 0 && WindowActions.BringUpProcess(exe)) return;
                if (LaunchGroup(g, false) && cfg.BounceOnLaunch) b.Bounce();
                return;
            }
            if (wins.Count == 1)
            {
                WindowActions.Toggle(wins[0].Hwnd, lastActive);
                ScheduleRefresh();
                return;
            }
            ShowWindowList(b, wins);
        }

        void ShowWindowList(AppButton b, List<WinInfo> wins)
        {
            var f = new Flyout(b, 260);
            f.AddHeader(b.Group.Name);
            string src;
            var icon = IconOf(b.Group, 32, out src);
            IntPtr fg = Native.GetForegroundWindow();
            foreach (var w in wins)
            {
                var h = w.Hwnd;
                f.AddItem(w.Title, () => { WindowActions.Focus(h); ScheduleRefresh(); }, icon: icon, check: h == fg,
                          rightClick: () => WindowActions.Close(h));
            }
            f.Show();
        }

        void ShowAppMenu(AppButton b, List<WinInfo> wins)
        {
            var g = b.Group;
            var f = new Flyout(b, 250);
            f.AddHeader(g.Name);
            if (wins.Count > 1)
            {
                string src;
                var icon = IconOf(g, 32, out src);
                foreach (var w in wins) { var h = w.Hwnd; f.AddItem(w.Title, () => WindowActions.Focus(h), icon: icon); }
                f.AddSeparator();
            }
            f.AddItem(wins.Count > 0 ? Lang.T("Abrir nova janela", "Open new window") : Lang.T("Abrir", "Open"), () => { if (LaunchGroup(g, false) && cfg.BounceOnLaunch) b.Bounce(); }, glyph: "");
            if (!IsPackaged(g)) f.AddItem(Lang.T("Executar como administrador", "Run as administrator"), () => LaunchGroup(g, true), glyph: "");
            if (g.Pin != null)
                f.AddItem(Lang.T("Desafixar da barra", "Unpin from the bar"), () => { cfg.Pins.Remove(g.Pin); cfg.Save(); Refresh(); }, glyph: "");
            else
                f.AddItem(Lang.T("Fixar na barra", "Pin to the bar"), () => { cfg.Pins.Add(PinFromGroup(g)); cfg.Save(); Refresh(); }, glyph: "");
            if (wins.Count > 0)
            {
                f.AddSeparator();
                f.AddItem(wins.Count == 1 ? Lang.T("Fechar janela", "Close window") : Lang.T("Fechar todas as janelas", "Close all windows") + " (" + wins.Count + ")",
                          () => { foreach (var w in wins) WindowActions.Close(w.Hwnd); }, glyph: "");
            }
            f.Show();
        }

        static Pin PinFromGroup(AppGroup g)
        {
            bool packaged = IsPackaged(g);
            return new Pin { Name = g.Name, Path = packaged ? null : g.Exe, Target = packaged ? null : g.Exe, Aumid = g.Aumid };
        }

        bool LaunchGroup(AppGroup g, bool admin)
        {
            return Shell.Launch(g.Pin ?? PinFromGroup(g), admin);
        }

        // Tray (background apps)
        void ShowTray()
        {
            var f = new Flyout(trayBtn, 270);
            f.AddHeader(Lang.T("Aplicativos em segundo plano", "Background apps"));
            var apps = Tray.RunningApps();
            if (apps.Count == 0) f.AddHeader(Lang.T("Nenhum aplicativo na bandeja agora.", "Nothing in the tray right now."));
            foreach (var a in apps)
            {
                var app = a;
                f.AddItem(app.Name, () => { if (!WindowActions.BringUpProcess(app.Exe)) Log.Write("could not open " + app.Exe); ScheduleRefresh(); },
                          icon: Shell.Icon(app.Exe, 32), rightClick: () => ShowTrayAppMenu(app));
            }
            f.AddSeparator();
            if (TaskbarControl.IsHidden)
                f.AddItem(Lang.T("Ícones da bandeja do Windows…", "Windows tray icons…"), PeekNativeTray, glyph: "");
            f.Show();
        }

        void ShowTrayAppMenu(TrayApp app)
        {
            var f = new Flyout(trayBtn, 230);
            f.AddHeader(app.Name);
            f.AddItem(Lang.T("Abrir", "Open"), () => WindowActions.BringUpProcess(app.Exe), glyph: "");
            f.AddItem(Lang.T("Fechar", "Close"), () => WindowActions.CloseProcessWindows(app.Exe), glyph: "");
            f.AddItem(Lang.T("Forçar encerramento", "Force quit"), () => WindowActions.KillProcess(app.Exe), glyph: "");
            f.Show();
        }

        public void PeekNativeTray()
        {
            TaskbarControl.Peek();
            Native.SendKeys(Native.VK_LWIN, (ushort)'B'); // focus the notification area: an auto-hide bar slides in
            peekStarted = DateTime.Now;
            peekTimer.Start();
        }

        DateTime peekStarted;

        void CheckPeek()
        {
            if (!TaskbarControl.IsPeeking) { peekTimer.Stop(); return; }
            if ((DateTime.Now - peekStarted).TotalSeconds < 3) return;
            IntPtr fg = Native.GetForegroundWindow();
            string cls = fg == IntPtr.Zero ? "" : Native.GetClass(fg);
            uint pid, explorerPid;
            Native.GetWindowThreadProcessId(fg, out pid);
            Native.GetWindowThreadProcessId(Native.FindWindow("Shell_TrayWnd", null), out explorerPid);
            bool shellUi = cls == "Shell_TrayWnd" || cls == "NotifyIconOverflowWindow" || cls == "TopLevelWindowForOverflowXamlIsland"
                           || cls == "Xaml_WindowedPopupClass" || cls == "#32768" || (pid == explorerPid && cls.StartsWith("Xaml", StringComparison.Ordinal));
            if (!shellUi || (DateTime.Now - peekStarted).TotalSeconds > 60)
            {
                TaskbarControl.EndPeek();
                peekTimer.Stop();
            }
        }

        // Volume / network / battery / clock
        void UpdateVolume()
        {
            if (!audio.Available) { volumeGlyph.Text = ""; volumeTip.Content = Lang.T("Sem dispositivo de áudio", "No audio device"); return; }
            float v = audio.Volume;
            bool m = audio.Muted;
            volumeGlyph.Text = m ? "" : v <= 0.001 ? "" : v < 0.34 ? "" : v < 0.67 ? "" : "";
            volumeTip.Content = m ? Lang.T("Volume: mudo", "Volume: muted") : "Volume: " + Math.Round(v * 100) + "%";
        }

        void ShowVolume()
        {
            var f = new Flyout(volumeBtn, 300);
            f.AddHeader("Volume");
            var row = new Grid { Margin = new Thickness(6, 2, 10, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            var muteGlyph = Theme.Glyph(audio.Muted ? "" : "", 15);
            var muteBtn = new DockButton(muteGlyph, 34, 34);
            var slider = new SimpleSlider(200) { Value = audio.Volume, Margin = new Thickness(6, 0, 6, 0) };
            var pct = new TextBlock { Foreground = Theme.Text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Text = Math.Round(audio.Volume * 100).ToString() };
            muteBtn.Clicked += b => { audio.Muted = !audio.Muted; muteGlyph.Text = audio.Muted ? "" : ""; UpdateVolume(); };
            slider.ValueChanged += v =>
            {
                audio.Volume = (float)v;
                if (audio.Muted && v > 0) { audio.Muted = false; muteGlyph.Text = ""; }
                pct.Text = Math.Round(v * 100).ToString();
                UpdateVolume();
            };
            Grid.SetColumn(slider, 1);
            Grid.SetColumn(pct, 2);
            row.Children.Add(muteBtn);
            row.Children.Add(slider);
            row.Children.Add(pct);
            f.AddElement(row);
            f.AddSeparator();
            f.AddItem(Lang.T("Mixer de volume", "Volume mixer"), () => Shell.Run("ms-settings:apps-volume"), glyph: "");
            f.AddItem(Lang.T("Configurações de som", "Sound settings"), () => Shell.Run("ms-settings:sound"), glyph: "");
            f.Show();
        }

        void UpdateNetwork()
        {
            string glyph = "", tip = Lang.T("Sem conexão", "Not connected");
            bool connected = false;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    var t = ni.NetworkInterfaceType;
                    if (t == NetworkInterfaceType.Loopback || t == NetworkInterfaceType.Tunnel) continue;
                    var d = (ni.Description + " " + ni.Name).ToLowerInvariant();
                    if (d.Contains("virtual") || d.Contains("hyper-v") || d.Contains("vmware") || d.Contains("vpn") || d.Contains("loopback") || d.Contains("bluetooth")) continue;
                    if (!ni.GetIPProperties().GatewayAddresses.Any(gw => gw.Address != null && !gw.Address.ToString().StartsWith("0."))) continue;
                    connected = true;
                    if (t == NetworkInterfaceType.Wireless80211) { glyph = ""; tip = "Wi-Fi: " + ni.Name; break; }
                    glyph = ""; tip = "Ethernet: " + ni.Name;
                }
            }
            catch (Exception ex) { Log.Write("network: " + ex.Message); }
            netGlyph.Text = glyph;
            netGlyph.Foreground = connected ? Theme.Text : Theme.Muted;
            netTip.Content = tip;
        }

        void UpdateBattery()
        {
            Native.SYSTEM_POWER_STATUS s;
            if (!cfg.ShowBattery || !Native.GetSystemPowerStatus(out s) || s.BatteryFlag == 128 || s.BatteryFlag == 255 || s.BatteryLifePercent > 100)
            {
                batteryBtn.Visibility = Visibility.Collapsed;
                return;
            }
            batteryBtn.Visibility = Visibility.Visible;
            bool charging = s.ACLineStatus == 1;
            int level = Math.Min(10, s.BatteryLifePercent / 10);
            batteryGlyph.Text = ((char)((charging ? 0xEBAB : 0xEBA0) + level)).ToString();
            batteryTip.Content = Lang.T("Bateria: ", "Battery: ") + s.BatteryLifePercent + "%" + (charging ? Lang.T(" (carregando)", " (charging)") : "");
        }

        void UpdateClock()
        {
            var now = DateTime.Now;
            var c = CultureInfo.CurrentCulture;
            timeText.Text = now.ToString("t", c);
            var date = now.ToString("ddd, d MMM", c).Replace(".", "");
            dateText.Text = date.Length > 0 ? char.ToUpper(date[0], c) + date.Substring(1) : date;
            clockTip.Content = c.TextInfo.ToTitleCase(now.ToString("D", c));
            clockTimer.Interval = TimeSpan.FromMilliseconds(60000 - (now.Second * 1000 + now.Millisecond) + 30);
            clockTimer.Start();
        }

        // Chips: what's playing, the AI plan limit, processor
        void BuildChips(double h, double font)
        {
            mediaChip = new Chip(h, font, 150) { Visibility = Vis(cfg.ChipMedia) };
            mediaChip.Clicked += b =>
            {
                if (b == MouseButton.Left) Media.Send(0, () => Dispatcher.BeginInvoke(new Action(PollMedia)));
                else if (b == MouseButton.Right) ShowMediaMenu();
            };
            rightPanel.Children.Add(mediaChip);

            aiChip = new Chip(h, font, 130) { Visibility = Visibility.Collapsed };
            // the site's logo inside a ring that fills as the session is used
            aiRing = new Ring();
            double lead = aiChip.Lead.Width = aiChip.Lead.Height = Math.Round(aiChip.Pill.Height * 0.8);
            aiLogo = new Border
            {
                Width = Math.Round(lead * 0.6),
                Height = Math.Round(lead * 0.6),
                CornerRadius = new CornerRadius(Math.Round(lead * 0.3)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var leadGrid = new Grid();
            leadGrid.Children.Add(aiRing);
            leadGrid.Children.Add(aiLogo);
            aiChip.Lead.Child = leadGrid;
            aiChip.Lead.Margin = new Thickness(2, 0, 0, 0);
            aiLogoFor = null;
            aiChip.Clicked += b =>
            {
                if (AiUsage.State == AiState.Ready) ShowAiMenu();
                else if (b == MouseButton.Left) AiUsage.SignIn();
            };
            rightPanel.Children.Add(aiChip);

            cpuChip = new Chip(h, font, 80) { Visibility = Vis(cfg.ChipCpu) };
            cpuSpark = new Spark();
            cpuChip.Lead.Width = Math.Round(cpuChip.Lead.Height * 1.5);
            cpuChip.Lead.Child = cpuSpark;
            cpuChip.Title.Text = "–";
            cpuChip.Sub.Text = Lang.T("Processador", "CPU");
            cpuChip.Clicked += b => { if (b == MouseButton.Left) Shell.Run("taskmgr.exe"); };
            rightPanel.Children.Add(cpuChip);

            ShowMedia(null);
            UpdateAi();
            UpdateChips();
            if (cfg.ChipMedia || cfg.ChipCpu) chipTimer.Start(); else chipTimer.Stop();
        }

        void UpdateChips()
        {
            if (cfg.ChipMedia) PollMedia();
            if (!cfg.ChipCpu) return;
            long idle, kernel, user;
            if (!Native.GetSystemTimes(out idle, out kernel, out user)) return;
            long total = kernel + user;
            if (cpuTotal > 0 && total > cpuTotal)
            {
                double busy = Math.Max(0, Math.Min(1, 1 - (double)(idle - cpuIdle) / (total - cpuTotal)));
                cpuChip.Title.Text = Math.Round(busy * 100) + "%";
                cpuSpark.Add(busy);
            }
            cpuIdle = idle;
            cpuTotal = total;
        }

        // reading the media session can block for a moment: off the UI thread
        // CRYSTALUI_DEMO=chips: sample song and usage for promo shots, nothing real is read
        bool demoChips;

        public void DemoChips()
        {
            demoChips = true;
            var cover = new DrawingVisual();
            using (var dc = cover.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x0E, 0x6E, 0x7A), Color.FromRgb(0xE8, 0x9A, 0x3C), 45), null, new Rect(0, 0, 96, 96));
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x90, 0x08, 0x10, 0x14)), null, new Point(48, 48), 26, 26);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)), null, new Point(48, 48), 5, 5);
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(96, 96, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(cover);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            byte[] art;
            using (var ms = new System.IO.MemoryStream()) { enc.Save(ms); art = ms.ToArray(); }
            ShowMedia(new MediaInfo { Title = "Midnight Drive", Artist = "Lo-fi Cafe", Playing = true, Art = art });
            AiUsage.Demo(42, DateTime.Now.AddHours(2).AddMinutes(13));
        }

        void PollMedia()
        {
            if (demoChips) return;
            if (mediaBusy) return;
            mediaBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                var m = Media.Read();
                Dispatcher.BeginInvoke(new Action(() => { mediaBusy = false; ShowMedia(m); }));
            });
        }

        MediaInfo lastMedia;
        byte[] shownArt;
        Ring aiRing;
        Border aiLogo;
        string aiLogoFor;
        Spark cpuSpark;

        static Brush Cover(byte[] bytes)
        {
            if (bytes == null) return null;
            try
            {
                var img = new System.Windows.Media.Imaging.BitmapImage();
                img.BeginInit();
                img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                img.DecodePixelWidth = 96;
                img.StreamSource = new System.IO.MemoryStream(bytes);
                img.EndInit();
                img.Freeze();
                var b = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        void ShowMedia(MediaInfo m)
        {
            lastMedia = m;
            if (mediaChip == null) return;
            bool playing = m != null && m.Playing;
            // nothing playing: just a quiet note, no placeholder text
            mediaChip.Compact = m == null;
            if (m != null)
            {
                mediaChip.Title.Text = m.Title;
                mediaChip.Sub.Text = !string.IsNullOrEmpty(m.Artist) ? m.Artist + (playing ? "" : Lang.T(" · pausado", " · paused"))
                    : playing ? Lang.T("Tocando", "Playing") : Lang.T("Pausado", "Paused");
            }
            if (m == null || m.Art != shownArt)
            {
                shownArt = m != null ? m.Art : null;
                var cover = Cover(shownArt);
                mediaChip.Lead.CornerRadius = new CornerRadius(5);
                mediaChip.Lead.Background = cover;
                mediaChip.Lead.Child = cover != null ? null : Theme.Glyph("", Math.Round(mediaChip.Lead.Height * 0.55), m == null ? Theme.Muted : Theme.Text);
            }
            mediaChip.Lead.Opacity = m != null && !playing ? 0.6 : 1;
            mediaChip.ToolTip = Theme.MakeToolTip(m == null ? Lang.T("Spotify, navegador ou qualquer player aparece aqui", "Spotify, your browser or any player shows up here")
                : Lang.T("Clique para tocar/pausar · botão direito para mais", "Click to play/pause · right-click for more"));
        }

        void ShowMediaMenu()
        {
            var f = new Flyout(mediaChip, 240);
            if (lastMedia == null) { f.AddHeader(Lang.T("Nada tocando agora.", "Nothing playing right now.")); f.Show(); return; }
            f.AddHeader(lastMedia.Title + (string.IsNullOrEmpty(lastMedia.Artist) ? "" : " · " + lastMedia.Artist));
            Action again = () => Dispatcher.BeginInvoke(new Action(PollMedia));
            f.AddItem(Lang.T("Anterior", "Previous"), () => Media.Send(-1, again), glyph: "\uE892");
            f.AddItem(lastMedia.Playing ? Lang.T("Pausar", "Pause") : Lang.T("Tocar", "Play"), () => Media.Send(0, again), glyph: lastMedia.Playing ? "\uE769" : "\uE768");
            f.AddItem(Lang.T("Próxima", "Next"), () => Media.Send(1, again), glyph: "\uE893");
            f.Show();
        }

        void UpdateAi()
        {
            if (aiChip == null) return;
            var st = AiUsage.State;
            aiChip.Visibility = st == AiState.Off ? Visibility.Collapsed : Visibility.Visible;
            if (st == AiState.Off) return;
            if (aiLogoFor != AiUsage.Provider)
            {
                aiLogoFor = AiUsage.Provider;
                aiLogo.Background = null;
                string want = aiLogoFor;
                var target = aiLogo;
                AiUsage.LoadIcon(want, img =>
                {
                    if (target != aiLogo || aiLogoFor != want) return;
                    var b = new ImageBrush(img) { Stretch = Stretch.UniformToFill };
                    b.Freeze();
                    aiLogo.Background = b;
                });
            }
            aiChip.Title.Foreground = Theme.Text;
            aiRing.Stroke = Theme.Accent;
            aiRing.Value = 0;
            if (st == AiState.Ready)
            {
                var used = AiUsage.Session;
                aiChip.Title.Text = used != null ? Math.Round(used.Value) + "%" : AiUsage.Name;
                if (used != null) aiRing.Value = used.Value / 100;
                Brush warn = used >= 90 ? Theme.Solid(Color.FromRgb(0xFF, 0x6B, 0x6B)) : used >= 75 ? Theme.Solid(Color.FromRgb(0xF5, 0xA6, 0x23)) : null;
                if (warn != null) { aiRing.Stroke = warn; aiChip.Title.Foreground = warn; }
                var reset = AiUsage.ResetText(AiUsage.SessionReset);
                aiChip.Sub.Text = used == null ? Lang.T("Conectado", "Connected")
                    : AiUsage.Name + (reset != null ? Lang.T(" · volta ", " · resets ") + reset : "");
                aiChip.ToolTip = Theme.MakeToolTip(AiTip());
                return;
            }
            aiChip.Title.Text = AiUsage.Name;
            aiChip.Sub.Text = st == AiState.Connecting ? Lang.T("Entrando…", "Signing in…")
                : st == AiState.Failed ? (AiUsage.Error ?? Lang.T("Erro", "Error"))
                : Lang.T("Clique para entrar", "Click to sign in");
            aiChip.ToolTip = Theme.MakeToolTip(Lang.T("O login é feito no site e não fica salvo: ao fechar o CrystalUI, sai da conta.",
                "You sign in on the site itself and nothing is saved: quitting CrystalUI signs you out."));
        }

        string AiTip()
        {
            var lines = new List<string>();
            if (AiUsage.Session != null)
                lines.Add(Lang.T("Sessão (5 h): ", "Session (5 h): ") + Math.Round(AiUsage.Session.Value) + Lang.T("% usado", "% used")
                    + (AiUsage.SessionReset != null ? Lang.T(" · volta ", " · resets ") + AiUsage.ResetText(AiUsage.SessionReset) : ""));
            if (AiUsage.Week != null)
                lines.Add(Lang.T("Semana: ", "Week: ") + Math.Round(AiUsage.Week.Value) + Lang.T("% usado", "% used")
                    + (AiUsage.WeekReset != null ? Lang.T(" · volta ", " · resets ") + AiUsage.ResetText(AiUsage.WeekReset) : ""));
            if (lines.Count == 0) lines.Add(Lang.T("Conectado, mas o site não informou o limite.", "Connected, but the site didn't report a limit."));
            return string.Join("\n", lines);
        }

        void ShowAiMenu()
        {
            var f = new Flyout(aiChip, 280);
            f.AddHeader(AiUsage.Name);
            f.AddHeader(AiTip());
            f.AddSeparator();
            f.AddItem(Lang.T("Atualizar agora", "Refresh now"), AiUsage.Refresh, glyph: "\uE72C");
            f.AddItem(Lang.T("Abrir o site", "Open the site"), () => Shell.Run(AiUsage.Site), glyph: "\uE774");
            f.AddItem(Lang.T("Sair da conta", "Sign out"), AiUsage.SignOut, glyph: "\uE7E8");
            f.Show();
        }

        // Dock menu
        void ShowDockMenu(UIElement anchor)
        {
            var f = new Flyout(anchor, 250);
            f.AddItem(Lang.T("Configurações do CrystalUI", "CrystalUI settings"), App.ShowSettings, glyph: "", bold: true);
            f.AddSeparator();
            f.AddItem(Lang.T("Gerenciador de Tarefas", "Task Manager"), () => Shell.Run("taskmgr.exe"), glyph: "");
            f.AddItem(Lang.T("Mostrar área de trabalho", "Show desktop"), () => Native.SendKeys(Native.VK_LWIN, (ushort)'D'), glyph: "");
            f.AddSeparator();
            f.AddItem(Lang.T("Reiniciar o CrystalUI", "Restart CrystalUI"), App.Restart, glyph: "");
            f.AddItem(Lang.T("Sair (volta a barra do Windows)", "Quit (brings back the Windows taskbar)"), App.Quit, glyph: "");
            f.Show();
        }

        public void Retire()
        {
            retiring = true;
            RemoveAppBar();
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            foreach (var t in new[] { refreshTimer, safetyTimer, clockTimer, peekTimer, slideTimer, edgeTimer, leaveTimer, chipTimer }) t.Stop();
            if (aiHandler != null) AiUsage.Changed -= aiHandler;
            foreach (var h in winEventHooks) if (h != IntPtr.Zero) Native.UnhookWinEvent(h);
            if (audioHandler != null) audio.Changed -= audioHandler;
            if (netAddrHandler != null) NetworkChange.NetworkAddressChanged -= netAddrHandler;
            if (netAvailHandler != null) NetworkChange.NetworkAvailabilityChanged -= netAvailHandler;
            if (powerHandler != null) SystemEvents.PowerModeChanged -= powerHandler;
            if (flyoutsClosedHandler != null) Flyout.AllClosed -= flyoutsClosedHandler;
            if (hwnd != IntPtr.Zero)
            {
                Native.DeregisterShellHookWindow(hwnd);
                Native.UnregisterHotKey(hwnd, HotkeyRestore);
            }
            base.OnClosed(e);
            if (!retiring) App.Quit(); // Alt+F4 / taskkill: give the taskbar back and leave
        }
    }
}
