using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DruckManager
{
    // Ein im Drucker geladenes Filament (Stand des letzten Abgleichs im Anycubic Slicer Next)
    public class GeladenesFilament
    {
        public int Nummer;          // Nummer im Slicer (1, 2, 3 …)
        public string Preset;       // Name des Filament-Profils
        public string Material;     // PLA, PLA+, PETG …
        public string Farbe;        // #RRGGBB
        public string Platz;        // "Platz 4", "ACE 1", "Gestell 2" oder leer
        public string FarbName { get { return Farben.Name(Farbe); } }
        public string Text { get { return Material + " " + FarbName; } }
    }

    // Drucker mit seinen geladenen Filamenten
    public class DruckerStand
    {
        public string Name;         // Anzeigename: Kobra X, Kobra 3 V2
        public string Maschine;     // Name des Drucker-Profils im Slicer
        public string System;       // zugehoeriges Anycubic-Systemprofil
        public string FlushMatrix, FlushVektor, Bett;
        public double BettX, BettY, BettZ;
        public List<GeladenesFilament> Filamente = new List<GeladenesFilament>();
    }

    public static class Farben
    {
        static readonly string[] namen = { "schwarz", "weiß", "grau", "silber", "rot", "blau", "dunkelblau", "hellblau", "grün", "dunkelgrün", "gelb", "orange", "lila", "rosa", "braun", "beige", "gold", "türkis" };
        static readonly int[] werte = { 0x202020, 0xFFFFFF, 0x8C8C8C, 0xC3C7CC, 0xD22630, 0x2563EB, 0x003594, 0x6CACE4, 0x22A34A, 0x1F5132, 0xF3E500, 0xFF7F32, 0x7E3FA8, 0xF472B6, 0x7A4420, 0xE7D7B5, 0xCFA436, 0x009CBD };
        public static Color Wert(string hex)
        {
            int v; string h = (hex ?? "").TrimStart('#'); if (h.Length > 6) h = h.Substring(0, 6);
            return int.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? Color.FromArgb(255, (v >> 16) & 255, (v >> 8) & 255, v & 255) : Color.Gray;
        }
        public static double Abstand(Color a, Color b) { int r = a.R - b.R, g = a.G - b.G, u = a.B - b.B; return Math.Sqrt(2 * r * r + 4 * g * g + 3 * u * u) / 3; }
        public static string Name(string hex)
        {
            var c = Wert(hex); int best = 0; double bd = double.MaxValue;
            for (int i = 0; i < namen.Length; i++) { double d = Abstand(c, Color.FromArgb(255, werte[i] >> 16, (werte[i] >> 8) & 255, werte[i] & 255)); if (d < bd) { bd = d; best = i; } }
            return namen[best];
        }
    }

    // Liest Profile und geladene Filamente aus den Dateien des Anycubic Slicer Next (nur lesend, ohne Anmeldedaten)
    public class SlicerDaten
    {
        public readonly string Ordner;
        public DateTime Stand;
        public string Version = "2.0.0.7";
        public List<DruckerStand> Drucker = new List<DruckerStand>();
        string nutzer = "default";
        readonly Dictionary<string, Dictionary<string, object>> puffer = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);

        public static string StandardOrdner { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AnycubicSlicerNext"); } }
        public static string KonfigDatei(string ordner) { return Path.Combine(ordner ?? StandardOrdner, "AnycubicSlicerNext.conf"); }

        public SlicerDaten(string ordner = null) { Ordner = ordner ?? StandardOrdner; }

        static JavaScriptSerializer Js() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }; }
        static string S(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) && o != null ? Convert.ToString(o, CultureInfo.InvariantCulture) : ""; }
        static Dictionary<string, object> D(Dictionary<string, object> d, string k) { object o; return d != null && d.TryGetValue(k, out o) ? o as Dictionary<string, object> : null; }

        static string LeseText(string pfad)
        {
            for (int i = 0; ; i++)
                try { using (var fs = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadToEnd(); }
                catch (IOException) { if (i >= 4) throw; System.Threading.Thread.Sleep(150); }
        }

        public static SlicerDaten Lese(string ordner = null)
        {
            var s = new SlicerDaten(ordner);
            string datei = KonfigDatei(s.Ordner);
            if (!File.Exists(datei)) throw new Exception("Die Einstellungen des Anycubic Slicer Next wurden nicht gefunden. Bitte den Slicer einmal starten.");
            string text = LeseText(datei);
            int ende = text.LastIndexOf('}');   // dahinter steht nur noch eine Pruefsumme
            if (ende < 0) throw new Exception("Die Einstellungen des Slicers sind nicht lesbar.");
            var conf = Js().Deserialize<Dictionary<string, object>>(text.Substring(0, ende + 1));
            s.Stand = File.GetLastWriteTime(datei);
            var app = D(conf, "app");
            if (S(app, "version").Length > 0) s.Version = S(app, "version");
            if (S(app, "preset_folder").Length > 0) s.nutzer = S(app, "preset_folder");
            string aktuell = S(D(conf, "presets"), "machine");

            object po; conf.TryGetValue("anycubic_presets", out po);
            var alle = new List<Dictionary<string, object>>();
            if (po is IEnumerable) foreach (object o in (IEnumerable)po) { var d = o as Dictionary<string, object>; if (d != null) alle.Add(d); }

            foreach (var fam in new[] { new[] { "Kobra X", @"^Anycubic Kobra X$" }, new[] { "Kobra 3 V2", @"^Anycubic Kobra 3( V2)?$" } })
            {
                Dictionary<string, object> best = null; int bw = -1; string sys = "";
                foreach (var d in alle)
                {
                    string m = S(d, "machine"); if (m.Length == 0) continue;
                    string wurzel; var ms = s.Loese("machine", m, out wurzel);
                    if (ms == null || !Regex.IsMatch(S(ms, "printer_model"), fam[1])) continue;
                    // echte Anycubic-Profile vor eigenen Kopien; Platzhalter-Filamente ("template") sind nie ein Abgleich mit dem Drucker
                    bool platzhalter = S(d, "filament").Contains(" template");
                    int w = (platzhalter ? 0 : 16) + (m == aktuell ? 8 : 0) + (S(ms, "from").ToLowerInvariant() == "system" && m == wurzel ? 2 : 0) + (wurzel.Contains("0.4 nozzle") ? 1 : 0);
                    if (w > bw) { bw = w; best = d; sys = wurzel; }
                }
                if (best == null) continue;
                var ds = new DruckerStand { Name = fam[0], Maschine = S(best, "machine"), System = sys, FlushMatrix = S(best, "flush_volumes_matrix"), FlushVektor = S(best, "flush_volumes_vector"), Bett = S(best, "curr_bed_type") };
                s.Bettgroesse(ds);
                string[] farben = S(best, "filament_colors").Split(',');
                for (int i = 0; ; i++)
                {
                    string p = S(best, i == 0 ? "filament" : "filament_" + i.ToString("00")); if (p.Length == 0) break;
                    ds.Filamente.Add(new GeladenesFilament { Nummer = i + 1, Preset = p, Material = s.MaterialVon(p), Farbe = i < farben.Length ? farben[i] : "#888888", Platz = "" });
                }
                Plaetze(ds, D(conf, "ams_filament_ids"));
                if (ds.Filamente.Count > 0) s.Drucker.Add(ds);
            }
            if (s.Drucker.Count == 0) throw new Exception("Im Slicer ist noch kein Kobra X oder Kobra 3 mit Filamenten gespeichert. Bitte dort einmal die Filamente abgleichen.");
            return s;
        }

        // Platznummern je Geraet: "1,4" = Platz 1 und 4; "1,2,3,1,2,3,4" = Gestell 1–3 und ACE 1–4.
        // Zugeordnet wird nur, wenn genau ein Geraet dieselbe Anzahl Filamente hat.
        static void Plaetze(DruckerStand ds, Dictionary<string, object> ids)
        {
            if (ids == null) return;
            var passend = ids.Values.Select(v => Convert.ToString(v).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray()).Where(a => a.Length == ds.Filamente.Count).ToList();
            if (passend.Count != 1) return;
            var nr = new List<int>(); foreach (string x in passend[0]) { int n; if (!int.TryParse(x, out n)) return; nr.Add(n); }
            var gruppe = new int[nr.Count]; int g = 0;
            for (int i = 1; i < nr.Count; i++) { if (nr[i] <= nr[i - 1]) g++; gruppe[i] = g; }
            for (int i = 0; i < nr.Count; i++) ds.Filamente[i].Platz = (g == 0 ? "Platz " : gruppe[i] == 0 ? "Gestell " : g == 1 ? "ACE " : "ACE " + gruppe[i] + "/") + nr[i];
        }

        string MaterialVon(string preset)
        {
            string wurzel; var f = Loese("filament", preset, out wurzel);
            string typ = f == null ? "" : Erster(f, "filament_type");
            string n = Regex.Replace(wurzel ?? preset, @"\s*@.*$", ""); n = Regex.Replace(n, "^(Anycubic|Generic|eSUN|Creality|Bambu) ", "", RegexOptions.IgnoreCase);
            // eigene Profile heissen oft nur "… - PLA+"
            if (n == "PLA" && Regex.IsMatch(preset, @"PLA\+")) n = "PLA+";
            return typ.Length > 0 && !n.ToUpperInvariant().Contains(typ.ToUpperInvariant().Split('-')[0]) ? typ : n;
        }

        void Bettgroesse(DruckerStand ds)
        {
            ds.BettX = ds.BettY = 250; ds.BettZ = 250;
            string w; var m = Loese("machine", ds.Maschine, out w); object o;
            if (m != null && m.TryGetValue("printable_area", out o) && o is IEnumerable && !(o is string))
            {
                double mx = 0, my = 0;
                foreach (object x in (IEnumerable)o) { var p = Convert.ToString(x).Split('x'); if (p.Length == 2) { mx = Math.Max(mx, Zahl(p[0])); my = Math.Max(my, Zahl(p[1])); } }
                if (mx > 50 && my > 50) { ds.BettX = mx; ds.BettY = my; }
            }
            double h = Zahl(S(m, "printable_height")); if (h > 50) ds.BettZ = h;
        }
        static double Zahl(string s) { double d; double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d); return d; }
        public static string Erster(Dictionary<string, object> d, string k)
        {
            object o; if (!d.TryGetValue(k, out o) || o == null) return "";
            if (o is string) return (string)o;
            if (o is IEnumerable) { foreach (object x in (IEnumerable)o) return Convert.ToString(x, CultureInfo.InvariantCulture); return ""; }
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        // ---------------- Profile mit Vererbung
        string Finde(string art, string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) if (name.IndexOf(c) >= 0) return null;
            string u = Path.Combine(Path.Combine(Path.Combine(Ordner, "user"), nutzer), art), d = name + ".json";
            foreach (string p in new[] { Path.Combine(Path.Combine(Path.Combine(Path.Combine(Ordner, "system"), "Anycubic"), art), d), Path.Combine(u, d), Path.Combine(Path.Combine(u, "base"), d) })
                if (File.Exists(p)) return p;
            return null;
        }
        Dictionary<string, object> Roh(string art, string name)
        {
            Dictionary<string, object> r; string k = art + "|" + name;
            if (puffer.TryGetValue(k, out r)) return r;
            string p = Finde(art, name);
            try { r = p == null ? null : Js().Deserialize<Dictionary<string, object>>(LeseText(p)); } catch (Exception) { r = null; }
            puffer[k] = r; return r;
        }
        public bool Gibt(string art, string name) { return Roh(art, name) != null; }

        // fertiges Profil; wurzel = oberstes auswaehlbares Systemprofil
        public Dictionary<string, object> Loese(string art, string name, out string wurzel)
        {
            var kette = new List<Dictionary<string, object>>(); wurzel = name; string n = name;
            for (int i = 0; i < 12 && !string.IsNullOrEmpty(n); i++)
            {
                var d = Roh(art, n); if (d == null) { if (i == 0) return null; break; }
                kette.Add(d);
                if (S(d, "from").ToLowerInvariant() == "system") { bool eigen = S(kette[0], "from").ToLowerInvariant() != "system"; if (eigen && !kette.Take(kette.Count - 1).Any(x => S(x, "from").ToLowerInvariant() == "system")) wurzel = n; }
                n = S(d, "inherits");
            }
            var r = new Dictionary<string, object>();
            for (int i = kette.Count - 1; i >= 0; i--) foreach (var kv in kette[i]) r[kv.Key] = kv.Value;
            return r;
        }

        static readonly HashSet<string> Verwaltung = new HashSet<string> { "type", "from", "name", "inherits", "instantiation", "setting_id", "filament_id", "description", "version", "is_custom_defined",
            "compatible_printers", "compatible_prints", "compatible_printers_condition", "compatible_prints_condition", "base_id", "user_id", "updated_time", "renamed_from", "include",
            "printer_settings_id", "print_settings_id", "filament_settings_id", "default_materials", "filament_notes" };

        // Vollstaendige Projekteinstellungen: Drucker + Prozess + alle geladenen Filamente
        public Dictionary<string, object> Projekt(DruckerStand ds, string prozess)
        {
            string mw, pw; var m = Loese("machine", ds.Maschine, out mw); var p = Loese("process", prozess, out pw);
            if (m == null) throw new Exception("Das Druckerprofil „" + ds.Maschine + "“ fehlt im Slicer.");
            if (p == null) throw new Exception("Das Druckprofil „" + prozess + "“ fehlt im Slicer.");
            var fs = new List<Dictionary<string, object>>(); var fw = new List<string>();
            foreach (var f in ds.Filamente)
            {
                string w; var x = Loese("filament", f.Preset, out w);
                if (x == null) throw new Exception("Das Filamentprofil „" + f.Preset + "“ fehlt im Slicer.");
                fs.Add(x); fw.Add(w == f.Preset ? "" : w);
            }
            var r = new Dictionary<string, object>();
            foreach (var kv in m) if (!Verwaltung.Contains(kv.Key)) r[kv.Key] = kv.Value;
            foreach (var kv in p) if (!Verwaltung.Contains(kv.Key)) r[kv.Key] = kv.Value;
            foreach (string k in fs.SelectMany(x => x.Keys).Distinct().ToList())
            {
                if (Verwaltung.Contains(k)) continue;
                // je Filament ein Wert; fehlt einer, gilt der des ersten Profils, das ihn kennt
                string ersatz = null; foreach (var x in fs) if (x.ContainsKey(k)) { ersatz = Erster(x, k); break; }
                r[k] = fs.Select(x => (object)(x.ContainsKey(k) ? Erster(x, k) : ersatz)).ToList();
            }
            int n = fs.Count;
            r["name"] = "project_settings"; r["from"] = "project"; r["version"] = Version;
            r["printer_settings_id"] = ds.Maschine; r["print_settings_id"] = prozess;
            r["filament_settings_id"] = ds.Filamente.Select(f => (object)f.Preset).ToList();
            r["filament_ids"] = fs.Select(x => (object)S(x, "filament_id")).ToList();
            r["filament_colour"] = ds.Filamente.Select(f => (object)f.Farbe).ToList();
            object cp; if (p.TryGetValue("compatible_printers", out cp)) r["print_compatible_printers"] = cp;
            // Reihenfolge: Prozess, Filamente, Drucker
            var erbe = new List<object> { prozess == pw ? "" : pw }; erbe.AddRange(fw); erbe.Add(ds.Maschine == mw ? "" : mw); r["inherits_group"] = erbe;
            var abw = new List<object> { "" };
            for (int i = 0; i < n; i++) abw.Add(fw[i].Length == 0 ? "" : Unterschied("filament", ds.Filamente[i].Preset, fw[i]));
            abw.Add(ds.Maschine == mw ? "" : Unterschied("machine", ds.Maschine, mw)); r["different_settings_to_system"] = abw;
            var fm = ds.FlushMatrix.Split('|').Where(x => x.Length > 0).Select(x => (object)Zahl(x).ToString("0.###", CultureInfo.InvariantCulture)).ToList();
            if (fm.Count == n * n) r["flush_volumes_matrix"] = fm;
            else r["flush_volumes_matrix"] = Enumerable.Range(0, n * n).Select(i => (object)(i / n == i % n ? "0" : "280")).ToList();
            r["flush_volumes_vector"] = Enumerable.Range(0, 2 * n).Select(i => (object)"140").ToList();
            string[] bett = { "", "Cool Plate", "Engineering Plate", "High Temp Plate", "Textured PEI Plate" }; int b;
            r["curr_bed_type"] = int.TryParse(ds.Bett, out b) && b > 0 && b < bett.Length ? bett[b] : "Textured PEI Plate";
            return r;
        }
        string Unterschied(string art, string name, string system)
        {
            string w; var a = Loese(art, name, out w); var b = Loese(art, system, out w); var l = new List<string>();
            foreach (var kv in a) if (!Verwaltung.Contains(kv.Key) && (!b.ContainsKey(kv.Key) || Js().Serialize(b[kv.Key]) != Js().Serialize(kv.Value))) l.Add(kv.Key);
            l.Sort(StringComparer.Ordinal); return string.Join(";", l);
        }
    }
}
