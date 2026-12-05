using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CrystalUI
{
    internal static class Brand
    {
        // Outline: spine on the left, two arms meeting at the inner vertex I.
        static readonly Point L1 = new Point(22, 35), T = new Point(56, 14), TR = new Point(80, 31), I = new Point(44, 50),
                              BR = new Point(80, 69), B = new Point(56, 86), L2 = new Point(22, 65);

        class Face
        {
            public Point[] P;
            public Color C0, C1;      // gradient from G0 to G1 (same colour = flat)
            public Point G0, G1;
        }

        static Color W(double a) { return Theme.WithA(Colors.White, a); }

        static List<Face> Faces(Color accent, bool simple)
        {
            double k = simple ? 1.35 : 1;
            return new List<Face>
            {
                new Face { P = new[] { T, TR, I }, C0 = W(0.66 * k), C1 = W(0.40 * k), G0 = T, G1 = I },              // top face (catches the light)
                new Face { P = new[] { L1, T, I }, C0 = W(0.40 * k), C1 = W(0.30 * k), G0 = L1, G1 = I },             // upper bevel
                new Face { P = new[] { L1, I, L2 }, C0 = W(0.26 * k), C1 = W(0.20 * k), G0 = L1, G1 = L2 },           // spine
                new Face { P = new[] { L2, I, B }, C0 = W(0.16 * k), C1 = W(0.12 * k), G0 = L2, G1 = B },             // lower bevel
                new Face { P = new[] { I, BR, B }, C0 = W(0.10 * k), C1 = Theme.WithA(accent, 0.9), G0 = new Point(58, 63), G1 = new Point(69, 80) }, // lower face: cold reflection
            };
        }

        static Point[] Outline { get { return new[] { L1, T, TR, I, BR, B, L2 }; } }

        static PathGeometry Poly(Point[] pts)
        {
            var f = new PathFigure { StartPoint = pts[0], IsClosed = true, IsFilled = true };
            for (int i = 1; i < pts.Length; i++) f.Segments.Add(new LineSegment(pts[i], true));
            var g = new PathGeometry();
            g.Figures.Add(f);
            return g;
        }

        static Brush FaceBrush(Face f)
        {
            if (f.C0 == f.C1) return new SolidColorBrush(f.C0);
            return new LinearGradientBrush(f.C0, f.C1, new Point(f.G0.X / 100, f.G0.Y / 100), new Point(f.G1.X / 100, f.G1.Y / 100))
            { MappingMode = BrushMappingMode.Absolute, StartPoint = f.G0, EndPoint = f.G1 };
        }

        static Pen P(Color c, double w) { return new Pen(new SolidColorBrush(c), w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat }; }

        const double PlateScale = 0.76, PlateScaleSmall = 0.86;

        static DrawingGroup SymbolGroup(Color accent, bool simple)
        {
            var g = new DrawingGroup();
            foreach (var f in Faces(accent, simple)) g.Children.Add(new GeometryDrawing(FaceBrush(f), null, Poly(f.P)));
            if (!simple)
            {
                var facet = P(W(0.20), 0.7);
                foreach (var to in new[] { L1, T, L2, B })
                    g.Children.Add(new GeometryDrawing(null, facet, new LineGeometry(I, to)));
            }
            // fine light edge around the glass
            g.Children.Add(new GeometryDrawing(null, P(W(simple ? 0.5 : 0.34), simple ? 1.6 : 1.0), Poly(Outline)));
            // the lit top edge and the cold lower edge
            g.Children.Add(new GeometryDrawing(null, P(W(0.85), simple ? 1.8 : 1.2), new LineGeometry(T, TR)));
            g.Children.Add(new GeometryDrawing(null, P(Theme.WithA(accent, 0.25), simple ? 3.5 : 4), new LineGeometry(B, BR)));
            g.Children.Add(new GeometryDrawing(null, P(accent, simple ? 2.4 : 1.8), new LineGeometry(B, BR)));
            return g;
        }

        static DrawingGroup PlateGroup(bool simple)
        {
            var g = new DrawingGroup();
            double inset = simple ? 2 : 5, r = simple ? 20 : 22;
            var rect = new RectangleGeometry(new Rect(inset, inset, 100 - inset * 2, 100 - inset * 2), r, r);
            var fill = new LinearGradientBrush(Color.FromRgb(0x1E, 0x24, 0x2B), Tokens.BgBase, 90);
            var edge = new LinearGradientBrush(Color.FromRgb(0x4A, 0x55, 0x60), Tokens.BorderDefault, 90);
            g.Children.Add(new GeometryDrawing(fill, new Pen(edge, simple ? 2.2 : 1.4), rect));
            return g;
        }

        static Drawing Compose(Color accent, bool plate, bool simple)
        {
            var root = new DrawingGroup();
            // keep the full 100 x 100 box so every size has the same framing
            root.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
            if (plate) root.Children.Add(PlateGroup(simple));
            var sym = SymbolGroup(accent, simple);
            double s = plate ? (simple ? PlateScaleSmall : PlateScale) : 1.0;
            // centre the C (its box is x 22..80, y 14..86)
            double cx = 51, cy = 50;
            sym.Transform = new MatrixTransform(s, 0, 0, s, 50 - cx * s, 50 - cy * s);
            root.Children.Add(sym);
            root.Freeze();
            return root;
        }

        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        public static Image Symbol(double size, Color accent, bool plate = false)
        {
            string key = Theme.Hex(accent) + plate + (size < 26);
            ImageSource src;
            if (!cache.TryGetValue(key, out src))
            {
                src = new DrawingImage(Compose(accent, plate, size < 26));
                src.Freeze();
                cache[key] = src;
            }
            var img = new Image { Source = src, Width = size, Height = size, SnapsToDevicePixels = true };
            RenderOptions.SetEdgeMode(img, EdgeMode.Unspecified);
            return img;
        }

        // Export: CrystalUI.exe --export-brand <folder>
        public static void Export(string dir)
        {
            Directory.CreateDirectory(dir);
            var accent = Tokens.AccentIce;
            File.WriteAllBytes(Path.Combine(dir, "crystalui-icon-1024.png"), Png(Render(Compose(accent, true, false), 1024)));
            File.WriteAllBytes(Path.Combine(dir, "crystalui-symbol-1024.png"), Png(Render(Compose(accent, false, false), 1024)));
            foreach (var v in new[] { new { n = "amber", c = Tokens.AccentAmber }, new { n = "mint", c = Tokens.AccentMint } })
                File.WriteAllBytes(Path.Combine(dir, "crystalui-symbol-" + v.n + "-256.png"), Png(Render(Compose(v.c, false, false), 256)));
            File.WriteAllText(Path.Combine(dir, "crystalui-symbol.svg"), Svg(accent, false), Encoding.UTF8);
            File.WriteAllText(Path.Combine(dir, "crystalui-icon.svg"), Svg(accent, true), Encoding.UTF8);
            File.WriteAllBytes(Path.Combine(dir, "crystalui.ico"), Ico(accent, new[] { 16, 24, 32, 48, 64, 128, 256 }));
            File.WriteAllBytes(Path.Combine(dir, "preview-sizes.png"), Png(PreviewSheet(accent)));
        }

        static BitmapSource Render(Drawing d, int px)
        {
            var dv = new DrawingVisual();
            RenderOptions.SetEdgeMode(dv, EdgeMode.Unspecified);
            using (var dc = dv.RenderOpen())
                dc.DrawDrawing(new DrawingGroup { Children = { d }, Transform = new ScaleTransform(px / 100.0, px / 100.0) });
            var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            return rtb;
        }

        static byte[] Png(BitmapSource bmp)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
        }

        static byte[] Ico(Color accent, int[] sizes)
        {
            var images = new List<byte[]>();
            foreach (int s in sizes)
            {
                var bmp = Render(Compose(accent, true, s <= 24), s);
                images.Add(s >= 256 ? Png(bmp) : Dib(bmp, s));
            }
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    int s = sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(images[i].Length); w.Write(offset);
                    offset += images[i].Length;
                }
                foreach (var img in images) w.Write(img);
                return ms.ToArray();
            }
        }

        static byte[] Dib(BitmapSource bmp, int s)
        {
            var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            var px = new byte[s * s * 4];
            conv.CopyPixels(px, s * 4, 0);
            int maskStride = ((s + 31) / 32) * 4;
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
                w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = s - 1; y >= 0; y--) w.Write(px, y * s * 4, s * 4); // bottom-up
                w.Write(new byte[maskStride * s]); // AND mask: alpha does the work
                return ms.ToArray();
            }
        }

        static BitmapSource PreviewSheet(Color accent)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 128 };
            const int W = 560, H = 360;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(Tokens.BgBase), null, new Rect(0, 0, W, H / 2));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF2, 0xF3, 0xF5)), null, new Rect(0, H / 2, W, H / 2));
                for (int row = 0; row < 2; row++)
                {
                    double x = 20;
                    foreach (int s in sizes)
                    {
                        var bmp = Render(Compose(accent, true, s <= 24), s);
                        dc.DrawImage(bmp, new Rect(x, row * H / 2 + (H / 2 - s) / 2.0, s, s));
                        x += s + 22;
                    }
                }
            }
            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            return rtb;
        }

        // SVG (same geometry)
        static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        static string Pts(Point[] p) { var sb = new StringBuilder(); foreach (var q in p) sb.Append(F(q.X)).Append(',').Append(F(q.Y)).Append(' '); return sb.ToString().Trim(); }
        static string Rgba(Color c) { return "#" + Theme.Hex(c).Substring(1) + "\" stop-opacity=\"" + F(c.A / 255.0); }

        static string Svg(Color accent, bool plate)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\" width=\"1024\" height=\"1024\">");
            sb.AppendLine("  <title>CrystalUI</title>");
            sb.AppendLine("  <defs>");
            var faces = Faces(accent, false);
            for (int i = 0; i < faces.Count; i++)
            {
                var f = faces[i];
                sb.AppendFormat("    <linearGradient id=\"f{0}\" gradientUnits=\"userSpaceOnUse\" x1=\"{1}\" y1=\"{2}\" x2=\"{3}\" y2=\"{4}\"><stop offset=\"0\" stop-color=\"{5}\"/><stop offset=\"1\" stop-color=\"{6}\"/></linearGradient>\n",
                    i, F(f.G0.X), F(f.G0.Y), F(f.G1.X), F(f.G1.Y), Rgba(f.C0), Rgba(f.C1));
            }
            if (plate)
            {
                sb.AppendLine("    <linearGradient id=\"plate\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#1E242B\"/><stop offset=\"1\" stop-color=\"#0B0D10\"/></linearGradient>");
                sb.AppendLine("    <linearGradient id=\"plateEdge\" x1=\"0\" y1=\"0\" x2=\"0\" y2=\"1\"><stop offset=\"0\" stop-color=\"#4A5560\"/><stop offset=\"1\" stop-color=\"#2A3138\"/></linearGradient>");
            }
            sb.AppendLine("  </defs>");
            if (plate) sb.AppendLine("  <rect x=\"5\" y=\"5\" width=\"90\" height=\"90\" rx=\"22\" fill=\"url(#plate)\" stroke=\"url(#plateEdge)\" stroke-width=\"1.4\"/>");
            double s = plate ? PlateScale : 1.0;
            sb.AppendFormat("  <g transform=\"matrix({0} 0 0 {0} {1} {2})\" stroke-linejoin=\"round\" stroke-linecap=\"butt\">\n", F(s), F(50 - 51 * s), F(50 - 50 * s));
            for (int i = 0; i < faces.Count; i++) sb.AppendFormat("    <polygon points=\"{0}\" fill=\"url(#f{1})\"/>\n", Pts(faces[i].P), i);
            foreach (var to in new[] { L1, T, L2, B })
                sb.AppendFormat("    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"#FFFFFF\" stroke-opacity=\"0.2\" stroke-width=\"0.7\"/>\n", F(I.X), F(I.Y), F(to.X), F(to.Y));
            sb.AppendFormat("    <polygon points=\"{0}\" fill=\"none\" stroke=\"#FFFFFF\" stroke-opacity=\"0.34\" stroke-width=\"1\"/>\n", Pts(Outline));
            sb.AppendFormat("    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"#FFFFFF\" stroke-opacity=\"0.85\" stroke-width=\"1.2\"/>\n", F(T.X), F(T.Y), F(TR.X), F(TR.Y));
            string hex = Theme.Hex(accent);
            sb.AppendFormat("    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" stroke-opacity=\"0.25\" stroke-width=\"4\"/>\n", F(B.X), F(B.Y), F(BR.X), F(BR.Y), hex);
            sb.AppendFormat("    <line x1=\"{0}\" y1=\"{1}\" x2=\"{2}\" y2=\"{3}\" stroke=\"{4}\" stroke-width=\"1.8\"/>\n", F(B.X), F(B.Y), F(BR.X), F(BR.Y), hex);
            sb.AppendLine("  </g>");
            sb.AppendLine("</svg>");
            return sb.ToString();
        }
    }
}
