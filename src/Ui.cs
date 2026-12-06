using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace CrystalUI
{
    internal static class Tokens
    {
        // colour
        public static readonly Color BgBase = Rgb(0x0B0D10);
        public static readonly Color BgSecondary = Rgb(0x111418);
        public static readonly Color BgRaised = Rgb(0x1A1F25);
        public static readonly Color TextPrimary = Rgb(0xE6E9EE);
        public static readonly Color TextSecondary = Rgb(0xA7B0B8);
        public static readonly Color BorderDefault = Rgb(0x2A3138);
        public static readonly Color BorderActive = Rgb(0x3A444D);
        public static readonly Color AccentIce = Rgb(0x71E1D6);
        public static readonly Color AccentAmber = Rgb(0xE3B15E);
        public static readonly Color AccentMint = Rgb(0x8BE29F);
        public static readonly Color Danger = Rgb(0xC42B1C);

        // glass (opacity of BgRaised over the backdrop)
        public const double OpacityBar = 0.60;
        public const double OpacityWindow = 0.68;
        public const double OpacityOverlay = 0.40;

        // radius
        public const double RadiusBar = 16;
        public const double RadiusWindow = 20;
        public const double RadiusMenu = 12;
        public const double RadiusControl = 10;
        public const double BorderWidth = 1;

        // spacing
        public const double Space = 8;
        public const double SpaceSection = 24;
        public const double SpaceItem = 12;

        // type
        public const double TypeTitle = 32;     // Manrope 700
        public const double TypeSection = 20;   // Manrope 600
        public const double TypeBody = 15;      // Segoe UI Variable 400
        public const double TypeCaption = 13;   // Segoe UI Variable 400

        static Color Rgb(int v) { return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v); }

        public static Color AccentFor(string id)
        {
            return id == "amber" ? AccentAmber : id == "mint" ? AccentMint : AccentIce;
        }
    }

    internal static class Theme
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        public static readonly FontFamily Display = LoadManrope();

        public static bool Animate = true;
        public static Brush Text, Muted, Faint, Hover, Pressed, Running, Flash, FlyoutBg, FlyoutBorder, Separator, Panel, RowHover, Track, OnAccent;
        public static Color AccentColor;
        public static Brush Accent, AccentSoft;
        public static Style FocusRing;

        static Theme() { Apply(new Config()); }

        public static void Apply(Config c)
        {
            Lang.Use(c.Language);
            Animate = c.Animations;
            Text = B(Tokens.TextPrimary);
            Muted = B(Tokens.TextSecondary);
            Faint = B(WithA(Tokens.TextSecondary, 0x70));
            Hover = B(WithA(Colors.White, 0x12));
            Pressed = B(WithA(Colors.White, 0x0A));
            Running = B(WithA(Tokens.TextSecondary, 0xB0));
            FlyoutBg = B(WithA(Tokens.BgSecondary, 0xF5));
            FlyoutBorder = B(Tokens.BorderDefault);
            Separator = B(Tokens.BorderDefault);
            Panel = B(WithA(Tokens.BgSecondary, 0x99));
            RowHover = B(WithA(Colors.White, 0x08));
            Track = B(Tokens.BorderActive);
            OnAccent = B(Tokens.BgBase);

            AccentColor = Tokens.AccentFor(c.Accent);
            Accent = B(AccentColor);
            AccentSoft = B(WithA(AccentColor, 0x24));
            // Attention (a window asks for it): amber, unless amber is the accent.
            Flash = B(c.Accent == "amber" ? Color.FromRgb(0xF2, 0x8B, 0x6B) : Tokens.AccentAmber);
            FocusRing = MakeFocusRing();
        }

        public static bool TransparencyEnabled
        {
            get
            {
                try
                {
                    var v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1);
                    return !(v is int) || (int)v != 0;
                }
                catch { return true; }
            }
        }

        static FontFamily LoadManrope()
        {
            const string fallback = "Segoe UI Variable Display, Segoe UI";
            try
            {
                var dir = System.IO.Path.Combine(Config.Dir, "fonts");
                Directory.CreateDirectory(dir);
                foreach (var name in new[] { "Manrope-Bold.ttf", "Manrope-SemiBold.ttf" })
                {
                    var path = System.IO.Path.Combine(dir, name);
                    if (File.Exists(path)) continue;
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                    {
                        if (s == null) return new FontFamily(fallback);
                        using (var f = File.Create(path)) s.CopyTo(f);
                    }
                }
                return new FontFamily(new Uri(dir + System.IO.Path.DirectorySeparatorChar), "./#Manrope, " + fallback);
            }
            catch (Exception ex)
            {
                Log.Write("font: " + ex.Message);
                return new FontFamily(fallback);
            }
        }

        static Style MakeFocusRing()
        {
            var rect = new FrameworkElementFactory(typeof(Rectangle));
            rect.SetValue(Shape.StrokeProperty, Accent);
            rect.SetValue(Shape.StrokeThicknessProperty, 1.5);
            rect.SetValue(Rectangle.RadiusXProperty, Tokens.RadiusControl);
            rect.SetValue(Rectangle.RadiusYProperty, Tokens.RadiusControl);
            rect.SetValue(FrameworkElement.MarginProperty, new Thickness(-3));
            rect.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
            var style = new Style();
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate { VisualTree = rect }));
            style.Seal();
            return style;
        }

        public static void Keyboard(FrameworkElement el, Action activate)
        {
            el.Focusable = true;
            el.FocusVisualStyle = FocusRing;
            if (activate != null)
                el.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter || e.Key == Key.Space) { activate(); e.Handled = true; }
                };
        }

        static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Brush Solid(Color c) { return B(c); }
        public static Color WithA(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        public static Color WithA(Color c, double opacity) { return WithA(c, (byte)Math.Round(Math.Max(0, Math.Min(1, opacity)) * 255)); }

        public static string Hex(Color c) { return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }

        public static Duration Dur(int ms) { return new Duration(TimeSpan.FromMilliseconds(Animate ? ms : 0)); }

        public static ToolTip MakeToolTip(object content = null)
        {
            return new ToolTip
            {
                Content = content,
                Background = FlyoutBg,
                Foreground = Text,
                BorderBrush = FlyoutBorder,
                FontFamily = Font,
                FontSize = Tokens.TypeCaption - 1,
                Padding = new Thickness(10, 5, 10, 6),
                Placement = Flyout.Above ? PlacementMode.Top : PlacementMode.Bottom,
            };
        }

        public static TextBlock Glyph(string glyph, double size, Brush brush = null)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = Icons,
                FontSize = size,
                Foreground = brush ?? Text,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        public static TextBlock Label(string text, double size = Tokens.TypeBody, Brush brush = null, bool semibold = false)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Font,
                FontSize = size,
                Foreground = brush ?? Text,
                FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        public static TextBlock Heading(string text, double size, bool bold)
        {
            return new TextBlock
            {
                Text = text,
                FontFamily = Display,
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = Text,
                LineHeight = size * (bold ? 1.2 : 1.3),
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            };
        }

        public static TextBlock Wordmark(double size)
        {
            var tb = new TextBlock { FontFamily = Display, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Text, VerticalAlignment = VerticalAlignment.Center };
            tb.Inlines.Add(new System.Windows.Documents.Run("Crystal"));
            tb.Inlines.Add(new System.Windows.Documents.Run("UI") { Foreground = Accent });
            return tb;
        }
    }

    internal class DockButton : Border
    {
        public event Action<MouseButton> Clicked;
        bool down;
        readonly ScaleTransform scale = new ScaleTransform(1, 1);

        public DockButton(UIElement content, double width, double height, double radius = Tokens.RadiusControl)
        {
            Width = width;
            Height = height;
            CornerRadius = new CornerRadius(radius);
            Background = Brushes.Transparent;
            Child = content;
            Margin = new Thickness(1, 0, 1, 0);
            SnapsToDevicePixels = true;
            MouseEnter += (s, e) => { if (!Plain) Background = Theme.Hover; };
            MouseLeave += (s, e) => { Background = Brushes.Transparent; down = false; ScaleTo(1); };
            MouseDown += (s, e) => { down = true; if (!Plain) Background = Theme.Pressed; ScaleTo(Plain ? 0.97 : 0.94); e.Handled = true; };
            MouseUp += (s, e) =>
            {
                Background = IsMouseOver && !Plain ? Theme.Hover : Brushes.Transparent;
                ScaleTo(1);
                if (down && !SuppressClick && Clicked != null) Clicked(e.ChangedButton);
                down = false;
                SuppressClick = false;
                e.Handled = true;
            };
            RenderTransformOrigin = new Point(0.5, 0.5);
            var group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(Translate);
            group.Children.Add(Spread);
            RenderTransform = group;
        }

        public bool Plain;

        public readonly TranslateTransform Spread = new TranslateTransform();

        public readonly TranslateTransform Translate = new TranslateTransform();

        public bool SuppressClick;

        void ScaleTo(double s)
        {
            var a = new DoubleAnimation(s, Theme.Dur(110)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }
    }

    internal class Flyout
    {
        static Flyout current;
        public static bool Above = true;
        public static bool IsAnyOpen { get { return current != null && current.Popup.IsOpen; } }
        public static event Action AllClosed;

        public readonly Popup Popup;
        public readonly StackPanel Panel;
        const double ShadowMargin = 16;

        public Flyout(UIElement target, double minWidth = 220)
        {
            Panel = new StackPanel { MinWidth = minWidth };
            var border = new Border
            {
                Background = Theme.FlyoutBg,
                BorderBrush = Theme.FlyoutBorder,
                BorderThickness = new Thickness(Tokens.BorderWidth),
                CornerRadius = new CornerRadius(Tokens.RadiusMenu),
                Padding = new Thickness(6),
                Margin = new Thickness(ShadowMargin),
                Child = Panel,
                Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.5, Direction = 270, Color = Colors.Black },
            };
            TextOptions.SetTextFormattingMode(border, TextFormattingMode.Display);
            Popup = new Popup
            {
                Child = border,
                AllowsTransparency = true,
                StaysOpen = false,
                PlacementTarget = target,
                Placement = PlacementMode.Custom,
                PopupAnimation = Theme.Animate ? PopupAnimation.Fade : PopupAnimation.None,
            };
            bool above = Above;
            Popup.CustomPopupPlacementCallback = (popupSize, targetSize, offset) => new[]
            {
                new CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2,
                    above ? -popupSize.Height + ShadowMargin - 12 : targetSize.Height - ShadowMargin + 12), PopupPrimaryAxis.Horizontal),
            };
            Popup.Closed += (s, e) =>
            {
                if (current == this) { current = null; if (AllClosed != null) AllClosed(); }
            };
        }

        public static void CloseAll() { if (current != null) current.Popup.IsOpen = false; }

        public void Show()
        {
            if (current != null && current != this) current.Popup.IsOpen = false;
            current = this;
            Popup.IsOpen = true;
        }

        public void Close() { Popup.IsOpen = false; }

        public void AddHeader(string text)
        {
            Panel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = Theme.Muted,
                FontFamily = Theme.Font,
                FontSize = Tokens.TypeCaption - 1,
                Margin = new Thickness(10, 6, 10, 6),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 340,
            });
        }

        public void AddSeparator()
        {
            Panel.Children.Add(new Border { Height = 1, Background = Theme.Separator, Margin = new Thickness(4, 5, 4, 5) });
        }

        public Border AddItem(string text, Action click, string glyph = null, ImageSource icon = null, bool check = false, Action rightClick = null, bool bold = false)
        {
            var grid = new Grid { Margin = new Thickness(10, 0, 10, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            if (icon != null)
            {
                var img = new Image { Source = icon, Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Left };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                grid.Children.Add(img);
            }
            else if (glyph != null)
            {
                var g = Theme.Glyph(glyph, 14, Theme.Muted);
                g.HorizontalAlignment = HorizontalAlignment.Left;
                grid.Children.Add(g);
            }
            var tb = new TextBlock
            {
                Text = text,
                Foreground = Theme.Text,
                FontFamily = Theme.Font,
                FontSize = Tokens.TypeCaption,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 320,
            };
            Grid.SetColumn(tb, 1);
            grid.Children.Add(tb);
            if (check)
            {
                var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3), Background = Theme.Accent, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(dot, 2);
                grid.Children.Add(dot);
            }
            var row = new Border { Child = grid, Height = 36, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
            row.MouseEnter += (s, e) => row.Background = Theme.Hover;
            row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Close();
                if (click != null) row.Dispatcher.BeginInvoke(click);
            };
            if (rightClick != null)
                row.MouseRightButtonUp += (s, e) => { e.Handled = true; Close(); row.Dispatcher.BeginInvoke(rightClick); };
            Panel.Children.Add(row);
            return row;
        }

        public void AddElement(UIElement el) { Panel.Children.Add(el); }
    }

    internal class SimpleSlider : Grid
    {
        readonly Border fill;
        readonly Border thumb;
        double value;
        public event Action<double> ValueChanged;
        public double Step = 0.02;

        const double ThumbSize = 16;

        public SimpleSlider(double width)
        {
            Width = width;
            Height = 28;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.Track, VerticalAlignment = VerticalAlignment.Center });
            fill = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = Theme.Accent, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            Children.Add(fill);
            thumb = new Border
            {
                Width = ThumbSize, Height = ThumbSize, CornerRadius = new CornerRadius(ThumbSize / 2),
                Background = Theme.Accent,
                BorderBrush = Theme.OnAccent, BorderThickness = new Thickness(3),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            Children.Add(thumb);
            MouseEnter += (s, e) => thumb.BorderThickness = new Thickness(2);
            MouseLeave += (s, e) => thumb.BorderThickness = new Thickness(3);
            MouseLeftButtonDown += (s, e) => { CaptureMouse(); SetFrom(e.GetPosition(this).X); e.Handled = true; };
            MouseMove += (s, e) => { if (IsMouseCaptured) SetFrom(e.GetPosition(this).X); };
            MouseLeftButtonUp += (s, e) => { ReleaseMouseCapture(); e.Handled = true; };
            MouseWheel += (s, e) => { Set(value + (e.Delta > 0 ? Step : -Step), true); e.Handled = true; };
            Theme.Keyboard(this, null);
            KeyDown += (s, e) =>
            {
                if (e.Key == Key.Right || e.Key == Key.Up) { Set(value + Step, true); e.Handled = true; }
                else if (e.Key == Key.Left || e.Key == Key.Down) { Set(value - Step, true); e.Handled = true; }
                else if (e.Key == Key.Home) { Set(0, true); e.Handled = true; }
                else if (e.Key == Key.End) { Set(1, true); e.Handled = true; }
            };
        }

        void SetFrom(double x) { Set((x - ThumbSize / 2) / (Width - ThumbSize), true); }

        public double Value { get { return value; } set { Set(value, false); } }

        void Set(double v, bool raise)
        {
            value = Math.Max(0, Math.Min(1, v));
            double x = value * (Width - ThumbSize);
            thumb.Margin = new Thickness(x, 0, 0, 0);
            fill.Width = Math.Max(0, x + ThumbSize / 2);
            if (raise && ValueChanged != null) ValueChanged(value);
        }
    }

    internal class ToggleSwitch : Border
    {
        readonly Border knob;
        bool on;
        public event Action<bool> Changed;

        public ToggleSwitch(bool initial)
        {
            Width = 44; Height = 24;
            CornerRadius = new CornerRadius(12);
            BorderThickness = new Thickness(Tokens.BorderWidth);
            Cursor = Cursors.Hand;
            knob = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            Child = knob;
            on = initial;
            Render(false);
            MouseLeftButtonUp += (s, e) => { Toggle(); e.Handled = true; };
            MouseEnter += (s, e) => { if (!on) BorderBrush = Theme.Muted; };
            MouseLeave += (s, e) => Render(false);
            Theme.Keyboard(this, Toggle);
        }

        void Toggle()
        {
            if (!IsEnabled) return;
            on = !on;
            Render(true);
            if (Changed != null) Changed(on);
        }

        public bool IsOn { get { return on; } }

        void Render(bool animate)
        {
            Background = on ? Theme.Accent : Brushes.Transparent;
            BorderBrush = on ? Theme.Accent : Theme.Track;
            knob.Background = on ? Theme.OnAccent : Theme.Muted;
            var to = new Thickness(on ? 23 : 3, 0, 0, 0);
            if (animate && Theme.Animate)
                knob.BeginAnimation(MarginProperty, new ThicknessAnimation(to, Theme.Dur(140)) { EasingFunction = new QuadraticEase() });
            else { knob.BeginAnimation(MarginProperty, null); knob.Margin = to; }
        }
    }

    internal class Segmented : Border
    {
        public event Action<string> Changed;
        readonly List<KeyValuePair<string, Border>> items = new List<KeyValuePair<string, Border>>();
        string selected;

        public Segmented(string selectedId, params string[] idLabelPairs)
        {
            selected = selectedId;
            Background = Theme.Solid(Theme.WithA(Tokens.BgBase, 0.6));
            BorderBrush = Theme.Separator;
            BorderThickness = new Thickness(Tokens.BorderWidth);
            CornerRadius = new CornerRadius(Tokens.RadiusControl);
            Padding = new Thickness(3);
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i + 1 < idLabelPairs.Length; i += 2)
            {
                string id = idLabelPairs[i];
                var b = new Border
                {
                    CornerRadius = new CornerRadius(Tokens.RadiusControl - 3),
                    BorderThickness = new Thickness(Tokens.BorderWidth),
                    Padding = new Thickness(14, 5, 14, 6),
                    Child = Theme.Label(idLabelPairs[i + 1], Tokens.TypeCaption),
                    Cursor = Cursors.Hand,
                };
                Action pick = () => { selected = id; Render(); if (Changed != null) Changed(id); };
                b.MouseLeftButtonUp += (s, e) => { pick(); e.Handled = true; };
                b.MouseEnter += (s, e) => { if (selected != id) b.Background = Theme.RowHover; };
                b.MouseLeave += (s, e) => Render();
                Theme.Keyboard(b, pick);
                items.Add(new KeyValuePair<string, Border>(id, b));
                sp.Children.Add(b);
            }
            Child = sp;
            Render();
        }

        void Render()
        {
            foreach (var kv in items)
            {
                bool sel = kv.Key == selected;
                kv.Value.Background = sel ? Theme.Solid(Tokens.BgRaised) : Brushes.Transparent;
                kv.Value.BorderBrush = sel ? Theme.Solid(Tokens.BorderActive) : Brushes.Transparent;
                ((TextBlock)kv.Value.Child).Foreground = sel ? Theme.Text : Theme.Muted;
            }
        }
    }

    internal class AccentPicker : StackPanel
    {
        public event Action<string> Changed;
        readonly List<KeyValuePair<string, Border>> rings = new List<KeyValuePair<string, Border>>();

        public AccentPicker(string selected)
        {
            Orientation = Orientation.Horizontal;
            foreach (var pair in new[] { new[] { "ice", Lang.T("Ciano gelo", "Ice cyan") }, new[] { "amber", Lang.T("Âmbar", "Amber") }, new[] { "mint", Lang.T("Verde-menta", "Mint") } })
            {
                string id = pair[0];
                var swatch = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(7), Background = Theme.Solid(Tokens.AccentFor(id)) };
                var ring = new Border
                {
                    Width = 36, Height = 36, CornerRadius = new CornerRadius(Tokens.RadiusControl), Margin = new Thickness(4, 0, 0, 0),
                    BorderThickness = new Thickness(2), Child = swatch, Cursor = Cursors.Hand,
                    ToolTip = Theme.MakeToolTip(pair[1]),
                };
                Action pick = () => { Select(id); if (Changed != null) Changed(id); };
                ring.MouseLeftButtonUp += (s, e) => { pick(); e.Handled = true; };
                Theme.Keyboard(ring, pick);
                rings.Add(new KeyValuePair<string, Border>(id, ring));
                Children.Add(ring);
            }
            Select(selected);
        }

        void Select(string id)
        {
            foreach (var kv in rings) kv.Value.BorderBrush = kv.Key == id ? Theme.Solid(Tokens.AccentFor(id)) : Brushes.Transparent;
        }
    }

    internal class TextButton : Border
    {
        public TextButton(string text, Action click, string glyph = null, string kind = "plain")
        {
            bool primary = kind == "primary";
            Brush bg = primary ? Theme.Accent : Theme.Solid(Theme.WithA(Tokens.BgRaised, 0.8));
            Brush fg = primary ? Theme.OnAccent : Theme.Text;
            Background = bg;
            BorderBrush = primary ? Theme.Accent : Theme.Solid(Tokens.BorderDefault);
            BorderThickness = new Thickness(Tokens.BorderWidth);
            CornerRadius = new CornerRadius(Tokens.RadiusControl);
            Padding = new Thickness(14, 7, 16, 8);
            Cursor = Cursors.Hand;
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (glyph != null) { var g = Theme.Glyph(glyph, 13, kind == "danger" ? Theme.Solid(Color.FromRgb(0xFF, 0x99, 0x8F)) : fg); g.Margin = new Thickness(0, 1, 9, 0); sp.Children.Add(g); }
            sp.Children.Add(Theme.Label(text, Tokens.TypeCaption, fg, primary));
            Child = sp;
            MouseEnter += (s, e) => { BorderBrush = primary ? Theme.Accent : Theme.Solid(Tokens.BorderActive); if (!primary) Background = Theme.Solid(Tokens.BgRaised); else Opacity = 0.9; };
            MouseLeave += (s, e) => { BorderBrush = primary ? Theme.Accent : Theme.Solid(Tokens.BorderDefault); Background = bg; Opacity = 1; };
            MouseLeftButtonUp += (s, e) => { e.Handled = true; click(); };
            Theme.Keyboard(this, click);
        }
    }
}

namespace CrystalUI
{
    // A wider bar item: a small colored tile, a bold first line and a muted second line.
    internal class Chip : DockButton
    {
        public readonly Border Tile;
        public readonly TextBlock Title, Sub;

        public Chip(double height, double fontSize, double maxText = 150) : base(null, double.NaN, height)
        {
            double t = Math.Round(height * 0.62);
            Tile = new Border { Width = t, Height = t, CornerRadius = new CornerRadius(Math.Round(t * 0.3)), VerticalAlignment = VerticalAlignment.Center };
            Title = Theme.Label("", fontSize, Theme.Text, true);
            Sub = Theme.Label("", Math.Max(10, fontSize - 2), Theme.Muted);
            foreach (var tb in new[] { Title, Sub })
            {
                tb.TextWrapping = TextWrapping.NoWrap;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.MaxWidth = maxText;
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            text.Children.Add(Title);
            text.Children.Add(Sub);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 0, 12, 0) };
            row.Children.Add(Tile);
            row.Children.Add(text);
            Child = row;
        }
    }
}
