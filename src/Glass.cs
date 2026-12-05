using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CrystalUI
{
    // Small topmost windows that never take focus: the volume pop-up, the Alt+Tab switcher.
    internal class GlassWindow : Window
    {
        protected IntPtr Hwnd;

        public GlassWindow(string title)
        {
            Title = title;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            SizeToContent = SizeToContent.WidthAndHeight;
            Background = Brushes.Transparent;
            FontFamily = Theme.Font;
            Foreground = Theme.Text;
            UseLayoutRounding = true;
            Left = -10000;
            Top = -10000;
            SourceInitialized += (s, e) =>
            {
                Hwnd = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(Hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                Native.SetWindowLongPtr(Hwnd, Native.GWL_EXSTYLE, new IntPtr(Native.ExStyle(Hwnd) | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
                Backdrop(Hwnd);
            };
        }

        public static bool Glass { get { return Theme.TransparencyEnabled; } }

        public static void Backdrop(IntPtr hwnd)
        {
            int dark = 1;
            Native.DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            int corner = 2;
            Native.DwmSetWindowAttribute(hwnd, 33, ref corner, 4);
            uint border = 0xFFFFFFFE;
            Native.DwmSetWindowAttributeUInt(hwnd, 34, ref border, 4);
            var t = Tokens.BgSecondary;
            var accent = new Native.ACCENTPOLICY { AccentState = Glass ? 4 : 0, AccentFlags = 2, GradientColor = Glass ? (0x01 << 24) | (t.B << 16) | (t.G << 8) | t.R : 0 };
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

        // The same smoked glass as the Start menu. DWM rounds the window at 8 px.
        public static System.Windows.Controls.Border Surface(UIElement child, Thickness padding)
        {
            double o = Glass ? Math.Max(0.72, Math.Min(0.9, App.Config.Opacity / 100.0 + 0.15)) : 1;
            return new System.Windows.Controls.Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(Tokens.BorderWidth),
                BorderBrush = new LinearGradientBrush(Color.FromRgb(0x4A, 0x55, 0x60), Tokens.BorderDefault, 90),
                Background = new LinearGradientBrush(new GradientStopCollection
                {
                    new GradientStop(Theme.WithA(Color.FromRgb(0x1C, 0x22, 0x29), o), 0),
                    new GradientStop(Theme.WithA(Tokens.BgSecondary, o), 0.4),
                    new GradientStop(Theme.WithA(Tokens.BgBase, o), 1),
                }, 90),
                Padding = padding,
                Child = child,
            };
        }

        protected double Dpi
        {
            get
            {
                var src = PresentationSource.FromVisual(this);
                return src != null && src.CompositionTarget != null ? src.CompositionTarget.TransformToDevice.M11 : 1;
            }
        }
    }
}
