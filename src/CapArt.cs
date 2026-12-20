using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JesseMode
{
    // The last minute of excitement, as a line that moves
    class HeatView : FrameworkElement
    {
        static Brush Solid(string s) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s)); b.Freeze(); return b; }
        static readonly Brush Under = Fade(), Faint = Solid(Pal.Dark ? "#2F3035" : "#EDEDF1"); static readonly Pen Top = Line(new Pen(Solid("#E80028"), 2.5)), Goal = Line(new Pen(Solid("#7A7A82"), 1) { DashStyle = new DashStyle(new double[] { 4, 4 }, 0) });
        static Pen Line(Pen p) { p.Freeze(); return p; }
        static Brush Fade() { var b = new LinearGradientBrush(Color.FromArgb(150, 232, 0, 40), Color.FromArgb(8, 232, 0, 40), 90); b.Freeze(); return b; }
        readonly double[] v = new double[150]; int at; bool flat = true;
        public void Push(double x) { v[at] = x; at = (at + 1) % v.Length; bool f = v.All(q => q == 0); if (f && flat) return; flat = f; InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 10 || h < 10) return; for (int i = 1; i < 6; i++) dc.DrawRectangle(Faint, null, new Rect(w * i / 6, 0, 1, h));
            double goal = h * 0.16; dc.DrawLine(Goal, new Point(0, goal), new Point(w, goal));
            Func<int, Point> p = delegate(int i) { return new Point(w * i / (v.Length - 1), h - 2 - (h - 2 - goal) * v[(at + i) % v.Length]); };
            var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new Point(0, h), true, true); for (int i = 0; i < v.Length; i++) c.LineTo(p(i), false, false); c.LineTo(new Point(w, h), false, false); }
            var l = new StreamGeometry(); using (var c = l.Open()) { c.BeginFigure(p(0), false, false); for (int i = 1; i < v.Length; i++) c.LineTo(p(i), true, true); }
            g.Freeze(); l.Freeze(); if (!flat) { dc.DrawGeometry(Under, null, g); dc.DrawGeometry(null, Top, l); }
        }
    }

    // The corners of a camera picture around the timer. Red while recording.
    class Finder : FrameworkElement
    {
        bool hot; public bool Hot { set { if (hot == value) return; hot = value; InvalidateVisual(); } }
        static Pen Make(string c, double t) { var p = new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)), t) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square }; p.Freeze(); return p; }
        static readonly Pen Idle = Make("#6B6B73", 2.5), Live = Make("#E80028", 3), Thin = Make(Pal.Dark ? "#2F3035" : "#E3E3E8", 1);
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 80 || h < 60) return;
            for (int i = 1; i < 3; i++) { dc.DrawLine(Thin, new Point(w * i / 3, 14), new Point(w * i / 3, h - 14)); dc.DrawLine(Thin, new Point(14, h * i / 3), new Point(w - 14, h * i / 3)); }
            foreach (int sx in new[] { 0, 1 }) foreach (int sy in new[] { 0, 1 })
                { double x = sx == 0 ? 3 : w - 3, y = sy == 0 ? 3 : h - 3, dx = sx == 0 ? 34 : -34, dy = sy == 0 ? 34 : -34; var p = hot ? Live : Idle; dc.DrawLine(p, new Point(x, y), new Point(x + dx, y)); dc.DrawLine(p, new Point(x, y), new Point(x, y + dy)); }
        }
    }

    // A small shooting range behind the crosshair preview. The middle target's head sits exactly under the crosshair.
    class RangeView : FrameworkElement
    {
        // sky top, sky low, hills, wall, wall shade, ground far, ground near, figure dark, figure lit, crate, crate shade
        static readonly string[] Day = { "#5B8FC4", "#C4DCEB", "#9FB3BE", "#C9B89B", "#A8977A", "#C4B08C", "#96825F", "#2C3339", "#56616C", "#9C7B52", "#6F5536" };
        static Color C(string s) { return (Color)ColorConverter.ConvertFromString(s); }
        static SolidColorBrush Br(Color c, byte a) { return new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B)); }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight; if (w < 20 || h < 20) return; var s = Day; double u = Math.Min(w, h), hz = h * 0.56;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
            // a clear sky, nothing in it to pull the eye away from the crosshair
            dc.DrawRectangle(new LinearGradientBrush(C(s[0]), C(s[1]), 90), null, new Rect(0, 0, w, hz));
            // far hills
            var hills = new StreamGeometry(); using (var g = hills.Open()) { g.BeginFigure(new Point(0, hz), true, true); for (int i = 0; i <= 24; i++) { double x = w * i / 24.0; g.LineTo(new Point(x, hz - h * (0.075 + 0.035 * Math.Sin(i * 0.9) + 0.02 * Math.Sin(i * 2.3 + 1))), true, true); } g.LineTo(new Point(w, hz), true, false); }
            hills.Freeze(); dc.DrawGeometry(new SolidColorBrush(C(s[2])), null, hills);
            // the back wall of the range, in blocks
            double wt = hz - h * 0.06; dc.DrawRectangle(new SolidColorBrush(C(s[3])), null, new Rect(0, wt, w, hz - wt)); dc.DrawRectangle(new SolidColorBrush(C(s[4])), null, new Rect(0, wt, w, h * 0.008));
            var joint = new Pen(new SolidColorBrush(C(s[4])), 1); for (double x = w * 0.04; x < w; x += w * 0.085) dc.DrawLine(joint, new Point(x, wt), new Point(x, hz)); dc.DrawLine(joint, new Point(0, (wt + hz) / 2), new Point(w, (wt + hz) / 2));
            // ground with lines toward the far wall
            dc.DrawRectangle(new LinearGradientBrush(C(s[5]), C(s[6]), 90), null, new Rect(0, hz, w, h - hz));
            var k0 = C(s[7]); var line = new Pen(Br(k0, 40), 1.2);
            for (int i = -6; i <= 6; i++) dc.DrawLine(line, new Point(w / 2 + i * w * 0.05, hz), new Point(w / 2 + i * w * 0.32, h));
            foreach (double k in new[] { 0.08, 0.22, 0.45, 0.78 }) dc.DrawLine(line, new Point(0, hz + (h - hz) * k), new Point(w, hz + (h - hz) * k));
            // crates for cover
            Crate(dc, s, w * 0.03, hz + (h - hz) * 0.86, u * 0.15); Crate(dc, s, w * 0.83, hz + (h - hz) * 0.5, u * 0.1);
            // targets: two to the sides, and the one whose head is under the crosshair
            Target(dc, s, w * 0.2, hz + (h - hz) * 0.3, u * 0.25); Target(dc, s, w * 0.69, hz + (h - hz) * 0.14, u * 0.19);
            double t = u * 0.5; Target(dc, s, w / 2, h / 2 + t * 0.88, t);
            dc.Pop();
        }
        static void Crate(DrawingContext dc, string[] s, double x, double foot, double z)
        {
            var r = new Rect(x, foot - z, z, z); var shade = new Pen(new SolidColorBrush(C(s[10])), Math.Max(1, z * 0.05));
            dc.DrawEllipse(Br(C(s[7]), 50), null, new Point(x + z / 2, foot), z * 0.62, z * 0.08);
            dc.DrawRectangle(new SolidColorBrush(C(s[9])), shade, r); dc.DrawLine(shade, r.TopLeft, r.BottomRight); dc.DrawLine(shade, new Point(r.Left, r.Top + z * 0.5), new Point(r.Right, r.Top + z * 0.5));
        }
        // A person-shaped target standing at foot, t tall, lit from the left
        static void Target(DrawingContext dc, string[] s, double x, double foot, double t)
        {
            double r = t * 0.075, hy = foot - t * 0.88, y1 = hy + r * 1.55;
            var fill = new LinearGradientBrush(C(s[8]), C(s[7]), 0); fill.Freeze();
            dc.DrawEllipse(Br(C(s[7]), 60), null, new Point(x, foot), t * 0.2, t * 0.035);
            var b = new StreamGeometry();
            using (var g = b.Open())
            {
                Point[] half = { new Point(0.07, y1), new Point(0.16, y1 + t * 0.035), new Point(0.19, y1 + t * 0.1), new Point(0.16, hy + t * 0.5), new Point(0.1, hy + t * 0.52), new Point(0.1, foot), new Point(0.025, foot), new Point(0.025, hy + t * 0.6) };
                g.BeginFigure(new Point(x - t * 0.035, hy + r * 0.8), true, true); g.LineTo(new Point(x - t * 0.035, y1), true, false);
                for (int i = 0; i < half.Length; i++) g.LineTo(new Point(x - t * half[i].X, half[i].Y), true, false);
                for (int i = half.Length - 1; i >= 0; i--) g.LineTo(new Point(x + t * half[i].X, half[i].Y), true, false);
                g.LineTo(new Point(x + t * 0.035, y1), true, false); g.LineTo(new Point(x + t * 0.035, hy + r * 0.8), true, false);
            }
            b.Freeze(); dc.DrawGeometry(fill, null, b); dc.DrawEllipse(fill, null, new Point(x, hy), r, r * 1.08);
        }
    }

    // The picture Windows shows for a file in its folder
    static class Thumb
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFactory { [PreserveSig] int GetImage(Dim size, int flags, out IntPtr bmp); }
        [StructLayout(LayoutKind.Sequential)] struct Dim { public int X, Y; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IFactory f);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        public static BitmapSource Get(string path)
        {
            IFactory f = null; IntPtr h = IntPtr.Zero;
            try
            {
                var iid = typeof(IFactory).GUID; if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f) < 0) return null;
                if (f.GetImage(new Dim { X = 320, Y = 320 }, 8, out h) < 0) return null; // 8: a real picture, never a file icon
                var b = Imaging.CreateBitmapSourceFromHBitmap(h, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b;
            }
            catch (Exception) { return null; }
            finally { if (h != IntPtr.Zero) DeleteObject(h); if (f != null) Marshal.ReleaseComObject(f); }
        }
    }
}
