using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // The reactions page
    partial class MainUi
    {
        // ---------- sounds page ----------
        void WireSounds()
        {
            Check("CkSend", st.SendSounds, delegate(bool b) { st.SendSounds = b; }); Check("CkHear", st.HearSounds, delegate(bool b) { st.HearSounds = b; });
            Slide("SlSound", "LbSound", st.SoundVol, delegate(double d) { st.SoundVol = d; });
            F<Button>("AddSound").Click += delegate { SoundDialog(null, null); };
            Check("CkSolo", !st.SoundSolo, delegate(bool b) { st.SoundSolo = !b; if (!b) eng.StopSounds(); });
            F<Button>("BtnUnhide").Click += delegate { st.HiddenSounds.Clear(); LoadSounds(); if (soundEdit) soundUndo = sounds.ToList(); RefreshSounds(); F<Button>("BtnUnhide").Visibility = Visibility.Collapsed; SaveNow(); ShowLibrary(); ShowToast(L.T("رجعت الرياكشنات المحذوفة")); };
            WireSoundEdit(); SoundHelpRow();
        }
        // The long box at the bottom: what each click does
        void SoundHelpRow()
        {
            var p = F<WrapPanel>("SoundHelpRow");
            string[][] items = {
                new[] { "", L.T("الزر الأيسر: تشغيل الرياكشن الآن") },
                new[] { "", string.Format(L.T("الزر الأيمن: تشغيله بعد {0} ث"), st.DelaySec) },
                new[] { "", L.T("زر العجلة: إيقافه") },
                new[] { "", L.T("زر النقاط: المستوى والقص والاسم") },
                new[] { "", L.T("تعديل: الترتيب والحذف") },
                new[] { "", L.T("أضف رياكشن، أو اسحب ملفات الصوت إلى هنا") } };
            p.Children.Clear();
            foreach (var it in items)
            {
                var g = Glyph(it[0], 14); g.Foreground = B("RedHi"); g.Margin = new Thickness(0, 0, 8, 0);
                var r = Row(g, new TextBlock { Text = it[1], FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center }); r.Margin = new Thickness(0, 3, 26, 3); p.Children.Add(r);
            }
            // the box itself is hidden: the same explanation shows on the «?» next to the title
            var tip = string.Join("\n", items.Select(x => "•  " + x[1])); F<ContentControl>("SoundTip").ToolTip = tip; System.Windows.Automation.AutomationProperties.SetHelpText(F<ContentControl>("SoundTip"), tip);
        }
        void Check(string n, bool v, Action<bool> set) { var c = F<CheckBox>(n); c.IsChecked = v; RoutedEventHandler h = delegate { set(c.IsChecked == true); ApplyLevels(); Dirty(); }; c.Click += h; }
        void Slide(string n, string lb, double v, Action<double> set)
        {
            var s = F<Slider>(n); s.Value = v; var t = lb == null ? null : F<TextBlock>(lb); if (t != null) t.Text = v.ToString("0") + "%";
            s.SmallChange = 1; s.LargeChange = 10;
            s.ValueChanged += delegate { set(s.Value); if (t != null) t.Text = s.Value.ToString("0") + "%"; ApplyLevels(); Dirty(); };
        }

        void RefreshSounds()
        {
            var g = F<WrapPanel>("SoundGrid"); g.Children.Clear(); soundCards.Clear(); laterHosts.Clear();
            foreach (var s in sounds)
            {
                var snd = s; string id = s.Id;
                var c = Card(Pics.Of(s), s.Name, KeyText("sound:" + id), 116, CardSmall);
                c.Click += delegate { if (soundEdit) return; CancelLater(id); PlaySound(snd); }; c.MouseRightButtonUp += delegate(object o, System.Windows.Input.MouseButtonEventArgs e) { e.Handled = true; if (!soundEdit) PlayLater(snd); };
                // the wheel button stops it
                c.PreviewMouseDown += delegate(object o, MouseButtonEventArgs e) { if (e.ChangedButton != MouseButton.Middle) return; e.Handled = true; CancelLater(id); eng.StopSound(id); }; CardBody(c).Children.Add(new ProgressBar { Style = S("Meter"), Height = 4, Opacity = 0, Margin = new Thickness(8, 2, 8, 0) });
                var items = new List<MenuItem> {
                    Item(L.T("مستوى الصوت"), delegate { VolumeDialog(snd); }), Item(L.T("قص الصوت"), delegate { TrimDialog(snd); }), Item(L.T("إيقاف"), delegate { eng.StopSound(id); }), Item(L.T("تعيين كإشعار"), delegate { NotifyDialog(snd); }) };
                if (s.File == null) items.Add(Item(L.T("تعديل الاسم"), delegate { RenameDialog(snd); }));
                if (s.File != null)
                {
                    items.Add(Item(L.T("تعديل الاسم والصورة"), delegate { SoundDialog(snd, null); }));
                    items.Add(Item(L.T("حذف"), delegate { Confirm(L.T("حذف الصوت «") + snd.Name + L.T("» من رياكشناتك؟"), delegate { DeleteSound(snd); }); }));
                }
                var menu = Menu(items.ToArray());
                var more = new Button { Style = S("Flat"), Content = "⋯", FontSize = 14, Padding = new Thickness(5, 0, 5, 3), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, 0, 0), ToolTip = L.T("خيارات ") + s.Name };
                more.Click += delegate { menu.PlacementTarget = more; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
                if (soundEdit) { more.Content = "⠿"; more.IsHitTestVisible = false; more.Opacity = 0.7; more.ToolTip = null; c.Cursor = Cursors.SizeAll; c.ToolTip = L.T("اسحبه إلى مكانه الجديد"); }
                var host = new Grid { Tag = snd }; host.Children.Add(c); host.Children.Add(more); laterHosts[id] = host;
                if (soundEdit) // edit mode: a red × on each reaction deletes it
                {
                    host.Children.Add(DelBadge(s.Name, delegate { RemoveReaction(snd); }));
                }
                soundCards[id] = c; g.Children.Add(host);
            }
            lastPlaying = new HashSet<string>();
            SoundsEmpty().Visibility = sounds.Count == 0 && !soundEdit ? Visibility.Visible : Visibility.Collapsed;
        }
        // The delete mark on a card in edit mode: a red circle with a clear white ×
        Button DelBadge(string name, Action del)
        {
            var b = new Button { Tag = "del", Width = 30, Height = 30, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-5, -7, 0, 0), ToolTip = L.T("حذف") + " " + name, Cursor = Cursors.Hand };
            b.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) }; // only the circle, no button frame
            var face = new Grid { Width = 26, Height = 26, Background = Brushes.Transparent };
            var ring = new System.Windows.Shapes.Ellipse { Fill = B("Red"), Stroke = B("Panel"), StrokeThickness = 2 }; face.Children.Add(ring);
            var x = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 8.5,8.5 L 17.5,17.5 M 17.5,8.5 L 8.5,17.5"), Stroke = Brushes.White, StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            face.Children.Add(x); b.Content = face;
            b.MouseEnter += delegate { ring.Fill = B("RedHi"); }; b.MouseLeave += delegate { ring.Fill = B("Red"); };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T("حذف") + " " + name); Panel.SetZIndex(b, 3);
            b.Click += delegate { del(); }; return b;
        }
        // No reactions at all: a way to the library in the middle of the page
        FrameworkElement soundsEmpty;
        FrameworkElement SoundsEmpty()
        {
            if (soundsEmpty != null) return soundsEmpty;
            var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 420, Margin = new Thickness(0, 0, 0, 40) };
            var icon = Glyph("\uE8D6", 38); icon.Foreground = B("RedHi"); icon.HorizontalAlignment = HorizontalAlignment.Center; p.Children.Add(icon);
            p.Children.Add(new TextBlock { Text = L.T("لا توجد رياكشنات بعد"), FontSize = 20, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 6) });
            p.Children.Add(new TextBlock { Text = Community.Ready ? L.T("اختر الأصوات التي تريدها من مكتبة المجتمع، أو أضف ملفاتك الصوتية.") : L.T("أضف ملفاتك الصوتية لتصير رياكشنات."), Style = S("Sub"), FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });
            var go = new Button { Style = S("Primary"), MinWidth = 190, HorizontalAlignment = HorizontalAlignment.Center, Content = Community.Ready ? L.T("اذهب إلى المكتبة") : L.T("＋ أضف رياكشن") };
            go.Click += delegate { if (Community.Ready) F<RadioButton>("NavLibrary").IsChecked = true; else SoundDialog(null, null); }; p.Children.Add(go);
            Grid.SetRow(p, 2); F<Grid>("PgSounds").Children.Add(p); soundsEmpty = p; return p;
        }

        // A reaction of the user's own is deleted with its file; a built-in one is only hidden («استرجع الرياكشنات المحذوفة» brings it back)
        void RemoveReaction(Sound s)
        {
            if (s.File != null) { Confirm(L.T("حذف الصوت «") + s.Name + L.T("» من رياكشناتك؟"), delegate { DeleteSound(s); }); return; }
            eng.StopSound(s.Id); if (!st.HiddenSounds.Contains(s.Id)) st.HiddenSounds.Add(s.Id); sounds.Remove(s); cache.Remove(s.Id);
            RefreshSounds(); F<Button>("BtnUnhide").Visibility = Visibility.Visible; Dirty(); ShowLibrary(); // it can come back from the library
        }
        void PlaySound(Sound s)
        {
            if (st.SoundSolo) eng.StopSounds(); // one reaction at a time: the new one replaces the one playing
            float[] data;
            if (cache.TryGetValue(s.Id, out data)) { eng.Play(s.Id, data, (float)(s.Vol / 100)); return; }
            Task.Factory.StartNew(delegate
            {
                float[] d; string err = null; d = null;
                try { d = Sound.Clip(LoadSound(s), s.TrimA, s.TrimB); } catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (err != null) { ShowToast(s.Name + ": " + err); return; }
                    if (!sounds.Contains(s)) return;
                    cache[s.Id] = d; eng.Play(s.Id, d, (float)(s.Vol / 100));
                }));
            });
        }
        static readonly object synthLock = new object();
        static float[] LoadSound(Sound s)
        {
            if (s.File == null) lock (synthLock) return Decoder.Load(BuiltInFile(s.Id));
            string p = Path.Combine(Settings.SoundDir, Path.GetFileName(s.File));
            if (!File.Exists(p)) throw new FileNotFoundException(L.T("ملف الصوت غير موجود"));
            return Decoder.Load(p);
        }

        // A built-in reaction is embedded in the exe; the decoder reads files, so it is copied out once
        static string BuiltInFile(string id)
        {
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("reactions/" + id + ".mp3"))
            {
                if (r == null) throw new FileNotFoundException(L.T("ملف الصوت غير موجود"));
                string dir = Path.Combine(Settings.Dir, "cache", "reactions"), p = Path.Combine(dir, id + ".mp3");
                if (File.Exists(p) && new FileInfo(p).Length == r.Length) return p;
                Directory.CreateDirectory(dir); string tmp = p + ".tmp";
                using (var o = File.Create(tmp)) r.CopyTo(o);
                if (File.Exists(p)) File.Delete(p); File.Move(tmp, p); return p;
            }
        }

        void Import(string[] files)
        {
            ShowToast(L.T("جارٍ إضافة الأصوات…"));
            Task.Factory.StartNew(delegate
            {
                var ok = new List<Sound>(); var data = new Dictionary<string, float[]>(); var bad = new List<string>();
                foreach (var f in files)
                {
                    string dst = null;
                    try
                    {
                        string id = "s" + Guid.NewGuid().ToString("N"), name = Path.GetFileNameWithoutExtension(f);
                        Directory.CreateDirectory(Settings.SoundDir);
                        dst = Path.Combine(Settings.SoundDir, id + Path.GetExtension(f));
                        float[] d = Decoder.Load(f); // check it plays before keeping a copy
                        File.Copy(f, dst); data[id] = d;
                        ok.Add(new Sound { Id = id, Name = name.Length > 40 ? name.Substring(0, 40) : name, Icon = "🎵", File = Path.GetFileName(dst) });
                    }
                    catch (Exception) { bad.Add(Path.GetFileName(f)); }
                }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    foreach (var s in ok) { st.UserSounds.Add(s); sounds.Add(s); cache[s.Id] = data[s.Id]; SendForReview(s.Name, Path.Combine(Settings.SoundDir, s.File), null); }
                    RefreshSounds(); SaveNow();
                    ShowToast(bad.Count == 0 ? L.T("تمت إضافة ") + ok.Count + L.T(" صوت") : L.T("تعذّر قراءة: ") + string.Join(L.T("، "), bad.Take(3)));
                }));
            });
        }
        void DeleteSound(Sound s)
        {
            eng.StopSound(s.Id); st.UserSounds.Remove(s); sounds.Remove(s); cache.Remove(s.Id); st.Hotkeys.RemoveAll(h => h.Action == "sound:" + s.Id);
            Remove(Path.Combine(Settings.SoundDir, Path.GetFileName(s.File))); if (!string.IsNullOrEmpty(s.Img)) Remove(Path.Combine(Settings.ImgDir, Path.GetFileName(s.Img)));
            RegisterHotkeys(); RefreshSounds(); Dirty(); if (s.From != null) ShowLibrary();
        }
        void VolumeDialog(Sound s)
        {
            var p = OpenOverlay(L.T("مستوى «") + s.Name + "»");
            var sl = new Slider { Maximum = 200, Value = s.Vol, SmallChange = 1, LargeChange = 10 }; var t = new TextBlock { Text = s.Vol.ToString("0") + "%", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) };
            sl.ValueChanged += delegate { s.Vol = sl.Value; t.Text = s.Vol.ToString("0") + "%"; Tweak(s); Dirty(); };
            p.Children.Add(sl); p.Children.Add(t);
            Buttons(p, L.T("تم"), CloseOverlay, L.T("تجربة"), delegate { PlaySound(s); });
        }

        // Volume and name of a built-in reaction are kept in SoundTweaks
        void Tweak(Sound s)
        {
            if (s.File != null) return; var d = Library.Sounds().First(x => x.Id == s.Id);
            st.SoundTweaks.RemoveAll(x => x.Id == s.Id); st.SoundTweaks.Add(new Sound { Id = s.Id, Vol = s.Vol, Name = s.Name == d.Name ? null : s.Name, TrimA = s.TrimA, TrimB = s.TrimB });
        }
        void RenameDialog(Sound s)
        {
            var p = OpenOverlay(L.T("تعديل الاسم")); var d = Library.Sounds().First(x => x.Id == s.Id);
            var name = new TextBox { MaxLength = 40, Text = s.Name, Margin = new Thickness(0, 0, 0, 6) }; p.Children.Add(name);
            var orig = new TextBlock { Style = S("Sub"), Text = L.T("الاسم الأصلي: ") + d.Name, Margin = new Thickness(0, 0, 0, 14) }; p.Children.Add(orig);
            Action save = delegate { string n = name.Text.Trim(); s.Name = n == "" ? d.Name : n; Tweak(s); CloseOverlay(); RefreshSounds(); SaveNow(); ShowToast(L.T("تم الحفظ")); };
            name.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; save(); } };
            Buttons(p, L.T("حفظ"), save, L.T("إلغاء"), CloseOverlay);
            name.Loaded += delegate { name.Focus(); name.SelectAll(); };
        }

        // ---------- edit mode: drag the reactions into a new order ----------
        bool soundEdit; List<Sound> soundUndo; FrameworkElement dragHost; Point dragStart, grabOff; bool dragging;
        void OrderSounds()
        {
            if (st.SoundOrder == null) return; var o = st.SoundOrder;
            var l = sounds.OrderBy(x => { int i = o.IndexOf(x.Id); return i < 0 ? int.MaxValue : i; }).ToList(); sounds.Clear(); sounds.AddRange(l); // stable: new sounds stay at the end
        }
        void WireSoundEdit()
        {
            var ed = F<Button>("EditSounds"); var cancel = F<Button>("EditCancel"); var add = F<Button>("AddSound"); var hint = F<TextBlock>("EditHint"); var g = F<WrapPanel>("SoundGrid");
            Action show = delegate
            {
                ed.Content = soundEdit ? "✓  " + L.T("حفظ الترتيب") : "⇅  " + L.T("تعديل"); if (soundEdit) ed.Style = S("Primary"); else ed.ClearValue(FrameworkElement.StyleProperty);
                cancel.Visibility = hint.Visibility = soundEdit ? Visibility.Visible : Visibility.Collapsed; add.Visibility = soundEdit ? Visibility.Collapsed : Visibility.Visible;
                F<Button>("BtnUnhide").Visibility = soundEdit && st.HiddenSounds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                RefreshSounds(); if (soundEdit) Wiggle(g);
            };
            ed.Click += delegate
            {
                if (!soundEdit) { soundUndo = sounds.ToList(); soundEdit = true; show(); return; }
                soundEdit = false; st.SoundOrder = sounds.Select(x => x.Id).ToList(); show(); SaveNow(); ShowToast(L.T("تم حفظ الترتيب"));
            };
            cancel.Click += delegate { soundEdit = false; if (soundUndo != null) { var keep = sounds.ToList(); sounds.Clear(); sounds.AddRange(soundUndo.Where(keep.Contains)); sounds.AddRange(keep.Where(x => !soundUndo.Contains(x))); } show(); };
            WireDrag(g, delegate { return soundEdit; }, delegate(List<object> order) { var o = order.OfType<Sound>().ToList(); var rest = sounds.Where(x => !o.Contains(x)).ToList(); sounds.Clear(); sounds.AddRange(o); sounds.AddRange(rest); });
        }
        // Cards in a grid that can be dragged into a new order while editing() is true. Each card host carries its item in Tag;
        // reorder gets the items in their new order after every move.
        void WireDrag(WrapPanel g, Func<bool> editing, Action<List<object>> reorder)
        {
            g.PreviewMouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e)
            {
                if (!editing() || OnDelete(e.OriginalSource as DependencyObject)) return; var h = HostOf(g, e.OriginalSource as DependencyObject); if (h == null) return;
                e.Handled = true; dragHost = h; dragStart = e.GetPosition(g); grabOff = e.GetPosition(h); dragging = false; g.CaptureMouse();
            };
            g.PreviewMouseMove += delegate(object o, MouseEventArgs e)
            {
                if (dragHost == null) return; var p = e.GetPosition(g);
                if (!dragging) { if ((p - dragStart).Length < 5) return; dragging = true; Lift(dragHost); }
                int from = g.Children.IndexOf(dragHost), to = from;
                for (int i = 0; i < g.Children.Count; i++)
                {
                    var c = g.Children[i] as FrameworkElement; if (c == dragHost) continue;
                    if (LayoutInformation.GetLayoutSlot(c).Contains(p)) { to = i; break; }
                }
                if (to != from) MoveCard(g, from, to, reorder);
                var slot = LayoutInformation.GetLayoutSlot(dragHost).TopLeft; var tt = Tr(dragHost);
                tt.X = p.X - grabOff.X - slot.X; tt.Y = p.Y - grabOff.Y - slot.Y;
                var sv = g.Parent as ScrollViewer; if (sv != null) { double y = e.GetPosition(sv).Y; if (y < 40) sv.ScrollToVerticalOffset(sv.VerticalOffset - 14); else if (y > sv.ActualHeight - 40) sv.ScrollToVerticalOffset(sv.VerticalOffset + 14); }
            };
            g.PreviewMouseLeftButtonUp += delegate(object o, MouseButtonEventArgs e) { if (dragHost == null) return; e.Handled = true; var h = dragHost; dragHost = null; g.ReleaseMouseCapture(); if (dragging) Drop(h); dragging = false; };
            g.LostMouseCapture += delegate { if (dragHost == null) return; var h = dragHost; dragHost = null; if (dragging) Drop(h); dragging = false; };
        }
        static bool OnDelete(DependencyObject d)
        {
            while (d != null && !(d is Visual)) d = LogicalTreeHelper.GetParent(d);
            for (; d != null; d = VisualTreeHelper.GetParent(d)) { var b = d as Button; if (b != null && (b.Tag as string) == "del") return true; }
            return false;
        }
        static FrameworkElement HostOf(Panel g, DependencyObject d)
        {
            while (d != null && !(d is Visual)) d = LogicalTreeHelper.GetParent(d);
            while (d != null) { var f = d as FrameworkElement; if (f != null && f.Parent == g) return f; d = VisualTreeHelper.GetParent(d); }
            return null;
        }
        static TranslateTransform Tr(UIElement c)
        {
            var tg = c.RenderTransform as TransformGroup;
            if (tg == null || tg.Children.Count != 2) { tg = new TransformGroup(); tg.Children.Add(new ScaleTransform()); tg.Children.Add(new TranslateTransform()); c.RenderTransform = tg; c.RenderTransformOrigin = new Point(0.5, 0.5); }
            return (TranslateTransform)tg.Children[1];
        }
        static ScaleTransform Sc(UIElement c) { Tr(c); return (ScaleTransform)((TransformGroup)c.RenderTransform).Children[0]; }
        static DoubleAnimation Anim(double to, int ms, IEasingFunction ease) { return new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease }; }

        // The held card comes up a little, with a shadow, and follows the mouse
        void Lift(FrameworkElement h)
        {
            var tt = Tr(h); var sc = Sc(h); double x = tt.X, y = tt.Y;
            tt.BeginAnimation(TranslateTransform.XProperty, null); tt.BeginAnimation(TranslateTransform.YProperty, null); tt.X = x; tt.Y = y;
            Panel.SetZIndex(h, 50); var sh = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 8, Direction = 270, Opacity = 0, Color = Colors.Black }; h.Effect = sh;
            var back = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(1.1, 200, back)); sc.BeginAnimation(ScaleTransform.ScaleYProperty, Anim(1.1, 200, back));
            sh.BeginAnimation(DropShadowEffect.OpacityProperty, Anim(0.45, 200, null));
            h.BeginAnimation(UIElement.OpacityProperty, Anim(0.96, 150, null));
        }
        void Drop(FrameworkElement h)
        {
            var tt = Tr(h); var sc = Sc(h); var ease = new CubicEase { EasingMode = EasingMode.EaseOut }; var back = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.XProperty, Anim(0, 260, ease)); tt.BeginAnimation(TranslateTransform.YProperty, Anim(0, 260, ease));
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, Anim(1, 300, back)); var a = Anim(1, 300, back);
            a.Completed += delegate { if (dragHost != h) { Panel.SetZIndex(h, 0); h.Effect = null; } }; sc.BeginAnimation(ScaleTransform.ScaleYProperty, a);
            var sh = h.Effect as DropShadowEffect; if (sh != null) sh.BeginAnimation(DropShadowEffect.OpacityProperty, Anim(0, 260, null));
            h.BeginAnimation(UIElement.OpacityProperty, Anim(1, 150, null));
        }
        // Moves the held card to its new place; every other card slides from where it was to where it now belongs
        void MoveCard(WrapPanel g, int from, int to, Action<List<object>> reorder)
        {
            var old = new Dictionary<UIElement, Point>();
            foreach (UIElement c in g.Children) { var s = LayoutInformation.GetLayoutSlot((FrameworkElement)c).TopLeft; var tt = Tr(c); old[c] = new Point(s.X + tt.X, s.Y + tt.Y); }
            var h = g.Children[from]; g.Children.RemoveAt(from); g.Children.Insert(to, h);
            reorder(g.Children.OfType<FrameworkElement>().Select(x => x.Tag).Where(x => x != null).ToList());
            g.UpdateLayout(); var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            foreach (UIElement c in g.Children)
            {
                if (c == h) continue; var s = LayoutInformation.GetLayoutSlot((FrameworkElement)c).TopLeft; var tt = Tr(c);
                double dx = old[c].X - s.X, dy = old[c].Y - s.Y; if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) continue;
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
            }
        }
        // Entering edit mode: each card dips and comes back, one after another, to show they can move now
        void Wiggle(WrapPanel g)
        {
            int i = 0;
            foreach (UIElement c in g.Children)
            {
                var sc = Sc(c); var a = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(Math.Min(i++, 30) * 12) };
                a.KeyFrames.Add(new EasingDoubleKeyFrame(0.93, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
                a.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut }));
                sc.BeginAnimation(ScaleTransform.ScaleXProperty, a); sc.BeginAnimation(ScaleTransform.ScaleYProperty, a.Clone());
            }
        }

        static MenuItem Item(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += delegate { a(); }; return m; }
        static ContextMenu Menu(params MenuItem[] items) { var m = new ContextMenu { FlowDirection = Dir }; foreach (var i in items) m.Items.Add(i); return m; }
    }
}
