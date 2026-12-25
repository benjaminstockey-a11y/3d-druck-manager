using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace DruckManager
{
    // ------------------------------------------------------------------ Filament
    public class Filament
    {
        [DisplayName("Hersteller")] public string Hersteller { get; set; }
        [DisplayName("Material")] public string Material { get; set; }
        [DisplayName("Farbe")] public string Farbe { get; set; }
        [DisplayName("Düse °C")] public string Duese { get; set; }
        [DisplayName("Bett °C")] public string Bett { get; set; }
        [DisplayName("Volle")] public int Voll { get; set; }
        [DisplayName("Rest (g)")] public double Angebrochen { get; set; }
        // Angebrochene Rolle auf die Waage legen und hier das Gewicht MIT Spule eintragen:
        // der Rest wird dann automatisch = gewogen − leere Rolle
        [ScriptIgnore, DisplayName("Gewogen (g)")]
        public double Gewogen
        {
            get { return Angebrochen > 0 ? Angebrochen + Math.Max(0, Leerspule) : 0; }
            set { Angebrochen = Math.Max(0, Math.Round(value - Math.Max(0, Leerspule))); }
        }
        [DisplayName("Leere Rolle (g)")] public double Leerspule { get; set; }
        [DisplayName("Inhalt (g)")] public double Rollengewicht { get; set; }
        [DisplayName("Min.")] public int Mindest { get; set; }
        [DisplayName("€/Rolle")] public double Preis { get; set; }
        [DisplayName("Shop-Link")] public string Link { get; set; }
        [DisplayName("Notiz")] public string Notiz { get; set; }

        public Filament() { Hersteller = ""; Material = "PLA"; Farbe = ""; Duese = ""; Bett = ""; Rollengewicht = 1000; Leerspule = StandardLeerspule; Mindest = 1; Link = ""; Notiz = ""; AutoSig = ""; }
        public const double StandardLeerspule = 215;   // Gewicht einer leeren Spule (g)
        // fuer den automatischen Shop-/Preisabruf (nicht in der Tabelle)
        [Browsable(false)] public string AutoSig { get; set; }
        [Browsable(false)] public DateTime AutoZeit { get; set; }

        [ScriptIgnore, DisplayName("Bestand")]
        public string Bestand { get { return Fmt.Gramm(Voll * Rollengewicht + Angebrochen); } }
        [ScriptIgnore, Browsable(false)]
        public int Nachbestellen { get { return Math.Max(0, Mindest - Voll); } }
        [ScriptIgnore, DisplayName("Status")]
        public string Status { get { return Nachbestellen > 0 ? "⚠ " + Nachbestellen + " nachbestellen" : TrocknenFaellig ? "💧 trocknen" : "✓ ok"; } }
        // seit wann die angebrochene Rolle offen ist (bzw. zuletzt getrocknet wurde)
        [Browsable(false)] public DateTime Geoeffnet { get; set; }
        [ScriptIgnore, Browsable(false)] public bool TrocknenFaellig { get { return Angebrochen > 0 && Geoeffnet > DateTime.MinValue && (DateTime.Now - Geoeffnet).TotalDays >= Trocknung.Tage(Material); } }
        // Sale-Erkennung: hoechster bisher gesehener Anycubic-Preis und zuletzt gemeldeter Sale-Preis
        [Browsable(false)] public double AnyNormal { get; set; }
        [Browsable(false)] public double AnyGemeldet { get; set; }
        [ScriptIgnore, Browsable(false)]
        public string Name { get { return (Hersteller + " " + Material + " " + Farbe).Trim(); } }

        // Verbrauch abziehen: erst die angebrochene Rolle, dann eine volle anbrechen
        public void Verbrauche(double gramm)
        {
            Angebrochen -= gramm;
            while (Angebrochen < 0 && Voll > 0) { Voll--; Angebrochen += Rollengewicht > 0 ? Rollengewicht : 1000; Geoeffnet = DateTime.Now; }
            if (Angebrochen < 0) Angebrochen = 0;
            Angebrochen = Math.Round(Angebrochen);
        }
    }

    // ------------------------------------------------------------------ Ersatzteile / Zubehoer
    public class Teil
    {
        public static readonly string[] Kategorien = { "Kobra X", "Kobra 3 V2", "Beide Drucker", "Zubehör" };
        [DisplayName("Bezeichnung")] public string Name { get; set; }
        [DisplayName("Kategorie")] public string Kategorie { get; set; }
        [DisplayName("Anzahl")] public int Anzahl { get; set; }
        [DisplayName("Min.")] public int Mindest { get; set; }
        [DisplayName("Preis (€)")] public double Preis { get; set; }
        [DisplayName("Shop-Link")] public string Link { get; set; }
        [DisplayName("Notiz")] public string Notiz { get; set; }

        public Teil() { Name = ""; Kategorie = "Zubehör"; Link = ""; Notiz = ""; }

        [ScriptIgnore, Browsable(false)]
        public int Nachbestellen { get { return Math.Max(0, Mindest - Anzahl); } }
        [ScriptIgnore, DisplayName("Status")]
        public string Status { get { return Nachbestellen > 0 ? "⚠ " + Nachbestellen + " nachbestellen" : "✓ ok"; } }
    }

    public class LagerDatei
    {
        public List<Filament> Filamente { get; set; }
        public List<Teil> Teile { get; set; }
        public string LetzteSorte { get; set; }
        public List<Druck> Drucke { get; set; }
        public List<Vormerkung> Warteschlange { get; set; }
        public List<OffenerDruck> OffeneDrucke { get; set; }
        public List<Wartung> Wartungen { get; set; }
        public string LetzterDrucker { get; set; }
        public double StundenKobraX { get; set; }       // Druckstunden vor Beginn der Historie
        public double StundenKobra3 { get; set; }
    }

    // ------------------------------------------------------------------ Druckhistorie, Warteschlange, Wartung
    public class Druck
    {
        public DateTime Zeit { get; set; }
        public string Datei { get; set; }       // relativ zur Sammlung
        public string Name { get; set; }
        public int Stueck { get; set; }
        public double Gramm { get; set; }
        public double Sekunden { get; set; }
        public string Sorte { get; set; }
        public string Drucker { get; set; }
        public double Kosten { get; set; }      // Selbstkosten gesamt
        public double Verkauf { get; set; }     // Verkaufswert gesamt
    }

    public class Vormerkung
    {
        public string Datei { get; set; }
        public int Stueck { get; set; }
        public DateTime Hinzu { get; set; }
    }

    public class Wartung
    {
        public string Drucker { get; set; }
        public string Aufgabe { get; set; }
        public double Intervall { get; set; }   // Druckstunden
        public double ZuletztBei { get; set; }  // Druckstunden-Stand beim letzten Erledigen
        public DateTime ZuletztAm { get; set; }
        public string Teil { get; set; }        // Suchwort fuer passendes Ersatzteil (z. B. "Düse")

        public static readonly string[] DruckerListe = { "Kobra X", "Kobra 3 V2" };
        public static List<Wartung> Standard()
        {
            var l = new List<Wartung>();
            foreach (var d in DruckerListe)
            {
                l.Add(new Wartung { Drucker = d, Aufgabe = "Druckbett reinigen (Isopropanol)", Intervall = 30 });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Düse prüfen, ggf. tauschen", Intervall = 300, Teil = "Düse" });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Linearführungen/Achsen reinigen und schmieren", Intervall = 150 });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Riemenspannung prüfen", Intervall = 200, Teil = "Riemen" });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Extruder-Zahnräder reinigen", Intervall = 200 });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Lüfter und Kühlkörper entstauben", Intervall = 250, Teil = "Lüfter" });
                l.Add(new Wartung { Drucker = d, Aufgabe = "Schrauben und Rahmen nachziehen", Intervall = 400 });
                l.Add(new Wartung { Drucker = d, Aufgabe = "PTFE-Schlauch prüfen", Intervall = 500, Teil = "PTFE" });
            }
            return l;
        }
    }

    // ------------------------------------------------------------------ Lager: laden, speichern, Fotos auswerten
    public class Lager
    {
        public BindingList<Filament> Filamente = new BindingList<Filament>();
        public BindingList<Teil> Teile = new BindingList<Teil>();
        public string LetzteSorte = "";
        public event Action<string, Filament> FotoErkannt;   // Meldung, Sorte (oder null)
        readonly Bibliothek bib;

        static string Datei { get { return Path.Combine(Bibliothek.DatenOrdner, "lager.json"); } }
        static JavaScriptSerializer Js() { var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; return j; }

        public Lager(Bibliothek b) { bib = b; }

        public List<Druck> Drucke = new List<Druck>();
        public List<OffenerDruck> OffeneDrucke = new List<OffenerDruck>();   // vorbereitet, noch nicht abgehakt
        public List<Vormerkung> Warteschlange = new List<Vormerkung>();
        public List<Wartung> Wartungen = Wartung.Standard();
        public string LetzterDrucker = Wartung.DruckerListe[0];
        public double StundenKobraX, StundenKobra3;
        public event Action HistorieGeaendert;
        public void HistorieMelden() { var h = HistorieGeaendert; if (h != null) h(); }

        // Druckstunden je Drucker: Startwert + alles aus der Historie
        public double Druckstunden(string drucker)
        {
            double start = drucker == Wartung.DruckerListe[0] ? StundenKobraX : StundenKobra3;
            return start + Drucke.Where(x => x.Drucker == drucker).Sum(x => x.Sekunden) / 3600.0;
        }

        public void Laden()
        {
            try
            {
                if (!File.Exists(Datei)) return;
                var d = Js().Deserialize<LagerDatei>(File.ReadAllText(Datei, Encoding.UTF8));
                if (d == null) return;
                foreach (var f in d.Filamente ?? new List<Filament>())
                {
                    if (f.Leerspule <= 0) f.Leerspule = Filament.StandardLeerspule;
                    if (f.Angebrochen > 0 && f.Geoeffnet == DateTime.MinValue) f.Geoeffnet = DateTime.Now;   // ab jetzt mitzaehlen
                    Filamente.Add(f);
                }
                foreach (var t in d.Teile ?? new List<Teil>()) Teile.Add(t);
                LetzteSorte = d.LetzteSorte ?? "";
                Drucke = d.Drucke ?? new List<Druck>();
                OffeneDrucke = d.OffeneDrucke ?? new List<OffenerDruck>();
                Warteschlange = d.Warteschlange ?? new List<Vormerkung>();
                if (d.Wartungen != null && d.Wartungen.Count > 0) Wartungen = d.Wartungen;
                LetzterDrucker = d.LetzterDrucker ?? Wartung.DruckerListe[0];
                StundenKobraX = d.StundenKobraX; StundenKobra3 = d.StundenKobra3;
            }
            catch (Exception) { }
        }

        readonly object schreibSperre = new object();
        public void Speichern()
        {
            lock (schreibSperre)
            {
                try
                {
                    Directory.CreateDirectory(Bibliothek.DatenOrdner);
                    var d = new LagerDatei { Filamente = Filamente.ToList(), Teile = Teile.ToList(), LetzteSorte = LetzteSorte,
                        Drucke = Drucke.ToList(), Warteschlange = Warteschlange.ToList(), OffeneDrucke = OffeneDrucke.ToList(), Wartungen = Wartungen.ToList(), LetzterDrucker = LetzterDrucker,
                        StundenKobraX = StundenKobraX, StundenKobra3 = StundenKobra3 };
                    string tmp = Datei + ".tmp";
                    File.WriteAllText(tmp, Js().Serialize(d), Encoding.UTF8);
                    if (File.Exists(Datei)) File.Replace(tmp, Datei, null); else File.Move(tmp, Datei);
                }
                catch (Exception) { }
            }
        }

        // ---------------- Foto-Ordner ueberwachen
        FileSystemWatcher fotoWaechter;
        readonly Dictionary<string, DateTime> fotoWartend = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        System.Threading.Timer fotoTimer;
        public static string StandardFotoOrdner { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Filament-Fotos"); } }

        public void FotosBeobachten()
        {
            if (fotoWaechter != null) { fotoWaechter.EnableRaisingEvents = false; fotoWaechter.Dispose(); fotoWaechter = null; }
            string o = string.IsNullOrWhiteSpace(bib.Einst.FotoOrdner) ? StandardFotoOrdner : bib.Einst.FotoOrdner;
            try { Directory.CreateDirectory(o); } catch (Exception) { return; }
            fotoWaechter = new FileSystemWatcher(o) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
            FileSystemEventHandler h = (s, a) => { if (IstBild(a.FullPath)) lock (fotoWartend) fotoWartend[a.FullPath] = DateTime.Now; };
            fotoWaechter.Created += h; fotoWaechter.Changed += h;
            fotoWaechter.Renamed += (s, a) => { if (IstBild(a.FullPath)) lock (fotoWartend) fotoWartend[a.FullPath] = DateTime.Now; };
            fotoWaechter.EnableRaisingEvents = true;
            if (fotoTimer == null) fotoTimer = new System.Threading.Timer(_ => FotosPruefen(), null, 3000, 3000);
            // Fotos, die schon im Ordner liegen (z. B. waehrend das Programm aus war)
            foreach (string f in Directory.GetFiles(o)) if (IstBild(f)) lock (fotoWartend) fotoWartend[f] = DateTime.Now.AddSeconds(-10);
        }
        static bool IstBild(string f)
        {
            string e = Path.GetExtension(f).ToLowerInvariant();
            return e == ".jpg" || e == ".jpeg" || e == ".png" || e == ".bmp";
        }

        int fotoLaeuft;
        void FotosPruefen()
        {
            if (Interlocked.Exchange(ref fotoLaeuft, 1) == 1) return;
            try
            {
                var fertig = new List<string>();
                lock (fotoWartend)
                    foreach (var kv in fotoWartend.ToList())
                    {
                        if ((DateTime.Now - kv.Value).TotalSeconds < 4) continue;
                        if (!File.Exists(kv.Key)) { fotoWartend.Remove(kv.Key); continue; }
                        try { using (File.Open(kv.Key, FileMode.Open, FileAccess.Read, FileShare.None)) { } } catch (Exception) { continue; }
                        fertig.Add(kv.Key); fotoWartend.Remove(kv.Key);
                    }
                foreach (string f in fertig)
                {
                    Filament sorte = null; string meldung;
                    try { meldung = FotoEinlesen(f, true, out sorte); }
                    catch (Exception ex) { meldung = "Foto konnte nicht gelesen werden: " + ex.Message; }
                    // eingelesene Fotos in den Unterordner "eingelesen" verschieben
                    try
                    {
                        string ziel = Path.Combine(Path.GetDirectoryName(f), "eingelesen");
                        Directory.CreateDirectory(ziel);
                        string z = Path.Combine(ziel, Path.GetFileName(f));
                        for (int i = 2; File.Exists(z); i++) z = Path.Combine(ziel, Path.GetFileNameWithoutExtension(f) + " (" + i + ")" + Path.GetExtension(f));
                        File.Move(f, z);
                    }
                    catch (Exception) { }
                    var h = FotoErkannt; if (h != null) h(meldung, sorte);
                }
            }
            finally { fotoLaeuft = 0; }
        }

        // Foto auswerten; hinzufuegen = Bestand um eine volle Rolle erhoehen
        public string FotoEinlesen(string bild, bool hinzufuegen, out Filament sorte)
        {
            sorte = null;
            string text = TextAusBild(bild);
            return TextEintragen(text, hinzufuegen, out sorte);
        }

        // erkannten Etikett-Text auswerten und als Sorte eintragen (Bestand +1)
        public string TextEintragen(string text, bool hinzufuegen, out Filament sorte)
        {
            bool neu; return TextEintragen(text, hinzufuegen, out sorte, out neu);
        }

        // Frage, wenn eine Spule eingelesen wird, deren Sorte es schon gibt:
        // Rueckgabe -1 = nicht eintragen, 0 = volle Rolle, >0 = gewogenes Gewicht MIT Spule (g)
        public Func<Filament, bool, double> VorhandeneSpuleFragen;   // (Sorte, neu)
        // Antwort, die vor dem Fotografieren gegeben wurde (gilt fuer die naechste Spule)
        public double NaechsteAntwort = -2;

        // was die letzte Eintragung geaendert hat (zum Zuruecknehmen)
        class Buchung { public Filament F; public bool Neu; public int Voll; public double Rest; public double Antwort; public string Text; public DateTime Zeit; }
        Buchung letzte;
        public double LetzteAntwort(Filament f) { var b = letzte; return b != null && b.F == f ? b.Antwort : -2; }

        // eine eben eingetragene Rolle wieder zuruecknehmen (z. B. weil das naechste Foto dieselbe Spule zeigt)
        public void Zuruecknehmen(Filament f, bool warNeu)
        {
            if (f == null) return;
            var b = letzte;
            Ui(() =>
            {
                if (b != null && b.F == f)
                {
                    if (b.Neu) Filamente.Remove(f);
                    else { f.Voll = Math.Max(0, f.Voll - b.Voll); f.Angebrochen = Math.Max(0, f.Angebrochen - b.Rest); int i = Filamente.IndexOf(f); if (i >= 0) Filamente.ResetItem(i); }
                }
                // sonst wurde nichts gebucht (z. B. abgebrochen) – nichts zuruecknehmen
            });
            letzte = null;
            Speichern();
        }

        public string TextEintragen(string text, bool hinzufuegen, out Filament sorte, out bool neu) { return TextEintragen(text, hinzufuegen, out sorte, out neu, -2); }

        // vorgabe: Antwort auf die Frage "volle Spule?" schon bekannt (-2 = fragen)
        public string TextEintragen(string text, bool hinzufuegen, out Filament sorte, out bool neu, double vorgabe)
        {
            // Foto von der Waage statt vom Etikett?
            double waage;
            if (hinzufuegen && IstWaage(text, out waage)) { neu = false; return WaageEintragen(waage, out sorte); }
            sorte = null; neu = false;
            if (string.IsNullOrWhiteSpace(text)) return "Auf dem Foto wurde kein Text erkannt – bitte das Etikett gerade und scharf fotografieren.";
            var erk = Etikett.Auswerten(text);
            lock (Filamente)
            {
                sorte = Filamente.FirstOrDefault(f => Gleich(f.Hersteller, erk.Hersteller) && Gleich(f.Material, erk.Material) && Gleich(f.Farbe, erk.Farbe));
                neu = sorte == null;
                if (neu)
                {
                    sorte = new Filament { Hersteller = erk.Hersteller ?? "?", Material = erk.Material ?? "?", Farbe = erk.Farbe ?? "?", Rollengewicht = erk.Gewicht > 0 ? erk.Gewicht : 1000 };
                    if (erk.Hersteller == null || erk.Material == null || erk.Farbe == null)
                        sorte.Notiz = "Bitte prüfen – erkannter Text: " + Regex.Replace(text, @"\s+", " ").Trim();
                    if (sorte.Notiz.Length > 300) sorte.Notiz = sorte.Notiz.Substring(0, 300) + " …";
                }
                // Temperaturen vom Etikett uebernehmen, wenn die Sorte noch keine hat
                if (erk.Duese != null && string.IsNullOrWhiteSpace(sorte.Duese)) sorte.Duese = erk.Duese;
                if (erk.Bett != null && string.IsNullOrWhiteSpace(sorte.Bett)) sorte.Bett = erk.Bett;
                var buchung = new Buchung { F = sorte, Neu = neu, Antwort = 0, Text = text, Zeit = DateTime.Now };
                string art = neu ? "Neue Sorte: " : "Bestand +1: ";
                if (hinzufuegen)
                {
                    // voll oder angebrochen? (vorab beim Klick beantwortet, sonst jetzt fragen)
                    double antwort = vorgabe;
                    if (antwort < -1.5 && NaechsteAntwort > -1.5) { antwort = NaechsteAntwort; NaechsteAntwort = -2; }
                    if (antwort < -1.5)
                    {
                        antwort = 0;
                        var frage = VorhandeneSpuleFragen; var f0 = sorte; bool n0 = neu;
                        if (frage != null) { double r = 0; Ui(() => r = frage(f0, n0)); antwort = r; }
                    }
                    buchung.Antwort = antwort;
                    if (antwort < 0) { letzte = null; return "Nicht eingetragen: " + sorte.Name + " (abgebrochen)"; }
                    if (antwort > 0)
                    {
                        double rest = Math.Max(0, Math.Round(antwort - Math.Max(0, sorte.Leerspule)));
                        double inhalt = sorte.Rollengewicht > 0 ? sorte.Rollengewicht : 1000;
                        if (rest >= inhalt - 15) { sorte.Voll++; buchung.Voll = 1; art = "Gewicht = volle Rolle, Bestand +1: "; }   // so schwer wie eine volle Rolle
                        else { if (sorte.Angebrochen <= 0) sorte.Geoeffnet = DateTime.Now; sorte.Angebrochen += rest; buchung.Rest = rest; art = (neu ? "Neue Sorte, angebrochen (" : "Angebrochene Rolle ergänzt (+") + Fmt.Gramm(rest) + "): "; }
                    }
                    else { sorte.Voll++; buchung.Voll = 1; }
                }
                letzte = buchung;
                var s = sorte;
                Ui(() => { if (!Filamente.Contains(s)) Filamente.Add(s); else Filamente.ResetItem(Filamente.IndexOf(s)); });
                Speichern();
                return art + sorte.Name + (erk.Gewicht > 0 ? " (" + Fmt.Gramm(erk.Gewicht) + ")" : "") +
                       " – jetzt " + sorte.Voll + " volle Rolle(n)" + (sorte.Angebrochen > 0 ? " + " + Fmt.Gramm(sorte.Angebrochen) + " Rest" : "") +
                       (sorte.Notiz.StartsWith("Bitte prüfen") ? ". Nicht alles erkannt – bitte in der Filament-Liste prüfen." : "");
            }
        }
        static bool Gleich(string a, string b) { return string.Equals((a ?? "").Trim(), (b ?? "?").Trim(), StringComparison.OrdinalIgnoreCase); }

        // Aenderungen an den BindingLists muessen im UI-Thread passieren
        public Action<Action> UiAufruf;
        void Ui(Action a) { var u = UiAufruf; if (u != null) u(a); else a(); }
        public void UiAufrufSicher(Action a) { Ui(a); }

        // ---------------- Waage abfotografieren
        // Rueckfrage mit dem erkannten Gewicht: Rueckgabe -1 = verwerfen, 0 = volle Rolle, >0 = Gewicht mit Spule
        public Func<double, double> WaageBestaetigen;

        // erkennt ein Waagen-Foto (Kennzeichen "WAAGEFOTO" von der Handy-Seite, oder nur eine Zahl ohne Etikett-Angaben)
        public static bool IstWaage(string text, out double gramm)
        {
            gramm = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            bool markiert = Regex.IsMatch(text, @"W\s*A\s*A\s*G\s*E\s*F", RegexOptions.IgnoreCase);
            string t = Regex.Replace(text, @"W\s*A\s*A\s*G\s*E\s*F\s*[O0]\s*T\s*[O0]?", " ", RegexOptions.IgnoreCase);
            if (!markiert)
            {
                var e = Etikett.Auswerten(text);
                if (e.Hersteller != null || e.Material != null || e.Farbe != null) return false;
                if (Regex.Matches(t, @"[A-Za-zÄÖÜäöü]").Count > 12) return false;   // viel Text = eher ein Etikett
            }
            gramm = GewichtAusText(t);
            return markiert || gramm > 0;
        }

        static double GewichtAusText(string t)
        {
            t = t.Replace('O', '0').Replace('o', '0');
            double best = 0; int bestRang = -1;
            foreach (Match m in Regex.Matches(t, @"(\d{1,4}(?:[.,]\d{1,3})?)\s*(kg|g)?", RegexOptions.IgnoreCase))
            {
                double v;
                if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                // Aufdrucke wie "Max 5kg", "d=1g", "Min 2g" ueberspringen
                string davor = t.Substring(Math.Max(0, m.Index - 5), Math.Min(5, m.Index)).ToLowerInvariant();
                if (Regex.IsMatch(davor, @"(max|min|=)[\s:.]*$")) continue;
                string einheit = m.Groups[2].Value.ToLowerInvariant();
                bool dezimal = m.Groups[1].Value.IndexOfAny(new[] { '.', ',' }) >= 0;
                if (einheit == "kg" || (dezimal && v < 10 && einheit != "g")) v *= 1000;
                if (v < 30 || v > 5000) continue;
                int rang = einheit.Length > 0 ? 2 : 1;
                if (rang > bestRang || (rang == bestRang && v > best)) { best = Math.Round(v); bestRang = rang; }
            }
            return best;
        }

        // Gewicht bestaetigen lassen und auf die zuletzt fotografierte Spule anwenden (bzw. auf die naechste)
        public string WaageEintragen(double gramm, out Filament sorte)
        {
            sorte = null;
            double w = gramm;
            var frage = WaageBestaetigen;
            if (frage != null) { double r = 0; Ui(() => r = frage(gramm)); w = r; }
            if (w < 0) return "⚖ Waagen-Foto verworfen";
            var b = letzte;
            if (b != null && b.Text != null && (DateTime.Now - b.Zeit).TotalMinutes < 10)
            {
                Zuruecknehmen(b.F, b.Neu);
                bool neu;
                return "⚖ " + TextEintragen(b.Text, true, out sorte, out neu, w);
            }
            NaechsteAntwort = w;
            return "⚖ Waage: " + (w > 0 ? Fmt.Gramm(w) + " mit Spule" : "volle Rolle") + " – gilt für die nächste fotografierte Spule";
        }
        public event Action<string> Meldung;
        public event Action<string, string> Hinweis;   // Titel, Text (Sprechblase)
        public void Hinweisen(string titel, string text) { var h = Hinweis; if (h != null) h(titel, text); }
        public void Melden(string m) { var h = Meldung; if (h != null) h(m); }

        // ---------------- Texterkennung: Google Cloud Vision (mit Schluessel) oder Windows-Texterkennung
        public string TextAusBild(string bild)
        {
            string klein = VerkleinertesBild(bild);
            try
            {
                // zuerst Google ueber den eigenen Server (genauer), bei Fehler oder ohne Server Windows
                if (ServerDa)
                {
                    try
                    {
                        var r = Server("ocr", new Dictionary<string, object> { { "b64", Convert.ToBase64String(File.ReadAllBytes(klein)) }, { "mime", "image/jpeg" } });
                        string t = r.ContainsKey("text") ? r["text"] as string : null;
                        if (!string.IsNullOrWhiteSpace(t) && t.Trim().Length >= 4) return t;
                    }
                    catch (Exception ex) { Debug.WriteLine(ex.Message); }
                }
                return WindowsOcr(klein);
            }
            finally { try { File.Delete(klein); } catch (Exception) { } }
        }

        // Handyfotos: Drehung aus EXIF anwenden, auf max. 2400 px verkleinern (Datenvolumen, OCR-Grenze)
        static string VerkleinertesBild(string pfad)
        {
            string ziel = Path.Combine(Path.GetTempPath(), "3ddm-foto-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".jpg");
            using (var fs = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var img = Image.FromStream(fs))
            {
                try
                {
                    if (img.PropertyIdList.Contains(0x0112))
                    {
                        int o = img.GetPropertyItem(0x0112).Value[0];
                        var r = o == 3 ? RotateFlipType.Rotate180FlipNone : o == 6 ? RotateFlipType.Rotate90FlipNone : o == 8 ? RotateFlipType.Rotate270FlipNone : RotateFlipType.RotateNoneFlipNone;
                        img.RotateFlip(r);
                    }
                }
                catch (Exception) { }
                double f = Math.Min(1.0, 2400.0 / Math.Max(img.Width, img.Height));
                int w = Math.Max(1, (int)(img.Width * f)), h = Math.Max(1, (int)(img.Height * f));
                using (var b = new Bitmap(w, h))
                {
                    using (var g = Graphics.FromImage(b)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, w, h); }
                    var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                    b.Save(ziel, enc, ep);
                }
            }
            return ziel;
        }

        // ---------------- eigener Google-Server (Apps Script, siehe server/Code.gs)
        public bool ServerDa { get { return (bib.Einst.ServerUrl ?? "").Trim().StartsWith("https://script.google.com/") && (bib.Einst.ServerKey ?? "").Trim().Length > 0; } }

        public Dictionary<string, object> Server(string ereignis, Dictionary<string, object> daten)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var d = daten == null ? new Dictionary<string, object>() : new Dictionary<string, object>(daten);
            d["event"] = ereignis; d["key"] = (bib.Einst.ServerKey ?? "").Trim();
            var req = (HttpWebRequest)WebRequest.Create(bib.Einst.ServerUrl.Trim());
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 90000; req.AllowAutoRedirect = true;
            var bytes = Encoding.UTF8.GetBytes(Js().Serialize(d));
            using (var st = req.GetRequestStream()) st.Write(bytes, 0, bytes.Length);
            string antwort;
            using (var r = (HttpWebResponse)req.GetResponse()) using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) antwort = sr.ReadToEnd();
            Dictionary<string, object> j;
            try { j = Js().DeserializeObject(antwort) as Dictionary<string, object>; }
            catch (Exception) { throw new Exception("Der Server hat nicht richtig geantwortet – ist die Web-App-Adresse richtig und für „Jeder“ freigegeben?"); }
            if (j == null) throw new Exception("Keine Antwort vom Server.");
            object ok; if (!j.TryGetValue("ok", out ok) || !(ok is bool) || !(bool)ok)
            {
                object fe; j.TryGetValue("error", out fe);
                var ex = new Exception(fe as string ?? "Fehler vom Server.");
                object ab; if (j.TryGetValue("abgelaufen", out ab) && ab is bool && (bool)ab) ex.Data["abgelaufen"] = true;
                throw ex;
            }
            return j;
        }

        const string OcrSkript = @"param($p)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
