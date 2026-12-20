using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace JesseMode
{
    // The ready-to-post 9:16 clip: pick the part of a moment, see it vertical, save it beside the moment
    partial class MainUi
    {
        void ClipDialog(string path)
        {
            if (!Pro.On) { ProLocked(L.T("مقطع للنشر")); return; }
            if (rec != null && string.Equals(rec.Path_, path, StringComparison.OrdinalIgnoreCase)) { ShowToast(L.T("هذا الملف قيد التسجيل الآن")); return; }
            var p = OpenOverlay(L.T("مقطع للنشر")); p.Width = 760;
            var body = new Grid(); body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); body.ColumnDefinitions.Add(new ColumnDefinition()); p.Children.Add(body);

            // left: the clip as it will look, the whole game over a blurred copy
            var left = new StackPanel { Width = 216, Margin = new Thickness(0, 0, 20, 0) }; body.Children.Add(left);
            var box = new Grid { Width = 216, Height = 384, ClipToBounds = true, Background = Brushes.Black };
            var back = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.UniformToFill, IsMuted = true, ScrubbingEnabled = true, Effect = new BlurEffect { Radius = 30 } };
            var front = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, ScrubbingEnabled = true };
            box.Children.Add(back); box.Children.Add(front); left.Children.Add(new Cut { CornerRadius = new CornerRadius(12), ClipChild = true, Child = box });

            // right: the part to keep
            var right = new StackPanel(); Grid.SetColumn(right, 1); body.Children.Add(right);
            var note = new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Text = L.T("اسحب الحافتين لتحدد الجزء الذي يعمل، ثم جرّبه واحفظه. التجربة تسمعها أنت فقط."), Margin = new Thickness(0, 0, 0, 10) };
            right.Children.Add(note);
            var wave = new TrimWave { Height = 150, FlowDirection = FlowDirection.LeftToRight, Accent = B("RedHi"), Dim = B("Dim"), Bg = B("Card"), Head = B("Text") }; right.Children.Add(wave);
            var times = new Grid { Margin = new Thickness(0, 8, 0, 14), FlowDirection = FlowDirection.LeftToRight };
            var ta = new TextBlock { Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Left }; var tb = new TextBlock { Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Right };
            var tl = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeights.SemiBold, Text = L.T("جارٍ تحميل الصوت…") };
            times.Children.Add(ta); times.Children.Add(tb); times.Children.Add(tl); right.Children.Add(times);
            var play = new Button { Content = "▶  " + L.T("تجربة"), MinWidth = 110, HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = false }; right.Children.Add(play);
            var say = new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Foreground = B("RedHi"), Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed }; right.Children.Add(say);
            var bar = new ProgressBar { Height = 8, Maximum = 1, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed }; right.Children.Add(bar);
            p.Children.Add(new Border { Height = 16 });

            double len = 0; bool open = true, making = false, cancel = false, media = true;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            Func<double, string> sec = delegate(double x) { return TimeSpan.FromSeconds(x).ToString(x >= 3600 ? @"h\:mm\:ss" : @"m\:ss"); };
            Action show = delegate
            {
                double a = wave.A * len, b = wave.B * len;
                ta.Text = L.T("البداية ") + sec(a); tb.Text = L.T("النهاية ") + sec(b);
                tl.Text = L.T("المدة ") + sec(b - a) + (b - a >= Vertical.MaxSec - 0.5 ? "  ·  " + L.T("المدة القصوى 3 دقائق") : "");
            };
            Action stop = delegate { timer.Stop(); if (media) { front.Pause(); back.Pause(); } wave.At = -1; wave.InvalidateVisual(); play.Content = "▶  " + L.T("تجربة"); };
            Action<double> seek = delegate(double s) { if (!media) return; var t = TimeSpan.FromSeconds(s); front.Position = t; back.Position = t; };
            timer.Tick += delegate
            {
                double t = front.Position.TotalSeconds; if (!open || t >= wave.B * len) { stop(); seek(wave.A * len); return; }
                wave.At = t / len; wave.InvalidateVisual();
            };
            play.Click += delegate
            {
                if (timer.IsEnabled) { stop(); return; }
                seek(wave.A * len); front.Play(); back.Play(); timer.Start(); play.Content = "■  " + L.T("إيقاف");
            };
            wave.Changed += delegate { if (timer.IsEnabled) stop(); show(); seek(wave.A * len); };

            // without a media player (Windows N): still pictures in the same layout, no Try
            front.MediaFailed += delegate
            {
                media = false; play.Visibility = Visibility.Collapsed; box.Children.Clear();
                var pic = Thumb.Get(path);
                if (pic != null) { box.Children.Add(new Image { Source = pic, Stretch = Stretch.UniformToFill, Effect = new BlurEffect { Radius = 30 } }); box.Children.Add(new Image { Source = pic, Stretch = Stretch.Uniform }); }
            };
            front.MediaOpened += delegate { front.Play(); front.Pause(); back.Play(); back.Pause(); seek(wave.A * len); };
            var uri = new Uri(path); front.Source = uri; back.Source = uri; front.Pause(); back.Pause(); // a Manual player opens the file only when asked to play or pause: this shows the first picture

            Action close = delegate { open = false; cancel = true; timer.Stop(); try { front.Close(); back.Close(); } catch (Exception) { } CloseOverlay(); };
            Panel buttons = null;
            Action save = null;
            save = delegate
            {
                if (len <= 0 || making) return;
                stop(); making = true; cancel = false; say.Visibility = Visibility.Collapsed; bar.Value = 0; bar.Visibility = Visibility.Visible;
                buttons.Visibility = Visibility.Collapsed; wave.IsEnabled = false; play.IsEnabled = false;
                var stopB = new Button { Content = L.T("إلغاء"), MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                var doing = new TextBlock { Style = S("Sub"), Text = L.T("جارٍ صنع المقطع…"), Margin = new Thickness(0, 8, 0, 0) };
                right.Children.Add(doing); right.Children.Add(stopB); stopB.Click += delegate { cancel = true; };
                double a = Math.Round(wave.A * len, 3), b = Math.Round(wave.B * len, 3); string dst = Vertical.OutName(path);
                Task.Run(delegate
                {
                    string err = null; bool ok = false;
                    try { ok = Vertical.Make(path, dst, a, b, null, 0, 0, delegate(double f) { Ui(delegate { bar.Value = f; }); }, delegate { return cancel || exiting; }); }
                    catch (Exception e) { err = e.Message; }
                    Ui(delegate
                    {
                        making = false; right.Children.Remove(doing); right.Children.Remove(stopB); bar.Visibility = Visibility.Collapsed;
                        if (ok) { if (open) close(); ShowToast(L.T("المقطع جاهز")); try { Process.Start("explorer.exe", "/select,\"" + dst + "\""); } catch (Exception) { } Shelves(); return; }
                        if (!open) return;
                        buttons.Visibility = Visibility.Visible; wave.IsEnabled = true; play.IsEnabled = media;
                        if (err != null) { say.Text = L.T("تعذّر صنع المقطع: ") + err; say.Visibility = Visibility.Visible; }
                    });
                });
            };
            Buttons(p, L.T("احفظ المقطع"), save, L.T("إلغاء"), close); buttons = (Panel)p.Children[p.Children.Count - 1]; overlayOutside = close;
            ((Button)buttons.Children[0]).IsEnabled = false;

            // the length from the video, the wave from its sound (a flat line when it has none)
            Task.Run(delegate
            {
                double l = 0; float[] snd = null; string err = null;
                try { using (var g = Gpu.ForFiles()) using (var r = new VideoReader(g, path)) l = r.Duration / 1e7; } catch (Exception e) { err = e.Message; }
                if (err == null) try { snd = Decoder.Load(path, 0); } catch (Exception) { }
                Ui(delegate
                {
                    if (!open) return;
                    if (err != null) { tl.Text = ""; note.Text = L.T("تعذّر صنع المقطع: ") + err; return; }
                    if (l < Vertical.MinSec) { tl.Text = ""; note.Text = L.T("تعذّر صنع المقطع: ") + L.T("المقطع أقصر من 3 ثوانٍ"); return; }
                    len = l; wave.SetData(snd != null && snd.Length >= 2 ? snd : new float[2000]);
                    double a, b; Vertical.Range(len, Vertical.IsMoment(path), out a, out b);
                    wave.MinGap = Math.Min(1, Vertical.MinSec / len); wave.MaxGap = Math.Min(1, Vertical.MaxSec / len);
                    wave.A = a / len; wave.B = b / len; if (wave.B - wave.A > wave.MaxGap) wave.A = wave.B - wave.MaxGap;
                    play.IsEnabled = media; ((Button)buttons.Children[0]).IsEnabled = true; show(); seek(a); wave.InvalidateVisual();
                });
            });
        }

        // The watermark for free users: the logo and "JesseMode", white with a soft shadow, 40 px high, premultiplied BGRA
        // The picker behind the big «مقطع للنشر» and «تعديل» buttons (Moments and Record pages): the videos in dir, newest first; a click hands one to open
        void ClipPicker(string title, string dir, string empty, Action<string> open)
        {
            var p = OpenOverlay(L.T(title)); p.Width = 760;
            var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, -10, 0) };
            var wait = new TextBlock { Style = S("Sub"), Text = L.T("جارٍ التحميل…"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 30) };
            var host = new Grid { MinHeight = 120 }; host.Children.Add(wait); host.Children.Add(grid);
            p.Children.Add(new ScrollViewer { Content = host, MaxHeight = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            var no = new Button { Content = L.T("إلغاء"), MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 0) }; no.Click += delegate { CloseOverlay(); }; p.Children.Add(no);
            Task.Run(delegate
            {
                var l = new System.Collections.Generic.List<FileInfo>(); // never the file being recorded now
                try { foreach (var f in new DirectoryInfo(dir).GetFiles("*.mp4")) if ((f.Name.StartsWith("Moment ") || f.Name.StartsWith("JesseMode ")) && !Vertical.IsVertical(f.FullName) && (rec == null || !string.Equals(rec.Path_, f.FullName, StringComparison.OrdinalIgnoreCase))) l.Add(f); } catch (Exception) { }
                l.Sort(delegate(FileInfo x, FileInfo y) { return y.LastWriteTime.CompareTo(x.LastWriteTime); }); if (l.Count > 40) l.RemoveRange(40, l.Count - 40);
                var ps = new System.Collections.Generic.List<BitmapSource>(); foreach (var f in l) ps.Add(Thumb.Get(f.FullName));
                Ui(delegate
                {
                    if (exiting) return;
                    if (l.Count == 0) { wait.Text = L.T(empty); wait.TextWrapping = TextWrapping.Wrap; wait.TextAlignment = TextAlignment.Center; return; }
                    wait.Visibility = Visibility.Collapsed;
                    for (int i = 0; i < l.Count; i++) { var it = ShelfItem(l[i], ps[i], delegate(string path) { CloseOverlay(); open(path); }, false, false); it.Margin = new Thickness(0, 0, 10, 12); grid.Children.Add(it); }
                });
            });
        }
    }
}
