using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace JesseMode
{
    // Editing a recording or a moment: the player, a time ruler over a track of small pictures, two edges to select a part,
    // delete it (several parts can go), try the result, save it as a new file next to the original
    partial class MainUi
    {
        void EditDialog(string path)
        {
            if (!Pro.On) { ProLocked(L.T("تعديل")); return; }
            if (rec != null && string.Equals(rec.Path_, path, StringComparison.OrdinalIgnoreCase)) { ShowToast(L.T("هذا الملف قيد التسجيل الآن")); return; }
            var p = OpenOverlay(L.T("تعديل «") + Path.GetFileNameWithoutExtension(path) + "»"); p.Width = 760;

            // the player
            var screen = new Grid { Height = 340, Background = Brushes.Black };
            var me = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, ScrubbingEnabled = true };
            screen.Children.Add(me); p.Children.Add(new Cut { CornerRadius = new CornerRadius(12), ClipChild = true, Child = screen });

            // try, stop and the time (of the result: deleted parts don't count)
            var row = new DockPanel { Margin = new Thickness(0, 12, 0, 10) };
            var play = new Button { Content = "▶  " + L.T("تجربة"), MinWidth = 110, IsEnabled = false };
            var stopB = new Button { Content = "■  " + L.T("إيقاف"), MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
            var time = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Text = L.T("جارٍ التحميل…") };
            var left = new StackPanel { Orientation = Orientation.Horizontal }; left.Children.Add(play); left.Children.Add(stopB);
            DockPanel.SetDock(left, Dock.Left); row.Children.Add(left); time.HorizontalAlignment = HorizontalAlignment.Right; row.Children.Add(time); p.Children.Add(row);

            var track = new EditTrack { Height = 112, FlowDirection = FlowDirection.LeftToRight, Accent = B("RedHi"), Dim = B("Dim"), Bg = B("Card"), Head = B("Text") }; p.Children.Add(track);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
            var del = new Button { Content = L.T("احذف الجزء المحدد"), IsEnabled = false }; var undo = new Button { Content = L.T("تراجع"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
            tools.Children.Add(del); tools.Children.Add(undo); p.Children.Add(tools);
            p.Children.Add(new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Text = L.T("اسحب الحافتين لتحدد جزءًا ثم احذفه. يُحفظ الفيديو المعدّل كملف جديد ويبقى الأصلي كما هو.") });
            var say = new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Foreground = B("RedHi"), Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed }; p.Children.Add(say);
            var bar = new ProgressBar { Height = 8, Maximum = 1, Margin = new Thickness(0, 14, 0, 0), Visibility = Visibility.Collapsed }; p.Children.Add(bar);

            double len = 0; bool open = true, making = false, cancel = false;
            var cuts = new List<VideoEdit.Span>(); var keep = new List<VideoEdit.Span>();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            Func<double, string> sec = delegate(double x) { return TimeSpan.FromSeconds(Math.Max(0, x)).ToString(x >= 3600 ? @"h\:mm\:ss" : @"m\:ss"); };
            Func<double, double> outAt = delegate(double t) { double o = 0; foreach (var k in keep) { if (t >= k.B) o += k.B - k.A; else { if (t > k.A) o += t - k.A; break; } } return o; };
            Panel buttons = null;
            Action show = delegate
            {
                double total = VideoEdit.Total(keep);
                time.Text = sec(outAt(Math.Max(0, track.At))) + " / " + sec(total);
                del.IsEnabled = len > 0 && track.B - track.A >= 0.05 && !making; undo.IsEnabled = cuts.Count > 0 && !making;
                if (buttons != null) ((Button)buttons.Children[0]).IsEnabled = len > 0 && total >= 0.5 && !making;
                track.InvalidateVisual();
            };
            Action changed = delegate { keep = VideoEdit.Keep(len, cuts); track.Cuts = cuts; show(); };
            Action stop = delegate { timer.Stop(); me.Pause(); stopB.IsEnabled = false; };
            Action<double> seek = delegate(double s) { track.At = Math.Max(0, Math.Min(len, s)); me.Position = TimeSpan.FromSeconds(track.At); show(); };
            // the first kept moment at or after t, or -1 at the end
            Func<double, double> next = delegate(double t) { foreach (var k in keep) { if (t < k.A) return k.A; if (t < k.B - 0.02) return t; } return -1; };
            timer.Tick += delegate
            {
                if (!open) { stop(); return; }
                double t = me.Position.TotalSeconds, n = next(t);
                if (n < 0) { stop(); seek(keep.Count > 0 ? keep[keep.Count - 1].B : len); return; }
                if (n > t + 0.05) { me.Position = TimeSpan.FromSeconds(n); t = n; } // jump over a deleted part
                track.At = t; show();
            };
            play.Click += delegate
            {
                if (keep.Count == 0) return;
                double from = timer.IsEnabled ? keep[0].A : next(Math.Max(0, track.At)); // pressed again: from the start of the result
                if (from < 0) from = keep[0].A;
                seek(from); me.Play(); timer.Start(); stopB.IsEnabled = true;
            };
            stopB.Click += delegate { stop(); };
            track.Seek += delegate(double s) { seek(s); };
            track.Changed += delegate { show(); };
            del.Click += delegate
            {
                if (track.B - track.A < 0.05) return;
                cuts.Add(new VideoEdit.Span { A = track.A, B = track.B }); changed();
                double n = next(track.A); if (n >= 0) seek(n); // the play line leaves the deleted part
            };
            undo.Click += delegate { if (cuts.Count == 0) return; cuts.RemoveAt(cuts.Count - 1); changed(); };
            me.MediaOpened += delegate { seek(track.At < 0 ? 0 : track.At); };
            me.MediaFailed += delegate { play.Visibility = stopB.Visibility = Visibility.Collapsed; }; // no media player (Windows N): edit by the pictures only
            me.Source = new Uri(path); me.Pause(); // a Manual player opens the file only when asked to play or pause

            Action close = delegate { open = false; cancel = true; timer.Stop(); try { me.Close(); } catch (Exception) { } CloseOverlay(); };
            Action save = null;
            save = delegate
            {
                if (len <= 0 || making || VideoEdit.Total(keep) < 0.5) return;
                stop(); making = true; cancel = false; say.Visibility = Visibility.Collapsed; bar.Value = 0; bar.Visibility = Visibility.Visible;
                buttons.Visibility = Visibility.Collapsed; track.IsEnabled = false; play.IsEnabled = false; show();
                var doing = new TextBlock { Style = S("Sub"), Text = L.T("جارٍ حفظ الفيديو المعدّل…"), Margin = new Thickness(0, 8, 0, 0) };
                var stopMake = new Button { Content = L.T("إلغاء"), MinWidth = 100, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
                p.Children.Add(doing); p.Children.Add(stopMake); stopMake.Click += delegate { cancel = true; };
                string dst = VideoEdit.OutName(path, !L.En); var parts = new List<VideoEdit.Span>(keep);
                Task.Run(delegate
                {
                    string err = null; bool ok = false;
                    try { ok = VideoEdit.Make(path, dst, parts, delegate(double f) { Ui(delegate { bar.Value = f; }); }, delegate { return cancel || exiting; }); }
                    catch (Exception e) { err = e.Message; }
                    Ui(delegate
                    {
                        making = false; p.Children.Remove(doing); p.Children.Remove(stopMake); bar.Visibility = Visibility.Collapsed;
                        if (ok) { if (open) close(); ShowToast(L.T("حُفظ الفيديو المعدّل")); try { Process.Start("explorer.exe", "/select,\"" + dst + "\""); } catch (Exception) { } Shelves(); return; }
                        if (!open) return;
                        buttons.Visibility = Visibility.Visible; track.IsEnabled = true; play.IsEnabled = true; show();
                        if (err != null) { say.Text = L.T("تعذّر حفظ الفيديو: ") + err; say.Visibility = Visibility.Visible; }
                    });
                });
            };
            Buttons(p, L.T("حفظ"), save, L.T("إلغاء"), close); buttons = (Panel)p.Children[p.Children.Count - 1]; overlayOutside = close;
            show();

            // the length, then the pictures, on a worker
            Task.Run(delegate
            {
                string err = null; double l = 0;
                try { using (var g = Gpu.ForFiles()) using (var r = new VideoReader(g, path)) l = r.Duration / 1e7; } catch (Exception e) { err = e.Message; }
                Ui(delegate
                {
                    if (!open) return;
                    if (err != null || l < 1) { time.Text = ""; say.Text = L.T("تعذّر فتح الفيديو: ") + (err ?? L.T("الفيديو أقصر من ثانية")); say.Visibility = Visibility.Visible; return; }
                    len = l; track.Len = len; track.A = 0; track.B = Math.Min(len, Math.Max(1, len * 0.1)); track.At = 0; play.IsEnabled = true; changed();
                });
                if (err != null || l < 1) return;
                try
                {
                    int w; var px = VideoEdit.Strip(path, 12, 72, out w);
                    Ui(delegate
                    {
                        if (!open) return; var pics = new ImageSource[px.Count];
                        for (int i = 0; i < px.Count; i++) { var b = BitmapSource.Create(w, 72, 96, 96, PixelFormats.Bgra32, null, px[i], w * 4); b.Freeze(); pics[i] = b; }
                        track.Pics = pics; track.InvalidateVisual();
                    });
                }
                catch (Exception) { } // no pictures: the track still works
            });
        }
    }

    // The edit track: a time ruler, small pictures along the video, deleted parts struck out, the selected part with two edges, the play line
    class EditTrack : FrameworkElement
    {
        public double Len, A, B, At = -1; public List<VideoEdit.Span> Cuts = new List<VideoEdit.Span>(); public ImageSource[] Pics;
        public Brush Accent, Dim, Bg, Head; public event Action Changed; public event Action<double> Seek;
        const double Pad = 10, Ruler = 22, MinGap = 0.5; int held = -1; // 0 = the start edge, 1 = the end edge

        double W { get { return Math.Max(1, ActualWidth - 2 * Pad); } }
        double X(double s) { return Pad + (Len > 0 ? s / Len : 0) * W; }
        double S(double x) { return Math.Max(0, Math.Min(Len, (x - Pad) / W * Len)); }

        protected override void OnRender(DrawingContext dc)
        {
            double h = ActualHeight, top = Ruler, ph = h - Ruler;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, h)); // the whole box takes the mouse
            dc.DrawRoundedRectangle(Bg, null, new Rect(Pad, top, W, ph), 6, 6);
            if (Len <= 0) return;
            // ruler: marks at least ~70 px apart
            double[] steps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 }; double step = steps[steps.Length - 1];
            foreach (var s in steps) if (s / Len * W >= 70) { step = s; break; }
            var pen = new Pen(Dim, 1); var tf = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            for (double s = 0; s <= Len + 0.001; s += step)
            {
                double x = X(s); dc.DrawLine(pen, new Point(x, Ruler - 6), new Point(x, Ruler - 1));
                var t = TimeSpan.FromSeconds(s); var ft = new FormattedText(t.ToString(s >= 3600 ? @"h\:mm\:ss" : @"m\:ss"), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 11, Dim);
                double lx = Math.Max(0, Math.Min(ActualWidth - ft.Width, x - ft.Width / 2)); dc.DrawText(ft, new Point(lx, 0));
            }
            // the pictures, side by side
            dc.PushClip(new RectangleGeometry(new Rect(Pad, top, W, ph), 6, 6));
            if (Pics != null && Pics.Length > 0)
            {
                double cw = W / Pics.Length;
                for (int i = 0; i < Pics.Length; i++)
                {
                    var im = Pics[i]; double sc = Math.Max(cw / im.Width, ph / im.Height), iw = im.Width * sc, ih = im.Height * sc, cx = Pad + i * cw;
                    dc.PushClip(new RectangleGeometry(new Rect(cx, top, cw, ph))); dc.DrawImage(im, new Rect(cx + (cw - iw) / 2, top + (ph - ih) / 2, iw, ih)); dc.Pop();
                }
            }
            // deleted parts: dimmed and struck out
            var shade = new SolidColorBrush(Color.FromArgb(185, 255, 255, 255)); var strike = new Pen(Accent, 1.5);
            foreach (var c in Cuts)
            {
                double x0 = X(Math.Max(0, c.A)), x1 = X(Math.Min(Len, c.B)); if (x1 <= x0) continue;
                dc.DrawRectangle(shade, null, new Rect(x0, top, x1 - x0, ph));
                dc.PushClip(new RectangleGeometry(new Rect(x0, top, x1 - x0, ph)));
                for (double d = x0 - ph; d < x1; d += 10) dc.DrawLine(strike, new Point(d, top + ph), new Point(d + ph, top));
                dc.Pop();
            }
            dc.Pop();
            // the selected part and its two edges
            double a = X(A), b = X(B);
            var sel = Accent.Clone(); sel.Opacity = 0.18; dc.DrawRectangle(sel, new Pen(Accent, 2), new Rect(a, top + 1, Math.Max(1, b - a), ph - 2));
            foreach (var x in new[] { a, b }) dc.DrawRoundedRectangle(Brushes.White, new Pen(Accent, 2), new Rect(x - 5, top + ph / 2 - 16, 10, 32), 4, 4);
            // the play line
            if (At >= 0) { double x = X(At); dc.DrawRectangle(Head, null, new Rect(x - 1, top - 4, 2, ph + 4)); }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Len <= 0 || !IsEnabled) return;
            double x = e.GetPosition(this).X, da = Math.Abs(x - X(A)), db = Math.Abs(x - X(B));
            if (Math.Min(da, db) <= 10 && e.GetPosition(this).Y >= Ruler) { held = da <= db ? 0 : 1; CaptureMouse(); }
            else if (Seek != null) Seek(S(x));
            e.Handled = true;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (held < 0) { Cursor = Len > 0 && Math.Min(Math.Abs(e.GetPosition(this).X - X(A)), Math.Abs(e.GetPosition(this).X - X(B))) <= 10 ? Cursors.SizeWE : Cursors.Hand; return; }
            double s = S(e.GetPosition(this).X), gap = Math.Min(MinGap, Len);
            if (held == 0) A = Math.Max(0, Math.Min(s, B - gap)); else B = Math.Min(Len, Math.Max(s, A + gap));
            InvalidateVisual(); if (Changed != null) Changed();
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (held >= 0) { held = -1; ReleaseMouseCapture(); } }
    }
}
