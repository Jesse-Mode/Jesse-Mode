using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // Last word: Jesse Mode keeps the last seconds of what the user hears. A shortcut or a button saves them as a bubble
    // that plays to the mic and the headphones like a reaction.
    partial class MainUi
    {
        HearRing hearRing; TextBlock hearState, hearHint; ProgressBar hearLevel; Button hearBtn, hearSaveBtn; WrapPanel hearGrid; FrameworkElement hearEmpty; TextBlock hearCount; Button hearClear, hearEditBtn, hearEditCancel; CheckBox hearMic; bool hearEdit; List<Heard> hearUndo;
        readonly Dictionary<string, Disc> hearDiscs = new Dictionary<string, Disc>(); bool hearBusy;
        readonly DispatcherTimer hearT = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        const int HeardMax = 100; // the oldest goes when there are more
        static string HeardId(Heard h) { return "heard:" + h.Id; }

        void BuildHearPage()
        {
            var p = F<StackPanel>("HearHost");
            p.Children.Add(Title(L.T("آخر كلمة"), "يبقي البرنامج آخر الثواني مما تسمعه: كلام أصحابك في الديسكورد أو في اللعبة. عندما يقول أحدهم شيئًا، اضغط الاختصار فيُحفظ هنا، وأعده متى شئت فيسمعه الجميع."));
            var one = Cols(p, 1.9, 1); var top = Cell(one, 0, null);
            hearState = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            // at the top: whether the saved voices go out with the mic (everyone with you hears them) or only to you
            hearMic = new CheckBox { Content = L.T("يسمعه من معك"), IsChecked = !st.HeardNoMic, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("عند تشغيل صوت محفوظ يخرج مع المايك، فيسمعه من معك في الديسكورد أو اللعبة. أوقفه لتسمعه أنت فقط.") };
            hearMic.Click += delegate { st.HeardNoMic = hearMic.IsChecked != true; SaveNow(); ShowToast(st.HeardNoMic ? L.T("الأصوات المحفوظة تسمعها أنت فقط") : L.T("الأصوات المحفوظة تخرج مع المايك")); };
            var sw = new DockPanel(); DockPanel.SetDock(hearMic, Dock.Right); sw.Children.Add(hearMic); sw.Children.Add(hearState); top.Children.Add(sw);
            hearHint = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap }; top.Children.Add(hearHint);
            hearLevel = new ProgressBar { Style = S("Meter"), Height = 8, Maximum = 1, Margin = new Thickness(0, 14, 0, 0), FlowDirection = FlowDirection.LeftToRight }; System.Windows.Automation.AutomationProperties.SetName(hearLevel, L.T("مستوى ما تسمعه")); top.Children.Add(hearLevel);
            hearBtn = new Button { MinWidth = 170, MinHeight = 42, FontSize = 15 }; hearBtn.Click += delegate { if (!Pro.On) { ProOffer(L.T("آخر كلمة")); return; } st.HearOn = !st.HearOn; SaveNow(); ApplyHear(); };
            hearSaveBtn = new Button { Style = S("Primary"), MinHeight = 42, MinWidth = 190, FontSize = 15, Margin = new Thickness(8, 0, 0, 0) }; hearSaveBtn.Click += delegate { HearSave(); };
            top.Children.Add(Line(hearBtn, hearSaveBtn));

            var m = Cell(one, 1, "ماذا يسمع البرنامج");
            m.Children.Add(Under(L.T("المصدر"), HearSource()));
            double[] secs = { 5, 10, 15, 20 }; int at = Array.IndexOf(secs, st.HearSec); if (at < 0) at = 1;
            m.Children.Add(Under(L.T("مدة المقطع"), Seg(secs.Select(x => x.ToString("0") + " " + L.T("ث")).ToArray(), at, delegate(int i) { st.HearSec = secs[i]; Dirty(); HearFace(); })));
            m.Children.Add(Small("لا يسمع البرنامج صوتك أنت ولا أصواته هو. ما يسمعه يبقى في الذاكرة فقط، ولا يُحفظ في ملف إلا عندما تضغط «احفظ»."));

            // its shortcuts are in the «?» at the bottom of the page

            var head = new Grid { Margin = new Thickness(0, 10, 8, 10) }; var hl = Row(new TextBlock { Style = S("H2"), Text = L.T("الأصوات المحفوظة"), Margin = new Thickness(0) }); hearCount = new TextBlock { Style = S("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 2, 0, 0) }; hl.Children.Add(hearCount); head.Children.Add(hl);
            hearClear = new Button { Style = S("Boxed"), Content = L.T("حذف الكل"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            hearClear.Click += delegate { Confirm(L.T("حذف كل الأصوات المحفوظة؟"), delegate { foreach (var h in st.HeardClips.ToList()) HeardDrop(h); hearEdit = false; RefreshHeard(); SaveNow(); }); };
            // edit mode, as in the reactions page: drag into a new order, × deletes
            hearEditBtn = new Button { MinWidth = 110 }; hearEditCancel = new Button { Content = L.T("إلغاء"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
            hearEditBtn.Click += delegate
            {
                if (!hearEdit) { hearUndo = st.HeardClips.ToList(); hearEdit = true; RefreshHeard(); Wiggle(hearGrid); return; }
                hearEdit = false; RefreshHeard(); SaveNow(); ShowToast(L.T("تم حفظ الترتيب"));
            };
            hearEditCancel.Click += delegate
            {
                hearEdit = false; if (hearUndo != null) { var keep = st.HeardClips.ToList(); st.HeardClips.Clear(); st.HeardClips.AddRange(hearUndo.Where(keep.Contains)); st.HeardClips.AddRange(keep.Where(x => !hearUndo.Contains(x))); }
                RefreshHeard();
            };
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            hearClear.Margin = new Thickness(0, 0, 8, 0); tools.Children.Add(hearClear); tools.Children.Add(hearEditCancel); tools.Children.Add(hearEditBtn); head.Children.Add(tools); p.Children.Add(head);
            hearGrid = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; p.Children.Add(hearGrid);
            WireDrag(hearGrid, delegate { return hearEdit; }, delegate(List<object> order) { var o = order.OfType<Heard>().ToList(); var rest = st.HeardClips.Where(x => !o.Contains(x)).ToList(); st.HeardClips.Clear(); st.HeardClips.AddRange(o); st.HeardClips.AddRange(rest); });
            var e = new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }; hearEmpty = e;
            p.Children.Add(e);
            hearT.Tick += delegate { HearTick(); }; RefreshHeard(); HearFace();
            // the live state only runs while the page is in sight
            F<RadioButton>("NavPlayers").Checked += delegate { HearFace(); }; w.IsVisibleChanged += delegate { HearFace(); }; w.StateChanged += delegate { HearFace(); };
            keyHosts.Add(delegate { HearFace(); RefreshHeard(); }); // the shortcut shown changes with the settings
            HearLock(); // without Pro: greyed, with a «احصل على Pro» bar
        }

        // Everything, or one program that is open now (Discord, a game…)
        ComboBox HearSource()
        {
            var c = new ComboBox { Height = 36 }; bool filling = false;
            Action fill = delegate
            {
                filling = true; c.Items.Clear(); c.Items.Add(L.T("كل ما تسمعه")); var names = new List<string>();
                try
                {
                    foreach (var pr in Process.GetProcesses())
                        using (pr) try { if (pr.MainWindowHandle != IntPtr.Zero && pr.Id != Process.GetCurrentProcess().Id && pr.ProcessName != "explorer" && pr.ProcessName != "ApplicationFrameHost" && pr.ProcessName != "TextInputHost") names.Add(pr.ProcessName); } catch (Exception) { }
                }
                catch (Exception) { }
                if (st.HearApp != "") names.Add(st.HearApp);
                foreach (var n in names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) c.Items.Add(n);
                c.SelectedIndex = st.HearApp == "" ? 0 : Math.Max(0, c.Items.IndexOf(c.Items.Cast<string>().FirstOrDefault(x => string.Equals(x, st.HearApp, StringComparison.OrdinalIgnoreCase))));
                filling = false;
            };
            fill(); c.DropDownOpened += delegate { string keep = st.HearApp; fill(); st.HearApp = keep; };
            c.SelectionChanged += delegate
            {
                if (filling || c.SelectedIndex < 0) return; string a = c.SelectedIndex == 0 ? "" : (string)c.SelectedItem;
                if (string.Equals(a, st.HearApp, StringComparison.OrdinalIgnoreCase)) return; st.HearApp = a; Dirty(); ApplyHear();
            };
            c.ToolTip = L.T("اختر Discord مثلًا ليُحفظ كلام أصحابك فقط بدون صوت اللعبة.");
            return c;
        }

        // Starts or stops listening as the settings say
        void ApplyHear()
        {
            var old = hearRing; hearRing = null; if (old != null) Task.Factory.StartNew(old.Dispose); // its thread may need a moment to end
            if (st.HearOn && !exiting && Pro.On) hearRing = new HearRing(st.HearApp); // a Pro feature
            HearFace();
        }
        void StopHear() { hearT.Stop(); var r = hearRing; hearRing = null; if (r != null) r.Dispose(); }

        bool HearAct(string a)
        {
            if ((a == "act:hear-save" || a == "act:hear-play") && !Pro.On) { ProLocked(L.T("آخر كلمة")); return true; }
            if (a == "act:hear-save") HearSave();
            else if (a == "act:hear-play")
            {
                var h = st.HeardClips.FirstOrDefault();
                if (h == null) Say(GClip, L.T("لا توجد أصوات محفوظة بعد."));
                else if (eng.PlayingIds().Contains(HeardId(h))) eng.StopSound(HeardId(h)); // press again to stop it
                else HearPlay(h);
            }
            else return false;
            return true;
        }

        // Saves the last seconds of what was heard as a new bubble
        void HearSave()
        {
            if (hearBusy) return;
            if (!st.HearOn || hearRing == null)
            {
                if (Seen && page == "Players") { st.HearOn = true; SaveNow(); ApplyHear(); ShowToast(L.T("بدأ الاستماع. من الآن يمكنك حفظ آخر الثواني.")); }
                else Say(GClip, L.T("آخر كلمة متوقف: شغّله من صفحته أولًا."));
                return;
            }
            var raw = hearRing.Last(st.HearSec); double secs = st.HearSec; hearBusy = true; HearFace();
            Task.Factory.StartNew(delegate
            {
                string err = null; Heard h = null; float[] d = HeardFiles.Trim(raw);
                if (d != null)
                    try
                    {
                        string id = "h" + Guid.NewGuid().ToString("N").Substring(0, 12); var now = DateTime.Now;
                        h = new Heard { Id = id, File = id + ".wav", When = now.Ticks, Sec = d.Length / 96000.0, Name = L.T("صوت") + " " + now.ToString("HH:mm", CultureInfo.InvariantCulture) };
                        HeardFiles.Save(HeardFiles.PathOf(h), d);
                    }
                    catch (Exception e) { err = e.Message; h = null; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    hearBusy = false; HearFace();
                    if (err != null) { Say(GClip, L.T("تعذّر حفظ الصوت: ") + err); return; }
                    if (h == null) { Say(GClip, string.Format(L.T("لم يُسمع أي صوت في آخر {0} ثوانٍ."), secs)); return; }
                    cache[HeardId(h)] = d; st.HeardClips.Insert(0, h);
                    while (st.HeardClips.Count > HeardMax) HeardDrop(st.HeardClips[st.HeardClips.Count - 1]);
                    SaveNow(); RefreshHeard(); Tell(GClip, L.T("حُفظ الصوت في آخر كلمة"), KeyHint("act:hear-play", "لإعادته اضغط"), "saved");
                    Disc dc; if (hearDiscs.TryGetValue(h.Id, out dc)) Fx.Pop(dc, 0.6);
                }));
            });
        }

        void HearPlay(Heard h)
        {
            if (st.SoundSolo) eng.StopSounds(); string id = HeardId(h); float[] data;
            if (cache.TryGetValue(id, out data)) { eng.PlayTo(id, data, (float)(h.Vol / 100), !st.HeardNoMic); return; }
            Task.Factory.StartNew(delegate
            {
                float[] d = null; string err = null;
                try { string f = HeardFiles.PathOf(h); if (!File.Exists(f)) throw new FileNotFoundException(L.T("ملف الصوت غير موجود")); d = Sound.Clip(Decoder.Load(f), h.TrimA, h.TrimB); } catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (err != null) { Say(GClip, h.Name + ": " + err); return; }
                    if (!st.HeardClips.Contains(h)) return; cache[id] = d; eng.PlayTo(id, d, (float)(h.Vol / 100), !st.HeardNoMic);
                }));
            });
        }

        // Removes it from the list and its file from the disk
        void HeardDrop(Heard h)
        {
            eng.StopSound(HeardId(h)); cache.Remove(HeardId(h)); st.HeardClips.Remove(h);
            try { File.Delete(HeardFiles.PathOf(h)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        void HeardVolume(Heard h)
        {
            var p = OpenOverlay(L.T("مستوى «") + h.Name + "»");
            var sl = new Slider { Minimum = 1, Maximum = 200, Value = h.Vol, SmallChange = 1, LargeChange = 10 }; var t = new TextBlock { Text = h.Vol.ToString("0") + "%", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            sl.ValueChanged += delegate { h.Vol = Math.Round(sl.Value); t.Text = h.Vol.ToString("0") + "%"; Dirty(); };
            p.Children.Add(sl); p.Children.Add(t);
            Buttons(p, L.T("تم"), CloseOverlay, L.T("تجربة"), delegate { eng.StopSound(HeardId(h)); HearPlay(h); });
        }
        void HeardTrim(Heard h)
        {
            string id = HeardId(h);
            TrimDialog(h.Name, id, h.Vol, h.TrimA, h.TrimB, delegate
            {
                string f = HeardFiles.PathOf(h); if (!File.Exists(f)) throw new FileNotFoundException(L.T("ملف الصوت غير موجود"));
                return Decoder.Load(f);
            }, delegate(double a, double b) { h.TrimA = a; h.TrimB = b; cache.Remove(id); eng.StopSound(id); });
        }

        void HeardRename(Heard h)
        {
            var p = OpenOverlay(L.T("تعديل الاسم"));
            var name = new TextBox { MaxLength = 40, Text = h.Name, Margin = new Thickness(0, 0, 0, 14) }; p.Children.Add(name);
            Action save = delegate { string n = name.Text.Trim(); if (n != "") h.Name = n; CloseOverlay(); RefreshHeard(); SaveNow(); };
            name.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; save(); } };
            Buttons(p, L.T("حفظ"), save, L.T("إلغاء"), CloseOverlay);
            name.Loaded += delegate { name.Focus(); name.SelectAll(); };
        }

        // The bubbles, newest first unless the user moved them. Click plays it, the wheel button stops it; in edit mode they drag and the × deletes.
        void RefreshHeard()
        {
            if (hearGrid == null) return; hearGrid.Children.Clear(); hearDiscs.Clear();
            bool first = true;
            foreach (var x in st.HeardClips)
            {
                var h = x; string id = HeardId(h);
                var c = Card(HeardPic(h), h.Name, h.Sec.ToString("0.0", CultureInfo.InvariantCulture) + " s" + (first && KeyText("act:hear-play") != "" ? "  ·  " + KeyText("act:hear-play") : ""), 116, CardSmall); first = false;
                c.ToolTip = h.Name + " — " + new DateTime(h.When).ToString("g", CultureInfo.CurrentCulture);
                c.Click += delegate { if (hearEdit) return; if (eng.PlayingIds().Contains(id)) eng.StopSound(id); else HearPlay(h); };
                c.PreviewMouseDown += delegate(object o, MouseButtonEventArgs e) { if (e.ChangedButton != MouseButton.Middle) return; e.Handled = true; eng.StopSound(id); };
                var menu = Menu(Item(L.T("مستوى الصوت"), delegate { HeardVolume(h); }), Item(L.T("قص الصوت"), delegate { HeardTrim(h); }), Item(L.T("تعديل الاسم"), delegate { HeardRename(h); }), Item(L.T("إيقاف"), delegate { eng.StopSound(id); }),
                    Item(L.T("أظهر الملف"), delegate { try { Process.Start("explorer.exe", "/select,\"" + HeardFiles.PathOf(h) + "\""); } catch (Exception) { } }), Item(L.T("حذف"), delegate { HeardDrop(h); RefreshHeard(); SaveNow(); }));
                var more = new Button { Style = S("Flat"), Content = "⋯", FontSize = 14, Padding = new Thickness(5, 0, 5, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, 0, 0), ToolTip = L.T("خيارات ") + h.Name };
                more.Click += delegate { menu.PlacementTarget = more; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
                if (hearEdit) { more.Content = "⠿"; more.IsHitTestVisible = false; more.Opacity = 0.7; more.ToolTip = null; c.Cursor = Cursors.SizeAll; c.ToolTip = L.T("اسحبه إلى مكانه الجديد"); }
                var host = new Grid { Tag = h }; host.Children.Add(c); host.Children.Add(more);
                if (hearEdit) host.Children.Add(DelBadge(h.Name, delegate { HeardDrop(h); RefreshHeard(); SaveNow(); })); // edit mode: × deletes it
                hearGrid.Children.Add(host);
                var dc = CardBody(c).Children[0] as Disc; if (dc != null) hearDiscs[h.Id] = dc;
            }
            int n = st.HeardClips.Count; hearCount.Text = n == 0 ? "" : "(" + n + ")"; if (n == 0) hearEdit = false;
            hearClear.Visibility = n == 0 || hearEdit ? Visibility.Collapsed : Visibility.Visible; hearEditBtn.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible; hearEditCancel.Visibility = hearEdit ? Visibility.Visible : Visibility.Collapsed;
            hearEditBtn.Content = hearEdit ? "✓  " + L.T("حفظ الترتيب") : "⇅  " + L.T("تعديل"); if (hearEdit) hearEditBtn.Style = S("Primary"); else hearEditBtn.ClearValue(FrameworkElement.StyleProperty);
            ((TextBlock)hearEmpty).Text = L.T("لا توجد أصوات محفوظة بعد. شغّل الاستماع، وعندما يقول أحدهم شيئًا اضغط «احفظ».");
            hearEmpty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // The bubble's picture: the shape of the voice, white on red
        static readonly Dictionary<string, ImageSource> heardPics = new Dictionary<string, ImageSource>();
        ImageSource HeardPic(Heard h)
        {
            ImageSource img; if (heardPics.TryGetValue(h.Id, out img)) return img;
            float[] shape = null; float[] d;
            if (cache.TryGetValue(HeardId(h), out d)) shape = HeardFiles.Shape(d, 15);
            else try { string f = HeardFiles.PathOf(h); if (File.Exists(f)) { d = Sound.Clip(Decoder.Load(f), h.TrimA, h.TrimB); cache[HeardId(h)] = d; shape = HeardFiles.Shape(d, 15); } } catch (Exception) { }
            var g = new DrawingGroup();
            var back = new LinearGradientBrush(Color.FromRgb(0xFF, 0x3A, 0x55), Color.FromRgb(0x9E, 0x00, 0x1C), 90); back.Freeze();
            g.Children.Add(new GeometryDrawing(back, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
            var bars = new GeometryGroup(); int k = shape == null ? 15 : shape.Length;
            for (int i = 0; i < k; i++)
            {
                double v = shape == null ? 0.3 + 0.5 * Math.Abs(Math.Sin(i * 1.3)) : Math.Max(0.08, shape[i]); double hgt = 8 + v * 46, x = 21 + i * 4;
                bars.Children.Add(new RectangleGeometry(new Rect(x, 50 - hgt / 2, 2.4, hgt), 1.2, 1.2));
            }
            g.Children.Add(new GeometryDrawing(Brushes.White, null, bars));
            img = new DrawingImage(g); img.Freeze(); heardPics[h.Id] = img; return img;
        }

        void HearFace()
        {
            if (hearState == null) return; string sec = st.HearSec.ToString("0");
            hearBtn.Content = st.HearOn ? L.T("إيقاف الاستماع") : L.T("تشغيل الاستماع"); Lit(hearBtn, st.HearOn);
            hearSaveBtn.Content = hearBusy ? L.T("لحظة…") : string.Format(L.T("احفظ آخر {0} ثوانٍ"), sec); hearSaveBtn.IsEnabled = !hearBusy && st.HearOn;
            string k = KeyText("act:hear-save");
            hearHint.Text = !st.HearOn ? L.T("شغّل الاستماع ليبقى البرنامج جاهزًا لحفظ آخر الثواني.") : k == "" ? L.T("اضغط «احفظ» بعد أن يقول أحدهم شيئًا.") : string.Format(L.T("اضغط {0} في أي وقت، حتى داخل اللعبة، ليُحفظ آخر {1} ثوانٍ."), "‎" + k + "‎", sec);
            if (Seen && page == "Players") hearT.Start(); HearTick();
        }
        void HearTick()
        {
            if (hearState == null) return;
            if (!Seen || page != "Players") { hearT.Stop(); return; }
            var r = hearRing; string app = st.HearApp == "" ? "" : st.HearApp;
            hearState.Text = !st.HearOn ? L.T("متوقف الآن") : r == null ? L.T("لحظة…") : r.Waiting ? string.Format(L.T("ينتظر أن تفتح {0}"), app) : r.Error != null && !r.Ready ? L.T("تعذّر الاستماع: ") + r.Error : !r.Ready ? L.T("لحظة…") : app == "" ? L.T("يستمع لما تسمعه الآن") : string.Format(L.T("يستمع إلى {0} الآن"), app);
            hearLevel.Value = r != null && r.Ready ? r.Level : 0;
            var on = eng.PlayingIds(); foreach (var h in st.HeardClips) { Disc dc; if (hearDiscs.TryGetValue(h.Id, out dc)) dc.On = on.Contains(HeardId(h)); }
        }
    }
}
