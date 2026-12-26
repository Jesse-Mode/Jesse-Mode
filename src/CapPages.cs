using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // The pages Moments, screen recording and crosshair
    partial class MainUi
    {
        Action momShelf, recShelf, recInfo; HeatView heat; Finder finder;
        FrameworkElement Title(string t, string about) { var h = Help(L.T(about)); h.Margin = new Thickness(10, 4, 0, 0); var r = Row(new TextBlock { Style = S("H1"), Text = t }, h); r.HorizontalAlignment = HorizontalAlignment.Left; r.Margin = new Thickness(0, 0, 0, 14); return r; }
        FrameworkElement Small(string s) { var h = Help(L.T(s)); h.Margin = new Thickness(0); var r = Row(h, new TextBlock { Style = S("Sub"), Text = L.T("معلومة"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }); r.HorizontalAlignment = HorizontalAlignment.Left; r.Margin = new Thickness(0, 6, 0, 6); r.ToolTip = h.ToolTip; ToolTipService.SetInitialShowDelay(r, 100); ToolTipService.SetShowDuration(r, 60000); return r; }

        // A row of cards with the same height. Each number is the share of the width.
        Grid Cols(Panel host, params double[] share) { var g = new Grid { Margin = new Thickness(0, 0, -8, 0) }; foreach (var x in share) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(x, GridUnitType.Star) }); host.Children.Add(g); return g; }
        StackPanel Cell(Grid g, int col, string title)
        {
            var s = new StackPanel(); if (title != null) { var h = Head(L.T(title)); h.FontSize = 15; h.Margin = new Thickness(0, 0, 0, 10); s.Children.Add(h); }
            var b = Box(s, 18); Grid.SetColumn(b, col); g.Children.Add(b); return s;
        }
        FrameworkElement Under(string label, FrameworkElement c)
        {
            var s = new StackPanel { Margin = new Thickness(0, 4, 0, 8) }; s.Children.Add(new TextBlock { Style = S("Sub"), Text = label, Margin = new Thickness(0, 0, 0, 5) }); s.Children.Add(c); AutomationProperties.SetName(c, label); return s;
        }
        Slider BarUnder(Panel p, string name, double min, double max, double v, Func<double, string> show, Action<double> set)
        {
            var head = new Grid { Margin = new Thickness(0, 6, 0, 2) }; var t = Num(); t.Text = show(v); head.Children.Add(new TextBlock { Style = S("Sub"), Text = name, HorizontalAlignment = HorizontalAlignment.Left }); head.Children.Add(t);
            var s = new Slider { Minimum = min, Maximum = max, Value = v, SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 10), IsSnapToTickEnabled = true, TickFrequency = 1, Margin = new Thickness(0, 0, 0, 4) }; AutomationProperties.SetName(s, name);
            s.ValueChanged += delegate { t.Text = show(s.Value); set(s.Value); }; p.Children.Add(head); p.Children.Add(s); return s;
        }
        static int segs;
        FrameworkElement Seg(string[] names, int at, Action<int> set)
        {
            var p = new WrapPanel(); string group = "seg" + segs++;
            for (int i = 0; i < names.Length; i++) { int k = i; var r = new RadioButton { Style = S("Chip"), Content = names[i], GroupName = group, IsChecked = i == at, Margin = new Thickness(0, 0, 6, 6) }; r.Checked += delegate { set(k); }; p.Children.Add(r); }
            return ChipBox(p);
        }
        // All the chips of one choice sit in one box that grows with them
        static Border ChipBox(WrapPanel p)
        {
            var b = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(8, 8, 2, 2), HorizontalAlignment = HorizontalAlignment.Left, Child = p };
            b.SetResourceReference(Border.BorderBrushProperty, "Line"); return b;
        }
        // Two columns of sliders inside one card
        static StackPanel[] Pair(Panel p)
        {
            var g = new Grid(); foreach (var x in new[] { new GridLength(1, GridUnitType.Star), new GridLength(22), new GridLength(1, GridUnitType.Star) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = x });
            var a = new StackPanel(); var b = new StackPanel(); Grid.SetColumn(b, 2); g.Children.Add(a); g.Children.Add(b); p.Children.Add(g); return new[] { a, b };
        }
        void VideoRows(Panel a, Panel b, VideoSet v, Action changed)
        {
            string[] sz = VideoSet.Sizes.Select(x => x + "p").ToArray();
            a.Children.Add(Under(L.T("دقة الفيديو"), ProPick(sz, Array.IndexOf(VideoSet.Sizes, v.Size), delegate(int i) { return Pro.LockedSize(VideoSet.Sizes[i]); }, L.T("دقة أعلى من 720p"), delegate(int i) { v.Size = VideoSet.Sizes[i]; changed(); }, Array.IndexOf(VideoSet.Sizes, Pro.FreeHeight.ToString()))));
            a.Children.Add(Under(L.T("جودة الفيديو"), Pick(new[] { L.T("منخفضة (حجم صغير)"), L.T("متوسطة"), L.T("عالية"), L.T("ممتازة (حجم كبير)") }, v.Quality, delegate(int i) { v.Quality = i; changed(); })));
            a.Children.Add(Under("FPS", ProSeg(VideoSet.FpsList.Select(x => x.ToString()).ToArray(), Array.IndexOf(VideoSet.FpsList, v.Fps), delegate(int i) { return VideoSet.FpsList[i] > Pro.FreeFps; }, L.T("أسرع من 60 FPS"), delegate(int i) { v.Fps = VideoSet.FpsList[i]; changed(); }, Pro.FreeFpsAt())));
            if (VideoSet.ScreenHz > 0) a.Children.Add(Small(string.Format(L.T("السرعات المعروضة تناسب شاشتك ({0} Hz): لا يمكن تسجيل صور أكثر مما تعرضه الشاشة."), VideoSet.ScreenHz)));
            b.Children.Add(Tick(L.T("تسجيل صوت الجهاز واللعبة"), v.Game, delegate(bool x) { v.Game = x; changed(); })); b.Children.Add(Tick(L.T("تسجيل المايك"), v.Mic, delegate(bool x) { v.Mic = x; changed(); })); b.Children.Add(Tick(L.T("إظهار مؤشر الفأرة"), v.Cursor, delegate(bool x) { v.Cursor = x; changed(); }));
        }
        FrameworkElement FolderRow(Func<string> get, Action<string> set)
        {
            var g = new StackPanel { Margin = new Thickness(0, 4, 0, 8) }; g.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("مكان الحفظ") });
            var t = new TextBlock { Text = get(), FlowDirection = FlowDirection.LeftToRight, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = L.En ? TextAlignment.Left : TextAlignment.Right, Margin = new Thickness(0, 4, 0, 8), ToolTip = get() };
            var a = new Button { Content = L.T("تغيير") }; var o = new Button { Content = L.T("فتح المجلد"), Margin = new Thickness(8, 0, 0, 0) };
            a.Click += delegate { if (PickDir(get, set)) { t.Text = get(); t.ToolTip = get(); } };
            o.Click += delegate { OpenFolder(get()); };
            var r = new StackPanel { Orientation = Orientation.Horizontal }; r.Children.Add(a); r.Children.Add(o); g.Children.Add(t); g.Children.Add(r); return g;
        }
        bool PickDir(Func<string> get, Action<string> set)
        {
            using (var d = new WF.FolderBrowserDialog { SelectedPath = Directory.Exists(get()) ? get() : "", Description = L.T("اختر مكان الحفظ") })
                if (d.ShowDialog(new Owner(hwnd)) != WF.DialogResult.OK) return false;
                else { set(d.SelectedPath); Dirty(); Shelves(); return true; }
        }
        // «تغيير المكان» beside «فتح المجلد»: where new files are saved; the place itself shows when the mouse rests on it
        Button DirButton(Func<string> get, Action<string> set)
        {
            var b = new Button { Style = S("Boxed"), Content = L.T("تغيير المكان") }; Action tip = delegate { b.ToolTip = L.T("مكان الحفظ") + ":\n" + Ltr(get()); }; tip();
            b.Click += delegate { if (PickDir(get, set)) { tip(); ShowToast(L.T("مكان الحفظ") + ": " + Ltr(get())); } }; return b;
        }
        // A button beside «فتح المجلد» that opens one group of settings in a window
        Button PopButton(string title, Action<StackPanel> fill)
        {
            var b = new Button { Style = S("Boxed"), Content = L.T(title) };
            b.Click += delegate { var p = OpenOverlay(L.T(title)); p.Width = 520; fill(p); p.Children.Add(new Border { Height = 12 }); Buttons(p, L.T("إغلاق"), CloseOverlay, null, null); }; return b;
        }
        void OpenFolder(string d) { try { Directory.CreateDirectory(d); Process.Start("explorer.exe", "\"" + d + "\""); } catch (Exception e) { ShowToast(e.Message); } }

        // ---------- the newest files, as pictures ----------
        void Shelves() { if (exiting || !Seen) return; if (page == "Moments" && momShelf != null) momShelf(); if (page == "Record" && recShelf != null) { recShelf(); recInfo(); } }
        static string Ago(DateTime t)
        {
            var d = DateTime.Now - t; if (d.TotalMinutes < 1) return L.T("الآن"); if (d.TotalMinutes < 60) return string.Format(L.T("قبل {0} د"), (int)d.TotalMinutes); if (d.TotalHours < 24) return string.Format(L.T("قبل {0} س"), (int)d.TotalHours);
            return t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        // The newest files. «تحديد» shows all of them with a tick on each, to delete several at once.
        Action Shelf(Panel host, string title, string empty, Func<string[]> folders, params Button[] extra)
        {
            var body = new Grid { MinHeight = 146 }; var s = new StackPanel(); var head = new Grid { Margin = new Thickness(0, 0, 0, 10) }; var h = Head(L.T(title)); h.FontSize = 15; h.HorizontalAlignment = HorizontalAlignment.Left; head.Children.Add(h);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; head.Children.Add(tools);
            var all = new Button { Style = S("Boxed") }; var del = new Button { Style = S("Primary"), Margin = new Thickness(8, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6) }; var done = new Button { Style = S("Boxed"), Content = L.T("إلغاء") };
            var pick = new Button { Style = S("Boxed"), Content = Row(Glyph("", 13), new TextBlock { Text = L.T("تحديد"), Margin = new Thickness(6, 0, 0, 0) }), ToolTip = L.T("اختر ملفات لحذفها") };
            var go = new Button { Style = S("Boxed"), Content = L.T("فتح المجلد") }; go.Click += delegate { OpenFolder(folders()[0]); };
            foreach (var b in new[] { all, del, done, pick }.Concat(extra).Concat(new[] { go })) tools.Children.Add(b);
            s.Children.Add(head); s.Children.Add(body);
            var box = Box(s, 18); box.Margin = new Thickness(0, 0, 0, 8); host.Children.Add(box);
            string last = null; int turn = 0; bool picking = false; var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var shown = new List<FileInfo>(); var pics = new List<BitmapSource>();
            Action draw = null, refresh = null;
            Action faces = delegate
            {
                var on = picking ? Visibility.Visible : Visibility.Collapsed; all.Visibility = del.Visibility = done.Visibility = on;
                pick.Visibility = !picking && shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed; go.Visibility = picking ? Visibility.Collapsed : Visibility.Visible; foreach (var x in extra) x.Visibility = go.Visibility;
                picked.RemoveWhere(x => !shown.Any(f => string.Equals(f.FullName, x, StringComparison.OrdinalIgnoreCase)));
                del.Content = picked.Count == 0 ? L.T("حذف") : string.Format(L.T("حذف ({0})"), picked.Count); del.IsEnabled = picked.Count > 0;
                all.Content = shown.Count > 0 && picked.Count == shown.Count ? L.T("إلغاء تحديد الكل") : L.T("تحديد الكل");
            };
            draw = delegate
            {
                body.Children.Clear(); faces();
                if (shown.Count == 0) { body.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, Text = L.T(empty), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, MaxWidth = 460 }); return; }
                Action<string> flip = delegate(string p) { if (!picked.Remove(p)) picked.Add(p); draw(); };
                if (!picking) { var u = new UniformGrid { Rows = 1, Columns = 5, Margin = new Thickness(0, 0, -10, 0) }; for (int i = 0; i < shown.Count && i < 5; i++) u.Children.Add(ShelfItem(shown[i], pics[i], null, false)); body.Children.Add(u); return; }
                var wp = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, -10, 0), VerticalAlignment = VerticalAlignment.Top };
                for (int i = 0; i < shown.Count; i++) { var it = ShelfItem(shown[i], pics[i], flip, picked.Contains(shown[i].FullName)); it.Margin = new Thickness(0, 0, 10, 12); wp.Children.Add(it); }
                body.Children.Add(wp);
            };
            pick.Click += delegate { picking = true; picked.Clear(); last = null; refresh(); };
            done.Click += delegate { picking = false; picked.Clear(); last = null; refresh(); };
            all.Click += delegate { if (picked.Count == shown.Count) picked.Clear(); else foreach (var f in shown) picked.Add(f.FullName); draw(); };
            del.Click += delegate
            {
                var files = picked.ToList(); if (files.Count == 0) return;
                var p = OpenOverlay(files.Count == 1 ? L.T("حذف هذا الملف؟") : string.Format(L.T("حذف {0} ملفات؟"), files.Count));
                p.Children.Add(Note(L.T("تُنقل إلى سلة المحذوفات، ويمكنك استرجاعها منها."), S("Sub")));
                Buttons(p, L.T("حذف"), delegate
                {
                    CloseOverlay(); string busy = rec != null ? rec.Path_ : null;
                    Task.Factory.StartNew(delegate
                    {
                        int ok = 0; string err = null;
                        foreach (var f in files)
                        {
                            if (busy != null && string.Equals(f, busy, StringComparison.OrdinalIgnoreCase)) { err = L.T("التسجيل الحالي لا يُحذف قبل أن ينتهي."); continue; }
                            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); ok++; }
                            catch (Exception e) { if (!(e is OperationCanceledException)) err = e.Message; }
                        }
                        Ui(delegate { picking = false; picked.Clear(); last = null; refresh(); if (err != null) ShowToast(L.T("تعذّر حذف بعض الملفات: ") + err); else ShowToast(ok == 1 ? L.T("نُقل الملف إلى سلة المحذوفات") : string.Format(L.T("نُقلت {0} ملفات إلى سلة المحذوفات"), ok)); });
                    });
                }, L.T("إلغاء"), CloseOverlay);
            };
            refresh = delegate
            {
                int my = ++turn; var dirs = folders(); bool many = picking;
                Task.Factory.StartNew(delegate // pictures of big videos can take a moment
                {
                    var l = new List<FileInfo>();
                    foreach (var d in dirs.Distinct()) try { l.AddRange(new DirectoryInfo(d).GetFiles().Where(x => (x.Name.StartsWith("JesseMode ") || x.Name.StartsWith("Moment ")) && (x.Extension == ".mp4" || x.Extension == ".png" || x.Extension == ".jpg"))); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                    l = l.OrderByDescending(x => x.LastWriteTime).Take(many ? 60 : 5).ToList(); string sig = many + "|" + string.Join("|", l.Select(x => x.FullName + x.Length + Ago(x.LastWriteTime))); if (sig == last) return;
                    var ps = l.Select(x => Thumb.Get(x.FullName)).ToList();
                    Ui(delegate { if (my != turn || exiting) return; last = sig; shown = l; pics = ps; draw(); });
                });
            };
            faces(); return refresh;
        }
        // pick: null outside choosing; otherwise a click ticks the file
        FrameworkElement ShelfItem(FileInfo f, BitmapSource pic, Action<string> pick, bool on, bool ticks = true)
        {
            bool video = f.Extension == ".mp4"; var g = new Grid(); if (pic != null) g.Children.Add(new Image { Source = pic, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight });
            if (pic == null || video) { var c = new Grid { Width = 42, Height = 42, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; c.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)) }); var gl = Glyph(video ? GPlay : GShot, 16); gl.Foreground = Brushes.White; gl.HorizontalAlignment = HorizontalAlignment.Center; c.Children.Add(gl); g.Children.Add(c); }
            if (pick != null && ticks)
            {
                var tick = new Grid { Width = 26, Height = 26, Margin = new Thickness(8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
                tick.Children.Add(new System.Windows.Shapes.Ellipse { Fill = on ? B("RedHi") : new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), Stroke = Brushes.White, StrokeThickness = 2 });
                if (on) { var t = Glyph("", 13); t.Foreground = Brushes.White; t.HorizontalAlignment = HorizontalAlignment.Center; tick.Children.Add(t); }
                g.Children.Add(tick);
            }
            var s = new StackPanel(); s.Children.Add(new Cut { Background = B("Card"), CornerRadius = new CornerRadius(10), ClipChild = true, Height = 112, Child = g, BorderBrush = on ? B("RedHi") : null, BorderThickness = new Thickness(on ? 3 : 0) });
            var foot = new Grid { Margin = new Thickness(2, 6, 2, 0) }; foot.Children.Add(new TextBlock { Text = Ago(f.LastWriteTime), FontSize = 13, HorizontalAlignment = HorizontalAlignment.Left }); foot.Children.Add(new TextBlock { Style = S("Sub"), Text = (f.Length / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB", FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Right }); s.Children.Add(foot);
            var b = new Button { Style = S("Round"), Content = s, Margin = new Thickness(0, 0, 10, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Top, ToolTip = Ltr(f.Name) + "\n" + (pick != null ? L.T("اضغط للتحديد.") : L.T("الزر الأيمن يعرضه في المجلد.")), Cursor = Cursors.Hand }; AutomationProperties.SetName(b, f.Name);
            if (pick != null) { b.Click += delegate { pick(f.FullName); }; return b; }
            b.Click += delegate { try { Process.Start(f.FullName); } catch (Exception e) { ShowToast(e.Message); } };
            Action show = delegate { try { Process.Start("explorer.exe", "/select,\"" + f.FullName + "\""); } catch (Exception e) { ShowToast(e.Message); } };
            if (!video || Vertical.IsVertical(f.FullName)) { b.MouseRightButtonUp += delegate { show(); }; return b; }
            // a video: the right-click menu also offers the 9:16 clip (the big button at the bottom of the page is the main way)
            var menu = new ContextMenu(); var m1 = new MenuItem { Header = L.T("فتح المجلد") }; m1.Click += delegate { show(); }; var m2 = new MenuItem { Header = L.T("مقطع للنشر") }; m2.Click += delegate { ClipDialog(f.FullName); };
            menu.Items.Add(m1); menu.Items.Add(m2); b.ContextMenu = menu; return b;
        }

        // ---------- what is recorded, and what it looks like now ----------
        Image recPrevImg; Cut recPrev; Border recMid; FrameworkElement recSrc; WriteableBitmap recBmp; volatile bool peekBusy;
        // A few pictures a second from the recording, shown in the record box
        void RecPeek(byte[] b, int pw, int ph)
        {
            if (peekBusy) return; peekBusy = true;
            Ui(delegate
            {
                peekBusy = false; if (rec == null || exiting) return;
                if (recBmp == null || recBmp.PixelWidth != pw || recBmp.PixelHeight != ph) { recBmp = new WriteableBitmap(pw, ph, 96, 96, PixelFormats.Bgr32, null); recPrevImg.Source = recBmp; }
                recBmp.WritePixels(new Int32Rect(0, 0, pw, ph), b, pw * 4, 0);
                if (recPrev.Visibility != Visibility.Visible) { recPrev.Visibility = Visibility.Visible; RecMidFace(); }
            });
        }

        // Over the picture the time sits in a dark box at the top; with no picture it is in the middle
        void RecMidFace()
        {
            bool pic = recPrev.Visibility == Visibility.Visible; recMid.VerticalAlignment = pic ? VerticalAlignment.Top : VerticalAlignment.Center; recMid.Margin = new Thickness(0, pic ? 12 : 0, 0, 0);
            recMid.Background = pic ? new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)) : null; recState.Foreground = pic ? Brushes.White : B("Dim");
        }

        // ---------- pages ----------
        void BuildMomentsPage()
        {
            var p = F<StackPanel>("MomHost"); p.Children.Add(Title(L.T("المقتطفات"), "تحفظ آخر الدقائق من لعبك عندما تحدث لقطة رائعة، أو عندما تضغط الاختصار."));
            var one = Cols(p, 1.9, 1); var top = Cell(one, 0, null);
            momState = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            momSwitch = new CheckBox { Content = L.T("المقتطفات"), IsChecked = st.MomOn, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center }; momSwitch.Click += delegate { st.MomOn = momSwitch.IsChecked == true; SaveNow(); ApplyReplay(); CapFaces(); };
            var head = new DockPanel(); DockPanel.SetDock(momSwitch, Dock.Right); head.Children.Add(momSwitch); head.Children.Add(momState); top.Children.Add(head);
            var cap = new Grid { Margin = new Thickness(0, 10, 0, 6) }; cap.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("حماس اللعب في آخر دقيقة"), HorizontalAlignment = HorizontalAlignment.Left }); cap.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("عند الخط المتقطع تُحفظ اللقطة"), HorizontalAlignment = HorizontalAlignment.Right }); top.Children.Add(cap);
            heat = new HeatView { Height = 150, FlowDirection = FlowDirection.LeftToRight }; top.Children.Add(new Cut { Background = B("Bg"), CornerRadius = new CornerRadius(8), ClipChild = true, Child = heat });

            var m = Cell(one, 1, "المراقبة والمدة"); m.Children.Add(Tick(L.T("احفظ اللقطات الرائعة تلقائيًا"), st.MomWatch, delegate(bool b) { st.MomWatch = b; if (rep != null) rep.Watch = b; Dirty(); CapTick(); }));
            m.Children.Add(Small("تخمّن من صوت اللعبة وصوتك وضغطات الفأرة وحركة الشاشة. قد تخطئ أحيانًا."));
            BarUnder(m, L.T("الحساسية"), 0, 100, st.MomSens, delegate(double d) { return d.ToString("0") + "%"; }, delegate(double d) { st.MomSens = d; if (rep != null) rep.Judge.Sensitivity = d; Dirty(); });
            double[] secs = { 60, 120, 300 }; int at = Array.IndexOf(secs, st.MomSec); if (at < 0) at = 3; var custom = new StackPanel { Visibility = at == 3 ? Visibility.Visible : Visibility.Collapsed };
            m.Children.Add(Under(L.T("المدة قبل اللقطة"), Seg(new[] { L.T("دقيقة"), L.T("دقيقتان"), L.T("5 دقائق"), L.T("مدة أخرى") }, at, delegate(int i) { custom.Visibility = i == 3 ? Visibility.Visible : Visibility.Collapsed; if (i < 3) { st.MomSec = secs[i]; ReplayChanged(); } })));
            Slider momBar = null;
            momBar = BarUnder(custom, L.T("مدة أخرى"), 15, 900, st.MomSec, delegate(double d) { return Span((long)(d * 1e7)); }, delegate(double d)
            {
                st.MomSec = d; ReplayChanged();
            });
            m.Children.Add(custom);

            var vid = PopButton("الفيديو", delegate(StackPanel v) { VideoRows(v, new StackPanel(), st.Mom, ReplayChanged); v.Children.Add(Small("تغيير جودة الفيديو أو المدة يبدأ حفظ الدقائق الأخيرة من جديد.")); });
            var snd = PopButton("الصوت والحفظ", delegate(StackPanel v) { VideoRows(new StackPanel(), v, st.Mom, ReplayChanged); v.Children.Add(FolderRow(delegate { return st.Mom.Folder("Moments"); }, delegate(string d) { st.Mom.Dir = d; })); });
            var pics = PopButton("صور الشاشة", delegate(StackPanel v) { v.Children.Add(Under(L.T("جودة الصورة"), Pick(new[] { L.T("كاملة (PNG)"), L.T("عالية (JPG)"), L.T("صغيرة (JPG)") }, st.ShotFormat, delegate(int i) { st.ShotFormat = i; Dirty(); }))); v.Children.Add(FolderRow(ShotFolder, delegate(string d) { st.ShotDir = d; })); });
            momShelf = Shelf(p, "آخر اللقطات والصور", "لا توجد لقطات بعد. شغّل المقتطفات، ثم العب أو اضغط «احفظ اللقطة الآن».", delegate { return new[] { st.Mom.Folder("Moments"), ShotFolder() }; }, vid, snd, pics);
            BuildGamesPanels(p); // the games come last on the page, under the latest clips
            // a big button pinned to the bottom, like the Record page: choose a video, then the 9:16 clip window
            const string noMom = "لا توجد لقطات فيديو بعد. شغّل المقتطفات، ثم العب أو اضغط «احفظ اللقطة الآن».";
            var clipBig = BigButton("", "مقطع للنشر", delegate { ClipPicker("اختر لقطة للمقطع", st.Mom.Folder("Moments"), noMom, ClipDialog); });
            var editBig = BigButton("", "تعديل", delegate { ClipPicker("اختر لقطة للتعديل", st.Mom.Folder("Moments"), noMom, EditDialog); }); editBig.Margin = new Thickness(8, 0, 0, 0);
            // the two buttons at the far end, like the Record page: beside the round «؟» of the page, not under it
            editBig.Margin = new Thickness(8, 0, 28, 0); var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center }; bar.Children.Add(clipBig); bar.Children.Add(editBig);
            var panel = new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 4, 8, 12), Child = bar };
            Grid.SetRow(panel, 1); F<Grid>("PgMoments").Children.Add(panel);
        }

        // Numbers with Latin units keep their own direction inside Arabic
        static void Mixed(TextBlock t, string format, params string[] a)
        {
            var parts = System.Text.RegularExpressions.Regex.Split(format, @"\{(\d)\}"); for (int i = 0; i < parts.Length; i++) t.Inlines.Add(i % 2 == 0 ? new Run(parts[i]) : new Run(a[int.Parse(parts[i])]) { FlowDirection = FlowDirection.LeftToRight });
        }
        // The big buttons «مقطع للنشر» and «تعديل», the same on the Moments and Record pages
        Button BigButton(string glyph, string text, Action click)
        {
            var b = new Button { Style = S("Primary"), MinWidth = 170, MinHeight = 44, FontSize = 15, Content = Row(Glyph(glyph, 15), new TextBlock { Text = L.T(text), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }) };
            var tag = ProTag(9); tag.Margin = new Thickness(8, 0, 0, 0); tag.Background = Brushes.Black; tag.VerticalAlignment = VerticalAlignment.Center; ((Panel)b.Content).Children.Add(tag);
            Action face = delegate { tag.Visibility = Pro.On ? Visibility.Collapsed : Visibility.Visible; }; face(); proFaces.Add(face);
            AutomationProperties.SetName(b, L.T(text)); b.Click += delegate { if (!Pro.On) { ProLocked(L.T(text)); return; } click(); }; return b;
        }
        void BuildRecordPage()
        {
            var p = F<StackPanel>("RecHost"); p.Children.Add(Title(L.T("تسجيل الشاشة"), "يسجل الشاشة وصوت الجهاز ومايكك في ملف MP4."));
            var one = Cols(p, 1.9, 1); finder = new Finder { MinHeight = 340 };
            recState = new TextBlock { FontSize = 15, Foreground = B("Dim"), HorizontalAlignment = HorizontalAlignment.Center }; recTime = new TextBlock { FontSize = 76, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -4, 0, 6) };
            recBig = new Button { Style = S("Primary"), MinWidth = 170, MinHeight = 44, FontSize = 15 }; recBig.Click += delegate { if (rec == null && !recBusy && recCount == null) PickAndRecord(); else Act("act:rec"); }; recPauseBtn = new Button { MinWidth = 120, MinHeight = 44, Margin = new Thickness(8, 0, 0, 0) }; recPauseBtn.Click += delegate { Act("act:pause"); }; // the shortcut starts at once with the last choice
            // While recording, the shared screen fills the whole record box
            recPrevImg = new Image { Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight }; RenderOptions.SetBitmapScalingMode(recPrevImg, BitmapScalingMode.Fant);
            recPrev = new Cut { CornerRadius = new CornerRadius(12), ClipChild = true, Background = Brushes.Black, Child = recPrevImg, Visibility = Visibility.Collapsed };
            recSrc = SourcePicker(); var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; mid.Children.Add(recState); mid.Children.Add(recTime);
            recMid = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 6, 14, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = mid };
            var stage = new Grid { MinHeight = 340 }; stage.Children.Add(finder); stage.Children.Add(recPrev); stage.Children.Add(recMid);
            // The bottom panel: start, pause and what goes into the recording
            Action ch = delegate { Dirty(); };
            var bar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center }; bar.Children.Add(recBig); bar.Children.Add(recPauseBtn);
            recBig.Margin = new Thickness(0, 4, 0, 4); recPauseBtn.Margin = new Thickness(8, 4, 0, 4); // room between rows when the toggles wrap
            // after start and pause, four switches in two columns: the sound of the computer and the microphone, then the mouse and Jesse Mode itself
            var tg = new Grid { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); tg.RowDefinitions.Add(new RowDefinition()); tg.RowDefinitions.Add(new RowDefinition());
            var sw = new[] { Tick(L.T("تسجيل صوت الجهاز واللعبة"), st.Rec.Game, delegate(bool x) { st.Rec.Game = x; ch(); }), Tick(L.T("تسجيل المايك"), st.Rec.Mic, delegate(bool x) { st.Rec.Mic = x; ch(); }), Tick(L.T("إظهار مؤشر الفأرة"), st.Rec.Cursor, delegate(bool x) { st.Rec.Cursor = x; ch(); }), Tick(L.T("إظهار Jesse Mode في التسجيل"), st.Rec.Own, delegate(bool x) { st.Rec.Own = x; ch(); CapFaces(); }) };
            for (int i = 0; i < sw.Length; i++) { sw[i].Margin = new Thickness(0, 3, 20, 3); sw[i].VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(sw[i], i / 2); Grid.SetRow(sw[i], i % 2); tg.Children.Add(sw[i]); }
            bar.Children.Add(tg);
            const string noRec = "لا توجد تسجيلات بعد. اضغط «ابدأ التسجيل»."; // a 9:16 clip from a recording, or edit one
            var recClip = BigButton("", "مقطع للنشر", delegate { ClipPicker("اختر تسجيلًا للمقطع", st.Rec.Folder("Recordings"), noRec, ClipDialog); }); 
            var recEdit = BigButton("", "تعديل", delegate { ClipPicker("اختر تسجيلًا للتعديل", st.Rec.Folder("Recordings"), noRec, EditDialog); }); recEdit.Margin = new Thickness(8, 0, 28, 0); // beside the round «؟» of the page, not under it
           
            // publish and edit stay together at the far end; only what is before them wraps when the window is narrow
            var ends = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) }; ends.Children.Add(recClip); ends.Children.Add(recEdit);
            var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(ends, 1); row.Children.Add(bar); row.Children.Add(ends);
            // pinned to the bottom of the page, like the buttons of the voice editor
            var panel = new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 4, 8, 12), Child = row };
            Grid.SetRow(panel, 1); F<Grid>("PgRecord").Children.Add(panel);
            one.Children.Add(Box(stage, 14));
            recInfo = delegate { }; // the size and space line was removed
            var v = Cell(one, 1, "الفيديو"); VideoRows(v, new StackPanel(), st.Rec, ch); v.Children.Add(Small("التغييرات تعمل من التسجيل التالي. المايك يُسجَّل كما يسمعه أصحابك."));
            recShelf = Shelf(p, "آخر التسجيلات", "لا توجد تسجيلات بعد. اضغط «ابدأ التسجيل».", delegate { return new[] { st.Rec.Folder("Recordings") }; }, DirButton(delegate { return st.Rec.Folder("Recordings"); }, delegate(string d) { st.Rec.Dir = d; }));
            recInfo(); CapFaces();
        }

        static readonly CrossSet[] CrossReady = {
            new CrossSet(), new CrossSet { Color = "#00E5FF", Length = 5, Gap = 2 }, new CrossSet { Color = "#FFFFFF", Length = 4, Gap = 3, DotOn = true }, new CrossSet { Style = "dot", Color = "#FF3B30", Dot = 6 },
            new CrossSet { Style = "t", Color = "#FFE600", Length = 9, Gap = 3 }, new CrossSet { Style = "x", Color = "#FF4DFF", Length = 8, Gap = 4 }, new CrossSet { Style = "circle", Color = "#00FF66", Length = 10, DotOn = true, Dot = 3 }, new CrossSet { Color = "#FF9500", Length = 10, Thick = 4, Gap = 6, Outline = 2 } };
        static Image CrossIcon(CrossSet s) { using (var b = CrossArt.Draw(s)) return new Image { Source = CrossArt.Wpf(b), Width = b.Width, Height = b.Height, Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        Button Tile(FrameworkElement art, string name, double size)
        {
            var b = new Button { Style = S("Round"), Width = size, Height = size, ToolTip = name, Margin = new Thickness(0, 0, 8, 8), Content = new Cut { Width = size, Height = size, CornerRadius = new CornerRadius(8), Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Child = art } }; AutomationProperties.SetName(b, name); return b;
        }
        void BuildCrossPage()
        {
            var c = st.Cross;
            var p = F<StackPanel>("CrossHost"); p.Children.Add(Title("Crosshair", "علامة تصويب في منتصف اللعبة. تظهر فوق الشاشة ولا تلمس اللعبة."));
            // On top: the picture of a range, with the crosshair at its real size over the middle target's head
            crossPic = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight }; RenderOptions.SetBitmapScalingMode(crossPic, BitmapScalingMode.NearestNeighbor);
            var range = new Image { Source = Splash.Img("range.jpg"), Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight };
            var view = new Grid { ClipToBounds = true, Height = 300 }; view.Children.Add(range); view.Children.Add(crossPic);
            p.Children.Add(new Cut { CornerRadius = new CornerRadius(14), BorderBrush = B("Line"), BorderThickness = new Thickness(1), ClipChild = true, Child = view, Margin = new Thickness(0, 14, 0, 10) });
            var note = Small("إذا لم تظهر داخل اللعبة، اختر «نافذة بلا حدود» من إعدادات اللعبة. بعض الألعاب تمنع هذه العلامات."); note.Margin = new Thickness(0, 0, 0, 14); p.Children.Add(note);
            var halves = Pair(p); // the colours, and beside them the sizes
            Action ch = delegate { ApplyCross(); Dirty(); }; Action<CrossSet> load = null;
            var sh = Card(halves[0], L.T("الشكل واللون"));
            sh.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("جاهزة للاستخدام"), Margin = new Thickness(0, 0, 0, 6) });
            var ready = sh; var set = new UniformGrid { Columns = 8, Margin = new Thickness(0, 0, -8, 4) }; int no = 1;
            foreach (var k in CrossReady) { var x = k; var b = Tile(CrossIcon(x), string.Format(L.T("شكل جاهز {0}"), no++), 64); b.Width = double.NaN; b.Height = 48; ((Cut)b.Content).Width = double.NaN; ((Cut)b.Content).Height = 48; b.HorizontalContentAlignment = HorizontalAlignment.Stretch; b.Click += delegate { load(x); }; set.Children.Add(b); } ready.Children.Add(set);

            string[] ids = { "cross", "dot", "t", "x", "circle" }, names = { L.T("علامة +"), L.T("نقطة"), L.T("حرف T"), L.T("علامة ×"), L.T("دائرة") };
            sh.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("الشكل"), Margin = new Thickness(0, 6, 0, 6) }); var kinds = new List<Button>(); var kindRow = new WrapPanel();
            Action styled = null; // the line picker follows the shape
            Action lit = delegate { for (int i = 0; i < ids.Length; i++) { var box = (Cut)kinds[i].Content; bool on = ids[i] == c.Style; box.Background = B(on ? "RedDark" : "Card"); box.BorderBrush = B(on ? "RedHi" : "Line"); } };
            for (int i = 0; i < ids.Length; i++) { string id = ids[i]; var b = Tile(CrossIcon(new CrossSet { Style = id, Color = "#FFFFFF", Outline = 1, Dot = 6, Length = id == "circle" ? 9 : 8 }), names[i], 52); b.Click += delegate { c.Style = id; lit(); if (styled != null) styled(); ch(); }; kinds.Add(b); kindRow.Children.Add(b); }
            sh.Children.Add(kindRow); lit();
            var cols = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; var hex = new TextBox { Width = 104, Height = 36, Padding = new Thickness(10, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center, Text = c.Color, MaxLength = 7, FlowDirection = FlowDirection.LeftToRight, VerticalAlignment = VerticalAlignment.Top, ToolTip = L.T("لون آخر") }; AutomationProperties.SetName(hex, L.T("لون آخر")); bool sync = false;
            hex.TextChanged += delegate { string s = hex.Text.Trim(); if (!sync && System.Text.RegularExpressions.Regex.IsMatch(s, "^#[0-9a-fA-F]{6}$")) { c.Color = s; ch(); } };
            foreach (var k in new[] { "#00FF66", "#FF3B30", "#00E5FF", "#FFE600", "#FF4DFF", "#FFFFFF", "#FF9500", "#3478FF" })
            {
                string col = k; var b = new Button { Style = S("Round"), Width = 34, Height = 34, Margin = new Thickness(0, 0, 6, 6), ToolTip = col, Content = new System.Windows.Shapes.Ellipse { Width = 28, Height = 28, Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(col)), Stroke = Brushes.Black, StrokeThickness = 1 } }; AutomationProperties.SetName(b, col);
                b.Click += delegate { hex.Text = col; }; cols.Children.Add(b);
            }
            var wheel = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) }; for (int i = 0; i <= 6; i++) wheel.GradientStops.Add(new GradientStop(Hsv(i * 60, 0.85, 1), i / 6.0));
            var plus = new Grid { Width = 28, Height = 28 }; plus.Children.Add(new System.Windows.Shapes.Ellipse { Fill = wheel, Stroke = Brushes.Black, StrokeThickness = 1 });
            plus.Children.Add(new TextBlock { Text = "+", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -3, 0, 0), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.9 } });
            var any = new Button { Style = S("Round"), Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 6), ToolTip = L.T("لون مخصص"), Content = plus }; AutomationProperties.SetName(any, L.T("لون مخصص"));
            any.Click += delegate { PickColor(c.Color, delegate(string x) { hex.Text = x; }); }; cols.Children.Add(any);
            cols.Children.Add(hex); sh.Children.Add(cols);
            Func<double, string> px = delegate(double d) { return d.ToString("0") + " px"; }; var bars = new List<KeyValuePair<Slider, Func<double>>>();
            Action<Panel, string, double, double, Func<double>, Action<double>, Func<double, string>> bar = delegate(Panel q, string n, double lo, double hi, Func<double> g, Action<double> s, Func<double, string> f) { bars.Add(new KeyValuePair<Slider, Func<double>>(BarUnder(q, L.T(n), lo, hi, g(), f, delegate(double d) { if (sync) return; s(d); ch(); }), g)); };
            bar(sh, "الوضوح", 10, 100, delegate { return c.Opacity; }, delegate(double d) { c.Opacity = d; }, delegate(double d) { return d.ToString("0") + "%"; });
            // on and off, under the colours card and as wide as it
            crossBtn = new Button { MinHeight = 46, FontSize = 15, Margin = ((FrameworkElement)halves[0].Children[0]).Margin }; crossBtn.Click += delegate { Act("act:cross"); }; halves[0].Children.Add(crossBtn);
            var dims = Card(halves[1], L.T("الحجم والأبعاد")); var z = new[] { dims, dims };
            // all the lines together, or one of the four on its own (the + and T shapes)
            int side = 0; Action armFace = null;
            var armBox = new StackPanel(); armBox.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("الخط الذي تعدّله"), Margin = new Thickness(0, 0, 0, 6) });
            var armSeg = Seg(new[] { L.T("الكل"), L.T("أعلى"), L.T("أسفل"), L.T("يمين"), L.T("يسار") }, 0, delegate(int i) { side = i; armFace(); }); armBox.Children.Add(armSeg); dims.Children.Add(armBox);
            var armBtns = (WrapPanel)((Border)armSeg).Child;
            var armShow = Tick(L.T("إظهار هذا الخط"), true, delegate(bool b) { var a = c.Arm(side, true); if (a != null) { a.Off = !b; armFace(); ch(); } }); armShow.Margin = new Thickness(0, 10, 0, 0); armBox.Children.Add(armShow);
            var armBack = new Button { Content = L.T("اجعله مثل البقية"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) }; armBox.Children.Add(armBack);
            Func<Func<CrossArm, double>, double, double> of = delegate(Func<CrossArm, double> get, double shared) { var a = c.Arm(side, false); return a == null ? shared : get(a); };
            Action<Action<CrossArm>, Action> put = delegate(Action<CrossArm> one, Action shared) { if (side == 0) { shared(); for (int i = 1; i <= 4; i++) { var a = c.Arm(i, false); if (a != null) one(a); } } else { one(c.Arm(side, true)); armBack.Visibility = Visibility.Visible; } };
            bar(z[0], "الطول", 0, 80, delegate { return of(delegate(CrossArm a) { return a.Length; }, c.Length); }, delegate(double d) { put(delegate(CrossArm a) { a.Length = d; }, delegate { c.Length = d; }); }, px);
            bar(z[1], "السماكة", 1, 20, delegate { return of(delegate(CrossArm a) { return a.Thick; }, c.Thick); }, delegate(double d) { put(delegate(CrossArm a) { a.Thick = d; }, delegate { c.Thick = d; }); }, px);
            bar(z[0], "الفراغ في الوسط", 0, 50, delegate { return of(delegate(CrossArm a) { return a.Gap; }, c.Gap); }, delegate(double d) { put(delegate(CrossArm a) { a.Gap = d; }, delegate { c.Gap = d; }); }, px);
            armFace = delegate
            {
                bool lines = c.Style == "cross" || c.Style == "t"; armBox.Visibility = lines ? Visibility.Visible : Visibility.Collapsed;
                ((UIElement)armBtns.Children[1]).Visibility = c.Style == "t" ? Visibility.Collapsed : Visibility.Visible;
                if (!lines || (c.Style == "t" && side == 1)) { side = 0; ((RadioButton)armBtns.Children[0]).IsChecked = true; }
                var arm = c.Arm(side, false); armShow.Visibility = side == 0 ? Visibility.Collapsed : Visibility.Visible; armShow.IsChecked = arm == null || !arm.Off;
                armBack.Visibility = side > 0 && arm != null ? Visibility.Visible : Visibility.Collapsed;
                sync = true; foreach (var b in bars) b.Key.Value = b.Value(); sync = false;
            };
            armBack.Click += delegate { c.SetArm(side, null); armFace(); ch(); };
                        bar(z[1], "الحد الأسود", 0, 6, delegate { return c.Outline; }, delegate(double d) { c.Outline = (int)d; }, px); bar(z[1], "الدوران", 0, 360, delegate { return c.Turn; }, delegate(double d) { c.Turn = Math.Round(d); }, delegate(double d) { return d.ToString("0") + "°"; }); bar(z[0], "حجم النقطة", 1, 40, delegate { return c.Dot; }, delegate(double d) { c.Dot = d; }, px); var dt = Tick(L.T("نقطة في الوسط"), c.DotOn, delegate(bool b) { c.DotOn = b; ch(); }); dt.Margin = new Thickness(0, 12, 0, 0); z[1].Children.Add(dt);
            styled = armFace; armFace();
            var pos = Card(p, L.T("المكان")); var where = Seg(new[] { L.T("وسط نافذة اللعبة"), L.T("وسط الشاشة") }, c.InGame ? 0 : 1, delegate(int i) { c.InGame = i == 0; ch(); }); pos.Children.Add(where); var pp = Pair(pos);
            bar(pp[0], "يسار / يمين", -200, 200, delegate { return c.X; }, delegate(double d) { c.X = d; }, px); bar(pp[1], "أعلى / أسفل", -200, 200, delegate { return c.Y; }, delegate(double d) { c.Y = d; }, px);
            // A ready shape keeps the place the user chose
            load = delegate(CrossSet n)
            {
                bool on = c.On, inGame = c.InGame; double x = c.X, y = c.Y; c.Take(n); c.On = on; c.InGame = inGame; c.X = x; c.Y = y;
                sync = true; foreach (var b in bars) b.Key.Value = b.Value(); hex.Text = c.Color; sync = false; dt.IsChecked = c.DotOn; lit(); armFace(); ch();
            };
            var rs = new Button { Content = L.T("استرجاع الافتراضي"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) }; rs.Click += delegate { c.X = c.Y = 0; ((RadioButton)((WrapPanel)((Border)where).Child).Children[0]).IsChecked = true; load(new CrossSet()); }; pos.Children.Add(rs);
        }
    }
}
