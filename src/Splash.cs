using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace JesseMode
{
    // The white J appears, moves to the left, and the name comes out from under it to the right
    class Intro : FrameworkElement
    {
        public static readonly DependencyProperty TimeProperty = DependencyProperty.Register("Time", typeof(double), typeof(Intro), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        public const double End = 1.75; // seconds until everything is in place
        const double JHeight = 170, Gap = 30, LineGap = 20, TextHeight = (JHeight - LineGap) / 2;
        static readonly Brush Ink = Frozen(Color.FromRgb(242, 245, 242));
        readonly Geometry j, words; readonly double jw, total;

        public Intro()
        {
            var g = Geometry.Parse(Stage.J);
            j = Fit(g, JHeight, 0); jw = j.Bounds.Width;
            var w = new GeometryGroup(); w.Children.Add(Fit(Letters("JESSE"), TextHeight, 0)); w.Children.Add(Fit(Letters("MODE"), TextHeight, TextHeight + LineGap)); w.Freeze(); words = w;
            total = jw + Gap + words.Bounds.Width;
        }
        static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Geometry Letters(string s) { return new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal), 100, Brushes.White, 1.0).BuildGeometry(new Point()); }
        // Scaled to a height, with its top left corner at (0, top)
        static Geometry Fit(Geometry g, double height, double top)
        {
            var b = g.Bounds; double s = height / b.Height; var m = new Matrix(); m.Translate(-b.X, -b.Y); m.Scale(s, s); m.Translate(0, top);
            var r = Geometry.Combine(g, Geometry.Empty, GeometryCombineMode.Union, new MatrixTransform(m)); r.Freeze(); return r;
        }
        // Progress from 0 to 1 between two moments, fast first and then slowing down
        double Part(double from, double to) { double x = Math.Max(0, Math.Min(1, ((double)GetValue(TimeProperty) - from) / (to - from))); return 1 - Math.Pow(1 - x, 4); }

        static void Paint(DrawingContext dc, Geometry g, double x, double y)
        {
            dc.PushTransform(new TranslateTransform(x, y));
            // a soft dark edge keeps white letters readable on a white screen
            for (int i = 1; i <= 4; i++) { var p = new Pen(Frozen(Color.FromArgb(20, 0, 0, 0)), i * 5) { LineJoin = PenLineJoin.Round }; p.Freeze(); dc.DrawGeometry(null, p, g); }
            dc.DrawGeometry(Ink, null, g); dc.Pop();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = RenderSize.Width, h = RenderSize.Height, y = (h - JHeight) / 2, show = Part(0, 0.5), go = Part(0.75, End);
            double left = (w - total) / 2, jx = (w - jw) / 2 * (1 - go) + left * go;
            if (go > 0)
            {
                // the words are only visible to the right of the slanted edge of the J, so they seem to slide out from under it
                double slant = 81.0 / 385, edge = jx + jw, textX = jx + jw + Gap - (1 - go) * (words.Bounds.Width + Gap);
                var cut = new StreamGeometry(); using (var c = cut.Open()) { c.BeginFigure(new Point(edge + y * slant, 0), true, true); c.PolyLineTo(new[] { new Point(w, 0), new Point(w, h), new Point(edge - (h - y) * slant, h) }, false, false); }
                cut.Freeze(); dc.PushClip(cut); Paint(dc, words, textX, y); dc.Pop();
            }
            dc.PushOpacity(Math.Min(1, show * 1.2)); double s = 0.55 + 0.45 * show; dc.PushTransform(new ScaleTransform(s, s, jx + jw / 2, h / 2)); Paint(dc, j, jx, y); dc.Pop(); dc.Pop();
        }
    }

    // Runs on its own thread: building the main window must not freeze the movement
    public class Splash
    {
        Window w; readonly ManualResetEvent done = new ManualResetEvent(false);

        public static ImageSource Img(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                var f = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); f.Freeze(); return f;
            }
        }

        // The start sound (assets\startup.wav). The bytes stay pinned: Windows plays from this memory, also after the window has gone
        static GCHandle startSound;
        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr data, IntPtr mod, uint flags);
        // The file begins with about 75 ms of near silence, so the sound seemed to come late: this much of the start is left out when it plays
        const int SoundLeadMs = 50;
        static byte[] TrimStart(byte[] w, int ms)
        {
            // only the plain layout (44-byte header, 16-bit PCM, "data" right after "fmt "); anything else plays as it is
            if (w.Length < 48 || w[36] != 'd' || w[37] != 'a' || w[38] != 't' || w[39] != 'a' || BitConverter.ToUInt16(w, 20) != 1 || BitConverter.ToUInt16(w, 34) != 16) return w;
            int frame = BitConverter.ToUInt16(w, 32), skip = (int)(BitConverter.ToUInt32(w, 24) * (long)ms / 1000) * frame, data = w.Length - 44;
            if (frame <= 0 || skip <= 0 || skip >= data) return w;
            var r = new byte[w.Length - skip];
            Buffer.BlockCopy(w, 0, r, 0, 44); Buffer.BlockCopy(w, 44 + skip, r, 44, data - skip);
            BitConverter.GetBytes((uint)(r.Length - 8)).CopyTo(r, 4); BitConverter.GetBytes((uint)(data - skip)).CopyTo(r, 40); // the new sizes
            return r;
        }
        static void PlayStart()
        {
            try
            {
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("startup.wav")) { var m = new MemoryStream(); s.CopyTo(m); startSound = GCHandle.Alloc(TrimStart(m.ToArray(), SoundLeadMs), GCHandleType.Pinned); }
                PlaySound(startSound.AddrOfPinnedObject(), IntPtr.Zero, 0x0004 | 0x0001 | 0x0002); // memory, async, no default sound
            }
            catch (Exception e) { Program.Log(e); } // no sound is no reason to stop
        }

        public static Splash Start()
        {
            var s = new Splash(); var t = new Thread(s.Run) { IsBackground = true, Name = "jm-splash" }; t.SetApartmentState(ApartmentState.STA); t.Start(); return s;
        }
        void Run()
        {
            try
            {
                PlayStart(); // before the window is built: the sound needs a moment to begin
                var intro = new Intro();
                w = new Window
                {
                    Title = "Jesse Mode", Width = 720, Height = 320, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, AllowsTransparency = true, Background = Brushes.Transparent,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false, Topmost = true, IsHitTestVisible = false, Content = intro
                };
                w.ContentRendered += delegate
                {
                    bool move = SystemParameters.ClientAreaAnimation; if (!move) intro.SetValue(Intro.TimeProperty, Intro.End);
                    var a = new DoubleAnimation(move ? 0 : Intro.End, Intro.End, TimeSpan.FromSeconds(Intro.End));
                    a.Completed += delegate { var hold = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; hold.Tick += delegate { hold.Stop(); done.Set(); }; hold.Start(); };
                    intro.BeginAnimation(Intro.TimeProperty, a);
                };
                w.Closed += delegate { w.Dispatcher.InvokeShutdown(); };
                w.Show(); Dispatcher.Run();
            }
            catch (Exception e) { Program.Log(e); } // the program must start even if the animation cannot
            finally { done.Set(); }
        }

        // Calls back on the given thread when the animation is over, then fades out
        public void Finish(Dispatcher d, Action then)
        {
            ThreadPool.RegisterWaitForSingleObject(done, delegate { d.BeginInvoke(new Action(delegate { then(); Close(250); })); }, null, 8000, true);
        }
        public void Close(int ms)
        {
            var x = w; if (x == null || x.Dispatcher.HasShutdownStarted) return;
            x.Dispatcher.BeginInvoke(new Action(delegate
            {
                var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(ms)); a.Completed += delegate { x.Close(); }; x.BeginAnimation(UIElement.OpacityProperty, a);
            }));
        }
    }
}
