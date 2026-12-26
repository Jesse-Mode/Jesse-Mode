using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // JesseMode Pro in the window: the locks, the payment window, the Pro part of the settings, cancelling with a refund
    partial class MainUi
    {
        const string GLock = "";
        readonly DispatcherTimer proT = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        readonly List<Action> proFaces = new List<Action>(); // what changes look when Pro turns on or off
        bool proWas; DateTime proCheckoutAt = DateTime.MinValue;

        void StartPro()
        {
            Pro.Changed += delegate { w.Dispatcher.BeginInvoke(new Action(ProChanged)); };
            proT.Tick += delegate { ProRefresh(null); }; proT.Start();
            // back from the browser after paying: look at once
            w.Activated += delegate { if (!Pro.On && DateTime.Now - proCheckoutAt < TimeSpan.FromHours(2)) ProRefresh(null); };
            F<TextBlock>("MailText").Text = Links.Mail; F<Button>("BtnMail").Visibility = Links.Mail == "" ? Visibility.Collapsed : Visibility.Visible; F<Button>("BtnMail").Click += delegate { Open("mailto:" + Links.Mail + "?subject=" + Uri.EscapeDataString(L.Name + " " + Updater.Text(Updater.Current) + (Pro.ProId != "" ? " — " + Pro.ProId : ""))); };
            F<Button>("BtnCopyMail").Click += delegate { try { Clipboard.SetText(Links.Mail); ShowToast(L.T("نُسخ البريد")); } catch (Exception) { } };
            proWas = Pro.On; ProRefresh(null);
            ProChanged();
        }
        void ProChanged()
        {
            if (exiting) return; bool on = Pro.On;
            foreach (var f in proFaces) try { f(); } catch (Exception e) { Program.Log(e); }
            RefreshVoices(); ApplyVoice(); HearLock(); ShowAvatar(); if (!on && st.HearOn) ApplyHear(); // ShowAvatar: the red light behind the picture
            if (on != proWas && st.MomOn) ReplayChanged(); // Moments keeps more (or less) now
            if (F<FrameworkElement>("SetAccount").IsVisible) RefreshAccount();
            if (on && !proWas) Tell(GLock, L.T("أهلًا بك في JesseMode Pro"), L.T("كل المزايا مفتوحة الآن."), "saved");
            proWas = on;
        }
        // Asks the server again (and signs in to it the first time, with the Google or Microsoft account)
        void ProRefresh(Action done)
        {
            if (!Pro.Ready) { if (done != null) done(); return; }
            Task.Factory.StartNew(delegate
            {
                string err = null;
                try { if (!Pro.HasSession && acc.CanPay && acc.CanProve) acc.ProSignIn(); else Pro.Refresh(); }
                catch (Exception e) { Program.Log(e); err = ProError(e); }
                if (done != null) w.Dispatcher.BeginInvoke(new Action(delegate { if (err != null) ShowToast(err); done(); }));
            });
        }
        static string ProError(Exception e)
        {
            var p = e as ProException; if (p == null) return NetError(e);
            switch (p.Code)
            {
                case "not_ready": return L.T("الاشتراك غير مجهّز بعد في هذه النسخة.");
                case "signin": return L.T("انتهت صلاحية الدخول. سجّل الخروج ثم ادخل مرة أخرى.");
                case "already_pro": return L.T("أنت مشترك في Pro بالفعل.");
                case "need_account": return L.T("الاشتراك يحتاج حساب Google أو Microsoft. سجّل الخروج ثم ادخل بأحدهما.");
                case "pay_soon": return L.T("الدفع غير متاح الآن، وسيُفتح قريبًا. لم يُخصم منك شيء.");
                case "busy": return L.T("محاولات كثيرة. انتظر دقيقة ثم حاول مرة أخرى.");
                case "not_pro": return L.T("لا يوجد اشتراك لإلغائه.");
                case "bad_code": return L.T("هذا الكود غير صحيح. تأكد منه وحاول مرة أخرى.");
                case "code_plan": return L.T("هذا الكود لباقة أخرى.");
                case "code_used": return L.T("انتهى هذا الكود أو استُخدم كله.");
                case "code_mine": return L.T("استخدمت هذا الكود من قبل.");
                default: return L.T("تعذّر الاتصال بخدمة الدفع. حاول بعد قليل.");
            }
        }

        // ---------- the locks ----------
        // A Pro feature was used without Pro: the payment window, or a notice when JesseMode is not in front (a shortcut in a game)
        void ProLocked(string what)
        {
            if (w.IsVisible && w.IsActive && w.WindowState != WindowState.Minimized) ProOffer(what);
            else Say(GLock, what + ": " + L.T("من مزايا Pro. افتح JesseMode للاشتراك."));
        }
        bool ProRoomLib()
        {
            if (Pro.LibRoom(st.UserSounds.Count(x => x.From != null), Pro.On)) return true;
            ProLocked(L.T("المزيد من رياكشنات المكتبة")); return false;
        }
        static Brush ProRed { get { var b = new SolidColorBrush(Color.FromRgb(0xE8, 0x00, 0x28)); b.Freeze(); return b; } }
        // What the badge says about the plan: PRO MAX for the one-time plan, PRO for the rest
        static string ProName { get { return Pro.IsMax ? "PRO MAX" : "PRO"; } }
        static Border ProTag(double size, bool locked = true)
        {
            var t = new TextBlock { Text = locked ? GLock + " PRO" : ProName, FontSize = size, FontWeight = FontWeights.Bold, Foreground = Brushes.White, FlowDirection = FlowDirection.LeftToRight };
            TextOptions.SetTextFormattingMode(t, TextFormattingMode.Display); t.FontFamily = new FontFamily("Segoe UI, Segoe MDL2 Assets");
            return new Border { Background = ProRed, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1), Child = t, IsHitTestVisible = false };
        }
        // A bubble that needs Pro: greyed, a PRO badge, and «احصل على Pro» while the mouse is on it
        void LockCard(Button c)
        {
            var inner = c.Content as UIElement; c.Content = null; var g = new Grid(); if (inner != null) { inner.Opacity = 0.4; g.Children.Add(inner); }
            var tag = ProTag(9); tag.HorizontalAlignment = HorizontalAlignment.Right; tag.VerticalAlignment = VerticalAlignment.Top; tag.Margin = new Thickness(0, -4, -2, 0); g.Children.Add(tag);
            var get = new Border { Background = ProRed, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 22), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
                Child = new TextBlock { Text = L.T("احصل على Pro"), Foreground = Brushes.White, FontSize = 11.5, FontWeight = FontWeights.SemiBold } };
            g.Children.Add(get); c.Content = g; c.ToolTip = L.T("ميزة Pro");
            c.MouseEnter += delegate { get.Visibility = Visibility.Visible; Fx.Pop(get, 0.8); }; c.MouseLeave += delegate { get.Visibility = Visibility.Collapsed; };
        }
        // A choice in a list that needs Pro: marked, and choosing it opens the payment window and keeps the old choice
        // free: the choice to fall back to when Pro ends (or the saved choice needs Pro); -1 keeps it
        ComboBox ProPick(string[] names, int at, Func<int, bool> locked, string what, Action<int> set, int free = -1)
        {
            var c = new ComboBox { Height = 36 }; bool busy = false; int prev = Math.Max(0, at);
            Action label = delegate { busy = true; int sel = c.SelectedIndex; c.Items.Clear(); for (int i = 0; i < names.Length; i++) c.Items.Add(names[i] + (!Pro.On && locked(i) ? "   " + GLock + " Pro" : "")); c.SelectedIndex = sel < 0 ? prev : sel; busy = false; };
            Action fit = delegate { if (!Pro.On && free >= 0 && c.SelectedIndex >= 0 && locked(c.SelectedIndex) && !locked(free)) c.SelectedIndex = free; };
            label(); c.SelectedIndex = prev; proFaces.Add(label); proFaces.Add(fit);
            c.SelectionChanged += delegate
            {
                if (busy || c.SelectedIndex < 0) return; int i = c.SelectedIndex;
                if (!Pro.On && locked(i)) { busy = true; c.SelectedIndex = prev; busy = false; ProLocked(what); return; }
                prev = i; set(i);
            };
            return c;
        }
        FrameworkElement ProSeg(string[] names, int at, Func<int, bool> locked, string what, Action<int> set, int free = -1)
        {
            var p = new WrapPanel(); string group = "pseg" + segs++; var chips = new List<RadioButton>(); int prev = at; bool busy = false;
            for (int i = 0; i < names.Length; i++)
            {
                int k = i; var r = new RadioButton { Style = S("Chip"), GroupName = group, IsChecked = i == at, Margin = new Thickness(0, 0, 6, 6) }; chips.Add(r);
                r.Checked += delegate
                {
                    if (busy) return;
                    if (!Pro.On && locked(k)) { busy = true; r.IsChecked = false; if (prev >= 0) chips[prev].IsChecked = true; busy = false; ProLocked(what); return; }
                    prev = k; set(k);
                };
                p.Children.Add(r);
            }
            Action label = delegate { for (int i = 0; i < chips.Count; i++) { bool l = !Pro.On && locked(i); chips[i].Content = names[i] + (l ? " " + GLock : ""); chips[i].Opacity = l ? 0.55 : 1; chips[i].ToolTip = l ? L.T("ميزة Pro. اضغط للاشتراك.") : null; } };
            Action fit = delegate { if (!Pro.On && free >= 0 && prev >= 0 && locked(prev) && !locked(free)) chips[free].IsChecked = true; };
            label(); proFaces.Add(label); proFaces.Add(fit); return ChipBox(p);
        }
        // The bar on a page that needs Pro: what it is, and a button that opens the payment window
        Border ProBar(string page)
        {
            var row = new DockPanel(); var b = new Button { Style = S("Primary"), Content = L.T("احصل على Pro"), Padding = new Thickness(18, 8, 18, 8), VerticalAlignment = VerticalAlignment.Center }; b.Click += delegate { ProOffer(page); };
            DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; var tag = ProTag(10); tag.HorizontalAlignment = HorizontalAlignment.Left; t.Children.Add(tag);
            t.Children.Add(new TextBlock { Text = string.Format(L.T("«{0}» من مزايا Pro."), page), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) }); row.Children.Add(t);
            return new Border { Background = B("Card"), BorderBrush = B("RedEdge"), BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 14, 18, 14), Margin = new Thickness(0, 0, 0, 14), Child = row };
        }
        // Greyed, and neither the mouse nor the Tab key reaches it
        static void Grey(UIElement e, bool locked)
        {
            e.Opacity = locked ? 0.4 : 1; e.IsHitTestVisible = !locked; KeyboardNavigation.SetTabNavigation(e, locked ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
        }
        // Last word without Pro: the page is seen, but greyed, with the bar on top
        Border hearLockBar;
        void HearLock()
        {
            var host = F<StackPanel>("HearHost"); if (host.Children.Count == 0) return; bool locked = !Pro.On;
            if (hearLockBar == null) hearLockBar = ProBar(L.T("آخر كلمة"));
            if (locked && !host.Children.Contains(hearLockBar)) host.Children.Insert(1, hearLockBar);
            if (!locked) host.Children.Remove(hearLockBar);
            for (int i = 1; i < host.Children.Count; i++) if (host.Children[i] != hearLockBar) Grey(host.Children[i], locked);
        }
        // Runs once no dialog is open and the window is on screen
        void WhenFree(Action a)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            t.Tick += delegate { if (exiting || F<Grid>("Overlay").Visibility == Visibility.Visible || !w.IsVisible) return; t.Stop(); a(); };
            t.Start();
        }

        // ---------- the payment window ----------
        static readonly string[] ProFeatures = {
            "فيديو ولقطات بدقة أعلى من 720p وأسرع من 60 FPS", "صوت واحد: تنزيل الصوت وتحويل الفيديو إلى صوت", "فصل الكلام عن الموسيقى: 15 مرة كل 30 يومًا", "آخر كلمة",
            "نشر المقاطع وتعديلها", "ترجمة المقاطع بلغة الكلام نفسها", "أكثر من 4 رياكشنات في العجلة", "أكثر من 30 رياكشنًا من المكتبة" };
        int proTurn; // a newer window stops what an older one was waiting for

        TextBlock Line2(string s, double size, string color, double top) { return new TextBlock { Text = s, FontSize = size, Foreground = B(color), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) }; }
        // Step 1: what Pro gives, then the plans (paid through Paddle)
        void ProOffer(string why, string note = null)
        {
            proTurn++; var p = OpenOverlay(L.Name + " Pro"); p.Width = 560;
            if (!string.IsNullOrEmpty(why)) p.Children.Add(Line2(string.Format(L.T("«{0}» من مزايا Pro."), why), 14.5, "RedHi", -6));
            if (note != null) p.Children.Add(Line2(note, 13.5, "Text", 6));
            var list = new StackPanel { Margin = new Thickness(0, 10, 0, 16) };
            foreach (var f in ProFeatures) { var r = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 3) }; var g = Glyph("", 13); g.Foreground = B("RedHi"); g.Margin = new Thickness(0, 0, 10, 0); r.Children.Add(g); r.Children.Add(new TextBlock { Text = L.T(f), FontSize = 14 }); list.Children.Add(r); }
            p.Children.Add(list);
            if (Pro.On) { p.Children.Add(Line2(L.T("أنت مشترك في Pro. كل المزايا مفتوحة."), 14, "Text", 0)); p.Children.Add(new Border { Height = 16 }); Buttons(p, L.T("إغلاق"), CloseOverlay, null, null); return; }
            p.Children.Add(Line2(string.Format(L.T("بطاقة أو PayPal أو Apple Pay أو Google Pay. الدفع آمن عبر Paddle، واسترداد كامل خلال {0} أيام."), 7), 13, "Dim", 0)); p.Children.Add(new Border { Height = 16 });
            Buttons(p, L.T("اختر باقتك"), delegate { ProWeb(); }, L.T("ليس الآن"), CloseOverlay);
        }
        void Busy(StackPanel p, string say) { p.Children.Add(new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 6, 0, 12) }); p.Children.Add(Line2(say, 13.5, "Dim", 0)); p.Children.Add(new Border { Height = 18 }); }

        // Step 2, the website: signed in, then the plans with their prices from Paddle
        void ProWeb()
        {
            int my = ++proTurn; var p = OpenOverlay(L.T("اختر باقتك")); p.Width = 560;
            if (!Pro.Ready) { p.Children.Add(Note(L.T("الاشتراك غير مجهّز بعد في هذه النسخة."), S("Sub"))); Buttons(p, L.T("رجوع"), delegate { ProOffer(null); }, null, null); return; }
            if (NeedsAccount) { ProAccount(p); return; }
            Busy(p, L.T("نجلب الأسعار…"));
            Task.Factory.StartNew(delegate
            {
                Pro.PlansR r = null; string err = null;
                try { if (!Pro.HasSession) acc.ProSignIn(); r = Pro.Plans(); } catch (Exception e) { Program.Log(e); err = ProError(e); }
                w.Dispatcher.BeginInvoke(new Action(delegate { if (my != proTurn) return; if (err != null) ProFail(err, ProWeb); else ProPlans(r); }));
            });
        }
        // No prices and no payment before signing in with Google or Microsoft: a plan always belongs to an account it can be got back with
        bool NeedsAccount { get { return !acc.CanPay || (!Pro.HasSession && !acc.CanProve); } }
        void ProAccount(StackPanel p)
        {
            bool again = acc.CanPay; p.Width = 620; // the same Microsoft account once more: another account would not have the plan
            p.Children.Add(Note(again ? L.T("لتكمل، ادخل بحساب Microsoft مرة أخرى.") : acc.SignedIn ? string.Format(L.T("الاشتراك يحتاج حساب Google أو Microsoft. أنت داخل الآن بحساب {0}، فادخل بأحدهما لتكمل."), acc.Via)
                : L.T("سجّل الدخول بحساب Google أو Microsoft أولًا: الاشتراك يُربط بحسابك، فيعمل على أجهزتك وتسترجعه متى شئت."), S("Sub")));
            Action google = delegate { CloseOverlay(); SignIn("google", ProWeb); }, microsoft = delegate { CloseOverlay(); SignIn("microsoft", ProWeb); }, back = delegate { ProOffer(null); };
            if (again) { Buttons(p, L.T("الدخول بحساب Microsoft"), microsoft, L.T("رجوع"), back); return; }
            Buttons(p, L.T("الدخول بحساب Google"), google, L.T("رجوع"), back);
            if (!Account.MicrosoftReady) return;
            var m = new Button { Style = S("Primary"), Content = L.T("الدخول بحساب Microsoft"), MinWidth = 110, Margin = new Thickness(10, 0, 0, 0) }; m.Click += delegate { microsoft(); };
            ((StackPanel)p.Children[p.Children.Count - 1]).Children.Insert(1, m);
        }
        void ProFail(string err, Action again)
        {
            var p = OpenOverlay(L.T("تعذّر المتابعة")); p.Children.Add(Note(err, S("Sub")));
            Buttons(p, L.T("حاول مرة أخرى"), again, L.T("إغلاق"), CloseOverlay);
        }
        static string Money(Pro.Price x)
        {
            if (x == null) return "";
            var zero = new[] { "JPY", "KRW", "VND", "CLP" }; double v = zero.Contains(x.currency) ? x.amount : x.amount / 100.0;
            return v.ToString(v % 1 == 0 ? "#,0" : "#,0.00", CultureInfo.InvariantCulture) + " " + x.currency;
        }
        void ProPlans(Pro.PlansR r)
        {
            int my = ++proTurn; var p = OpenOverlay(L.T("اختر باقتك")); p.Width = 580; string pick = "yearly";
            var row = new Grid { Margin = new Thickness(0, 0, 0, 14) }; var cards = new Dictionary<string, Button>();
            string[] plans = { "monthly", "yearly", "lifetime" }; string[] names = { L.T("شهري"), L.T("سنوي"), "Pro Max" };
            Pro.Price[] price = { r.prices.monthly, r.prices.yearly, r.prices.lifetime }; string[] per = { L.T("كل شهر"), L.T("كل سنة"), L.T("مرة واحدة") };
            Action mark = null;
            for (int i = 0; i < 3; i++)
            {
                if (i > 0) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) }); row.ColumnDefinitions.Add(new ColumnDefinition());
                var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                s.Children.Add(new TextBlock { Text = names[i], FontSize = 14, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
                s.Children.Add(new TextBlock { Text = Money(price[i]), FontSize = 19, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
                s.Children.Add(new TextBlock { Text = per[i], FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.75 });
                if (i < 2 && r.trial) s.Children.Add(new TextBlock { Text = string.Format(L.T("{0} أيام مجانًا"), r.trialDays), FontSize = 12, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
                if (i == 1 && price[0] != null && price[1] != null && price[0].amount > 0) { int save = (int)Math.Round(100 - price[1].amount * 100.0 / (price[0].amount * 12)); if (save > 0) s.Children.Add(new TextBlock { Text = string.Format(L.T("وفّر {0}%"), save), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) }); }
                var b = new Button { Content = s, Padding = new Thickness(8, 14, 8, 14), MinHeight = 120 }; string plan = plans[i]; b.Click += delegate { pick = plan; mark(); };
                Grid.SetColumn(b, i * 2); row.Children.Add(b); cards[plan] = b;
            }
            var note = Line2("", 12.5, "Dim", 0);
            mark = delegate
            {
                foreach (var kv in cards) Lit(kv.Value, kv.Key == pick);
                bool trial = pick != "lifetime" && r.trial;
                note.Text = (trial ? string.Format(L.T("تجربة مجانية {0} أيام، مرة واحدة لكل حساب. تحتاج إلى إضافة طريقة دفع، ويُخصم المبلغ تلقائيًا بعد {0} أيام إن لم تلغِ قبلها. إن لم يتم الدفع تُلغى الباقة."), r.trialDays) + "\n" : "")
                    + (pick == "lifetime" ? L.T("دفعة واحدة، وPro Max لك للأبد.") + " " + L.T("فصل الكلام عن الموسيقى 60 مرة كل 30 يومًا.") : L.T("يتجدد الاشتراك تلقائيًا حتى تلغيه من الإعدادات."))
                    + "\n" + string.Format(L.T("يمكنك الإلغاء واسترداد المبلغ كاملًا خلال {0} أيام من الدفع أو التجديد."), r.refundDays);
            };
            p.Children.Add(row); p.Children.Add(note); mark();
            // a discount code, hidden until asked for; and gift codes, which need no payment
            var codes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 10, 0, 0) };
            var code = CodeBox(); code.Visibility = Visibility.Collapsed;
            var ask = new Button { Style = S("Boxed"), Content = L.T("عندك كود خصم؟") }; ask.Click += delegate { ask.Visibility = Visibility.Collapsed; code.Visibility = Visibility.Visible; code.Focus(); };
            var gift = new Button { Style = S("Boxed"), Content = L.T("عندك كود هدية؟") }; gift.Click += delegate { ProGift(); };
            codes.Children.Add(ask); codes.Children.Add(code); codes.Children.Add(gift); p.Children.Add(codes);
            p.Children.Add(Line2(string.Format(L.T("سيُربط Pro بحسابك في {0}: {1}. ادخل بالحساب نفسه لتسترجعه على أي جهاز."), acc.Via, acc.Email), 13, "Dim", 10));
            p.Children.Add(new Border { Height = 12 });
            var say = AgreeLine(p, L.T("قرأت شروط الاستخدام وسياسة الاسترداد، وأوافق عليهما قبل الدفع."), Policy.Terms, Policy.Refund);
            Buttons(p, L.T("متابعة إلى الدفع"), delegate { if (say()) ProCheckout(pick, code.Text.Trim()); }, L.T("رجوع"), delegate { ProOffer(null); });
        }
        // The switch to turn on before paying or cancelling, and the pages it names. False, with a red line, while it is off.
        Func<bool> AgreeLine(Panel p, string text, params string[] pages)
        {
            var box = Policy.Box(text); p.Children.Add(box); var links = Policy.Pages(pages); links.Margin = new Thickness(0, 8, 0, 14); p.Children.Add(links);
            var say = new TextBlock { Style = S("Sub"), Foreground = B("RedHi"), Margin = new Thickness(0, -4, 0, 12), Text = L.T("وافق أولًا لتتابع."), Visibility = Visibility.Collapsed }; p.Children.Add(say);
            box.Checked += delegate { say.Visibility = Visibility.Collapsed; };
            return delegate { if (box.IsChecked == true) return true; say.Visibility = Visibility.Visible; box.Focus(); return false; };
        }
        TextBox CodeBox() { var t = new TextBox { Width = 200, MaxLength = 40, FlowDirection = FlowDirection.LeftToRight, CharacterCasing = CharacterCasing.Upper, Margin = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(t, L.T("الكود")); return t; }
        // The server makes the checkout; the browser shows it; this window waits for the licence
        void ProCheckout(string plan, string code)
        {
            int my = ++proTurn; var p = OpenOverlay(L.T("أكمل الدفع في المتصفح")); Busy(p, L.T("نفتح صفحة الدفع الآمنة…"));
            Buttons(p, L.T("إلغاء"), delegate { proTurn++; CloseOverlay(); }, null, null);
            Task.Factory.StartNew(delegate
            {
                string url = null, err = null; bool badCode = false;
                try { url = Pro.Checkout(plan, code); } catch (Exception e) { Program.Log(e); err = ProError(e); var pe = e as ProException; badCode = pe != null && (pe.Code == "bad_code" || pe.Code.StartsWith("code_")); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (my != proTurn) return;
                    if (err != null) { if (badCode) ProFail(err, ProWeb); else ProFail(err, delegate { ProCheckout(plan, code); }); return; } // a wrong code goes back to the plans
                    if (url == null || !url.StartsWith("https://")) { ProFail(L.T("تعذّر الاتصال بخدمة الدفع. حاول بعد قليل."), delegate { ProCheckout(plan, code); }); return; }
                    Open(url); proCheckoutAt = DateTime.Now; ProWait(my, url);
                }));
            });
        }
        void ProWait(int my, string url)
        {
            var p = OpenOverlay(L.T("أكمل الدفع في المتصفح")); Busy(p, L.T("بعد الدفع تُفعَّل الباقة هنا وحدها خلال ثوانٍ. لا تغلق JesseMode."));
            var again = new Button { Style = S("Flat"), Content = L.T("افتح صفحة الدفع مرة أخرى"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, -10, 0, 12) }; again.Click += delegate { Open(url); }; p.Children.Add(again);
            Buttons(p, L.T("إلغاء"), delegate { proTurn++; CloseOverlay(); }, null, null);
            var late = Line2("", 13, "RedHi", -8); late.Margin = new Thickness(0, -8, 0, 12); late.Visibility = Visibility.Collapsed; p.Children.Insert(p.Children.Count - 1, late);
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) }; var end = DateTime.Now.AddMinutes(30); var slowAt = DateTime.Now.AddMinutes(2); bool asking = false;
            t.Tick += delegate
            {
                if (my != proTurn || DateTime.Now > end || exiting) { t.Stop(); return; }
                if (Pro.On) { t.Stop(); ProWelcome(); return; }
                if (DateTime.Now > slowAt && late.Visibility != Visibility.Visible) { late.Text = L.T("لم يصل تأكيد الدفع بعد. إن كنت دفعت فلا تدفع مرة أخرى: راسلنا على") + " " + Links.Mail + (Pro.ProId != "" ? " — " + Pro.ProId : ""); late.Visibility = Visibility.Visible; }
                if (asking) return; asking = true; ProRefresh(delegate { asking = false; });
            };
            t.Start();
        }
        void ProWelcome()
        {
            proTurn++; var p = OpenOverlay(L.T("أهلًا بك في JesseMode Pro"));
            p.Children.Add(Note(L.T("كل المزايا مفتوحة الآن. شكرًا لدعمك!"), S("Sub")));
            if (Pro.ProId != "") p.Children.Add(Note(L.T("رقم المستخدم:") + " " + Pro.ProId, S("Sub")));
            Buttons(p, L.T("ابدأ"), CloseOverlay, null, null);
        }

        // A gift code from JesseMode (a contest, a friend): Pro without paying. Tied to the account, like a subscription.
        void ProGift()
        {
            int my = ++proTurn; var p = OpenOverlay(L.T("كود هدية")); p.Width = 500;
            if (!Pro.Ready) { p.Children.Add(Note(L.T("الاشتراك غير مجهّز بعد في هذه النسخة."), S("Sub"))); Buttons(p, L.T("إغلاق"), CloseOverlay, null, null); return; }
            if (NeedsAccount) { ProWeb(); return; } // the same sign-in as subscribing
            p.Children.Add(Note(L.T("اكتب الكود الذي وصلك من JesseMode لتحصل على Pro بدون دفع."), S("Sub")));
            var code = CodeBox(); code.Width = 280; code.Margin = new Thickness(0, 4, 0, 14); code.HorizontalAlignment = HorizontalAlignment.Left; code.FontSize = 15; p.Children.Add(code);
            var err = Line2("", 13, "RedHi", 0); p.Children.Add(err);
            Action use = null;
            use = delegate
            {
                string c = code.Text.Trim(); if (c.Length < 4) { err.Text = L.T("هذا الكود غير صحيح. تأكد منه وحاول مرة أخرى."); return; }
                code.IsEnabled = false; err.Text = L.T("نتحقق من الكود…");
                Task.Factory.StartNew(delegate
                {
                    string bad = null; try { if (!Pro.HasSession) acc.ProSignIn(); Pro.Redeem(c); } catch (Exception e) { Program.Log(e); bad = ProError(e); }
                    w.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (my != proTurn) return;
                        if (bad != null) { code.IsEnabled = true; err.Text = bad; code.Focus(); return; }
                        ProChanged(); ProWelcome();
                    }));
                });
            };
            code.KeyDown += (s, e) => { if (e.Key == Key.Enter) use(); };
            Buttons(p, L.T("استخدم الكود"), delegate { use(); }, L.T("إغلاق"), CloseOverlay);
            code.Focus();
        }

        // ---------- the settings: the plan and the User ID (under the email), then subscribing and cancelling ----------
        static string PlanState()
        {
            var l = Pro.Now;
            if (!Pro.On) return L.T("أنت على الباقة المجانية.");
            if (l.Plan == "lifetime") return L.T("Pro Max ينتهي: للأبد.");
            if (l.End <= 0) return L.T("Pro ينتهي: للأبد.");
            if (l.Plan == "gift") return string.Format(L.T("Pro ينتهي في {0}."), Day(l.End)); // a gift is not called a gift: only its end
            if (l.Status == "trialing") return string.Format(L.T("تجربة مجانية حتى {0}، ثم يُخصم الاشتراك تلقائيًا."), Day(l.TrialEnd));
            return string.Format(l.Renews ? L.T("Pro {0}. يتجدد تلقائيًا في {1}.") : L.T("Pro {0}. ينتهي في {1} ولن يتجدد."), l.Plan == "yearly" ? L.T("سنوي") : L.T("شهري"), Day(l.End));
        }
        void PlanPart(Panel p)
        {
            if (!Pro.Ready) return;
            p.Children.Add(new TextBlock { Text = PlanState(), FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) });
            if (Pro.ProId == "") return;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            row.Children.Add(new TextBlock { Text = L.T("رقم المستخدم:"), Style = S("Sub"), VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = Pro.ProId, FontFamily = new FontFamily("Consolas"), FontSize = 14, FontWeight = FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            var copy = new Button { Style = S("Flat"), Content = Glyph("\uE8C8", 13), Padding = new Thickness(8, 5, 8, 5), ToolTip = L.T("نسخ") }; System.Windows.Automation.AutomationProperties.SetName(copy, L.T("نسخ رقم المستخدم"));
            copy.Click += delegate { try { Clipboard.SetText(Pro.ProId); ShowToast(L.T("نُسخ رقم المستخدم")); } catch (Exception) { } }; row.Children.Add(copy); p.Children.Add(row);
        }
        void ProPart(Panel p)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal }; head.Children.Add(new TextBlock { Style = S("H2"), Text = L.Name + (Pro.IsMax ? " Pro Max" : " Pro") }); p.Children.Add(head);
            if (!Pro.Ready) { p.Children.Add(Note(L.T("الاشتراك غير مجهّز بعد في هذه النسخة."), S("Sub"))); return; }
            var l = Pro.Now; bool on = Pro.On;
            if (on) { var tag = ProTag(10, false); tag.Margin = new Thickness(10, 0, 0, 0); tag.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(tag); }
            if (!acc.SignedIn) p.Children.Add(new TextBlock { Text = PlanState(), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) }); // signed in: it is under the email
            var b = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            if (!on)
            {
                var get = new Button { Style = S("Primary"), Content = L.T("اشترك في Pro"), Padding = new Thickness(22, 10, 22, 10), Margin = new Thickness(0, 0, 10, 0) }; get.Click += delegate { ProOffer(null); }; b.Children.Add(get);
            }
            else if (l != null && l.Pro && l.Src == "gift")
            {
                // a gift is not paid, so there is nothing to cancel or refund; when it ends, «اشترك» comes back
                var get = new Button { Style = S("Primary"), Content = L.T("اشترك في Pro"), Padding = new Thickness(22, 10, 22, 10), Margin = new Thickness(0, 0, 10, 0) }; get.Click += delegate { ProOffer(null); }; if (l.Plan != "lifetime") b.Children.Add(get);
            }
            else if (l != null && l.Pro)
            {
                // where «اشترك» was: «إلغاء الاشتراك». Within 7 days of paying: at once, with the money back. Later: the renewal stops.
                // Nothing left to cancel (for life, or the renewal is off already): greyed, and it says why.
                bool can = Pro.CanCancel;
                var cancel = new Button { Content = L.T("إلغاء الاشتراك"), Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 10, 0), Opacity = can ? 1 : 0.45 };
                if (can) cancel.Foreground = B("RedHi"); cancel.ToolTip = Pro.CanRefund && !l.NothingPaid ? string.Format(L.T("يمكنك الإلغاء واسترداد المبلغ حتى {0}."), Day(l.RefundUntil)) : Pro.CanRefund ? null : L.T("انتهت مدة الإلغاء مع الاسترداد.");
                cancel.Click += delegate { if (Pro.CanCancel) ProAskCancel(); else ProPassed(); }; b.Children.Add(cancel);
                // auto-renew is its own switch, apart from cancelling: off = Pro stays until the end and nothing more is charged; on = Paddle charges at the next date
                if (l.Src == "paddle" && l.Plan != "lifetime")
                {
                    var renew = new CheckBox { Content = L.T("التجديد التلقائي"), IsChecked = l.Renews, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0), ToolTip = l.Renews ? string.Format(L.T("يتجدد ويُخصم تلقائيًا في {0}."), Day(l.End)) : string.Format(L.T("لن يتجدد. يبقى Pro حتى {0}."), Day(l.End)) };
                    renew.Click += delegate { bool want = renew.IsChecked == true; renew.IsChecked = !want; if (want) ProDoCancel("resume"); else ProAskStop(); }; b.Children.Add(renew);
                }
            }
            if (!on || (l != null && l.Src == "gift" && l.Plan != "lifetime")) { var gift = new Button { Style = S("Boxed"), Content = L.T("عندك كود هدية؟") }; gift.Click += delegate { ProGift(); }; b.Children.Add(gift); }
            p.Children.Add(b);
        }
        static string Day(long ms) { return ms <= 0 ? "" : Pro.Time(ms).ToString(L.Lang == "en" ? "MMM d, yyyy" : L.En ? "d MMM yyyy" : "d/M/yyyy", L.En ? CultureInfo.GetCultureInfo(L.Lang == "en" ? "en-US" : L.Lang) : CultureInfo.InvariantCulture); }

        void ProAskCancel()
        {
            var l = Pro.Now; bool trial = l != null && l.Status == "trialing", now = Pro.CanRefund; // not now: past the 7 days, only the renewal stops
            var p = OpenOverlay(L.T("إلغاء الاشتراك؟"));
            p.Children.Add(Note(trial ? L.T("تنتهي التجربة المجانية الآن وترجع إلى الباقة المجانية. لم يُخصم منك أي مبلغ.") : !now ? string.Format(L.T("انتهت مدة الاسترداد ({0} أيام من الدفع)، لذلك لا يُرد المبلغ. يبقى Pro يعمل حتى {1} ثم يتوقف، ولن يُخصم منك شيء بعدها."), 7, l == null ? "" : Day(l.End)) : l != null && l.NothingPaid ? L.T("ينتهي Pro الآن وترجع إلى الباقة المجانية. لم يُخصم منك أي مبلغ.") : L.T("ينتهي Pro الآن وترجع إلى الباقة المجانية، ويُرد إليك المبلغ كاملًا إلى طريقة الدفع نفسها خلال أسبوعين."), S("Sub")));
            p.Children.Add(new TextBlock { Text = L.T("ما سبب الإلغاء؟"), FontSize = 14.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 8) });
            string why = null; var picks = new WrapPanel();
            var head = new TextBlock { Style = S("Sub"), Text = L.T("تفاصيل (اختياري)"), Margin = new Thickness(0, 6, 0, 6) }; var more = new TextBox { MaxLength = 300 };
            var say = new TextBlock { Style = S("Sub"), Foreground = B("RedHi"), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            foreach (var k in CancelReasons)
            {
                string reason = k; var r = new RadioButton { Style = S("Chip"), GroupName = "cancelwhy", Content = L.T(k), Margin = new Thickness(0, 0, 6, 6) };
                r.Checked += delegate { why = reason; bool own = reason == CancelOther; head.Text = own ? L.T("اكتب سبب الإلغاء") : L.T("تفاصيل (اختياري)"); say.Visibility = Visibility.Collapsed; if (own) more.Focus(); }; picks.Children.Add(r);
            }
            p.Children.Add(picks);
            p.Children.Add(head); System.Windows.Automation.AutomationProperties.SetName(more, L.T("تفاصيل (اختياري)")); p.Children.Add(more);
            p.Children.Add(say);
            p.Children.Add(new Border { Height = 14 });
            var agreed = AgreeLine(p, L.T("قرأت سياسة الاسترداد، وأوافق عليها قبل إلغاء الاشتراك."), Policy.Refund);
            Buttons(p, L.T("إرسال وإلغاء الاشتراك"), delegate
            {
                string d = more.Text.Trim();
                if (why == null) { say.Text = L.T("اختر سبب الإلغاء أولًا."); say.Visibility = Visibility.Visible; return; }
                if (why == CancelOther && d == "") { say.Text = L.T("اكتب سبب الإلغاء"); say.Visibility = Visibility.Visible; more.Focus(); return; } // their own reason has to say something
                if (!agreed()) return;
                ProDoCancel(now ? "refund" : "end", d == "" ? why : why + " — " + d); // sent in Arabic: it is for the developer
            }, L.T("تراجع"), CloseOverlay);
        }
        const string CancelOther = "سبب آخر";
        static readonly string[] CancelReasons = { "السعر مرتفع", "لا أستخدم البرنامج كثيرًا", "تنقصني ميزة أحتاجها", "واجهت أعطالًا أو مشاكل", "وجدت برنامجًا آخر", CancelOther };
        // Past the 7 days: no refund. Stopping the renewal is always possible (the law asks for it), Pro stays until the end.
        void ProPassed()
        {
            var l = Pro.Now; var p = OpenOverlay(L.T("لقد تجاوزت المدة المحددة"));
            p.Children.Add(Note(string.Format(L.T("الإلغاء مع استرداد المبلغ متاح خلال {0} أيام فقط من الدفع أو التجديد، وقد مرّت هذه المدة."), 7), S("Sub")));
            if (l != null && l.Pro && l.Plan != "lifetime" && l.Renews && l.Src == "paddle")
            {
                p.Children.Add(Note(string.Format(L.T("يمكنك إيقاف التجديد التلقائي: يبقى Pro يعمل حتى {0} ثم ترجع إلى الباقة المجانية، دون خصم جديد."), Day(l.End)), S("Sub")));
                Buttons(p, L.T("إيقاف التجديد التلقائي"), delegate { ProDoCancel("end"); }, L.T("إغلاق"), CloseOverlay); return;
            }
            Buttons(p, L.T("إغلاق"), CloseOverlay, null, null);
        }
        // Stopping the renewal: asked first, Pro stays until the paid time ends
        void ProAskStop()
        {
            var l = Pro.Now; var p = OpenOverlay(L.T("إيقاف التجديد التلقائي؟"));
            p.Children.Add(Note(string.Format(L.T("يبقى Pro يعمل حتى {0} ثم يتوقف، ولن يُخصم منك شيء بعدها. تستطيع تشغيل التجديد مرة أخرى قبل ذلك التاريخ."), l == null ? "" : Day(l.End)), S("Sub")));
            Buttons(p, L.T("إيقاف التجديد"), delegate { ProDoCancel("end"); }, L.T("تراجع"), CloseOverlay);
        }
        void ProDoCancel(string mode, string reason = null)
        {
            int my = ++proTurn; var p = OpenOverlay(mode == "refund" ? L.T("إلغاء الاشتراك") : L.T("التجديد التلقائي")); Busy(p, L.T("لحظة…"));
            Task.Factory.StartNew(delegate
            {
                string err = null; bool passed = false, money = false;
                try { money = Pro.Cancel(mode, reason); }
                catch (ProException e) { passed = e.Code == "window_passed"; if (!passed) err = ProError(e); }
                catch (Exception e) { Program.Log(e); err = ProError(e); }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (my != proTurn) return;
                    if (passed) { ProPassed(); return; }
                    if (err != null) { ProFail(err, delegate { ProDoCancel(mode, reason); }); return; }
                    var d = OpenOverlay(mode == "resume" ? L.T("عاد التجديد التلقائي") : mode == "end" ? L.T("أُوقف التجديد التلقائي") : L.T("أُلغي الاشتراك"));
                    if (mode == "resume") { var nl = Pro.Now; d.Children.Add(Note(string.Format(L.T("سيتجدد Pro ويُخصم تلقائيًا في {0}."), nl == null ? "" : Day(nl.End)), S("Sub"))); Buttons(d, L.T("حسنًا"), CloseOverlay, null, null); ProChanged(); return; }
                    d.Children.Add(Note(mode == "end" ? L.T("يبقى Pro يعمل حتى نهاية المدة المدفوعة، ولن يُخصم منك شيء بعدها.") : money ? L.T("رجعت إلى الباقة المجانية. سيُرد إليك المبلغ كاملًا إلى طريقة الدفع نفسها خلال أسبوعين.") : L.T("رجعت إلى الباقة المجانية. لم يُخصم منك أي مبلغ، فلا يوجد مبلغ يُرد."), S("Sub")));
                    Buttons(d, L.T("حسنًا"), CloseOverlay, null, null); ProChanged();
                }));
            });
        }
    }
}
