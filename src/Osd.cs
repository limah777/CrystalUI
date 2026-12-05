using System;
using System.Management;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CrystalUI
{
    // The volume and brightness pop-up. The volume keys are handled here, so the Windows
    // flyout never shows; brightness is read from WMI when the screen supports it.
    internal class Osd : GlassWindow
    {
        const uint VolMute = 0xAD, VolDown = 0xAE, VolUp = 0xAF;
        const double BarW = 200;

        static Osd instance;
        static ManagementEventWatcher brightness;

        readonly TextBlock glyph, value;
        readonly Border fill, root;
        readonly DispatcherTimer timer;

        Osd() : base("CrystalUI.Osd")
        {
            glyph = Theme.Glyph("", 18);
            glyph.Width = 22;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            var bar = new Grid { Width = BarW, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Theme.Track });
            fill = new Border { CornerRadius = new CornerRadius(2), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Left };
            bar.Children.Add(fill);
            value = Theme.Label("", Tokens.TypeCaption + 1, Theme.Text, true);
            value.Width = 30;
            value.TextAlignment = TextAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(glyph);
            row.Children.Add(bar);
            row.Children.Add(value);
            root = Surface(row, new Thickness(18, 14, 18, 14));
            Content = root;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (s, e) => { timer.Stop(); FadeOut(); };
        }

        public static void Apply(Config c)
        {
            if (c.VolumeOsd && brightness == null) WatchBrightness();
            else if (!c.VolumeOsd) Stop();
        }

        public static void Stop()
        {
            var w = brightness;
            brightness = null;
            if (w != null) ThreadPool.QueueUserWorkItem(_ => { try { w.Stop(); w.Dispose(); } catch { } });
        }

        // called from the keyboard hook: decide fast, do the work later
        public static bool Key(uint vk, bool down)
        {
            if (vk != VolMute && vk != VolDown && vk != VolUp) return false;
            if (App.Audio == null || !App.Audio.Available) return false;
            if (down) Application.Current.Dispatcher.BeginInvoke(new Action(() => Volume(vk)));
            return true;
        }

        static void Volume(uint vk)
        {
            var a = App.Audio;
            if (vk == VolMute) a.Muted = !a.Muted;
            else
            {
                // Windows moves in steps of 2
                double v = Math.Round(a.Volume * 50) / 50.0 + (vk == VolUp ? 0.02 : -0.02);
                if (vk == VolUp && a.Muted) a.Muted = false;
                a.Volume = (float)v;
            }
            Level(a.Volume, a.Muted, false);
        }

        // CRYSTALUI_DEMO=volume: shows the current level for screenshots
        public static void Demo()
        {
            if (App.Audio != null && App.Audio.Available) Level(App.Audio.Volume, App.Audio.Muted, false);
        }

        static void WatchBrightness()
        {
            var ui = Application.Current.Dispatcher;
            var w = new ManagementEventWatcher(new ManagementScope(@"root\WMI"), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            w.EventArrived += (s, e) =>
            {
                int v;
                try { v = Convert.ToInt32(e.NewEvent["Brightness"]); } catch { return; }
                ui.BeginInvoke(new Action(() => { if (brightness != null) Level(v / 100.0, false, true); }));
            };
            brightness = w;
            // connecting to WMI takes a moment; desktops without a built-in screen just say no
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { w.Start(); }
                catch (Exception ex) { Log.Write("brightness: " + ex.Message); }
            });
        }

        static void Level(double v, bool muted, bool bright)
        {
            if (instance == null) instance = new Osd();
            instance.Update(Math.Max(0, Math.Min(1, v)), muted, bright);
        }

        void Update(double v, bool muted, bool bright)
        {
            glyph.Text = bright ? "" : muted || v < 0.005 ? "" : v < 0.34 ? "" : v < 0.67 ? "" : "";
            fill.Width = BarW * v;
            fill.Background = muted ? Theme.Faint : Theme.Accent;
            value.Text = ((int)Math.Round(v * 100)).ToString();
            if (!IsVisible)
            {
                Show();
                UpdateLayout();
                Place();
            }
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 1;
            timer.Stop();
            timer.Start();
        }

        void Place()
        {
            var wa = SystemParameters.WorkArea;
            Left = Math.Round(wa.Left + (wa.Width - ActualWidth) / 2);
            var dock = App.Dock != null ? App.Dock.Bounds : Rect.Empty;
            bool top = App.Dock != null && App.Dock.AtTopEdge;
            if (top) Top = Math.Round(Math.Max(wa.Top, dock.IsEmpty ? wa.Top : dock.Bottom) + 16);
            else
            {
                double above = dock.IsEmpty || dock.Top > wa.Bottom || dock.Top < wa.Top ? wa.Bottom - 60 : dock.Top;
                Top = Math.Round(above - ActualHeight - 16);
            }
        }

        void FadeOut()
        {
            var a = new DoubleAnimation(0, Theme.Dur(220));
            a.Completed += (s, e) => { if (!timer.IsEnabled) Hide(); };
            root.BeginAnimation(OpacityProperty, a);
        }
    }
}
