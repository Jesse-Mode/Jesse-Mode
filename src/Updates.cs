using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace JesseMode
{
    // Finds a newer JesseMode on GitHub and fetches its installer. Nothing is run unless its signature
    // matches the public key built into this program, so a changed or swapped file is refused.
    static class Updater
    {
        static readonly string Api = "https://api.github.com/repos/" + Links.Repo + "/releases?per_page=30";
        static readonly string From = "https://github.com/" + Links.Repo + "/releases/download/";
        const string Setup = "JesseMode-Setup.exe";
        static bool Whole(Rel r) { return r.assets.Any(a => a.name == Setup && Ours(a.browser_download_url) && a.size > 0 && a.size <= Biggest) && r.assets.Any(a => a.name == Setup + ".sig" && Ours(a.browser_download_url)); }
        const long Biggest = 200L << 20; // no real installer is anywhere near this

        [DataContract] class Rel { [DataMember] public string tag_name; [DataMember] public string body; [DataMember] public bool draft; [DataMember] public bool prerelease; [DataMember] public Asset[] assets; }
        [DataContract] class Asset { [DataMember] public string name; [DataMember] public string browser_download_url; [DataMember] public long size; [DataMember] public string digest; }

        public class Info { public Version Ver; public string[] Notes; internal string Url, SigUrl, Sha; internal long Size; }

        public static Version Current { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return Norm(v); } }
        public static string Text(Version v) { return v.Build > 0 ? v.ToString(3) : v.Minor == 0 ? v.Major + ".00" : v.ToString(2); } // 1.0 is written 1.00, like the installer
        static Version Norm(Version v) { return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        internal static Version Parse(string tag)
        {
            Version v; string s = (tag ?? "").Trim().TrimStart('v', 'V');
            return Version.TryParse(s, out v) ? Norm(v) : null;
        }

        // Null when this is already the newest version
        public static Info Check()
        {
            if (Links.Repo == "") return null; // not linked yet (services.json)
            // the newest release that carries a signed Windows installer (other releases are skipped)
            var r = Json<Rel[]>(Get(Api, 4 << 20, null)).Where(x => x != null && !x.draft && !x.prerelease && x.assets != null && Parse(x.tag_name) != null && Whole(x))
                .OrderByDescending(x => Parse(x.tag_name)).FirstOrDefault();
            if (r == null) return null; var v = Parse(r.tag_name); if (v <= Current) return null;
            var exe = r.assets.First(a => a.name == Setup); var sig = r.assets.First(a => a.name == Setup + ".sig");
            string sha = exe.digest != null && exe.digest.StartsWith("sha256:") ? exe.digest.Substring(7).ToLowerInvariant() : null;
            var notes = (r.body ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- ")).Select(l => l.Substring(2).Replace("**", "")).Take(6).ToArray();
            return new Info { Ver = v, Notes = notes, Url = exe.browser_download_url, SigUrl = sig.browser_download_url, Size = exe.size, Sha = sha };
        }
        static bool Ours(string url) { return url != null && url.StartsWith(From, StringComparison.Ordinal) && !url.Contains(".."); }

        // Downloads and checks the installer; gives the path of a file that is safe to run
        public static string Fetch(Info i, Func<long, long, bool> progress)
        {
            string dir = Path.Combine(Path.GetTempPath(), "JesseModeUpdate");
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Directory.CreateDirectory(dir);
            byte[] sig = Get(i.SigUrl, 4096, null), exe = Get(i.Url, i.Size, progress);
            if (exe.Length != i.Size) throw new InvalidDataException(L.T("وصل ملف التحديث ناقصًا. حاول مرة أخرى."));
            using (var h = SHA256.Create())
            {
                string got = BitConverter.ToString(h.ComputeHash(exe)).Replace("-", "").ToLowerInvariant();
                if (i.Sha != null && got != i.Sha) throw new InvalidDataException(L.T("ملف التحديث لا يطابق ما نشره JesseMode، فلم يُثبَّت."));
            }
            if (!Signed(exe, sig)) throw new InvalidDataException(L.T("توقيع التحديث غير صحيح، فلم يُثبَّت."));
            string path = Path.Combine(dir, "JesseMode-Setup-" + i.Ver + ".exe"); File.WriteAllBytes(path, exe);
            return path;
        }
        internal static bool Signed(byte[] data, byte[] sig)
        {
            string key; using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("update.pub")) { if (s == null) return false; key = new StreamReader(s).ReadToEnd(); }
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24))) // 24: the provider that knows SHA-256
            {
                rsa.PersistKeyInCsp = false; rsa.FromXmlString(key);
                if (rsa.KeySize < 3072) return false;
                try { return rsa.VerifyData(data, CryptoConfig.MapNameToOID("SHA256"), sig); } catch (CryptographicException) { return false; }
            }
        }

        // HTTPS only, with a size limit, and the answer must still come over HTTPS after any redirect
        static byte[] Get(string url, long max, Func<long, long, bool> progress)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            var r = (HttpWebRequest)WebRequest.Create(url); r.UserAgent = "JesseMode/" + Current; r.Accept = url == Api ? "application/vnd.github+json" : "*/*";
            r.Timeout = 20000; r.ReadWriteTimeout = 60000; r.AllowAutoRedirect = true; r.MaximumAutomaticRedirections = 4;
            using (var rs = (HttpWebResponse)r.GetResponse())
            {
                if (rs.ResponseUri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("not https");
                long all = rs.ContentLength > 0 ? rs.ContentLength : max; if (all > max) throw new InvalidDataException("too big");
                using (var s = rs.GetResponseStream())
                {
                    var m = new MemoryStream(); var buf = new byte[32768]; int n; long got = 0;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        got += n; if (got > max) throw new InvalidDataException("too big");
                        m.Write(buf, 0, n); if (progress != null && !progress(got, all)) throw new OperationCanceledException();
                    }
                    return m.ToArray();
                }
            }
        }
        static T Json<T>(byte[] b) { return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(new MemoryStream(b)); }
    }

    // Updates of the Store version, through the Store's own API (a desktop app gives it its window first)
    static class StoreUpdate
    {
        [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("3E68D4BD-7135-4D10-8018-9FB6D9F33FA1"), System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
        interface IInitializeWithWindow { void Initialize(IntPtr hwnd); }
        static Windows.Services.Store.StoreContext ctx; static System.Collections.Generic.IReadOnlyList<Windows.Services.Store.StorePackageUpdate> found;
        static Windows.Services.Store.StoreContext Ctx(IntPtr hwnd)
        {
            if (ctx == null) { var c = Windows.Services.Store.StoreContext.GetDefault(); ((IInitializeWithWindow)(object)c).Initialize(hwnd); ctx = c; }
            return ctx;
        }
        static void Wait(Windows.Foundation.IAsyncInfo i, int ms)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (i.Status == Windows.Foundation.AsyncStatus.Started && sw.ElapsedMilliseconds < ms) Thread.Sleep(50);
            if (i.Status == Windows.Foundation.AsyncStatus.Error) throw i.ErrorCode ?? new InvalidOperationException("store");
            if (i.Status != Windows.Foundation.AsyncStatus.Completed) throw new TimeoutException();
        }
        // How many updates the Store has for this app
        public static int Check(IntPtr hwnd)
        {
            var op = Ctx(hwnd).GetAppAndOptionalStorePackageUpdatesAsync(); Wait(op, 30000); found = op.GetResults(); return found.Count;
        }
        // The Store asks the user, downloads and installs; Windows then restarts the app
        public static bool Install(IntPtr hwnd)
        {
            if (found == null || found.Count == 0) return false;
            var op = Ctx(hwnd).RequestDownloadAndInstallStorePackageUpdatesAsync(found); Wait(op, 30 * 60000);
            var s = op.GetResults().OverallState;
            return s == Windows.Services.Store.StorePackageUpdateState.Completed;
        }
    }

    // Asks before every update: on start, every few hours, and from the settings
    partial class MainUi
    {
        readonly DispatcherTimer updT = new DispatcherTimer();
        Updater.Info updWaiting; bool updBusy, updAsked;

        void StartUpdates()
        {
            F<TextBlock>("LbAbout").Text = L.Name + " " + Updater.Text(Updater.Current) + " — " + L.T("لا يتصل بالإنترنت إلا للبحث عن تحديثات، ولحفظ إعداداتك إذا سجّلت الدخول، ولمكتبة المجتمع واشتراك Pro، ولإعلانات JesseMode وبلاغات المشاكل التي ترسلها. الأيقونات: Fluent Emoji من Microsoft (رخصة MIT). إلغاء الضوضاء: RNNoise من Mozilla وXiph.Org (رخصة BSD).");
            if (Program.Packaged) { F<TextBlock>("LbUpdate").Text = L.T("تصل التحديثات من Microsoft Store، ويمكنك البحث عنها الآن."); F<Button>("BtnUpdate").Click += delegate { StoreCheck(); }; return; } // the Store rules: the Store updates the app, never the app itself
            updT.Interval = TimeSpan.FromSeconds(6); // let the program settle first
            updT.Tick += delegate { updT.Interval = TimeSpan.FromHours(6); CheckUpdate(false); };
            updT.Start();
            w.Activated += delegate { if (updWaiting != null && !updAsked) OfferUpdate(); };
            F<Button>("BtnUpdate").Click += delegate { CheckUpdate(true); };
        }

        // The Store version asks the Store, which downloads and installs the update itself
        void StoreCheck()
        {
            if (updBusy) return; updBusy = true; var lb = F<TextBlock>("LbUpdate"); lb.Text = L.T("نبحث عن تحديث…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                int n = -1; Exception err = null;
                try { n = StoreUpdate.Check(hwnd); } catch (Exception e) { err = e; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    updBusy = false;
                    if (err != null) { Program.Log(err); lb.Text = L.T("تعذّر سؤال المتجر. افتح صفحة التنزيلات في Microsoft Store."); OpenStoreUpdates(); return; }
                    if (n == 0) { lb.Text = L.T("لديك أحدث إصدار") + " (" + Updater.Text(Updater.Current) + ")."; return; }
                    lb.Text = L.T("يوجد تحديث في Microsoft Store.");
                    var p = OpenOverlay(L.T("يوجد تحديث جديد"));
                    p.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = L.T("ينزّله Microsoft Store ويثبّته، ثم يفتح البرنامج من جديد. إعداداتك وأصواتك تبقى كما هي.") });
                    Buttons(p, L.T("ثبّت التحديث"), delegate
                    {
                        CloseOverlay(); lb.Text = L.T("جارٍ تنزيل التحديث") + "…";
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            bool ok = false; try { ok = StoreUpdate.Install(hwnd); } catch (Exception e) { Program.Log(e); }
                            w.Dispatcher.BeginInvoke(new Action(delegate { if (!ok) { lb.Text = L.T("أكمل التحديث من صفحة التنزيلات في Microsoft Store."); OpenStoreUpdates(); } }));
                        });
                    }, L.T("لاحقًا"), CloseOverlay);
                }));
            });
        }
        static void OpenStoreUpdates() { try { System.Diagnostics.Process.Start("ms-windows-store://downloadsandupdates"); } catch (Exception e) { Program.Log(e); } }

        void CheckUpdate(bool byHand)
        {
            if (updBusy) return; updBusy = true;
            if (byHand) F<TextBlock>("LbUpdate").Text = L.T("نبحث عن تحديث…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                Updater.Info i = null; Exception err = null;
                try { i = Updater.Check(); } catch (Exception e) { err = e; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    updBusy = false;
                    if (err != null) { Program.Log(err); if (byHand) F<TextBlock>("LbUpdate").Text = L.T("تعذّر الوصول إلى خادم التحديثات. تأكد من الإنترنت."); return; }
                    if (i == null) { if (byHand) F<TextBlock>("LbUpdate").Text = L.T("لديك أحدث إصدار") + " (" + Updater.Text(Updater.Current) + ")."; return; }
                    F<TextBlock>("LbUpdate").Text = L.T("يوجد إصدار جديد:") + " " + Updater.Text(i.Ver);
                    bool fresh = updWaiting == null || updWaiting.Ver != i.Ver; updWaiting = i; if (fresh || byHand) updAsked = false;
                    if (updAsked) return;
                    if (Seen) OfferUpdate();
                    else tray.ShowBalloonTip(5000, L.Name, L.T("يوجد تحديث جديد. افتح البرنامج لتثبيته."), System.Windows.Forms.ToolTipIcon.Info);
                }));
            });
        }

        void OfferUpdate()
        {
            var i = updWaiting; if (i == null || F<Grid>("Overlay").Visibility == Visibility.Visible) return; // never on top of another question
            updAsked = true;
            var p = OpenOverlay(L.T("يوجد تحديث جديد"));
            p.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
                Text = L.T("الإصدار") + " " + Updater.Text(i.Ver) + " " + L.T("جاهز، وأنت تستخدم") + " " + Updater.Text(Updater.Current) + ". " + L.T("هل تريد تثبيته الآن؟ إعداداتك وأصواتك تبقى كما هي.") });
            foreach (var n in i.Notes) p.Children.Add(new TextBlock { Text = "•  " + n, FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 0, 4) });
            p.Children.Add(new Border { Height = 14 });
            Buttons(p, L.T("ثبّت التحديث"), delegate { InstallUpdate(i); }, L.T("لاحقًا"), CloseOverlay);
        }

        void InstallUpdate(Updater.Info i)
        {
            var p = OpenOverlay(L.T("جارٍ تنزيل التحديث")); overlayLoose = false;
            var note = new TextBlock { Style = S("Sub"), FontSize = 14, Text = "0%", Margin = new Thickness(0, 0, 0, 8) }; p.Children.Add(note);
            var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 0, 0, 18) }; p.Children.Add(bar);
            bool stop = false; Buttons(p, L.T("إلغاء"), delegate { stop = true; }, null, null);
            ThreadPool.QueueUserWorkItem(delegate
            {
                string path = null; Exception err = null;
                try
                {
                    path = Updater.Fetch(i, delegate(long got, long all)
                    {
                        w.Dispatcher.BeginInvoke(new Action(delegate { bar.Value = (double)got / all; note.Text = got * 100 / all + "%"; }));
                        return !stop;
                    });
                }
                catch (Exception e) { err = e; }
                w.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (err is OperationCanceledException) { CloseOverlay(); updAsked = false; return; }
                    if (err != null)
                    {
                        Program.Log(err); var q = OpenOverlay(L.T("تعذّر التحديث"));
                        q.Children.Add(new TextBlock { Style = S("Sub"), FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18), Text = err is InvalidDataException ? err.Message : L.T("تعذّر تنزيل التحديث. تأكد من الإنترنت وحاول مرة أخرى.") });
                        Buttons(q, L.T("حاول مرة أخرى"), delegate { InstallUpdate(i); }, L.T("إغلاق"), CloseOverlay); return;
                    }
                    // the installer closes nothing by force: this copy saves everything and leaves first
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path, "/auto") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) }); }
                    catch (Exception e) { Program.Log(e); CloseOverlay(); ShowToast(L.T("تعذّر تشغيل المثبّت.")); return; }
                    CloseOverlay(); Shutdown();
                }));
            });
        }
    }
}
