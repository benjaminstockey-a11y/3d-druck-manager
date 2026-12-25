using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DruckManager
{
    public class Eintrag
    {
        public string Datei { get; set; }        // Pfad relativ zur Bibliothek
        public string Projekt { get; set; }
        public string Herkunft { get; set; }     // urspruenglicher Ordner
        public double Gramm { get; set; }
        public double Sekunden { get; set; }
        public int Quelle { get; set; }          // 0 = keine Angabe, 1 = aus der Datei (Slicer des Erstellers), 2 = Schaetzung, 3 = selbst geslict
        public double Ueberhang { get; set; }    // Anteil ueberhaengender Flaeche, -1 = unbekannt
        public double GX { get; set; }
        public double GY { get; set; }
        public double GZ { get; set; }
        public DateTime Hinzu { get; set; }
        public bool Analysiert { get; set; }
        public long Laenge { get; set; }
        public string Virtuell { get; set; }     // Hintergrund-Slicer: leer = noch nicht, sonst Profilname oder "Fehler: …"
        public bool Favorit { get; set; }
        public int ProPlatte { get; set; }        // wie viele gleiche Teile liegen auf der Druckplatte (0/1 = eins)
        [ScriptIgnore] public int Platte { get { return Math.Max(1, ProPlatte); } }
        public Bewaehrt Gut { get; set; }         // Einstellungen, mit denen der Druck gut geworden ist
        public Fehlschlag Schlecht { get; set; }  // letzter Fehldruck
        public string Schlagworte { get; set; }  // durch Leerzeichen/Komma getrennt

        [ScriptIgnore] public string Name { get { return Path.GetFileName(Datei); } }
        [ScriptIgnore] public string Endung { get { return Path.GetExtension(Datei).TrimStart('.').ToUpperInvariant(); } }
    }

    public class Einstellungen
    {
        public string Bibliothek { get; set; }
        public string Ueberwacht { get; set; }
        public List<string> WeitereOrdner { get; set; }   // ebenfalls ueberwacht (mit Unterordnern), null = Standard
        public string SlicerExe { get; set; }
        public string Vorlage3mf { get; set; }
        public double Filament { get; set; }
        public double Strom { get; set; }
        public double Watt { get; set; }
        public double Fehldruck { get; set; }
        public double Verschleiss { get; set; }
        public double ArbeitMin { get; set; }
        public double Stundenlohn { get; set; }
        public double Aufschlag { get; set; }
        public double Mindestpreis { get; set; }
        public string Mengenrabatt { get; set; }          // "5:10;10:15" = ab 5 Stk 10 %, ab 10 Stk 15 %; null = Standard
        public const string StaffelStandard = "5:10; 10:15; 25:20; 50:25";
        public double StaffelRabatt(int menge)
        {
            double r = 0;
            foreach (var teil in (Mengenrabatt ?? StaffelStandard).Split(';'))
            {
                var kv = teil.Split(':'); int ab; double pz;
                if (kv.Length == 2 && int.TryParse(kv[0].Trim(), out ab) && double.TryParse(kv[1].Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out pz)
                    && menge >= ab && pz > r) r = Math.Min(90, pz);
            }
            return r;
        }
        public double Runden { get; set; }
        public bool Ueberwachen { get; set; }
        public bool Testversionen { get; set; }
        public bool VirtuellAus { get; set; }
        public bool Eigene171 { get; set; }
        public bool Grob1193 { get; set; }
        public string FehlerSlicerVersion { get; set; }
        public bool Platten1195 { get; set; }
        public string FotoOrdner { get; set; }        // Filament-Fotos vom Handy
        public string GoogleVisionKey { get; set; }   // leer = Windows-Texterkennung
        public string ServerUrl { get; set; }         // eigener Google-Server (Apps-Script-Web-App) fuer Etikett-Fotos
        public string ServerKey { get; set; }      // true = Preise nicht automatisch im Hintergrund slicen
        public bool Bereinigt131 { get; set; }
        public string SicherungOrdner { get; set; }   // leer = Dokumente\3D-Druck-Manager Sicherung
        public bool SicherungAus { get; set; }
        public DateTime LetzteSicherung { get; set; }
        public string AngebotAbsender { get; set; }
        public string AngebotFuss { get; set; }
        public bool AngebotKleinunternehmer { get; set; }
        public int AngebotNummer { get; set; }
        public double AngebotVersandPreis { get; set; }  // zuletzt genutzter Preis fuer Verpackung & Versand
        public double AngebotLieferPreis { get; set; }   // zuletzt genutzter Preis fuer eigene Auslieferung
        public bool AngebotMwSt { get; set; }
        public double AngebotMwStSatz { get; set; }
        public string AngebotZahlDaten { get; set; }
        public int RechnungNummer { get; set; }
        public string RechnungAbsender { get; set; }
        public string RechnungFuss { get; set; }
        public string Steuernummer { get; set; }
        public string AnfragenGesehen { get; set; }
        public bool AngebotTechnik { get; set; }      // Filament/Druckzeit im Angebot zeigen
        public string BestandToken { get; set; }      // geheimer Lese-Schluessel fuer die Handy-Bestandsseite
        public bool Bereinigt150 { get; set; }

        public double DruckStdTag { get; set; }       // Liefertermin: Druckstunden je Tag und Drucker
        public double TerminPuffer { get; set; }      // Liefertermin: Reserve in Tagen
        public Einstellungen() { DruckStdTag = 10; TerminPuffer = 1; }

        public static Einstellungen Standard()
        {
            var e = new Einstellungen();
            e.Bibliothek = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "3D-Druck Sammlung");
            e.Ueberwacht = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            e.SlicerExe = "";
            e.Vorlage3mf = "";
            e.Filament = 20; e.Strom = 0.35; e.Watt = 150; e.Fehldruck = 10; e.Verschleiss = 0.30;
            e.ArbeitMin = 10; e.Stundenlohn = 15; e.Aufschlag = 50; e.Mindestpreis = 3; e.Runden = 0.5;
            e.Ueberwachen = true;
            e.WeitereOrdner = StandardWeitere();
            return e;
        }
        // Orte, an denen man sonst 3D-Dateien speichert: Desktop, Dokumente, 3D-Objekte, Bilder
        public static List<string> StandardWeitere()
        {
            var l = new List<string> {
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "3D Objects"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
            return l.Where(x => !string.IsNullOrEmpty(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public class Preis
    {
        public double Filament, Strom, Verschleiss, Arbeit, Selbstkosten, Material, Verkauf, Gewinn;
        public static Preis Rechne(double g, double s, Einstellungen p) { return Rechne(g, s, p, 1); }
        // Preis je Stueck einer Datei: Filament, Zeit und Arbeitszeit der Platte werden auf die Teile darauf verteilt
        public static Preis Fuer(Eintrag e, Einstellungen p) { int n = e.Platte; return Rechne(e.Gramm / n, e.Sekunden / n, p, n); }
        // Preis je Stueck bei einer bestimmten Menge: Arbeitszeit je Druck auf die Stueckzahl verteilt, dazu Mengenrabatt aus den Einstellungen
        public static Preis FuerMenge(Eintrag e, int menge, Einstellungen p)
        {
            menge = Math.Max(1, menge);
            var x = Fuer(e, p);
            int drucke = Drucke(e, menge);
            // Arbeitszeit: je Druck einmal, verteilt auf alle Stueck (bei vollen Platten wie Fuer, bei halbvoller Platte etwas mehr)
            double arbeit = drucke * p.ArbeitMin / 60.0 * p.Stundenlohn / menge;
            x.Selbstkosten += arbeit - x.Arbeit; x.Arbeit = arbeit;
            double rab = menge > 1 ? p.StaffelRabatt(menge) : 0;
            double roh = x.Selbstkosten * (1 + p.Aufschlag / 100.0) * (1 - rab / 100.0);
            double min = p.Mindestpreis * (1 - rab / 100.0);
            x.Verkauf = p.Runden > 0 ? Math.Ceiling(roh / p.Runden - 1e-9) * p.Runden : roh;
            if (x.Verkauf < min) x.Verkauf = p.Runden > 0 ? Math.Ceiling(min / p.Runden - 1e-9) * p.Runden : min;
            if (x.Verkauf < x.Selbstkosten) x.Verkauf = p.Runden > 0 ? Math.Ceiling(x.Selbstkosten / p.Runden - 1e-9) * p.Runden : x.Selbstkosten;
            x.Gewinn = x.Verkauf - x.Selbstkosten; x.Rabatt = rab;
            return x;
        }
        public double Rabatt;   // Mengenrabatt in %, nur bei FuerMenge

        // wie viele Drucke braucht man fuer so viele Stueck
        public static int Drucke(Eintrag e, int stueck) { int n = e.Platte; return Math.Max(1, (stueck + n - 1) / n); }
        // stueckProDruck = Teile auf einer Platte: die Arbeitszeit des Drucks verteilt sich auf sie
        public static Preis Rechne(double g, double s, Einstellungen p, double stueckProDruck)
        {
            var x = new Preis();
            double h = s / 3600.0;
            if (stueckProDruck < 1) stueckProDruck = 1;
            x.Filament = g / 1000.0 * p.Filament * (1 + p.Fehldruck / 100.0);
            x.Strom = h * p.Watt / 1000.0 * p.Strom;
            x.Verschleiss = h * p.Verschleiss;
            x.Arbeit = p.ArbeitMin / 60.0 * p.Stundenlohn / stueckProDruck;
            x.Selbstkosten = x.Filament + x.Strom + x.Verschleiss + x.Arbeit;
            x.Material = x.Filament + x.Strom;
            double roh = x.Selbstkosten * (1 + p.Aufschlag / 100.0);
            x.Verkauf = p.Runden > 0 ? Math.Ceiling(roh / p.Runden - 1e-9) * p.Runden : roh;
            if (x.Verkauf < p.Mindestpreis) x.Verkauf = p.Mindestpreis;
            x.Gewinn = x.Verkauf - x.Selbstkosten;
            return x;
        }
    }

    public static class Fmt
    {
        static readonly CultureInfo DE = new CultureInfo("de-DE");
        public static string Eur(double v) { return v.ToString("0.00", DE) + " €"; }
        public static string Gramm(double g) { return g.ToString(g < 10 ? "0.0" : "0", DE) + " g"; }
        public static string Zeit(double s)
        {
            if (s <= 0) return "–";
            int h = (int)(s / 3600); int m = (int)Math.Round((s % 3600) / 60.0);
            if (m == 60) { h++; m = 0; }
            return (h > 0 ? h + " h " : "") + m + " min";
        }
    }

    // ------------------------------------------------------------------ Analyse einer Datei
    public static class Analyse
    {
        static readonly string[] Exts3D = { ".stl", ".3mf", ".obj", ".gcode", ".gco", ".step", ".stp", ".scad" };
        public static bool Ist3D(string pfad)
        {
            string e = Path.GetExtension(pfad).ToLowerInvariant();
            if (e == ".obj") return Prev3D.IsTextObj(pfad);
            return Array.IndexOf(Exts3D, e) >= 0;
        }
        public static bool IstEndung3D(string name)
        {
            return Array.IndexOf(Exts3D, Path.GetExtension(name).ToLowerInvariant()) >= 0;
        }

        public static void Fuelle(Eintrag e, string voll)
        {
            e.Quelle = 0; e.Gramm = 0; e.Sekunden = 0; e.Ueberhang = -1; e.GX = e.GY = e.GZ = 0;
            try { e.Laenge = new FileInfo(voll).Length; } catch (Exception) { }
            string res = Kosten.Analyse(voll);
            if (!string.IsNullOrEmpty(res))
            {
                string[] p = res.Split('|');
                e.Gramm = Zahl(p[0]); e.Sekunden = Zahl(p[1]); e.Quelle = p[2] == "Slicer" ? 1 : 2;
            }
            // Netz fuer Groesse und Ueberhang
            try
            {
                List<float> t = LadeNetz(voll);
                if (t != null && t.Count >= 9) NetzInfo(t, e);
            }
            catch (Exception) { }
            e.Analysiert = true;
        }

        static double Zahl(string s) { double d; double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d); return d; }

        public static List<float> LadeNetz(string voll)
        {
            string ext = Path.GetExtension(voll).ToLowerInvariant();
            if (ext == ".stl") return Prev3D.LoadStl(voll);
            if (ext == ".obj") return Prev3D.LoadObj(voll);
            if (ext == ".3mf") using (var z = ZipFile.OpenRead(voll)) return Kosten.Mesh3mfT(z);
            return null;
        }

        // Groesse und Anteil der Flaechen, die nach unten zeigen (> 45 Grad) und nicht auf dem Bett liegen
        public static void NetzInfo(List<float> t, Eintrag e)
        {
            float mnx = float.MaxValue, mny = float.MaxValue, mnz = float.MaxValue, mxx = float.MinValue, mxy = float.MinValue, mxz = float.MinValue;
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                if (t[i] < mnx) mnx = t[i]; if (t[i] > mxx) mxx = t[i];
                if (t[i + 1] < mny) mny = t[i + 1]; if (t[i + 1] > mxy) mxy = t[i + 1];
                if (t[i + 2] < mnz) mnz = t[i + 2]; if (t[i + 2] > mxz) mxz = t[i + 2];
            }
            e.GX = mxx - mnx; e.GY = mxy - mny; e.GZ = mxz - mnz;
            double vol = 0, area = 0, over = 0;
            var nzs = new double[t.Count / 9]; var areas = new double[t.Count / 9]; var cz = new double[t.Count / 9];
            for (int i = 0, k = 0; i + 8 < t.Count; i += 9, k++)
            {
                double ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], cx = t[i + 6], cy = t[i + 7], czz = t[i + 8];
                vol += ax * (by * czz - bz * cy) - ay * (bx * czz - bz * cx) + az * (bx * cy - by * cx);
                double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = czz - az;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                areas[k] = l / 2; area += l / 2;
                nzs[k] = l > 0 ? nz / l : 0;
                cz[k] = (az + bz + czz) / 3.0;
            }
            double sign = vol < 0 ? -1 : 1; // falls Dreiecke falsch herum
            for (int k = 0; k < nzs.Length; k++)
                if (nzs[k] * sign < -0.707 && cz[k] > mnz + 0.6) over += areas[k];
            e.Ueberhang = area > 0 ? over / area : -1;
        }
    }

    // ------------------------------------------------------------------ Profile fuer den Slicer
    public class Profil
    {
        public string Name, Beschreibung;
        public Dictionary<string, string> Werte = new Dictionary<string, string>();
        public Profil(string n, string b, params string[] kv)
        {
            Name = n; Beschreibung = b;
            for (int i = 0; i + 1 < kv.Length; i += 2) Werte[kv[i]] = kv[i + 1];
        }
        public static readonly Profil[] Alle = new Profil[] {
            new Profil("Standard", "0,20 mm, 2 Wände, 15 % Füllung – für die meisten Teile",
                "layer_height","0.2","wall_loops","2","sparse_infill_density","15%","sparse_infill_pattern","grid","top_shell_layers","5","bottom_shell_layers","3"),
            new Profil("Fein (Figuren, Deko)", "0,12 mm, 3 Wände, 10 % Füllung – schöne Oberfläche, dauert länger",
                "layer_height","0.12","wall_loops","3","sparse_infill_density","10%","sparse_infill_pattern","gyroid","top_shell_layers","7","bottom_shell_layers","4"),
            new Profil("Stabil (Funktionsteile)", "0,20 mm, 4 Wände, 30 % Gyroid – für Halter, Clips, Gewinde, Ersatzteile",
                "layer_height","0.2","wall_loops","4","sparse_infill_density","30%","sparse_infill_pattern","gyroid","top_shell_layers","6","bottom_shell_layers","4"),
            new Profil("Schnell (Entwurf)", "0,28 mm, 2 Wände, 10 % Füllung – zum Ausprobieren",
                "layer_height","0.28","wall_loops","2","sparse_infill_density","10%","sparse_infill_pattern","grid","top_shell_layers","4","bottom_shell_layers","3")
        };

        static readonly string[] Stabil = { "halter", "halterung", "adapter", "clip", "klemme", "schraube", "mutter", "gewinde", "bracket", "mount", "holder",
            "hook", "haken", "zahnrad", "gear", "hinge", "scharnier", "deckel", "gehäuse", "gehaeuse", "case", "werkzeug", "tool", "ersatz", "wandhalter",
            "spacer", "abstand", "fuß", "fuss", "feet", "lid", "knob", "griff", "handle", "planet", "welle", "lager", "bearing", "kabel", "cable", "vesa" };
        static readonly string[] Fein = { "figur", "figure", "deko", "statue", "bust", "büste", "miniatur", "mini", "christmas", "xmas", "weihnacht", "ornament",
            "engel", "angel", "schneemann", "snowman", "tier", "animal", "dragon", "drache", "skull", "schädel", "sculpt", "vase", "bunny", "hase",
            "alpaka", "alpaca", "lion", "löwe", "turtle", "ghost", "halloween", "santa", "grinch", "rudolf", "baum", "tree", "fairy", "wichtel" };

        // Vorschlag: Profil-Index und ob Stuetzen sinnvoll sind
        public static int Vorschlag(Eintrag e, out bool stuetzen, out string grund)
        {
            string n = (Path.GetFileNameWithoutExtension(e.Datei) + " " + (e.Projekt ?? "")).ToLowerInvariant();
            stuetzen = e.Ueberhang > 0.03;
            int idx = 0; grund = "";
            foreach (string w in Stabil) if (n.Contains(w)) { idx = 2; grund = "Name deutet auf ein Funktionsteil hin („" + w + "“)"; break; }
            if (idx == 0) foreach (string w in Fein) if (n.Contains(w)) { idx = 1; grund = "Name deutet auf Figur/Deko hin („" + w + "“)"; break; }
            if (idx == 0) grund = "keine Besonderheit erkannt";
            double big = Math.Max(e.GX, Math.Max(e.GY, e.GZ));
            if (idx == 1 && big > 180) { idx = 0; grund += ", aber sehr groß – Standard statt Fein"; }
            if (e.Ueberhang >= 0) grund += stuetzen ? string.Format("; ca. {0:0} % der Fläche hängt über → Stützen", e.Ueberhang * 100) : "; kaum Überhänge → ohne Stützen";
            return idx;
        }
    }

    // ------------------------------------------------------------------ Bibliothek
    public partial class Bibliothek
    {
        public static string DatenOrdner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3D-Druck-Manager");
        static string IndexDatei { get { return Path.Combine(DatenOrdner, "index.json"); } }
        static string EinstDatei { get { return Path.Combine(DatenOrdner, "einstellungen.json"); } }

        public Einstellungen Einst;
        public List<Eintrag> Eintraege = new List<Eintrag>();
        public readonly object Sperre = new object();
        public event Action Geaendert;                 // Liste hat sich geaendert
        public event Action<Eintrag, string> Neu;     // neue Datei aus Downloads (Eintrag, Hinweis)
        public event Action<string> Status;

        public string Pfad(Eintrag e) { return Path.Combine(Einst.Bibliothek, e.Datei); }
        public string Bild(Eintrag e) { return Pfad(e) + ".png"; }

        // ---------------- Laden / Speichern
        static JavaScriptSerializer Js() { var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; return j; }

        public void Laden()
        {
            Directory.CreateDirectory(DatenOrdner);
            try { Einst = File.Exists(EinstDatei) ? Js().Deserialize<Einstellungen>(File.ReadAllText(EinstDatei, Encoding.UTF8)) : null; } catch (Exception) { Einst = null; }
            if (Einst == null) Einst = Einstellungen.Standard();
            try { if (File.Exists(IndexDatei)) Eintraege = Js().Deserialize<List<Eintrag>>(File.ReadAllText(IndexDatei, Encoding.UTF8)) ?? new List<Eintrag>(); } catch (Exception) { Eintraege = new List<Eintrag>(); }
        }
        public void SpeichereEinst() { Directory.CreateDirectory(DatenOrdner); File.WriteAllText(EinstDatei, Js().Serialize(Einst), Encoding.UTF8); }
        public void Speichern()
        {
            string json;
            lock (Sperre) json = Js().Serialize(Eintraege);
            Directory.CreateDirectory(DatenOrdner);
            string tmp = IndexDatei + ".tmp";
            File.WriteAllText(tmp, json, Encoding.UTF8);
            if (File.Exists(IndexDatei)) File.Replace(tmp, IndexDatei, null); else File.Move(tmp, IndexDatei);
        }

        // ---------------- Bibliothek einlesen (beim Start)
        static bool Ausgeschlossen(string rel)
        {
            string r = rel.Replace('/', '\\');
            return r.StartsWith("_Doppelte", StringComparison.OrdinalIgnoreCase) || r.StartsWith("_Archiv", StringComparison.OrdinalIgnoreCase)
                || r.StartsWith("_Slicer", StringComparison.OrdinalIgnoreCase);
        }

        public void Abgleichen()
        {
            if (!Directory.Exists(Einst.Bibliothek)) Directory.CreateDirectory(Einst.Bibliothek);
            string root = Einst.Bibliothek.TrimEnd('\\') + "\\";
            var gefunden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in Directory.EnumerateFiles(Einst.Bibliothek, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(root.Length);
                if (Ausgeschlossen(rel) || !Analyse.IstEndung3D(f)) continue;
                if (Path.GetExtension(f).ToLowerInvariant() == ".obj" && !Prev3D.IsTextObj(f)) continue;
                gefunden.Add(rel);
            }
            var herkunft = LeseHerkunft(root);
            lock (Sperre)
            {
                Eintraege.RemoveAll(e => !gefunden.Contains(e.Datei));
                var bekannt = new HashSet<string>(Eintraege.Select(e => e.Datei), StringComparer.OrdinalIgnoreCase);
                var neue = new List<Eintrag>();
                foreach (string rel in gefunden)
                {
                    if (bekannt.Contains(rel)) continue;
                    var e = new Eintrag();
                    e.Datei = rel;
                    string h; e.Herkunft = herkunft.TryGetValue(Path.GetFileName(rel), out h) ? h : Path.GetDirectoryName(rel);
                    try { e.Hinzu = File.GetCreationTime(Path.Combine(root, rel)); } catch (Exception) { e.Hinzu = DateTime.Now; }
                    neue.Add(e);
                }
                if (neue.Count > 0) { Gruppiere(neue); Eintraege.AddRange(neue); }
            }
        }

        // Ursprung jeder Datei aus den Protokollen der Sammlung (Verschiebeprotokoll + Flach-Protokoll)
        Dictionary<string, string> LeseHerkunft(string root)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var umbenannt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // alter relativer Pfad -> neuer Name
            try
            {
                string fp = Path.Combine(root, "Flach-Protokoll.csv");
                if (File.Exists(fp)) foreach (string l in File.ReadAllLines(fp, Encoding.UTF8))
                    {
                        var p = CsvTeile(l); if (p.Count >= 2) umbenannt[p[0]] = p[1];
                    }
                string vp = Path.Combine(root, "Verschiebeprotokoll.csv");
                if (File.Exists(vp)) foreach (string l in File.ReadAllLines(vp, Encoding.UTF8))
                    {
                        var p = CsvTeile(l); if (p.Count < 3 || p[2] != "verschoben") continue;
                        string orig = p[0], neu = p[1];
                        if (!neu.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                        string rel = neu.Substring(root.Length);
                        string name; if (!umbenannt.TryGetValue(rel, out name)) name = Path.GetFileName(rel);
                        d[name] = Path.GetDirectoryName(orig);
                    }
            }
            catch (Exception) { }
            return d;
        }
        static List<string> CsvTeile(string l)
        {
            var r = new List<string>(); var sb = new StringBuilder(); bool q = false;
            foreach (char c in l)
            {
                if (c == '"') { q = !q; continue; }
                if (c == ';' && !q) { r.Add(sb.ToString()); sb.Clear(); continue; }
                sb.Append(c);
            }
            r.Add(sb.ToString());
            return r;
        }

        // ---------------- Projekte bilden
        static readonly string[] Allgemein = { "downloads", "desktop", "pictures", "bilder", "documents", "dokumente", "3d druck dateien", "3d-druck",
            "ablage", "outputs", "neuer ordner", "gcodes", "data", "3d objects", "work", "files", "3d-druck sammlung", "print 3d", "test", "privat", "vom desktop",
            "aus downloads", "aus dokumente", "aus bilder", "aus 3d objects", "camera roll", "saved pictures" };

        public static string Sauber(string s)
        {
            s = Regex.Replace(s, @"\.(stl|3mf|obj|gcode|step|stp|zip)$", "", RegexOptions.IgnoreCase);
            s = s.Replace('+', ' ').Replace('_', ' ');
            s = Regex.Replace(s, @"\s*\(\d+\)\s*$", "");
            s = Regex.Replace(s, @"\s+(stls?|files|print|model)$", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s{2,}", " ").Trim();
            return s.Length == 0 ? "Ohne Namen" : s;
        }
        static string ErstesWort(string datei)
        {
            string b = Path.GetFileNameWithoutExtension(datei).ToLowerInvariant();
            var m = Regex.Match(b, @"^[a-zäöüß]{4,}");
            return m.Success ? m.Value : null;
        }
        static bool IstAllgemein(string ordner)
        {
            if (string.IsNullOrEmpty(ordner)) return true;
            string n = Path.GetFileName(ordner.TrimEnd('\\')).ToLowerInvariant();
            if (Allgemein.Contains(n)) return true;
            if (Regex.IsMatch(n, @"^\d{4}-\d{2}-\d{2}$") || n == "er" || n == "be" || n == "1" || n == "2") return true;
            return false;
        }
        static string OrdnerName(string ordner)
        {
            // bei Codex-Ausgaben und aehnlichem den naechsten sinnvollen Ordner nach oben suchen
            string o = ordner;
            for (int i = 0; i < 4 && !string.IsNullOrEmpty(o); i++)
            {
                if (!IstAllgemein(o)) return Sauber(Path.GetFileName(o.TrimEnd('\\')));
                o = Path.GetDirectoryName(o);
            }
            return null;
        }

        void Gruppiere(List<Eintrag> neue)
        {
            // 1) eigener (nicht allgemeiner) Herkunftsordner = Projekt
            var rest = new List<Eintrag>();
            foreach (var e in neue)
            {
                string o = IstAllgemein(e.Herkunft) ? null : OrdnerName(e.Herkunft);
                if (o != null) e.Projekt = o; else rest.Add(e);
            }
            // 2) gleiches erstes Wort im selben Ordner (mind. 2 Dateien)
            foreach (var g in rest.GroupBy(e => (e.Herkunft ?? "") + "|" + (ErstesWort(e.Datei) ?? Guid.NewGuid().ToString())))
            {
                var l = g.ToList();
                if (l.Count >= 2 && ErstesWort(l[0].Datei) != null)
                {
                    string w = ErstesWort(l[0].Datei);
                    string name = Sauber(Path.GetFileNameWithoutExtension(l[0].Datei));
                    // gemeinsamen Namensanfang verwenden
                    string pre = GemeinsamerAnfang(l.Select(x => Sauber(Path.GetFileNameWithoutExtension(x.Datei))).ToList());
                    string pn = pre.Length >= 4 ? pre : (char.ToUpper(w[0]) + w.Substring(1));
                    foreach (var e in l) e.Projekt = pn;
                }
                else foreach (var e in l) e.Projekt = Sauber(Path.GetFileName(e.Datei));
            }
        }
        static string GemeinsamerAnfang(List<string> l)
        {
            if (l.Count == 0) return "";
            string p = l[0];
            foreach (string s in l) { int i = 0; while (i < p.Length && i < s.Length && char.ToLowerInvariant(p[i]) == char.ToLowerInvariant(s[i])) i++; p = p.Substring(0, i); }
            return p.Trim(' ', '-', '_', '.', ',').Trim();
        }

        public List<string> Projekte()
        {
            lock (Sperre) return Eintraege.Select(e => e.Projekt ?? "").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        // ---------------- Hintergrundarbeit: Vorschau + Analyse
        Thread arbeiter;
        readonly Queue<string> eingang = new Queue<string>();     // neue Dateien aus Downloads
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        volatile bool laeuft = true;

        public void Starten()
        {
            if (!Einst.Bereinigt131)
            {
                // einmalig (Fehler bis 1.3.0): Werte aus eigenem Slicen bei Dateien mit mehreren Teilen wurden faelschlich geteilt.
                // Alle "Slicer"-Werte, die nicht in der Datei selbst stehen, werden neu geschaetzt, bis neu geslict wird.
                List<Eintrag> pruefen;
                lock (Sperre) pruefen = Eintraege.Where(e => e.Quelle == 1 && (e.Endung == "3MF" || e.Endung == "STL" || e.Endung == "OBJ")).ToList();
                int n = 0;
                foreach (var e in pruefen)
                {
                    string r = "";
                    try { r = Kosten.Analyse(Pfad(e)); } catch (Exception) { }
                    if (!r.EndsWith("|Slicer")) { lock (Sperre) e.Analysiert = false; n++; }
                }
                Einst.Bereinigt131 = true;
                try { SpeichereEinst(); } catch (Exception) { }
                if (n > 0) Melde(n + " Datei(en) mit falsch geteilten Slicer-Werten zurückgesetzt – bitte neu slicen");
            }
            arbeiter = new Thread(Arbeit); arbeiter.IsBackground = true; arbeiter.Priority = ThreadPriority.BelowNormal; arbeiter.Start();
            VirtuellStarten();
        }
        public void Stoppen() { laeuft = false; signal.Set(); }
        public void Anstossen() { signal.Set(); }

        void Arbeit()
        {
            DateTime letzteSpeicherung = DateTime.Now; bool geaendert = false;
            while (laeuft)
            {
                // 1) neue Downloads zuerst
                string neu = null;
                lock (eingang) if (eingang.Count > 0) neu = eingang.Dequeue();
                if (neu != null) { try { Uebernehme(neu); } catch (Exception ex) { Melde("Fehler bei " + Path.GetFileName(neu) + ": " + ex.Message); } continue; }

                // 2) noch nicht analysierte Eintraege
                Eintrag offen = null; int rest = 0;
                lock (Sperre) { foreach (var e in Eintraege) if (!e.Analysiert) { if (offen == null) offen = e; rest++; } }
                if (offen != null)
                {
                    Melde("Werte Dateien aus … noch " + rest);
                    Bearbeite(offen);
                    geaendert = true;
                    if ((DateTime.Now - letzteSpeicherung).TotalSeconds > 20) { Speichern(); letzteSpeicherung = DateTime.Now; Feuer(); geaendert = false; }
                    continue;
                }
                if (geaendert) { Speichern(); Feuer(); geaendert = false; Melde("Alle Dateien ausgewertet"); }
                signal.WaitOne(5000);
            }
        }

        void Bearbeite(Eintrag e)
        {
            e.Virtuell = "";
            string voll = Pfad(e);
            try
            {
                if (!File.Exists(Bild(e))) Prev3D.Make(voll, Bild(e), SucheOpenScad());
            }
            catch (Exception) { }
            try { Analyse.Fuelle(e, voll); } catch (Exception) { e.Analysiert = true; }
        }
        void Feuer() { var h = Geaendert; if (h != null) h(); }
        void Melde(string s) { var h = Status; if (h != null) h(s); }

        static string SucheOpenScad()
        {
            string[] k = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenSCAD\\openscad.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads\\OpenSCAD-2026.01.29-x86-64\\OpenSCAD-2026.01.29-x86-64\\openscad.exe") };
            foreach (string s in k) if (File.Exists(s)) return s;
            return "";
        }

        // ---------------- Downloads-Ueberwachung
        readonly List<FileSystemWatcher> waechterListe = new List<FileSystemWatcher>();
        readonly Dictionary<string, DateTime> wartend = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        System.Threading.Timer pruefTimer;
        Eintrag letzterImport; DateTime letzterImportZeit = DateTime.MinValue;

        public void UeberwachungAn()
        {
            UeberwachungAus();
            if (!Einst.Ueberwachen) return;
            if (Einst.WeitereOrdner == null) Einst.WeitereOrdner = Einstellungen.StandardWeitere();
            var ordner = new List<string>();
            if (!string.IsNullOrEmpty(Einst.Ueberwacht)) ordner.Add(Einst.Ueberwacht);
            ordner.AddRange(Einst.WeitereOrdner);
            foreach (string o in ordner.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(o)) continue;
                try
                {
                    var w = new FileSystemWatcher(o);
                    w.IncludeSubdirectories = true;
                    w.InternalBufferSize = 64 * 1024;
                    w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite;
                    w.Created += (s, a) => Merke(a.FullPath);
                    w.Renamed += (s, a) => Merke(a.FullPath);
                    w.Changed += (s, a) => Merke(a.FullPath);
                    w.EnableRaisingEvents = true;
                    waechterListe.Add(w);
                }
                catch (Exception) { }
            }
            pruefTimer = new System.Threading.Timer(_ => PruefeWartende(), null, 2000, 2000);
        }
        public void UeberwachungAus()
        {
            foreach (var w in waechterListe) { try { w.EnableRaisingEvents = false; w.Dispose(); } catch (Exception) { } }
            waechterListe.Clear();
            if (pruefTimer != null) { pruefTimer.Dispose(); pruefTimer = null; }
        }
        // Downloads-Ordner einmal komplett pruefen (Knopf im Programm)
        public int DownloadsJetztPruefen()
        {
            int n = 0;
            if (!Directory.Exists(Einst.Ueberwacht)) return 0;
            foreach (string f in Directory.GetFiles(Einst.Ueberwacht))
                if (Kandidat(f)) { lock (eingang) eingang.Enqueue(f); n++; }
            signal.Set();
            return n;
        }

        static bool Kandidat(string f)
        {
            string e = Path.GetExtension(f).ToLowerInvariant();
            if (e == ".crdownload" || e == ".tmp" || e == ".part" || e == ".partial") return false;
            return Analyse.IstEndung3D(f) || e == ".zip";
        }
        // Datei aus einem ueberwachten Ordner uebernehmen? (Sammlung selbst, Programmdaten usw. nie)
        bool Erlaubt(string f)
        {
            if (!Kandidat(f)) return false;
            string bib = (Einst.Bibliothek ?? "").TrimEnd('\\') + "\\";
            if (bib.Length > 1 && f.StartsWith(bib, StringComparison.OrdinalIgnoreCase)) return false;
            string l = f.ToLowerInvariant();
            foreach (string t in new[] { "\\appdata\\", "\\$recycle.bin\\", "\\.git\\", "\\node_modules\\", "\\programs\\3d-druck-manager\\" })
                if (l.Contains(t)) return false;
            if (Path.GetFileName(f).StartsWith("~") || Path.GetFileName(f).StartsWith(".")) return false;
            // ZIPs nur aus dem Downloads-Ordner selbst (anderswo sind ZIPs meist etwas anderes)
            if (Path.GetExtension(f).ToLowerInvariant() == ".zip")
                return string.Equals(Path.GetDirectoryName(f).TrimEnd('\\'), (Einst.Ueberwacht ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
            return true;
        }
        void Merke(string f)
        {
            if (!Erlaubt(f)) return;
            lock (wartend) wartend[f] = DateTime.Now;
        }
        void PruefeWartende()
        {
            var fertig = new List<string>();
            lock (wartend)
            {
                foreach (var kv in wartend.ToList())
                {
                    if ((DateTime.Now - kv.Value).TotalSeconds < 3) continue;   // noch in Bewegung
                    if (!File.Exists(kv.Key)) { wartend.Remove(kv.Key); continue; }
                    try { using (File.Open(kv.Key, FileMode.Open, FileAccess.Read, FileShare.None)) { } }
                    catch (Exception) { continue; }                             // noch gesperrt (Download laeuft)
                    fertig.Add(kv.Key); wartend.Remove(kv.Key);
                }
            }
            if (fertig.Count > 0) { lock (eingang) foreach (var f in fertig) eingang.Enqueue(f); signal.Set(); }
        }

        string FreierName(string ordner, string name)
        {
            string p = Path.Combine(ordner, name);
            if (!File.Exists(p)) return p;
            string b = Path.GetFileNameWithoutExtension(name), x = Path.GetExtension(name);
            for (int i = 2; ; i++) { p = Path.Combine(ordner, b + " (" + i + ")" + x); if (!File.Exists(p)) return p; }
        }

        // gleiche Datei (gleicher Inhalt) schon in der Sammlung?
        string Doppelt(string voll)
        {
            long len; try { len = new FileInfo(voll).Length; } catch (Exception) { return null; }
            List<Eintrag> kandidaten;
            lock (Sperre) kandidaten = Eintraege.Where(e => e.Laenge == len || e.Laenge == 0).ToList();
            string h = null;
            foreach (var e in kandidaten)
            {
                string p = Pfad(e);
                if (string.Equals(p, voll, StringComparison.OrdinalIgnoreCase)) continue;
                try { if (new FileInfo(p).Length != len) continue; } catch (Exception) { continue; }
                if (h == null) h = Hash(voll);
                if (Hash(p) == h) return e.Name;
            }
            return null;
        }
        static string Hash(string p)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var fs = File.OpenRead(p)) return Convert.ToBase64String(sha.ComputeHash(fs));
        }
        void InDoppelte(string voll)
        {
            string ord = Path.Combine(Einst.Bibliothek, "_Doppelte (können gelöscht werden)");
            Directory.CreateDirectory(ord);
            File.Move(voll, FreierName(ord, Path.GetFileName(voll)));
        }

        // eine Datei (oder ZIP) aus dem ueberwachten Ordner in die Bibliothek holen
        void Uebernehme(string quelle)
        {
            if (!File.Exists(quelle)) return;
            if (ImSlicerOffen().Contains(quelle)) { Melde(Path.GetFileName(quelle) + " ist im Slicer offen – wird später übernommen"); lock (wartend) wartend[quelle] = DateTime.Now.AddMinutes(1); return; }
            string ext = Path.GetExtension(quelle).ToLowerInvariant();
            Directory.CreateDirectory(Einst.Bibliothek);
            var neue = new List<Eintrag>();
            if (ext == ".zip")
            {
                string projekt = Sauber(Path.GetFileNameWithoutExtension(quelle));
                using (var z = ZipFile.OpenRead(quelle))
                {
                    var teile = z.Entries.Where(en => en.Length > 0 && Analyse.IstEndung3D(en.Name) && !en.FullName.StartsWith("__MACOSX")).ToList();
                    if (teile.Count == 0) return;      // ZIP ohne 3D-Dateien bleibt in Downloads
                    foreach (var en in teile)
                    {
                        string ziel = FreierName(Einst.Bibliothek, en.Name);
                        en.ExtractToFile(ziel);
                        if (Path.GetExtension(ziel).ToLowerInvariant() == ".obj" && !Prev3D.IsTextObj(ziel)) { File.Delete(ziel); continue; }
                        string schon = Doppelt(ziel);
                        if (schon != null) { InDoppelte(ziel); Melde(en.Name + " ist schon vorhanden (" + schon + ")"); continue; }
                        neue.Add(NeuerEintrag(ziel, projekt, quelle));
                    }
                }
                string archiv = Path.Combine(Einst.Bibliothek, "_Archiv");
                Directory.CreateDirectory(archiv);
                File.Move(quelle, FreierName(archiv, Path.GetFileName(quelle)));
            }
            else
            {
                if (ext == ".obj" && !Prev3D.IsTextObj(quelle)) return;
                if (IstGcode(quelle) && FindeQuellen(Path.GetFileName(quelle)).Count > 0)
                {
                    string sl = Path.Combine(Einst.Bibliothek, "_Slicer");
                    Directory.CreateDirectory(sl);
                    string zielG = FreierName(sl, Path.GetFileName(quelle));
                    File.Move(quelle, zielG);
                    if (!SlicerErgebnis(zielG)) Melde("G-Code ohne Gewichtsangabe: " + Path.GetFileName(quelle));
                    return;
                }
                string name = SchoenerName(Path.GetFileName(quelle));
                string herkunft = Path.GetDirectoryName(quelle);
                bool ausDownloads = string.Equals(herkunft.TrimEnd('\\'), (Einst.Ueberwacht ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                // dieselbe Datei wurde am selben Ort erneut gespeichert -> Datei in der Sammlung aktualisieren statt "(2)" anzulegen
                Eintrag alt = null;
                if (!ausDownloads) lock (Sperre) alt = Eintraege.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
                                                                                && string.Equals((x.Herkunft ?? "").TrimEnd('\\'), herkunft.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
                if (alt != null)
                {
                    string p = Pfad(alt);
                    try { if (File.Exists(p)) File.Delete(p); if (File.Exists(Bild(alt))) File.Delete(Bild(alt)); } catch (Exception) { }
                    File.Move(quelle, p);
                    Bearbeite(alt); Speichern(); Feuer();
                    Melde(alt.Name + " in der Sammlung aktualisiert");
                    return;
                }
                string schon = Doppelt(quelle);
                if (schon != null) { InDoppelte(quelle); Melde(Path.GetFileName(quelle) + " ist schon in der Sammlung (" + schon + ")"); return; }
                string ziel = FreierName(Einst.Bibliothek, name);
                File.Move(quelle, ziel);
                // gehoert zum vorherigen Download? (innerhalb 5 Minuten, gleicher Namensanfang)
                string projekt = Sauber(Path.GetFileName(ziel));
                if (letzterImport != null && (DateTime.Now - letzterImportZeit).TotalMinutes < 5)
                {
                    string a = Sauber(Path.GetFileNameWithoutExtension(ziel)), b = Sauber(Path.GetFileNameWithoutExtension(letzterImport.Datei));
                    string pre = GemeinsamerAnfang(new List<string> { a, b });
                    if (pre.Length >= 4) projekt = letzterImport.Projekt;
                }
                neue.Add(NeuerEintrag(ziel, projekt, quelle));
            }
            if (neue.Count == 0) return;
            foreach (var e in neue)
            {
                Bearbeite(e);
                lock (Sperre) Eintraege.Add(e);
                letzterImport = e; letzterImportZeit = DateTime.Now;
            }
            Speichern(); Feuer();
            var h = Neu;
            if (h != null) foreach (var e in neue) h(e, neue.Count > 1 ? "aus " + Path.GetFileName(quelle) : "");
        }

        // lesbarer Dateiname: "+" und "_" aus Download-Namen werden zu Leerzeichen, Endung klein
        public static string SchoenerName(string datei)
        {
            string ext = Path.GetExtension(datei).ToLowerInvariant();
            string b = Path.GetFileNameWithoutExtension(datei).Replace('+', ' ').Replace('_', ' ');
            b = Regex.Replace(b, @"\s{2,}", " ").Trim(' ', '-');
            return (b.Length == 0 ? "Ohne Namen" : b) + ext;
        }

        Eintrag NeuerEintrag(string voll, string projekt, string quelle)
        {
            var e = new Eintrag();
            e.Datei = voll.Substring(Einst.Bibliothek.TrimEnd('\\').Length + 1);
            e.Projekt = projekt;
            e.Herkunft = Path.GetDirectoryName(quelle);
            e.Hinzu = DateTime.Now;
            return e;
        }

        // ================================================================ Rueckmeldung aus dem Slicer
        // Welche Sammlungs-Dateien stecken in welcher Datei im Ordner _Slicer?
        static string ZuordnungDatei { get { return Path.Combine(DatenOrdner, "slicer-zuordnung.json"); } }
        Dictionary<string, List<string>> zuordnung;
        Dictionary<string, List<string>> Zuordnung
        {
            get
            {
                if (zuordnung == null)
                {
                    try { zuordnung = File.Exists(ZuordnungDatei) ? Js().Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(ZuordnungDatei, Encoding.UTF8)) : null; } catch (Exception) { zuordnung = null; }
                    if (zuordnung == null) zuordnung = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                    else zuordnung = new Dictionary<string, List<string>>(zuordnung, StringComparer.OrdinalIgnoreCase);
                }
                return zuordnung;
            }
        }
        public void MerkeSlicerDatei(string slicerDatei, IEnumerable<Eintrag> quellen)
        {
            lock (Sperre)
            {
                Zuordnung[Path.GetFileName(slicerDatei)] = quellen.Select(e => e.Datei).ToList();
                try { File.WriteAllText(ZuordnungDatei, Js().Serialize(Zuordnung), Encoding.UTF8); } catch (Exception) { }
            }
        }

        FileSystemWatcher bibWaechter;
        readonly Dictionary<string, DateTime> geaenderteDateien = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        System.Threading.Timer bibTimer;

        public void BibliothekBeobachten()
        {
            if (bibWaechter != null) { bibWaechter.EnableRaisingEvents = false; bibWaechter.Dispose(); bibWaechter = null; }
            if (!Directory.Exists(Einst.Bibliothek)) return;
            bibWaechter = new FileSystemWatcher(Einst.Bibliothek);
            bibWaechter.IncludeSubdirectories = true;
            bibWaechter.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
            FileSystemEventHandler h = (s, a) => { if (Analyse.IstEndung3D(a.FullPath)) lock (geaenderteDateien) geaenderteDateien[a.FullPath] = DateTime.Now; };
            bibWaechter.Changed += h; bibWaechter.Created += h;
            bibWaechter.Renamed += (s, a) => { if (Analyse.IstEndung3D(a.FullPath)) lock (geaenderteDateien) geaenderteDateien[a.FullPath] = DateTime.Now; };
            bibWaechter.EnableRaisingEvents = true;
            if (bibTimer == null) bibTimer = new System.Threading.Timer(_ => PruefeGeaenderte(), null, 3000, 3000);
        }

        void PruefeGeaenderte()
        {
            var fertig = new List<string>();
            lock (geaenderteDateien)
                foreach (var kv in geaenderteDateien.ToList())
                {
                    if ((DateTime.Now - kv.Value).TotalSeconds < 4) continue;
                    try { using (File.Open(kv.Key, FileMode.Open, FileAccess.Read, FileShare.Read)) { } }
                    catch (FileNotFoundException) { geaenderteDateien.Remove(kv.Key); continue; }
                    catch (Exception) { continue; }   // Slicer schreibt noch
                    fertig.Add(kv.Key); geaenderteDateien.Remove(kv.Key);
                }
            foreach (string f in fertig)
            {
                try { DateiGeaendert(f); } catch (Exception ex) { Melde("Fehler beim Auslesen von " + Path.GetFileName(f) + ": " + ex.Message); }
            }
        }

        void DateiGeaendert(string voll)
        {
            string root = Einst.Bibliothek.TrimEnd('\\') + "\\";
            if (!voll.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
            string rel = voll.Substring(root.Length);
            if (rel.StartsWith("_Slicer\\", StringComparison.OrdinalIgnoreCase)) { SlicerErgebnis(voll); return; }
            if (Ausgeschlossen(rel)) return;
            if (IstGcode(voll) && FindeQuellen(Path.GetFileName(voll)).Count > 0) { SlicerErgebnis(voll); return; }
            // eine Datei der Sammlung wurde gespeichert (z. B. im Slicer geslict und gespeichert) -> neu auswerten
            Eintrag e;
            lock (Sperre) e = Eintraege.FirstOrDefault(x => string.Equals(x.Datei, rel, StringComparison.OrdinalIgnoreCase));
            if (e == null)
            {
                // neue Datei direkt in der Sammlung (oder einem Unterordner) abgelegt -> aufnehmen und auswerten
                if (!Analyse.IstEndung3D(voll) || !File.Exists(voll)) return;
                Abgleichen(); Speichern(); Feuer(); Anstossen();
                Melde("Neue Datei in der Sammlung: " + Path.GetFileName(voll));
                return;
            }
            if (!e.Analysiert) return;
            long len; try { len = new FileInfo(voll).Length; } catch (Exception) { return; }
            if (len == e.Laenge) return;   // unverändert
            Bearbeite(e);
            Speichern(); Feuer();
            if (e.Quelle == 1) Melde("Werte vom Slicer übernommen: " + e.Name);
        }

        // Zu welchen Sammlungs-Dateien gehoert eine geslicte Datei? Erst ueber die gemerkte Zuordnung,
        // sonst ueber den Namen (G-Code heisst wie das Projekt, z. B. "Name_PLA_3h12m.gcode" oder "Name_plate_1.gcode").
        public List<Eintrag> FindeQuellen(string name)
        {
            List<string> quellen = null;
            string basis = Norm(Path.GetFileNameWithoutExtension(name));
            lock (Sperre)
            {
                if (!Zuordnung.TryGetValue(name, out quellen))
                {
                    int best = 0;
                    foreach (var kv in Zuordnung)
                    {
                        string k = Norm(Path.GetFileNameWithoutExtension(kv.Key));
                        if (k.Length > best && basis.StartsWith(k)) { quellen = kv.Value; best = k.Length; }
                    }
                }
                if (quellen != null) return Eintraege.Where(e => quellen.Contains(e.Datei, StringComparer.OrdinalIgnoreCase)).ToList();
                // ueber den Dateinamen einer Datei in der Sammlung (laengster passender Name gewinnt)
                Eintrag treffer = null; int len = 0;
                foreach (var e in Eintraege)
                {
                    if (e.Endung == "GCODE" || e.Endung == "GCO") continue;
                    string b = Norm(Path.GetFileNameWithoutExtension(e.Datei));
                    if (b.Length >= 4 && b.Length > len && basis.StartsWith(b)) { treffer = e; len = b.Length; }
                }
                return treffer == null ? new List<Eintrag>() : new List<Eintrag> { treffer };
            }
        }
        static string Norm(string s)
        {
            s = (s ?? "").ToLowerInvariant().Replace('+', ' ').Replace('_', ' ').Replace('-', ' ');
            return Regex.Replace(s, @"\s+", " ").Trim();
        }
        static bool IstGcode(string p) { string x = Path.GetExtension(p).ToLowerInvariant(); return x == ".gcode" || x == ".gco"; }

        // Ergebnis einer geslicten Datei aus _Slicer auf die Originaldateien verteilen
        bool SlicerErgebnis(string voll)
        {
            double g, sek; Dictionary<string, int> objekte;
            if (!Slicer.LeseSliceErgebnis(voll, out g, out sek, out objekte) || g <= 0) return false;
            string name = Path.GetFileName(voll);
            var l = FindeQuellen(name);
            if (l.Count == 0) return false;
            Verteile(l, g, sek, objekte, name);
            return true;
        }

        void Verteile(List<Eintrag> l, double g, double sek, Dictionary<string, int> objekte, string name)
        {
            // Nur die Dateien bekommen Werte, deren Objekte wirklich auf der geslicten Platte liegen
            // (bei mehreren Druckplatten hat jede Platte ihren eigenen G-Code)
            var proSchluessel = new Dictionary<string, int>();
            if (objekte != null)
                foreach (var kv in objekte) { string k0 = Slicer.Schluessel(kv.Key); int c; proSchluessel[k0] = (proSchluessel.TryGetValue(k0, out c) ? c : 0) + kv.Value; }
            if (l.Count > 1 && proSchluessel.Count > 0)
            {
                var treffer = l.Where(e => proSchluessel.ContainsKey(Slicer.Schluessel(e.Name))).ToList();
                if (treffer.Count == 0) { Melde("Geslict (" + name + "): Teile auf der Platte passen zu keiner Datei – Werte nicht übernommen"); return; }
                l = treffer;
            }
            // Anteil je Datei: bisheriges Gewicht x Anzahl auf der Platte
            var anzahl = new Dictionary<Eintrag, int>();
            double summe = 0;
            foreach (var e in l)
            {
                int k = 1, n;
                if (proSchluessel.TryGetValue(Slicer.Schluessel(e.Name), out n)) k = n;   // nur gleichnamige Objekte sind Kopien dieser Datei
                anzahl[e] = k;
                summe += Math.Max(0.1, e.Gramm) * k;
            }
            lock (Sperre)
                foreach (var e in l)
                {
                    double anteil = Math.Max(0.1, e.Gramm) * anzahl[e] / summe;
                    e.Gramm = Math.Round(g * anteil / anzahl[e], 2);
                    e.Sekunden = Math.Round(sek * anteil / anzahl[e]);
                    e.Quelle = 3;
                }
            Speichern(); Feuer();
            Melde("Werte vom Slicer übernommen (" + name + "): " + string.Join(", ", l.Select(e => e.Name)));
            var h2 = SlicerWerte; if (h2 != null) h2(l);
        }
        public event Action<List<Eintrag>> SlicerWerte;

        // ================================================================ Live aus dem Slicer (ohne Speichern/Export)
        // Anycubic Slicer Next legt beim Slicen den G-Code in %TEMP%\anycubicslicer_model\...\Metadata\.<pid>.0.gcode ab,
        // daneben origin.txt mit dem Pfad der geoeffneten Datei.
        FileSystemWatcher tempWaechter;
        readonly Dictionary<string, DateTime> tempGcodes = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        System.Threading.Timer tempTimer;
        public static string SlicerTemp { get { return Path.Combine(Path.GetTempPath(), "anycubicslicer_model"); } }

        public void SlicerBeobachten()
        {
            try
            {
                if (tempWaechter != null) { tempWaechter.EnableRaisingEvents = false; tempWaechter.Dispose(); tempWaechter = null; }
                Directory.CreateDirectory(SlicerTemp);
                tempWaechter = new FileSystemWatcher(SlicerTemp, "*.gcode");
                tempWaechter.IncludeSubdirectories = true;
                tempWaechter.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler h = (s, a) => { lock (tempGcodes) tempGcodes[a.FullPath] = DateTime.Now; };
                tempWaechter.Changed += h; tempWaechter.Created += h;
                tempWaechter.Renamed += (s, a) => { lock (tempGcodes) tempGcodes[a.FullPath] = DateTime.Now; };
                tempWaechter.EnableRaisingEvents = true;
                if (!Einst.Bereinigt150)
                {
                    // einmalig: G-Codes der letzten Tage neu einlesen (bis 1.5.0 wurde bei mehreren Platten nur eine Platte auf alle Teile verteilt)
                    var alt = DateTime.Now.AddSeconds(-10);
                    foreach (string f in Directory.GetFiles(SlicerTemp, "*.gcode", SearchOption.AllDirectories))
                        if ((DateTime.Now - File.GetLastWriteTime(f)).TotalDays < 7) lock (tempGcodes) tempGcodes[f] = alt;
                    Einst.Bereinigt150 = true;
                    try { SpeichereEinst(); } catch (Exception) { }
                }
                if (!Einst.Platten1195)
                {
                    // einmalig: G-Codes der letzten 24 Stunden neu einlesen (bis 1.19.4 zaehlte bei mehreren Platten nur die letzte)
                    var alt = DateTime.Now.AddSeconds(-10);
                    foreach (string f in Directory.GetFiles(SlicerTemp, "*.gcode", SearchOption.AllDirectories))
                        if ((DateTime.Now - File.GetLastWriteTime(f)).TotalHours < 24) lock (tempGcodes) tempGcodes[f] = alt;
                    Einst.Platten1195 = true;
                    try { SpeichereEinst(); } catch (Exception) { }
                }
                if (tempTimer == null) tempTimer = new System.Threading.Timer(_ => PruefeTempGcodes(), null, 3000, 3000);
            }
            catch (Exception ex) { Melde("Slicer-Ordner kann nicht beobachtet werden: " + ex.Message); }
        }

        void PruefeTempGcodes()
        {
            var fertig = new List<string>();
            lock (tempGcodes)
                foreach (var kv in tempGcodes.ToList())
                {
                    if ((DateTime.Now - kv.Value).TotalSeconds < 5) continue;
                    tempGcodes.Remove(kv.Key);
                    if (File.Exists(kv.Key)) fertig.Add(kv.Key);
                }
            foreach (string f in fertig.OrderBy(x => File.GetLastWriteTime(x)))
            {
                try { LiveSlice(f); } catch (Exception ex) { Melde("Slicer-Werte nicht lesbar: " + ex.Message); }
            }
        }

        static string OriginZu(string gcode)
        {
            // ...\<Projektordner>\Metadata\.x.gcode -> ...\<Projektordner>\origin.txt
            string d = Path.GetDirectoryName(gcode);
            for (int i = 0; i < 3 && d != null; i++)
            {
                string o = Path.Combine(d, "origin.txt");
                if (File.Exists(o)) { try { return File.ReadAllText(o, Encoding.UTF8).Trim(); } catch (Exception) { return null; } }
                d = Path.GetDirectoryName(d);
            }
            return null;
        }

        void LiveSlice(string gcode)
        {
            string origin = OriginZu(gcode);
            if (string.IsNullOrEmpty(origin)) return;
            double g, sek; int instanzen = 1;
            using (var fs = new FileStream(gcode, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8)) Kosten.GcodeInfo(r, out g, out sek);
            if (g <= 0) return;
            // Kopien desselben Teils erkennen: source_info listet jedes Objekt als "..._id_<Objekt>_copy_<Nr>".
            // Verschiedene Teile einer Datei (verschiedene ids) sind KEINE Kopien – dann wird nicht geteilt.
            try
            {
                foreach (string zeile in File.ReadLines(gcode).Take(60))
                {
                    if (!zeile.Contains("source_info")) continue;
                    var ids = new Dictionary<string, int>();
                    foreach (Match m in Regex.Matches(zeile, @"_id_(\d+)_copy_(\d+)"))
                    {
                        int c; ids.TryGetValue(m.Groups[1].Value, out c); ids[m.Groups[1].Value] = c + 1;
                    }
                    if (ids.Count > 0)
                    {
                        int min = ids.Values.Min(), max = ids.Values.Max();
                        instanzen = (min == max) ? min : 1;   // nur bei gleich vielen Kopien je Teil sicher umrechenbar
                    }
                    break;
                }
            }
            catch (Exception) { }
            // Quelle bestimmen: Datei in der Sammlung, Datei in _Slicer (Zuordnung) oder ueber den Namen
            List<Eintrag> l = new List<Eintrag>();
            string root = Einst.Bibliothek.TrimEnd('\\') + "\\";
            if (origin.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                string rel = origin.Substring(root.Length);
                lock (Sperre) { var e = Eintraege.FirstOrDefault(x => string.Equals(x.Datei, rel, StringComparison.OrdinalIgnoreCase)); if (e != null) l.Add(e); }
            }
            if (l.Count == 0) l = FindeQuellen(Path.GetFileName(origin));
            if (l.Count == 0) { Melde("Geslict: " + Path.GetFileName(origin) + " – keine passende Datei in der Sammlung"); return; }
            Dictionary<string, int> objekte = null;
            if (l.Count == 1)
            {
                // eine Datei mit mehreren Druckplatten: jede Platte hat ihren eigenen G-Code (.<pid>.<platte>.gcode) – zusammenzaehlen
                int platten = 1;
                try
                {
                    var m0 = Regex.Match(Path.GetFileName(gcode), @"^\.(\d+)\.(\d+)\.gcode$", RegexOptions.IgnoreCase);
                    if (m0.Success)
                    {
                        DateTime jetzt = File.GetLastWriteTime(gcode);
                        double gs = 0, ss = 0;
                        foreach (string f in Directory.GetFiles(Path.GetDirectoryName(gcode), "." + m0.Groups[1].Value + ".*.gcode"))
                        {
                            if (!Regex.IsMatch(Path.GetFileName(f), @"^\.\d+\.\d+\.gcode$", RegexOptions.IgnoreCase)) continue;
                            if (Math.Abs((File.GetLastWriteTime(f) - jetzt).TotalMinutes) > 60) continue;   // alte Platten-Ergebnisse nicht mitzaehlen
                            double g1, s1;
                            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var r = new StreamReader(fs, Encoding.UTF8)) Kosten.GcodeInfo(r, out g1, out s1);
                            if (g1 > 0) { gs += g1; ss += s1; }
                        }
                        int n = Directory.GetFiles(Path.GetDirectoryName(gcode), "." + m0.Groups[1].Value + ".*.gcode").Length;
                        if (n > 1 && gs >= g) { g = gs; sek = ss; platten = n; instanzen = 1; }
                    }
                }
                catch (Exception) { }
                if (instanzen > 1) objekte = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { { l[0].Name, instanzen } };
                if (platten > 1) Melde("Geslict: " + l[0].Name + " – " + platten + " Platten zusammen: " + Fmt.Gramm(g) + ", " + Fmt.Zeit(sek));
            }
            else objekte = Slicer.ObjekteAusGcode(gcode);   // Projekt: nur die Teile dieser Platte
            Verteile(l, g, sek, objekte, Path.GetFileName(origin));
        }

        // Dateien, die der Slicer gerade offen hat (laufende Projekte im Temp-Ordner)
        public static HashSet<string> ImSlicerOffen()
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!Directory.Exists(SlicerTemp)) return r;
                foreach (string o in Directory.GetFiles(SlicerTemp, "origin.txt", SearchOption.AllDirectories))
                {
                    string d = Path.GetDirectoryName(o);
                    if (!File.Exists(Path.Combine(d, "lock.txt"))) continue;
                    if ((DateTime.Now - Directory.GetLastWriteTime(d)).TotalDays > 2) continue;
                    try { r.Add(File.ReadAllText(o, Encoding.UTF8).Trim()); } catch (Exception) { }
                }
            }
            catch (Exception) { }
            return r;
        }

        // ---------------- Bearbeiten durch den Benutzer
        public void SetzeProjekt(IEnumerable<Eintrag> l, string projekt)
        {
            lock (Sperre) foreach (var e in l) e.Projekt = projekt;
            Speichern(); Feuer();
        }
        public void ProjektUmbenennen(string alt, string neu)
        {
            lock (Sperre) foreach (var e in Eintraege) if (string.Equals(e.Projekt, alt, StringComparison.OrdinalIgnoreCase)) e.Projekt = neu;
            Speichern(); Feuer();
        }
        public void NeuAuswerten(Eintrag e)
        {
            try { File.Delete(Bild(e)); } catch (Exception) { }
            lock (Sperre) e.Analysiert = false;
            signal.Set();
        }
    }
}
