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
    // Audio settings and devices
    partial class MainUi
    {
        // ---------- settings ----------
        class Dev { public string Id, Name; public override string ToString() { return Name; } }
        void WireSettings()
        {
            Slide("SlMic", "LbMic", st.MicGain, delegate(double d) { st.MicGain = d; }); Slide("SlMon", "LbMon", st.MonVol, delegate(double d) { st.MonVol = d; });
            Check("CkAgc", st.AutoGain, delegate(bool b) { st.AutoGain = b; });
            Check("CkRaw", !st.WinMicFx, delegate(bool b) { if (st.WinMicFx == !b || (st.OutId == Engine.Voice && voiceReady)) return; st.WinMicFx = !b; AudioStream.RawMic = b; eng.RestartMic(); }); Slide("SlStrength", "LbStrength", st.Strength, delegate(double d) { st.Strength = d; QueueVoice(); });
            WireNotify();
            Check("CkClick", st.ClickSound, delegate(bool b) { st.ClickSound = Click.Enabled = b; }); Slide("SlClick", "LbClick", st.ClickVol, delegate(double d) { st.ClickVol = d; Click.Volume(d); }); F<Slider>("SlClick").PreviewMouseLeftButtonUp += delegate { Click.Play(); }; WireTabs();
            F<Button>("BtnSite").Visibility = Links.Site == "" ? Visibility.Collapsed : Visibility.Visible; F<Button>("BtnSite").Click += delegate { Open(Links.Site); };
            F<Button>("BtnLicense").Click += delegate { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("rnnoise.txt")) using (var r = new StreamReader(s)) { var p = OpenOverlay("RNNoise"); p.Children.Add(new ScrollViewer { Height = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 14), Content = new TextBlock { Style = S("Sub"), FlowDirection = FlowDirection.LeftToRight, Text = r.ReadToEnd() } }); Buttons(p, L.T("إغلاق"), CloseOverlay, null, null); } };
            { var sd = F<Slider>("SlDelay"); var ld = F<TextBlock>("LbDelay"); sd.Value = st.DelaySec; Action show = delegate { ld.Text = string.Format(L.T("{0} ث"), st.DelaySec); }; show(); sd.ValueChanged += delegate { st.DelaySec = (int)Math.Round(sd.Value); show(); SoundHelpRow(); Dirty(); }; }
            Check("CkTray", st.CloseToTray, delegate(bool b) { st.CloseToTray = b; });
            Check("CkGpu", !st.SoftDraw, delegate(bool b) { if (st.SoftDraw == !b) return; st.SoftDraw = !b; ShowToast(L.T("يتغيّر بعد إعادة تشغيل JesseMode")); });
            Check("CkStart", st.StartWithWindows, delegate(bool b) { st.StartWithWindows = b; SetStartup(b); });
            if (Program.Packaged)
            {
                var ck = F<CheckBox>("CkStart"); var host = (Panel)ck.Parent; ck.Visibility = Visibility.Collapsed;
                var b = new Button { Style = S("Flat"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 0, 0, 0), Content = L.T("التشغيل مع Windows: من إعدادات بدء التشغيل في Windows") };
                b.Click += delegate { Open("ms-settings:startupapps"); }; host.Children.Insert(host.Children.IndexOf(ck) + 1, b);
            }
            WireDev(F<ComboBox>("CbMic"), 0); WireDev(F<ComboBox>("CbOut"), 1); WireDev(F<ComboBox>("CbMon"), 2);
            F<ContentControl>("CableHelp").ToolTip = L.T("يجهّز JesseMode مايكه بنفسه عند أول تشغيل، بموافقة واحدة من Windows. لا حاجة لتثبيت أي برنامج آخر.\nيبقى مايكك المعتاد في Discord والألعاب كما هو، ويسمعون منه صوتك المعدّل ما دام JesseMode يعمل. حين تغلق JesseMode يرجع صوتك الطبيعي، وحين تزيل JesseMode يرجع مايكك كما كان.");
            F<Button>("BtnCable").Click += delegate { if (voiceReady && voiceOnMic) AskRemoveMic(); else SetupMic(null); }; // a mic that is not covered yet: set up again, which covers it
            FixOut(); WireNpPos(); WheelSettings();
        }
        bool voiceReady, voiceOnMic = true; // JesseMode's own mic is set up; and on the mic in use
        // The changed voice goes into JesseMode's own mic (an effect on the real mic) once it is set up; an older VB-CABLE setup keeps working until then
        void FixOut()
        {
            voiceReady = VoiceFx.Installed;
            if (voiceReady || Devices.FindCable(Devices.Render) == null) { if (st.OutId != Engine.Voice) { st.OutId = eng.OutId = Engine.Voice; eng.RestartOut(); eng.RestartMon(); Dirty(); } }
            else { var cab = Devices.FindCable(Devices.Render); if (st.OutId != cab.Id) { st.OutId = eng.OutId = cab.Id; eng.RestartOut(); eng.RestartMon(); Dirty(); } }
            string mic = Devices.ResolveId(st.MicId, Devices.Capture); var m = Devices.List(Devices.Capture).FirstOrDefault(x => x.Id == mic);
            voiceOnMic = !voiceReady || m == null || VoiceFx.VirtualName(m.Name) || VoiceFx.OnMic(mic);
            // JesseMode must hear the mic without effects: with them it would hear its own voice coming back
            bool own = st.OutId == Engine.Voice && voiceReady; var ck = F<CheckBox>("CkRaw");
            AudioStream.RawMic = own || !st.WinMicFx; ck.IsEnabled = !own; ck.IsChecked = AudioStream.RawMic;
            ck.ToolTip = own ? L.T("مايك JesseMode يحتاج الصوت الخام دائمًا، وإلا سمع JesseMode صوته المعدّل يرجع إليه.") : null;
            // set up by itself; the button shows only when that did not happen. The Store version also takes it off here:
            // removing a Store app runs nothing of ours, so its uninstall cannot do it
            var cb = F<Button>("BtnCable"); cb.Visibility = voiceReady && voiceOnMic && !Program.Packaged ? Visibility.Collapsed : Visibility.Visible;
            cb.Content = voiceReady && voiceOnMic ? L.T("إزالة مايك JesseMode") : L.T("جهّز مايك JesseMode");
            var cur = Devices.List(Devices.Render).FirstOrDefault(x => x.Id == st.OutId);
            F<TextBlock>("OutFixed").Text = st.OutId == Engine.Voice ? L.T("مايك JesseMode") : cur != null ? "‎" + cur.Name + "‎" : (st.OutId == "none" ? L.T("بدون مخرج") : L.T("جهّز مايك JesseMode من الزر في الأسفل"));
            VoiceState();
        }
        // What the JesseMode mic is doing now, under its button
        void VoiceState()
        {
            string s; bool bad = false;
            if (!voiceReady) s = st.OutId == Engine.Voice ? L.T("غير مجهّز بعد: لن يسمعك أصحابك بصوتك المعدّل.") : L.T("تستخدم الآن VB-CABLE. جهّز مايك JesseMode لتستغني عنه.");
            else if (eng.VoiceLoop) { s = L.T("تعذّر فصل صوتك الحقيقي عن صوت JesseMode في هذا المايك، لذلك أوقفناه حتى لا يتكرر صوتك."); bad = true; }
            else if (!voiceOnMic) { s = L.T("هذا المايك جديد على JesseMode، فلن يسمع أصحابك صوتك المعدّل منه. اضغط «جهّز مايك JesseMode» ليشمله."); bad = true; }
            else s = eng.VoiceHeard ? L.T("يعمل: Discord والألعاب تسمع صوتك المعدّل من مايكك.") : L.T("جاهز: اختر مايكك المعتاد في Discord أو اللعبة.");
            var t = F<TextBlock>("VoiceSt"); if (t.Text == s) return;
            t.Text = s; t.Foreground = B(bad ? "RedHi" : "Dim");
        }
        // Where the song window (AUX) appears: one long button that opens the three choices
        void WireNpPos()
        {
            var b = F<Button>("BtnNpPos"); string[] ids = { "right", "center", "left" }; string[] names = { L.T("يمين الشاشة"), L.T("وسط الشاشة"), L.T("يسار الشاشة") };
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold }; var arrow = Glyph("", 11); DockPanel.SetDock(arrow, L.En ? Dock.Right : Dock.Left);
            var dp = new DockPanel(); dp.Children.Add(arrow); dp.Children.Add(text); b.Content = dp;
            Action show = delegate { text.Text = names[Math.Max(0, Array.IndexOf(ids, st.NpPos))]; }; show();
            b.Click += delegate
            {
                var items = new List<MenuItem>();
                for (int i = 0; i < 3; i++) { string id = ids[i]; items.Add(Item((st.NpPos == id ? "● " : "") + names[i], delegate { st.NpPos = id; if (np != null) np.Pos = id; show(); Dirty(); })); }
                var m = Menu(items.ToArray()); m.PlacementTarget = b; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; m.MinWidth = b.ActualWidth; m.IsOpen = true;
            };
        }
        // Set up JesseMode's own mic: one Windows prompt, nothing else to install. Windows restarts its sound for a moment.
        void SetupMic(Action<bool, string> after)
        {
            var b = F<Button>("BtnCable"); b.IsEnabled = false; b.Content = L.T("جارٍ…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err; bool ok = VoiceFx.Run(true, out err);
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    b.IsEnabled = true;
                    // the mic that was a VB-CABLE before is not one anymore: read the real mic
                    string m = Devices.ResolveId(st.MicId, Devices.Capture); var cur = Devices.List(Devices.Capture).FirstOrDefault(x => x.Id == m);
                    if (ok && cur != null && VoiceFx.VirtualName(cur.Name)) { var real = Devices.List(Devices.Capture).FirstOrDefault(x => !VoiceFx.VirtualName(x.Name)); if (real != null) st.MicId = eng.MicId = real.Id; }
                    FixOut(); eng.RestartMic(); FillDevices(); CheckLoop(); SaveNow();
                    if (after != null) { after(ok, err ?? ""); return; } // the first-start steps say it themselves
                    if (ok) ShowToast(L.T("مايك JesseMode جاهز. اختر مايكك المعتاد في Discord أو اللعبة، وسيسمعون صوتك المعدّل."));
                    else if (err != "") ShowToast(L.T("تعذّر تجهيز مايك JesseMode: ") + err);
                }));
            });
        }
        // A mic plugged in after the setup (a Bluetooth headset, say) does not carry the effect: nobody would hear the changed voice from it, only the raw mic. Ask once per mic, with one Windows prompt to cover it.
        readonly HashSet<string> askedMic = new HashSet<string>(); DateTime micCheckedAt;
        void CheckNewMic()
        {
            if ((DateTime.Now - micCheckedAt).TotalSeconds < 10 || F<Grid>("Overlay").Visibility == Visibility.Visible) return; micCheckedAt = DateTime.Now;
            if (!VoiceFx.Installed) return;
            string mic = Devices.ResolveId(st.MicId, Devices.Capture); var m = Devices.List(Devices.Capture).FirstOrDefault(x => x.Id == mic);
            if (m == null || VoiceFx.VirtualName(m.Name) || VoiceFx.OnMic(mic) || !askedMic.Add(VoiceFx.Guid(mic))) return;
            var p = OpenOverlay(L.T("مايك جديد"));
            p.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = L.T("المايك «") + m.Name + L.T("» جديد على JesseMode، فلن يسمع أصحابك صوتك المعدّل منه. نجهّزه الآن؟ يظهر طلب واحد من ويندوز.") });
            Buttons(p, L.T("جهّزه"), delegate { CloseOverlay(); SetupMic(null); }, L.T("لاحقًا"), CloseOverlay);
        }
        void AskRemoveMic()
        {
            var p = OpenOverlay(L.T("إزالة مايك JesseMode؟"));
            p.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = L.T("سيرجع مايكك كما كان تمامًا، ولن يسمع أصحابك صوتك المعدّل حتى تجهّزه مرة أخرى. سيطلب Windows موافقتك.") });
            Buttons(p, L.T("إزالة"), delegate
            {
                CloseOverlay(); var b = F<Button>("BtnCable"); b.IsEnabled = false; b.Content = L.T("جارٍ…");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err; bool ok = VoiceFx.Run(false, out err);
                    w.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        b.IsEnabled = true; FixOut(); eng.RestartMic(); SaveNow();
                        if (ok) ShowToast(L.T("أزلنا مايك JesseMode ورجع مايكك كما كان."));
                        else if (err != "") ShowToast(L.T("تعذّرت الإزالة: ") + err);
                    }));
                });
            }, L.T("إلغاء"), CloseOverlay);
        }
        void WireDev(ComboBox c, int kind)
        {
            c.DropDownOpened += delegate { FillOne(c, kind); };
            c.SelectionChanged += delegate
            {
                var d = c.SelectedItem as Dev; if (loading || d == null) return;
                string cur = kind == 0 ? st.MicId : (kind == 1 ? st.OutId : st.MonId); if (cur == d.Id) return;
                if (kind == 0) { st.MicId = eng.MicId = d.Id; eng.RestartMic(); PrioTop(0, Devices.ResolveId(d.Id, Devices.Capture)); }
                else if (kind == 1) { st.OutId = eng.OutId = d.Id; eng.RestartOut(); eng.RestartMon(); }
                else { st.MonId = eng.MonId = d.Id; eng.RestartMon(); PrioTop(2, Devices.ResolveId(d.Id, Devices.Render)); } // the same speakers as MASTER in the mixer
                if (kind == 0) FixOut(); // is the JesseMode mic on the new mic too
                bool h = st.HearMyself; GuardEcho(); if (h != st.HearMyself) { UpdateBar(); ShowToast(L.T("أوقفت «اسمع نفسي» حتى لا يحدث صدى مع السماعات الخارجية.")); }
                CheckLoop(); SaveNow(); w.Dispatcher.BeginInvoke(new Action(FillDevices)); // the same device is shown in two places
            };
        }
        void FillDevices() { FillOne(F<ComboBox>("CbMic"), 0); if (micCombo != null) FillOne(micCombo, 0); if (micCombo2 != null) FillOne(micCombo2, 0); FillOne(F<ComboBox>("CbOut"), 1); FillOne(F<ComboBox>("CbMon"), 2); }
        void FillOne(ComboBox c, int kind)
        {
            loading = true;
            try
            {
                string cur = kind == 0 ? st.MicId : (kind == 1 ? st.OutId : st.MonId);
                var l = new List<Dev>();
                if (kind == 1) { l.Add(new Dev { Id = "none", Name = L.T("بدون مخرج") }); l.Add(new Dev { Id = Engine.Voice, Name = L.T("مايك JesseMode") }); }
                if (kind != 1) l.Add(new Dev { Id = "", Name = kind == 0 ? L.T("المايك الافتراضي في Windows") : L.T("السماعات الافتراضية في Windows") }); // the output is never your own speakers
                foreach (var d in Devices.List(kind == 0 ? Devices.Capture : Devices.Render)) if (kind != 1 || Virtual(d.Name)) l.Add(new Dev { Id = d.Id, Name = "\u200E" + d.Name + "\u200E" });
                if (!l.Any(x => x.Id == cur)) l.Add(new Dev { Id = cur, Name = L.T("جهاز مفصول") });
                c.ItemsSource = l; c.SelectedItem = l.First(x => x.Id == cur);
            }
            finally { loading = false; }
        }
        void SetStartup(bool on)
        {
            if (Program.Packaged) return; // Windows itself starts the Store version (Settings > Apps > Startup)
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
                    if (on) k.SetValue("JesseMode", "\"" + Assembly.GetExecutingAssembly().Location + "\" --tray"); else k.DeleteValue("JesseMode", false);
            }
            catch (Exception e) { ShowToast(L.T("تعذّر تغيير التشغيل التلقائي: ") + e.Message); }
        }
    }
}
