using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    // Einstellungen, mit denen ein Modell gut geworden ist, und der letzte Fehlschlag
    public class Bewaehrt
    {
        public string Drucker { get; set; }
        public string Material { get; set; }
        public string Farbe { get; set; }
        public string Profil { get; set; }
        public bool Stuetzen { get; set; }
        public bool Rand { get; set; }
        public DateTime Zeit { get; set; }
        public int Male { get; set; }
    }
    public class Fehlschlag
    {
        public string Material { get; set; }
        public string Profil { get; set; }
        public string Grund { get; set; }
        public DateTime Zeit { get; set; }
    }

    // Vorbereitetes Druckprojekt, das noch nicht abgehakt ist (bleibt ueber einen Neustart erhalten)
    public class OffenerDruck
    {
        public string Datei { get; set; }
        public string Drucker { get; set; }
        public int Nummer { get; set; }
        public string Preset { get; set; }
        public string Material { get; set; }
        public string Farbe { get; set; }
        public string Platz { get; set; }
        public string Schicht { get; set; }
        public int Platten { get; set; }
        public double Gramm { get; set; }
        public double Sekunden { get; set; }
        public DateTime Zeit { get; set; }
        public List<OffenesTeil> Teile { get; set; }

        public static OffenerDruck Von(AssistentProjekt p)
        {
            return new OffenerDruck { Datei = p.Datei, Drucker = p.Drucker.Name, Nummer = p.Filament.Nummer, Preset = p.Filament.Preset, Material = p.Filament.Material, Farbe = p.Filament.Farbe, Platz = p.Filament.Platz,
                Schicht = p.Schicht, Platten = p.Platten, Gramm = p.Gramm, Sekunden = p.Sekunden, Zeit = p.Zeit,
                Teile = p.Teile.Select(t => new OffenesTeil { Datei = t.E.Datei, Stueck = t.Stueck, Profil = t.Profil.Name, Stuetzen = t.Stuetzen, Rand = t.Rand }).ToList() };
        }

        // null, wenn keines der Modelle mehr in der Sammlung ist
        public AssistentProjekt AlsProjekt(Bibliothek bib)
        {
            var p = new AssistentProjekt { Datei = Datei, Schicht = Schicht, Platten = Platten, Gramm = Gramm, Sekunden = Sekunden, Zeit = Zeit, Geslict = true,
                Drucker = new DruckerStand { Name = Drucker }, Filament = new GeladenesFilament { Nummer = Nummer, Preset = Preset, Material = Material ?? "", Farbe = Farbe, Platz = Platz ?? "" } };
            foreach (var t in Teile ?? new List<OffenesTeil>())
            {
                Eintrag e; lock (bib.Sperre) e = bib.Eintraege.FirstOrDefault(x => string.Equals(x.Datei, t.Datei, StringComparison.OrdinalIgnoreCase));
                if (e != null) p.Teile.Add(new AssistentTeil { E = e, Stueck = t.Stueck, Profil = DruckManager.Profil.Alle.FirstOrDefault(x => x.Name == t.Profil) ?? DruckManager.Profil.Alle[0], Stuetzen = t.Stuetzen, Rand = t.Rand });
            }
            return p.Teile.Count > 0 ? p : null;
        }
    }
    public class OffenesTeil
    {
        public string Datei { get; set; }
        public int Stueck { get; set; }
        public string Profil { get; set; }
        public bool Stuetzen { get; set; }
        public bool Rand { get; set; }
    }

    // Druck abhaken: Filament, Historie, Warteschlange, Gelerntes
    public static class Abschluss
    {
        public static readonly string[] Gruende = { "Ecken hochgezogen", "Nicht am Bett gehaftet", "Oberfläche unsauber, Fäden", "Stützen schlecht", "Teil zu schwach", "Filament leer oder verheddert", "Etwas anderes" };

        // Anteil je Modell am Projekt, geschaetzt nach Gewicht
        static double[] Anteile(AssistentProjekt p)
        {
            var g = p.Teile.Select(t => t.E.Gramm > 0 ? t.E.Gramm / Teiler(t.E) * t.Stueck : 0).ToArray();
            if (g.Any(x => x <= 0)) g = p.Teile.Select(t => (double)t.Stueck).ToArray();
            double s = g.Sum(); return g.Select(x => s > 0 ? x / s : 1.0 / g.Length).ToArray();
        }
        static int Teiler(Eintrag e) { return e.Endung == "3MF" ? 1 : e.Platte; }

        public static void Gelungen(Bibliothek bib, Lager lager, AssistentProjekt p, Filament sorte, double gramm, bool merken)
        {
            if (sorte != null) { sorte.Verbrauche(gramm); lager.LetzteSorte = sorte.Name; }
            var a = Anteile(p); double selbst = Preis.Rechne(gramm, p.Sekunden, bib.Einst).Selbstkosten;
            for (int i = 0; i < p.Teile.Count; i++)
            {
                var t = p.Teile[i]; var pr = Preis.Fuer(t.E, bib.Einst);
                lager.Drucke.Add(new Druck { Zeit = DateTime.Now, Datei = t.E.Datei, Name = t.E.Name, Stueck = t.Stueck, Gramm = gramm * a[i], Sekunden = p.Sekunden * a[i], Sorte = sorte != null ? sorte.Name : p.Filament.Text,
                    Drucker = p.Drucker.Name, Kosten = selbst * a[i], Verkauf = t.E.Quelle > 0 ? pr.Verkauf * t.Stueck * (t.E.Endung == "3MF" ? t.E.Platte : 1) : 0 });
                // Warteschlange zaehlt Drucke, der Assistent einzelne Teile
                var v = lager.Warteschlange.FirstOrDefault(x => string.Equals(x.Datei, t.E.Datei, StringComparison.OrdinalIgnoreCase));
                if (v != null) { int n = Teiler(t.E), rest = v.Stueck * n - t.Stueck; if (rest <= 0) lager.Warteschlange.Remove(v); else v.Stueck = (rest + n - 1) / n; }
                if (!merken) continue;
                var alt = t.E.Gut; bool gleich = alt != null && alt.Material == p.Filament.Material && alt.Profil == t.Profil.Name && alt.Stuetzen == t.Stuetzen && alt.Rand == t.Rand;
                t.E.Gut = new Bewaehrt { Drucker = p.Drucker.Name, Material = p.Filament.Material, Farbe = p.Filament.Farbe, Profil = t.Profil.Name, Stuetzen = t.Stuetzen, Rand = t.Rand, Zeit = DateTime.Now, Male = gleich ? alt.Male + 1 : 1 };
                t.E.Schlecht = null;
            }
            lager.LetzterDrucker = p.Drucker.Name;
        }

        // Auftrag bleibt stehen; Filament und Druckzeit zaehlen trotzdem
        public static void Misslungen(Bibliothek bib, Lager lager, AssistentProjekt p, Filament sorte, double gramm, string grund)
        {
            if (sorte != null) { sorte.Verbrauche(gramm); lager.LetzteSorte = sorte.Name; }
            double teil = p.Gramm > 0 ? Math.Min(1, gramm / p.Gramm) : 0, s = p.Sekunden * teil;
            lager.Drucke.Add(new Druck { Zeit = DateTime.Now, Datei = p.Teile[0].E.Datei, Name = "Fehldruck: " + p.Titel, Stueck = 0, Gramm = gramm, Sekunden = s, Sorte = sorte != null ? sorte.Name : p.Filament.Text,
                Drucker = p.Drucker.Name, Kosten = gramm > 0 || s > 0 ? Preis.Rechne(gramm, s, bib.Einst).Selbstkosten : 0, Verkauf = 0 });
            // leere Rolle sagt nichts ueber die Einstellungen
            if (!grund.StartsWith("Filament")) foreach (var t in p.Teile) t.E.Schlecht = new Fehlschlag { Material = p.Filament.Material, Profil = t.Profil.Name, Grund = grund, Zeit = DateTime.Now };
            lager.LetzterDrucker = p.Drucker.Name;
        }

        public static bool Haftung(Fehlschlag f) { return f != null && (f.Grund == Gruende[0] || f.Grund == Gruende[1]); }

        // Fenster fuer beide Faelle; true = gebucht
        public static bool Dialog(IWin32Window owner, Bibliothek bib, Lager lager, AssistentProjekt p, bool gut, out Filament sorte)
        {
            sorte = null;
            using (var f = new Form { Text = gut ? "Gedruckt" : "Hat nicht geklappt", ClientSize = new Size(520, gut ? 268 : 300), FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Design.Schrift(9.75f), BackColor = Design.Flaeche })
            {
                Func<string, int, Label> lab = (t, y) => { var l = new Label { Text = t, Left = 20, Top = y, Width = 480, Height = 20, ForeColor = Design.Leise, UseMnemonic = false, AutoEllipsis = true }; f.Controls.Add(l); return l; };
                f.Controls.Add(new Label { Text = p.Titel + (p.Platten > 1 ? "  (alle " + p.Platten + " Platten)" : ""), Left = 20, Top = 16, Width = 480, Height = 24, Font = Design.Fett(12f), ForeColor = Design.Text, UseMnemonic = false, AutoEllipsis = true });
                lab(p.Drucker.Name + " · " + p.Filament.Text + " · " + Fmt.Zeit(p.Sekunden), 42);
                lab("Filament im Lager abziehen von", 76);
                var cb = new ComboBox { Left = 20, Top = 98, Width = 370, DropDownStyle = ComboBoxStyle.DropDownList };
                cb.Items.Add("– nichts abziehen –"); foreach (var x in lager.Filamente) cb.Items.Add(x.Name + "  (" + x.Bestand + ")");
                var vor = Assistent.ImLager(lager, p.Filament); cb.SelectedIndex = vor != null ? lager.Filamente.IndexOf(vor) + 1 : 0;
                var n = new NumericUpDown { Left = 400, Top = 98, Width = 80, Minimum = 0, Maximum = 100000, TextAlign = HorizontalAlignment.Right, Value = (decimal)Math.Round(p.Gramm * (gut ? 1 : 0.5)) };
                f.Controls.Add(cb); f.Controls.Add(n); f.Controls.Add(new Label { Text = "g", Left = 484, Top = 101, Width = 20 });
                CheckBox cm = null; ComboBox cg = null; int yk;
                if (gut)
                {
                    cm = new CheckBox { Left = 20, Top = 142, Width = 480, Height = 24, Text = "Druck ist gut geworden: Filament und Einstellungen merken", Checked = true };
                    f.Controls.Add(cm); var h = lab("Beim nächsten Mal schlägt der Assistent genau das wieder vor. Änderungen, die du selbst im Slicer gemacht hast, kennt er nicht.", 168); h.Height = 38; yk = 218;
                }
                else
                {
                    lab("Wie weit kam der Druck? Trage rechts oben ein, wie viel Gramm verbraucht sind (ganz: " + Fmt.Gramm(p.Gramm) + ").", 132).Height = 38;
                    lab("Was war das Problem?", 176);
                    cg = new ComboBox { Left = 20, Top = 198, Width = 370, DropDownStyle = ComboBoxStyle.DropDownList }; cg.Items.AddRange(Gruende); cg.SelectedIndex = 0; f.Controls.Add(cg); yk = 250;
                }
                var ok = new Button { Text = gut ? "✓  Gedruckt" : "Fehldruck buchen", Left = 236, Top = yk, Width = 150, Height = 34, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 394, Top = yk, Width = 106, Height = 34, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false); f.Controls.Add(ok); f.Controls.Add(ab); f.AcceptButton = ok; f.CancelButton = ab;
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                sorte = cb.SelectedIndex > 0 ? lager.Filamente[cb.SelectedIndex - 1] : null;
                if (gut) Gelungen(bib, lager, p, sorte, (double)n.Value, cm.Checked); else Misslungen(bib, lager, p, sorte, (double)n.Value, (string)cg.SelectedItem);
                if (sorte != null) lager.Filamente.ResetItem(cb.SelectedIndex - 1);
                return true;
            }
        }
    }

    // Wann kann ein Auftrag fertig sein? Warteschlange zuerst, dann der neue Auftrag, verteilt auf beide Drucker
    public class Liefertermin
    {
        public int Tage; public double StundenVorher, StundenAuftrag; public int Unbekannt;

        public static Liefertermin Rechne(Bibliothek bib, Lager lager, IEnumerable<KeyValuePair<Eintrag, int>> auftrag, bool ausSchlange = false)
        {
            auftrag = auftrag.ToList();
            var r = new Liefertermin(); var last = new double[Wartung.DruckerListe.Length]; double ende = 0;
            Func<double, double> drucken = sek => { int i = Array.IndexOf(last, last.Min()); last[i] += sek; return last[i]; };
            foreach (var v in lager.Warteschlange)
            {
                Eintrag e; lock (bib.Sperre) e = bib.Eintraege.FirstOrDefault(x => string.Equals(x.Datei, v.Datei, StringComparison.OrdinalIgnoreCase));
                if (e == null) continue;
                if (e.Sekunden <= 0) { r.Unbekannt++; continue; }
                // Angebot aus der Warteschlange: dieselben Drucke nicht doppelt zaehlen
                int n = v.Stueck - (ausSchlange ? auftrag.Where(x => x.Key == e).Sum(x => Preis.Drucke(e, Math.Max(1, x.Value))) : 0); if (n <= 0) continue;
                for (int i = 0; i < Math.Min(500, n); i++) drucken(e.Sekunden);
                r.StundenVorher += e.Sekunden * n / 3600;
            }
            foreach (var kv in auftrag)
            {
                if (kv.Key == null) continue;
                if (kv.Key.Sekunden <= 0) { r.Unbekannt++; continue; }
                int n = Math.Min(500, Preis.Drucke(kv.Key, Math.Max(1, kv.Value)));
                for (int i = 0; i < n; i++) ende = Math.Max(ende, drucken(kv.Key.Sekunden));
                r.StundenAuftrag += kv.Key.Sekunden * n / 3600;
            }
            double std = Math.Max(1, Math.Min(24, bib.Einst.DruckStdTag));
            r.Tage = ende > 0 ? (int)Math.Ceiling(ende / 3600 / std - 1e-9) + (int)Math.Max(0, bib.Einst.TerminPuffer) : 0;
            return r;
        }

        public string Erklaerung(Einstellungen st)
        {
            if (Tage == 0) return Unbekannt > 0 ? "Keine Druckzeit bekannt, bitte selbst eintragen." : "Kein Modell im Angebot.";
            return "Vorher in der Warteschlange " + Fmt.Zeit(StundenVorher * 3600) + ", dieser Auftrag " + Fmt.Zeit(StundenAuftrag * 3600) + ", " + st.DruckStdTag.ToString("0.#", new CultureInfo("de-DE")) + " h am Tag, " + (int)st.TerminPuffer + (st.TerminPuffer == 1 ? " Tag" : " Tage") + " Puffer" + (Unbekannt > 0 ? ". " + Unbekannt + " Modell(e) ohne Druckzeit fehlen" : "") + ".";
        }

        // gespeichert wird "tage:4" oder "datum:2026-12-30"
        public static DateTime Datum(int tage) { var d = DateTime.Today.AddDays(tage); return d.DayOfWeek == DayOfWeek.Sunday ? d.AddDays(1) : d; }
        public static int TageAus(string t) { int n; return (t ?? "").StartsWith("tage:") && int.TryParse(t.Substring(5), out n) ? n : 0; }
        public static DateTime DatumAus(string t) { DateTime d; return (t ?? "").StartsWith("datum:") && DateTime.TryParseExact(t.Substring(6), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue; }
        public static string Satz(AngebotDaten a)
        {
            int n = TageAus(a.Termin); var d = DatumAus(a.Termin);
            if (n > 0) return "voraussichtlich innerhalb von " + n + (n == 1 ? " Tag" : " Tagen") + " nach " + ((a.Zahlung ?? "").StartsWith("Vorkasse") ? "Zahlungseingang" : "Ihrer Zusage");
            return d > DateTime.MinValue ? "voraussichtlich bis zum " + d.ToString("dd.MM.yyyy") : "";
        }
    }
}
