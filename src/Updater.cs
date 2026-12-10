using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Web.Script.Serialization;

namespace DruckManager
{
    // Updates ueber GitHub-Releases (wie bei den anderen Programmen):
    // neue Versionsnummer in VERSION -> GitHub Actions baut die .exe und legt das Release vX.Y.Z an.
    public static class Updater
    {
        public const string Repo = "benjaminstockey-a11y/3d-druck-manager";
        public const string Datei = "3D-Druck-Manager.exe";

        public class Info { public string Version, Hinweise, Url; public bool Test; public long Groesse; }

        static int[] Teile(string v)
        {
            v = (v ?? "").Trim().TrimStart('v', 'V');
            int i = v.IndexOfAny(new[] { '-', '+', ' ' });
            if (i >= 0) v = v.Substring(0, i);
            var r = new int[3];
            var p = v.Split('.');
            for (int k = 0; k < 3 && k < p.Length; k++) int.TryParse(p[k], out r[k]);
            return r;
        }
        public static bool Neuer(string a, string b)
        {
            int[] x = Teile(a), y = Teile(b);
            for (int i = 0; i < 3; i++) if (x[i] != y[i]) return x[i] > y[i];
            // gleiche Nummer: Vollversion ist neuer als Testversion gleicher Nummer
            bool aTest = (a ?? "").Contains("-"), bTest = (b ?? "").Contains("-");
            return !aTest && bTest;
        }

        static string Hole(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "3D-Druck-Manager/" + AppVersion.Wert;
            req.Accept = "application/vnd.github+json";
            req.Timeout = 25000;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream())) return r.ReadToEnd();
        }

        // null = kein Update
        public static Info Pruefen(bool testversionen)
        {
            string json = Hole("https://api.github.com/repos/" + Repo + "/releases?per_page=15");
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var liste = js.Deserialize<List<Dictionary<string, object>>>(json);
            Info best = null;
            foreach (var r in liste)
            {
                if (r.ContainsKey("draft") && r["draft"] is bool && (bool)r["draft"]) continue;
                bool pre = r.ContainsKey("prerelease") && r["prerelease"] is bool && (bool)r["prerelease"];
                if (pre && !testversionen) continue;
                string tag = r.ContainsKey("tag_name") ? Convert.ToString(r["tag_name"]) : "";
                string url = null; long groesse = 0;
                object assets;
                if (r.TryGetValue("assets", out assets) && assets is IEnumerable)
                    foreach (object o in (IEnumerable)assets)
                    {
                        var a = o as Dictionary<string, object>;
                        if (a == null) continue;
                        if (string.Equals(Convert.ToString(a["name"]), Datei, StringComparison.OrdinalIgnoreCase))
                        { url = Convert.ToString(a["browser_download_url"]); groesse = a.ContainsKey("size") ? Convert.ToInt64(a["size"]) : 0; }
                    }
                if (url == null) continue;
                string v = tag.TrimStart('v', 'V');
                if (best == null || Neuer(v, best.Version))
                    best = new Info { Version = v, Url = url, Test = pre, Groesse = groesse, Hinweise = r.ContainsKey("body") ? Convert.ToString(r["body"]) : "" };
            }
            if (best != null && Neuer(best.Version, AppVersion.Wert)) return best;
            return null;
        }

        // laedt die neue .exe und startet sie; die installiert sich selbst (beendet diese Version)
        public static void Installieren(Info info)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "3D-Druck-Manager-Update");
            Directory.CreateDirectory(tmp);
            string ziel = Path.Combine(tmp, Datei);
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "3D-Druck-Manager/" + AppVersion.Wert);
                wc.DownloadFile(info.Url, ziel);
            }
            if (info.Groesse > 0 && new FileInfo(ziel).Length != info.Groesse) throw new Exception("Download unvollständig – bitte später erneut versuchen.");
            Process.Start(new ProcessStartInfo(ziel, "--still") { UseShellExecute = true, WorkingDirectory = tmp });
        }
    }
}
