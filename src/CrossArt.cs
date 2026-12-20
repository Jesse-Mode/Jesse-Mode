using System;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace JesseMode
{
    // The picture of the crosshair, used on screen, in the app and by the tests
    static class CrossArt
    {
        static SD.Color Col(string s, double alpha) { var c = SD.ColorTranslator.FromHtml(s); return SD.Color.FromArgb((int)(alpha * 255), c.R, c.G, c.B); }
        // Even size, so the middle of the picture is exactly the middle of the screen
        public static SD.Bitmap Draw(CrossSet c)
        {
            int reach = (int)Math.Ceiling(Math.Max(c.Gap + c.Length, Math.Max(c.Dot, c.Length + c.Thick))) + c.Outline + 3;
            for (int i = 1; i <= 4; i++) { var a = c.Arm(i, false); if (a != null) reach = Math.Max(reach, (int)Math.Ceiling(Math.Max(a.Gap + a.Length, a.Thick)) + c.Outline + 3); }
            int n = reach * 2; var b = new SD.Bitmap(n, n, PixelFormat.Format32bppPArgb);
            using (var g = SD.Graphics.FromImage(b)) { if (c.Outline > 0) Paint(g, c, reach, c.Outline, Col("#000000", c.Opacity / 100)); Paint(g, c, reach, 0, Col(c.Color, c.Opacity / 100)); }
            double turn = c.Turn % 360; if (turn == 0) return b;
            // Turned: the finished mark is drawn turned onto a bigger picture, smoothly, around the same middle
            int big = (int)Math.Ceiling(n * 1.4143 / 2) * 2; var r = new SD.Bitmap(big, big, PixelFormat.Format32bppPArgb);
            using (var g = SD.Graphics.FromImage(r)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.SmoothingMode = SmoothingMode.AntiAlias; g.TranslateTransform(big / 2f, big / 2f); g.RotateTransform((float)turn); g.DrawImage(b, -n / 2f, -n / 2f, n, n); }
            b.Dispose(); return r;
        }
        static void Smooth(SD.Graphics g, bool on)
        {
            g.SmoothingMode = on ? SmoothingMode.AntiAlias : SmoothingMode.None; g.CompositingMode = on ? CompositingMode.SourceOver : CompositingMode.SourceCopy; g.PixelOffsetMode = on ? PixelOffsetMode.Half : PixelOffsetMode.Default;
        }
        static void Paint(SD.Graphics g, CrossSet c, int m, int o, SD.Color col)
        {
            Smooth(g, false); int t = (int)c.Thick, len = (int)c.Length, gap = (int)c.Gap, d = (int)c.Dot, a = m - t / 2;
            using (var br = new SD.SolidBrush(col))
            {
                Action<int, int, int, int> box = delegate(int x, int y, int w, int h) { if (w > 0 && h > 0) g.FillRectangle(br, x - o, y - o, w + 2 * o, h + 2 * o); };
                if (c.Style == "cross" || c.Style == "t")
                {
                    // each line by its own sizes: 1 up, 2 down, 3 right, 4 left (the T shape has no top line)
                    for (int side = c.Style == "cross" ? 1 : 2; side <= 4; side++)
                    {
                        var arm = c.Arm(side, false); if (arm != null && arm.Off) continue;
                        int l = arm == null ? len : (int)arm.Length, w = arm == null ? t : (int)arm.Thick, g0 = arm == null ? gap : (int)arm.Gap, q = m - w / 2;
                        if (l <= 0) continue;
                        if (side == 1) box(q, m - g0 - l, w, l); else if (side == 2) box(q, m + g0, w, l); else if (side == 3) box(m + g0, q, l, w); else box(m - g0 - l, q, l, w);
                    }
                }
                else if (c.Style == "x" || c.Style == "circle")
                {
                    Smooth(g, true);
                    using (var p = new SD.Pen(col, t + 2 * o))
                    {
                        if (c.Style == "circle") { float r = Math.Max(1, len + t / 2f); g.DrawEllipse(p, m - r, m - r, 2 * r, 2 * r); }
                        else if (len > 0) { float u = gap * 0.7071f - o * 0.7f, v = (gap + len) * 0.7071f + o * 0.7f; foreach (int sx in new[] { -1, 1 }) foreach (int sy in new[] { -1, 1 }) g.DrawLine(p, m + sx * u, m + sy * u, m + sx * v, m + sy * v); }
                    }
                    Smooth(g, false);
                }
                if (c.DotOn || c.Style == "dot")
                {
                    if (d < 5) box(m - d / 2, m - d / 2, d, d);
                    else { Smooth(g, true); g.FillEllipse(br, m - d / 2f - o, m - d / 2f - o, d + 2 * o, d + 2 * o); }
                }
            }
        }
        public static BitmapSource Wpf(SD.Bitmap b)
        {
            var d = b.LockBits(new SD.Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try { var s = BitmapSource.Create(b.Width, b.Height, 96, 96, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * b.Height, d.Stride); s.Freeze(); return s; } finally { b.UnlockBits(d); }
        }
    }
}
