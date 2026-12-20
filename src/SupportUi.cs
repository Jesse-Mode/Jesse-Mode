using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace JesseMode
{
    // "Report a problem" in Settings, and the developer's announcement at start
    partial class MainUi
    {
        void WireSupport()
        {
            F<Button>("BtnReport").Click += delegate { ReportDialog(); };
        }

        // The words stay in the box until the report has gone, so a failed send loses nothing
        void ReportDialog()
        {
            var p = OpenOverlay(L.T("أبلغ عن مشكلة")); p.Width = 480;
            p.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("اكتب ما حدث، وما كنت تفعله وقتها:"), Margin = new Thickness(0, 0, 0, 6) });
            var text = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxLength = 2000, Height = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top };
            p.Children.Add(text);
            p.Children.Add(new TextBlock { Style = S("Sub"), Text = L.T("إيميلك للرد (اختياري)"), Margin = new Thickness(0, 12, 0, 6) });
            var mail = new TextBox { MaxLength = 200, FlowDirection = FlowDirection.LeftToRight, Text = acc.Email ?? "" }; p.Children.Add(mail);
            var log = new CheckBox { Content = L.T("أرفق سجل البرنامج ليساعدنا"), IsChecked = true, Margin = new Thickness(0, 12, 0, 0) }; p.Children.Add(log);
            var say = new TextBlock { Style = S("Sub"), TextWrapping = TextWrapping.Wrap, Foreground = B("RedHi"), Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed }; p.Children.Add(say);
            p.Children.Add(new TextBlock { Text = "", Margin = new Thickness(0, 0, 0, 14) });
            Button send = null; bool busy = false;
            Buttons(p, L.T("إرسال"), delegate
            {
                if (busy) return;
                string t = text.Text.Trim(), m = mail.Text.Trim(); bool withLog = log.IsChecked == true;
                if (t.Length == 0) { say.Text = L.T("اكتب المشكلة أولًا."); say.Visibility = Visibility.Visible; text.Focus(); return; }
                busy = true; send.Content = L.T("جارٍ الإرسال…"); say.Visibility = Visibility.Collapsed;
                string version = Updater.Text(Updater.Current);
                Task.Run(delegate
                {
                    string err = null;
                    try { global::JesseMode.Support.Report(t, m, withLog, version); }
                    catch (ProException e) { err = e.Code == "limit" ? L.T("وصلنا عدد كبير من بلاغاتك اليوم، حاول غدًا.") : L.T("تعذّر الإرسال، حاول مرة أخرى."); }
                    catch (Exception) { err = L.T("تعذّر الإرسال، حاول مرة أخرى."); }
                    Ui(delegate
                    {
                        busy = false; send.Content = L.T("إرسال");
                        if (err == null) { CloseOverlay(); ShowToast(L.T("وصل بلاغك، شكرًا")); }
                        else { say.Text = err; say.Visibility = Visibility.Visible; }
                    });
                });
            }, L.T("إلغاء"), CloseOverlay);
            send = (Button)((StackPanel)p.Children[p.Children.Count - 1]).Children[0];
            w.Dispatcher.BeginInvoke(new Action(delegate { text.Focus(); }), DispatcherPriority.Input);
        }

        // Asked at start, before the Pro window: the dashboard can turn it off. The last answer is kept, for a start without internet.
        void AskStart(int wait, Action<global::JesseMode.Support.Ad> then)
        {
            var ask = Task.Run(delegate
            {
                var a = global::JesseMode.Support.Start(); if (a != null) Ui(delegate { bool no = a.offer == false; if (st.NoOffer != no) { st.NoOffer = no; Dirty(); } }); return a;
            });
            Task.Run(delegate { bool got = ask.Wait(wait); Ui(delegate { then(got ? ask.Result : null); }); });
        }
        // Shown when no other dialog is open (the Pro window waits first)
        void ShowAnnouncement(Action then)
        {
            AskStart(60000, delegate(global::JesseMode.Support.Ad a)
            {
                if (a == null || !a.on) { Ui(then); return; }
                var pic = global::JesseMode.Support.Image(a.img); string text = (a.text ?? "").Trim();
                if (pic == null && text.Length == 0) { Ui(then); return; }
                Ui(delegate
                {
                    var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                    EventHandler tick = null;
                    tick = delegate
                    {
                        if (F<Grid>("Overlay").Visibility == Visibility.Visible || !w.IsVisible) return;
                        t.Stop(); t.Tick -= tick;
                        var p = OpenOverlay(L.T("إعلان")); p.Width = 560;
                        if (pic != null) { var img = new Image { Source = pic, Stretch = Stretch.Uniform, MaxHeight = 520, MaxWidth = 520 }; RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant); p.Children.Add(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = img, Margin = new Thickness(0, 0, 0, 14) }); }
                        if (text.Length > 0) p.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 15, Margin = new Thickness(0, 0, 0, 18) });
                        Buttons(p, "OK", CloseOverlay, null, null);
                        then(); // it waits for this dialog to close
                    };
                    t.Tick += tick; t.Start();
                });
            });
        }
    }
}
