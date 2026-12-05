using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace CrystalUI
{
    // A glass frame that grows out of a dock icon into the window it opened, then dissolves
    // over the real window. Click-through, never takes focus, gone in half a second.
    internal class LaunchZoom : Window
    {
        class Pending { public string Exe, Aumid; public Rect From; public ImageSource Icon; public DateTime At; }

        static readonly List<Pending> pending = new List<Pending>();
        const double Grow = 380, Fade = 220;

        // Rects are in screen pixels.
        public static void Expect(Pin pin, string exe, string aumid, Rect from, ImageSource icon)
        {
            if (!App.Config.LaunchZoom || !Theme.Animate) return;
            pending.RemoveAll(p => (DateTime.Now - p.At).TotalSeconds > 15);
            pending.Add(new Pending
            {
                Exe = pin != null && pin.Target != null ? pin.Target : exe,
                Aumid = pin != null && pin.Aumid != null ? pin.Aumid : aumid,
                From = from, Icon = icon, At = DateTime.Now,
            });
        }

        // From the dock's shell hook: a new top-level window. Was it something we launched?
        public static void WindowCreated(IntPtr h)
        {
            if (pending.Count == 0) return;
            pending.RemoveAll(p => (DateTime.Now - p.At).TotalSeconds > 15);
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            string exe = Native.ProcessPath(pid), aumid = Native.WindowAumid(h);
            var match = pending.Find(p =>
                (p.Aumid != null && aumid != null && string.Equals(p.Aumid, aumid, StringComparison.OrdinalIgnoreCase)) ||
                (p.Exe != null && exe != null && string.Equals(p.Exe, exe, StringComparison.OrdinalIgnoreCase)));
            if (match == null) return;
            pending.Remove(match);
            WhenShown(h, match.From, match.Icon);
        }

        // A minimized window the dock just restored.
        public static void Restored(IntPtr h, Rect from, ImageSource icon)
        {
            if (!App.Config.LaunchZoom || !Theme.Animate) return;
            WhenShown(h, from, icon);
        }

        // Windows can take a moment to become visible and settle; wait for a real rectangle.
        static void WhenShown(IntPtr h, Rect from, ImageSource icon)
        {
            int tries = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            t.Tick += (s, e) =>
            {
                Rect to;
                if (++tries > 60 || !Native.IsWindow(h)) { t.Stop(); return; }
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h) || !Bounds(h, out to)) return;
                t.Stop();
                new LaunchZoom(from, to, icon).Play();
            };
            t.Start();
        }

        // CRYSTALUI_DEMO=zoom: from a dock icon to the middle of the screen, for screenshots
        public static void Demo(Rect from, ImageSource icon)
        {
            double s = Dpi(), w = SystemParameters.WorkArea.Width * s, h = SystemParameters.WorkArea.Height * s;
            new LaunchZoom(from, new Rect(w * 0.2, h * 0.12, w * 0.6, h * 0.66), icon).Play();
        }

        static bool Bounds(IntPtr h, out Rect r)
        {
            Native.RECT rc;
            if (Native.DwmGetWindowAttribute(h, 9, out rc, 16) != 0 && !Native.GetWindowRect(h, out rc)) { r = Rect.Empty; return false; } // DWMWA_EXTENDED_FRAME_BOUNDS
            r = new Rect(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top);
            return r.Width > 80 && r.Height > 60;
        }

        readonly Rect from, to;
        readonly Border frame;
        readonly Image image;
        readonly double scale;

        LaunchZoom(Rect fromPx, Rect toPx, ImageSource icon)
        {
            scale = Dpi();
            var box = Rect.Union(fromPx, toPx);
            box.Inflate(60, 60);
            from = Local(fromPx, box);
            to = Local(toPx, box);

            Title = "CrystalUI.Zoom";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Left = box.X / scale;
            Top = box.Y / scale;
            Width = box.Width / scale;
            Height = box.Height / scale;
            SourceInitialized += (s, e) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(Native.ExStyle(hwnd) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | 0x20)); // WS_EX_TRANSPARENT
            };

            image = new Image { Source = icon, Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var accent = Theme.AccentColor;
            frame = new Border
            {
                CornerRadius = new CornerRadius(14),
                BorderThickness = new Thickness(1.5),
                BorderBrush = new LinearGradientBrush(Theme.WithA(accent, 0.95), Theme.WithA(accent, 0.25), 90),
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Theme.WithA(Color.FromRgb(0x22, 0x2A, 0x32), 0.92), 0),
                    new GradientStop(Theme.WithA(Tokens.BgSecondary, 0.88), 0.5),
                    new GradientStop(Theme.WithA(Tokens.BgBase, 0.9), 1),
                }, 90),
                Effect = new DropShadowEffect { Color = accent, BlurRadius = 46, ShadowDepth = 0, Opacity = 0.55 },
                Child = image,
            };
            var canvas = new Canvas();
            canvas.Children.Add(frame);
            Content = canvas;
            Place(from);
        }

        static double Dpi()
        {
            var src = App.Dock != null ? PresentationSource.FromVisual(App.Dock) : null;
            return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1;
        }

        Rect Local(Rect px, Rect box)
        {
            return new Rect((px.X - box.X) / scale, (px.Y - box.Y) / scale, px.Width / scale, px.Height / scale);
        }

        void Place(Rect r)
        {
            Canvas.SetLeft(frame, r.X);
            Canvas.SetTop(frame, r.Y);
            frame.Width = r.Width;
            frame.Height = r.Height;
        }

        void Play()
        {
            Show();
            var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 };
            var d = new Duration(TimeSpan.FromMilliseconds(Grow));
            Action<DependencyProperty, double, double> go = (p, a, b) =>
                frame.BeginAnimation(p, new DoubleAnimation(a, b, d) { EasingFunction = ease });
            go(Canvas.LeftProperty, from.X, to.X);
            go(Canvas.TopProperty, from.Y, to.Y);
            go(WidthProperty, from.Width, to.Width);
            go(HeightProperty, from.Height, to.Height);
            // the icon leaves first, so the frame reads as "the window" by the time it lands
            image.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(Grow * 0.7))));
            var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(Fade))) { BeginTime = TimeSpan.FromMilliseconds(Grow * 0.8) };
            fade.Completed += (s, e) => Close();
            frame.BeginAnimation(OpacityProperty, fade);
        }
    }
}
