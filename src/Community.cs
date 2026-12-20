using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace JesseMode
{
    // Firestore's JSON: every value is wrapped in its type ({"stringValue": "…"})
    [DataContract] class FbConf { [DataMember] public string apiKey; [DataMember] public string projectId; [DataMember(EmitDefaultValue = false)] public string database; } // database: empty = "(default)"
    [DataContract] class FbAuth
    {
        [DataMember(EmitDefaultValue = false)] public string idToken, refreshToken, localId; // sign-up
        [DataMember(EmitDefaultValue = false)] public string id_token, refresh_token, user_id; // refresh
    }
    [DataContract] class FsVal { [DataMember(EmitDefaultValue = false)] public string stringValue, integerValue, bytesValue; [DataMember(EmitDefaultValue = false)] public bool? booleanValue; }
    [DataContract] class FsSoundFields { [DataMember(EmitDefaultValue = false)] public FsVal name, status, uid, size, ext, pic; } // pic: a picture waits in pics/{id}
    [DataContract] class FsSoundDoc { [DataMember(EmitDefaultValue = false)] public string name, createTime; [DataMember] public FsSoundFields fields; }
    [DataContract] class FsHit { [DataMember(EmitDefaultValue = false)] public FsSoundDoc document; }
    [DataContract] class FsAudioFields { [DataMember(EmitDefaultValue = false)] public FsVal data, uid; }
    [DataContract] class FsAudioDoc { [DataMember] public FsAudioFields fields; }

    // A sound that someone shared and a reviewer approved
    class Shared { public string Id, Name, Ext; public long Size; public DateTime When; public bool Pic; }

    // The community library on Firebase (Firestore through its REST API, so the app needs no extra library).
    // The app signs in anonymously: enough to send a sound, which stays hidden until a reviewer approves it on the review site.
    static class Community
    {
        public const int MaxBytes = 750000; // a Firestore document holds up to 1 MiB; the rules allow this much sound
        static readonly FbConf conf = LoadConf();
        public static bool Ready { get { return conf != null; } }

        // the library address in services.json is built into the exe; a copy in the settings folder is used when the build has none
        static FbConf LoadConf()
        {
            try
            {
                byte[] b = null;
                using (var r = Assembly.GetExecutingAssembly().GetManifestResourceStream("firebase.json")) if (r != null) { var m = new MemoryStream(); r.CopyTo(m); b = m.ToArray(); }
                string local = Path.Combine(Settings.Dir, "firebase.json"); if (b == null && File.Exists(local)) b = File.ReadAllBytes(local);
                if (b == null) return null;
                var c = From<FbConf>(b);
                bool ok = c != null && System.Text.RegularExpressions.Regex.IsMatch(c.projectId ?? "", @"^[a-z0-9-]{4,40}\z") && System.Text.RegularExpressions.Regex.IsMatch(c.apiKey ?? "", @"^[\w-]{20,60}\z")
                    && (string.IsNullOrEmpty(c.database) || System.Text.RegularExpressions.Regex.IsMatch(c.database, @"^(\(default\)|[a-z][a-z0-9-]{2,62})\z"));
                return ok ? c : null;
            }
            catch (Exception) { return null; }
        }
        static string Docs { get { return "https://firestore.googleapis.com/v1/projects/" + conf.projectId + "/databases/" + (string.IsNullOrEmpty(conf.database) ? "(default)" : conf.database) + "/documents"; } }

        // ---------- what a sound file really is ----------
        // The first bytes tell the type, whatever the file's name says. Only sound files pass.
        public static string Kind(byte[] b)
        {
            if (b == null || b.Length < 12) return null;
            Func<int, string, bool> at = delegate(int i, string s) { for (int k = 0; k < s.Length; k++) if (b[i + k] != (byte)s[k]) return false; return true; };
            if (at(0, "RIFF") && at(8, "WAVE")) return "wav";
            if (at(0, "fLaC")) return "flac";
            if (at(4, "ftyp") && (at(8, "M4A ") || at(8, "M4B "))) return "m4a"; // sound only: a video's mp4 is refused
            if (at(0, "ID3") || (b[0] == 0xFF && (b[1] & 0xE0) == 0xE0)) return "mp3";
            return null;
        }

        // ---------- the library ----------
        // Every approved sound, newest first
        public static List<Shared> List()
        {
            const string q = "{\"structuredQuery\":{\"from\":[{\"collectionId\":\"sounds\"}],\"where\":{\"fieldFilter\":{\"field\":{\"fieldPath\":\"status\"},\"op\":\"EQUAL\",\"value\":{\"stringValue\":\"approved\"}}},\"limit\":5000}}";
            var hits = From<FsHit[]>(Http("POST", Docs + ":runQuery", Encoding.UTF8.GetBytes(q), null));
            var l = new List<Shared>();
            foreach (var h in hits ?? new FsHit[0])
            {
                var d = h.document; if (d == null || d.fields == null || d.fields.name == null) continue;
                string id = d.name.Substring(d.name.LastIndexOf('/') + 1); long size; long.TryParse(d.fields.size == null ? "0" : d.fields.size.integerValue, out size);
                DateTime when; DateTime.TryParse(d.createTime, null, System.Globalization.DateTimeStyles.RoundtripKind, out when);
                l.Add(new Shared { Id = id, Name = d.fields.name.stringValue, Ext = d.fields.ext == null ? "mp3" : d.fields.ext.stringValue, Size = size, When = when, Pic = d.fields.pic != null && d.fields.pic.booleanValue == true });
            }
            return l.OrderByDescending(x => x.When).ToList();
        }
        // The sound itself, checked to be a sound file
        public static byte[] Get(string id)
        {
            var d = From<FsAudioDoc>(Http("GET", Docs + "/audio/" + Uri.EscapeDataString(id), null, null));
            byte[] b = d == null || d.fields == null || d.fields.data == null ? null : Convert.FromBase64String(d.fields.data.bytesValue);
            if (Kind(b) == null) throw new InvalidDataException(L.T("هذا الملف ليس صوتًا"));
            return b;
        }
        // The sound's picture: PNG or JPEG only, or null
        public static byte[] Pic(string id)
        {
            var d = From<FsAudioDoc>(Http("GET", Docs + "/pics/" + Uri.EscapeDataString(id), null, null));
            byte[] b = d == null || d.fields == null || d.fields.data == null ? null : Convert.FromBase64String(d.fields.data.bytesValue);
            return IsPic(b) ? b : null;
        }
        public const int MaxPic = 100000;
        public static bool IsPic(byte[] b)
        {
            return b != null && b.Length > 8 && b.Length <= MaxPic && ((b[0] == 0x89 && b[1] == (byte)'P' && b[2] == (byte)'N' && b[3] == (byte)'G') || (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF));
        }

        // ---------- sharing ----------
        // Sends a sound for review: its card first, then the sound under the same id
        // pic: the reaction's picture (PNG or JPEG), or null
        public static void Send(string name, byte[] data, byte[] pic = null)
        {
            string kind = Kind(data); if (kind == null) throw new InvalidDataException(L.T("هذا الملف ليس صوتًا"));
            if (data.Length > MaxBytes) throw new InvalidDataException(L.T("الملف كبير جدًا"));
            if (!IsPic(pic)) pic = null;
            var a = Token(); string id = Guid.NewGuid().ToString("N");
            var card = new FsSoundDoc { fields = new FsSoundFields { name = S(name), status = S("pending"), uid = S(a.Uid), size = new FsVal { integerValue = data.Length.ToString() }, ext = S(kind) } };
            if (pic != null) card.fields.pic = new FsVal { booleanValue = true };
            try { Http("POST", Docs + "/sounds?documentId=" + id, To(card), a.Token); }
            catch (WebException) { if (pic == null) throw; pic = null; card.fields.pic = null; Http("POST", Docs + "/sounds?documentId=" + id, To(card), a.Token); } // rules from before pictures: the sound still goes
            var sound = new FsAudioDoc { fields = new FsAudioFields { data = new FsVal { bytesValue = Convert.ToBase64String(data) }, uid = S(a.Uid) } };
            Http("POST", Docs + "/audio?documentId=" + id, To(sound), a.Token);
            if (pic != null) Http("POST", Docs + "/pics?documentId=" + id, To(new FsAudioDoc { fields = new FsAudioFields { data = new FsVal { bytesValue = Convert.ToBase64String(pic) }, uid = S(a.Uid) } }), a.Token);
        }
        static FsVal S(string s) { return new FsVal { stringValue = s }; }

        // ---------- the anonymous sign-in ----------
        class Pass { public string Token, Uid; }
        static Pass pass; static DateTime passEnd;
        // Kept on this PC only, and only readable by this Windows user
        static string TokenPath { get { return Path.Combine(Settings.Dir, "community.dat"); } }
        static Pass Token()
        {
            if (pass != null && DateTime.UtcNow < passEnd) return pass;
            string key = Uri.EscapeDataString(conf.apiKey), saved = null;
            try { if (File.Exists(TokenPath)) saved = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser)); } catch (Exception) { }
            FbAuth a = null;
            if (!string.IsNullOrEmpty(saved))
                try
                {
                    a = From<FbAuth>(Http("POST", "https://securetoken.googleapis.com/v1/token?key=" + key, Encoding.ASCII.GetBytes("grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(saved)), null, "application/x-www-form-urlencoded"));
                    a = new FbAuth { idToken = a.id_token, refreshToken = a.refresh_token, localId = a.user_id };
                }
                catch (WebException) { a = null; } // the old pass is gone: a new one
            if (a == null || a.idToken == null) a = From<FbAuth>(Http("POST", "https://identitytoolkit.googleapis.com/v1/accounts:signUp?key=" + key, Encoding.UTF8.GetBytes("{\"returnSecureToken\":true}"), null));
            try { Directory.CreateDirectory(Settings.Dir); File.WriteAllBytes(TokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(a.refreshToken), null, DataProtectionScope.CurrentUser)); } catch (Exception) { }
            pass = new Pass { Token = a.idToken, Uid = a.localId }; passEnd = DateTime.UtcNow.AddMinutes(50); // a token lasts an hour
            return pass;
        }

        // ---------- plumbing ----------
        static byte[] Http(string method, string url, byte[] body, string bearer, string type = "application/json")
        {
            var r = (HttpWebRequest)WebRequest.Create(url); r.Method = method; r.Timeout = 30000; r.ReadWriteTimeout = 120000; r.UserAgent = "JesseMode";
            if (bearer != null) r.Headers["Authorization"] = "Bearer " + bearer;
            if (body != null) { r.ContentType = type; r.ContentLength = body.Length; using (var s = r.GetRequestStream()) s.Write(body, 0, body.Length); }
            try { using (var rs = r.GetResponse()) using (var s = rs.GetResponseStream()) { var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); } }
            catch (WebException e)
            {
                var h = e.Response as HttpWebResponse; if (h == null) throw new WebException(L.T("لا يوجد اتصال بالإنترنت"), e);
                int code = (int)h.StatusCode;
                if (code == 403) throw new WebException(L.T("رفض الخادم الطلب"), e);
                if (code == 404) throw new WebException(L.T("هذا الصوت لم يعد موجودًا"), e);
                throw;
            }
        }
        static T From<T>(byte[] b) where T : class { return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(new MemoryStream(b)); }
        static byte[] To<T>(T o) { var m = new MemoryStream(); new DataContractJsonSerializer(typeof(T)).WriteObject(m, o); return m.ToArray(); }
    }
}
