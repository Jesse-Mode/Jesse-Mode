using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // Moments, screen recording, the crosshair and the floating logo
    partial class MainUi
    {
        // Moments follow the games: the picture is kept only while a game that is switched on is in front (and for a minute and a half after it)
        readonly DispatcherTimer gameT = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; string curGame = ""; long gameSeen = -1; int gameSave; Action gamesRefresh = delegate { };
        bool Gate() { return GameBook.Open(st, curGame, gameSeen, Clock.Now / 10000000); }
        void GameTick()
        {
            string g = Foreground.Game(); if (g != "" && GameBook.Ignored(st, g)) g = ""; long now = Clock.Now / 10000000; bool was = Gate();
            if (g != "") { curGame = g; gameSeen = now; bool fresh = GameBook.Rec(st, g, false) == null; var gr = GameBook.Rec(st, g, true); if (gr.Where == "") gr.Where = Foreground.PathOf(); GameBook.Played(st, g, 3); if (rep != null) rep.Judge.Off = gr.Off(); if (fresh || ++gameSave >= 10) { gameSave = 0; Dirty(); if (fresh) gamesRefresh(); } } else curGame = "";
            if (Gate() != was) ApplyReplay();
        }
        ScreenCap scr; RecordSink rec; ReplaySink rep; bool recBusy, repBusy, repAgain, clipBusy; CrossWindow cross; Bubble bubble; readonly Notice notice = new Notice();
        readonly DispatcherTimer capT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) }, repT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        readonly List<Action> keyHosts = new List<Action>();
        void Ui(Action a) { w.Dispatcher.BeginInvoke(a); }
        // Something went wrong: always told, where the player can see it
        void Say(string icon, string s) { if (exiting) return; if (w.IsVisible && w.WindowState != WindowState.Minimized && w.IsActive) ShowToast(s); else { int i = s.IndexOf(": "); notice.Show(icon, i < 0 ? s : s.Substring(0, i), i < 0 ? "" : s.Substring(i + 2)); } }
        // Recording, clips and screenshots: the user can turn these off
        void Tell(string icon, string head, string more, string chime) { if (exiting) return; Chime.Play(chime); if (st.Notices) notice.Show(icon, head, more); }
        static string Ltr(string s) { return "‎" + s; }
        static string Stamp() { return DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture); }
        const string GRec = "", GStop = "", GPause = "", GPlay = "", GMic = "", GMicOff = "", GPower = "", GShot = "", GHide = "", GClip = "";

        void BuildCapture()
        {
            ScreenCap.Program_Log = Program.Log; ReplayStore.Sweep(); scr = new ScreenCap(eng);
            BuildMomentsPage(); BuildRecordPage(); BuildCrossPage(); BuildLibraryPage(); BuildHearPage();
            bubble = new Bubble(BubbleItems, Act, st.BubbleY); bubble.Size = st.BubbleSize / 100; bubble.Opened = ShowWindow; bubble.Moved = delegate { st.BubbleY = bubble.Y; Dirty(); };
            w.StateChanged += delegate { bubbleForce = false; Ui(BubbleShow); }; w.IsVisibleChanged += delegate { bubbleForce = false; Ui(BubbleShow); };
            WireBubble(); BuildNowPlaying(); capT.Tick += delegate { if (!Seen) return; CapTick(); heat.Push(rep != null && rep.InGame && st.MomWatch ? Math.Max(0, Math.Min(1, rep.Judge.Score / rep.Judge.Threshold)) : 0); }; capT.Start(); repT.Tick += delegate { repT.Stop(); ApplyReplay(); }; gameT.Tick += delegate { GameTick(); }; gameT.Start();
        }
        void StartCapture() { foreach (var k in keyHosts) k(); ApplyHear(); ApplyReplay(); ApplyCross(); Ui(BubbleShow); }
        void StopCapture() { RecCountStop(false); StopHear(); capT.Stop(); gameT.Stop(); repT.Stop(); if (cross != null) cross.Dispose(); bubble.Close(); notice.Close(); StopNowPlaying(); scr.Dispose(); }

        bool CapAct(string a)
        {
            if (a == "act:rec") { if (recCount != null) RecCountStop(true); else if (rec == null) RecCount(); else RecStop(); }
            else if (a == "act:pause") RecPause();
            else if (a == "act:clip") SaveMoment(false);
            else if (a == "act:moments") { st.MomOn = !st.MomOn; SaveNow(); ApplyReplay(); CapFaces(); Say(GClip, st.MomOn ? L.T("المقتطفات تعمل الآن") : L.T("توقفت المقتطفات")); }
            else if (a == "act:shot") Shot();
            else if (a == "act:cross") { st.Cross.On = !st.Cross.On; ApplyCross(); Dirty(); }
            else if (a == "act:bubble") BubbleFlip();
            else return false;
            return true;
        }

        // ---------- screen recording ----------
        ScrollViewer recPickHost;
        // What to record, chosen in a window over the page: a program, the whole screen, or the camera
        void PickAndRecord()
        {
            var p = OpenOverlay(L.T("ماذا تريد أن تسجّل؟")); var body = F<StackPanel>("OverlayBody"); body.Width = Math.Min(980, Math.Max(430, w.ActualWidth - 220));
            recPickHost = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(260, w.ActualHeight - 300), Content = recSrc, Margin = new Thickness(0, 0, 0, 12) }; p.Children.Add(recPickHost);
            Buttons(p, L.T("ابدأ التسجيل"), delegate { CloseOverlay(); RecCount(); }, L.T("إلغاء"), CloseOverlay);
        }
        // Recording starts 3 seconds after the user asks, so the player is ready. Asking again in that time cancels it.
        DispatcherTimer recCount; int recLeft;
        void RecCount()
        {
            if (recBusy || rec != null || recCount != null) return;
            recLeft = 3; recCount = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            Action show = delegate { if (!exiting) notice.Show(GRec, L.T("يبدأ التسجيل بعد ") + recLeft, KeyHint("act:rec", "للإلغاء اضغط")); }; // shown even when the user turned notices off: it is part of starting
            recCount.Tick += delegate
            {
                recLeft--; if (recLeft > 0) { show(); CapFaces(); return; }
                RecCountStop(false); RecStart();
            };
            show(); recCount.Start(); CapFaces();
        }
        void RecCountStop(bool told)
        {
            if (recCount == null) return; recCount.Stop(); recCount = null; CapFaces();
            if (told && !exiting) notice.Show(GStop, L.T("أُلغي التسجيل"), "");
        }
        void RecStart()
        {
            if (recBusy) return; IntPtr hw = IntPtr.Zero; string what = "";
            if (st.RecApp && !st.CamAlone)
            {
                var it = Wins.Find(st.RecExe, st.RecTitle); if (it == null) { Say(GStop, L.T("تعذّر التسجيل: التطبيق الذي اخترته ليس مفتوحًا. افتحه أو اختر غيره.")); return; }
                hw = it.H; what = it.Title;
            }
            // The camera, alone or on top of the screen
            CamFeed cam = null; bool alone = st.CamAlone, owned = false;
            if (alone || st.CamOn)
            {
                var cl = Cams.List(); var c = cl.FirstOrDefault(x => x.Id == st.CamId) ?? cl.FirstOrDefault();
                if (c == null) { if (alone) { Say(GStop, L.T("تعذّر التسجيل: لا توجد كاميرا متصلة.")); return; } }
                else
                {
                    try { cam = CamFeed.Use(c.Id); st.CamId = c.Id; }
                    catch (Exception e) { Say(GStop, L.T("تعذّر تشغيل الكاميرا: ") + e.Message); return; }
                }
            }
            recBusy = true; CapFaces(); string path = Path.Combine(st.Rec.Folder("Recordings"), "JesseMode " + Stamp() + ".mp4"); var set = Pro.Cap(st.Rec, Pro.On); // without Pro: at most 720p, 60 FPS
            float cx = (float)st.CamX, cy = (float)st.CamY, cs = (float)st.CamS;
            scr.Add(delegate(Gpu g) { owned = true; var k = new RecordSink(scr, g, set, path, hw, cam, alone && cam != null); k.CamX = cx; k.CamY = cy; k.CamS = cs; k.Preview = RecPeek; return k; },
                delegate(VideoSink s) { s.Failed = delegate(string e) { Ui(delegate { rec = null; recBusy = false; CapFaces(); Say(GStop, L.T("توقف التسجيل: ") + e); }); }; Ui(delegate { recBusy = false; rec = (RecordSink)s; CapFaces(); Tell(GRec, L.T("بدأ التسجيل"), what != "" ? what : KeyHint("act:rec", "لإنهائه اضغط"), "rec"); }); },
                delegate(string e) { if (!owned && cam != null) CamFeed.Done(cam); Ui(delegate { recBusy = false; CapFaces(); Say(GStop, L.T("تعذّر التسجيل: ") + e); }); }); // the recording frees the camera once it was made
        }
        void RecStop()
        {
            if (recBusy || rec == null) return; var r = rec; rec = null; recBusy = true; CapFaces(); bool bad = false; r.Failed = delegate(string e) { bad = true; Ui(delegate { Say(GStop, L.T("تعذّر حفظ التسجيل: ") + e); }); };
            scr.Remove(r, delegate { Ui(delegate { recBusy = false; CapFaces(); if (!bad) Tell(GStop, L.T("انتهى التسجيل وحُفظ"), Ltr(Path.GetFileName(r.Path_)), "stop"); Shelves(); }); });
        }
        void RecPause() { if (rec == null) return; rec.Paused = !rec.Paused; CapFaces(); Tell(rec.Paused ? GPause : GPlay, rec.Paused ? L.T("التسجيل متوقف مؤقتًا") : L.T("استمر التسجيل"), rec.Paused ? KeyHint("act:pause", "للمتابعة اضغط") : "", rec.Paused ? "pause" : "play"); }

        // ---------- moments ----------
        // Keeps the last minutes ready, if the user wants it
        void ApplyReplay()
        {
            if (repBusy || clipBusy) { repAgain = true; return; }
            repAgain = false; repBusy = true; var old = rep; rep = null; bool on = st.MomOn && Gate();
            Action start = delegate
            {
                if (!on) { Ui(RepDone); return; }
                var set = Pro.Cap(st.Mom, Pro.On); double sec = st.MomSec + 12, sens = st.MomSens;
                scr.Add(delegate(Gpu g) { return new ReplaySink(scr, g, set, sec, sens); },
                    delegate(VideoSink s)
                    {
                        var r = (ReplaySink)s; r.Watch = st.MomWatch; r.Found = delegate { Ui(delegate { SaveMoment(true); }); };
                        r.Failed = delegate(string e) { Ui(delegate { if (rep == r) rep = null; CapFaces(); Say(GClip, L.T("توقفت المقتطفات: ") + e); }); };
                        Ui(delegate { rep = r; RepDone(); });
                    },
                    delegate(string e) { Ui(delegate { RepDone(); Say(GClip, L.T("تعذّر تشغيل المقتطفات: ") + e); }); });
            };
            if (old != null) scr.Remove(old, start); else start();
        }
        void RepDone() { repBusy = false; CapFaces(); if (repAgain) ApplyReplay(); }
        void ReplayChanged() { Dirty(); repT.Stop(); repT.Start(); }
        void SaveMoment(bool auto)
        {
            if (rep == null) { if (!auto) Say(GClip, st.MomOn && !Gate() ? L.T("المقتطفات تعمل داخل الألعاب المفعّلة. ادخل لعبة أولًا.") : L.T("شغّل المقتطفات أولًا من صفحتها.")); return; }
            if (clipBusy) { if (!auto) Say(GClip, L.T("لقطة سابقة تُحفظ الآن.")); return; }
            clipBusy = true; var r = rep; long at = r.Now, from = at - (long)(st.MomSec * 1e7); string path = Path.Combine(st.Mom.Folder("Moments"), "Moment " + Stamp() + ".mp4"); CapFaces();
            // One message, right away: the clip keeps recording 5 more seconds quietly and is saved without a second message
            Tell(GClip, L.T("حُفظت اللقطة"), Ltr(Path.GetFileName(path)), "saved");
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
            t.Tick += delegate
            {
                t.Stop();
                Task.Factory.StartNew(delegate
                {
                    string err = null; try { r.Store.Export(from, at + 50000000, path); } catch (Exception e) { Program.Log(e); err = e.Message; Remove(path); }
                    Ui(delegate { clipBusy = false; CapFaces(); Shelves(); if (err != null) Say(GClip, L.T("تعذّر حفظ اللقطة: ") + err); if (repAgain) ApplyReplay(); });
                });
            };
            t.Start();
        }
        string ShotFolder() { return st.ShotDir != "" ? st.ShotDir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "JesseMode"); }
        void Shot()
        {
            string path = Path.Combine(ShotFolder(), "JesseMode " + Stamp() + (st.ShotFormat == 0 ? ".png" : ".jpg"));
            scr.Shot(path, st.ShotFormat, false, delegate(string e) { Ui(delegate { Shelves(); if (e == null) Tell(GShot, L.T("صُوّرت الشاشة"), Ltr(Path.GetFileName(path)), "shot"); else Say(GShot, L.T("تعذّر حفظ الصورة: ") + e); }); });
        }

        // ---------- crosshair ----------
        Image crossPic; Button crossBtn;
        void ApplyCross()
        {
            if (st.Cross.On) { if (cross == null) cross = new CrossWindow(); cross.Apply(st.Cross); } else if (cross != null) cross.Off();
            using (var b = CrossArt.Draw(st.Cross)) { crossPic.Source = CrossArt.Wpf(b); crossPic.Width = b.Width; crossPic.Height = b.Height; }
            crossBtn.Content = st.Cross.On ? L.T("إخفاء التصويب") : L.T("إظهار التصويب"); Lit(crossBtn, st.Cross.On);
        }

        // ---------- floating logo ----------
        readonly DispatcherTimer bubbleDemo = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        // In the settings: the icon shows itself for a moment while its size changes
        void WireBubble()
        {
            Check("CkBubble", st.Bubble, delegate(bool b) { st.Bubble = b; bubbleForce = false; BubbleShow(); });
            Check("CkNowPlaying", !st.NoNowPlaying, delegate(bool b) { st.NoNowPlaying = !b; ApplyNowPlaying(); });
            Check("CkNotice", st.Notices, delegate(bool b) { st.Notices = b; if (b) Tell(GRec, L.T("الإشعارات تعمل"), L.T("ستظهر هنا."), ""); });
            Chime.Enabled = st.Chimes; Chime.Volume(st.ChimeVol); Check("CkChime", st.Chimes, delegate(bool b) { st.Chimes = Chime.Enabled = b; if (b) Chime.Play("mic-on"); });
            Slide("SlChime", "LbChime", st.ChimeVol, delegate(double d) { st.ChimeVol = d; Chime.Volume(d); }); F<Slider>("SlChime").PreviewMouseLeftButtonUp += delegate { Chime.Play("mic-on"); };
            Slide("SlBubble", "LbBubble", st.BubbleSize, delegate(double d) { st.BubbleSize = d; bubble.Size = d / 100; bubbleDemo.Stop(); bubbleDemo.Start(); BubbleShow(); });
            bubbleDemo.Tick += delegate { bubbleDemo.Stop(); BubbleShow(); };
            BuildBubbleHelp();
        }
        // A «?» under Settings while the small icon is turned off: it says how to bring the icon back
        Button bubbleHelp;
        void BuildBubbleHelp()
        {
            var face = new Grid { Width = 48, Height = 48, Background = Brushes.Transparent };
            var back = new Border { CornerRadius = new CornerRadius(14), Background = Brushes.Transparent }; face.Children.Add(back);
            var ring = new System.Windows.Shapes.Ellipse { Width = 24, Height = 24, Stroke = B("Dim"), StrokeThickness = 1.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; face.Children.Add(ring);
            var q = new TextBlock { Text = "?", FontSize = 14, FontWeight = FontWeights.Bold, Foreground = B("Dim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 0, 1) }; face.Children.Add(q);
            var b = new Button { Content = face, Width = 48, Height = 48, Margin = new Thickness(0, 5, 0, 5), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = L.T("أين الأيقونة الصغيرة؟"), Focusable = true };
            b.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            b.MouseEnter += delegate { back.Background = B("Card"); ring.Stroke = q.Foreground = B("Text"); }; b.MouseLeave += delegate { back.Background = Brushes.Transparent; ring.Stroke = q.Foreground = B("Dim"); };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T("أين الأيقونة الصغيرة؟")); DockPanel.SetDock(b, Dock.Top);
            b.Click += delegate { BubbleHelpTell(); };
            var nav = F<RadioButton>("NavSettings"); var dock = (DockPanel)nav.Parent; dock.Children.Insert(dock.Children.IndexOf(nav) + 1, b); bubbleHelp = b; BubbleHelpFace();
        }
        void BubbleHelpTell()
        {
            var p = OpenOverlay(L.T("الأيقونة الصغيرة مخفية")); string k = hotFailed.Contains("act:bubble") ? "" : KeyText("act:bubble");
            p.Children.Add(Note(k == "" ? L.T("أخفيت الأيقونة الصغيرة التي تظهر يسار الشاشة. لإظهارها مرة أخرى اضغط «أظهرها الآن»، أو فعّلها من الإعدادات.") : L.T("أخفيت الأيقونة الصغيرة التي تظهر يسار الشاشة. لإظهارها مرة أخرى اضغط الاختصار:"), S("Sub")));
            if (k != "")
            {
                var keys = new WrapPanel { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 16) };
                foreach (var part in k.Split(new[] { " + " }, StringSplitOptions.None))
                    keys.Children.Add(new Border { Background = B("Card"), BorderBrush = B("Line"), BorderThickness = new Thickness(1, 1, 1, 2.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4), Margin = new Thickness(0, 0, 6, 0), Child = new TextBlock { Text = part, FontSize = 15, FontWeight = FontWeights.SemiBold } });
                p.Children.Add(keys);
            }
            Buttons(p, L.T("أظهرها الآن"), delegate { CloseOverlay(); if (!bubble.Visible) BubbleFlip(); }, L.T("حسنًا"), CloseOverlay);
        }
        // Shown only while the icon is turned off; gone while it shows or is set to show
        void BubbleHelpFace() { if (bubbleHelp != null) bubbleHelp.Visibility = st.Bubble || (bubble != null && bubble.Visible) ? Visibility.Collapsed : Visibility.Visible; }
        // The shortcut, and the hide button of the icon itself. The shortcut also shows it while the program is open.
        bool bubbleForce;
        void BubbleFlip() { bool show = !bubble.Visible; bubbleDemo.Stop(); st.Bubble = show; bubbleForce = show; F<CheckBox>("CkBubble").IsChecked = show; BubbleShow(); Dirty(); }
        string KeyHint(string a, string s) { string k = hotFailed.Contains(a) ? "" : KeyText(a); return k == "" ? "" : L.T(s) + " " + Ltr(k); }
        void BubbleShow() { if (exiting) return; if (st.Bubble && (bubbleForce || bubbleDemo.IsEnabled || !w.IsVisible || w.WindowState == WindowState.Minimized)) bubble.Show(); else bubble.Hide(); BubbleHelpFace(); }
        List<Bubble.Item> BubbleItems()
        {
            bool on = rec != null, p = on && rec.Paused;
            string back = KeyHint("act:bubble", "لإعادتها اضغط"); if (back == "") back = L.T("لإعادتها افتح الإعدادات");
            return new List<Bubble.Item> {
                new Bubble.Item { Id = "act:rec", Show = true, On = on, Glyph = on ? GStop : GRec, Tip = on ? L.T("إنهاء التسجيل") : L.T("تسجيل الشاشة") },
                new Bubble.Item { Id = "act:pause", Show = on, On = p, Glyph = p ? GPlay : GPause, Tip = p ? L.T("متابعة التسجيل") : L.T("إيقاف مؤقت") },
                new Bubble.Item { Id = "act:mute", Show = true, On = !eng.Muted, Glyph = eng.Muted ? GMicOff : GMic, Tip = eng.Muted ? L.T("تشغيل المايك") : L.T("إيقاف المايك") },
                new Bubble.Item { Id = "act:toggle", Show = true, On = st.VoiceOn, Glyph = GPower, Tip = st.VoiceOn ? L.T("إيقاف معدل الصوت") : L.T("تشغيل معدل الصوت") },
                new Bubble.Item { Id = "act:cross", Show = true, On = st.Cross.On, Shape = Bubble.Aim, Tip = st.Cross.On ? L.T("إخفاء التصويب") : L.T("إظهار التصويب") },
                new Bubble.Item { Id = "act:noise", Show = true, On = st.NoiseOn, Shape = Bubble.Noise, Tip = st.NoiseOn ? L.T("إيقاف الضوضاء البيضاء") : L.T("تشغيل الضوضاء البيضاء") },
                new Bubble.Item { Id = "act:bubble", Show = true, Glyph = GHide, Tip = L.T("إخفاء") + "\n" + back } };
        }

        // ---------- pages ----------
        Button recBig, recPauseBtn; CheckBox momSwitch; TextBlock recTime, recState, momState;
        static string Span(long t) { var s = TimeSpan.FromTicks(t); return s.ToString(s.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture); }
        void CapFaces()
        {
            if (recBig == null || momSwitch == null || exiting) return; bool on = rec != null;
            if (!on) { recPrev.Visibility = Visibility.Collapsed; recBmp = null; recPrevImg.Source = null; } RecMidFace(); recTime.FontSize = on ? 40 : 76;
            recBig.Content = recCount != null ? L.T("إلغاء العد") + " ‎" + recLeft : recBusy ? L.T("لحظة…") : on ? L.T("إنهاء التسجيل") : L.T("ابدأ التسجيل"); recBig.IsEnabled = !recBusy; recPauseBtn.IsEnabled = on; recPauseBtn.Content = on && rec.Paused ? L.T("متابعة التسجيل") : L.T("إيقاف مؤقت");
            momSwitch.IsChecked = st.MomOn;
            if (bubble != null) { bubble.Recording = on; if (bubble.Visible) bubble.Refresh(); }
            CapTick();
        }
        void CapTick()
        {
            if (recTime == null || momState == null) return;
            string t = Span(rec == null ? 0 : rec.Length); if (recTime.Text != t) recTime.Text = t; recTime.Foreground = rec != null && !rec.Paused ? B("RedHi") : recPrev.Visibility == Visibility.Visible ? Brushes.White : B("Text");
            recState.Text = rec == null ? L.T("جاهز للتسجيل") : rec.Paused ? L.T("التسجيل متوقف مؤقتًا") : L.T("يسجل الآن");
            momState.Text = !st.MomOn ? L.T("متوقفة الآن") : rep == null ? (!Gate() ? L.T("تنتظر لعبة") : L.T("لحظة…")) : clipBusy ? L.T("تُحفظ اللقطة…") : !st.MomWatch ? L.T("الاختصار جاهز. المراقبة متوقفة.") : rep.InGame ? L.T("تراقب لعبك الآن") : L.T("تنتظر أن تفتح لعبة بملء الشاشة");
            finder.Hot = rec != null && !rec.Paused;
            if (rec != null && !recBusy && rec.Win != null && rec.Win.Gone) { Say(GStop, L.T("أُغلق التطبيق الذي تسجله، فانتهى التسجيل.")); RecStop(); }
        }

        FrameworkElement Row(string label, FrameworkElement c)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 5) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) }); g.ColumnDefinitions.Add(new ColumnDefinition()); Grid.SetColumn(c, 1);
            g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 0) }); g.Children.Add(c); System.Windows.Automation.AutomationProperties.SetName(c, label); return g;
        }
        ComboBox Pick(string[] names, int at, Action<int> set) { var c = new ComboBox { Height = 36 }; foreach (var n in names) c.Items.Add(n); c.SelectedIndex = Math.Max(0, at); c.SelectionChanged += delegate { if (c.SelectedIndex >= 0) set(c.SelectedIndex); }; return c; }
        CheckBox Tick(string name, bool v, Action<bool> set) { var c = new CheckBox { Content = name, IsChecked = v }; c.Click += delegate { set(c.IsChecked == true); }; return c; }
        Slider Bar(Panel p, string name, double min, double max, double v, Func<double, string> show, Action<double> set)
        {
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) }); var t = Num(); Grid.SetColumn(t, 1); t.Text = show(v);
            var s = new Slider { Minimum = min, Maximum = max, Value = v, SmallChange = 1, LargeChange = Math.Max(1, (max - min) / 10), IsSnapToTickEnabled = true, TickFrequency = 1, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(s, name);
            s.ValueChanged += delegate { t.Text = show(s.Value); set(s.Value); }; g.Children.Add(s); g.Children.Add(t); p.Children.Add(Row(name, g)); return s;
        }
        class Owner : WF.IWin32Window { readonly IntPtr h; public Owner(IntPtr x) { h = x; } public IntPtr Handle { get { return h; } } }
        StackPanel Card(Panel p, string title) { var s = new StackPanel(); if (title != null) { var h = Head(title); h.Margin = new Thickness(0, 0, 0, 8); s.Children.Add(h); } p.Children.Add(Box(s, 18)); return s; }
        void KeyCard(Panel p, params string[] acts)
        {
            KeyRows(Card(p, L.T("الاختصارات")), acts);
        }
        void KeyRows(Panel s, params string[] acts)
        {
            var host = new StackPanel(); s.Children.Add(host);
            keyHosts.Add(delegate
            {
                host.Children.Clear();
                foreach (var x in acts)
                {
                    string act = x, k = KeyText(act); var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                    if (k != "") sp.Children.Add(new TextBlock { Text = k, FlowDirection = FlowDirection.LeftToRight, Foreground = B(hotFailed.Contains(act) ? "RedHi" : "Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
                    var b = new Button { Content = k == "" ? L.T("إنشاء اختصار") : L.T("تغيير الاختصار"), MinWidth = 130 }; System.Windows.Automation.AutomationProperties.SetName(b, b.Content + ": " + ActionName(act)); b.Click += delegate { GoKey(act); }; sp.Children.Add(b);
                    var g = new Grid { Margin = new Thickness(0, 4, 0, 4) }; g.Children.Add(new TextBlock { Text = ActionName(act), VerticalAlignment = VerticalAlignment.Center }); g.Children.Add(sp); host.Children.Add(g);
                }
            });
        }
        // Boxes that only show shortcuts: what it does, and its keys as key caps
        void KeyTiles(Panel host, params string[] acts)
        {
            keyHosts.Add(delegate
            {
                host.Children.Clear();
                foreach (var act in acts)
                {
                    var box = new StackPanel(); box.Children.Add(new TextBlock { Text = TileName(act), Style = S("Sub"), FontSize = 13, TextWrapping = TextWrapping.Wrap });
                    var keys = new WrapPanel { FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) }; string k = KeyText(act);
                    if (k == "") keys.Children.Add(new TextBlock { Text = L.T("بدون اختصار"), Foreground = B("Dim"), FontSize = 13.5, FlowDirection = Dir });
                    else foreach (var part in k.Split(new[] { " + " }, StringSplitOptions.None))
                            keys.Children.Add(new Border { Background = B("Card"), BorderBrush = B(hotFailed.Contains(act) ? "RedHi" : "Line"), BorderThickness = new Thickness(1, 1, 1, 2.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 5, 0), Child = new TextBlock { Text = part, FontSize = 13.5, FontWeight = FontWeights.SemiBold } });
                    box.Children.Add(keys);
                    var tile = new Border { Background = B("Bg"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 8, 0), Child = box };
                    System.Windows.Automation.AutomationProperties.SetName(tile, TileName(act) + ": " + (k == "" ? L.T("بدون اختصار") : k)); host.Children.Add(tile);
                }
            });
        }
        static string TileName(string act) { return act == "act:moments" ? L.T("تشغيل المقتطفات وإيقافها") : act == "act:clip" ? L.T("احفظ اللقطة الآن") : act == "act:shot" ? L.T("صوّر الشاشة") : act; }
        static StackPanel Line(params UIElement[] c) { var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) }; foreach (var x in c) s.Children.Add(x); return s; }
    }
}
