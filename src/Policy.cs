using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace JesseMode
{
    // The terms, the privacy policy and the refund policy on the website. They are agreed to before the first use, before paying and before cancelling.
    static class Policy
    {
        // The date on the three pages (set in Pro.cs). Change it together with them: everyone is then asked once more.
        public const string Version = Pro.PolicyVersion;
        public const string Terms = "terms", Privacy = "privacy", Refund = "refund";
        public static bool Agreed(Settings s) { return s != null && s.Agreed == Version; }

        static string Name(string page) { return page == Terms ? L.T("شروط الاستخدام") : page == Privacy ? L.T("سياسة الخصوصية") : L.T("سياسة الاسترداد"); }
        static Brush B(string k) { return (Brush)Application.Current.Resources[k]; }

        // The names of the pages, each one opens in the browser
        public static TextBlock Pages(params string[] pages)
        {
            var t = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap };
            foreach (var x in pages)
            {
                string page = x; if (t.Inlines.Count > 0) t.Inlines.Add(new Run("   ·   ") { Foreground = B("Dim") });
                var h = new Hyperlink(new Run(Name(page))) { Foreground = B("RedHi"), Cursor = System.Windows.Input.Cursors.Hand };
                h.Click += delegate { try { Process.Start(Links.Site + "/" + page); } catch (Exception e) { Program.Log(e); } }; t.Inlines.Add(h);
            }
            return t;
        }
        // The switch to turn on, with its sentence
        public static CheckBox Box(string text)
        {
            var c = new CheckBox { Content = new TextBlock { Text = text, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Foreground = B("Text") }, HorizontalAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(c, text); return c;
        }
    }
}
