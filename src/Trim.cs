using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // Trimming a reaction: the waveform with two edges to drag, a preview in the headphones, then save
    partial class MainUi
    {
        void TrimDialog(Sound s)
        {
            TrimDialog(s.Name, s.Id, s.Vol, s.TrimA, s.TrimB, delegate { return LoadSound(s); }, delegate(double a, double b) { s.TrimA = a; s.TrimB = b; Tweak(s); cache.Remove(s.Id); eng.StopSound(s.Id); });
        }
        // The same window for any sound: load gives the whole sound, saved gets the new edges (0 = the start / the end)
        void TrimDialog(string name, string sid, double vol, double trimA, double trimB, Func<float[]> load, Action<double, double> saved)
        {
            var p = OpenOverlay(L.T("قص الصوت «") + name + "»"); p.Width = 640;
            var note = new TextBlock { Style = S("Sub"), Text = L.T("اسحب الحافتين لتحدد الجزء الذي يعمل، ثم جرّبه واحفظه. التجربة تسمعها أنت فقط."), Margin = new Thickness(0, 0, 0, 12) }; p.Children.Add(note);
            var wave = new TrimWave { Height = 150, FlowDirection = FlowDirection.LeftToRight, Accent = B("RedHi"), Dim = B("Dim"), Bg = B("Card"), Head = B("Text") }; p.Children.Add(wave);
            var times = new Grid { Margin = new Thickness(0, 8, 0, 14), FlowDirection = FlowDirection.LeftToRight };
            var ta = new TextBlock { Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Left }; var tb = new TextBlock { Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Right };
            var tl = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeights.SemiBold, Text = L.T("جارٍ تحميل الصوت…") };
            times.Children.Add(ta); times.Children.Add(tb); times.Children.Add(tl); p.Children.Add(times);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 16) };
            var play = new Button { Content = "▶  " + L.T("تجربة"), MinWidth = 110, IsEnabled = false }; var whole = new Button { Content = L.T("الصوت كاملًا"), Margin = new Thickness(10, 0, 0, 0), IsEnabled = false };
            tools.Children.Add(play); tools.Children.Add(whole); p.Children.Add(tools);

            float[] full = null; double len = 0; bool open = true; string pid = "trim:" + sid;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; var sw = new Stopwatch(); double pa = 0, pb = 0;
            Func<double, string> sec = delegate(double x) { return x.ToString("0.00") + L.T(" ث"); };
            Action stop = delegate { timer.Stop(); eng.StopSound(pid); wave.At = -1; wave.InvalidateVisual(); play.Content = "▶  " + L.T("تجربة"); };
            Action show = delegate { ta.Text = L.T("البداية ") + sec(wave.A * len); tb.Text = L.T("النهاية ") + sec(wave.B * len); tl.Text = L.T("المدة ") + sec((wave.B - wave.A) * len); };
            timer.Tick += delegate
            {
                double t = sw.Elapsed.TotalSeconds; if (!wave.IsVisible || t >= pb - pa) { stop(); return; }
                wave.At = (pa + t) / len; wave.InvalidateVisual();
            };
            play.Click += delegate
            {
                if (full == null) return; if (timer.IsEnabled) { stop(); return; }
                pa = wave.A * len; pb = wave.B * len; eng.Preview(pid, Sound.Clip(full, pa, wave.B >= 0.9995 ? 0 : pb), (float)(vol / 100));
                sw.Restart(); timer.Start(); play.Content = "■  " + L.T("إيقاف");
            };
            wave.Changed += delegate { if (timer.IsEnabled) stop(); show(); };
            whole.Click += delegate { wave.A = 0; wave.B = 1; wave.InvalidateVisual(); if (timer.IsEnabled) stop(); show(); };

            Action close = delegate { open = false; stop(); CloseOverlay(); };
            Action save = delegate
            {
                if (full == null) { close(); return; }
                saved(wave.A <= 0.0005 ? 0 : Math.Round(wave.A * len, 3), wave.B >= 0.9995 ? 0 : Math.Round(wave.B * len, 3)); close(); SaveNow(); ShowToast(L.T("تم الحفظ"));
            };
            Buttons(p, L.T("حفظ"), save, L.T("إلغاء"), close); overlayOutside = close;

            Task.Factory.StartNew(delegate
            {
                float[] d = null; string err = null;
                try { d = load(); } catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (!open) return;
                    if (err != null || d == null || d.Length < 960) { tl.Text = ""; note.Text = name + ": " + (err ?? L.T("ملف الصوت غير موجود")); return; }
                    full = d; len = d.Length / 96000.0; wave.SetData(d); wave.MinGap = Math.Min(0.5, 0.05 / len);
                    wave.A = Math.Max(0, Math.Min(1, trimA / len)); wave.B = trimB <= 0 ? 1 : Math.Max(0, Math.Min(1, trimB / len)); if (wave.B - wave.A < wave.MinGap) { wave.A = 0; wave.B = 1; }
                    play.IsEnabled = whole.IsEnabled = true; show(); wave.InvalidateVisual();
                }));
            });
        }
    }

    // The shape of a sound, with the part that plays between two edges the user drags
    class TrimWave : FrameworkElement
    {
        public double A, B = 1, At = -1, MinGap = 0.01, MaxGap = 1; public Brush Accent, Dim, Bg, Head; public event Action Changed;
        float[] peaks; int held = -1;
        public TrimWave() { Cursor = Cursors.SizeWE; ClipToBounds = true; }
        public void SetData(float[] d)
        {
            int n = 1000, frames = d.Length / 2; var pk = new float[n]; float max = 0;
            for (int i = 0; i < n; i++)
            {
                int a = (int)((long)frames * i / n), b = Math.Max(a + 1, (int)((long)frames * (i + 1) / n)); float m = 0;
                for (int j = a; j < b && j < frames; j++) { float v = Math.Max(Math.Abs(d[2 * j]), Math.Abs(d[2 * j + 1])); if (v > m) m = v; }
                pk[i] = m; if (m > max) max = m;
            }
            if (max > 0) for (int i = 0; i < n; i++) pk[i] = (float)Math.Pow(pk[i] / max, 0.75);
            peaks = pk;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight, pad = 8; if (W < 20) return;
            dc.DrawRoundedRectangle(Bg, null, new Rect(0, 0, W, H), 12, 12);
            double xa = pad + A * (W - 2 * pad), xb = pad + B * (W - 2 * pad);
            var sel = Accent.Clone(); sel.Opacity = 0.1; dc.DrawRectangle(sel, null, new Rect(xa, 0, Math.Max(0, xb - xa), H));
            if (peaks != null)
            {
                var dim = Dim.Clone(); dim.Opacity = 0.45; int bars = (int)((W - 2 * pad) / 3);
                for (int i = 0; i < bars; i++)
                {
                    int a = peaks.Length * i / bars, b = Math.Max(a + 1, peaks.Length * (i + 1) / bars); float m = 0;
                    for (int j = a; j < b; j++) if (peaks[j] > m) m = peaks[j];
                    double x = pad + i * 3, h = Math.Max(2, m * (H - 28)), f = (x + 1 - pad) / (W - 2 * pad);
                    dc.DrawRoundedRectangle(f >= A && f <= B ? Accent : dim, null, new Rect(x, (H - h) / 2, 2, h), 1, 1);
                }
            }
            if (At >= 0) { double x = pad + At * (W - 2 * pad); dc.DrawRectangle(Head, null, new Rect(x - 1, 4, 2, H - 8)); }
            foreach (var x in new[] { xa, xb })
            {
                dc.DrawRectangle(Accent, null, new Rect(x - 1, 0, 2, H));
                dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent, 2), new Rect(x - 5, H / 2 - 16, 10, 32), 5, 5);
            }
        }
        double Frac(MouseEventArgs e) { double pad = 8; return Math.Max(0, Math.Min(1, (e.GetPosition(this).X - pad) / Math.Max(1, ActualWidth - 2 * pad))); }
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            double f = Frac(e); held = Math.Abs(f - A) <= Math.Abs(f - B) && !(f > B) ? 0 : 1; if (f < A) held = 0;
            CaptureMouse(); Move(f); e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e) { if (held >= 0 && IsMouseCaptured) Move(Frac(e)); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { held = -1; ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e) { held = -1; }
        void Move(double f)
        {
            if (held == 0) A = Math.Max(Math.Max(0, B - MaxGap), Math.Min(f, B - MinGap)); else B = Math.Min(Math.Min(1, A + MaxGap), Math.Max(f, A + MinGap)); // the part kept stays between MinGap and MaxGap
            InvalidateVisual(); if (Changed != null) Changed();
        }
    }
}
