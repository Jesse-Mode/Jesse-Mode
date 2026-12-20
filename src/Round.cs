using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JesseMode
{
    // Pictures for the round buttons: built-in ones are inside the exe, user ones are files
    static class Pics
    {
        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();
        public static ImageSource BuiltIn(string key)
        {
            ImageSource r; if (cache.TryGetValue(key ?? "", out r)) return r;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons/" + (string.IsNullOrEmpty(key) ? "default" : key) + ".png"))
                r = s == null ? BuiltIn("default") : Freeze(BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
            cache[key ?? ""] = r; return r;
        }
        static ImageSource Freeze(BitmapSource b) { b.Freeze(); return b; }

        public static BitmapSource Load(string path, int width)
        {
            using (var fs = File.OpenRead(path))
            {
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = fs; if (width > 0) b.DecodePixelWidth = width; b.EndInit(); b.Freeze(); return b;
            }
        }
        public static ImageSource Of(Sound s)
        {
            if (s.File == null) return BuiltIn(s.Img ?? s.Id);
            if (string.IsNullOrEmpty(s.Img)) return BuiltIn("default");
            ImageSource r; if (cache.TryGetValue(s.Img, out r)) return r;
            try { r = Load(Path.Combine(Settings.ImgDir, Path.GetFileName(s.Img)), 0); } catch (Exception) { return BuiltIn("default"); }
            cache[s.Img] = r; return r;
        }
        // Centre square of any picture, 256 px, saved as PNG. Returns the file name.
        public static string Import(string path)
        {
            var info = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None); int w = info.PixelWidth, h = info.PixelHeight;
            var src = Load(path, w > h ? (int)Math.Max(256, 256.0 * w / h) : 256); // decode small: huge photos stay cheap
            int side = Math.Min(src.PixelWidth, src.PixelHeight); var crop = new CroppedBitmap(src, new Int32Rect((src.PixelWidth - side) / 2, (src.PixelHeight - side) / 2, side, side));
            var fit = new TransformedBitmap(crop, new ScaleTransform(256.0 / side, 256.0 / side));
            Directory.CreateDirectory(Settings.ImgDir); string name = "i" + Guid.NewGuid().ToString("N") + ".png"; var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(fit));
            using (var fs = File.Create(Path.Combine(Settings.ImgDir, name))) enc.Save(fs);
            return name;
        }
    }

    // Round picture with a ring; red ring and glow when active
    public class Disc : FrameworkElement
    {
        ImageSource src; ImageBrush paint; bool on; Color glow = Colors.Transparent;
        public Disc() { FlowDirection = FlowDirection.LeftToRight; } // pictures must not be mirrored in the Arabic layout
        public ImageSource Source { get { return src; } set { src = value; paint = null; InvalidateVisual(); } }
        public bool On { get { return on; } set { if (on != value) { on = value; InvalidateVisual(); } } }
        public Color Glow { get { return glow; } set { if (glow != value) { glow = value; InvalidateVisual(); } } }
        static Pen idle; static Pen Idle { get { if (idle == null) { idle = new Pen(Pal.RingIdle, 1.5); idle.Freeze(); } return idle; } }
        static readonly Pen Hot = P("#E80028", 3);
        static Pen P(string c, double t) { var p = new Pen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)), t); p.Freeze(); return p; }
        protected override void OnRender(DrawingContext dc)
        {
            double r = Math.Min(RenderSize.Width, RenderSize.Height) / 2; if (r < 4) return; var c = new Point(RenderSize.Width / 2, RenderSize.Height / 2);
            Color g = on ? Pal.Accent : glow;
            if (g.A > 0) for (int i = 1; i <= 4; i++) { var p = new Pen(new SolidColorBrush(Color.FromArgb((byte)(34 * g.A / 255), g.R, g.G, g.B)), i * 4); p.Freeze(); dc.DrawEllipse(null, p, c, r, r); }
            if (src != null) { if (paint == null) { paint = new ImageBrush(src) { Stretch = Stretch.UniformToFill }; paint.Freeze(); } dc.DrawEllipse(paint, null, c, r - 1, r - 1); }
            var pen = on ? Hot : Idle; dc.DrawEllipse(null, pen, c, r - pen.Thickness / 2, r - pen.Thickness / 2);
        }
    }

    // Vertical level bar beside a mixer fader
    public class Level : FrameworkElement
    {
        double v; Brush fill = Brushes.White; static Brush Back { get { return Pal.Track; } }
        public Brush Fill { get { return fill; } set { fill = value; InvalidateVisual(); } }
        public void Push(double x) { x = Math.Max(x, v * 0.86); if (x < 0.004) x = 0; if (Math.Abs(x - v) < 0.003 && x != 0 || x == v) return; v = x; InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            double w = RenderSize.Width, h = RenderSize.Height; dc.DrawRoundedRectangle(Back, null, new Rect(0, 0, w, h), w / 2, w / 2);
            double f = h * Math.Min(1, v); if (f > 2) dc.DrawRoundedRectangle(fill, null, new Rect(0, h - f, w, f), w / 2, w / 2);
        }
    }

    // Soft tick when a button is pressed. Goes only to the default speakers, never to the microphone output.
    static class Click
    {
        public static bool Enabled = true; static double vol = -1; static GCHandle pin; static IntPtr wav;
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr data, IntPtr mod, uint flags);
        public static void Volume(double percent)
        {
            if (vol == percent) return; vol = percent; if (pin.IsAllocated) PlaySound(IntPtr.Zero, IntPtr.Zero, 0); // stop before the buffer goes away (not at launch: that would cut the start sound)
            const int sr = 44100, n = sr * 45 / 1000; var m = new MemoryStream(); var w = new BinaryWriter(m);
            w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(sr); w.Write(sr * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n * 2);
            for (int i = 0; i < n; i++)
            {
                double t = i / (double)sr, x = 0.6 * Math.Sin(2 * Math.PI * (1700 * t - 6000 * t * t)) * Math.Exp(-t * 160) + 0.35 * Math.Sin(2 * Math.PI * 3600 * t) * Math.Exp(-t * 420);
                w.Write((short)(32000 * Math.Min(1, i / 30.0) * x * percent / 100 * 0.7));
            }
            if (pin.IsAllocated) pin.Free(); pin = GCHandle.Alloc(m.ToArray(), GCHandleType.Pinned); wav = pin.AddrOfPinnedObject();
        }
        public static void Play() { if (Enabled && wav != IntPtr.Zero) PlaySound(wav, IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); } // memory, async, no default sound
        public static void Hook()
        {
            RoutedEventHandler h = delegate(object o, RoutedEventArgs e) { if (!(o is RepeatButton)) Play(); };
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, h); EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.ClickEvent, h);
        }
    }
}
