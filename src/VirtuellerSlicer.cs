using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DruckManager
{
    // Hintergrund-Slicer: Dateien ohne eigene Kobra-X-Werte werden ohne Fenster mit dem echten
    // Anycubic Slicer Next (Kommandozeile) und dem vorgeschlagenen Profil geslict.
    // Gewicht und Druckzeit kommen dann aus dem erzeugten G-Code (Quelle 4).
    public partial class Bibliothek
    {
        Thread virtuellThread;
        readonly AutoResetEvent virtuellSignal = new AutoResetEvent(false);
        Eintrag virtuellVorrang;
        public volatile string VirtuellStatus = "";

        static string VirtuellOrdner { get { return Path.Combine(Path.GetTempPath(), "3D-Druck-Manager-Slicen"); } }

        void VirtuellStarten()
        {
            if (virtuellThread != null) return;
            virtuellThread = new Thread(VirtuellArbeit);
            virtuellThread.IsBackground = true;
            virtuellThread.Priority = ThreadPriority.Lowest;
            virtuellThread.Start();
        }

        // Datei, die der Benutzer gerade ansieht, als naechste slicen
        public void VirtuellVorziehen(Eintrag e)
        {
            if (e == null || !BrauchtVirtuell(e)) return;
            virtuellVorrang = e;
            virtuellSignal.Set();
        }

        public bool BrauchtVirtuell(Eintrag e)
        {
            if (e == null || !e.Analysiert || !string.IsNullOrEmpty(e.Virtuell)) return false;
            string x = e.Endung;
            if (x == "STL" || x == "OBJ") return e.Quelle == 0 || e.Quelle == 2;
            if (x == "3MF") return e.Quelle == 0 || e.Quelle == 1 || e.Quelle == 2 || e.Quelle == 4;   // auch Werte vom Ersteller (anderer Drucker/Profil)
            return false;
        }

        public int VirtuellOffen()
        {
            lock (Sperre) return Eintraege.Count(BrauchtVirtuell);
        }

        void VirtuellArbeit()
        {
            Thread.Sleep(20000);   // Programmstart nicht ausbremsen
            // fehlgeschlagene Dateien nur dann erneut versuchen, wenn sich der Slicer geaendert hat (neue Version)
            string slVer = SlicerVersion();
            if (slVer != (Einst.FehlerSlicerVersion ?? ""))
            {
                lock (Sperre) foreach (var x in Eintraege) if ((x.Virtuell ?? "").StartsWith("Fehler: Slicer hat keinen G-Code erzeugt")) x.Virtuell = "";
                Einst.FehlerSlicerVersion = slVer;
                try { SpeichereEinst(); } catch (Exception) { }
            }
            if (!Einst.Grob1193)
            {
                // ersatzweise nur als Modelle geslicte Projekte einmal neu rechnen, damit der Grund festgehalten wird
                lock (Sperre) foreach (var x in Eintraege) if (x.Quelle == 4 && (x.Virtuell ?? "").Contains("nur Modelle") && !x.Virtuell.Contains("Projekt:")) x.Virtuell = "";
                Einst.Grob1193 = true; SpeichereEinst();
            }
            if (!Einst.Eigene171)
            {
                // bis 1.7.0 wurden eigene Kobra-X-Projekte mit dem vorgeschlagenen Profil statt mit ihren eigenen Einstellungen geslict
                List<Eintrag> l; lock (Sperre) l = Eintraege.Where(x => x.Quelle == 4 && x.Endung == "3MF" && !(x.Virtuell ?? "").Contains("nur Modelle")).ToList();
                foreach (var x in l)
                {
                    try
                    {
                        var st = Slicer.LeseSettings(Pfad(x)); object pm = null;
                        if (st != null) st.TryGetValue("printer_model", out pm);
                        if (pm != null && pm.ToString().ToLowerInvariant().Contains("kobra x")) lock (Sperre) x.Virtuell = "";
                    }
                    catch (Exception) { }
                }
                Einst.Eigene171 = true;
                try { SpeichereEinst(); } catch (Exception) { }
            }
            int erledigt = 0;
            while (laeuft)
            {
                Eintrag e = null; string warum = "";
                try
                {
                    if (Einst.VirtuellAus) warum = "ausgeschaltet";
                    else if (Slicer.Finde(Einst) == null) warum = "Anycubic Slicer Next nicht gefunden";
                    else if (SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline) warum = "pausiert (Akkubetrieb)";
                    else if (SlicerGeoeffnet()) warum = "pausiert (Slicer ist geöffnet)";
                    else
                    {
                        bool analyseLaeuft;
                        lock (Sperre) analyseLaeuft = Eintraege.Any(x => !x.Analysiert);
                        if (analyseLaeuft) warum = "wartet auf Auswertung";
                        else
                        {
                            var v = virtuellVorrang; virtuellVorrang = null;
                            lock (Sperre)
                            {
                                if (v != null && Eintraege.Contains(v) && BrauchtVirtuell(v)) e = v;
                                else e = Eintraege.Where(BrauchtVirtuell).OrderByDescending(x => x.Hinzu).FirstOrDefault();
                            }
                        }
                    }
                }
                catch (Exception) { }

                if (e == null)
                {
                    VirtuellStatus = warum;
                    if (erledigt > 0 && warum == "") { Melde("Hintergrund-Slicer: alle Preise berechnet (" + erledigt + " Dateien)"); erledigt = 0; }
                    virtuellSignal.WaitOne(warum == "" ? 60000 : 30000);
                    continue;
                }

                int rest = VirtuellOffen();
                VirtuellStatus = "slict " + e.Name + " (noch " + rest + ")";
                Melde("Hintergrund-Slicer: " + e.Name + " … noch " + rest);
                string ergebnis;
                try { ergebnis = SliceEinen(e); }
                catch (Exception ex) { ergebnis = "Fehler: " + ex.Message; }
                if (ergebnis.StartsWith("Fehler") && ergebnis.Contains("Vorlage"))
                {
                    // ohne Kobra-X-Vorlage geht nichts – nicht als Fehler der Datei merken, spaeter erneut versuchen
                    VirtuellStatus = "keine Kobra-X-Vorlage";
                    Melde("Hintergrund-Slicer: keine Kobra-X-Vorlage – bitte ein Kobra-X-Projekt (.3mf) aus dem Slicer in die Sammlung legen");
                    virtuellSignal.WaitOne(10 * 60000);
                    continue;
                }
                lock (Sperre) e.Virtuell = ergebnis.Length > 200 ? ergebnis.Substring(0, 200) : ergebnis;
                if (!ergebnis.StartsWith("Fehler")) erledigt++;
                Speichern(); Feuer();
                Thread.Sleep(1500);
            }
        }

        // laeuft der Anycubic Slicer gerade sichtbar (vom Benutzer geoeffnet)?
        static bool SlicerGeoeffnet()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("AnycubicSlicerNext"))
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero) return true; }
                    catch (Exception) { }
                    finally { p.Dispose(); }
                }
            }
            catch (Exception) { }
            return false;
        }

        string SlicerVersion()
        {
            try
            {
                string exe = Slicer.Finde(Einst);
                if (exe == null) return "";
                var fi = new FileInfo(exe);
                var vi = FileVersionInfo.GetVersionInfo(exe);
                return (vi.FileVersion ?? "") + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
            }
            catch (Exception) { return ""; }
        }

        // ein Eintrag: Projekt mit Kobra-X-Vorlage + Profil bauen, per Kommandozeile slicen, G-Code auswerten
        string eigenerFehler;
        string SliceEinen(Eintrag e)
        {
            eigenerFehler = null;
            string quelle = Pfad(e);
            if (!File.Exists(quelle)) return "Fehler: Datei fehlt";
            long laengeVorher = new FileInfo(quelle).Length;

            // schon fuer den Kobra X geslicte 3MF (z. B. eigene Projekte) behalten ihre echten Werte
            if (e.Endung == "3MF" && e.Quelle == 1)
            {
                var st = Slicer.LeseSettings(quelle);
                object pm = null;
                if (st != null) st.TryGetValue("printer_model", out pm);
                if (pm != null && pm.ToString().ToLowerInvariant().Contains("kobra x")) return "eigene Kobra-X-Werte";
            }

            // eigenes Kobra-X-Projekt ohne Slicer-Ergebnis: genau mit den im Projekt gespeicherten Einstellungen slicen
            if (e.Endung == "3MF" && Slicer.HatSlicerDaten(quelle))
            {
                var st = Slicer.LeseSettings(quelle);
                object pm = null;
                if (st != null) st.TryGetValue("printer_model", out pm);
                if (pm != null && pm.ToString().ToLowerInvariant().Contains("kobra x"))
                {
                    string eigen = Versuch(e, quelle, laengeVorher, null, false, true);
                    if (!eigen.StartsWith("Fehler")) return eigen;
                    eigenerFehler = eigen.Substring(7).Trim();
                }
            }

            bool stuetzen; string grund;
            int pi = Profil.Vorschlag(e, out stuetzen, out grund);
            var profil = Profil.Alle[Math.Max(0, Math.Min(pi, Profil.Alle.Length - 1))];

            string ergebnis = Versuch(e, quelle, laengeVorher, profil, stuetzen, e.Endung == "3MF" && Slicer.HatSlicerDaten(quelle));
            // 3MF mit Einstellungen des Erstellers klappt nicht immer -> nur die Modelle mit der Kobra-X-Vorlage slicen
            if (ergebnis.StartsWith("Fehler") && e.Endung == "3MF" && Slicer.HatSlicerDaten(quelle) && !ergebnis.Contains("Vorlage"))
            {
                if (string.IsNullOrEmpty(eigenerFehler)) eigenerFehler = ergebnis.Substring(7).Trim();
                string zweiter = Versuch(e, quelle, laengeVorher, profil, stuetzen, false);
                if (!zweiter.StartsWith("Fehler")) return zweiter + " (nur Modelle" + (string.IsNullOrEmpty(eigenerFehler) ? "" : "; Projekt: " + eigenerFehler) + ")";
            }
            return ergebnis;
        }

        string Versuch(Eintrag e, string quelle, long laengeVorher, Profil profil, bool stuetzen, bool mitDateiEinstellungen)
        {
            string arbeit = Path.Combine(VirtuellOrdner, Guid.NewGuid().ToString("N").Substring(0, 8));
            string aus = Path.Combine(arbeit, "out");
            Directory.CreateDirectory(aus);
            try
            {
                string hinweis = "", projekt;
                if (profil == null)
                {
                    projekt = Path.Combine(arbeit, "eigen.3mf");
                    File.Copy(quelle, projekt);
                }
                else if (mitDateiEinstellungen)
                    projekt = Slicer.ProfilIn3mf(this, e, profil, stuetzen, out hinweis, arbeit);
                else
                    projekt = Slicer.BaueProjekt(this, new List<Eintrag> { e }, profil, stuetzen, Path.GetFileNameWithoutExtension(e.Datei), out hinweis, arbeit);

                // einfacher Name ohne Sonderzeichen fuer die Kommandozeile
                string kurz = Path.Combine(arbeit, "projekt.3mf");
                File.Move(projekt, kurz);

                string exe = Slicer.Finde(Einst);
                var psi = new ProcessStartInfo(exe, "--slice 0 --outputdir \"" + aus + "\" \"" + kurz + "\"");
                psi.WorkingDirectory = arbeit;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                var log = new StringBuilder();
                int exitCode = 0;
                using (var p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, a) => { if (a.Data != null) lock (log) log.AppendLine(a.Data); };
                    p.ErrorDataReceived += (s, a) => { if (a.Data != null) lock (log) log.AppendLine(a.Data); };
                    p.Start();
                    try { p.PriorityClass = ProcessPriorityClass.Idle; } catch (Exception) { }
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(20 * 60 * 1000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        return "Fehler: Slicen dauerte länger als 20 Minuten";
                    }
                    p.WaitForExit();
                    try { exitCode = p.ExitCode; } catch (Exception) { }
                }

                var gcodes = Directory.GetFiles(aus, "*.gcode", SearchOption.AllDirectories);
                double gramm = 0, sek = 0;
                foreach (string g in gcodes)
                {
                    double a, b;
                    using (var r = new StreamReader(g, Encoding.UTF8)) Kosten.GcodeInfo(r, out a, out b);
                    gramm += a; sek += b;
                }
                if (gcodes.Length == 0)
                {
                    // Protokoll fuer die Fehlersuche: letzte Zeilen der Slicer-Ausgabe
                    try
                    {
                        string lp = Path.Combine(DatenOrdner, "slicer-fehler-log.txt");
                        var fi = new FileInfo(lp); if (fi.Exists && fi.Length > 400000) fi.Delete();
                        string[] zl; lock (log) zl = log.ToString().Split('\n');
                        File.AppendAllText(lp, "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + e.Datei + "  (" + (profil == null ? "eigene Einstellungen" : profil.Name + (mitDateiEinstellungen ? " + Datei-Einstellungen" : " nur Modelle")) + ", Exit " + exitCode + ")\r\n" +
                            string.Join("\n", zl.Skip(Math.Max(0, zl.Length - 40))) + "\r\n", Encoding.UTF8);
                    }
                    catch (Exception) { }
                    if (hinweis.Contains("größer als das Druckbett")) return "Fehler: größer als das Druckbett";
                    string grund = "";
                    lock (log)
                        foreach (string z in log.ToString().Split('\n'))
                            if (z.Contains("[error]") && !z.Contains("calc_exclude_triangles") && !z.Contains("create it")) grund = z.Substring(z.LastIndexOf(']') + 1).Trim();
                    if (grund.Contains("::")) grund = grund.Substring(grund.LastIndexOf("::") + 2);
                    if (grund.Length > 90) grund = grund.Substring(0, 90) + " …";
                    if (grund.Length == 0 && exitCode < 0) grund = "Slicer abgestürzt (Code " + exitCode + ")";
                    return "Fehler: Slicer hat keinen G-Code erzeugt" + (grund.Length > 0 ? " – " + grund : "");
                }
                if (gramm <= 0) return "Fehler: kein Gewicht im G-Code";

                // inzwischen geaendert oder geloescht? dann verwerfen
                if (!File.Exists(quelle) || new FileInfo(quelle).Length != laengeVorher) return "";
                lock (Sperre)
                {
                    if (!Eintraege.Contains(e)) return "";
                    e.Gramm = Math.Round(gramm, 2);
                    e.Sekunden = Math.Round(sek);
                    e.Quelle = 4;
                }
                return profil == null ? "eigene Projekteinstellungen" : profil.Name.Split(' ')[0] + (stuetzen ? " mit Stützen" : "");
            }
            finally
            {
                try { Directory.Delete(arbeit, true); } catch (Exception) { }
            }
        }
    }
}
