using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DruckManager
{
    // Ein Modell im Assistenten mit Vorschlag und Begruendung
    public class AssistentTeil
    {
        public Eintrag E; public int Stueck = 1, Vorgabe; public bool Dabei = true, Gemessen, ZuGross;
        public DruckerStand Drucker; public GeladenesFilament Filament; public bool FilamentFest, DruckerFest;   // Fest = vom Benutzer gewaehlt
        public Profil Profil; public bool ProfilFest; public bool Stuetzen, Rand;
        public string Fehler, Warum = "", Warnung = "";
        public double Auflage;       // Flaeche in mm², die auf dem Bett liegt
        public double SX, SY, SZ;
        public string Einstellungen
        {
            get
            {
                if (Profil == null) return "";
                Func<string, string> w = k => { string v; return Profil.Werte.TryGetValue(k, out v) ? v : "?"; };
                return w("layer_height").Replace('.', ',') + " mm, " + w("wall_loops") + " Wände, " + w("sparse_infill_density").Replace("%", " %") +
                    (Stuetzen ? ", Stützen" : ", ohne Stützen") + (Rand ? ", Haftrand" : "");
            }
        }
    }

    // Ein fertiges Druckprojekt: ein Drucker, ein Filament, eine Schichthoehe
    public class AssistentProjekt
    {
        public DruckerStand Drucker; public GeladenesFilament Filament; public string Schicht;
        public List<AssistentTeil> Teile = new List<AssistentTeil>();
        public string Datei, Fehler, Warnung = "";
        public DateTime Zeit; public int Platten; public double Gramm, Sekunden; public bool Geslict;
        public string Titel { get { return Teile.Count == 1 ? Path.GetFileNameWithoutExtension(Teile[0].E.Datei) : Path.GetFileNameWithoutExtension(Teile[0].E.Datei) + " + " + (Teile.Count - 1) + (Teile.Count == 2 ? " weiteres" : " weitere"); } }
    }

    // Feste Regeln: welcher Drucker, welches Filament, welche Einstellungen
    public static class Assistent
    {
        static bool Enthaelt(string text, params string[] woerter) { return woerter.Any(w => Regex.IsMatch(text, @"(^|[^a-zäöüß])" + Regex.Escape(w) + @"($|[^a-zäöüß])")); }

        // Groesse und Auflageflaeche messen; Fehlertext, wenn die Datei nicht vorbereitet werden kann
        public static void Messe(Bibliothek b, AssistentTeil t)
        {
            string pfad = b.Pfad(t.E);
            if (!File.Exists(pfad)) { t.Fehler = "Datei fehlt"; return; }
            if (t.E.Endung != "STL" && t.E.Endung != "OBJ" && t.E.Endung != "3MF") { t.Fehler = t.E.Endung + " bitte selbst im Slicer öffnen"; return; }
            if (t.E.Endung == "3MF" && Mehrfarbig(pfad)) { t.Fehler = "Mehrfarbig – bitte unter Modelle „Mit Profil im Slicer öffnen“, dann bleiben die Farben"; return; }
            List<float> n = null; try { n = Analyse.LadeNetz(pfad); } catch (Exception) { }
            if (n == null || n.Count < 9) { t.Fehler = "Kein druckbares Modell in der Datei"; return; }
            float x0 = float.MaxValue, y0 = x0, z0 = x0, x1 = float.MinValue, y1 = x1, z1 = x1;
            for (int i = 0; i + 2 < n.Count; i += 3)
            {
                if (n[i] < x0) x0 = n[i]; if (n[i] > x1) x1 = n[i];
                if (n[i + 1] < y0) y0 = n[i + 1]; if (n[i + 1] > y1) y1 = n[i + 1];
                if (n[i + 2] < z0) z0 = n[i + 2]; if (n[i + 2] > z1) z1 = n[i + 2];
            }
            t.SX = x1 - x0; t.SY = y1 - y0; t.SZ = z1 - z0; double f = 0;
            for (int i = 0; i + 8 < n.Count; i += 9)
                if (n[i + 2] < z0 + 0.05f && n[i + 5] < z0 + 0.05f && n[i + 8] < z0 + 0.05f)
                    f += Math.Abs((n[i + 3] - n[i]) * (double)(n[i + 7] - n[i + 1]) - (n[i + 6] - n[i]) * (double)(n[i + 4] - n[i + 1])) / 2;
            t.Auflage = f;
        }

        // Bemalte oder mehreren Filamenten zugeordnete 3MF: beim Neubau gingen die Farben verloren
        static bool Mehrfarbig(string pfad)
        {
            try
            {
                using (var z = ZipFile.OpenRead(pfad))
                    foreach (var en in z.Entries)
                    {
                        string n = en.FullName.Replace('\\', '/').ToLowerInvariant();
                        if (n == "metadata/model_settings.config")
                            using (var r = new StreamReader(en.Open(), Encoding.UTF8))
                            { if (Regex.Matches(r.ReadToEnd(), "key=\"extruder\" value=\"(\\d+)\"").Cast<Match>().Select(m => m.Groups[1].Value).Where(v => v != "0").Distinct().Count() > 1) return true; }
                        else if (n.EndsWith(".model"))
                            using (var r = new StreamReader(en.Open(), Encoding.UTF8, false, 1 << 16))
                            {
                                var buf = new char[1 << 16]; string rest = ""; int k;
                                while ((k = r.Read(buf, 0, buf.Length)) > 0)
                                {
                                    string s = rest + new string(buf, 0, k);
                                    if (s.Contains("paint_color=") || s.Contains("mmu_segmentation=")) return true;
                                    rest = s.Length > 24 ? s.Substring(s.Length - 24) : s;
                                }
                            }
                    }
            }
            catch (Exception) { }
            return false;
        }

        public static bool Passt(AssistentTeil t, DruckerStand d)
        {
            const double r = 16;   // 8 mm Rand je Seite
            return t.SZ <= d.BettZ && t.SX <= d.BettX - r && t.SY <= d.BettY - r;
        }

        // passende Sorte im Filament-Lager; null, wenn keine eindeutig passt
        public static Filament ImLager(Lager lager, GeladenesFilament g)
        {
            if (lager == null) return null;
            Func<string, string> norm = s => Regex.Replace((s ?? "").ToUpperInvariant(), "[^A-Z0-9+]", "").Replace("HIGHSPEED", "HS");
            var c = Farben.Wert(g.Farbe);
            return lager.Filamente.Where(f => norm(f.Material) == norm(g.Material))
                .Select(f => new { f, d = Farbmuster.Erkennen(f.Farbe).Select(x => Farben.Abstand(x, c)).DefaultIfEmpty(999).Min() })
                .Where(x => x.d < 45).OrderBy(x => x.d).ThenBy(x => x.f.Hersteller.ToLowerInvariant().Contains("anycubic") ? 0 : 1).Select(x => x.f).FirstOrDefault();
        }

        static int MaterialPunkte(string m, int art, bool draussen)
        {
            m = m.ToUpperInvariant();
            int p = m.Contains("PVA") || m.Contains("SUPPORT") ? -200 : m.Contains("TPU") || m.Contains("PEBA") ? -80
                : m.Contains("PETG") ? (art == 2 ? 30 : art == 1 ? 10 : 18)
                : m.Contains("ASA") || m.Contains("ABS") ? (art == 2 ? 20 : 2)
                : m.Contains("SILK") ? (art == 2 ? 0 : art == 1 ? 26 : 14)
                : m == "PLA+" ? (art == 2 ? 22 : 26)
                : m.Contains("HIGH SPEED") ? (art == 1 ? 18 : art == 2 ? 10 : 25)
                : m.Contains("PLA") ? (art == 2 ? 12 : art == 1 ? 30 : 28) : -20;
            if (draussen) p += m.Contains("PETG") || m.Contains("ASA") ? 20 : -20;
            return p;
        }

        static readonly string[] Draussen = { "außen", "aussen", "outdoor", "garten", "auto", "kfz", "kennzeichen", "balkon", "fahrrad", "haustür", "haustuer", "briefkasten", "spülmaschine" };

        // Teile eines Satzes: gleiches Projekt oder ein Name beginnt mit dem anderen ("Korb" und "Korb Deckel")
        public static bool Satz(AssistentTeil a, AssistentTeil b)
        {
            if (a == b) return false;
            if (!string.IsNullOrEmpty(a.E.Projekt) && a.E.Projekt == b.E.Projekt) return true;
            string x = Path.GetFileNameWithoutExtension(a.E.Datei).ToLowerInvariant(), y = Path.GetFileNameWithoutExtension(b.E.Datei).ToLowerInvariant();
            if (x.Length > y.Length) { var h = x; x = y; y = h; }
            return x.Length >= 5 && y.StartsWith(x) && (y.Length == x.Length || !char.IsLetterOrDigit(y[x.Length]));
        }

        // Zweck eines Teils: vom Benutzer, aus einem guten Druck oder nach Regel
        static int Art(AssistentTeil t)
        {
            if (t.ProfilFest) return Array.IndexOf(Profil.Alle, t.Profil);
            var gp = t.E.Gut == null ? null : Profil.Alle.FirstOrDefault(x => x.Name == t.E.Gut.Profil);
            bool st; string g; return gp != null ? Array.IndexOf(Profil.Alle, gp) : Profil.Vorschlag(t.E, out st, out g);
        }

        public static void Vorschlagen(List<AssistentTeil> teile, List<DruckerStand> drucker, Lager lager)
        {
            var last = drucker.ToDictionary(d => d, d => 0.0); var genutzt = new HashSet<GeladenesFilament>(); var verbraucht = new Dictionary<GeladenesFilament, double>();
            var aktiv = teile.Where(x => x.Dabei && x.Fehler == null).ToList(); var fertig = new HashSet<AssistentTeil>();
            foreach (var t in aktiv)
            {
                var satz = aktiv.Where(x => x.Fehler == null && Satz(t, x)).ToList();
                t.Warnung = ""; var warum = new List<string>();
                string name = (Path.GetFileNameWithoutExtension(t.E.Datei) + " " + (t.E.Projekt ?? "")).ToLowerInvariant();
                bool st; string grund; int art = Profil.Vorschlag(t.E, out st, out grund);
                // was sich bei diesem Modell bewaehrt hat, geht vor den allgemeinen Regeln
                var gut = t.ProfilFest ? null : t.E.Gut; var gp = gut == null ? null : Profil.Alle.FirstOrDefault(x => x.Name == gut.Profil);
                if (gp != null) art = Array.IndexOf(Profil.Alle, gp);
                // Teile eines Satzes gleich drucken: Funktionsteil geht vor Figur, Figur vor Standard
                int eigen = art; bool angepasst = false;
                if (gp == null && !t.ProfilFest) { var arten = satz.Select(Art).Concat(new[] { art }).ToList(); art = arten.Contains(2) ? 2 : arten.Contains(1) ? 1 : art; angepasst = art != eigen; }
                if (!t.ProfilFest) t.Profil = Profil.Alle[art]; else art = Array.IndexOf(Profil.Alle, t.Profil);
                t.Stuetzen = st = gp != null ? gut.Stuetzen : st;
                if (gp != null) warum.Add("So schon gut geworden (" + gut.Zeit.ToString("dd.MM.yy") + (gut.Male > 1 ? ", " + gut.Male + "-mal" : "") + ")");
                else warum.Add(t.ProfilFest ? "Profil von dir gewählt" : angepasst ? "Profil wie beim zugehörigen Teil" : art == 2 ? "Funktionsteil: 4 Wände für Festigkeit" : art == 1 ? "Figur/Deko: feine Schichten" : "keine besonderen Anforderungen");
                if (st && gp == null) warum.Add(string.Format("{0:0} % Überhang: Stützen", t.E.Ueberhang * 100));

                // Haftrand: hoch und schmal oder sehr kleine Auflage
                double kante = Math.Sqrt(Math.Max(0.01, t.Auflage));
                t.Rand = t.Auflage < 120 || t.SZ > 4 * kante;
                if (gp != null) t.Rand = gut.Rand; else if (t.Rand) warum.Add("wenig Auflage: Haftrand");
                if (!t.Rand && Abschluss.Haftung(t.E.Schlecht)) { t.Rand = true; warum.Add("Haftrand, weil es zuletzt nicht gehalten hat"); }
                if (t.Auflage < 0.02 * t.SX * t.SY && t.SZ > 5) t.Warnung = "Steht fast nur auf Kanten – Lage im Slicer prüfen (Taste F: auf Fläche legen). ";

                if (t.E.Schlecht != null) t.Warnung += "Am " + t.E.Schlecht.Zeit.ToString("dd.MM.") + " nicht geklappt: " + t.E.Schlecht.Grund + " (" + t.E.Schlecht.Material + ", " + (t.E.Schlecht.Profil ?? "").Split(' ')[0] + "). ";
                bool aussen = Enthaelt(name, Draussen);
                string wunsch = Enthaelt(name, "petg") ? "PETG" : Enthaelt(name, "tpu") ? "TPU" : Enthaelt(name, "asa") ? "ASA" : Enthaelt(name, "abs") ? "ABS" : Enthaelt(name, "pla") ? "PLA" : null;
                var farben = Regex.Split(name, "[^a-zäöüß]+").Where(w => w.Length > 2).Where(IstFarbe).SelectMany(w => Farbmuster.Erkennen(w)).ToList();
                int n = t.E.Endung == "3MF" ? 1 : t.E.Platte; double g = t.E.Gramm / n * t.Stueck, h = t.E.Sekunden / n * t.Stueck / 3600.0;

                var moeglich = drucker.Where(d => Passt(t, d)).ToList();
                if (moeglich.Count == 0) { t.ZuGross = true; t.Fehler = string.Format("Zu groß ({0:0} × {1:0} × {2:0} mm)", t.SX, t.SY, t.SZ); continue; }
                if (t.DruckerFest && (!moeglich.Contains(t.Drucker) || t.Drucker.Filamente.Count == 0)) { t.DruckerFest = t.FilamentFest = false; t.Warnung += "Passt nicht auf den gewählten Drucker, neu zugeordnet. "; }
                if (t.FilamentFest && !moeglich.Contains(t.Drucker)) { t.FilamentFest = false; t.Warnung += "Passt nicht auf den gewählten Drucker, neu zugeordnet. "; }
                if (!t.FilamentFest)
                {
                    double best = double.MinValue; bool farbeOk = false;
                    // an ein Teil des Satzes anlehnen: erst was der Benutzer festgelegt hat, dann was schon zugeordnet ist
                    var anker = satz.FirstOrDefault(x => x.FilamentFest) ?? satz.FirstOrDefault(x => x.DruckerFest) ?? satz.FirstOrDefault(x => fertig.Contains(x));
                    if (farben.Count > 0) anker = null;   // eigene Farbe im Namen geht vor
                    var auswahl = t.DruckerFest ? new List<DruckerStand> { t.Drucker } : moeglich;
                    foreach (var d in auswahl) foreach (var f in d.Filamente)
                    {
                        double p = MaterialPunkte(f.Material, art, aussen) - last[d] * 0.8 + (genutzt.Contains(f) ? 3 : 0);
                        bool fo = farben.Any(x => Farben.Abstand(x, Farben.Wert(f.Farbe)) < 60);
                        if (wunsch != null && f.Material.ToUpperInvariant().StartsWith(wunsch)) p += 120;
                        if (fo) p += 40;
                        if (anker != null && anker.Drucker == d) p += (fertig.Contains(anker) || anker.FilamentFest) ? (anker.Filament == f ? 100 : 0) : 100;
                        if (t.E.Gut != null && f.Material == t.E.Gut.Material) p += 60 + (d.Name == t.E.Gut.Drucker ? 8 : 0) + (Farben.Abstand(Farben.Wert(f.Farbe), Farben.Wert(t.E.Gut.Farbe)) < 45 ? 12 : 0);
                        var l = ImLager(lager, f); double v; verbraucht.TryGetValue(f, out v);
                        if (l != null && g > 0 && l.Voll * l.Rollengewicht + l.Angebrochen < g + v) p -= 60;
                        if (p > best) { best = p; t.Drucker = d; t.Filament = f; farbeOk = fo; }
                    }
                    string mat = t.Filament.Material.ToUpperInvariant();
                    bool wieder = t.E.Gut != null && t.Filament.Material == t.E.Gut.Material;
                    if (t.E.Gut != null && !wieder) t.Warnung += "Zuletzt gut mit " + t.E.Gut.Material + ", jetzt " + t.Filament.Material + ". ";
                    warum.Add(wieder ? "wieder " + t.Filament.Material : wunsch != null && mat.StartsWith(wunsch) ? wunsch + " steht im Namen" : mat.Contains("PETG") ? (aussen ? "PETG: hält Wärme und Wetter aus" : "PETG: zäher als PLA") : mat.Contains("PLA") ? "PLA: saubere Oberfläche, einfach zu drucken" : t.Filament.Material);
                    if (anker != null && t.Drucker == anker.Drucker && (t.Filament == anker.Filament || !fertig.Contains(anker))) warum.Add("zusammen mit „" + Path.GetFileNameWithoutExtension(anker.E.Datei) + "“");
                    if (farbeOk) warum.Add("Farbe aus dem Namen");
                    if (t.DruckerFest) warum.Add("Drucker von dir gewählt"); else if (moeglich.Count < drucker.Count) warum.Add("passt nur auf den " + moeglich[0].Name);
                    if (farben.Count > 0 && !farbeOk) t.Warnung += "Die Farbe aus dem Namen ist nicht geladen. ";
                    if (aussen && mat.Contains("PLA")) t.Warnung += "Für draußen wäre PETG besser, ist aber nicht geladen. ";
                    if (wunsch != null && !mat.StartsWith(wunsch)) t.Warnung += wunsch + " ist nicht geladen. ";
                }
                else warum.Add("Filament von dir gewählt");

                fertig.Add(t); genutzt.Add(t.Filament); last[t.Drucker] += h; double alt; verbraucht.TryGetValue(t.Filament, out alt); verbraucht[t.Filament] = alt + g;
                t.Warum = string.Join("; ", warum) + ".";
            }
        }
        static bool IstFarbe(string w) { return Regex.IsMatch(w, "^(schwarz|weiß|weiss|grau|silber|rot|blau|grün|gruen|gelb|orange|lila|rosa|braun|beige|gold|türkis|tuerkis|black|white|gray|grey|silver|red|blue|green|yellow|purple|pink|brown)(e|er|es|en)?$"); }

        public static string Prozess(SlicerDaten s, DruckerStand d, string schicht)
        {
            double h = double.Parse(schicht, CultureInfo.InvariantCulture); string z = h.ToString("0.00", CultureInfo.InvariantCulture) + "mm ";
            // feine Schichten mit dem langsameren „High Quality“-Profil
            foreach (string a in h < 0.15 ? new[] { "High Quality", "Standard" } : new[] { "Standard", "High Quality" })
                if (s.Gibt("process", z + a + " @" + d.System)) return z + a + " @" + d.System;
            throw new Exception("Für " + d.Name + " gibt es im Slicer kein Profil mit " + schicht.Replace('.', ',') + " mm.");
        }

        public static List<AssistentProjekt> Buendeln(IEnumerable<AssistentTeil> teile)
        {
            return teile.Where(t => t.Dabei && t.Fehler == null && t.Filament != null).GroupBy(t => new { t.Drucker, t.Filament, s = t.Profil.Werte["layer_height"] })
                .Select(g => new AssistentProjekt { Drucker = g.Key.Drucker, Filament = g.Key.Filament, Schicht = g.Key.s, Teile = g.ToList() }).ToList();
        }

        // Reicht der Bestand? Leerer Text = alles gut oder unbekannt
        public static string BestandText(Lager lager, AssistentProjekt p, out bool knapp)
        {
            knapp = false; var f = ImLager(lager, p.Filament);
            if (f == null) return "nicht im Lager erfasst";
            double da = f.Voll * f.Rollengewicht + f.Angebrochen;
            if (da < p.Gramm) { knapp = true; return "zu wenig: nur " + Fmt.Gramm(da) + " im Lager"; }
            if (f.Angebrochen > 0 && f.Angebrochen < p.Gramm) { knapp = true; return "offene Rolle hat nur " + Fmt.Gramm(f.Angebrochen); }
            return "reicht (" + Fmt.Gramm(da) + " im Lager)";
        }

        // ---------------- Slicen ohne Fenster mit dem echten Slicer
        public static void Slice(Einstellungen st, AssistentProjekt p)
        {
            string exe = Slicer.Finde(st); if (exe == null) throw new Exception("Der Anycubic Slicer Next wurde nicht gefunden (Einstellungen → Slicer).");
            string arbeit = Path.Combine(Path.GetTempPath(), "3D-Druck-Manager-Assistent", Guid.NewGuid().ToString("N").Substring(0, 8)), aus = Path.Combine(arbeit, "out");
            Directory.CreateDirectory(aus);
            try
            {
                string kurz = Path.Combine(arbeit, "projekt.3mf"); File.Copy(p.Datei, kurz);
                var psi = new ProcessStartInfo(exe, "--arrange 0 --slice 0 --outputdir \"" + aus + "\" \"" + kurz + "\"") { WorkingDirectory = arbeit, UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true };
                var log = new StringBuilder(); int code;
                using (var pr = new Process { StartInfo = psi })
                {
                    DataReceivedEventHandler h = (s, a) => { if (a.Data != null) lock (log) log.AppendLine(a.Data); };
                    pr.OutputDataReceived += h; pr.ErrorDataReceived += h; pr.Start();
                    try { pr.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
                    pr.BeginOutputReadLine(); pr.BeginErrorReadLine();
                    if (!pr.WaitForExit(20 * 60 * 1000)) { try { pr.Kill(); } catch (Exception) { } throw new Exception("Slicen dauerte länger als 20 Minuten."); }
                    pr.WaitForExit(); code = pr.ExitCode;
                }
                var gc = Directory.GetFiles(aus, "*.gcode", SearchOption.AllDirectories); double g = 0, s2 = 0;
                foreach (string x in gc) { double a, b; using (var r = new StreamReader(x, Encoding.UTF8)) Kosten.GcodeInfo(r, out a, out b); g += a; s2 += b; }
                if (gc.Length == 0 || g <= 0)
                {
                    string[] z; lock (log) z = log.ToString().Split('\n');
                    try { File.AppendAllText(Path.Combine(Bibliothek.DatenOrdner, "slicer-fehler-log.txt"), "=== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Assistent: " + p.Titel + " (Exit " + code + ")\r\n" + string.Join("\n", z.Skip(Math.Max(0, z.Length - 40))) + "\r\n", Encoding.UTF8); } catch (Exception) { }
                    string gr = z.Where(l => l.Contains("[error]")).Select(l => l.Substring(l.LastIndexOf(']') + 1).Trim()).LastOrDefault() ?? "";
                    throw new Exception("Der Slicer hat keine Druckdatei erzeugt" + (gr.Length > 0 ? ": " + (gr.Length > 110 ? gr.Substring(0, 110) + " …" : gr) : " (Code " + code + ")"));
                }
                p.Gramm = g; p.Sekunden = s2; p.Zeit = DateTime.Now; p.Geslict = true;
            }
            finally { try { Directory.Delete(arbeit, true); } catch (Exception) { } }
        }
    }

    public static partial class Slicer
    {
        class Lage { public int Teil, Platte; public double X, Y, W, H; }

        // Projekt fuer einen Drucker und ein geladenes Filament; Wände, Fuellung, Stuetzen und Haftrand stehen am einzelnen Modell
        public static void BaueAssistent(Bibliothek b, SlicerDaten sd, AssistentProjekt p, string ordner = null)
        {
            var settings = sd.Projekt(p.Drucker, Assistent.Prozess(sd, p.Drucker, p.Schicht));
            var netze = new List<List<float>>(); var masse = new List<float[]>();
            foreach (var t in p.Teile)
            {
                var n = Analyse.LadeNetz(b.Pfad(t.E)); if (n == null || n.Count < 9) throw new Exception(t.E.Name + " enthält kein Modell.");
                var m = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
                for (int i = 0; i + 2 < n.Count; i += 3) for (int a = 0; a < 3; a++) { if (n[i + a] < m[a]) m[a] = n[i + a]; if (n[i + a] > m[a + 3]) m[a + 3] = n[i + a]; }
                netze.Add(n); masse.Add(m);
            }
            // Reihen auf dem Bett, tiefe Teile zuerst; was nicht mehr passt, kommt auf die naechste Platte
            double bx = p.Drucker.BettX, by = p.Drucker.BettY; const double rand = 8;
            var lagen = new List<Lage>();
            for (int i = 0; i < p.Teile.Count; i++) for (int k = 0; k < p.Teile[i].Stueck; k++) lagen.Add(new Lage { Teil = i, W = masse[i][3] - masse[i][0], H = masse[i][4] - masse[i][1] });
            lagen = lagen.OrderByDescending(l => l.H).ThenBy(l => l.Teil).ToList();
            double x = rand, y = rand, rh = 0; int pl = 0; bool leer = true;
            foreach (var l in lagen)
            {
                double ab = p.Teile[l.Teil].Rand ? 14 : p.Teile[l.Teil].Stuetzen ? 10 : 6;
                if (!leer && x + l.W > bx - rand && x > rand) { x = rand; y += rh; rh = 0; }
                if (!leer && y + l.H > by - rand) { pl++; x = y = rand; rh = 0; }
                l.Platte = pl; l.X = x + l.W / 2; l.Y = y + l.H / 2; x += l.W + ab; rh = Math.Max(rh, l.H + ab); leer = false;
            }
            p.Platten = pl + 1; int sp = (int)Math.Ceiling(Math.Sqrt(p.Platten));
            for (int q = 0; q < p.Platten; q++)
            {
                var g = lagen.Where(l => l.Platte == q).ToList();
                double dx = bx / 2 - (g.Min(l => l.X - l.W / 2) + g.Max(l => l.X + l.W / 2)) / 2 + (q % sp) * bx * 1.2, dy = by / 2 - (g.Min(l => l.Y - l.H / 2) + g.Max(l => l.Y + l.H / 2)) / 2 - (q / sp) * by * 1.2;
                foreach (var l in g) { l.X += dx; l.Y += dy; }
            }

            ordner = ordner ?? Path.Combine(b.Einst.Bibliothek, "_Slicer"); Directory.CreateDirectory(ordner);
            string name = Bibliothek.Sauber(p.Teile.Count == 1 ? p.Titel : "Assistent " + DateTime.Now.ToString("dd.MM. HH-mm") + " " + p.Titel) + " - " + p.Drucker.Name + " " + p.Filament.Text + " " + p.Schicht + " mm";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c.ToString(), "");
            string ziel = Path.Combine(ordner, name + ".3mf"), tmp = ziel + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Schreibe(z, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">\n <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>\n <Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/>\n <Default Extension=\"png\" ContentType=\"image/png\"/>\n <Default Extension=\"gcode\" ContentType=\"text/x.gcode\"/>\n</Types>\n");
                Schreibe(z, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n <Relationship Target=\"/3D/3dmodel.model\" Id=\"rel-1\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n</Relationships>\n");
                string heute = DateTime.Now.ToString("yyyy-MM-dd");
                var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n");
                var haupt = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" xmlns:BambuStudio=\"http://schemas.bambulab.com/package/2021\" xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n");
                haupt.Append(" <metadata name=\"Application\">AnycubicSlicerNext-" + Xml(sd.Version) + "</metadata>\n <metadata name=\"BambuStudio:3mfVersion\">1</metadata>\n <metadata name=\"CreationDate\">" + heute + "</metadata>\n <metadata name=\"ModificationDate\">" + heute + "</metadata>\n <metadata name=\"Title\">" + Xml(p.Titel) + "</metadata>\n <resources>\n");
                var ms = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<config>\n");
                for (int i = 0; i < p.Teile.Count; i++)
                {
                    var m = masse[i]; string op = "3D/Objects/object_" + (i + 1) + ".model";
                    SchreibeNetz(z, op, i + 1, netze[i], (m[0] + m[3]) / 2.0, (m[1] + m[4]) / 2.0, (m[2] + m[5]) / 2.0);
                    rels.Append(" <Relationship Target=\"/" + op + "\" Id=\"rel-" + (i + 1) + "\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n");
                }
                // jede Kopie ist ein eigenes Objekt mit gemeinsamem Netz: so liegt sie sicher auf ihrer Platte
                var build = new StringBuilder(); var asm = new StringBuilder("  <assemble>\n");
                var platten = Enumerable.Range(1, p.Platten).Select(q => new StringBuilder("  <plate>\n    <metadata key=\"plater_id\" value=\"" + q + "\"/>\n    <metadata key=\"plater_name\" value=\"\"/>\n    <metadata key=\"locked\" value=\"false\"/>\n")).ToList();
                for (int k = 0; k < lagen.Count; k++)
                {
                    var l = lagen[k]; var t = p.Teile[l.Teil]; int mesh = l.Teil + 1, obj = p.Teile.Count + 1 + k;
                    haupt.Append("  <object id=\"" + obj + "\" p:UUID=\"" + Uuid(obj, 1) + "\" type=\"model\">\n   <components>\n    <component p:path=\"/3D/Objects/object_" + mesh + ".model\" objectid=\"" + mesh + "\" p:UUID=\"" + Uuid(obj, 2) + "\" transform=\"1 0 0 0 1 0 0 0 1 0 0 0\"/>\n   </components>\n  </object>\n");
                    ms.Append("  <object id=\"" + obj + "\">\n");
                    var werte = new Dictionary<string, string> { { "name", t.E.Name }, { "extruder", p.Filament.Nummer.ToString() } };
                    foreach (var kv in t.Profil.Werte) if (kv.Key != "layer_height") werte[kv.Key] = kv.Value;
                    werte["enable_support"] = t.Stuetzen ? "1" : "0"; if (t.Stuetzen) werte["support_type"] = "tree(auto)";
                    if (t.Rand) { werte["brim_type"] = "outer_only"; werte["brim_width"] = "5"; }
                    foreach (var kv in werte) ms.Append("    <metadata key=\"" + kv.Key + "\" value=\"" + Xml(kv.Value) + "\"/>\n");
                    ms.Append("    <part id=\"" + mesh + "\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"" + Xml(t.E.Name) + "\"/>\n      <metadata key=\"matrix\" value=\"1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1\"/>\n    </part>\n  </object>\n");
                    string tr = "1 0 0 0 1 0 0 0 1 " + F(l.X) + " " + F(l.Y) + " " + F((masse[l.Teil][5] - masse[l.Teil][2]) / 2.0);
                    build.Append("  <item objectid=\"" + obj + "\" p:UUID=\"" + Uuid(obj, 3) + "\" transform=\"" + tr + "\" printable=\"1\"/>\n");
                    platten[l.Platte].Append("    <model_instance>\n      <metadata key=\"object_id\" value=\"" + obj + "\"/>\n      <metadata key=\"instance_id\" value=\"0\"/>\n      <metadata key=\"identify_id\" value=\"" + (100 + k) + "\"/>\n    </model_instance>\n");
                    asm.Append("   <assemble_item object_id=\"" + obj + "\" instance_id=\"0\" transform=\"" + tr + "\" offset=\"0 0 0\" />\n");
                }
                haupt.Append(" </resources>\n <build p:UUID=\"" + Uuid(9999, 9) + "\">\n").Append(build);
                haupt.Append(" </build>\n</model>\n"); rels.Append("</Relationships>\n");
                foreach (var q in platten) ms.Append(q).Append("  </plate>\n");
                ms.Append(asm).Append("  </assemble>\n</config>\n");
                Schreibe(z, "3D/3dmodel.model", haupt.ToString()); Schreibe(z, "3D/_rels/3dmodel.model.rels", rels.ToString());
                Schreibe(z, "Metadata/model_settings.config", ms.ToString()); Schreibe(z, "Metadata/project_settings.config", Js().Serialize(settings));
            }
            if (File.Exists(ziel)) File.Delete(ziel);
            File.Move(tmp, ziel); p.Datei = ziel;
        }
    }
}
