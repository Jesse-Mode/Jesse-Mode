using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace JesseMode
{
    // Everything the user made, in one file: settings, voices, reactions and their pictures. It is a plain zip.
    static class Backup
    {
        const string SettingsName = "settings.json"; const long Max = 200L * 1024 * 1024;

        public static void Make(string path, Settings s)
        {
            string tmp = path + ".tmp";
            try
            {
                using (var f = File.Create(tmp)) using (var z = new ZipArchive(f, ZipArchiveMode.Create))
                {
                    Put(z, SettingsName, s.Portable());
                    foreach (var file in s.Files().Distinct()) if (File.Exists(file)) Put(z, "files/" + Path.GetFileName(file), File.ReadAllBytes(file));
                }
                if (File.Exists(path)) File.Delete(path); File.Move(tmp, path);
            }
            finally { File.Delete(tmp); }
        }
        static void Put(ZipArchive z, string name, byte[] b) { using (var o = z.CreateEntry(name).Open()) o.Write(b, 0, b.Length); }
        static byte[] Get(ZipArchiveEntry e)
        {
            using (var i = e.Open())
            {
                var m = new MemoryStream(); var buf = new byte[81920]; int n;
                while ((n = i.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > Max) throw new InvalidDataException(); } // a trick file cannot fill the memory
                return m.ToArray();
            }
        }
        // Checks the whole file before anything is written. Only files these settings really use are unpacked.
        public static Settings Read(string path)
        {
            using (var f = File.OpenRead(path)) using (var z = new ZipArchive(f, ZipArchiveMode.Read))
            {
                var e = z.GetEntry(SettingsName); if (e == null) throw new InvalidDataException();
                var s = Settings.Parse(Get(e)); var ready = new List<KeyValuePair<string, byte[]>>();
                foreach (var to in s.Files().Distinct())
                {
                    var x = z.GetEntry("files/" + Path.GetFileName(to)); if (x == null || File.Exists(to)) continue;
                    ready.Add(new KeyValuePair<string, byte[]>(to, Get(x)));
                }
                foreach (var r in ready) { Directory.CreateDirectory(Path.GetDirectoryName(r.Key)); File.WriteAllBytes(r.Key + ".tmp", r.Value); File.Move(r.Key + ".tmp", r.Key); }
                return s;
            }
        }
    }
}
