using System;
using System.IO;
using System.Runtime.Serialization;
using System.Windows.Media.Imaging;

namespace JesseMode
{
    // Problem reports to the developer, and the announcement shown at start. Both go through the Pro server (Pro.Post).
    static class Support
    {
        [DataContract] class OkR { [DataMember] public bool ok; }
        [DataContract] public class Ad { [DataMember] public bool on; [DataMember] public string img, text, id; [DataMember] public bool? offer; /* false: the Pro window does not open at start */ }

        public static string ReportBody(string device, string text, string email, string version, string os)
        {
            return Pro.Body("device", device, "text", text, "email", email, "version", version, "os", os);
        }

        // Blocks: call from a worker thread. Throws ProException("limit") after 10 reports in a day, other exceptions when it could not send.
        public static void Report(string text, string email, string version)
        {
            Pro.Post<OkR>("/report", ReportBody(Pro.Device, text, email, version, Environment.OSVersion.VersionString));
        }

        // Blocks. What to show at start; null when the server can't be reached
        public static Ad Start()
        {
            try { var a = Pro.Post<Ad>("/announce", "{}"); return a; } catch (Exception) { return null; }
        }

        // A "data:image/...;base64," picture, or null when it is broken
        public static BitmapSource Image(string dataUrl)
        {
            try
            {
                if (string.IsNullOrEmpty(dataUrl) || !dataUrl.StartsWith("data:image/")) return null;
                int c = dataUrl.IndexOf(";base64,"); if (c < 0) return null;
                var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = new MemoryStream(Convert.FromBase64String(dataUrl.Substring(c + 8))); b.EndInit(); b.Freeze();
                return b;
            }
            catch (Exception) { return null; }
        }
    }
}
