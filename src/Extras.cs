using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // Settings tabs, language, window position, the reaction editor and the Google account
    partial class MainUi
    {
        // ---------- window place ----------
        void RestorePlace()
        {
            if (st.WinW < 400 || st.WinH < 300) return;
            w.Width = Math.Max(w.MinWidth, st.WinW); w.Height = Math.Max(w.MinHeight, st.WinH);
            double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop, vr = vx + SystemParameters.VirtualScreenWidth, vb = vy + SystemParameters.VirtualScreenHeight;
            if (st.WinX > vx - 50 && st.WinY > vy - 50 && st.WinX < vr - 200 && st.WinY < vb - 100) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = st.WinX; w.Top = st.WinY; } // only when that screen is still connected
            if (st.Maximized) w.WindowState = WindowState.Maximized;
        }
        void KeepPlace()
        {
            if (w.ActualWidth < 1) return; // never shown
            if (w.WindowState != WindowState.Minimized) st.Maximized = w.WindowState == WindowState.Maximized;
            var r = w.RestoreBounds; if (r.IsEmpty || double.IsInfinity(r.Left)) return; st.WinX = r.Left; st.WinY = r.Top; st.WinW = r.Width; st.WinH = r.Height;
        }
        ScaleTransform HeroScale() { var e = F<Disc>("HeroTile"); var s = e.RenderTransform as ScaleTransform; if (s == null || s.IsFrozen) e.RenderTransform = s = new ScaleTransform(); return s; }

        // ---------- settings tabs ----------
        static readonly string[] Tabs = { "General", "Audio", "Keys", "Account" };
        void WireTabs()
        {
            foreach (var t in Tabs) { string name = t; F<RadioButton>("Tab" + t).Checked += delegate { ShowTab(name); }; }
            // The button shows the language in use; pressing it lists all of them
            var lb = F<Button>("BtnLang"); lb.Content = L.NameOf(L.Lang) + "  ▾"; lb.Click += delegate { LangMenu(lb, SetLang); };
            string th = st.Theme == "dark" || st.Theme == "system" ? st.Theme : "light";
            F<RadioButton>(th == "dark" ? "ThDark" : th == "system" ? "ThSystem" : "ThLight").IsChecked = true;
            F<RadioButton>("ThLight").Checked += delegate { SetTheme("light"); }; F<RadioButton>("ThDark").Checked += delegate { SetTheme("dark"); }; F<RadioButton>("ThSystem").Checked += delegate { SetTheme("system"); };
            F<Button>("BtnAccount").Click += delegate { F<RadioButton>("NavSettings").IsChecked = true; ShowTab("Account"); };
            SizeChangedEventHandler moved = delegate { Place(); }; w.SizeChanged += moved; w.LocationChanged += delegate { Place(); };
        }
        void Place() { if (!w.IsLoaded || exiting) return; KeepPlace(); Dirty(); }
        bool tabbing;
        void ShowTab(string name)
        {
            if (tabbing) return; if (!Tabs.Contains(name)) name = "General"; tabbing = true;
            int was = Array.IndexOf(Tabs, st.SettingsTab); if (st.SettingsTab != name) { st.SettingsTab = name; Dirty(); }
            foreach (var t in Tabs) F<FrameworkElement>("Set" + t).Visibility = t == name ? Visibility.Visible : Visibility.Collapsed;
            F<RadioButton>("Tab" + name).IsChecked = true; tabbing = false;
            int at = Array.IndexOf(Tabs, name); if (at != was && PageSettled) Fx.Come(F<FrameworkElement>("Set" + name), at > was ? 36 : -36, 0, 0);
            if (name == "Keys") RefreshKeys(); if (name == "Account") RefreshAccount();
        }
        // every language, each in its own name
        internal static void LangMenu(FrameworkElement at, Action<string> pick)
        {
            var m = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, FlowDirection = FlowDirection.LeftToRight, MaxHeight = 420 };
            foreach (var l in L.All) { string code = l[0]; var i = new MenuItem { Header = l[1], IsCheckable = true, IsChecked = code == L.Lang }; i.Click += delegate { pick(code); }; m.Items.Add(i); }
            m.IsOpen = true;
        }
        void SetLang(string l) { if (st.Lang == l) return; st.Lang = l; KeepPlace(); SaveNow(); Restart(); }
        // Colours are set once when the program starts, so a different look restarts it (only if it really changes)
        void SetTheme(string t) { bool was = Pal.Dark; st.Theme = t; KeepPlace(); SaveNow(); if (Pal.IsDark(t) != was) Restart(); }
        // Saved settings are read again by a fresh copy of the program
        // "Follow Windows": when Windows switches light/dark, switch too (after a recording ends, so it is not cut)
        DispatcherTimer themeWait;
        void FollowWindows()
        {
            if (exiting || st.Theme != "system" || Pal.IsDark("system") == Pal.Dark) return;
            if (rec == null && !recBusy && recCount == null) { KeepPlace(); SaveNow(); Restart(!w.IsVisible || w.WindowState == WindowState.Minimized); return; }
            if (themeWait == null) { themeWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; themeWait.Tick += delegate { themeWait.Stop(); FollowWindows(); }; }
            themeWait.Stop(); themeWait.Start();
        }
        void Restart(bool hidden = false)
        {
            Process.Start(Assembly.GetExecutingAssembly().Location, hidden ? "--restart --tray" : "--restart"); saveT.Stop(); exiting = true;
            foreach (var id in hotIds.Keys) UnregisterHotKey(hwnd, id);
            tray.Visible = false; tray.Dispose(); meter.Stop(); slow.Stop(); StopCapture(); mixer.Dispose(); acc.Cancel(); eng.Dispose(); w.Close(); Application.Current.Shutdown();
        }
        static void Remove(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

        // ---------- add or edit a reaction ----------
        const string AudioExt = "*.mp3;*.wav;*.m4a;*.aac;*.wma;*.flac;*.ogg;*.opus";
        void SoundDialog(Sound edit, string file)
        {
            var p = OpenOverlay(edit == null ? L.T("إضافة رياكشن") : L.T("تعديل الرياكشن")); string pic = null; bool noPic = false, nameTyped = edit != null, loadingName = false;
            var disc = new Disc { Width = 96, Height = 96, Source = edit == null ? Pics.BuiltIn("default") : Pics.Of(edit) };
            var name = new TextBox { MaxLength = 40, Text = edit == null ? "" : edit.Name };
            var err = new TextBlock { Foreground = B("RedHi"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
            name.TextChanged += delegate { if (!loadingName) nameTyped = true; };

            if (edit == null)
            {
                p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("ملف الصوت"), Margin = new Thickness(0, 0, 0, 6) });
                var pick = new Button { HorizontalContentAlignment = HorizontalAlignment.Left }; var pt = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }; pick.Content = pt; p.Children.Add(pick);
                Action<string> set = delegate(string f)
                {
                    file = f; pt.Text = f == null ? "🎵  " + L.T("اختر ملف صوت (MP3، WAV، M4A، FLAC، WMA…)") : "🎵  " + Path.GetFileName(f); err.Text = "";
                    if (f != null && !nameTyped) { loadingName = true; string n = Path.GetFileNameWithoutExtension(f); name.Text = n.Length > 40 ? n.Substring(0, 40) : n; loadingName = false; }
                };
                set(file);
                pick.Click += delegate
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر ملف صوت"), Filter = L.T("ملفات صوتية") + "|" + AudioExt };
                    if (dlg.ShowDialog(w) == true) set(dlg.FileName);
                };
            }
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("الاسم") }); p.Children.Add(name);
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("الصورة (اختيارية)") });
            var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(disc);
            var side = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; row.Children.Add(side); p.Children.Add(row);
            var bp = new Button { Content = L.T("اختر صورة"), MinWidth = 130 }; var bx = new Button { Content = L.T("بدون صورة"), Margin = new Thickness(0, 8, 0, 0) }; side.Children.Add(bp); side.Children.Add(bx);
            bx.IsEnabled = edit != null && !string.IsNullOrEmpty(edit.Img);
            bp.Click += delegate
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر صورة"), Filter = L.T("صور") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.tif;*.tiff" };
                if (dlg.ShowDialog(w) != true) return;
                try { disc.Source = Pics.Load(dlg.FileName, 256); pic = dlg.FileName; noPic = false; bx.IsEnabled = true; err.Text = ""; } catch (Exception) { err.Text = L.T("تعذّر فتح هذه الصورة. جرّب PNG أو JPG."); }
            };
            bx.Click += delegate { pic = null; noPic = true; disc.Source = Pics.BuiltIn("default"); bx.IsEnabled = false; };
            // sharing with the community: ticked every time the window opens; untick it to keep the sound to yourself
            var share = new CheckBox { Content = L.T("مشاركة مع المجتمع"), IsChecked = true, Margin = new Thickness(0, 14, 0, 0), Visibility = edit == null && Community.Ready ? Visibility.Visible : Visibility.Collapsed };
            p.Children.Add(share);
            if (edit == null && Community.Ready) p.Children.Add(new TextBlock { Text = L.T("يُرسَل الصوت لفريق JesseMode، وقد يُنشر في مكتبة المجتمع بعد مراجعته. لا تشارك أصواتًا فيها معلومات شخصية."), Style = S("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            p.Children.Add(err); p.Children.Add(new Border { Height = 12 });

            bool busy = false;
            Action save = delegate
            {
                string n = name.Text.Trim(); if (busy) return;
                if (edit == null && file == null) { err.Text = L.T("اختر ملف الصوت أولًا."); return; }
                if (n == "") { err.Text = L.T("اكتب اسم الرياكشن."); name.Focus(); return; }
                string img = null; if (pic != null) try { img = Pics.Import(pic); } catch (Exception) { err.Text = L.T("تعذّر فتح هذه الصورة. جرّب PNG أو JPG."); return; }
                if (edit != null)
                {
                    if (img != null || noPic) { if (!string.IsNullOrEmpty(edit.Img)) Remove(Path.Combine(Settings.ImgDir, Path.GetFileName(edit.Img))); edit.Img = img; }
                    edit.Name = n; CloseOverlay(); RefreshSounds(); SaveNow(); ShowToast(L.T("تم الحفظ")); return;
                }
                busy = true; err.Text = L.T("جارٍ إضافة الأصوات…"); string src = file, id = "s" + Guid.NewGuid().ToString("N"), dst = Path.Combine(Settings.SoundDir, id + Path.GetExtension(src).ToLowerInvariant());
                Task.Factory.StartNew(delegate
                {
                    float[] d = null; string bad = null;
                    try { d = Decoder.Load(src); Directory.CreateDirectory(Settings.SoundDir); File.Copy(src, dst); } catch (Exception e) { bad = e.Message; }
                    w.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        busy = false;
                        if (bad != null) { err.Text = bad; if (img != null) Remove(Path.Combine(Settings.ImgDir, img)); return; }
                        var s = new Sound { Id = id, Name = n, Icon = "🎵", Img = img, File = Path.GetFileName(dst) };
                        st.UserSounds.Add(s); sounds.Add(s); cache[id] = d; if (p.Children.Contains(err)) CloseOverlay(); RefreshSounds(); SaveNow(); ShowToast(L.T("تمت إضافة الرياكشن"));
                        if (share.IsChecked == true) SendForReview(n, dst, img);
                        w.Dispatcher.BeginInvoke(new Action(delegate { Button b; if (soundCards.TryGetValue(id, out b)) b.BringIntoView(); }), DispatcherPriority.Loaded);
                    }));
                });
            };
            name.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; save(); } };
            Buttons(p, L.T("حفظ"), save, L.T("إلغاء"), CloseOverlay);
        }

        // ---------- account ----------
        readonly Account acc = new Account(); readonly DispatcherTimer syncT = new DispatcherTimer(); bool syncing, syncHooked, syncAsked; string syncNote = "";
        void WireAccount() { ShowAvatar(); }
        static string OwnAvatar { get { return Path.Combine(Settings.Dir, "avatar-own.img"); } }
        // The account picture in Settings: pointing at it shows a camera, a click picks a new picture
        FrameworkElement AvatarButton()
        {
            var g = new Grid { Width = 64, Height = 64 }; var src = F<Disc>("AccDisc").Source;
            // subscribed: a red light behind the picture
            if (Pro.On) g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B("Red"), Margin = new Thickness(-5), IsHitTestVisible = false, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 16 } });
            if (src != null) g.Children.Add(new Disc { Source = src });
            else { g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B("CardHi") }); var p = Glyph("", 26); p.HorizontalAlignment = HorizontalAlignment.Center; p.Foreground = B("Dim"); g.Children.Add(p); }
            if (Pro.On) g.Children.Add(AccTag());
            var veil = new Grid { Opacity = 0 }; veil.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)) });
            var cam = Glyph("", 20); cam.Foreground = Brushes.White; cam.HorizontalAlignment = HorizontalAlignment.Center; veil.Children.Add(cam); g.Children.Add(veil);
            var b = new Button { Style = S("Round"), Content = g, Width = 64, Height = 64, Padding = new Thickness(0), Margin = new Thickness(0, 0, 16, 0), Cursor = Cursors.Hand, ToolTip = L.T("تغيير الصورة") };
            System.Windows.Automation.AutomationProperties.SetName(b, L.T("تغيير الصورة"));
            b.MouseEnter += delegate { veil.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(150))); };
            b.MouseLeave += delegate { veil.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(200))); };
            b.Click += delegate
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر صورة"), Filter = L.T("صور") + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.tif;*.tiff" };
                if (dlg.ShowDialog(w) != true) return;
                try { Pics.Load(dlg.FileName, 96); Directory.CreateDirectory(Settings.Dir); File.Copy(dlg.FileName, OwnAvatar, true); }
                catch (Exception) { ShowToast(L.T("تعذّر فتح هذه الصورة. جرّب PNG أو JPG.")); return; }
                ShowAvatar(); RefreshAccount(); ShowToast(L.T("تم تغيير الصورة"));
            };
            return b;
        }
        // The name shown in the program: the one the user typed, or the one from Google or Discord
        string Me { get { return string.IsNullOrEmpty(st.Nick) ? acc.Name : st.Nick; } }
        void EditName()
        {
            Ask(L.T("تعديل الاسم"), L.T("اكتب الاسم الذي يظهر في البرنامج"), Me, delegate(string n)
            {
                st.Nick = n == acc.Name ? null : n; SaveNow(); ShowAvatar(); RefreshAccount(); ShowToast(L.T("تم تغيير الاسم"));
            });
        }
        Border accTag;
        static Border AccTag() { var t = ProTag(8, false); t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Bottom; FitTag(t); return t; }
        // PRO or PRO MAX under the picture; the longer one is a little smaller so the round button does not cut it
        static void FitTag(Border t) { var x = (TextBlock)t.Child; x.Text = ProName; x.FontSize = Pro.IsMax ? 6.5 : 8; t.Padding = new Thickness(Pro.IsMax ? 3 : 6, 1, Pro.IsMax ? 3 : 6, 1); }
        void ShowAvatar()
        {
            var d = F<Disc>("AccDisc"); d.Source = null;
            foreach (var f in new[] { OwnAvatar, Account.AvatarPath }) if (d.Source == null && acc.SignedIn && File.Exists(f)) try { d.Source = Pics.Load(f, 96); } catch (Exception) { } // the picture the user chose comes first
            d.Visibility = d.Source == null ? Visibility.Collapsed : Visibility.Visible; F<System.Windows.Shapes.Ellipse>("AccGlow").Visibility = Pro.On ? Visibility.Visible : Visibility.Collapsed;
            var face = (Grid)F<Button>("BtnAccount").Content;
            if (accTag == null) { accTag = AccTag(); accTag.Margin = new Thickness(0, 0, 0, -6); face.Children.Add(accTag); }
            FitTag(accTag); accTag.Visibility = Pro.On ? Visibility.Visible : Visibility.Collapsed;
            F<TextBlock>("AccGlyph").Foreground = B(acc.SignedIn ? "RedHi" : "Dim"); F<Button>("BtnAccount").ToolTip = acc.SignedIn ? Me : L.T("تسجيل الدخول");
        }
        static TextBlock Note(string s, Style st) { return new TextBlock { Style = st, Text = s, FontSize = 13.5, Margin = new Thickness(0, 0, 0, 12) }; }
        void RefreshAccount() { AccountPart(); ProPart(F<StackPanel>("AccBody")); } // the account syncs by itself: no backup files and no sync buttons
        string BackupAt() { return Path.Combine(Settings.Dir, "before-restore.jessemode"); }
        void BackupPart(Panel p)
        {
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("نسخة احتياطية") });
            p.Children.Add(Note(L.T("تحفظ إعداداتك وأصواتك ورياكشناتك في ملف واحد، وتسترجعها على أي جهاز. لا تحتاج إلى حساب."), S("Sub")));
            var r = new StackPanel { Orientation = Orientation.Horizontal }; const string filter = L.Name + "|*.jessemode";
            var a = new Button { Style = S("Primary"), Content = L.T("احفظ نسخة"), Margin = new Thickness(0, 0, 10, 0) };
            a.Click += delegate
            {
                var d = new Microsoft.Win32.SaveFileDialog { Filter = filter, DefaultExt = ".jessemode", FileName = L.Name + " " + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) }; if (d.ShowDialog(w) != true) return;
                try { Backup.Make(d.FileName, st); ShowToast(L.T("حُفظت النسخة الاحتياطية")); } catch (Exception e) { Program.Log(e); ShowToast(L.T("تعذّر حفظ النسخة: ") + e.Message); }
            };
            var b = new Button { Content = L.T("استرجع من ملف"), Margin = new Thickness(0, 0, 10, 0) };
            // backups made by Jesse Studio open too: the file inside is the same
            b.Click += delegate { var d = new Microsoft.Win32.OpenFileDialog { Filter = L.Name + "|*.jessemode;*.jessestudio;*.jeffstudio" }; if (d.ShowDialog(w) == true) AskFile(d.FileName, true); };
            r.Children.Add(a); r.Children.Add(b);
            if (File.Exists(BackupAt())) { var u = new Button { Content = L.T("تراجع عن آخر استرجاع") }; u.Click += delegate { AskFile(BackupAt(), false); }; r.Children.Add(u); }
            p.Children.Add(r);
        }
        void AskFile(string path, bool keep)
        {
            var p = OpenOverlay(L.T("استرجاع هذه النسخة؟")); p.Children.Add(Note(L.T("تستبدل إعدادات هذا الجهاز بما في الملف، ثم يُعاد تشغيل البرنامج."), S("Sub")));
            Buttons(p, L.T("استرجع"), delegate
            {
                CloseOverlay();
                if (rec != null || recBusy || clipBusy) { ShowToast(L.T("أوقف التسجيل وانتظر حفظ اللقطة أولًا.")); return; }
                try
                {
                    var n = Backup.Read(path); if (keep) Backup.Make(BackupAt(), st);
                    KeepPlace(); n.TakeLocal(st); n.Save(); if (!keep) File.Delete(path);
                }
                catch (Exception e) { Program.Log(e); ShowToast(e is InvalidDataException || e is SerializationException ? L.T("هذا ليس ملف نسخة احتياطية صحيحًا.") : L.T("تعذّر الاسترجاع: ") + e.Message); return; }
                Restart();
            }, L.T("إلغاء"), CloseOverlay);
        }
        void AccountPart()
        {
            var p = F<StackPanel>("AccBody"); p.Children.Clear(); p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("الحساب") });
            if (acc.Waiting)
            {
                p.Children.Add(Note(L.T("أكمل تسجيل الدخول في المتصفح ثم ارجع إلى هنا."), S("Sub"))); var c = new Button { Content = L.T("إلغاء"), HorizontalAlignment = HorizontalAlignment.Left }; c.Click += delegate { acc.Cancel(); }; p.Children.Add(c); return;
            }
            if (acc.SignedIn)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 14) }; row.Children.Add(AvatarButton());
                var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var nameRow = new StackPanel { Orientation = Orientation.Horizontal }; nameRow.Children.Add(new TextBlock { Text = Me, FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                var pen = new Button { Style = S("Flat"), Content = Glyph("", 14), Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 5, 8, 5), ToolTip = L.T("تعديل الاسم") }; System.Windows.Automation.AutomationProperties.SetName(pen, L.T("تعديل الاسم")); pen.Click += delegate { EditName(); }; nameRow.Children.Add(pen); t.Children.Add(nameRow); t.Children.Add(new TextBlock { Text = acc.Email, Style = S("Sub"), FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left }); PlanPart(t); row.Children.Add(t); p.Children.Add(row);
                p.Children.Add(Note(acc.IsDiscord ? string.Format(L.T("أنت مسجّل الدخول عبر {0}. إعداداتك محفوظة على هذا الجهاز. لنقلها إلى جهاز آخر، سجّل الدخول بحساب Google."), acc.Via) : L.T("أنت مسجّل الدخول على هذا الجهاز، ولن تحتاج إلى الدخول مرة أخرى. تُحفظ إعداداتك ورياكشناتك في حسابك تلقائيًا."), S("Sub")));
                p.Children.Add(Note(syncNote, S("Sub")));
                var b = new StackPanel { Orientation = Orientation.Horizontal };
                // a newer copy waits in the account: choose here too (the question appears only once for each copy)
                if (syncNote == L.T("في حسابك نسخة أحدث من جهاز آخر."))
                {
                    var rs = new Button { Style = S("Primary"), Content = L.T("استرجع"), Margin = new Thickness(0, 0, 10, 0) }; rs.Click += delegate { Restore(); }; b.Children.Add(rs);
                    var kp = new Button { Content = L.T("احتفظ بهذا الجهاز"), Margin = new Thickness(0, 0, 10, 0) }; kp.Click += delegate { Sync(true); }; b.Children.Add(kp);
                }
                var o = new Button { Content = L.T("تسجيل الخروج") }; o.Click += delegate { o.IsEnabled = false; Task.Factory.StartNew(delegate { acc.SignOut(); try { File.Delete(OwnAvatar); } catch (Exception) { } w.Dispatcher.BeginInvoke(new Action(delegate { syncNote = ""; st.Nick = null; Dirty(); ShowAvatar(); RefreshAccount(); })); }); }; b.Children.Add(o);
                p.Children.Add(b); return;
            }
            p.Children.Add(Note(L.T("سجّل الدخول مرة واحدة فقط، وتُحفظ إعداداتك وأصواتك ورياكشناتك في حسابك لتسترجعها على أي جهاز. البرنامج يعمل كاملًا بدون تسجيل أيضًا."), S("Sub")));
            if (Account.MicrosoftReady) MicrosoftPart(p); DiscordPart(p); p.Children.Add(new TextBlock { Style = S("H2"), Text = "Google" });
            if (Account.Ready)
            {
                var b = new Button { Style = S("Primary"), Content = L.T("تسجيل الدخول بحساب Google"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 10, 22, 10) }; b.Click += delegate { SignIn(false); }; p.Children.Add(b); return;
            }
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("خطوة لمرة واحدة لصاحب البرنامج") });
            p.Children.Add(Note(L.T("يطلب Google أن يكون لكل برنامج ملف تعريف خاص به:\n1. افتح Google Cloud Console وأنشئ مشروعًا باسم JesseMode.\n2. من APIs & Services ← Library فعّل Google Drive API.\n3. من OAuth consent screen اختر External، وأكمل الاسم والبريد، ثم اضغط Publish app حتى لا ينتهي الدخول كل 7 أيام.\n4. من Credentials اختر Create credentials ← OAuth client ID ← Desktop app.\n5. اضغط Download JSON، ثم اختر الملف من الزر بالأسفل."), S("Sub")));
            var r = new StackPanel { Orientation = Orientation.Horizontal };
            var web = new Button { Content = L.T("افتح Google Cloud"), Margin = new Thickness(0, 0, 10, 0) }; web.Click += delegate { Open("https://console.cloud.google.com/apis/credentials"); }; r.Children.Add(web);
            var pick = new Button { Style = S("Primary"), Content = L.T("اختر ملف JSON") };
            pick.Click += delegate
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = L.T("اختر ملف JSON"), Filter = "JSON|*.json" }; if (dlg.ShowDialog(w) != true) return;
                bool ok = false; try { ok = Account.UseClientFile(dlg.FileName); } catch (IOException) { } if (!ok) ShowToast(L.T("هذا ليس ملف OAuth من نوع Desktop app.")); RefreshAccount();
            };
            r.Children.Add(pick); p.Children.Add(r);
        }
        void MicrosoftPart(Panel p)
        {
            p.Children.Add(new TextBlock { Style = S("H2"), Text = "Microsoft" });
            if (Account.MicrosoftReady) { var b = new Button { Style = S("Primary"), Content = L.T("المتابعة عبر Microsoft"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 10, 22, 10) }; b.Click += delegate { SignIn("microsoft"); }; p.Children.Add(b); return; }
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("خطوة لمرة واحدة لصاحب البرنامج") });
            p.Children.Add(Note(L.T("1. افتح Microsoft Entra ← App registrations ← New registration وسمّه JesseMode.\n2. في Supported account types اختر الحسابات الشخصية وحسابات العمل.\n3. في Redirect URI اختر Public client/native وضع هذا العنوان:"), S("Sub")));
            p.Children.Add(new TextBox { Text = "http://localhost", IsReadOnly = true, FlowDirection = FlowDirection.LeftToRight, Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(Note(L.T("4. انسخ Application (client) ID والصقه هنا. لا تضع Client Secret."), S("Sub")));
            var r = new StackPanel { Orientation = Orientation.Horizontal }; var id = new TextBox { Width = 300, MaxLength = 36, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(id, "Microsoft Client ID"); r.Children.Add(id);
            var ok = new Button { Style = S("Primary"), Content = L.T("حفظ"), Margin = new Thickness(0, 0, 10, 0) }; ok.Click += delegate { bool good = false; try { good = Account.UseMicrosoftId(id.Text); } catch (IOException) { } if (!good) ShowToast(L.T("هذا ليس Client ID صحيحًا.")); else RefreshAccount(); }; r.Children.Add(ok);
            var web = new Button { Content = L.T("افتح Microsoft Entra") }; web.Click += delegate { Open("https://entra.microsoft.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade"); }; r.Children.Add(web); p.Children.Add(r);
        }
        void DiscordPart(Panel p)
        {
            p.Children.Add(new TextBlock { Style = S("H2"), Text = "Discord" });
            if (Account.DiscordReady) { var b = new Button { Style = S("Primary"), Content = L.T("المتابعة عبر Discord"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 10, 22, 10) }; b.Click += delegate { SignIn("discord"); }; p.Children.Add(b); return; }
            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("خطوة لمرة واحدة لصاحب البرنامج") });
            p.Children.Add(Note(L.T("1. افتح صفحة مطوّري Discord وأنشئ تطبيقًا باسم JesseMode.\n2. من OAuth2 فعّل Public Client.\n3. أضف هذا العنوان في Redirects ثم احفظ:"), S("Sub")));
            p.Children.Add(new TextBox { Text = Account.DiscordReturn, IsReadOnly = true, FlowDirection = FlowDirection.LeftToRight, Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 10) });
            p.Children.Add(Note(L.T("4. انسخ Client ID (رقم طويل) والصقه هنا. لا تضع Client Secret."), S("Sub")));
            var r = new StackPanel { Orientation = Orientation.Horizontal }; var id = new TextBox { Width = 220, MaxLength = 30, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 0, 10, 0) }; System.Windows.Automation.AutomationProperties.SetName(id, "Discord Client ID"); r.Children.Add(id);
            var ok = new Button { Style = S("Primary"), Content = L.T("حفظ"), Margin = new Thickness(0, 0, 10, 0) }; ok.Click += delegate { bool good = false; try { good = Account.UseDiscordId(id.Text); } catch (IOException) { } if (!good) ShowToast(L.T("هذا ليس Client ID صحيحًا.")); else RefreshAccount(); }; r.Children.Add(ok);
            var web = new Button { Content = L.T("افتح صفحة مطوّري Discord") }; web.Click += delegate { Open("https://discord.com/developers/applications"); }; r.Children.Add(web); p.Children.Add(r);
        }
        void Open(string url) { try { Process.Start(url); } catch (Exception) { ShowToast(L.T("تعذّر فتح المتصفح")); } }
        internal static string NetError(Exception e) { return e is AccountException ? e.Message : (e is WebException ? L.T("تعذّر الاتصال. تأكد من الإنترنت.") : e.Message); }
        // The browser came back from the sign-in: the program comes in front of it
        void BringBack() { ShowWindow(); Foreground.Bring(new System.Windows.Interop.WindowInteropHelper(w).Handle); }
        void SignIn(bool discord, Action after = null) { SignIn(discord ? "discord" : "google", after); }
        void SignIn(string kind, Action after = null) // after: what to do once signed in (subscribing goes on)
        {
            Task.Factory.StartNew(delegate
            {
                string err = null; bool ok = false;
                try { acc.SignIn(kind, delegate(string u) { w.Dispatcher.BeginInvoke(new Action(delegate { Open(u); RefreshAccount(); })); }, delegate(bool back) { w.Dispatcher.BeginInvoke(new Action(BringBack)); }); ok = true; }
                catch (OperationCanceledException) { }
                catch (Exception e) { Program.Log(e); err = NetError(e); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    ShowAvatar(); RefreshAccount(); if (err != null) ShowToast(err);
                    if (ok) { ShowWindow(); ShowToast(L.T("أهلًا ") + Me); syncAsked = false; Sync(false); if (after != null) after(); }
                }));
            }, TaskCreationOptions.LongRunning);
        }

        void StartSync()
        {
            if (!syncHooked) { syncHooked = true; syncT.Tick += delegate { syncT.Stop(); Sync(false); }; }
            if (acc.CanSync) { syncT.Interval = TimeSpan.FromSeconds(4); syncT.Start(); }
        }
        void QueueSync() { if (!syncHooked || !acc.CanSync || exiting) return; syncT.Stop(); syncT.Interval = TimeSpan.FromSeconds(8); syncT.Start(); }
        void Sync(bool force)
        {
            if (!acc.CanSync) return; if (syncing) { QueueSync(); return; }
            syncing = true; byte[] data = st.Portable(); var files = st.Files(); Note2(L.T("جارٍ المزامنة…"));
            Task.Factory.StartNew(delegate
            {
                string note; bool newer = false;
                try { var r = acc.Push(data, files, force); newer = r == Account.Result.RemoteNewer; note = newer ? L.T("في حسابك نسخة أحدث من جهاز آخر.") : L.T("آخر مزامنة: ") + DateTime.Now.ToString("HH:mm"); }
                catch (OperationCanceledException) { note = ""; }
                catch (Exception e) { Program.Log(e); note = NetError(e); }
                w.Dispatcher.BeginInvoke(new Action(delegate { syncing = false; Note2(note); if (newer && !syncAsked) AskRestore(); }));
            });
        }
        void Note2(string s) { syncNote = s; if (F<FrameworkElement>("SetAccount").IsVisible) RefreshAccount(); }
        void AskRestore()
        {
            if (!w.IsVisible || F<Grid>("Overlay").Visibility == Visibility.Visible) { QueueSync(); return; } // ask once the user is free
            string remote = acc.LastRemote; syncAsked = true;
            if (acc.AskedAbout(remote)) return; // already asked about this copy: it stays in Settings > Account
            acc.MarkAsked(remote); var p = OpenOverlay(L.T("استرجاع الإعدادات من حسابك؟"));
            p.Children.Add(Note(L.T("«استرجع» يستبدل إعدادات هذا الجهاز بالنسخة المحفوظة في حسابك، ثم يعيد تشغيل البرنامج.\n«احتفظ بهذا الجهاز» يحفظ إعدادات هذا الجهاز في حسابك بدلًا منها."), S("Sub")));
            Buttons(p, L.T("استرجع"), delegate { CloseOverlay(); Restore(); }, L.T("احتفظ بهذا الجهاز"), delegate { CloseOverlay(); Sync(true); });
        }
        void Restore()
        {
            if (syncing) { ShowToast(L.T("جارٍ المزامنة…")); return; }
            syncing = true; ShowToast(L.T("جارٍ الاسترجاع…"));
            Task.Factory.StartNew(delegate
            {
                Settings n = null; string err = null;
                try { n = acc.Pull(delegate(Settings s) { return s.Files(); }); if (n == null) err = L.T("لا توجد نسخة محفوظة في حسابك بعد."); } catch (Exception e) { Program.Log(e); err = NetError(e); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    syncing = false; if (err != null) { ShowToast(err); return; }
                    KeepPlace(); n.TakeLocal(st); try { n.Save(); } catch (Exception e) { ShowToast(L.T("تعذّر حفظ الإعدادات: ") + e.Message); return; }
                    Restart();
                }));
            });
        }
    }
}
