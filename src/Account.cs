using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace JesseMode
{
    [DataContract] class GClient { [DataMember] public string client_id; [DataMember] public string client_secret; }
    [DataContract] class GFile { [DataMember] public GClient installed; }
    [DataContract] class GToken { [DataMember] public string access_token; [DataMember] public string refresh_token; [DataMember] public int expires_in; [DataMember] public string scope; [DataMember] public string id_token; }
    [DataContract] class GUser { [DataMember] public string email; [DataMember] public string name; [DataMember] public string picture; }
    [DataContract] class DFile { [DataMember] public string id; [DataMember] public string name; [DataMember] public string md5Checksum; }
    [DataContract] class DList { [DataMember] public DFile[] files; [DataMember] public string nextPageToken; }
    [DataContract] class AccData { [DataMember] public string Refresh; [DataMember] public string Email; [DataMember] public string Name; [DataMember] public string Md5; [DataMember] public string Kind; [DataMember] public string Asked; }
    [DataContract] class MUser { [DataMember] public string id; [DataMember] public string displayName; [DataMember] public string mail; [DataMember] public string userPrincipalName; }
    [DataContract] class DUser { [DataMember] public string id; [DataMember] public string username; [DataMember] public string global_name; [DataMember] public string avatar; }

    class AccountException : Exception { public AccountException(string m) : base(m) { } }

    // Google sign-in (system browser, PKCE) and a private copy of the settings in the user's own Drive app folder.
    // Discord sign-in only gives a name and a picture: it has no place for settings, and no token is kept.
    // All network methods block: call them from a worker thread.
    class Account
    {
        const string DriveScope = "https://www.googleapis.com/auth/drive.appdata", SettingsName = "settings.json";
        static string DataPath { get { return Path.Combine(Settings.Dir, "account.dat"); } }
        static string ClientPath { get { return Path.Combine(Settings.Dir, "google.json"); } }
        public static string AvatarPath { get { return Path.Combine(Settings.Dir, "avatar.img"); } }
        volatile AccData d; string access; DateTime accessEnd; volatile TcpListener waiting; readonly object lk = new object();

        public bool SignedIn { get { return d != null; } }
        // Signed in with Discord or Microsoft: a name and a picture only, the settings stay on this device
        public bool IsDiscord { get { var x = d; return x != null && (x.Kind == "discord" || x.Kind == "microsoft"); } }
        public string Via { get { var x = d; return x != null && x.Kind == "microsoft" ? "Microsoft" : x != null && x.Kind == "discord" ? "Discord" : "Google"; } }
        // Pro is bought with a Google or Microsoft account only, so that it can always be got back (the server refuses the others too)
        internal static bool MayPay(string kind) { return string.IsNullOrEmpty(kind) || kind == "microsoft"; }
        public bool CanPay { get { var x = d; return x != null && MayPay(x.Kind); } }
        // Can the Pro server be told now who this is? Google: any time. Microsoft: for a while after signing in (no token is kept on the disk)
        string msToken; DateTime msEnd;
        public bool CanProve { get { var x = d; return x != null && (x.Kind == "microsoft" ? msToken != null && DateTime.UtcNow < msEnd : !string.IsNullOrEmpty(x.Refresh)); } }
        public void ProSignIn() { var x = d; if (x != null && x.Kind == "microsoft") Pro.Auth("microsoft", msToken); else Pro.Auth("google", GoogleAccess()); }
        public bool CanSync { get { return SignedIn && !IsDiscord; } }
        public bool Waiting { get { return waiting != null; } }
        public string Name { get { var x = d; return x == null ? "" : x.Name; } }
        public string Email { get { var x = d; return x == null ? "" : x.Email; } }

        public Account()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            try { if (File.Exists(DataPath)) { var x = From<AccData>(ProtectedData.Unprotect(File.ReadAllBytes(DataPath), null, DataProtectionScope.CurrentUser)); if (!string.IsNullOrEmpty(x.Refresh) || x.Kind == "discord" || x.Kind == "microsoft") d = x; } }
            catch (Exception) { } // copied from another Windows user: sign in again
        }
        void Store(AccData x) { Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(DataPath, ProtectedData.Protect(To(x), null, DataProtectionScope.CurrentUser)); }

        // ---------- client id ----------
        internal static bool ValidClient(byte[] b) { return ParseClient(b) != null; }
        static GClient ParseClient(byte[] b) { try { var g = From<GFile>(b); return g == null || g.installed == null || string.IsNullOrEmpty(g.installed.client_id) ? null : g.installed; } catch (Exception) { return null; } }
        static GClient Client()
        {
            try { if (File.Exists(ClientPath)) { var c = ParseClient(File.ReadAllBytes(ClientPath)); if (c != null) return c; } } catch (IOException) { }
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("google.json"))
            {
                if (s == null) return null; var m = new MemoryStream(); s.CopyTo(m); return ParseClient(m.ToArray());
            }
        }
        public static bool Ready { get { return Client() != null; } }
        public static bool UseClientFile(string path)
        {
            var b = File.ReadAllBytes(path); if (!ValidClient(b)) return false;
            Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(ClientPath, b); return true;
        }

        // The Discord application id is public, not a secret
        public const string DiscordReturn = "http://127.0.0.1:47931/";
        static string DiscordPath { get { return Path.Combine(Settings.Dir, "discord.txt"); } }
        internal static bool ValidDiscord(string s) { return s != null && Regex.IsMatch(s, @"^\d{17,20}\z"); }
        static string DiscordId()
        {
            try { if (File.Exists(DiscordPath)) { string s = File.ReadAllText(DiscordPath).Trim(); if (ValidDiscord(s)) return s; } } catch (IOException) { }
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("discord.txt")) { if (r == null) return null; string s = new StreamReader(r).ReadToEnd().Trim(); return ValidDiscord(s) ? s : null; }
        }
        public static bool DiscordReady { get { return DiscordId() != null; } }

        // The Microsoft application (client) id is public, not a secret. Registered in Microsoft Entra as a "Mobile and desktop" app with the redirect http://localhost
        public const string MicrosoftReturn = "http://localhost:47932";
        static string MicrosoftPath { get { return Path.Combine(Settings.Dir, "microsoft.txt"); } }
        internal static bool ValidMicrosoft(string s) { Guid g; return s != null && s.Length == 36 && Guid.TryParse(s, out g); }
        static string MicrosoftId()
        {
            try { if (File.Exists(MicrosoftPath)) { string s = File.ReadAllText(MicrosoftPath).Trim(); if (ValidMicrosoft(s)) return s; } } catch (IOException) { }
            using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("microsoft.txt")) { if (r == null) return null; string s = new StreamReader(r).ReadToEnd().Trim(); return ValidMicrosoft(s) ? s : null; }
        }
        public static bool MicrosoftReady { get { return MicrosoftId() != null; } }
        public static bool UseMicrosoftId(string s) { s = (s ?? "").Trim(); if (!ValidMicrosoft(s)) return false; Directory.CreateDirectory(Settings.Dir); File.WriteAllText(MicrosoftPath, s); return true; }
        public static bool UseDiscordId(string s) { s = (s ?? "").Trim(); if (!ValidDiscord(s)) return false; Directory.CreateDirectory(Settings.Dir); File.WriteAllText(DiscordPath, s); return true; }

        // ---------- sign in ----------
        internal static string B64(byte[] b) { return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static string Rnd(int n) { var b = new byte[n]; using (var r = new RNGCryptoServiceProvider()) r.GetBytes(b); return B64(b); }
        internal static string Challenge(string verifier) { using (var h = SHA256.Create()) return B64(h.ComputeHash(Encoding.ASCII.GetBytes(verifier))); }
        public void Cancel() { waiting = null; }

        // back: called (on the waiting thread) as soon as the browser has come back (true: signed in there, false: cancelled), so the program can come to the front at once
        public void SignIn(bool discord, Action<string> open, Action<bool> back = null) { SignIn(discord ? "discord" : "google", open, back); }
        public void SignIn(string kind, Action<string> open, Action<bool> back = null) { if (kind == "discord") SignInDiscord(open, back); else if (kind == "microsoft") SignInMicrosoft(open, back); else SignInGoogle(open, back); }
        void SignInGoogle(Action<string> open, Action<bool> back)
        {
            var c = Client(); if (c == null) throw new AccountException(L.T("ملف Google غير موجود"));
            string verifier = Rnd(48), state = Rnd(18);
            var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); waiting = l;
            try
            {
                string redirect = "http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/";
                open("https://accounts.google.com/o/oauth2/v2/auth?response_type=code&access_type=offline&prompt=consent&code_challenge_method=S256&client_id=" + Uri.EscapeDataString(c.client_id) + "&redirect_uri=" + Uri.EscapeDataString(redirect) +
                    "&scope=" + Uri.EscapeDataString("openid email profile " + DriveScope) + "&state=" + state + "&code_challenge=" + Challenge(verifier));
                string code = WaitCode(l, state, "Google", back);
                var tok = Token("grant_type=authorization_code&code=" + Uri.EscapeDataString(code) + "&redirect_uri=" + Uri.EscapeDataString(redirect) + "&code_verifier=" + verifier, c);
                if (string.IsNullOrEmpty(tok.refresh_token)) throw new AccountException(L.T("لم يُكمل Google تسجيل الدخول. حاول مرة أخرى."));
                if (tok.scope == null || !tok.scope.Contains(DriveScope)) throw new AccountException(L.T("يجب السماح بحفظ الإعدادات في Drive. أعد المحاولة وضع علامة على الخيار."));
                var u = From<GUser>(Http("GET", "https://openidconnect.googleapis.com/v1/userinfo", null, null, tok.access_token));
                try { if (!string.IsNullOrEmpty(u.picture) && u.picture.StartsWith("https://")) File.WriteAllBytes(AvatarPath, Http("GET", u.picture, null, null, null)); } catch (Exception) { } // the picture is only decoration
                access = tok.access_token; accessEnd = DateTime.UtcNow.AddSeconds(tok.expires_in - 60);
                if (Pro.Ready) try { Pro.Forget(); /* never the session of the account before */ Pro.Auth("google", tok.access_token); } catch (Exception) { } // JesseMode Pro knows the account by this
                var x = new AccData { Refresh = tok.refresh_token, Email = u.email ?? "", Name = string.IsNullOrEmpty(u.name) ? (u.email ?? "") : u.name, Md5 = "" }; Store(x); d = x;
            }
            finally { l.Stop(); if (waiting == l) waiting = null; }
        }
        // Waits for the browser to come back with the code
        string WaitCode(TcpListener l, string state, string who, Action<bool> back)
        {
            string code = null; DateTime end = DateTime.UtcNow.AddMinutes(5);
            while (code == null)
            {
                while (!l.Pending())
                {
                    if (waiting != l) throw new OperationCanceledException();
                    if (DateTime.UtcNow > end) throw new AccountException(L.T("انتهى وقت تسجيل الدخول. حاول مرة أخرى."));
                    System.Threading.Thread.Sleep(100);
                }
                using (var t = l.AcceptTcpClient())
                {
                    t.ReceiveTimeout = 4000; string line = "";
                    try { line = new StreamReader(t.GetStream(), Encoding.ASCII).ReadLine() ?? ""; } catch (IOException) { }
                    string err = Q(line, "error"), got = Q(line, "code"); bool mine = Q(line, "state") == state, ok = mine && got != null;
                    bool cancelled = mine && !ok && err != null;
                    byte[] body = Encoding.UTF8.GetBytes(ok || cancelled ? Page(ok, who) : "");
                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + (body.Length == 0 ? "404 Not Found" : "200 OK") + "\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
                    try { t.GetStream().Write(head, 0, head.Length); t.GetStream().Write(body, 0, body.Length); } catch (IOException) { }
                    if ((ok || cancelled) && back != null) try { back(ok); } catch (Exception) { } // the program comes to the front now, not after the account is read
                    if (ok) code = got; else if (cancelled) throw new OperationCanceledException();
                }
            }
            return code;
        }
        // The page the browser shows when it comes back: in the program's language, in the colours of the website, light or dark like the browser
        internal static string Page(bool ok, bool discord) { return Page(ok, discord ? "Discord" : "Google"); }
        internal static string Page(bool ok, string who)
        {
            string logo = "";
            try { using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png")) if (r != null) { var m = new MemoryStream(); r.CopyTo(m); logo = "data:image/png;base64," + Convert.ToBase64String(m.ToArray()); } } catch (Exception) { }
            Func<string, string> h = WebUtility.HtmlEncode;
            string title = ok ? L.T("تم تسجيل الدخول") : L.T("أُلغي تسجيل الدخول");
            string line = ok ? string.Format(L.T("سجّلت الدخول عبر {0}، ورجعناك إلى JesseMode."), who) : L.T("لم يتغيّر شيء. ارجع إلى JesseMode وحاول مرة أخرى متى شئت.");
            string mark = ok ? "<path d='M7 12.5l3.2 3.2L17 9' />" : "<path d='M8 8l8 8M16 8l-8 8' />";
            var s = new StringBuilder();
            s.Append("<!DOCTYPE html><html lang='").Append(L.Lang).Append("' dir='").Append(L.En ? "ltr" : "rtl").Append("'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>");
            s.Append("<title>").Append(h(title)).Append(" · ").Append(L.Name).Append("</title><link rel='icon' href='").Append(logo == "" ? "data:," : logo).Append("'><style>");
            s.Append(":root{--bg:#16131a;--panel:#201c25;--line:#352e3b;--text:#f3f0f5;--dim:#a79fae;--red:#e80028;--red2:#b3001f;--glow:rgba(232,0,40,.22);--mark:").Append(ok ? "var(--red)" : "#6b6372").Append(";color-scheme:dark}");
            s.Append("@media (prefers-color-scheme:light){:root{--bg:#f5f3f7;--panel:#fff;--line:#e3dde7;--text:#19151d;--dim:#655d6b;--glow:rgba(232,0,40,.12);color-scheme:light}}");
            s.Append("*{box-sizing:border-box}html,body{height:100%}body{margin:0;display:grid;place-items:center;padding:24px;background:radial-gradient(900px 520px at 50% -10%,var(--glow),transparent 70%),var(--bg);color:var(--text);font:400 16px/1.7 'Segoe UI',Tahoma,sans-serif}");
            s.Append(".card{width:100%;max-width:440px;background:var(--panel);border:1px solid var(--line);border-radius:24px;padding:40px 32px 28px;text-align:center;box-shadow:0 30px 80px rgba(0,0,0,.28);animation:up .45s cubic-bezier(.2,.8,.2,1) both}");
            s.Append(".logo{position:relative;width:96px;height:96px;margin:0 auto 22px}.logo img{width:96px;height:96px;border-radius:50%;display:block;box-shadow:0 10px 30px var(--glow)}");
            s.Append(".badge{position:absolute;bottom:-4px;inset-inline-end:-4px;width:38px;height:38px;border-radius:50%;background:var(--mark);border:4px solid var(--panel);display:grid;place-items:center;animation:pop .4s .25s cubic-bezier(.3,1.6,.5,1) both}");
            s.Append(".badge svg{width:22px;height:22px;fill:none;stroke:#fff;stroke-width:2.6;stroke-linecap:round;stroke-linejoin:round}.badge path{stroke-dasharray:24;stroke-dashoffset:24;animation:draw .35s .5s ease-out forwards}");
            s.Append("h1{margin:0 0 8px;font-size:26px;line-height:1.3;font-weight:700}p{margin:0;color:var(--dim)}.hint{margin-top:22px;font-size:14px}");
            s.Append("button{margin-top:14px;font:600 15px 'Segoe UI',Tahoma,sans-serif;color:#fff;background:var(--red);border:0;border-radius:12px;padding:11px 24px;cursor:pointer;box-shadow:0 10px 26px rgba(232,0,40,.28);transition:background .15s,transform .15s}button:hover{background:var(--red2);transform:translateY(-1px)}button:focus-visible{outline:2px solid var(--red);outline-offset:3px}");
            s.Append(".foot{margin-top:26px;padding-top:16px;border-top:1px solid var(--line);font-size:13px;color:var(--dim)}.foot b{color:var(--text)}");
            s.Append("@keyframes up{from{opacity:0;transform:translateY(14px)}}@keyframes pop{from{transform:scale(0)}}@keyframes draw{to{stroke-dashoffset:0}}");
            s.Append("@media (prefers-reduced-motion:reduce){*{animation:none!important}.badge path{stroke-dashoffset:0}}</style></head><body><main class='card'>");
            s.Append("<div class='logo'>").Append(logo == "" ? "" : "<img alt='' src='" + logo + "'>").Append("<span class='badge'><svg viewBox='0 0 24 24' aria-hidden='true'>").Append(mark).Append("</svg></span></div>");
            s.Append("<h1>").Append(h(title)).Append("</h1><p>").Append(h(line)).Append("</p>");
            s.Append("<p class='hint' id='hint' data-left='").Append(h(L.T("أغلق هذه الصفحة من المتصفح، أو اضغط Ctrl+W."))).Append("'>").Append(h(L.T("يمكنك إغلاق هذه الصفحة الآن."))).Append("</p>");
            s.Append("<button type='button' id='close'>").Append(h(L.T("إغلاق الصفحة"))).Append("</button>");
            s.Append("<div class='foot'><b>").Append(L.Name).Append("</b> · ").Append(h(L.T("مغيّر صوت ومكسر ورياكشنات لـ Windows"))).Append("</div></main>");
            s.Append("<script>document.getElementById('close').onclick=function(){window.close();setTimeout(function(){var e=document.getElementById('hint');e.textContent=e.getAttribute('data-left');this.style.display='none'}.bind(this),300)};</script></body></html>");
            return s.ToString();
        }
        void SignInDiscord(Action<string> open, Action<bool> back)
        {
            string id = DiscordId(); if (id == null) throw new AccountException(L.T("الدخول عبر Discord غير مجهّز بعد في هذه النسخة."));
            string verifier = Rnd(48), state = Rnd(18);
            var l = new TcpListener(IPAddress.Loopback, new Uri(DiscordReturn).Port);
            try { l.Start(); } catch (SocketException) { throw new AccountException(L.T("برنامج آخر يمنع تسجيل الدخول. أغلقه وحاول مرة أخرى.")); }
            waiting = l;
            try
            {
                open("https://discord.com/oauth2/authorize?response_type=code&prompt=consent&scope=identify&code_challenge_method=S256&client_id=" + id + "&redirect_uri=" + Uri.EscapeDataString(DiscordReturn) + "&state=" + state + "&code_challenge=" + Challenge(verifier));
                string code = WaitCode(l, state, "Discord", back); const string form = "application/x-www-form-urlencoded";
                GToken tok; DUser u;
                try
                {
                    tok = From<GToken>(Http("POST", "https://discord.com/api/oauth2/token", form, Encoding.ASCII.GetBytes("grant_type=authorization_code&client_id=" + id + "&code=" + Uri.EscapeDataString(code) + "&redirect_uri=" + Uri.EscapeDataString(DiscordReturn) + "&code_verifier=" + verifier), null));
                    u = From<DUser>(Http("GET", "https://discord.com/api/users/@me", null, null, tok.access_token));
                }
                catch (WebException e) { if (e.Response == null) throw; throw new AccountException(L.T("رفض Discord تسجيل الدخول. تأكد أن Public Client مفعّل في تطبيق Discord.")); }
                if (waiting != l) throw new OperationCanceledException();
                try { File.Delete(AvatarPath); string pic = Picture(u.id, u.avatar); if (pic != null) { Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(AvatarPath, Http("GET", pic, null, null, null)); } } catch (Exception) { } // the picture is only decoration
                if (Pro.Ready) try { Pro.Forget(); Pro.Auth("discord", tok.access_token); } catch (Exception) { } // JesseMode Pro knows the account by this, before the token is dropped
                try { Http("POST", "https://discord.com/api/oauth2/token/revoke", form, Encoding.ASCII.GetBytes("client_id=" + id + "&token=" + Uri.EscapeDataString(tok.access_token)), null); } catch (Exception) { } // not needed any more
                var x = new AccData { Kind = "discord", Refresh = "", Email = "@" + u.username, Name = string.IsNullOrEmpty(u.global_name) ? u.username : u.global_name, Md5 = "" }; Store(x); d = x;
            }
            finally { l.Stop(); if (waiting == l) waiting = null; }
        }
        // Microsoft sign-in: the system browser, PKCE, no secret. Only a name and a picture are read, and no token is kept
        void SignInMicrosoft(Action<string> open, Action<bool> back)
        {
            string id = MicrosoftId(); if (id == null) throw new AccountException(L.T("الدخول عبر Microsoft غير مجهّز بعد في هذه النسخة."));
            string verifier = Rnd(48), state = Rnd(18); const string scope = "openid profile User.Read", form = "application/x-www-form-urlencoded";
            var l = new TcpListener(IPAddress.Loopback, new Uri(MicrosoftReturn).Port);
            try { l.Start(); } catch (SocketException) { throw new AccountException(L.T("برنامج آخر يمنع تسجيل الدخول. أغلقه وحاول مرة أخرى.")); }
            waiting = l;
            try
            {
                open("https://login.microsoftonline.com/common/oauth2/v2.0/authorize?response_type=code&response_mode=query&prompt=select_account&code_challenge_method=S256&client_id=" + id + "&redirect_uri=" + Uri.EscapeDataString(MicrosoftReturn) + "&scope=" + Uri.EscapeDataString(scope) + "&state=" + state + "&code_challenge=" + Challenge(verifier));
                string code = WaitCode(l, state, "Microsoft", back);
                GToken tok; MUser u;
                try
                {
                    tok = From<GToken>(Http("POST", "https://login.microsoftonline.com/common/oauth2/v2.0/token", form, Encoding.ASCII.GetBytes("grant_type=authorization_code&client_id=" + id + "&code=" + Uri.EscapeDataString(code) + "&redirect_uri=" + Uri.EscapeDataString(MicrosoftReturn) + "&code_verifier=" + verifier + "&scope=" + Uri.EscapeDataString(scope)), null));
                    u = From<MUser>(Http("GET", "https://graph.microsoft.com/v1.0/me?$select=id,displayName,mail,userPrincipalName", null, null, tok.access_token));
                }
                catch (WebException e) { if (e.Response == null) throw; throw new AccountException(L.T("رفض Microsoft تسجيل الدخول. حاول مرة أخرى.")); }
                if (waiting != l) throw new OperationCanceledException();
                try { File.Delete(AvatarPath); Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(AvatarPath, Http("GET", "https://graph.microsoft.com/v1.0/me/photos/96x96/$value", null, null, tok.access_token)); } catch (Exception) { } // many accounts have no picture
                msToken = tok.id_token; msEnd = DateTime.UtcNow.AddMinutes(50);
                if (Pro.Ready) try { Pro.Forget(); Pro.Auth("microsoft", tok.id_token); } catch (Exception) { } // JesseMode Pro knows the account by this: Microsoft's signed statement, made for this program only
                string mail = !string.IsNullOrEmpty(u.mail) ? u.mail : (u.userPrincipalName ?? "");
                var x = new AccData { Kind = "microsoft", Refresh = "", Email = mail, Name = string.IsNullOrEmpty(u.displayName) ? mail : u.displayName, Md5 = "" }; Store(x); d = x;
            }
            finally { l.Stop(); if (waiting == l) waiting = null; }
        }
        // Null when the user has no picture, or when Discord sent something unexpected
        internal static string Picture(string id, string hash) { return Regex.IsMatch(id ?? "", @"^\d+\z") && Regex.IsMatch(hash ?? "", @"^\w+\z") ? "https://cdn.discordapp.com/avatars/" + id + "/" + hash + ".png?size=128" : null; }
        internal static string Q(string line, string key) { var m = Regex.Match(line, "[?&]" + key + "=([^& ]*)"); return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null; }

        // Forget the account here and tell Google to drop the permission
        public void SignOut()
        {
            lock (lk)
            {
                string r = d == null ? null : d.Refresh; d = null; access = null; msToken = null; Pro.Forget();
                foreach (var f in new[] { DataPath, AvatarPath }) try { File.Delete(f); } catch (IOException) { }
                if (!string.IsNullOrEmpty(r)) try { Http("POST", "https://oauth2.googleapis.com/revoke", "application/x-www-form-urlencoded", Encoding.ASCII.GetBytes("token=" + Uri.EscapeDataString(r)), null); } catch (Exception) { }
            }
        }

        static GToken Token(string form, GClient c)
        {
            form += "&client_id=" + Uri.EscapeDataString(c.client_id) + "&client_secret=" + Uri.EscapeDataString(c.client_secret ?? "");
            return From<GToken>(Http("POST", "https://oauth2.googleapis.com/token", "application/x-www-form-urlencoded", Encoding.ASCII.GetBytes(form), null));
        }
        string Access()
        {
            var x = d; if (x == null) throw new OperationCanceledException();
            if (access != null && DateTime.UtcNow < accessEnd) return access;
            var c = Client(); if (c == null) throw new AccountException(L.T("ملف Google غير موجود"));
            try { var t = Token("grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(x.Refresh), c); access = t.access_token; accessEnd = DateTime.UtcNow.AddSeconds(t.expires_in - 60); return access; }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse; if (r != null && (int)r.StatusCode == 400) throw new AccountException(L.T("انتهت صلاحية الدخول. سجّل الخروج ثم ادخل مرة أخرى."));
                throw;
            }
        }

        // A fresh Google token, for the Pro server to know who this is (Google accounts only)
        public string GoogleAccess() { lock (lk) return Access(); }

        // ---------- sync ----------
        public enum Result { Same, Pushed, RemoteNewer }
        // Copies local changes to Drive. If another device wrote there since our last sync, nothing is overwritten unless force is set.
        public Result Push(byte[] payload, List<string> files, bool force)
        {
            lock (lk)
            {
                string a = Access(), md5 = Md5(payload); if (!force && md5 == d.Md5 && checkedRemote) return Result.Same;
                var remote = List(a); var set = remote.FirstOrDefault(f => f.name == SettingsName); checkedRemote = true;
                if (set != null && set.md5Checksum == md5) { Mark(md5); return Result.Same; }
                if (!force && set != null && set.md5Checksum != d.Md5) { checkedRemote = false; LastRemote = set.md5Checksum; return Result.RemoteNewer; }
                foreach (var f in files)
                {
                    string n = Path.GetFileName(f); if (!File.Exists(f) || remote.Any(x => x.name == n)) continue;
                    Create(a, n, File.ReadAllBytes(f));
                }
                if (set == null) Create(a, SettingsName, payload); else Http("PATCH", "https://www.googleapis.com/upload/drive/v3/files/" + set.id + "?uploadType=media", "application/json", payload, a);
                var keep = new HashSet<string>(files.Select(Path.GetFileName)) { SettingsName };
                foreach (var f in remote.Where(x => !keep.Contains(x.name))) try { Http("DELETE", "https://www.googleapis.com/drive/v3/files/" + f.id, null, null, a); } catch (WebException) { }
                Mark(md5); return Result.Pushed;
            }
        }
        // The copy in the account that was newer, and whether the user was already asked about that very copy: they are asked once for it, not at every start
        public string LastRemote;
        public bool AskedAbout(string md5) { lock (lk) return md5 != null && d != null && d.Asked == md5; }
        public void MarkAsked(string md5) { lock (lk) { if (md5 == null || d == null || d.Asked == md5) return; d.Asked = md5; Store(d); } }
        bool checkedRemote; // another device may have written while we were closed: look once per run
        void Mark(string md5) { if (d.Md5 == md5) return; d.Md5 = md5; Store(d); }
        // Null when nothing was saved in the account yet. Missing sounds and pictures are downloaded too.
        public Settings Pull(Func<Settings, List<string>> filesOf)
        {
            lock (lk)
            {
                string a = Access(); var remote = List(a); var set = remote.FirstOrDefault(f => f.name == SettingsName); if (set == null) return null;
                byte[] b = Get(a, set.id); var s = Settings.Parse(b);
                foreach (var f in filesOf(s))
                {
                    var r = remote.FirstOrDefault(x => x.name == Path.GetFileName(f)); if (r == null || File.Exists(f)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(f)); File.WriteAllBytes(f + ".tmp", Get(a, r.id)); File.Move(f + ".tmp", f);
                }
                Mark(Md5(b)); return s;
            }
        }
        static byte[] Get(string a, string id) { return Http("GET", "https://www.googleapis.com/drive/v3/files/" + id + "?alt=media", null, null, a); }
        static List<DFile> List(string a)
        {
            var all = new List<DFile>(); string page = "";
            do
            {
                var l = From<DList>(Http("GET", "https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&pageSize=500&fields=" + Uri.EscapeDataString("nextPageToken,files(id,name,md5Checksum)") + page, null, null, a));
                if (l.files != null) all.AddRange(l.files); page = string.IsNullOrEmpty(l.nextPageToken) ? null : "&pageToken=" + Uri.EscapeDataString(l.nextPageToken);
            } while (page != null);
            return all;
        }
        static void Create(string a, string name, byte[] data)
        {
            string bd = "jv" + Guid.NewGuid().ToString("N"); var m = new MemoryStream();
            Action<string> w = delegate(string s) { var b = Encoding.UTF8.GetBytes(s); m.Write(b, 0, b.Length); };
            w("--" + bd + "\r\nContent-Type: application/json; charset=UTF-8\r\n\r\n{\"name\":\"" + name.Replace("\\", "").Replace("\"", "") + "\",\"parents\":[\"appDataFolder\"]}\r\n--" + bd + "\r\nContent-Type: application/octet-stream\r\n\r\n");
            m.Write(data, 0, data.Length); w("\r\n--" + bd + "--");
            Http("POST", "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart", "multipart/related; boundary=" + bd, m.ToArray(), a);
        }

        static byte[] Http(string method, string url, string type, byte[] body, string bearer)
        {
            var r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = 30000; r.ReadWriteTimeout = 120000; r.UserAgent = "JesseMode";
            if (bearer != null) r.Headers["Authorization"] = "Bearer " + bearer;
            if (body != null) { r.ContentType = type; r.ContentLength = body.Length; using (var s = r.GetRequestStream()) s.Write(body, 0, body.Length); }
            using (var rs = r.GetResponse()) using (var s = rs.GetResponseStream()) { var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }
        }
        internal static string Md5(byte[] b) { using (var h = MD5.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }
        static T From<T>(byte[] b) where T : class { return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(new MemoryStream(b)); }
        static byte[] To<T>(T o) { var m = new MemoryStream(); new DataContractJsonSerializer(typeof(T)).WriteObject(m, o); return m.ToArray(); }
    }
}
