using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace JesseMode
{
    // The community library: sounds that users shared and a reviewer approved. One click makes one of them a reaction.
    partial class MainUi
    {
        List<Shared> shared; bool libBusy; DateTime libAt; WrapPanel libGrid; TextBox libFind; TextBlock libNote; string libPlaying;
        readonly Dictionary<string, byte[]> libAudio = new Dictionary<string, byte[]>(); // sounds already fetched this time
        readonly Dictionary<string, Disc> libPlay = new Dictionary<string, Disc>(); // each bubble's picture, lit while it plays
        const string LibExt = "*.mp3;*.wav;*.m4a;*.flac";

        void BuildLibraryPage()
        {
            var pg = F<Grid>("PgLibrary");
            if (!Community.Ready) { F<RadioButton>("NavLibrary").Visibility = Visibility.Collapsed; return; } // a build without the Firebase project shows no library at all
            foreach (var h in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) }) pg.RowDefinitions.Add(new RowDefinition { Height = h });

            var head = new Grid(); pg.Children.Add(head);
            var title = Title(L.T("مكتبة المجتمع"), "أصوات شاركها مستخدمو JesseMode وراجعناها قبل نشرها. اضغط على الصوت لتسمعه وحدك، و＋ لتضيفه إلى رياكشناتك."); title.Margin = new Thickness(0); head.Children.Add(title);
            var tools = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            var again = new Button { Content = "", FontFamily = new FontFamily("Segoe MDL2 Assets"), MinWidth = 44, Margin = new Thickness(0, 0, 8, 0), ToolTip = L.T("تحديث") }; AutomationProperties.SetName(again, L.T("تحديث"));
            again.Click += delegate { LoadLibrary(true); };
            var share = new Button { Style = S("Primary"), Content = L.T("＋ أضف صوتًا") }; share.Click += delegate { SoundDialog(null, null); }; // the reactions page's button, under another name
            tools.Children.Add(again); tools.Children.Add(share); head.Children.Add(tools);

            // the search box, with its hint while it is empty
            var find = new Grid { Margin = new Thickness(0, 14, 0, 12) }; Grid.SetRow(find, 1); pg.Children.Add(find);
            libFind = new TextBox { Width = 300, Height = 38, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = L.T("ابحث في المكتبة") }; AutomationProperties.SetName(libFind, L.T("ابحث في المكتبة"));
            var hint = new TextBlock { Text = L.T("ابحث في المكتبة…"), Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 0, 0), IsHitTestVisible = false };
            libFind.TextChanged += delegate { hint.Visibility = libFind.Text == "" ? Visibility.Visible : Visibility.Collapsed; ShowLibrary(); };
            libNote = new TextBlock { Style = S("Sub"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            find.Children.Add(libFind); find.Children.Add(hint); find.Children.Add(libNote);

            // the library reactions sit in one panel
            var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var box = new Cut { Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), ClipChild = true, Margin = new Thickness(0, 0, 0, 12), Child = sv }; Grid.SetRow(box, 2); pg.Children.Add(box);
            libGrid = new WrapPanel { Margin = new Thickness(12, 12, 0, 8) }; sv.Content = libGrid;
            ShowLibrary();
        }

        // The list comes from the server when the page opens, at most once a minute unless asked
        void LoadLibrary(bool now)
        {
            if (!Community.Ready || libBusy || (!now && shared != null && DateTime.UtcNow - libAt < TimeSpan.FromMinutes(1))) return;
            libBusy = true; libNote.Text = L.T("جارٍ التحميل…");
            Task.Factory.StartNew(delegate
            {
                List<Shared> l = null; string err = null;
                try { l = Community.List(); } catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    libBusy = false;
                    if (l != null) { shared = l; libAt = DateTime.UtcNow; ShowLibrary(); }
                    else { libNote.Text = ""; ShowToast(L.T("تعذّر فتح المكتبة: ") + err); if (shared == null) Empty(L.T("تعذّر فتح المكتبة. تأكد من اتصالك بالإنترنت ثم اضغط تحديث.")); }
                }));
            });
        }

        void ShowLibrary()
        {
            if (libGrid == null) return;
            libGrid.Children.Clear(); libPlay.Clear();
            if (!Community.Ready) { libNote.Text = ""; Empty(L.T("المكتبة غير مفعّلة في هذه النسخة بعد.")); return; }
            if (shared == null) { Empty(L.T("جارٍ التحميل…")); return; }
            // a sound already among the user's reactions leaves the library; deleting the reaction brings it back
            var mine = new HashSet<string>(st.UserSounds.Where(s => s.From != null).Select(s => s.From));
            var builtIn = new HashSet<string>(sounds.Where(s => s.File == null).Select(s => s.Name), StringComparer.OrdinalIgnoreCase); // the same sound built in, for users from before the library
            var left = shared.Where(x => !mine.Contains(x.Id) && !builtIn.Contains(x.Name ?? "")).ToList();
            string q = libFind.Text.Trim();
            var hits = left.Where(x => q == "" || (x.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            libNote.Text = q == "" ? left.Count + L.T(" صوت في المكتبة") : hits.Count + L.T(" نتيجة");
            if (shared.Count == 0) { Empty(L.T("المكتبة فارغة حتى الآن. كن أول من يشارك صوتًا!")); return; }
            if (left.Count == 0) { Empty(L.T("أضفت كل أصوات المكتبة إلى رياكشناتك.")); return; }
            if (hits.Count == 0) { Empty(L.T("لا توجد أصوات بهذا الاسم.")); return; }
            foreach (var x in hits) libGrid.Children.Add(SharedCard(x));
        }
        void Empty(string text) { libGrid.Children.Clear(); libGrid.Children.Add(new TextBlock { Text = text, Style = S("Sub"), FontSize = 14, Margin = new Thickness(2, 30, 0, 0), TextWrapping = TextWrapping.Wrap }); }

        // The same bubble as on the reactions page, with the picture its sender chose. A click plays it to you only;
        // the red + that shows on hover makes it one of your reactions.
        FrameworkElement SharedCard(Shared x)
        {
            var c = Card(LibPic(x), x.Name, "", 116, CardSmall);
            var disc = (Disc)CardBody(c).Children[0]; disc.On = libPlaying == x.Id; libPlay[x.Id] = disc;
            c.ToolTip = x.Name + "\n" + L.T("اضغط لتسمعه (أنت فقط)"); AutomationProperties.SetName(c, L.T("استمع") + " " + x.Name);
            c.Click += delegate { Listen(x); };

            var host = new Grid { Tag = x }; host.Children.Add(c);
            var add = new Button { Style = S("Flat"), Width = 30, Height = 30, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -6, 2, 0), Cursor = Cursors.Hand, ToolTip = L.T("أضفه إلى الرياكشنات"), Opacity = 0, IsHitTestVisible = false };
            add.Style = S("Bare"); // only the red circle, no button frame
            var face = new Grid { Width = 26, Height = 26, Background = Brushes.Transparent }; face.Children.Add(new System.Windows.Shapes.Ellipse { Fill = B("Red"), Stroke = B("Panel"), StrokeThickness = 2 });
            var plus = Glyph("\uE710", 11); plus.Foreground = Brushes.White; plus.FontWeight = FontWeights.Bold; plus.HorizontalAlignment = HorizontalAlignment.Center; plus.VerticalAlignment = VerticalAlignment.Center; face.Children.Add(plus); add.Content = face;
            AutomationProperties.SetName(add, L.T("أضف") + " " + x.Name); Panel.SetZIndex(add, 3);
            add.Click += delegate { Take(x, host); }; host.Children.Add(add);
            Action<bool> showAdd = delegate(bool on) { add.IsHitTestVisible = on; add.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(on ? 1 : 0, TimeSpan.FromMilliseconds(on ? 120 : 180))); };
            host.MouseEnter += delegate { if (host.IsEnabled) showAdd(true); };
            host.MouseLeave += delegate { if (!host.IsKeyboardFocusWithin) showAdd(false); };
            host.IsKeyboardFocusWithinChanged += delegate { if (host.IsEnabled) showAdd(host.IsKeyboardFocusWithin || host.IsMouseOver); }; // keyboard users reach it with Tab
            return host;
        }

        // Pictures come after the list, one request each, and are kept for this run
        readonly Dictionary<string, byte[]> libPicBytes = new Dictionary<string, byte[]>(); readonly HashSet<string> libPicAsked = new HashSet<string>();
        readonly Dictionary<string, ImageSource> libPics = new Dictionary<string, ImageSource>();
        ImageSource LibPic(Shared x)
        {
            ImageSource r; if (libPics.TryGetValue(x.Id, out r)) return r;
            if (x.Pic && libPicAsked.Add(x.Id))
                Task.Factory.StartNew(delegate
                {
                    byte[] b = null; ImageSource img = null;
                    try { b = Community.Pic(x.Id); if (b != null) img = PicOf(b); } catch (Exception) { } // no picture: the default one stays
                    if (img == null) return;
                    w.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        lock (libPicBytes) libPicBytes[x.Id] = b; libPics[x.Id] = img;
                        Disc d; if (libPlay.TryGetValue(x.Id, out d)) d.Source = img;
                    }));
                });
            return Pics.BuiltIn("default");
        }
        static ImageSource PicOf(byte[] b)
        {
            var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(b); bi.DecodePixelWidth = 160; bi.EndInit(); bi.Freeze(); return bi;
        }

        // Fetches a shared sound and turns it into samples, off the window's thread
        void Fetch(Shared x, Action<byte[], float[]> done, Action failed = null)
        {
            Task.Factory.StartNew(delegate
            {
                byte[] b = null; float[] d = null; string err = null;
                try
                {
                    lock (libAudio) libAudio.TryGetValue(x.Id, out b);
                    if (b == null) { b = Community.Get(x.Id); lock (libAudio) libAudio[x.Id] = b; }
                    d = Decode(b, x.Ext);
                }
                catch (Exception e) { err = e.Message; }
                w.Dispatcher.BeginInvoke(new Action(delegate { if (d != null) done(b, d); else { ShowToast(L.T("تعذّر تحميل الصوت: ") + err); if (failed != null) failed(); } }));
            });
        }
        // Media Foundation reads files, so the bytes go to a temporary one first
        static float[] Decode(byte[] b, string ext)
        {
            string kind = Community.Kind(b); if (kind == null) throw new InvalidDataException(L.T("هذا الملف ليس صوتًا"));
            string dir = Path.Combine(Settings.Dir, "cache", "library"); Directory.CreateDirectory(dir);
            string p = Path.Combine(dir, Guid.NewGuid().ToString("N") + "." + kind);
            try { File.WriteAllBytes(p, b); return Decoder.Load(p); } finally { try { File.Delete(p); } catch (Exception) { } }
        }

        void Listen(Shared x)
        {
            if (libPlaying == x.Id) { eng.StopSound("lib"); Playing(null); return; }
            eng.StopSound("lib"); Playing(x.Id);
            Fetch(x, delegate(byte[] b, float[] d)
            {
                if (libPlaying != x.Id) return; // another one was chosen meanwhile, or it was stopped
                eng.Preview("lib", d, (float)(st.SoundVol / 100));
                double secs = d.Length / 2 / 48000.0; string id = x.Id;
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(secs + 0.2) }; t.Tick += delegate { t.Stop(); if (libPlaying == id) Playing(null); }; t.Start();
            }, delegate { if (libPlaying == x.Id) Playing(null); });
        }
        void Playing(string id)
        {
            Disc d; if (libPlaying != null && libPlay.TryGetValue(libPlaying, out d)) d.On = false;
            libPlaying = id; if (id != null && libPlay.TryGetValue(id, out d)) d.On = true;
        }

        // Adds it to the reactions like a file of one's own, with its picture, remembering where it came from. It then leaves the library.
        void Take(Shared x, FrameworkElement host)
        {
            if (!ProRoomLib()) return;
            host.IsEnabled = false; host.Opacity = 0.5; if (libPlaying == x.Id) { eng.StopSound("lib"); Playing(null); }
            byte[] pic; lock (libPicBytes) libPicBytes.TryGetValue(x.Id, out pic);
            Fetch(x, delegate(byte[] b, float[] d)
            {
                try
                {
                    string id = "s" + Guid.NewGuid().ToString("N"); Directory.CreateDirectory(Settings.SoundDir);
                    string file = id + "." + Community.Kind(b); File.WriteAllBytes(Path.Combine(Settings.SoundDir, file), b);
                    string img = null;
                    if (pic != null) try { Directory.CreateDirectory(Settings.ImgDir); img = "i" + Guid.NewGuid().ToString("N") + (pic[0] == 0x89 ? ".png" : ".jpg"); File.WriteAllBytes(Path.Combine(Settings.ImgDir, img), pic); } catch (Exception) { img = null; }
                    string name = x.Name.Length > 40 ? x.Name.Substring(0, 40) : x.Name;
                    var s = new Sound { Id = id, Name = name, Icon = "🎵", Img = img, File = file, From = x.Id };
                    st.UserSounds.Add(s); sounds.Add(s); cache[id] = d; RefreshSounds(); SaveNow(); ShowLibrary();
                    ShowToast(L.T("أُضيف إلى الرياكشنات: ") + name);
                }
                catch (Exception e) { host.IsEnabled = true; host.Opacity = 1; ShowToast(L.T("تعذّر الحفظ: ") + e.Message); }
            }, delegate { host.IsEnabled = true; host.Opacity = 1; }); // a failed download leaves it as it was
        }

        // ---------- sending for review ----------
        // Every sound a user adds (on the reactions page, by dropping files, or from the library's button) also goes to the
        // review site with its picture. It stays hidden until a reviewer approves it for the library. Sounds the library
        // can't hold (too big, or not MP3/WAV/M4A/FLAC) only stay on this PC.
        static DateTime lastLibLimit = DateTime.MinValue;
        void SendForReview(string name, string path, string img)
        {
            if (!Community.Ready) return;
            byte[] pic = null;
            if (!string.IsNullOrEmpty(img)) try { pic = SmallPic(Path.Combine(Settings.ImgDir, Path.GetFileName(img))); } catch (Exception e) { Program.Log(e); }
            Task.Factory.StartNew(delegate
            {
                try
                {
                    if (new FileInfo(path).Length > Community.MaxBytes) return;
                    byte[] b = File.ReadAllBytes(path); if (Community.Kind(b) == null) return;
                    Community.Send(name, b, pic);
                }
                catch (ProException e)
                {
                    Program.Log(new Exception("library send: " + e.Code));
                    if (e.Code == "limit" && (DateTime.UtcNow - lastLibLimit).TotalMinutes > 1) { lastLibLimit = DateTime.UtcNow; Ui(delegate { ShowToast(name + ": " + L.T("حاول لاحقًا.")); }); } // only a word, and not for every file of a batch
                }
                catch (Exception e) { Program.Log(e); } // the reaction is added either way
            });
        }
        // The picture travels small: 160 px JPEG, a few KB
        static byte[] SmallPic(string path)
        {
            var src = Pics.Load(path, 160); var enc = new JpegBitmapEncoder { QualityLevel = 85 };
            enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(Flat(src), PixelFormats.Bgr32, null, 0)));
            var m = new MemoryStream(); enc.Save(m); return m.ToArray();
        }
        // JPEG has no transparency: a transparent corner becomes the dark card colour instead of black noise
        static BitmapSource Flat(BitmapSource src)
        {
            var dv = new DrawingVisual(); using (var dc = dv.RenderOpen()) { dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A)), null, new Rect(0, 0, src.PixelWidth, src.PixelHeight)); dc.DrawImage(src, new Rect(0, 0, src.PixelWidth, src.PixelHeight)); }
            var rt = new RenderTargetBitmap(src.PixelWidth, src.PixelHeight, 96, 96, PixelFormats.Pbgra32); rt.Render(dv); rt.Freeze(); return rt;
        }
    }
}