$null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
$null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
function Await($op, $t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(-1) | Out-Null; $task.Result }
$f = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($p)) ([Windows.Storage.StorageFile])
$s = Await ($f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
$d = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($s)) ([Windows.Graphics.Imaging.BitmapDecoder])
$b = Await ($d.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
$e = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
if ($e -eq $null) { $e = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('en-US')) }
$r = Await ($e.RecognizeAsync($b)) ([Windows.Media.Ocr.OcrResult])
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
foreach ($l in $r.Lines) { [Console]::WriteLine($l.Text) }
";

        static string WindowsOcr(string bild)
        {
            string skript = Path.Combine(Path.GetTempPath(), "3ddm-ocr.ps1");
            File.WriteAllText(skript, OcrSkript, new UTF8Encoding(true));
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + skript + "\" \"" + bild + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                string aus = p.StandardOutput.ReadToEnd();
                string fehler = p.StandardError.ReadToEnd();
                p.WaitForExit(60000);
                if (aus.Trim().Length == 0 && fehler.Trim().Length > 0) throw new Exception("Windows-Texterkennung: " + fehler.Trim().Split('\n')[0]);
                return aus;
            }
        }
    }

    // ------------------------------------------------------------------ Etikett-Text auswerten
    public class EtikettErgebnis
    {
        public string Hersteller, Material, Farbe, Duese, Bett; public double Gewicht;
        public bool Vollstaendig { get { return Hersteller != null && Material != null && Farbe != null; } }
        // zwei Fotos widersprechen sich, wenn ein Wert auf beiden erkannt wurde und verschieden ist
        public bool PasstZu(EtikettErgebnis o)
        {
            Func<string, string, bool> ok = (x, y) => x == null || y == null || string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
            return ok(Hersteller, o.Hersteller) && ok(Material, o.Material) && ok(Farbe, o.Farbe) && (Gewicht <= 0 || o.Gewicht <= 0 || Math.Abs(Gewicht - o.Gewicht) < 1);
        }
    }

    public static class Etikett
    {
        // Druck- und Betttemperatur: „190-230 °C“ (Duese) und „55-65 °C“ (Bett), auch mit Beschriftung (Nozzle/Bed/Düse/Bett)
        static void Temperaturen(string text, EtikettErgebnis r)
        {
            string t = text.Replace('\r', ' ');
            var werte = new List<int[]>();
            foreach (Match m in Regex.Matches(t, @"(?<![\d.,])(\d{2,3})\s*(?:°\s*C|℃|ºC)?\s*(?:-|–|~|bis|to)\s*(\d{2,3})\s*(?:°\s*[CcС]|℃|ºC)|(?<![\d.,])(\d{2,3})\s*(?:°\s*[CcС]|℃|ºC)"))
            {
                int a, b;
                if (m.Groups[1].Success) { a = int.Parse(m.Groups[1].Value); b = int.Parse(m.Groups[2].Value); }
                else { a = b = int.Parse(m.Groups[3].Value); }
                if (a > b) { int x = a; a = b; b = x; }
                werte.Add(new[] { a, b, m.Index });
            }
            // beschriftete Angaben ohne °C: „Nozzle: 200-220“, „Bed 60“
            foreach (Match m in Regex.Matches(t, @"(?i)(nozzle|print(?:ing)?\s*temp\w*|extru\w*|düse|duese|drucktemp\w*|hot\s*end|bed|hot\s*bed|heat\w*\s*bed|plate|bett|platte)\D{0,12}?(\d{2,3})(?:\s*(?:-|–|~)\s*(\d{2,3}))?"))
            {
                int a = int.Parse(m.Groups[2].Value), b = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : a;
                if (a > b) { int x = a; a = b; b = x; }
                bool bett = Regex.IsMatch(m.Groups[1].Value, "(?i)bed|plate|bett|platte");
                if (bett && r.Bett == null && b <= 130 && a >= 20) r.Bett = Bereich(a, b);
                if (!bett && r.Duese == null && a >= 150 && b <= 350) r.Duese = Bereich(a, b);
            }
            foreach (var w in werte)
            {
                if (r.Duese == null && w[0] >= 150 && w[1] <= 350) r.Duese = Bereich(w[0], w[1]);
                else if (r.Bett == null && w[0] >= 20 && w[1] <= 130) r.Bett = Bereich(w[0], w[1]);
            }
        }
        static string Bereich(int a, int b) { return a == b ? a.ToString() : a + "–" + b; }

        static readonly string[] Hersteller = {
            "Anycubic", "Bambu Lab", "Bambu", "Sunlu", "eSun", "Elegoo", "Polymaker", "PolyTerra", "PolyLite", "Prusament", "Geeetech", "Jayo", "Eryone",
            "Kingroon", "Creality", "Hyper", "Overture", "Amazon Basics", "Extrudr", "Das Filament", "Fiberlogy", "Fillamentum", "3DJake", "Azurefilm",
            "Tinmorry", "Kexcelled", "Sovol", "Ziro", "Sakata", "iSANMATE", "R3D", "TTYT3D", "Snapmaker", "Qidi", "Flashforge", "Voxelab", "Inland",
            "Hatchbox", "Duramic", "Paramount", "Formfutura", "colorFabb", "Spectrum", "Rosa3D", "Devil Design", "Filamentive", "Rafflesia", "Comgrow" };
        // Reihenfolge wichtig: spezielle Materialien zuerst
        static readonly string[][] Materialien = {
            new[] { "PLA-CF", @"PLA[\s\-]*CF|PLA\s*CARBON" }, new[] { "PETG-CF", @"PETG[\s\-]*CF" }, new[] { "PLA Silk", @"SILK" },
            new[] { "PLA Matte", @"MATTE|MATT\b" }, new[] { "PLA HS", @"HIGH[\s\-]*SPEED|HS[\s\-]*PLA|PLA[\s\-]*HS|HYPER\s*PLA" },
            new[] { "PLA+", @"PLA\s*\+|PLA[\s\-]*PLUS|PLA\s*PRO" }, new[] { "PETG", @"PETG" }, new[] { "ABS", @"\bABS\b" }, new[] { "ASA", @"\bASA\b" },
            new[] { "TPU", @"\bTPU\b" }, new[] { "PC", @"\bPC\b|POLYCARBONAT" }, new[] { "PA", @"NYLON|\bPA\d*\b" }, new[] { "PLA", @"\bPLA\b" } };
        static readonly string[][] Farben = {
            new[] { "Schwarz", "BLACK|SCHWARZ" }, new[] { "Weiß", "WHITE|WEISS|WEIß" }, new[] { "Grau", "GR[AE]Y|GRAU" }, new[] { "Silber", "SILVER|SILBER" },
            new[] { "Gold", @"\bGOLD" }, new[] { "Rot", @"\bRED\b|\bROT\b" }, new[] { "Blau", "BLUE|BLAU" }, new[] { "Grün", "GREEN|GRÜN|GRUEN" },
            new[] { "Gelb", "YELLOW|GELB" }, new[] { "Orange", "ORANGE" }, new[] { "Lila", "PURPLE|VIOLET|LILA" }, new[] { "Pink", "PINK|ROSA" },
            new[] { "Braun", "BROWN|BRAUN" }, new[] { "Beige", "BEIGE" }, new[] { "Transparent", "TRANSPARENT|CLEAR|NATUR" }, new[] { "Holz", "WOOD|HOLZ" },
            new[] { "Regenbogen", "RAINBOW|REGENBOGEN|MULTI" } };

        public static EtikettErgebnis Auswerten(string text)
        {
            var r = new EtikettErgebnis();
            string t = text.ToUpperInvariant().Replace('\r', ' ').Replace('\n', ' ');
            foreach (string h in Hersteller)
                if (Regex.IsMatch(t, @"(^|[^A-Z])" + Regex.Escape(h.ToUpperInvariant()) + @"($|[^A-Z])")) { r.Hersteller = h == "Bambu" ? "Bambu Lab" : h; break; }
            foreach (var m in Materialien) if (Regex.IsMatch(t, m[1])) { r.Material = m[0]; break; }
            // Farbe: erst nach "COLOR/FARBE:" suchen, sonst irgendwo im Text
            var cm = Regex.Match(t, @"(COLOU?R|FARBE)\s*[:：]?\s*([A-ZÄÖÜ ]{3,25})");
            string bereich = cm.Success ? cm.Groups[2].Value : t;
            foreach (var f in Farben) if (Regex.IsMatch(bereich, f[1])) { r.Farbe = f[0]; break; }
            if (r.Farbe == null && cm.Success) foreach (var f in Farben) if (Regex.IsMatch(t, f[1])) { r.Farbe = f[0]; break; }
            Temperaturen(text, r);
            // Gewicht: 1KG, 1 kg, 250g, 0.5KG
            foreach (Match g in Regex.Matches(t, @"(\d+(?:[.,]\d+)?)\s*(KG|G)\b"))
            {
                double v; if (!double.TryParse(g.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;
                if (g.Groups[2].Value == "KG") v *= 1000;
                if (v >= 200 && v <= 5000) { r.Gewicht = v; break; }
            }
            return r;
        }
    }
}
