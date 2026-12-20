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
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace JesseMode
{
    // Global shortcuts
    partial class MainUi
    {
        // ---------- hotkeys ----------
        static readonly string[,] Actions = { { "act:toggle", "تبديل: صوت عادي / معدّل" }, { "act:next", "الصوت التالي" }, { "act:prev", "الصوت السابق" }, { "act:mute", "كتم المايك" }, { "act:monitor", "اسمع نفسي" }, { "act:stop", "إيقاف كل الرياكشنات" }, { "act:moments", "المقتطفات: تشغيل وإيقاف" }, { "act:clip", "المقتطفات: احفظ اللقطة" }, { "act:shot", "صوّر الشاشة" }, { "act:rec", "بدء التسجيل وإنهاؤه" }, { "act:pause", "إيقاف التسجيل مؤقتًا" }, { "act:cross", "إظهار التصويب وإخفاؤه" }, { "act:bubble", "إظهار الأيقونة الصغيرة وإخفاؤها" }, { "act:noise", "الضوضاء البيضاء: تشغيل وإيقاف" }, { "act:hear-save", "آخر كلمة: احفظ آخر الثواني" }, { "act:hear-play", "آخر كلمة: أعد آخر صوت محفوظ" }, { "act:wheel", "عجلة الرياكشنات (اضغط مع الاستمرار)" } };

        string KeyText(string action) { var h = st.Hotkeys.FirstOrDefault(x => x.Action == action); return h == null ? "" : Describe(h); }
        internal static string Describe(Hotkey h)
        {
            string s = "";
            if ((h.Mods & 2) != 0) s += "Ctrl + "; if ((h.Mods & 1) != 0) s += "Alt + "; if ((h.Mods & 4) != 0) s += "Shift + ";
            if (h.Vk == 0) return s.Substring(0, s.Length - 3);
            Key k = KeyInterop.KeyFromVirtualKey(h.Vk); string n = k.ToString();
            if (k >= Key.D0 && k <= Key.D9) n = n.Substring(1); else if (n.StartsWith("NumPad")) n = "Num " + n.Substring(6); else if (n.StartsWith("Oem")) n = OemName(h.Vk, n); else if (h.Vk == 20) n = "Caps Lock"; // Windows calls it Capital
            return s + n;
        }
        static string OemName(int vk, string fallback)
        {
            switch (vk) { case 0xBA: return ";"; case 0xBB: return "="; case 0xBC: return ","; case 0xBD: return "-"; case 0xBE: return "."; case 0xBF: return "/"; case 0xC0: return "`"; case 0xDB: return "["; case 0xDC: return "\\"; case 0xDD: return "]"; case 0xDE: return "'"; default: return fallback; }
        }

        // The shortcut made of Ctrl + Alt alone (only one function can have it): watched, as it cannot be registered
        DispatcherTimer chordT; string chordAct; readonly Chord chord = new Chord(); bool chordTyped;
        void ChordTick()
        {
            bool held = Down(0x11) && Down(0x12), other = false;
            if (held) for (int vk = 1; vk < 255 && !other; vk++) other = vk != 0x11 && vk != 0x12 && (vk < 0xA2 || vk > 0xA5) && Down(vk);
            if (chord.Step(held, other, chordAct == "act:wheel", (long)(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency))) Act(chordAct);
        }
        void UnregisterAll() { foreach (var id in hotIds.Keys) UnregisterHotKey(hwnd, id); hotIds.Clear(); hotFailed.Clear(); chordAct = null; if (chordT != null) chordT.Stop(); }
        void RegisterHotkeys()
        {
            if (hwnd == IntPtr.Zero) return;
            UnregisterAll(); int n = 100;
            foreach (var h in st.Hotkeys)
            {
                n++;
                if (h.Vk == 0)
                {
                    chordAct = h.Action; if (chordT == null) { chordT = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) }; chordT.Tick += delegate { ChordTick(); }; }
                    chordT.Start(); continue;
                }
                if (RegisterHotKey(hwnd, n, (uint)h.Mods | 0x4000u, (uint)h.Vk)) hotIds[n] = h.Action; else hotFailed.Add(h.Action);
            }
        }
        // A shortcut another program holds works here as soon as that program lets go of it: no restart
        void RetryHotkeys()
        {
            if (hotFailed.Count == 0 || hwnd == IntPtr.Zero) return; int n = 100; bool got = false;
            foreach (var h in st.Hotkeys) { n++; if (h.Vk != 0 && !hotIds.ContainsKey(n) && hotFailed.Contains(h.Action) && RegisterHotKey(hwnd, n, (uint)h.Mods | 0x4000u, (uint)h.Vk)) { hotIds[n] = h.Action; got = true; } }
            if (!got) return; n = 100; hotFailed.Clear(); foreach (var h in st.Hotkeys) { n++; if (h.Vk != 0 && !hotIds.ContainsKey(n)) hotFailed.Add(h.Action); }
            if (w.IsVisible) RefreshKeys();
        }
        IntPtr Hook(IntPtr h, int msg, IntPtr wp, IntPtr lp, ref bool handled)
        {
            string a; if (msg == 0x0312 && hotIds.TryGetValue(wp.ToInt32(), out a)) { Act(a); handled = true; }
            // WM_SETTINGCHANGE "ImmersiveColorSet": the Windows light/dark choice changed (it comes several times, so wait a moment)
            if (msg == 0x001A && lp != IntPtr.Zero && Marshal.PtrToStringUni(lp) == "ImmersiveColorSet") { if (themeWait == null) { themeWait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) }; themeWait.Tick += delegate { themeWait.Stop(); FollowWindows(); }; } themeWait.Stop(); themeWait.Start(); }
            return IntPtr.Zero;
        }

        // ---------- the shortcuts page: one box to add, and the list under it ----------
        string keysSig, keyAct = "act:toggle"; Hotkey keyNew; Button keyBox; TextBlock keyNote; FrameworkElement keyCard; Action captureEnd;
        static int KindOf(string a) { return a.StartsWith("voice:") ? 1 : a.StartsWith("sound:") ? 2 : 0; }
        List<KeyValuePair<string, string>> Functions(int kind)
        {
            var l = new List<KeyValuePair<string, string>>(); Action<string, string> add = delegate(string a, string n) { l.Add(new KeyValuePair<string, string>(a, n)); };
            if (kind == 0) for (int i = 0; i < Actions.GetLength(0); i++) add(Actions[i, 0], L.T(Actions[i, 1]));
            if (kind == 1) foreach (var v in voices.OrderByDescending(x => x.Custom)) add("voice:" + v.Id, v.Name);
            if (kind == 2) foreach (var s in sounds.OrderByDescending(x => x.File != null)) add("sound:" + s.Id, s.Name);
            return l;
        }
        // Null when the voice or reaction no longer exists
        string ActionName(string a) { return Functions(KindOf(a)).Where(x => x.Key == a).Select(x => x.Value).FirstOrDefault(); }

        // Builds the page only when something on it changed, so opening the tab is instant
        void RefreshKeys()
        {
            if (ActionName(keyAct) == null) { keyAct = "act:toggle"; keyNew = null; }
            string sig = keyAct + (keyNew == null ? "" : Describe(keyNew)) + "/" + string.Join("|", st.Hotkeys.Select(h => h.Action + h.Mods + "," + h.Vk)) + "/" + string.Join("|", hotFailed) + "/" + string.Join("|", voices.Select(v => v.Id + v.Name)) + "/" + string.Join("|", sounds.Select(s => s.Id + s.Name));
            if (sig == keysSig) return; keysSig = sig;
            var p = F<StackPanel>("KeyList"); p.Children.Clear(); int kind = KindOf(keyAct); var fns = Functions(kind);

            var c = new StackPanel(); var h1 = Head(L.T("إضافة اختصار")); h1.Margin = new Thickness(0, 0, 0, 8); c.Children.Add(h1);
            c.Children.Add(Row(L.T("النوع"), Pick(new[] { L.T("التحكم"), L.T("الأصوات"), L.T("الرياكشنات") }, kind, delegate(int i) { var f = Functions(i); if (f.Count > 0) ChooseKey(f[0].Key); })));
            c.Children.Add(Row(L.T("الوظيفة"), Pick(fns.Select(x => x.Value).ToArray(), fns.FindIndex(x => x.Key == keyAct), delegate(int i) { ChooseKey(fns[i].Key); })));
            keyBox = new Button { Height = 42, FontSize = 14, FlowDirection = FlowDirection.LeftToRight }; keyBox.Click += delegate { BeginKey(); }; keyBox.LostFocus += delegate { EndCapture(); }; keyBox.IsVisibleChanged += delegate { if (!keyBox.IsVisible) EndCapture(); };
            c.Children.Add(Row(L.T("الاختصار"), keyBox));
            keyNote = new TextBlock { Style = S("Sub"), Margin = new Thickness(0, 4, 0, 0) }; c.Children.Add(keyNote);
            // no Save button: the keys are saved as soon as they are pressed
            keyCard = Box(c, 18); keyCard.Margin = new Thickness(0, 10, 0, 4); p.Children.Add(keyCard); KeyFace();

            p.Children.Add(new TextBlock { Style = S("H2"), Text = L.T("اختصاراتك") }); int shown = 0;
            foreach (var h in st.Hotkeys) { string n = ActionName(h.Action); if (n == null) continue; shown++; KeyRow(p, h, n); }
            if (shown == 0) p.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("لم تضف اختصارات بعد.") });
        }
        // The page is rebuilt after the list that was clicked has finished with the click
        void ChooseKey(string a) { if (a == keyAct) return; keyAct = a; keyNew = null; w.Dispatcher.BeginInvoke(new Action(RefreshKeys)); }
        // From anywhere in the program: open the box with this function already chosen
        void GoKey(string a)
        {
            CloseOverlay(); keyAct = a; keyNew = null; F<RadioButton>("NavSettings").IsChecked = true; ShowTab("Keys"); RefreshKeys(); F<ScrollViewer>("SetKeys").ScrollToTop();
            w.Dispatcher.BeginInvoke(new Action(delegate { if (keyCard != null) Fx.Pop(keyCard, 0.95); if (keyBox != null) keyBox.Focus(); }), DispatcherPriority.Input);
        }
        Hotkey Same(Hotkey h) { return st.Hotkeys.FirstOrDefault(x => x.Mods == h.Mods && x.Vk == h.Vk && x.Action != keyAct && ActionName(x.Action) != null); }
        void KeyFace()
        {
            string k = keyNew != null ? Describe(keyNew) : KeyText(keyAct); var other = keyNew == null ? null : Same(keyNew);
            keyBox.Content = capture != null ? L.T("اضغط المفاتيح الآن…") : k == "" ? L.T("اضغط هنا لاختيار المفاتيح") : k; keyBox.BorderBrush = B(capture != null ? "RedHi" : "Line");
            keyNote.Foreground = B(other != null || (capture == null && hotFailed.Contains(keyAct) && keyNew == null) ? "RedHi" : "Dim");
            keyNote.Text = capture != null ? L.T("مثال: Ctrl + Alt + 1 أو F9 أو مفاتيح الأرقام الجانبية. مفتاح Esc للإلغاء.") : other != null ? L.T("مستخدم الآن في: ") + ActionName(other.Action) + ". " + L.T("إذا حفظته، سيُنقل إلى هذه الوظيفة.") : keyNew == null && hotFailed.Contains(keyAct) ? L.T("مستخدم في برنامج آخر") : "";
        }
        void BeginKey()
        {
            if (capture != null) return; keyBox.Focus(); UnregisterAll();
            chordTyped = false; capture = delegate(Hotkey h) { keyNew = h; EndCapture(); w.Dispatcher.BeginInvoke(new Action(AddKey)); }; captureEnd = KeyFace; KeyFace();
        }
        void EndCapture() { if (capture == null) return; capture = null; RegisterHotkeys(); var e = captureEnd; captureEnd = null; if (e != null) e(); }
        void AddKey()
        {
            if (keyNew == null) { ShowToast(L.T("اختر المفاتيح أولًا.")); keyBox.Focus(); return; }
            var h = keyNew; string a = keyAct; bool moved = Same(h) != null; keyNew = null;
            st.Hotkeys.RemoveAll(x => x.Action == a || (x.Mods == h.Mods && x.Vk == h.Vk)); h.Action = a; st.Hotkeys.Add(h); KeysChanged();
            ShowToast(hotFailed.Contains(a) ? L.T("هذا الاختصار محجوز لبرنامج آخر، اختر غيره") : moved ? L.T("نُقل الاختصار من استخدامه السابق") : L.T("تم حفظ الاختصار: ‎") + Describe(h));
        }
        void KeyRow(Panel p, Hotkey h, string name)
        {
            string a = h.Action; var g = new Grid { Margin = new Thickness(14, 7, 8, 7) };
            g.Children.Add(new TextBlock { Text = name, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center });
            var sp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right }; bool failed = hotFailed.Contains(a);
            if (failed) sp.Children.Add(new TextBlock { Text = L.T("مستخدم في برنامج آخر"), Foreground = B("RedHi"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            sp.Children.Add(new TextBlock { Text = Describe(h), FlowDirection = FlowDirection.LeftToRight, FontWeight = FontWeights.SemiBold, Foreground = B(failed ? "RedHi" : "Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) });
            var b = new Button { Content = L.T("تغيير") }; System.Windows.Automation.AutomationProperties.SetName(b, L.T("تغيير") + ": " + name); b.Click += delegate { GoKey(a); }; sp.Children.Add(b);
            var x = new Button { Style = S("Flat"), Content = "✕", Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("إزالة الاختصار") }; System.Windows.Automation.AutomationProperties.SetName(x, L.T("إزالة الاختصار") + ": " + name); x.Click += delegate { ClearKey(a); }; sp.Children.Add(x);
            g.Children.Add(sp); p.Children.Add(new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 5), Child = g });
        }
        void KeysChanged() { RegisterHotkeys(); RefreshVoices(); RefreshSounds(); keysSig = null; RefreshKeys(); foreach (var k in keyHosts) k(); BuildEditor(); SaveNow(); }
        void ClearKey(string a) { st.Hotkeys.RemoveAll(h => h.Action == a); KeysChanged(); }

        void OnKey(object o, KeyEventArgs e)
        {
            if (capture == null) { if (e.Key == Key.Escape && F<Grid>("Overlay").Visibility == Visibility.Visible && st.FirstRunDone) { CloseOverlay(); e.Handled = true; } return; }
            e.Handled = true;
            Key k = e.Key == Key.System ? e.SystemKey : (e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key);
            if (k == Key.Escape) { EndCapture(); return; }
            if (IsModifier(k)) { chordTyped = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Alt); return; }
            chordTyped = false; if (k == Key.None || k == Key.DeadCharProcessed) return;
            int m = 0; var md = Keyboard.Modifiers;
            if ((md & ModifierKeys.Alt) != 0) m |= 1; if ((md & ModifierKeys.Control) != 0) m |= 2; if ((md & ModifierKeys.Shift) != 0) m |= 4;
            bool alone = (k >= Key.F1 && k <= Key.F24) || (k >= Key.NumPad0 && k <= Key.Divide) || k == Key.Pause || k == Key.Scroll || k == Key.Insert || (k >= Key.BrowserBack && k <= Key.LaunchApplication2);
            if ((m & 3) == 0 && !alone) { ShowToast(L.T("أضف Ctrl أو Alt حتى لا يتعطل هذا المفتاح أثناء الكتابة")); return; }
            capture(new Hotkey { Mods = m, Vk = KeyInterop.VirtualKeyFromKey(k) });
        }

        static bool IsModifier(Key k) { return k == Key.LeftCtrl || k == Key.RightCtrl || k == Key.LeftAlt || k == Key.RightAlt || k == Key.LeftShift || k == Key.RightShift || k == Key.LWin || k == Key.RWin; }
        // Ctrl + Alt let go while capturing, with nothing else pressed: that is the shortcut
        void OnKeyUp(object o, KeyEventArgs e)
        {
            if (capture == null || !chordTyped) return;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key; if (!IsModifier(k)) return;
            e.Handled = true; chordTyped = false; capture(new Hotkey { Mods = 3, Vk = 0 });
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    }
}
