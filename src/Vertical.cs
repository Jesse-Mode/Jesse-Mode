using System;
using System.IO;
using System.Text.RegularExpressions;

namespace JesseMode
{
    // A ready-to-post 9:16 clip from a moment: the whole game in the middle, over a blurred copy of itself
    static partial class Vertical
    {
        public const int W = 1080, H = 1920, MinSec = 3, MaxSec = 180, MarkBottom = 120;

        // The part shown when the window opens: the last 30 s (a moment already ends 5 s after the exciting point, so the end is the end of the file)
        public static void Range(double len, bool moment, out double a, out double b)
        {
            b = Math.Max(0, len); a = Math.Max(0, b - 30);
        }

        public static bool IsMoment(string path) { return Path.GetFileName(path).StartsWith("Moment "); }

        static readonly Regex vert = new Regex(@" 9x16( \(\d+\))?$");
        public static bool IsVertical(string path) { return vert.IsMatch(Path.GetFileNameWithoutExtension(path)); }

        // The new file beside the source: "name 9x16.mp4", then "name 9x16 (2).mp4" and on
        public static string OutName(string src)
        {
            string dir = Path.GetDirectoryName(src), name = Path.GetFileNameWithoutExtension(src);
            string p = Path.Combine(dir, name + " 9x16.mp4");
            for (int n = 2; File.Exists(p); n++) p = Path.Combine(dir, name + " 9x16 (" + n + ").mp4");
            return p;
        }

        public static int Bitrate(double fps) { return fps > 30.5 ? 14000000 : 10000000; }
        // Phone apps show at most 60 frames a second: a faster game (120, 144) is cut to 60, so the bits go to frames people see
        public static int OutFps(double fps) { return fps > 60.5 ? 60 : Math.Max(1, (int)Math.Round(fps)); }
        // Keep a frame at rel (100 ns) when it opens a new 1/fps slot; slot is the last kept one (start at -1).
        // A 1% lean keeps a frame whose time was rounded down a hair from landing in the slot before.
        public static bool Due(long rel, int fps, ref long slot) { long s = (rel * fps + 100000) / 10000000; if (s <= slot) return false; slot = s; return true; }

        static int Even(double x) { return (int)Math.Round(x / 2) * 2; }
        static int Down(int x) { return x & ~1; }

        // Where the game goes: as big as fits, nothing cut, centred
        public static RectI Fit(int sw, int sh)
        {
            double s = Math.Min((double)W / sw, (double)H / sh);
            int w = Math.Min(W, Even(sw * s)), h = Math.Min(H, Even(sh * s));
            int l = Down((W - w) / 2), t = Down((H - h) / 2);
            return new RectI { L = l, T = t, R = l + w, B = t + h };
        }

        // The middle part of a tw x th picture that fills 9:16 (cut, no bars)
        public static RectI Cover(int tw, int th)
        {
            if ((double)tw / th > (double)W / H) { int w = Math.Max(1, (int)Math.Round(th * (double)W / H)), l = (tw - w) / 2; return new RectI { L = l, T = 0, R = l + w, B = th }; }
            int h = Math.Max(1, (int)Math.Round(tw * (double)H / W)), t = (th - h) / 2; return new RectI { L = 0, T = t, R = tw, B = t + h };
        }

        // The part of a sw x sh picture that fills 9:16 when the sides are cut (the "zoom" clip): pos 0 = the left edge, 0.5 = the middle, 1 = the right edge.
        // A picture taller than 9:16 is cut at the top and bottom, in the middle.
        public static RectI Crop(int sw, int sh, double pos)
        {
            var c = Cover(sw, sh); if (c.T != 0 || c.B != sh) return c;
            pos = Math.Max(0, Math.Min(1, double.IsNaN(pos) ? 0.5 : pos)); int w = c.R - c.L, l = (int)Math.Round((sw - w) * pos);
            return new RectI { L = l, T = 0, R = l + w, B = sh };
        }

        // The watermark: centred, its bottom edge 120 px above the frame's bottom
        public static RectI Mark(int mw, int mh)
        {
            int l = (W - mw) / 2, b = H - MarkBottom; return new RectI { L = l, T = b - mh, R = l + mw, B = b };
        }
    }
}
