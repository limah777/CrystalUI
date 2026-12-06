using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CrystalUI
{
    // Alt+Tab. Tab is swallowed while Alt is down, so the Windows switcher never opens;
    // releasing Alt switches to the selected window. Previews are live DWM thumbnails.
    internal class Switcher : GlassWindow
    {
        const double ThumbW = 232, ThumbH = 140, CardW = ThumbW + 16 + 3 + 8;
        const int Tab = 0x09, Esc = 0x1B, Enter = 0x0D, Left_ = 0x25, Up = 0x26, Right_ = 0x27, Down = 0x28;

        static Switcher instance;
        static bool showing;

        List<WinInfo> windows;
        readonly List<Border> cards = new List<Border>();
        readonly List<Border> previews = new List<Border>();
        readonly List<IntPtr> thumbs = new List<IntPtr>();
        int selected;

        Switcher() : base("CrystalUI.Switcher") { }

        // keyboard hook thread (which is also the UI thread): answer fast, act later
        public static bool Key(uint vk, bool down, bool alt)
        {
            if (showing && !SystemKeys.IsDown(Native.VK_MENU))
            {
                showing = false;          // Alt went up without us seeing it
                Post(Cancel);
            }
            if (vk == Tab)
            {
                if (!showing)
                {
                    if (!down || !alt || SystemKeys.IsDown(Native.VK_CONTROL)) return false;
                    showing = true;
                }
                if (down)
                {
                    int dir = SystemKeys.IsDown(Native.VK_SHIFT) ? -1 : 1;
                    Post(() => Step(dir));
                }
                return true;
            }
            if (!showing) return false;
            switch ((int)vk)
            {
                case Esc: if (down) Post(Cancel); return true;
                case Enter: if (down) Post(Commit); return true;
                case Left_: case Up: if (down) Post(() => Step(-1)); return true;
                case Right_: case Down: if (down) Post(() => Step(1)); return true;
                case 0x12: case 0xA4: case 0xA5:
                    if (!down)
                    {
                        SystemKeys.Swallow();
                        Post(Commit);
                    }
                    return false;
            }
            return false;
        }

        // CRYSTALUI_DEMO=switcher: opens by itself for screenshots
        public static void Demo()
        {
            showing = true;
            Step(1);
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            t.Tick += (s, e) => { t.Stop(); Cancel(); };
            t.Start();
        }

        static void Post(Action a) { Application.Current.Dispatcher.BeginInvoke(a); }

        static void Step(int dir)
        {
            try
            {
                if (instance == null) instance = new Switcher();
                if (!instance.IsVisible) { if (showing && !instance.Open(dir)) showing = false; }
                else instance.Select(instance.selected + dir);
            }
            catch (Exception ex)
            {
                Log.Write("switcher: " + ex);
                showing = false;
                if (instance != null) instance.Close2();
            }
        }

        static void Commit()
        {
            showing = false;
            if (instance == null || !instance.IsVisible) return;
            var target = instance.windows[instance.selected].Hwnd;
            instance.Close2();
            WindowActions.Focus(target);
        }

        static void Cancel()
        {
            showing = false;
            if (instance != null && instance.IsVisible) instance.Close2();
        }

        bool Open(int dir)
        {
            windows = WindowTracker.Enumerate();
            // CRYSTALUI_SWITCHER_ONLY=notepad;calc: screenshots list only these apps, so nothing private shows
            var only = Environment.GetEnvironmentVariable("CRYSTALUI_SWITCHER_ONLY");
            if (!string.IsNullOrEmpty(only))
            {
                var names = only.ToLowerInvariant().Split(';');
                windows = windows.FindAll(w => w.Exe != null && Array.Exists(names, n => n.Length > 0 && System.IO.Path.GetFileNameWithoutExtension(w.Exe).ToLowerInvariant().Contains(n)));
            }
            if (windows.Count == 0) return false;
            Theme.Apply(App.Config);
            Build();
            selected = windows.Count == 1 ? 0 : dir > 0 ? 1 : windows.Count - 1;
            Select(selected);
            Show();
            UpdateLayout();
            var wa = SystemParameters.WorkArea;
            Left = Math.Round(wa.Left + (wa.Width - ActualWidth) / 2);
            Top = Math.Round(wa.Top + (wa.Height - ActualHeight) / 2);
            Thumbnails();
            return true;
        }

        void Close2()
        {
            foreach (var t in thumbs) Native.DwmUnregisterThumbnail(t);
            thumbs.Clear();
            Hide();
        }

        void Build()
        {
            cards.Clear();
            previews.Clear();
            double room = SystemParameters.WorkArea.Width - 160;
            int perRow = Math.Max(1, Math.Min(windows.Count, (int)(room / CardW)));
            var panel = new WrapPanel { Width = perRow * CardW + 2 };
            for (int i = 0; i < windows.Count; i++)
            {
                var w = windows[i];
                var icon = Shell.WindowIcon(w.Hwnd) ?? (w.Exe != null ? Shell.Icon(w.Exe, 32) : null);

                var head = new DockPanel { Margin = new Thickness(2, 0, 2, 8), LastChildFill = true };
                if (icon != null)
                {
                    var small = new Image { Source = icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0) };
                    RenderOptions.SetBitmapScalingMode(small, BitmapScalingMode.HighQuality);
                    head.Children.Add(small);
                }
                var title = Theme.Label(w.Title, Tokens.TypeCaption, Theme.Text);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                head.Children.Add(title);

                var big = new Image { Source = icon, Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(big, BitmapScalingMode.HighQuality);
                var preview = new Border
                {
                    Width = ThumbW, Height = ThumbH,
                    CornerRadius = new CornerRadius(6),
                    Background = Theme.Solid(Theme.WithA(Tokens.BgBase, 0.55)),
                    Child = big,
                };
                previews.Add(preview);

                var stack = new StackPanel { Width = ThumbW };
                stack.Children.Add(head);
                stack.Children.Add(preview);
                var card = new Border
                {
                    Padding = new Thickness(8),
                    Margin = new Thickness(4),
                    CornerRadius = new CornerRadius(Tokens.RadiusControl),
                    BorderThickness = new Thickness(1.5),
                    Child = stack,
                    Cursor = Cursors.Hand,
                };
                int index = i;
                card.MouseEnter += (s, e) => Select(index);
                card.MouseLeftButtonUp += (s, e) => { selected = index; Commit(); };
                cards.Add(card);
                panel.Children.Add(card);
            }
            Content = Surface(panel, new Thickness(10));
        }

        void Select(int i)
        {
            if (cards.Count == 0) return;
            selected = ((i % cards.Count) + cards.Count) % cards.Count;
            for (int k = 0; k < cards.Count; k++)
            {
                bool on = k == selected;
                cards[k].BorderBrush = on ? Theme.Accent : Brushes.Transparent;
                cards[k].Background = on ? Theme.Solid(Theme.WithA(Theme.AccentColor, 0.10)) : Brushes.Transparent;
            }
        }

        void Thumbnails()
        {
            double dpi = Dpi;
            for (int i = 0; i < windows.Count; i++)
            {
                var h = windows[i].Hwnd;
                if (Native.IsIconic(h)) continue; // minimized: DWM has nothing to show, keep the icon
                IntPtr t;
                if (Native.DwmRegisterThumbnail(Hwnd, h, out t) != 0) continue;
                thumbs.Add(t);
                Native.SIZE size;
                if (Native.DwmQueryThumbnailSourceSize(t, out size) != 0 || size.cx <= 0 || size.cy <= 0) continue;
                var at = previews[i].TransformToAncestor(this).Transform(new Point(0, 0));
                double bw = ThumbW * dpi, bh = ThumbH * dpi;
                double scale = Math.Min(1, Math.Min(bw / size.cx, bh / size.cy));
                double w = size.cx * scale, ht = size.cy * scale;
                double x = at.X * dpi + (bw - w) / 2, y = at.Y * dpi + (bh - ht) / 2;
                var props = new Native.DWM_THUMBNAIL_PROPERTIES
                {
                    dwFlags = 0x1 | 0x4 | 0x8 | 0x10, // destination, opacity, visible, client-area flag
                    rcDestination = new Native.RECT { Left = (int)x, Top = (int)y, Right = (int)(x + w), Bottom = (int)(y + ht) },
                    opacity = 255,
                    fVisible = 1,
                    fSourceClientAreaOnly = 0,
                };
                if (Native.DwmUpdateThumbnailProperties(t, ref props) == 0) previews[i].Child.Visibility = Visibility.Hidden;
            }
        }
    }
}
