using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace CrystalUI
{
    internal class AppButton : DockButton
    {
        public AppGroup Group;
        public string Label = "";
        readonly Image image;
        readonly TextBlock fallback;
        readonly Border indicator;
        readonly ToolTip tip;
        readonly ScaleTransform zoom = new ScaleTransform(1, 1);
        readonly TranslateTransform hop = new TranslateTransform();
        readonly string style;
        readonly bool top, hoverZoom, dock;
        readonly double iconSize;
        string iconSource;
        bool bouncing;

        public AppButton(double width, double height, double iconSize, string indicatorStyle, bool atTop, bool zoomOnHover, bool dockStyle)
            : base(new Grid(), width, height)
        {
            style = indicatorStyle;
            top = atTop;
            hoverZoom = zoomOnHover && !dockStyle;
            dock = dockStyle;
            this.iconSize = iconSize;
            Plain = dock;
            if (dock) Margin = new Thickness(0);
            var grid = (Grid)Child;

            var transforms = new TransformGroup();
            transforms.Children.Add(zoom);
            transforms.Children.Add(hop);
            image = new Image
            {
                Width = iconSize, Height = iconSize,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = transforms,
                // the dock grows icons away from the screen edge
                RenderTransformOrigin = dock ? new Point(0.5, top ? 0 : 1) : new Point(0.5, 0.5),
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            if (dock) image.Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35, Direction = top ? 90 : 270 };
            grid.Children.Add(image);

            fallback = Theme.Glyph("", iconSize * 0.8, Theme.Muted);
            fallback.Visibility = Visibility.Collapsed;
            grid.Children.Add(fallback);

            double inset = dock ? Math.Max(2, (height - iconSize) / 2 - 7) : 1;
            indicator = new Border
            {
                Height = 3,
                Width = 0,
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, top ? inset : 0, 0, top ? 0 : inset),
                Background = Theme.Running,
                Visibility = style == "none" ? Visibility.Collapsed : Visibility.Visible,
            };
            if (style == "dot") { indicator.Height = 4; indicator.CornerRadius = new CornerRadius(2); }
            grid.Children.Add(indicator);

            if (!dock)
            {
                tip = Theme.MakeToolTip();
                ToolTip = tip;
                ToolTipService.SetInitialShowDelay(this, 450);
                MouseEnter += (s, e) => ZoomTo(1.1);
                MouseLeave += (s, e) => ZoomTo(1);
            }
        }

        public void SetIcon(ImageSource src, string sourceKey)
        {
            if (sourceKey == iconSource && image.Source != null) return;
            iconSource = sourceKey;
            image.Source = src;
            fallback.Visibility = src == null ? Visibility.Visible : Visibility.Collapsed;
        }

        void ZoomTo(double s)
        {
            if (!hoverZoom && s > 1) return;
            var a = new DoubleAnimation(s, Theme.Dur(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            zoom.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            zoom.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        }

        public void ResetZoom()
        {
            if (dock) SetMagnify(1, 0); else ZoomTo(1);
        }

        public void SetMagnify(double scale, double offset)
        {
            zoom.ScaleX = zoom.ScaleY = scale;
            Spread.X = offset;
        }

        // launch: dock bounces like macOS, the bar hops once
        public void Bounce()
        {
            if (!Theme.Animate || bouncing) return;
            bouncing = true;
            double h = (top ? 1 : -1) * (dock ? Math.Round(iconSize * 0.5) : 5);
            var a = new DoubleAnimationUsingKeyFrames { RepeatBehavior = new RepeatBehavior(dock ? 3 : 1) };
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(h, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(dock ? 260 : 170)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(dock ? 540 : 420)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            a.Completed += (s, e) => bouncing = false;
            hop.BeginAnimation(TranslateTransform.YProperty, a);
        }

        void StopBounce()
        {
            if (!bouncing) return;
            bouncing = false;
            hop.BeginAnimation(TranslateTransform.YProperty, null);
            hop.Y = 0;
        }

        // state
        public void Update(AppGroup g, bool active, bool flashing)
        {
            Group = g;
            if (g.Running) StopBounce();

            if (style != "none")
            {
                double target;
                if (!g.Running) target = 0;
                else if (style == "dot") target = dock ? 4 : active || flashing ? 10 : 4;
                else target = active || flashing ? 16 : 6;
                indicator.Background = flashing ? Theme.Flash : active ? Theme.Accent : Theme.Running;
                double current = double.IsNaN(indicator.Width) ? 0 : indicator.Width;
                if (Math.Abs(current - target) > 0.1)
                    indicator.BeginAnimation(WidthProperty, new DoubleAnimation(target, Theme.Dur(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }, HandoffBehavior.SnapshotAndReplace);
            }

            string text = g.Name ?? "";
            if (g.Windows.Count == 1 && !string.Equals(g.Windows[0].Title, text, StringComparison.Ordinal)) text = g.Windows[0].Title;
            else if (g.Windows.Count > 1) text = g.Name + "  (" + g.Windows.Count + Lang.T(Lang.T(" janelas)", " windows)"), " windows)");
            Label = dock ? (g.Name ?? text) : text;
            if (tip != null) tip.Content = text;
        }
    }
}
