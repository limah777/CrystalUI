using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CrystalUI
{
    // A wider bar item on its own soft pill: something real on the left (a cover, a ring,
    // a graph), a bold first line and a muted second line.
    internal class Chip : DockButton
    {
        public readonly Border Lead, Pill;
        public readonly TextBlock Title, Sub;
        readonly StackPanel text, row;
        static Brush rest;

        public Chip(double height, double fontSize, double maxText = 150) : base(null, double.NaN, height)
        {
            Plain = true;
            Margin = new Thickness(3, 0, 3, 0);
            if (rest == null) { rest = new SolidColorBrush(Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF)); rest.Freeze(); }
            double inner = Math.Round(height * 0.86);
            double lead = Math.Round(inner * 0.66);
            Lead = new Border { Width = lead, Height = lead, VerticalAlignment = VerticalAlignment.Center };
            Title = Theme.Label("", fontSize - 0.5, Theme.Text, true);
            Sub = Theme.Label("", Math.Max(10, fontSize - 2), Theme.Muted);
            foreach (var tb in new[] { Title, Sub })
            {
                tb.TextWrapping = TextWrapping.NoWrap;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.MaxWidth = maxText;
                tb.LineHeight = Math.Round(tb.FontSize * 1.2);
            }
            text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            text.Children.Add(Title);
            text.Children.Add(Sub);
            row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(7, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(Lead);
            row.Children.Add(text);
            Pill = new Border
            {
                Height = inner,
                CornerRadius = new CornerRadius(Math.Round(inner * 0.32)),
                Background = rest,
                Child = row,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Child = Pill;
            MouseEnter += (s, e) => Pill.Background = Theme.Hover;
            MouseLeave += (s, e) => Pill.Background = rest;
        }

        // just the left part, for "nothing to show"
        public bool Compact
        {
            set
            {
                text.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
                row.Margin = value ? new Thickness(7, 0, 7, 0) : new Thickness(7, 0, 14, 0);
            }
        }
    }

    // How much of something is used, drawn as an arc.
    internal class Ring : FrameworkElement
    {
        double value;
        Brush stroke = Theme.Accent;

        public double Value { get { return value; } set { this.value = Math.Max(0, Math.Min(1, value)); InvalidateVisual(); } }
        public Brush Stroke { set { stroke = value; InvalidateVisual(); } }

        protected override void OnRender(DrawingContext dc)
        {
            double s = Math.Min(ActualWidth, ActualHeight);
            if (s <= 0) return;
            double th = Math.Max(2.5, Math.Round(s * 0.14, 1)), r = (s - th) / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            dc.DrawEllipse(null, new Pen(Theme.Track, th), c, r, r);
            if (value <= 0.005) return;
            var pen = new Pen(stroke, th) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (value >= 0.999) { dc.DrawEllipse(null, pen, c, r, r); return; }
            double a = value * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new Point(c.X, c.Y - r), false, false);
                ctx.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, value > 0.5, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }
    }

    // The last minute or so of a value, as a small line graph.
    internal class Spark : FrameworkElement
    {
        const int Points = 24;
        readonly List<double> values = new List<double>();

        public void Add(double v)
        {
            values.Add(Math.Max(0, Math.Min(1, v)));
            if (values.Count > Points) values.RemoveAt(0);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRoundedRectangle(Theme.Solid(Theme.WithA(Theme.AccentColor, 0.07)), null, new Rect(0, 0, w, h), 4, 4);
            if (values.Count < 2) return;
            double step = w / (Points - 1), x0 = w - step * (values.Count - 1);
            Func<int, Point> at = i => new Point(x0 + i * step, h - 2 - values[i] * (h - 4));
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var l = line.Open())
            using (var f = area.Open())
            {
                l.BeginFigure(at(0), false, false);
                f.BeginFigure(new Point(x0, h), true, true);
                f.LineTo(at(0), false, false);
                for (int i = 1; i < values.Count; i++) { l.LineTo(at(i), true, true); f.LineTo(at(i), false, false); }
                f.LineTo(new Point(w, h), false, false);
            }
            line.Freeze();
            area.Freeze();
            var fill = new LinearGradientBrush(Theme.WithA(Theme.AccentColor, 0.35), Theme.WithA(Theme.AccentColor, 0), 90);
            fill.Freeze();
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 4, 4));
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(Theme.Accent, 1.5) { LineJoin = PenLineJoin.Round }, line);
            dc.Pop();
        }
    }
}
