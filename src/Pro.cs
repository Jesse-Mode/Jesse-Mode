using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace JesseMode
{
    // What a licence says. Only the JesseMode server can make one: it is signed with a key that never leaves the server.
    [DataContract] public class ProLicence
    {
        [DataMember(Name = "v")] public int V;
        [DataMember(Name = "u")] public string Uid;
        [DataMember(Name = "id")] public string Id;       // the User ID shown under the email, JM-XXXX-XXXX-XXXX
        [DataMember(Name = "pro")] public bool Pro;
        [DataMember(Name = "p")] public string Plan;       // free, monthly, yearly, lifetime
        [DataMember(Name = "s")] public string Status;     // free, trialing, active, canceled, refunded
        [DataMember(Name = "src")] public string Src;      // paddle (the website) or store
        [DataMember(Name = "end")] public long End;        // the end of the paid (or trial) period, ms since 1970
        [DataMember(Name = "rn")] public bool Renews;
        [DataMember(Name = "np")] public bool NothingPaid;// a 100% code: cancelling gives no money back, there was none
        [DataMember(Name = "ref")] public long RefundUntil;// cancel with a refund until then; 0 = not any more
        [DataMember(Name = "tr")] public long TrialEnd;
        [DataMember(Name = "d")] public string Device;     // the one computer this licence is for
        [DataMember(Name = "iat")] public long Issued;     // the server's clock when it was made
        [DataMember(Name = "exp")] public long Expires;    // works without the internet until then
    }

    class ProException : Exception { public readonly string Code; public int Of, Days; public long Until; public ProException(string code) : base(code) { Code = code; } }

    // JesseMode Pro on this computer: the licence, kept encrypted for this Windows user, checked against the server's public key,
    // bound to this computer, and safe against turning the clock back.
    static class Pro
    {
        // What the free plan allows
        public const int FreeHeight = 720, FreeFps = 60, FreeWheel = 4, FreeLibSounds = 30;

        [DataContract] class Saved
        {
            [DataMember] public string Session, Licence, ProId; [DataMember] public long Seen, Skew; [DataMember] public bool Trial = true;
        }
        static readonly object lk = new object();
        static Saved s = new Saved();
        static ProLicence now;
        public static event Action Changed;
        public static Action<Exception> Log = delegate { }; // the program writes these to its log

        static string FilePath { get { return Path.Combine(Settings.Dir, "pro.dat"); } }
        static long Ms(DateTime t) { return (long)(t.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds; }
        public static DateTime Time(long ms) { return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime(); }

        // ---------- this computer ----------
        static string device;
        // The computer and the Windows user, hashed: the licence works only here
        public static string Device
        {
            get
            {
                if (device != null) return device;
                string guid = "";
                try { using (var k = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography")) if (k != null) guid = (k.GetValue("MachineGuid") as string) ?? ""; } catch (Exception) { }
                string sid = ""; try { sid = WindowsIdentity.GetCurrent().User.Value; } catch (Exception) { }
                using (var h = SHA256.Create()) device = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes("jessemode-pro|" + guid + "|" + sid))).Replace("-", "").ToLowerInvariant();
                return device;
            }
        }

        // ---------- the licence ----------
        static string PublicKey()
        {
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("pro.pub")) return r == null ? null : new StreamReader(r).ReadToEnd();
        }
        static byte[] Unb64(string x) { x = x.Replace('-', '+').Replace('_', '/'); return Convert.FromBase64String(x + new string('=', (4 - x.Length % 4) % 4)); }

        // Null unless the server signed it, it is for this computer, and it has not run out. `at` is the server's time as this computer knows it.
        public static ProLicence Check(string lic, string dev, long at, string pubXml)
        {
            if (string.IsNullOrEmpty(lic) || string.IsNullOrEmpty(pubXml)) return null;
            var p = lic.Split('.'); if (p.Length != 2) return null;
            byte[] body, sig; try { body = Unb64(p[0]); sig = Unb64(p[1]); } catch (FormatException) { return null; }
            using (var rsa = new RSACryptoServiceProvider(new CspParameters(24))) // 24: the provider that knows SHA-256
            {
                rsa.PersistKeyInCsp = false; rsa.FromXmlString(pubXml); if (rsa.KeySize < 3072) return null;
                try { if (!rsa.VerifyData(body, CryptoConfig.MapNameToOID("SHA256"), sig)) return null; } catch (CryptographicException) { return null; }
            }
            ProLicence l; try { l = (ProLicence)new DataContractJsonSerializer(typeof(ProLicence)).ReadObject(new MemoryStream(body)); } catch (SerializationException) { return null; }
            if (l == null || l.V != 1 || l.Device != dev || at > l.Expires || at < l.Issued - 600000) return null;
            return l;
        }
        // The server's time, as far as this computer can tell. Turning the clock back does not help: the latest time seen is kept.
        static long ServerNow() { long t = Ms(DateTime.UtcNow); if (t > s.Seen) s.Seen = t; return Math.Max(t, s.Seen) + s.Skew; }

        public static void Load()
        {
            lock (lk)
            {
                try { if (File.Exists(FilePath)) s = (Saved)new DataContractJsonSerializer(typeof(Saved)).ReadObject(new MemoryStream(ProtectedData.Unprotect(File.ReadAllBytes(FilePath), Salt, DataProtectionScope.CurrentUser))) ?? new Saved(); }
                catch (Exception) { s = new Saved(); } // copied from another computer or user, or changed by hand: worth nothing
                Recheck();
            }
        }
        static readonly byte[] Salt = Encoding.ASCII.GetBytes("JesseMode.Pro.v1");
        static void Save()
        {
            try
            {
                Directory.CreateDirectory(Settings.Dir); var m = new MemoryStream(); new DataContractJsonSerializer(typeof(Saved)).WriteObject(m, s);
                File.WriteAllBytes(FilePath + ".tmp", ProtectedData.Protect(m.ToArray(), Salt, DataProtectionScope.CurrentUser));
                if (File.Exists(FilePath)) File.Replace(FilePath + ".tmp", FilePath, null); else File.Move(FilePath + ".tmp", FilePath);
            }
            catch (Exception e) { Log(e); }
        }
        static long savedSeen;
        static void Recheck()
        {
            now = Check(s.Licence, Device, ServerNow(), PublicKey());
            if (s.Seen - savedSeen > 600000) { savedSeen = s.Seen; Save(); } // the latest time seen is kept on disk too, now and then
        }

        // The licence, if it is still good right now
        public static ProLicence Now { get { lock (lk) { if (now != null && ServerNow() > now.Expires) Recheck(); return now; } } }
        public static bool On { get { var l = Now; return l != null && l.Pro; } }
        public static string ProId { get { var l = Now; return l != null && !string.IsNullOrEmpty(l.Id) ? l.Id : s.ProId ?? ""; } }
        public static bool HasSession { get { return !string.IsNullOrEmpty(s.Session); } }
        public static bool TrialFree { get { return s.Trial; } }
        // Cancelling: at once with the money back within the 7 days; after that only a plan that renews has something to stop
        public static bool CanCancel { get { var l = Now; return CanRefund || (l != null && l.Pro && l.Src == "paddle" && l.Plan != "lifetime" && l.Renews); } }
        public static bool CanRefund { get { var l = Now; return l != null && l.Pro && ServerNow() < l.RefundUntil; } }
        public static void Forget() { lock (lk) { s = new Saved { Seen = s.Seen }; now = null; try { File.Delete(FilePath); } catch (IOException) { } } Raise(); }
        static void Raise() { var c = Changed; if (c != null) try { c(); } catch (Exception e) { Log(e); } }

        // ---------- the server ----------
        [DataContract] class ProConfig { [DataMember] public string api; }
        static ProConfig config; static bool configRead;
        static ProConfig Config
        {
            get
            {
                if (configRead) return config; configRead = true;
                try { using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("pro.json")) if (r != null) config = (ProConfig)new DataContractJsonSerializer(typeof(ProConfig)).ReadObject(r); } catch (Exception e) { Log(e); }
                return config;
            }
        }
        // Set up in this build: a server, and the key to check its licences
        public static bool Ready { get { return Config != null && !string.IsNullOrEmpty(Config.api) && Config.api.StartsWith("https://") && PublicKey() != null; } }

        [DataContract] class Err { [DataMember] public string error; [DataMember] public int of, days; [DataMember] public long until; }
        [DataContract] class AuthR { [DataMember] public string session, proId; }
        [DataContract] class StatusR { [DataMember] public string licence, session; [DataMember] public bool trial, refunded; }
        [DataContract] public class Price { [DataMember] public long amount; [DataMember] public string currency; }
        [DataContract] public class Prices { [DataMember] public Price monthly, yearly, lifetime; }
        [DataContract] public class PlansR { [DataMember] public Prices prices; [DataMember] public bool trial; [DataMember] public int trialDays, refundDays; }
        [DataContract] class UrlR { [DataMember] public string url; [DataMember] public bool trial; }
        [DataContract] class TicketR { [DataMember] public string ticket; }
        [DataContract] public class JobR { [DataMember] public string job; [DataMember] public int left, of, days; } // how many sounds are left to split, of how many, in how many days
        [DataContract] public class CaptionSeg { [DataMember] public double s, e; [DataMember] public string t; }
        [DataContract] public class CaptionR { [DataMember] public string job, state, lang; [DataMember] public CaptionSeg[] segments; }
        [DataContract] class OkR { [DataMember] public bool ok; }
        [DataContract] public class SplitR { [DataMember] public string state, voice, music; }
        [DataContract] class DataR { [DataMember] public string data; }

        static string Q(string x) { var b = new StringBuilder("\""); foreach (char c in x ?? "") { if (c == '"' || c == '\\') b.Append('\\').Append(c); else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4")); else b.Append(c); } return b.Append('"').ToString(); }
        internal static string Body(params string[] kv) { var b = new StringBuilder("{"); for (int i = 0; i + 1 < kv.Length; i += 2) { if (i > 0) b.Append(','); b.Append(Q(kv[i])).Append(':').Append(Q(kv[i + 1])); } return b.Append('}').ToString(); }
        // Blocks: call from a worker thread
        internal static T Post<T>(string path, string json, int wait = 30000) where T : class
        {
            if (!Ready) throw new ProException("not_ready");
            var r = (HttpWebRequest)WebRequest.Create(Config.api.TrimEnd('/') + path); r.Method = "POST"; r.Timeout = wait; r.ReadWriteTimeout = wait; r.UserAgent = "JesseMode"; r.ContentType = "application/json";
            var b = Encoding.UTF8.GetBytes(json); r.ContentLength = b.Length; 
            // a line that breaks while sending is a connection problem, like one that breaks while waiting
            try { using (var o = r.GetRequestStream()) o.Write(b, 0, b.Length); } catch (IOException e) { throw new WebException(e.Message, e, WebExceptionStatus.SendFailure, null); }
            try
            {
                using (var rs = r.GetResponse()) using (var st = rs.GetResponseStream()) { var m = new MemoryStream(); st.CopyTo(m); m.Position = 0; return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(m); }
            }
            catch (WebException e)
            {
                var hr = e.Response as HttpWebResponse; if (hr == null) throw;
                string code = "server"; Err x = null; try { using (var st = hr.GetResponseStream()) { x = (Err)new DataContractJsonSerializer(typeof(Err)).ReadObject(st); if (x != null && !string.IsNullOrEmpty(x.error)) code = x.error; } } catch (Exception) { }
                if (code == "signin") lock (lk) { s.Session = null; Save(); }
                throw new ProException(code) { Of = x == null ? 0 : x.of, Days = x == null ? 0 : x.days, Until = x == null ? 0 : x.until };
            }
        }
        static void Take(string licence, string session)
        {
            lock (lk)
            {
                if (!string.IsNullOrEmpty(session)) s.Session = session;
                if (licence != null)
                {
                    var p = licence.Split('.'); ProLicence raw = null;
                    try { raw = (ProLicence)new DataContractJsonSerializer(typeof(ProLicence)).ReadObject(new MemoryStream(Unb64(p[0]))); } catch (Exception) { }
                    if (raw != null) s.Skew = raw.Issued - Ms(DateTime.UtcNow); // the server's clock minus ours, so a wrong clock here does not lock anyone out
                    s.Licence = licence; if (raw != null && !string.IsNullOrEmpty(raw.Id)) s.ProId = raw.Id;
                }
                Recheck(); Save();
            }
            Raise();
        }

        // Signs in to the Pro server with the Google or Discord account the program is signed in with
        public static void Auth(string provider, string token)
        {
            var r = Post<AuthR>("/auth", Body("provider", provider, "token", token));
            lock (lk) { s.Session = r.session; s.ProId = r.proId; Save(); }
            Refresh();
        }
        public static void Refresh()
        {
            if (!HasSession) return;
            var r = Post<StatusR>("/status", Body("session", s.Session, "device", Device));
            lock (lk) s.Trial = r.trial; Take(r.licence, r.session);
        }
        // One Sound: the server splits a sound (MP3) into its voice and its music. Blocks: call from a worker thread.
        // next: the job of the first piece, when this is a further piece of the same sound
        public static JobR SplitStart(byte[] mp3, string next) { return Post<JobR>("/split/start", Body("session", s.Session, "device", Device, "next", next ?? "", "audio", Convert.ToBase64String(mp3)), 120000); }
        public static SplitR SplitStatus(string job) { return Post<SplitR>("/split/status", Body("session", s.Session, "device", Device, "job", job)); }
        public static byte[] SplitFile(string job, string part) { return Convert.FromBase64String(Post<DataR>("/split/file", Body("session", s.Session, "device", Device, "job", job, "part", part)).data ?? ""); }
        // Clip to post: the words said in the clip (MP3 of its sound), then ask until the phrases with their times are ready. Pro only.
        public static CaptionR CaptionStart(byte[] mp3) { return Post<CaptionR>("/caption/start", Body("session", s.Session, "device", Device, "audio", Convert.ToBase64String(mp3)), 120000); }
        public static CaptionR CaptionStatus(string job) { return Post<CaptionR>("/caption/status", Body("session", s.Session, "device", Device, "job", job)); }
        // A sound (and its picture) for the community library: through the server, which limits how many a day (20 for each computer)
        public static void LibrarySend(string name, byte[] sound, byte[] pic) { Post<OkR>("/library/send", Body("device", Device, "name", name, "audio", Convert.ToBase64String(sound), "pic", pic == null ? "" : Convert.ToBase64String(pic)), 90000); }
        // Pro Max: the one-time plan (it was called "lifetime"): more sounds to split each month
        public static bool IsMax { get { var l = Now; return l != null && l.Pro && l.Plan == "lifetime"; } }
        public static PlansR Plans() { var r = Post<PlansR>("/plans", Body("session", s.Session, "device", Device)); lock (lk) s.Trial = r.trial; return r; }
        // The date on the terms, privacy and refund pages of the website: sent with a payment or a cancellation, as what was agreed to
        public const string PolicyVersion = "2026-12-20";
        public static string Checkout(string plan, string code) { return Post<UrlR>("/checkout", Body("session", s.Session, "device", Device, "plan", plan, "code", code ?? "", "agreed", PolicyVersion)).url; }
        // A gift code from JesseMode: Pro for some days (or for life) without paying
        public static void Redeem(string code) { var r = Post<StatusR>("/redeem", Body("session", s.Session, "device", Device, "code", code)); Take(r.licence, null); }
        // mode "refund" (within 7 days) or "end" (stop renewing)
        // True when the money of the last payment is on its way back
        public static bool Cancel(string mode, string reason = null) { var r = Post<StatusR>("/cancel", Body("session", s.Session, "device", Device, "mode", mode, "reason", reason ?? "", "agreed", reason == null ? "" : PolicyVersion)); Take(r.licence, null); return r.refunded; }

        // ---------- what the free plan allows ----------
        // The recording settings as they may be used: at most 720p and 60 FPS without Pro
        public static VideoSet Cap(VideoSet v, bool pro)
        {
            var c = v.Copy(); if (pro) return c;
            int h; if (!int.TryParse(c.Size, out h) || h > FreeHeight) c.Size = FreeHeight.ToString();
            if (c.Fps > FreeFps) c.Fps = VideoSet.FpsList.Where(x => x <= FreeFps).DefaultIfEmpty(30).Max();
            return c;
        }
        public static int FreeFpsAt() { int at = -1; for (int i = 0; i < VideoSet.FpsList.Length; i++) if (VideoSet.FpsList[i] <= FreeFps && (at < 0 || VideoSet.FpsList[i] > VideoSet.FpsList[at])) at = i; return at; }
        public static bool LockedSize(string size) { int h; return int.TryParse(size, out h) && h > FreeHeight; }
        // without Pro: a few reactions from the library on top of the starter ones
        public static bool LibRoom(int have, bool pro) { return pro || have < FreeLibSounds; }
        // how many reactions the wheel holds: 3 to 12, and at most FreeWheel without Pro
        public static int WheelCountFor(int want, bool pro) { int n = Math.Max(3, Math.Min(12, want)); return pro ? n : Math.Min(n, FreeWheel); }
        // The game character voices, and voices of one's own saved from them
    }
}
