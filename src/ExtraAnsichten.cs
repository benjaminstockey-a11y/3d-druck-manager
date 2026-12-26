using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    // Grundgeruest fuer die Zusatz-Seiten: Titel, Kennzahl-Karten, Knopfleiste, Inhalt
    public abstract class SeitenAnsicht : Panel
    {
        protected readonly Label titel, unter;
        protected readonly FlowLayoutPanel kennzahlen, knoepfe;
        protected readonly Panel inhalt;

        protected SeitenAnsicht(string ueberschrift)
        {
            Dock = DockStyle.Fill; BackColor = Design.Grund; Padding = new Padding(24, 18, 24, 18);
            var kopf = new Panel { Dock = DockStyle.Top, Height = 64, BackColor = Design.Grund };
            titel = new Label { Text = ueberschrift, Font = Design.Fett(20f), ForeColor = Design.Text, AutoSize = true, Left = 0, Top = 0, UseMnemonic = false };
            unter = new Label { Text = "", Font = Design.Schrift(9.5f), ForeColor = Design.Leise, AutoSize = true, Left = 2, Top = 40, UseMnemonic = false };
            kopf.Controls.Add(titel); kopf.Controls.Add(unter);
            kennzahlen = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 92, BackColor = Design.Grund, WrapContents = false, Padding = new Padding(0, 6, 0, 10) };
            knoepfe = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, BackColor = Design.Grund, WrapContents = false, Padding = new Padding(0, 4, 0, 6) };
            inhalt = new Panel { Dock = DockStyle.Fill, BackColor = Design.Grund };
            Controls.Add(inhalt); Controls.Add(knoepfe); Controls.Add(kennzahlen); Controls.Add(kopf);
        }

        protected Button Knopf(string text, bool haupt, EventHandler h)
        {
            var b = new Button { Text = text, AutoSize = true, Height = 32, Padding = new Padding(10, 0, 10, 0), Margin = new Padding(0, 0, 8, 0), UseMnemonic = false };
            Design.Knopf(b, haupt);
            b.Click += h; knoepfe.Controls.Add(b); return b;
        }

        protected void Kennzahlen(params Kennzahl[] l)
        {
            kennzahlen.SuspendLayout();
            while (kennzahlen.Controls.Count > l.Length) { var c = kennzahlen.Controls[kennzahlen.Controls.Count - 1]; kennzahlen.Controls.Remove(c); c.Dispose(); }
            for (int i = 0; i < l.Length; i++)
            {
                KennzahlKarte k;
                if (i < kennzahlen.Controls.Count) k = (KennzahlKarte)kennzahlen.Controls[i];
                else { k = new KennzahlKarte { Width = 210, Height = 74, Margin = new Padding(0, 0, 14, 0) }; kennzahlen.Controls.Add(k); }
                k.Setzen(l[i]);
            }
            kennzahlen.ResumeLayout();
        }

        // Tabelle im Stil der Filament-Seite
        protected static DataGridView Tabelle()
        {
            var t = new DataGridView
            {
                Dock = DockStyle.Fill, BackgroundColor = Design.Flaeche, BorderStyle = BorderStyle.None, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 40, EnableHeadersVisualStyles = false, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Design.Rand,
                Font = Design.Schrift(9.5f), ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None, EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            t.RowTemplate.Height = 42;
            t.ColumnHeadersDefaultCellStyle.BackColor = Design.Flaeche; t.ColumnHeadersDefaultCellStyle.ForeColor = Design.Leise;
            t.ColumnHeadersDefaultCellStyle.Font = Design.Fett(8f); t.ColumnHeadersDefaultCellStyle.SelectionBackColor = Design.Flaeche;
            t.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            t.DefaultCellStyle.SelectionBackColor = Design.ZartHover; t.DefaultCellStyle.SelectionForeColor = Design.Text; t.DefaultCellStyle.ForeColor = Design.Text;
            t.DefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(t, true, null);
            t.CellPainting += (s, e) =>
            {
                e.Graphics.SmoothingMode = SmoothingMode.None;   // Kantenglaettung der vorigen Zelle aus, sonst bekommen Zellen dunkle Raender
                if (e.RowIndex == -1 && e.ColumnIndex >= 0)
                {
                    using (var b = new SolidBrush(Design.Zart)) e.Graphics.FillRectangle(b, e.CellBounds);
                    var al = t.Columns[e.ColumnIndex].DefaultCellStyle.Alignment == DataGridViewContentAlignment.MiddleRight ? TextFormatFlags.Right : TextFormatFlags.Left;
                    TextRenderer.DrawText(e.Graphics, (e.Value as string ?? ""), Design.Fett(9f), new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y, e.CellBounds.Width - 12, e.CellBounds.Height),
                        Design.Leise, al | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                    e.Handled = true; return;
                }
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                string v = e.FormattedValue as string;
                // Plaketten: Text beginnt mit "●!" (orange), "●+" (gruen), "●~" (blau)
                if (v != null && v.Length > 2 && v[0] == '●')
                {
                    e.PaintBackground(e.CellBounds, true);
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    char art = v[1]; string text = "● " + v.Substring(2).Trim();
                    Design.Plakette(e.Graphics, text, Design.Fett(8.25f), e.CellBounds.X + 8, e.CellBounds.Y + (e.CellBounds.Height - 20) / 2,
                        art == '!' ? Design.OrangeHell : art == '~' ? Design.AkzentHell : Design.GruenHell, art == '!' ? Design.Orange : art == '~' ? Design.Akzent : Design.Gruen, false);
                }
                else if (t.Columns[e.ColumnIndex] is DataGridViewComboBoxColumn) Design.AuswahlZelle(e);
                else e.Paint(e.ClipBounds, DataGridViewPaintParts.All & ~(DataGridViewPaintParts.Border | DataGridViewPaintParts.Focus));
                e.Graphics.SmoothingMode = SmoothingMode.None;
                using (var p = new Pen(Design.Rand)) e.Graphics.DrawLine(p, e.CellBounds.Left, e.CellBounds.Bottom - 1, e.CellBounds.Right, e.CellBounds.Bottom - 1);
                e.Handled = true;
            };
            return t;
        }

        protected static DataGridViewTextBoxColumn Spalte(string name, string titel, float breite, bool rechts, bool nurLesen = true)
        {
            var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = titel, FillWeight = breite, ReadOnly = nurLesen, SortMode = DataGridViewColumnSortMode.NotSortable };
            if (rechts) c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            return c;
        }

        protected Panel Karte(Control c)
        {
            var r = new RundPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 8) };
            r.Controls.Add(c);
            return r;
        }

        public abstract void Aktualisieren();
    }

    // ------------------------------------------------------------------ Druck-Warteschlange
    public class WarteschlangeAnsicht : SeitenAnsicht
    {
        readonly Lager lager; readonly Bibliothek bib;
        readonly DataGridView t;
        public Action<List<Eintrag>> ImSlicerOeffnen;
        public Func<Eintrag, int, bool> Gedruckt;
        public Action<Eintrag> Zeigen;
        bool fuellt;

        public WarteschlangeAnsicht(Lager l, Bibliothek b) : base("Druck-Warteschlange")
        {
            lager = l; bib = b;
            unter.Text = "Modelle vormerken (Modelle → Rechtsklick oder „＋ Warteschlange“). Druckzeit, Filament und Kosten werden zusammengerechnet.";
            t = Tabelle();
            t.Columns.Add(Spalte("name", "Modell", 220, false));
            t.Columns.Add(Spalte("stk", "Stück", 50, true, false));
            t.Columns.Add(Spalte("g", "Filament", 70, true));
            t.Columns.Add(Spalte("zeit", "Druckzeit", 80, true));
            t.Columns.Add(Spalte("kosten", "Selbstkosten", 80, true));
            t.Columns.Add(Spalte("verkauf", "Verkauf", 80, true));
            t.CellEndEdit += (s, a) =>
            {
                if (a.RowIndex < 0 || a.RowIndex >= lager.Warteschlange.Count) return;
                int n; if (!int.TryParse(Convert.ToString(t.Rows[a.RowIndex].Cells["stk"].Value), out n) || n < 1) n = 1;
                lager.Warteschlange[a.RowIndex].Stueck = Math.Min(500, n);
                lager.Speichern(); BeginInvoke(new Action(Aktualisieren));
            };
            t.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0 && Zeigen != null) { var e = EintragAn(a.RowIndex); if (e != null) Zeigen(e); } };
            inhalt.Controls.Add(Karte(t));
            Knopf("▶  Alle im Slicer öffnen", true, (s, a) =>
            {
                var l2 = Enumerable.Range(0, lager.Warteschlange.Count).Select(EintragAn).Where(x => x != null).ToList();
                if (l2.Count > 0 && ImSlicerOeffnen != null) ImSlicerOeffnen(l2);
            });
            Knopf("✓  Ausgewählte gedruckt …", false, (s, a) =>
            {
                var idx = Ausgewaehlt();
                foreach (int i in idx.OrderByDescending(x => x))
                {
                    var e = EintragAn(i); if (e == null || Gedruckt == null) continue;
                    if (Gedruckt(e, lager.Warteschlange[i].Stueck)) lager.Warteschlange.RemoveAt(i);
                }
                lager.Speichern(); Aktualisieren();
            });
            Knopf("📄  Angebot als PDF", false, (s, a) =>
            {
                var l2 = new List<KeyValuePair<Eintrag, int>>();
                for (int i = 0; i < lager.Warteschlange.Count; i++) { var e = EintragAn(i); if (e != null) l2.Add(new KeyValuePair<Eintrag, int>(e, lager.Warteschlange[i].Stueck)); }
                if (l2.Count > 0) Angebot.Dialog(FindForm(), bib, lager, l2, true);
            });
            Knopf("Entfernen", false, (s, a) =>
            {
                foreach (int i in Ausgewaehlt().OrderByDescending(x => x)) lager.Warteschlange.RemoveAt(i);
                lager.Speichern(); Aktualisieren();
            });
            Knopf("Leeren", false, (s, a) =>
            {
                if (lager.Warteschlange.Count == 0) return;
                if (MessageBox.Show(this, "Warteschlange leeren?", Programm.Anzeige, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                lager.Warteschlange.Clear(); lager.Speichern(); Aktualisieren();
            });
        }

        List<int> Ausgewaehlt() { return t.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Index).Where(i => i < lager.Warteschlange.Count).ToList(); }

        Eintrag EintragAn(int i)
        {
            if (i < 0 || i >= lager.Warteschlange.Count) return null;
            string d = lager.Warteschlange[i].Datei;
            lock (bib.Sperre) return bib.Eintraege.FirstOrDefault(x => string.Equals(x.Datei, d, StringComparison.OrdinalIgnoreCase));
        }

        public void Hinzufuegen(IEnumerable<Eintrag> l, int stueck)
        {
            foreach (var e in l)
            {
                var vorh = lager.Warteschlange.FirstOrDefault(x => string.Equals(x.Datei, e.Datei, StringComparison.OrdinalIgnoreCase));
                if (vorh != null) vorh.Stueck += stueck;
                else lager.Warteschlange.Add(new Vormerkung { Datei = e.Datei, Stueck = Math.Max(1, stueck), Hinzu = DateTime.Now });
            }
            lager.Speichern(); Aktualisieren();
        }

        public override void Aktualisieren()
        {
            if (fuellt) return; fuellt = true;
            try
            {
                double gG = 0, sG = 0, kG = 0, vG = 0; bool geschaetzt = false;
                t.Rows.Clear();
                for (int i = 0; i < lager.Warteschlange.Count; i++)
                {
                    var v = lager.Warteschlange[i]; var e = EintragAn(i);
                    if (e == null) { t.Rows.Add(Path.GetFileName(v.Datei) + "  (Datei fehlt)", v.Stueck, "–", "–", "–", "–"); continue; }
                    var p = Preis.Fuer(e, bib.Einst); int nP = e.Platte;
                    double g = e.Gramm * v.Stueck, s = e.Sekunden * v.Stueck;
                    if (e.Quelle == 2) geschaetzt = true;
                    gG += g; sG += s; kG += p.Selbstkosten * nP * v.Stueck; vG += p.Verkauf * nP * v.Stueck;
                    t.Rows.Add(e.Name, v.Stueck, e.Quelle > 0 ? Fmt.Gramm(g) : "–", e.Quelle > 0 ? Fmt.Zeit(s) : "–", e.Quelle > 0 ? Fmt.Eur(p.Selbstkosten * nP * v.Stueck) : "–", e.Quelle > 0 ? Fmt.Eur(p.Verkauf * nP * v.Stueck) : "–");
                }
                var letzte = lager.Filamente.FirstOrDefault(f => f.Name == lager.LetzteSorte);
                double da = letzte != null ? letzte.Voll * letzte.Rollengewicht + letzte.Angebrochen : 0;
                bool reicht = letzte == null || da >= gG;
                Kennzahlen(
                    new Kennzahl("Modelle", lager.Warteschlange.Count + " / " + lager.Warteschlange.Sum(x => x.Stueck) + " Stk.", null, Design.Akzent),
                    new Kennzahl("Druckzeit", Fmt.Zeit(sG), geschaetzt ? "teilweise geschätzt" : null, Design.Akzent),
                    new Kennzahl("Filament", Fmt.Gramm(gG), letzte == null ? null : (reicht ? "✓ reicht: " : "✗ zu wenig: ") + letzte.Name, reicht ? Design.Akzent : Design.Orange),
                    new Kennzahl("Selbstkosten", Fmt.Eur(kG), null, Design.Akzent),
                    new Kennzahl("Verkaufswert", Fmt.Eur(vG), "Gewinn " + Fmt.Eur(vG - kG), Design.Gruen));
            }
            finally { fuellt = false; }
        }
    }

    // ------------------------------------------------------------------ Druckhistorie und Statistik
    public class HistorieAnsicht : SeitenAnsicht
    {
        readonly Lager lager;
        readonly DataGridView t;
        readonly MonatsDiagramm diagramm;

        public HistorieAnsicht(Lager l) : base("Druckhistorie & Statistik")
        {
            lager = l;
            unter.Text = "Jeder Druck, den du mit „✓ Gedruckt“ bestätigst, landet hier.";
            t = Tabelle();
            t.Columns.Add(Spalte("datum", "Datum", 80, false));
            t.Columns.Add(Spalte("name", "Modell", 200, false));
            t.Columns.Add(Spalte("stk", "Stück", 45, true));
            t.Columns.Add(Spalte("drucker", "Drucker", 70, false));
            t.Columns.Add(Spalte("sorte", "Filament", 130, false));
            t.Columns.Add(Spalte("g", "Menge", 60, true));
            t.Columns.Add(Spalte("zeit", "Zeit", 70, true));
            t.Columns.Add(Spalte("kosten", "Kosten", 70, true));
            diagramm = new MonatsDiagramm { Dock = DockStyle.Top, Height = 190 };
            var karte = new RundPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 8) };
            karte.Controls.Add(t); karte.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Design.Flaeche }); karte.Controls.Add(diagramm);
            inhalt.Controls.Add(karte);
            Knopf("Eintrag löschen", false, (s, a) =>
            {
                var idx = t.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag as Druck).Where(x => x != null).ToList();
                if (idx.Count == 0) return;
                if (MessageBox.Show(this, idx.Count + " Eintrag/Einträge aus der Historie löschen?", Programm.Anzeige, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                foreach (var d in idx) lager.Drucke.Remove(d);
                lager.Speichern(); lager.HistorieMelden(); Aktualisieren();
            });
        }

        public override void Aktualisieren()
        {
            var jetzt = DateTime.Now;
            var monat = lager.Drucke.Where(d => d.Zeit.Year == jetzt.Year && d.Zeit.Month == jetzt.Month).ToList();
            var top = lager.Drucke.GroupBy(d => d.Name).Select(g => new { n = g.Key, s = g.Sum(x => x.Stueck) }).OrderByDescending(x => x.s).FirstOrDefault();
            Kennzahlen(
                new Kennzahl("Drucke " + jetzt.ToString("MMMM", new CultureInfo("de-DE")), monat.Count.ToString(), monat.Sum(x => x.Stueck) + " Stück", Design.Akzent),
                new Kennzahl("Filament im Monat", Fmt.Gramm(monat.Sum(x => x.Gramm)), null, Design.Akzent),
                new Kennzahl("Kosten im Monat", Fmt.Eur(monat.Sum(x => x.Kosten)), "Verkaufswert " + Fmt.Eur(monat.Sum(x => x.Verkauf)), Design.Akzent),
                new Kennzahl("Druckstunden gesamt", (lager.Drucke.Sum(x => x.Sekunden) / 3600.0).ToString("0") + " h", lager.Drucke.Count + " Drucke", Design.Akzent),
                new Kennzahl("Meistgedruckt", top == null ? "–" : top.s + "×", top == null ? null : top.n, Design.Gruen));
            t.Rows.Clear();
            foreach (var d in lager.Drucke.OrderByDescending(x => x.Zeit))
            {
                int i = t.Rows.Add(d.Zeit.ToString("dd.MM.yy HH:mm"), d.Name, d.Stueck, d.Drucker, d.Sorte, Fmt.Gramm(d.Gramm), Fmt.Zeit(d.Sekunden), Fmt.Eur(d.Kosten));
                t.Rows[i].Tag = d;
            }
            var werte = new List<KeyValuePair<string, double>>();
            for (int m = 11; m >= 0; m--)
            {
                var dm = new DateTime(jetzt.Year, jetzt.Month, 1).AddMonths(-m);
                double g = lager.Drucke.Where(d => d.Zeit.Year == dm.Year && d.Zeit.Month == dm.Month).Sum(d => d.Gramm);
                werte.Add(new KeyValuePair<string, double>(dm.ToString("MMM", new CultureInfo("de-DE")).TrimEnd('.'), g));
            }
            diagramm.Setzen(werte);
        }
    }

    // Balkendiagramm: Filamentverbrauch der letzten 12 Monate
    public class MonatsDiagramm : Control
    {
        List<KeyValuePair<string, double>> werte = new List<KeyValuePair<string, double>>();
        public MonatsDiagramm()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Design.Flaeche;
        }
        public void Setzen(List<KeyValuePair<string, double>> w) { werte = w; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            TextRenderer.DrawText(g, "Filamentverbrauch je Monat", Design.Fett(9.5f), new Point(6, 4), Design.Leise);
            if (werte.Count == 0) return;
            double max = Math.Max(1, werte.Max(x => x.Value));
            int oben = 30, unten = Height - 22, h = unten - oben;
            float bw = (Width - 20f) / werte.Count;
            for (int i = 0; i < werte.Count; i++)
            {
                float x = 10 + i * bw;
                int bh = (int)(h * werte[i].Value / max);
                var r = new Rectangle((int)(x + bw * 0.2f), unten - Math.Max(bh, werte[i].Value > 0 ? 3 : 0), (int)(bw * 0.6f), Math.Max(bh, werte[i].Value > 0 ? 3 : 0));
                if (r.Height > 0) Design.FuelleRund(g, r, Math.Min(5, r.Width / 2), i == werte.Count - 1 ? Design.Akzent : Color.FromArgb(191, 211, 252), null);
                TextRenderer.DrawText(g, werte[i].Key, Design.Schrift(8f), new Rectangle((int)x, unten + 3, (int)bw, 16), Design.Leise, TextFormatFlags.HorizontalCenter);
                if (werte[i].Value > 0)
                    TextRenderer.DrawText(g, werte[i].Value >= 1000 ? (werte[i].Value / 1000).ToString("0.0") + " kg" : ((int)werte[i].Value) + " g", Design.Schrift(7.5f),
                        new Rectangle((int)x, r.Y - 16, (int)bw, 14), Design.Leise, TextFormatFlags.HorizontalCenter);
            }
            using (var p = new Pen(Design.Rand)) g.DrawLine(p, 6, unten, Width - 6, unten);
        }
    }

    // ------------------------------------------------------------------ Wartungsplan
    public class WartungAnsicht : SeitenAnsicht
    {
        readonly Lager lager;
        readonly DataGridView t;
        bool fuellt;

        public WartungAnsicht(Lager l) : base("Wartung der Drucker")
        {
            lager = l;
            unter.Text = "Druckstunden kommen aus der Druckhistorie. Intervalle (in Druckstunden) kannst du in der Tabelle ändern.";
            t = Tabelle();
            t.MultiSelect = false;
            t.Columns.Add(Spalte("drucker", "Drucker", 70, false));
            t.Columns.Add(Spalte("aufgabe", "Aufgabe", 230, false));
            t.Columns.Add(Spalte("intervall", "Alle (h)", 55, true, false));
            t.Columns.Add(Spalte("seit", "Seit letztem Mal", 80, true));
            t.Columns.Add(Spalte("zuletzt", "Zuletzt erledigt", 80, false));
            t.Columns.Add(Spalte("status", "Status", 110, false));
            t.Columns.Add(Spalte("teil", "Ersatzteil auf Lager", 130, false));
            t.CellEndEdit += (s, a) =>
            {
                if (a.RowIndex < 0) return;
                var w = t.Rows[a.RowIndex].Tag as Wartung; if (w == null) return;
                double v; if (double.TryParse(Convert.ToString(t.Rows[a.RowIndex].Cells["intervall"].Value), NumberStyles.Float, new CultureInfo("de-DE"), out v) && v > 0) w.Intervall = v;
                lager.Speichern(); BeginInvoke(new Action(Aktualisieren));
            };
            inhalt.Controls.Add(Karte(t));
            Knopf("✓  Erledigt", true, (s, a) =>
            {
                if (t.CurrentRow == null) return;
                var w = t.CurrentRow.Tag as Wartung; if (w == null) return;
                w.ZuletztBei = lager.Druckstunden(w.Drucker); w.ZuletztAm = DateTime.Now;
                lager.Speichern(); Aktualisieren();
            });
            Knopf("Druckstunden-Startwert …", false, (s, a) => StartwertDialog());
        }

        void StartwertDialog()
        {
            using (var d = new Form { Text = "Druckstunden vor Beginn der Historie", Width = 470, Height = 230, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Design.Schrift(10f), BackColor = Design.Flaeche })
            {
                var l0 = new Label { Left = 16, Top = 14, Width = 420, Height = 40, ForeColor = Design.Leise, Text = "Wie viele Stunden haben die Drucker schon gedruckt, bevor die Historie begann? (steht oft im Drucker-Menü)" };
                var l1 = new Label { Left = 16, Top = 66, Width = 200, Text = "Kobra X:" };
                var n1 = new NumericUpDown { Left = 220, Top = 63, Width = 100, Maximum = 100000, Value = (decimal)lager.StundenKobraX, TextAlign = HorizontalAlignment.Right };
                var l2 = new Label { Left = 16, Top = 100, Width = 200, Text = "Kobra 3 V2:" };
                var n2 = new NumericUpDown { Left = 220, Top = 97, Width = 100, Maximum = 100000, Value = (decimal)lager.StundenKobra3, TextAlign = HorizontalAlignment.Right };
                var ok = new Button { Text = "Speichern", Left = 220, Top = 140, Width = 104, Height = 30, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 330, Top = 140, Width = 104, Height = 30, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                d.Controls.AddRange(new Control[] { l0, l1, n1, l2, n2, ok, ab }); d.AcceptButton = ok; d.CancelButton = ab;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                lager.StundenKobraX = (double)n1.Value; lager.StundenKobra3 = (double)n2.Value;
                lager.Speichern(); Aktualisieren();
            }
        }

        public static List<Wartung> Faellig(Lager l) { return l.Wartungen.Where(w => l.Druckstunden(w.Drucker) - w.ZuletztBei >= w.Intervall).ToList(); }

        public override void Aktualisieren()
        {
            if (fuellt) return; fuellt = true;
            try
            {
                int pos = t.CurrentRow != null ? t.CurrentRow.Index : -1;
                t.Rows.Clear();
                foreach (var w in lager.Wartungen)
                {
                    double stand = lager.Druckstunden(w.Drucker), seit = stand - w.ZuletztBei, rest = w.Intervall - seit;
                    string status = rest <= 0 ? "●!fällig" : rest <= w.Intervall * 0.15 ? "●~in " + rest.ToString("0") + " h" : "●+in " + rest.ToString("0") + " h";
                    string teil = "";
                    if (!string.IsNullOrEmpty(w.Teil))
                    {
                        var passend = lager.Teile.Where(x => (x.Name ?? "").IndexOf(w.Teil, StringComparison.OrdinalIgnoreCase) >= 0 &&
                            (x.Kategorie == w.Drucker || x.Kategorie == "Beide Drucker" || x.Kategorie == "Zubehör")).ToList();
                        int n = passend.Sum(x => x.Anzahl);
                        teil = passend.Count == 0 ? "– nicht im Lager angelegt" : n + " × " + passend[0].Name;
                    }
                    int i = t.Rows.Add(w.Drucker, w.Aufgabe, w.Intervall.ToString("0"), seit.ToString("0") + " h", w.ZuletztAm > DateTime.MinValue ? w.ZuletztAm.ToString("dd.MM.yyyy") : "noch nie", status, teil);
                    t.Rows[i].Tag = w;
                }
                if (pos >= 0 && pos < t.Rows.Count) t.CurrentCell = t.Rows[pos].Cells[0];
                var f = Faellig(lager);
                Kennzahlen(
                    new Kennzahl("Kobra X", lager.Druckstunden(Wartung.DruckerListe[0]).ToString("0") + " h", "Druckstunden", Design.Akzent),
                    new Kennzahl("Kobra 3 V2", lager.Druckstunden(Wartung.DruckerListe[1]).ToString("0") + " h", "Druckstunden", Design.Akzent),
                    new Kennzahl("Fällig", f.Count.ToString(), f.Count > 0 ? string.Join(", ", f.Select(x => x.Drucker).Distinct()) : "alles erledigt", f.Count > 0 ? Design.Orange : Design.Gruen));
            }
            finally { fuellt = false; }
        }
    }

    // ------------------------------------------------------------------ gespeicherte Angebote
    public class AngeboteAnsicht : SeitenAnsicht
    {
        readonly Lager lager; readonly Bibliothek bib;
        readonly DataGridView t;
        List<AngebotDaten> alle = new List<AngebotDaten>();

        public AngeboteAnsicht(Lager l, Bibliothek b) : base("Angebote")
        {
            lager = l; bib = b;
            unter.Text = "Alle erstellten Angebote – Doppelklick zum Bearbeiten. Neue Angebote: Modell auswählen → rechts „Angebot als PDF …“ oder hier „＋ Neues Angebot“.";
            t = Tabelle(); t.MultiSelect = false;
            t.Columns.Add(Spalte("nr", "Nr.", 70, false));
            t.Columns.Add(Spalte("datum", "Datum", 60, false));
            t.Columns.Add(Spalte("kunde", "Kunde", 160, false));
            t.Columns.Add(Spalte("pos", "Positionen", 200, false));
            t.Columns.Add(Spalte("ueb", "Übergabe", 70, false));
            t.Columns.Add(Spalte("summe", "Summe", 60, true));
            t.Columns.Add(Spalte("status", "Status", 80, false));
            t.Columns.Add(Spalte("kantw", "Kunde sagt", 150, false));
            t.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0) BearbeitenAuswahl(); };
            inhalt.Controls.Add(Karte(t));
            Knopf("✎  Bearbeiten", true, (s, a) => BearbeitenAuswahl());
            Knopf("＋  Neues Angebot", false, (s, a) =>
            {
                var d = new AngebotDaten { Datum = DateTime.Now, Tage = 14, Status = "offen", Klein = bib.Einst.AngebotKleinunternehmer, Technik = bib.Einst.AngebotTechnik, MwSt = bib.Einst.AngebotMwSt, MwStSatz = bib.Einst.AngebotMwStSatz,
                    Absender = string.IsNullOrWhiteSpace(bib.Einst.AngebotAbsender) ? "Ben's 3D Studio" : bib.Einst.AngebotAbsender, Fuss = bib.Einst.AngebotFuss ?? "",
                    Posten = new List<AngebotPosten> { new AngebotPosten { Text = "Neue Position", Menge = 1, Preis = 0 } } };
                Angebot.Bearbeiten(FindForm(), bib, lager, d, true); Aktualisieren();
            });
            Knopf("⟳  Antworten abholen", false, (s, a) =>
            {
                if (!lager.ServerDa) { MessageBox.Show(this, "Dafür wird der eigene Google-Server gebraucht.", "Angebote"); return; }
                Cursor = Cursors.WaitCursor;
                List<string> m;
                try { m = AnfragenDienst.KundenAntwortenAbholen(lager); } finally { Cursor = Cursors.Default; }
                Aktualisieren();
                MessageBox.Show(this, m.Count == 0 ? "Keine neuen Antworten von Kunden." : string.Join("\r\n", m), "Angebote");
            });
            Knopf("📄  PDF öffnen", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (string.IsNullOrEmpty(x.Pdf) || !File.Exists(x.Pdf)) { MessageBox.Show(this, "Die PDF gibt es nicht mehr – mit „Bearbeiten“ und „Speichern“ wird sie neu erstellt.", "Angebote"); return; }
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(x.Pdf) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Angebote"); }
            });
            Knopf("✉  E-Mail", false, (s, a) => { var x = Auswahl(); if (x != null) AngebotSenden.Email(FindForm(), x); });
            Knopf("💬  WhatsApp", false, (s, a) => { var x = Auswahl(); if (x != null) AngebotSenden.WhatsApp(FindForm(), x); });
            Knopf("🧾  Rechnung", false, (s, a) => RechnungAusAngebot());
            Knopf("✓  Angenommen", false, (s, a) => StatusSetzen("angenommen"));
            Knopf("✗  Abgelehnt", false, (s, a) => StatusSetzen("abgelehnt"));
            Knopf("⧉  Als Vorlage kopieren", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                Angebot.Bearbeiten(FindForm(), bib, lager, x.Kopie(), true); Aktualisieren();
            });
            Knopf("Löschen", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (MessageBox.Show(this, "Angebot " + x.Nr + " löschen? (Die PDF bleibt im Ordner erhalten.)", "Angebote", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                AngebotSpeicher.Loeschen(x.Nr); Aktualisieren();
            });
        }

        AngebotDaten Auswahl() { return t.CurrentRow != null ? t.CurrentRow.Tag as AngebotDaten : null; }

        void BearbeitenAuswahl()
        {
            var x = Auswahl(); if (x == null) return;
            Angebot.Bearbeiten(FindForm(), bib, lager, x, false); Aktualisieren();
        }

        void StatusSetzen(string st)
        {
            var x = Auswahl(); if (x == null) return;
            x.Status = x.Status == st ? "offen" : st;
            AngebotSpeicher.Speichern(x); Aktualisieren();
            if (x.Status == "angenommen" && string.IsNullOrEmpty(x.BezugNr)
                && MessageBox.Show(this, "Angebot " + x.Nr + " ist angenommen. Jetzt die Rechnung dazu erstellen?", "Rechnung", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                RechnungAusAngebot();
        }

        void RechnungAusAngebot()
        {
            var x = Auswahl(); if (x == null) return;
            if (!string.IsNullOrEmpty(x.BezugNr) && AngebotSpeicher.Alle("Rechnung").Any(rr => rr.Nr == x.BezugNr)
                && MessageBox.Show(this, "Zu diesem Angebot gibt es schon die Rechnung " + x.BezugNr + ". Trotzdem eine weitere erstellen?", "Rechnung", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            var r = x.AlsRechnung(bib.Einst);
            if (!Angebot.Bearbeiten(FindForm(), bib, lager, r, true)) return;
            x.BezugNr = r.Nr; x.Status = "angenommen";
            AngebotSpeicher.Speichern(x); Aktualisieren();
        }

        public override void Aktualisieren()
        {
            string merk = Auswahl() != null ? Auswahl().Nr : null;
            alle = AngebotSpeicher.Alle().OrderByDescending(x => x.Datum).ToList();
            t.Rows.Clear();
            foreach (var x in alle)
            {
                string pos = string.Join(", ", (x.Posten ?? new List<AngebotPosten>()).Select(p => (p.Menge > 1 ? p.Menge + "× " : "") + p.Text));
                string st = !string.IsNullOrEmpty(x.BezugNr) ? "●+Rechnung " + x.BezugNr : x.Status == "angenommen" ? "●+angenommen" : x.Status == "abgelehnt" ? "●!abgelehnt" : "●~offen";
                string ka = string.IsNullOrEmpty(x.KundenAntwort) ? "" : (x.KundenAntwort == "angenommen" ? "✓ angenommen" : x.KundenAntwort == "abgelehnt" ? "✗ abgelehnt" : "? Frage")
                    + (x.KundenZeit > DateTime.MinValue ? " " + x.KundenZeit.ToString("dd.MM.") : "") + (string.IsNullOrEmpty(x.KundenText) ? "" : ": " + x.KundenText.Replace("\n", " "));
                int i = t.Rows.Add(x.Nr, x.Datum.ToString("dd.MM.yy"), x.KundeKurz, pos, x.Lieferung == "abholung" ? "Abholung" : x.Lieferung == "versand" ? "Versand" : x.Lieferung == "liefern" ? "Lieferung" : "–", Fmt.Eur(x.Summe), st, ka);
                t.Rows[i].Tag = x;
                if (!string.IsNullOrEmpty(x.KundenText)) t.Rows[i].Cells[7].ToolTipText = x.KundenText;
                if (x.Nr == merk) t.CurrentCell = t.Rows[i].Cells[0];
            }
            var offen = alle.Where(x => x.Status != "angenommen" && x.Status != "abgelehnt").ToList();
            var an = alle.Where(x => x.Status == "angenommen").ToList();
            Kennzahlen(
                new Kennzahl("Angebote", alle.Count.ToString(), null, Design.Akzent),
                new Kennzahl("Offen", offen.Count.ToString(), offen.Count > 0 ? Fmt.Eur(offen.Sum(x => x.Summe)) : null, Design.Akzent),
                new Kennzahl("Angenommen", an.Count.ToString(), an.Count > 0 ? Fmt.Eur(an.Sum(x => x.Summe)) : null, Design.Gruen),
                new Kennzahl("Annahmequote", alle.Count(x => x.Status != "offen" && !string.IsNullOrEmpty(x.Status)) > 0 ? (100.0 * an.Count / alle.Count(x => x.Status == "angenommen" || x.Status == "abgelehnt")).ToString("0") + " %" : "–", null, Design.Akzent));
        }
    }

    // ------------------------------------------------------------------ Rechnungen
    public class RechnungenAnsicht : SeitenAnsicht
    {
        readonly Lager lager; readonly Bibliothek bib;
        readonly DataGridView t;

        public RechnungenAnsicht(Lager l, Bibliothek b) : base("Rechnungen")
        {
            lager = l; bib = b;
            unter.Text = "Rechnungen entstehen aus angenommenen Angeboten (Angebote → „🧾 Rechnung“) oder hier neu. Doppelklick zum Bearbeiten.";
            t = Tabelle(); t.MultiSelect = false;
            t.Columns.Add(Spalte("nr", "Nr.", 70, false));
            t.Columns.Add(Spalte("datum", "Datum", 55, false));
            t.Columns.Add(Spalte("kunde", "Kunde", 150, false));
            t.Columns.Add(Spalte("pos", "Positionen", 190, false));
            t.Columns.Add(Spalte("ang", "Angebot", 60, false));
            t.Columns.Add(Spalte("summe", "Betrag", 60, true));
            t.Columns.Add(Spalte("status", "Status", 110, false));
            t.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0) Bearbeiten(); };
            inhalt.Controls.Add(Karte(t));
            Knopf("✎  Bearbeiten", true, (s, a) => Bearbeiten());
            Knopf("＋  Neue Rechnung", false, (s, a) =>
            {
                var st = bib.Einst;
                var d = new AngebotDaten { Art = "Rechnung", Datum = DateTime.Now, Tage = 14, Status = "offen", Leistungsdatum = DateTime.Today, Steuernummer = st.Steuernummer,
                    Klein = st.AngebotKleinunternehmer, MwSt = st.AngebotMwSt, MwStSatz = st.AngebotMwStSatz, ZahlDaten = st.AngebotZahlDaten, Zahlung = "Vorkasse per Überweisung oder PayPal",
                    Absender = !string.IsNullOrWhiteSpace(st.RechnungAbsender) ? st.RechnungAbsender : string.IsNullOrWhiteSpace(st.AngebotAbsender) ? "Ben's 3D Studio" : st.AngebotAbsender,
                    Fuss = string.IsNullOrWhiteSpace(st.RechnungFuss) ? "Vielen Dank für Ihren Auftrag!" : st.RechnungFuss,
                    Posten = new List<AngebotPosten> { new AngebotPosten { Text = "Neue Position", Menge = 1, Preis = 0 } } };
                Angebot.Bearbeiten(FindForm(), bib, lager, d, true); Aktualisieren();
            });
            Knopf("📄  PDF", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (string.IsNullOrEmpty(x.Pdf) || !File.Exists(x.Pdf)) { MessageBox.Show(this, "Die PDF gibt es nicht mehr – mit „Bearbeiten“ und „Speichern“ wird sie neu erstellt.", "Rechnungen"); return; }
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(x.Pdf) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "Rechnungen"); }
            });
            Knopf("✉  E-Mail", false, (s, a) => { var x = Auswahl(); if (x != null) AngebotSenden.Email(FindForm(), x); });
            Knopf("💬  WhatsApp", false, (s, a) => { var x = Auswahl(); if (x != null) AngebotSenden.WhatsApp(FindForm(), x); });
            Knopf("✓  Bezahlt", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (x.Status == "bezahlt") { x.Status = "offen"; x.BezahltAm = DateTime.MinValue; }
                else { x.Status = "bezahlt"; x.BezahltAm = DateTime.Today; }
                AngebotSpeicher.Speichern(x); Aktualisieren();
            });
            Knopf("Stornieren", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (x.Status == "storniert") { x.Status = "offen"; AngebotSpeicher.Speichern(x); Aktualisieren(); return; }
                if (MessageBox.Show(this, "Rechnung " + x.Nr + " stornieren? Sie bleibt zur Nachvollziehbarkeit in der Liste, zählt aber nicht mehr mit.", "Rechnungen", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                x.Status = "storniert"; AngebotSpeicher.Speichern(x); Aktualisieren();
            });
        }

        AngebotDaten Auswahl() { return t.CurrentRow != null ? t.CurrentRow.Tag as AngebotDaten : null; }

        void Bearbeiten()
        {
            var x = Auswahl(); if (x == null) return;
            Angebot.Bearbeiten(FindForm(), bib, lager, x, false); Aktualisieren();
        }

        public override void Aktualisieren()
        {
            string merk = Auswahl() != null ? Auswahl().Nr : null;
            var alle = AngebotSpeicher.Alle("Rechnung").OrderByDescending(x => x.Datum).ToList();
            t.Rows.Clear();
            foreach (var x in alle)
            {
                string pos = string.Join(", ", (x.Posten ?? new List<AngebotPosten>()).Select(p => (p.Menge > 1 ? p.Menge + "× " : "") + p.Text));
                string st = x.Status == "bezahlt" ? "●+bezahlt " + (x.BezahltAm > DateTime.MinValue ? x.BezahltAm.ToString("dd.MM.") : "")
                    : x.Status == "storniert" ? "●~storniert"
                    : x.Ueberfaellig ? "●!überfällig seit " + x.Faellig.ToString("dd.MM.")
                    : "●~offen bis " + x.Faellig.ToString("dd.MM.");
                int i = t.Rows.Add(x.Nr, x.Datum.ToString("dd.MM.yy"), x.KundeKurz, pos, x.BezugNr ?? "", Fmt.Eur(x.Summe), st);
                t.Rows[i].Tag = x;
                if (x.Nr == merk) t.CurrentCell = t.Rows[i].Cells[0];
            }
            var gueltig = alle.Where(x => x.Status != "storniert").ToList();
            var offen = gueltig.Where(x => x.Status == "offen").ToList();
            var ueber = offen.Where(x => x.Ueberfaellig).ToList();
            var jahr = gueltig.Where(x => x.Status == "bezahlt" && (x.BezahltAm > DateTime.MinValue ? x.BezahltAm : x.Datum).Year == DateTime.Today.Year).ToList();
            Kennzahlen(
                new Kennzahl("Offen", offen.Count.ToString(), offen.Count > 0 ? Fmt.Eur(offen.Sum(x => x.Summe)) : null, Design.Akzent),
                new Kennzahl("Überfällig", ueber.Count.ToString(), ueber.Count > 0 ? Fmt.Eur(ueber.Sum(x => x.Summe)) : null, ueber.Count > 0 ? Design.Orange : Design.Akzent),
                new Kennzahl("Bezahlt " + DateTime.Today.Year, Fmt.Eur(jahr.Sum(x => x.Summe)), jahr.Count + " Rechnungen", Design.Gruen),
                new Kennzahl("Rechnungen", gueltig.Count.ToString(), null, Design.Akzent));
        }
    }
}
