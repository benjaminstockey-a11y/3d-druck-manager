using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DruckManager
{
    // ------------------------------------------------------------------ sehr einfacher PDF-Schreiber (A4, Helvetica, JPEG-Bilder)
    public class PdfSchreiber
    {
        public const float B = 595.28f, H = 841.89f;
        readonly List<StringBuilder> seiten = new List<StringBuilder>();
        readonly List<byte[]> bilder = new List<byte[]>();
        readonly List<Size> bildGroessen = new List<Size>();
        StringBuilder s;
        static readonly Encoding Win = Encoding.GetEncoding(1252);
        static readonly Graphics messG = Graphics.FromImage(new Bitmap(1, 1));
        static readonly CultureInfo IV = CultureInfo.InvariantCulture;

        public PdfSchreiber() { NeueSeite(); }
        public void NeueSeite() { s = new StringBuilder(); seiten.Add(s); }

        static string Z(float v) { return v.ToString("0.##", IV); }
        static string Farbe(Color c) { return Z(c.R / 255f) + " " + Z(c.G / 255f) + " " + Z(c.B / 255f); }

        static string Esc(string t)
        {
            var sb = new StringBuilder();
            foreach (char ch in t ?? "")
            {
                if (ch == '(' || ch == ')' || ch == '\\') sb.Append('\\').Append(ch);
                else if (ch == '\r' || ch == '\n') sb.Append(' ');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        // Breite in Punkt (Arial = Helvetica-Masse)
        public static float Breite(string t, float groesse, bool fett)
        {
            if (string.IsNullOrEmpty(t)) return 0;
            messG.PageUnit = GraphicsUnit.Point;
            using (var f = new Font("Arial", groesse, fett ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point))
                return messG.MeasureString(t, f, PointF.Empty, StringFormat.GenericTypographic).Width;
        }

        // y = Grundlinie von oben gemessen
        public void Text(float x, float yOben, string t, float groesse, bool fett, Color c, int ausrichtung = 0)
        {
            if (string.IsNullOrEmpty(t)) return;
            if (ausrichtung != 0) { float w = Breite(t, groesse, fett); x -= ausrichtung == 1 ? w : w / 2; }
            s.Append("BT /" + (fett ? "F2" : "F1") + " " + Z(groesse) + " Tf " + Farbe(c) + " rg " + Z(x) + " " + Z(H - yOben) + " Td <");
            foreach (byte b in Win.GetBytes(t.Replace('\r', ' ').Replace('\n', ' '))) s.Append(b.ToString("X2"));
            s.Append("> Tj ET\n");
        }

        // Text mit Umbruch auf max. Breite; gibt die Hoehe zurueck
        public float Absatz(float x, float yOben, float breite, string t, float groesse, bool fett, Color c, float zeile = 0)
        {
            if (zeile <= 0) zeile = groesse * 1.35f;
            float y = yOben;
            foreach (var absatz in (t ?? "").Replace("\r", "").Split('\n'))
            {
                string akt = "";
                foreach (var wort in absatz.Split(' '))
                {
                    string versuch = akt.Length == 0 ? wort : akt + " " + wort;
                    if (Breite(versuch, groesse, fett) > breite && akt.Length > 0) { Text(x, y, akt, groesse, fett, c); y += zeile; akt = wort; }
                    else akt = versuch;
                }
                Text(x, y, akt, groesse, fett, c); y += zeile;
            }
            return y - yOben;
        }

        public void Rechteck(float x, float yOben, float w, float h, Color fuell)
        {
            s.Append(Farbe(fuell) + " rg " + Z(x) + " " + Z(H - yOben - h) + " " + Z(w) + " " + Z(h) + " re f\n");
        }

        public void Linie(float x1, float yOben1, float x2, float yOben2, Color c, float dicke = 0.6f)
        {
            s.Append(Farbe(c) + " RG " + Z(dicke) + " w " + Z(x1) + " " + Z(H - yOben1) + " m " + Z(x2) + " " + Z(H - yOben2) + " l S\n");
        }

        // Bild (wird als JPEG auf weissem Grund eingebettet), passt in w×h und wird zentriert
        public void Bild(Image img, float x, float yOben, float w, float h)
        {
            if (img == null) return;
            float f = Math.Min(w / img.Width, h / img.Height);
            float dw = img.Width * f, dh = img.Height * f;
            float dx = x + (w - dw) / 2, dy = yOben + (h - dh) / 2;
            int px = Math.Min(img.Width, 900), py = (int)Math.Round((double)img.Height * px / img.Width);
            using (var bmp = new Bitmap(px, Math.Max(1, py)))
            {
                using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, px, py); }
                using (var ms = new MemoryStream())
                {
                    var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                    var ep = new EncoderParameters(1); ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
                    bmp.Save(ms, enc, ep);
                    bilder.Add(ms.ToArray()); bildGroessen.Add(bmp.Size);
                }
            }
            s.Append("q " + Z(dw) + " 0 0 " + Z(dh) + " " + Z(dx) + " " + Z(H - dy - dh) + " cm /Im" + (bilder.Count - 1) + " Do Q\n");
        }

        public void Speichern(string pfad)
        {
            var objekte = new List<byte[]>();
            Func<string, int> neu = txt => { objekte.Add(Win.GetBytes(txt)); return objekte.Count; };
            // 1 Katalog, 2 Seiten, 3/4 Schriften, danach Bilder, danach je Seite Inhalt + Seite
            int nKat = 1, nSeiten = 2;
            objekte.Add(null); objekte.Add(null);
            int f1 = neu("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            int f2 = neu("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            var bildNr = new List<int>();
            for (int i = 0; i < bilder.Count; i++)
            {
                var kopf = Win.GetBytes("<< /Type /XObject /Subtype /Image /Width " + bildGroessen[i].Width + " /Height " + bildGroessen[i].Height +
                    " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + bilder[i].Length + " >>\nstream\n");
                var fuss = Win.GetBytes("\nendstream");
                objekte.Add(kopf.Concat(bilder[i]).Concat(fuss).ToArray()); bildNr.Add(objekte.Count);
            }
            string xo = bilder.Count == 0 ? "" : "/XObject << " + string.Join(" ", bildNr.Select((n, i) => "/Im" + i + " " + n + " 0 R")) + " >> ";
            var seitenNr = new List<int>();
            foreach (var sb in seiten)
            {
                var inhalt = Win.GetBytes(sb.ToString());
                objekte.Add(Win.GetBytes("<< /Length " + inhalt.Length + " >>\nstream\n").Concat(inhalt).Concat(Win.GetBytes("\nendstream")).ToArray());
                int c = objekte.Count;
                seitenNr.Add(neu("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + Z(B) + " " + Z(H) + "] /Contents " + c + " 0 R /Resources << /Font << /F1 " + f1 + " 0 R /F2 " + f2 + " 0 R >> " + xo + ">> >>"));
            }
            objekte[nKat - 1] = Win.GetBytes("<< /Type /Catalog /Pages 2 0 R >>");
            objekte[nSeiten - 1] = Win.GetBytes("<< /Type /Pages /Count " + seitenNr.Count + " /Kids [" + string.Join(" ", seitenNr.Select(n => n + " 0 R")) + "] >>");

            using (var fs = new FileStream(pfad, FileMode.Create))
            {
                Action<byte[]> w = b => fs.Write(b, 0, b.Length);
                w(Win.GetBytes("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n"));
                var pos = new List<long>();
                for (int i = 0; i < objekte.Count; i++)
                {
                    pos.Add(fs.Position);
                    w(Win.GetBytes((i + 1) + " 0 obj\n")); w(objekte[i]); w(Win.GetBytes("\nendobj\n"));
                }
                long xref = fs.Position;
                var sb = new StringBuilder("xref\n0 " + (objekte.Count + 1) + "\n0000000000 65535 f \n");
                foreach (long p in pos) sb.Append(p.ToString("0000000000") + " 00000 n \n");
                sb.Append("trailer\n<< /Size " + (objekte.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                w(Win.GetBytes(sb.ToString()));
            }
        }
    }

    // ------------------------------------------------------------------ Angebot erstellen
    public static class Angebot
    {
        public class Posten { public Eintrag E; public string Text; public int Menge; public double Preis; public bool Versand; public bool Manuell; public double KostenStk = -1; }
        public const string EMAIL = "bens3dstudio@gmail.com";
        static readonly string[] ZahlArten = { "Keine Angabe", "Vorkasse per Überweisung", "PayPal", "Vorkasse per Überweisung oder PayPal", "Bar bei Abholung/Lieferung" };
        static string zahlArt = "", zahlDaten = "";
        static AngebotDaten druck; static string druckNr = ""; static int druckTage = 14;
        static double druckRabatt; static bool druckRabattProzent = true; static string druckRabattGrund = "";

        // neues Angebot aus ausgewaehlten Modellen
        public static void Dialog(IWin32Window owner, Bibliothek bib, Lager lager, List<KeyValuePair<Eintrag, int>> modelle, bool ausSchlange = false)
        {
            var st = bib.Einst;
            var daten = new AngebotDaten
            {
                Datum = DateTime.Now, Tage = 14, Absender = string.IsNullOrWhiteSpace(st.AngebotAbsender) ? "Ben's 3D Studio" : st.AngebotAbsender,
                Fuss = string.IsNullOrWhiteSpace(st.AngebotFuss) ? "Vielen Dank für Ihre Anfrage! Alle Teile werden im FDM-3D-Druck gefertigt. Farbe und Material nach Absprache." : st.AngebotFuss,
                Klein = st.AngebotKleinunternehmer, Technik = st.AngebotTechnik, MwSt = st.AngebotMwSt, MwStSatz = st.AngebotMwStSatz, Status = "offen",
                Posten = modelle.Where(x => x.Key != null).Select(x => new AngebotPosten
                {
                    Datei = x.Key.Datei, Text = Path.GetFileNameWithoutExtension(x.Key.Name), Menge = Math.Max(1, x.Value),
                    Preis = x.Key.Quelle > 0 ? Preis.FuerMenge(x.Key, Math.Max(1, x.Value), st).Verkauf : 0
                }).ToList()
            };
            if (daten.Posten.Count == 0) return;
            Bearbeiten(owner, bib, lager, daten, true, ausSchlange);
        }

        // Angebot bearbeiten (neu oder gespeichert); true = PDF erstellt und gespeichert
        public static bool Bearbeiten(IWin32Window owner, Bibliothek bib, Lager lager, AngebotDaten daten, bool istNeu, bool ausSchlange = false)
        {
            var st = bib.Einst;
            Dictionary<string, Eintrag> nachDatei;
            lock (bib.Sperre) nachDatei = bib.Eintraege.GroupBy(x => x.Datei, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First(), StringComparer.OrdinalIgnoreCase);
            var posten = (daten.Posten ?? new List<AngebotPosten>()).Select(x =>
            {
                Eintrag e = null; if (!string.IsNullOrEmpty(x.Datei)) nachDatei.TryGetValue(x.Datei, out e);
                return new Posten { E = e, Text = x.Text, Menge = Math.Max(1, x.Menge), Preis = x.Preis, Versand = x.Versand, Manuell = x.Manuell, KostenStk = x.KostenStk };
            }).ToList();
            bool erstellt = false;
            bool re = daten.IstRechnung;
            string art = re ? "Rechnung" : "Angebot";
            using (var d = new Form { Text = istNeu ? art + " erstellen" : art + " " + daten.Nr + " bearbeiten", Width = 860, Height = 720, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(9.75f), BackColor = Design.Grund, MinimizeBox = false, ShowInTaskbar = false })
            {
                int y = 14;
                Func<string, int, int, Label> lab = (t, x, yy) => { var l = new Label { Text = t, Left = x, Top = yy, AutoSize = true, ForeColor = Design.Leise, UseMnemonic = false }; d.Controls.Add(l); return l; };
                lab("Absender (erscheint oben rechts und in der Fußzeile)", 16, y);
                lab("Kunde / Empfänger", 440, y);
                y += 20;
                var tAbs = new TextBox { Left = 16, Top = y, Width = 400, Height = 86, Multiline = true, Text = daten.Absender ?? "" };
                var tKunde = new TextBox { Left = 440, Top = y, Width = 386, Height = 86, Multiline = true, Text = daten.Kunde ?? "" };
                d.Controls.Add(tAbs); d.Controls.Add(tKunde);
                y += 96;
                int nr = Math.Max(1, (re ? st.RechnungNummer : st.AngebotNummer) + 1);
                lab(re ? "Rechnungs-Nr." : "Angebots-Nr.", 16, y + 4);
                var tNr = new TextBox { Left = 110, Top = y, Width = 130, Text = istNeu || string.IsNullOrEmpty(daten.Nr) ? (re ? "R-" : "A-") + DateTime.Now.Year + "-" + nr.ToString("000") : daten.Nr };
                lab(re ? "Zahlbar (Tage)" : "Gültig (Tage)", 260, y + 4);
                var nTage = new NumericUpDown { Left = 360, Top = y, Width = 60, Minimum = 1, Maximum = 365, Value = Math.Max(1, Math.Min(365, daten.Tage > 0 ? daten.Tage : 14)) };
                var cKlein = new CheckBox { Left = 440, Top = y + 2, Width = 215, Text = "Kleinunternehmer (§ 19 UStG)", Checked = daten.Klein };
                var cMwst = new CheckBox { Left = 662, Top = y + 2, Width = 92, Text = "+ MwSt.", Checked = daten.MwSt && !daten.Klein };
                var nSatz = new NumericUpDown { Left = 756, Top = y, Width = 50, Minimum = 0, Maximum = 99, DecimalPlaces = 0, Value = (decimal)Math.Max(0, Math.Min(99, daten.MwStSatz > 0 ? daten.MwStSatz : (st.AngebotMwStSatz > 0 ? st.AngebotMwStSatz : 19))) };
                lab("%", 808, y + 4);
                d.Controls.Add(tNr); d.Controls.Add(nTage); d.Controls.Add(cKlein); d.Controls.Add(cMwst); d.Controls.Add(nSatz);
                cKlein.CheckedChanged += (s, a) => { if (cKlein.Checked) cMwst.Checked = false; };
                cMwst.CheckedChanged += (s, a) => { if (cMwst.Checked) cKlein.Checked = false; };
                y += 36;
                // nur Rechnung: Leistungsdatum, Steuernummer, Bezug
                DateTimePicker dLeist = null; TextBox tSteuer = null;
                if (re)
                {
                    lab("Leistungsdatum", 16, y + 4);
                    dLeist = new DateTimePicker { Left = 120, Top = y, Width = 130, Format = DateTimePickerFormat.Short, Value = daten.Leistungsdatum > new DateTime(2000, 1, 1) ? daten.Leistungsdatum : DateTime.Today };
                    lab("Steuernummer", 270, y + 4);
                    tSteuer = new TextBox { Left = 365, Top = y, Width = 190, Text = string.IsNullOrEmpty(daten.Steuernummer) ? (st.Steuernummer ?? "") : daten.Steuernummer };
                    if (!string.IsNullOrEmpty(daten.BezugNr)) lab("zu Angebot " + daten.BezugNr, 575, y + 4);
                    d.Controls.Add(dLeist); d.Controls.Add(tSteuer);
                    y += 34;
                }

                var g = new DataGridView
                {
                    Left = 16, Top = y, Width = 810, Height = 300, BackgroundColor = Design.Flaeche, BorderStyle = BorderStyle.FixedSingle, RowHeadersVisible = false,
                    AllowUserToAddRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, EnableHeadersVisualStyles = false, ColumnHeadersHeight = 32,
                    CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Design.Rand, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom
                };
                g.RowTemplate.Height = 30;
                g.ColumnHeadersDefaultCellStyle.BackColor = Design.Flaeche; g.ColumnHeadersDefaultCellStyle.ForeColor = Design.Leise; g.ColumnHeadersDefaultCellStyle.Font = Design.Fett(8.5f);
                g.Columns.Add("text", "Beschreibung (änderbar)"); g.Columns.Add("menge", "Menge"); g.Columns.Add("preis", "Einzelpreis €"); g.Columns.Add("summe", "Gesamt");
                g.Columns[0].FillWeight = 260; g.Columns[1].FillWeight = 50; g.Columns[2].FillWeight = 70; g.Columns[3].FillWeight = 70; g.Columns[3].ReadOnly = true;
                foreach (int i in new[] { 1, 2, 3 }) g.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                var de = new CultureInfo("de-DE");
                foreach (var p in posten) g.Rows.Add(p.Text, p.Menge, p.Preis.ToString("0.00", de), Fmt.Eur(p.Preis * p.Menge));
                var lSumme = new Label { Left = 16, Width = 810, Height = 24, TextAlign = ContentAlignment.MiddleRight, Font = Design.Fett(11f), ForeColor = Design.Text, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
                var lGewinn = new Label { Width = 300, Height = 22, TextAlign = ContentAlignment.MiddleRight, Font = Design.Fett(8.5f), ForeColor = Design.Gruen, Anchor = AnchorStyles.Right | AnchorStyles.Bottom, UseMnemonic = false, AutoEllipsis = true };
                var tipG = new ToolTip { AutoPopDelay = 20000 };
                // Fertigstellung: Vorschlag aus Warteschlange und Druckzeiten, bis der Benutzer selbst etwas eintraegt
                ComboBox cTerm = null; NumericUpDown nTerm = null; DateTimePicker dTerm = null; Label lTerm = null; bool termEigen = !istNeu, termSetzt = false;
                Action termin = () =>
                {
                    if (cTerm == null) return;
                    var lt = Liefertermin.Rechne(bib, lager, posten.Where(x => x.E != null).Select(x => new KeyValuePair<Eintrag, int>(x.E, x.Menge)), ausSchlange);
                    if (!termEigen && lt.Tage > 0) { termSetzt = true; nTerm.Value = Math.Min(nTerm.Maximum, lt.Tage); dTerm.Value = Liefertermin.Datum(lt.Tage); termSetzt = false; }
                    nTerm.Visible = cTerm.SelectedIndex == 1; dTerm.Visible = cTerm.SelectedIndex == 2;
                    lTerm.Text = cTerm.SelectedIndex == 0 ? "" : (termEigen && lt.Tage > 0 ? "Berechnet wären " + lt.Tage + (lt.Tage == 1 ? " Tag" : " Tage") + ". " : "") + lt.Erklaerung(st);
                };
                var nRabatt = new NumericUpDown { Width = 70, Minimum = 0, Maximum = 100000, DecimalPlaces = 2, Increment = 1, Value = (decimal)Math.Max(0, daten.Rabatt), TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var cRabArt = new ComboBox { Width = 52, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                cRabArt.Items.AddRange(new object[] { "%", "€" }); cRabArt.SelectedIndex = daten.RabattProzent || daten.Rabatt <= 0 ? 0 : 1;
                Action rechnen = () =>
                {
                    double sum = 0;
                    for (int i = 0; i < posten.Count; i++)
                    {
                        var r = g.Rows[i];
                        posten[i].Text = Convert.ToString(r.Cells[0].Value);
                        int m; posten[i].Menge = int.TryParse(Convert.ToString(r.Cells[1].Value), out m) && m > 0 ? m : 1;
                        double pr = ShopLinks.PreisLesen(Convert.ToString(r.Cells[2].Value)); posten[i].Preis = pr;
                        r.Cells[3].Value = Fmt.Eur(pr * posten[i].Menge);
                        sum += pr * posten[i].Menge;
                    }
                    double rab = AngebotDaten.RabattVon(sum, (double)nRabatt.Value, cRabArt.SelectedIndex == 0);
                    // deine Kosten und dein Gewinn (nur hier im Fenster, nicht in der PDF)
                    double kosten = 0; int unbekannt = 0;
                    foreach (var pp in posten)
                    {
                        if (pp.E != null && pp.E.Quelle > 0) kosten += Preis.FuerMenge(pp.E, pp.Menge, st).Selbstkosten * pp.Menge;
                        else if (pp.Versand) kosten += pp.Preis * pp.Menge;
                        else if (pp.KostenStk >= 0) kosten += pp.KostenStk * pp.Menge;
                        else unbekannt++;
                    }
                    double netto = sum - rab, gewinn = netto - kosten;
                    lGewinn.ForeColor = gewinn < 0 ? Design.Orange : Design.Gruen;
                    lGewinn.Text = "Deine Kosten " + (unbekannt > 0 ? "≈ " : "") + Fmt.Eur(kosten) + "  ·  Gewinn " + Fmt.Eur(gewinn)
                        + (kosten > 0 ? "  ·  Aufschlag " + (gewinn / kosten * 100).ToString("0") + " %" : "")
                        + (netto > 0 ? "  ·  vom Preis " + (gewinn / netto * 100).ToString("0") + " %" : "");
                    tipG.SetToolTip(lGewinn, "Nur für dich – erscheint nicht im Angebot.\n"
                        + "Aufschlag = Gewinn im Verhältnis zu deinen Kosten (100 % = Preis ist doppelt so hoch wie die Kosten).\n"
                        + "Vom Preis = welcher Anteil des Verkaufspreises dein Gewinn ist.\n"
                        + (gewinn > 0 ? "Ohne Verlust könntest du noch bis zu " + Fmt.Eur(gewinn) + " Rabatt geben" + (netto > 0 ? " (" + (gewinn / netto * 100).ToString("0") + " % vom jetzigen Preis)" : "") + "." : "Du liegst unter deinen Kosten – Rabatt verringern oder Preise erhöhen.")
                        + "\nKosten = Filament, Strom, Verschleiß und Arbeitszeit aus deinen Einstellungen; Zubehör zum Lagerpreis; Versand/Lieferung ohne Gewinn."
                        + (unbekannt > 0 ? "\n" + unbekannt + " Position(en) ohne bekannte Kosten zählen als 0 €." : ""));
                    string rabText = rab > 0 ? "Zwischensumme " + Fmt.Eur(sum) + "   ·   Rabatt −" + Fmt.Eur(rab) + "   ·   " : "";
                    sum -= rab;
                    if (cMwst.Checked)
                    {
                        double ust = Math.Round(sum * (double)nSatz.Value / 100.0, 2);
                        lSumme.Text = rabText + "Netto " + Fmt.Eur(sum) + "   ·   MwSt. " + nSatz.Value + " % " + Fmt.Eur(ust) + "   ·   Gesamt " + Fmt.Eur(sum + ust);
                    }
                    else lSumme.Text = rabText + "Summe: " + Fmt.Eur(sum);
                    termin();
                };
                nRabatt.ValueChanged += (s, a) => rechnen(); cRabArt.SelectedIndexChanged += (s, a) => rechnen();
                cMwst.CheckedChanged += (s, a) => rechnen(); nSatz.ValueChanged += (s, a) => rechnen();
                g.CellEndEdit += (s, a) =>
                {
                    if (a.RowIndex >= 0 && a.RowIndex < posten.Count)
                    {
                        var pp = posten[a.RowIndex];
                        if (a.ColumnIndex == 2) pp.Manuell = Math.Abs(ShopLinks.PreisLesen(Convert.ToString(g.Rows[a.RowIndex].Cells[2].Value)) - pp.Preis) > 0.001 || pp.Manuell;
                        if (a.ColumnIndex == 1 && pp.E != null && !pp.Manuell && pp.E.Quelle > 0)
                        {
                            int m; int menge = int.TryParse(Convert.ToString(g.Rows[a.RowIndex].Cells[1].Value), out m) && m > 0 ? m : 1;
                            g.Rows[a.RowIndex].Cells[2].Value = Preis.FuerMenge(pp.E, menge, st).Verkauf.ToString("0.00", de);
                        }
                    }
                    rechnen();
                };
                d.Controls.Add(g);
                y += 306;
                // weitere Positionen: Zubehoer aus dem Lager, freie Zeile, entfernen
                var bZub = new Button { Text = "＋  Zubehör aus Lager …", Left = 16, Top = y, Width = 190, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var bFrei = new Button { Text = "＋  Position / Modell …", Left = 212, Top = y, Width = 150, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var bWeg = new Button { Text = "Position entfernen", Left = 368, Top = y, Width = 150, Height = 30, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var cTech = new CheckBox { Left = 530, Top = y + 5, Width = 300, Text = "Filament und Druckzeit mit angeben", Checked = daten.Technik, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                Design.Knopf(bZub, false); Design.Knopf(bFrei, false); Design.Knopf(bWeg, false);
                d.Controls.Add(bZub); d.Controls.Add(bFrei); d.Controls.Add(bWeg); d.Controls.Add(cTech);
                Action<Posten> neu = np => { posten.Add(np); g.Rows.Add(np.Text, np.Menge, np.Preis.ToString("0.00", de), Fmt.Eur(np.Preis * np.Menge)); };
                bFrei.Click += (s, a) =>
                {
                    g.EndEdit();
                    List<Eintrag> alle;
                    lock (bib.Sperre) alle = bib.Eintraege.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
                    using (var w = new Form { Text = "Position hinzufügen", Width = 900, Height = 680, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(10f), BackColor = Design.Flaeche, MinimizeBox = false, ShowInTaskbar = false })
                    {
                        var oben = new Panel { Dock = DockStyle.Top, Height = 66, Padding = new Padding(10, 6, 10, 6) };
                        var hl = new Label { Dock = DockStyle.Top, Height = 22, ForeColor = Design.Leise, Text = "Modelle anklicken (Haken) – beliebig viele, auch nacheinander mit verschiedenen Suchbegriffen:" };
                        var such = new TextBox { Dock = DockStyle.Top };
                        oben.Controls.Add(such); oben.Controls.Add(hl);
                        var bilder = new ImageList { ImageSize = new Size(96, 96), ColorDepth = ColorDepth.Depth32Bit };
                        var lv = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = bilder, CheckBoxes = true, MultiSelect = false, BorderStyle = BorderStyle.None, HideSelection = false };
                        var gewaehlt = new List<Eintrag>();            // bleibt beim Weitersuchen erhalten
                        var bildNr = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        bool fuellen = false;
                        Button ok2 = null;
                        Action zaehlen = () => { if (ok2 != null) ok2.Text = gewaehlt.Count == 0 ? "Modell hinzufügen" : gewaehlt.Count + (gewaehlt.Count == 1 ? " Modell hinzufügen" : " Modelle hinzufügen"); };
                        Func<Eintrag, int> bildVon = x =>
                        {
                            int nrB;
                            if (bildNr.TryGetValue(x.Datei, out nrB)) return nrB;
                            nrB = -1;
                            try
                            {
                                string bp = bib.Bild(x);
                                if (File.Exists(bp))
                                    using (var fs = new FileStream(bp, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                                    using (var org = Image.FromStream(fs))
                                    {
                                        var bm = new Bitmap(96, 96);
                                        using (var gr = Graphics.FromImage(bm))
                                        {
                                            gr.Clear(Color.White); gr.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                            double f = Math.Min(96.0 / org.Width, 96.0 / org.Height);
                                            int bw = (int)(org.Width * f), bh = (int)(org.Height * f);
                                            gr.DrawImage(org, (96 - bw) / 2, (96 - bh) / 2, bw, bh);
                                        }
                                        bilder.Images.Add(bm); nrB = bilder.Images.Count - 1;
                                    }
                            }
                            catch (Exception) { }
                            bildNr[x.Datei] = nrB; return nrB;
                        };
                        Action filtern = () =>
                        {
                            string q = such.Text.Trim();
                            var worte = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            var treffer = alle.Where(x => worte.All(wt => (x.Name ?? "").IndexOf(wt, StringComparison.CurrentCultureIgnoreCase) >= 0 || (x.Datei ?? "").IndexOf(wt, StringComparison.CurrentCultureIgnoreCase) >= 0)).Take(150).ToList();
                            // bereits angehakte immer oben zeigen
                            treffer = gewaehlt.Concat(treffer.Where(x => !gewaehlt.Contains(x))).ToList();
                            fuellen = true;
                            lv.BeginUpdate(); lv.Items.Clear();
                            foreach (var x in treffer)
                            {
                                string pr = x.Quelle > 0 ? Fmt.Eur(Preis.Fuer(x, st).Verkauf) : "kein Preis";
                                var it = new ListViewItem(Path.GetFileNameWithoutExtension(x.Name) + "\n" + pr, bildVon(x)) { Tag = x, Checked = gewaehlt.Contains(x) };
                                lv.Items.Add(it);
                            }
                            lv.EndUpdate();
                            fuellen = false;
                        };
                        lv.ItemChecked += (s2, a2) =>
                        {
                            if (fuellen) return;
                            var x = (Eintrag)a2.Item.Tag;
                            if (a2.Item.Checked) { if (!gewaehlt.Contains(x)) gewaehlt.Add(x); } else gewaehlt.Remove(x);
                            zaehlen();
                        };
                        // Klick aufs Bild schaltet den Haken um
                        lv.MouseClick += (s2, a2) =>
                        {
                            var hit = lv.HitTest(a2.Location);
                            if (hit.Item != null && hit.Location != ListViewHitTestLocations.StateImage) hit.Item.Checked = !hit.Item.Checked;
                        };
                        var tim = new System.Windows.Forms.Timer { Interval = 250 };
                        tim.Tick += (s2, a2) => { tim.Stop(); filtern(); };
                        such.TextChanged += (s2, a2) => { tim.Stop(); tim.Start(); };
                        var un = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
                        var ab2 = new Button { Text = "Abbrechen", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
                        ok2 = new Button { Text = "Modell hinzufügen", AutoSize = true, Height = 32 };
                        var fr2 = new Button { Text = "Freie Position", AutoSize = true, Height = 32 };
                        Design.Knopf(ok2, true); Design.Knopf(ab2, false); Design.Knopf(fr2, false);
                        un.Controls.Add(ab2); un.Controls.Add(ok2); un.Controls.Add(fr2);
                        w.Controls.Add(lv); w.Controls.Add(un); w.Controls.Add(oben);
                        w.CancelButton = ab2;
                        int ergebnis = 0; // 1 = Modelle, 2 = frei
                        ok2.Click += (s2, a2) =>
                        {
                            if (gewaehlt.Count == 0 && lv.SelectedItems.Count > 0) gewaehlt.Add((Eintrag)lv.SelectedItems[0].Tag);
                            if (gewaehlt.Count == 0 && lv.Items.Count == 1) gewaehlt.Add((Eintrag)lv.Items[0].Tag);
                            if (gewaehlt.Count == 0) { MessageBox.Show(w, "Bitte erst ein oder mehrere Modelle anklicken (Haken setzen).", "Position hinzufügen"); return; }
                            ergebnis = 1; w.DialogResult = DialogResult.OK;
                        };
                        fr2.Click += (s2, a2) => { ergebnis = 2; w.DialogResult = DialogResult.OK; };
                        lv.ItemActivate += (s2, a2) => { if (lv.SelectedItems.Count > 0) { var x = (Eintrag)lv.SelectedItems[0].Tag; if (!gewaehlt.Contains(x)) gewaehlt.Add(x); ergebnis = 1; w.DialogResult = DialogResult.OK; } };
                        such.KeyDown += (s2, a2) =>
                        {
                            if (a2.KeyCode == Keys.Down && lv.Items.Count > 0) { lv.Focus(); lv.Items[0].Selected = true; lv.Items[0].Focused = true; a2.Handled = true; }
                        };
                        w.Shown += (s2, a2) => such.Focus();
                        w.FormClosed += (s2, a2) => { tim.Dispose(); bilder.Dispose(); };
                        filtern();
                        if (w.ShowDialog(d) != DialogResult.OK) return;
                        if (ergebnis == 2)
                        {
                            neu(new Posten { Text = "Neue Position", Menge = 1, Preis = 0, KostenStk = 0 });
                            g.CurrentCell = g.Rows[g.Rows.Count - 1].Cells[0]; g.BeginEdit(true);
                        }
                        else
                        {
                            foreach (var x in gewaehlt)
                            {
                                // schon im Angebot? dann Menge erhoehen statt doppelte Zeile
                                int vorh = posten.FindIndex(pp => pp.E != null && pp.E.Datei == x.Datei);
                                if (vorh >= 0)
                                {
                                    posten[vorh].Menge++; g.Rows[vorh].Cells[1].Value = posten[vorh].Menge;
                                    if (!posten[vorh].Manuell && x.Quelle > 0) g.Rows[vorh].Cells[2].Value = Preis.FuerMenge(x, posten[vorh].Menge, st).Verkauf.ToString("0.00", de);
                                    continue;
                                }
                                neu(new Posten { E = x, Text = Path.GetFileNameWithoutExtension(x.Name), Menge = 1, Preis = x.Quelle > 0 ? Preis.Fuer(x, st).Verkauf : 0 });
                            }
                        }
                        rechnen();
                    }
                };
                bWeg.Click += (s, a) =>
                {
                    if (g.CurrentRow == null || posten.Count == 0) return;
                    g.EndEdit(); int i = g.CurrentRow.Index;
                    if (i < 0 || i >= posten.Count) return;
                    posten.RemoveAt(i); g.Rows.RemoveAt(i); rechnen();
                };
                bZub.Click += (s, a) =>
                {
                    g.EndEdit();
                    var teile = lager.Teile.OrderBy(x => x.Kategorie == "Zubehör" ? 0 : 1).ThenBy(x => x.Name).ToList();
                    if (teile.Count == 0) { MessageBox.Show(d, "Im Lager „Ersatzteile & Zubehör“ ist noch nichts angelegt. Lege dort z. B. Schrauben, Muttern oder Anhänger mit Preis an – oder nimm eine freie Position.", "Zubehör"); return; }
                    using (var w = new Form { Text = "Zubehör hinzufügen", Width = 520, Height = 460, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(10f), BackColor = Design.Flaeche, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
                    {
                        var hl = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(10, 8, 10, 0), ForeColor = Design.Leise, Text = "Anhaken, was dazukommt (Preis und Menge kannst du danach ändern):" };
                        var cl = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
                        foreach (var x in teile) cl.Items.Add(x.Name + "  ·  " + x.Kategorie + (x.Preis > 0 ? "  ·  " + Fmt.Eur(x.Preis) : "") + (x.Anzahl > 0 ? "  (" + x.Anzahl + " da)" : ""));
                        var un = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8) };
                        var ok2 = new Button { Text = "Hinzufügen", AutoSize = true, Height = 32, DialogResult = DialogResult.OK };
                        var ab2 = new Button { Text = "Abbrechen", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
                        Design.Knopf(ok2, true); Design.Knopf(ab2, false);
                        un.Controls.Add(ab2); un.Controls.Add(ok2);
                        w.Controls.Add(cl); w.Controls.Add(un); w.Controls.Add(hl);
                        w.AcceptButton = ok2; w.CancelButton = ab2;
                        if (w.ShowDialog(d) != DialogResult.OK) return;
                        foreach (int i in cl.CheckedIndices) neu(new Posten { Text = teile[i].Name, Menge = 1, Preis = teile[i].Preis, KostenStk = teile[i].Preis });
                        rechnen();
                    }
                };
                y += 38;
                lSumme.Top = y; d.Controls.Add(lSumme);
                y += 30;
                lGewinn.Left = 368; lGewinn.Top = y; lGewinn.Width = 458;
                d.Controls.Add(lGewinn);
                // Uebergabe: Selbstabholung oder Versand (Versand = eigene Position, Preis in der Tabelle aenderbar)
                var lUeb = lab("Übergabe", 16, y + 4); lUeb.Anchor = AnchorStyles.Left | AnchorStyles.Bottom; lUeb.BringToFront();
                var cUeb = new ComboBox { Left = 90, Top = y, Width = 260, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                cUeb.Items.AddRange(new object[] { "Keine Angabe", "Selbstabholung", "Verpackung & Versand", "Lieferung durch mich" });
                d.Controls.Add(cUeb); cUeb.BringToFront();
                string lief = daten.Lieferung ?? "";
                cUeb.SelectedIndex = lief == "abholung" ? 1 : lief == "versand" ? 2 : lief == "liefern" ? 3 : posten.Any(x => x.Versand) ? 2 : 0;
                int uebVorher = cUeb.SelectedIndex;
                cUeb.SelectedIndexChanged += (s, a) =>
                {
                    g.EndEdit();
                    if (cUeb.SelectedIndex == uebVorher) return;
                    uebVorher = cUeb.SelectedIndex;
                    int vi = posten.FindIndex(x => x.Versand);
                    if (vi >= 0) { posten.RemoveAt(vi); g.Rows.RemoveAt(vi); }
                    if (cUeb.SelectedIndex >= 2)
                    {
                        bool versand = cUeb.SelectedIndex == 2;
                        double pr = versand ? st.AngebotVersandPreis : st.AngebotLieferPreis;
                        neu(new Posten { Text = versand ? "Verpackung & Versand" : "Lieferung (persönliche Auslieferung)", Menge = 1, Preis = pr, Versand = true });
                        if (pr <= 0) { g.CurrentCell = g.Rows[g.Rows.Count - 1].Cells[2]; g.BeginEdit(true); }
                    }
                    rechnen();
                };
                y += 34;
                if (!re)
                {
                    lab("Fertig", 16, y + 4).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                    cTerm = new ComboBox { Left = 90, Top = y, Width = 170, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                    cTerm.Items.AddRange(new object[] { "Keine Angabe", "Tage nach Zusage", "Fester Termin" });
                    nTerm = new NumericUpDown { Left = 266, Top = y, Width = 60, Minimum = 1, Maximum = 365, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                    dTerm = new DateTimePicker { Left = 266, Top = y, Width = 110, Format = DateTimePickerFormat.Short, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                    lTerm = new Label { Left = 384, Top = y - 3, Width = 442, Height = 32, ForeColor = Design.Leise, Font = Design.Schrift(8.25f), UseMnemonic = false, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
                    int t0 = Liefertermin.TageAus(daten.Termin); var d0 = Liefertermin.DatumAus(daten.Termin);
                    if (t0 > 0) nTerm.Value = Math.Min(365, t0); if (d0 > DateTime.MinValue) dTerm.Value = d0;
                    cTerm.SelectedIndex = d0 > DateTime.MinValue ? 2 : t0 > 0 || istNeu ? 1 : 0;
                    if (!istNeu && t0 == 0 && d0 == DateTime.MinValue) termEigen = false;   // altes Angebot ohne Termin: beim Einschalten vorschlagen
                    nTerm.ValueChanged += (s, a) => { if (!termSetzt) { termEigen = true; termin(); } }; dTerm.ValueChanged += (s, a) => { if (!termSetzt) { termEigen = true; termin(); } };
                    cTerm.SelectedIndexChanged += (s, a) => termin();
                    d.Controls.Add(cTerm); d.Controls.Add(nTerm); d.Controls.Add(dTerm); d.Controls.Add(lTerm);
                    y += 34;
                }
                // Rabatt mit optionalem Grund (erscheint in der PDF)
                lab("Rabatt", 16, y + 4).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                nRabatt.Left = 90; nRabatt.Top = y; cRabArt.Left = 164; cRabArt.Top = y;
                lab("wofür (optional)", 230, y + 4).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                var tRabGrund = new TextBox { Left = 340, Top = y, Width = 486, Text = daten.RabattGrund ?? "", Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
                new ToolTip().SetToolTip(tRabGrund, "z. B. „Stammkunde“, „Mengenrabatt“, „Weihnachtsaktion“ – steht in der PDF hinter „Rabatt“");
                d.Controls.Add(nRabatt); d.Controls.Add(cRabArt); d.Controls.Add(tRabGrund);
                y += 34;
                // Zahlungsart + Zahlungsdaten (IBAN / PayPal-Adresse), werden gemerkt
                lab("Zahlung", 16, y + 4).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                var cZahl = new ComboBox { Left = 90, Top = y, Width = 260, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                cZahl.Items.AddRange(ZahlArten);
                cZahl.SelectedIndex = Math.Max(0, Array.IndexOf(ZahlArten, daten.Zahlung ?? ""));
                lab("Zahlungsdaten", 362, y + 4).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                var tZahl = new TextBox { Left = 460, Top = y, Width = 366, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
                    Text = daten.ZahlDaten ?? st.AngebotZahlDaten ?? "" };
                var tip = new ToolTip(); tip.SetToolTip(tZahl, "z. B. „IBAN DE.. · PayPal: name@beispiel.de“ – erscheint im Angebot unter der Zahlungsart");
                d.Controls.Add(cZahl); d.Controls.Add(tZahl);
                y += 34;
                lab("Text unter der Tabelle", 16, y).Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
                y += 20;
                var tFuss = new TextBox { Left = 16, Top = y, Width = 810, Height = 60, Multiline = true, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom, Text = daten.Fuss ?? "" };
                d.Controls.Add(tFuss);
                y += 70;
                var ok = new Button { Text = istNeu ? "📄  PDF erstellen" : "💾  Speichern + PDF", Left = 560, Top = y, Width = 150, Height = 34, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var ab = new Button { Text = "Abbrechen", Left = 716, Top = y, Width = 110, Height = 34, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var bMail = new Button { Text = "✉  PDF + E-Mail", Left = 254, Top = y, Width = 145, Height = 34, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var bWa = new Button { Text = "💬  PDF + WhatsApp", Left = 405, Top = y, Width = 149, Height = 34, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                Design.Knopf(ok, true); Design.Knopf(ab, false); Design.Knopf(bMail, false); Design.Knopf(bWa, false);
                d.Controls.Add(ok); d.Controls.Add(ab); d.Controls.Add(bMail); d.Controls.Add(bWa); d.CancelButton = ab;
                // Groesse erst setzen, wenn alles platziert ist; Anker danach neu berechnen lassen,
                // sonst rutschen die unteren Knoepfe aus dem Fenster (auch beim Maximieren)
                var anker = new List<KeyValuePair<Control, AnchorStyles>>();
                foreach (Control c in d.Controls) { anker.Add(new KeyValuePair<Control, AnchorStyles>(c, c.Anchor)); c.Anchor = AnchorStyles.Left | AnchorStyles.Top; }
                d.ClientSize = new Size(d.ClientSize.Width, y + 34 + 14);
                foreach (var kv in anker) kv.Key.Anchor = kv.Value;
                int maxH = Screen.FromPoint(Cursor.Position).WorkingArea.Height - 20;
                if (d.Height > maxH) d.Height = Math.Max(500, maxH);   // Tabelle wird dann kleiner, unten bleibt alles sichtbar
                d.MinimumSize = new Size(760, Math.Min(d.Height, 600));
                rechnen();
                Action<int> speichern = modus =>
                {
                    g.EndEdit(); rechnen();
                    try
                    {
                        if (re && (tAbs.Lines.Count(x => x.Trim().Length > 0) < 3 || tSteuer.Text.Trim().Length == 0 || tKunde.Lines.Count(x => x.Trim().Length > 0) < 2)
                            && MessageBox.Show(d, "Einer Rechnung fehlen vermutlich Pflichtangaben:\n\n• Absender: vollständiger Name und Anschrift (mind. 3 Zeilen)\n• deine Steuernummer (oder USt-IdNr.)\n• Kunde: Name und Anschrift\n\nTrotzdem erstellen?", "Rechnung", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                        string ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), re ? "3D-Druck-Manager Rechnungen" : "3D-Druck-Manager Angebote");
                        Directory.CreateDirectory(ordner);
                        string kunde = (tKunde.Lines.FirstOrDefault(x => x.Trim().Length > 0) ?? "").Trim();
                        string name = art + " " + tNr.Text.Trim() + (kunde.Length > 0 ? " " + kunde : "");
                        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, ' ');
                        string pfad = Path.Combine(ordner, name.Trim() + ".pdf");
                        if (istNeu) daten.Datum = DateTime.Now;
                        if (re) { daten.Leistungsdatum = dLeist.Value.Date; daten.Steuernummer = tSteuer.Text.Trim(); st.Steuernummer = daten.Steuernummer; }
                        daten.Termin = re || cTerm.SelectedIndex == 0 ? "" : cTerm.SelectedIndex == 1 ? "tage:" + (int)nTerm.Value : "datum:" + dTerm.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        daten.Zahlung = cZahl.SelectedIndex > 0 ? (string)cZahl.SelectedItem : "";
                        druck = daten; druckNr = tNr.Text.Trim(); druckTage = (int)nTage.Value;
                        druckRabatt = (double)nRabatt.Value; druckRabattProzent = cRabArt.SelectedIndex == 0; druckRabattGrund = tRabGrund.Text.Trim();
                        zahlArt = cZahl.SelectedIndex > 0 ? (string)cZahl.SelectedItem : ""; zahlDaten = tZahl.Text.Trim();
                        string liefNeu = cUeb.SelectedIndex == 1 ? "abholung" : cUeb.SelectedIndex == 2 ? "versand" : cUeb.SelectedIndex == 3 ? "liefern" : "";
                        Erzeugen(pfad, bib, posten, tAbs.Text, tKunde.Text, tNr.Text.Trim(), (int)nTage.Value, cKlein.Checked, tFuss.Text, cTech.Checked, daten.Datum, liefNeu, cMwst.Checked ? (double)nSatz.Value : -1);
                        daten.Zahlung = cZahl.SelectedIndex > 0 ? (string)cZahl.SelectedItem : ""; daten.ZahlDaten = tZahl.Text.Trim(); st.AngebotZahlDaten = daten.ZahlDaten;
                        daten.Rabatt = (double)nRabatt.Value; daten.RabattProzent = cRabArt.SelectedIndex == 0; daten.RabattGrund = tRabGrund.Text.Trim();
                        daten.MwSt = cMwst.Checked; daten.MwStSatz = (double)nSatz.Value; st.AngebotMwSt = cMwst.Checked; st.AngebotMwStSatz = (double)nSatz.Value;
                        daten.Lieferung = liefNeu;
                        var vp = posten.FirstOrDefault(x => x.Versand);
                        if (vp != null && vp.Preis > 0) { if (liefNeu == "liefern") st.AngebotLieferPreis = vp.Preis; else if (liefNeu == "versand") st.AngebotVersandPreis = vp.Preis; }
                        // alte PDF (anderer Name, z. B. Kunde geaendert) entfernen
                        if (!string.IsNullOrEmpty(daten.Pdf) && !string.Equals(daten.Pdf, pfad, StringComparison.OrdinalIgnoreCase) && File.Exists(daten.Pdf)) try { File.Delete(daten.Pdf); } catch (Exception) { }
                        daten.Nr = tNr.Text.Trim(); daten.Kunde = tKunde.Text; daten.Absender = tAbs.Text; daten.Fuss = tFuss.Text; daten.Tage = (int)nTage.Value;
                        daten.Klein = cKlein.Checked; daten.Technik = cTech.Checked; daten.Pdf = pfad; daten.Geaendert = DateTime.Now;
                        daten.Posten = posten.Select(x => new AngebotPosten { Datei = x.E != null ? x.E.Datei : null, Text = x.Text, Menge = x.Menge, Preis = x.Preis, Versand = x.Versand, Manuell = x.Manuell, KostenStk = x.KostenStk }).ToList();
                        if (string.IsNullOrEmpty(daten.Status)) daten.Status = "offen";
                        AngebotSpeicher.Speichern(daten);
                        st.AngebotTechnik = cTech.Checked;
                        if (re) st.RechnungFuss = tFuss.Text; else st.AngebotFuss = tFuss.Text;
                        st.AngebotKleinunternehmer = cKlein.Checked;
                        if (istNeu) { if (re) st.RechnungNummer = nr; else st.AngebotNummer = nr; }
                        if (!re) { st.AngebotAbsender = tAbs.Text; } else st.RechnungAbsender = tAbs.Text;
                        bib.SpeichereEinst();
                        erstellt = true;
                        if (modus == 1) AngebotSenden.Email(d, daten);
                        else if (modus == 2) AngebotSenden.WhatsApp(d, daten);
                        else try { Process.Start(new ProcessStartInfo(pfad) { UseShellExecute = true }); } catch (Exception) { }
                        d.DialogResult = DialogResult.OK;
                    }
                    catch (IOException ex) { MessageBox.Show(d, "Die PDF ist vermutlich noch geöffnet – bitte schließen und erneut speichern.\n\n" + ex.Message, "Angebot"); }
                    catch (Exception ex) { MessageBox.Show(d, art + " konnte nicht erstellt werden: " + ex.Message, art); }
                };
                ok.Click += (s, a) => speichern(0);
                bMail.Click += (s, a) => speichern(1);
                bWa.Click += (s, a) => speichern(2);
                d.ShowDialog(owner);
            }
            return erstellt;
        }

        static void Erzeugen(string pfad, Bibliothek bib, List<Posten> posten, string absender, string kunde, string nr, int tage, bool klein, string fuss, bool technik, DateTime datum, string lieferung, double mwst)
        {
            var pdf = new PdfSchreiber();
            Color text = Color.FromArgb(15, 23, 42), leise = Color.FromArgb(100, 116, 139), akzent = Color.FromArgb(37, 99, 235), rand = Color.FromArgb(226, 232, 240);
            float L = 50, R = PdfSchreiber.B - 50;
            // Kopf: Logo links, Absender rechts
            if (Logo.Bild != null)
            {
                // Seitenverhaeltnis behalten, max. 220 x 100 pt
                float lb = 220, lh = lb * Logo.Bild.Height / Logo.Bild.Width;
                if (lh > 100) { lh = 100; lb = lh * Logo.Bild.Width / Logo.Bild.Height; }
                pdf.Bild(Logo.Bild, L, 36 + (100 - lh) / 2, lb, lh);
            }
            float ya = 50;
            foreach (var z in (absender ?? "").Replace("\r", "").Split('\n').Where(x => x.Trim().Length > 0))
            { pdf.Text(R, ya, z.Trim(), ya == 50 ? 11 : 9, ya == 50, ya == 50 ? text : leise, 1); ya += 14; }
            // E-Mail immer im Briefkopf
            if ((absender ?? "").IndexOf(EMAIL, StringComparison.OrdinalIgnoreCase) < 0) { pdf.Text(R, ya, "E-Mail: " + EMAIL, 9, false, akzent, 1); ya += 14; }
            bool re = druck != null && druck.IstRechnung;
            if (re && !string.IsNullOrEmpty(druck.Steuernummer) && (absender ?? "").IndexOf(druck.Steuernummer, StringComparison.OrdinalIgnoreCase) < 0)
            { pdf.Text(R, ya, "Steuernummer: " + druck.Steuernummer, 9, false, leise, 1); ya += 14; }
            pdf.Linie(L, 150, R, 150, rand, 1);
            // Empfaenger
            float y = 182;
            pdf.Text(L, y - 14, "An", 8, false, leise);
            foreach (var z in (kunde ?? "").Replace("\r", "").Split('\n').Where(x => x.Trim().Length > 0)) { pdf.Text(L, y, z.Trim(), 10.5f, false, text); y += 15; }
            // Angebotsdaten rechts
            var de = new CultureInfo("de-DE");
            float yr = 182;
            Action<string, string> zeile = (a, b) => { pdf.Text(R - 130, yr, a, 9, false, leise); pdf.Text(R, yr, b, 9, true, text, 1); yr += 15; };
            if (re)
            {
                zeile("Rechnungs-Nr.", nr);
                zeile("Rechnungsdatum", datum.ToString("dd.MM.yyyy"));
                zeile("Leistungsdatum", druck.Leistungsdatum.ToString("dd.MM.yyyy"));
                zeile("Zahlbar bis", datum.AddDays(tage).ToString("dd.MM.yyyy"));
                if (!string.IsNullOrEmpty(druck.BezugNr)) zeile("Zu Angebot", druck.BezugNr);
            }
            else
            {
                zeile("Angebots-Nr.", nr);
                zeile("Datum", datum.ToString("dd.MM.yyyy"));
                zeile("Gültig bis", datum.AddDays(tage).ToString("dd.MM.yyyy"));
            }
            y = Math.Max(y, yr) + 30;
            pdf.Text(L, y, re ? "Rechnung" : "Angebot", 22, true, text); y += 30;
            // Tabelle
            float cPos = L, cBild = L + 28, cText = L + 78, cMenge = R - 170, cPreis = R - 85, cGes = R;
            Action kopfzeile = () =>
            {
                pdf.Rechteck(L, y - 13, R - L, 22, Color.FromArgb(241, 245, 249));
                pdf.Text(cPos + 4, y + 2, "POS", 7.5f, true, leise); pdf.Text(cText, y + 2, "BESCHREIBUNG", 7.5f, true, leise);
                pdf.Text(cMenge, y + 2, "MENGE", 7.5f, true, leise, 1); pdf.Text(cPreis, y + 2, "EINZELPREIS", 7.5f, true, leise, 1); pdf.Text(cGes - 4, y + 2, "GESAMT", 7.5f, true, leise, 1);
                y += 22;
            };
            kopfzeile();
            double summe = 0; int pos = 0;
            foreach (var p in posten)
            {
                if (y > PdfSchreiber.H - 170) { Fusszeile(pdf, absender, leise, rand); pdf.NeueSeite(); y = 60; kopfzeile(); }
                pos++;
                float hoehe = 44;
                pdf.Text(cPos + 6, y + 18, pos.ToString(), 9.5f, false, leise);
                try
                {
                    string bild = p.E != null ? bib.Bild(p.E) : null;
                    if (bild != null && File.Exists(bild)) using (var fs = new FileStream(bild, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) using (var img = Image.FromStream(fs)) pdf.Bild(img, cBild, y, 40, 40);
                }
                catch (Exception) { }
                pdf.Absatz(cText, y + 14, cMenge - cText - 60, p.Text, 10, true, text);
                if (technik && p.E != null && p.E.Quelle > 0)
                    pdf.Text(cText, y + 30, "ca. " + Fmt.Gramm(p.E.Gramm / p.E.Platte) + " Filament · Druckzeit " + Fmt.Zeit(p.E.Sekunden / p.E.Platte) + " je Stück" + (p.E.GX > 0 ? string.Format(" · {0:0}×{1:0}×{2:0} mm", p.E.GX, p.E.GY, p.E.GZ) : ""), 8, false, leise);
                pdf.Text(cMenge, y + 18, p.Menge.ToString(), 10, false, text, 1);
                pdf.Text(cPreis, y + 18, Fmt.Eur(p.Preis), 10, false, text, 1);
                pdf.Text(cGes - 4, y + 18, Fmt.Eur(p.Preis * p.Menge), 10, true, text, 1);
                summe += p.Preis * p.Menge;
                y += hoehe;
                pdf.Linie(L, y - 2, R, y - 2, rand);
            }
            y += 14;
            double rabatt = AngebotDaten.RabattVon(summe, druckRabatt, druckRabattProzent);
            if (rabatt > 0)
            {
                pdf.Text(R - 190, y - 4, "Zwischensumme", 10, false, leise);
                pdf.Text(R - 8, y - 4, Fmt.Eur(summe), 10, false, text, 1);
                y += 16;
                string rt = "abzgl. Rabatt" + (druckRabattProzent ? " " + druckRabatt.ToString("0.##", new CultureInfo("de-DE")) + " %" : "");
                if (!string.IsNullOrEmpty(druckRabattGrund)) rt += " (" + druckRabattGrund + ")";
                pdf.Text(R - 105, y - 4, rt, 10, false, leise, 1);
                pdf.Text(R - 8, y - 4, "−" + Fmt.Eur(rabatt), 10, false, Color.FromArgb(21, 128, 61), 1);
                y += 22;
                summe -= rabatt;
            }
            if (mwst >= 0)
            {
                double ust = Math.Round(summe * mwst / 100.0, 2);
                pdf.Text(R - 190, y - 4, "Summe netto", 10, false, leise);
                pdf.Text(R - 8, y - 4, Fmt.Eur(summe), 10, false, text, 1);
                y += 16;
                pdf.Text(R - 190, y - 4, "zzgl. " + mwst.ToString("0.#", new CultureInfo("de-DE")) + " % MwSt.", 10, false, leise);
                pdf.Text(R - 8, y - 4, Fmt.Eur(ust), 10, false, text, 1);
                y += 22;
                summe += ust;
            }
            pdf.Rechteck(R - 200, y - 14, 200, 28, Color.FromArgb(239, 246, 255));
            pdf.Text(R - 190, y + 4, mwst >= 0 ? "Gesamt brutto" : "Gesamtsumme", 11, true, text);
            pdf.Text(R - 8, y + 4, Fmt.Eur(summe), 13, true, akzent, 1);
            y += 34;
            if (klein) { pdf.Text(R, y, "Gemäß § 19 UStG wird keine Umsatzsteuer berechnet.", 8.5f, false, leise, 1); y += 18; }
            if (lieferung == "abholung") { pdf.Text(L, y, "Übergabe: Selbstabholung nach Absprache – keine Versandkosten.", 10, true, text); y += 18; }
            else if (lieferung == "versand") { pdf.Text(L, y, "Übergabe: Versand – Verpackung und Versand sind im Gesamtpreis enthalten.", 10, true, text); y += 18; }
            else if (lieferung == "liefern") { pdf.Text(L, y, "Übergabe: Persönliche Auslieferung nach Terminabsprache – im Gesamtpreis enthalten.", 10, true, text); y += 18; }
            string fertig = re || druck == null ? "" : Liefertermin.Satz(druck);
            if (fertig.Length > 0) { pdf.Text(L, y, "Fertigstellung: " + fertig + ".", 10, true, text); y += 18; }
            if (!string.IsNullOrEmpty(zahlArt))
            {
                string zt = re ? (zahlArt.StartsWith("Bar") ? "Zahlung: " + zahlArt + "." : "Zahlung: " + zahlArt.Replace("Vorkasse per ", "") + " – bitte bis " + datum.AddDays(tage).ToString("dd.MM.yyyy") + " unter Angabe der Rechnungsnummer " + nr + ".")
                    : "Zahlung: " + zahlArt + (zahlArt.StartsWith("Vorkasse") ? " – die Fertigung beginnt nach Zahlungseingang." : ".");
                pdf.Text(L, y, zt, 10, true, text); y += 16;
                if (!string.IsNullOrEmpty(zahlDaten)) { pdf.Text(L, y, zahlDaten, 9.5f, false, leise); y += 16; }
                y += 2;
            }
            y += 14;
            if (!string.IsNullOrWhiteSpace(fuss)) pdf.Absatz(L, y, R - L, fuss, 9.5f, false, text);
            Fusszeile(pdf, absender, leise, rand);
            pdf.Speichern(pfad);
        }

        static void Fusszeile(PdfSchreiber pdf, string absender, Color leise, Color rand)
        {
            float y = PdfSchreiber.H - 40;
            pdf.Linie(50, y - 14, PdfSchreiber.B - 50, y - 14, rand);
            string z = string.Join("  ·  ", (absender ?? "").Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0));
            if (z.IndexOf(Angebot.EMAIL, StringComparison.OrdinalIgnoreCase) < 0) z += (z.Length > 0 ? "  ·  " : "") + Angebot.EMAIL;
            pdf.Text(PdfSchreiber.B / 2, y, z, 7.5f, false, leise, 2);
        }
    }

    // ------------------------------------------------------------------ gespeicherte Angebote
    public class AngebotPosten { public string Datei { get; set; } public string Text { get; set; } public int Menge { get; set; } public double Preis { get; set; } public bool Versand { get; set; } public bool Manuell { get; set; } public double KostenStk { get; set; } }

    public class AngebotDaten
    {
        public string Nr { get; set; }
        public DateTime Datum { get; set; }
        public DateTime Geaendert { get; set; }
        public int Tage { get; set; }
        public string Absender { get; set; }
        public string Kunde { get; set; }
        public string Fuss { get; set; }
        public bool Klein { get; set; }
        public bool Technik { get; set; }
        public string Status { get; set; }   // offen, angenommen, abgelehnt
        public string Termin { get; set; }    // Fertigstellung: "tage:4" oder "datum:2026-12-30", leer = keine Angabe
        public string Lieferung { get; set; } // "", abholung, versand, liefern
        public string Art { get; set; }        // null/"Angebot" oder "Rechnung"
        public string BezugNr { get; set; }    // Rechnung: zugehoeriges Angebot; Angebot: erstellte Rechnung
        public DateTime Leistungsdatum { get; set; }
        public string Steuernummer { get; set; }
        public DateTime BezahltAm { get; set; }
        public string KundenAntwort { get; set; }  // angenommen, abgelehnt, frage (über die Antwort-Seite)
        public string KundenText { get; set; }
        public DateTime KundenZeit { get; set; }
        public bool IstRechnung { get { return Art == "Rechnung"; } }
        public DateTime Faellig { get { return Datum.Date.AddDays(Math.Max(1, Tage)); } }
        public bool Ueberfaellig { get { return IstRechnung && Status == "offen" && DateTime.Today > Faellig; } }
        public bool MwSt { get; set; }
        public string Zahlung { get; set; }
        public string ZahlDaten { get; set; }
        public double MwStSatz { get; set; }
        public string Pdf { get; set; }
        public List<AngebotPosten> Posten { get; set; }
        public double Rabatt { get; set; }
        public string RabattGrund { get; set; }
        public bool RabattProzent { get; set; }
        public double Zwischen { get { return (Posten ?? new List<AngebotPosten>()).Sum(x => x.Preis * x.Menge); } }
        public double Netto { get { double z = Zwischen; return z - RabattVon(z, Rabatt, RabattProzent); } }
        public static double RabattVon(double summe, double rabatt, bool prozent)
        {
            if (rabatt <= 0 || summe <= 0) return 0;
            return prozent ? Math.Round(summe * Math.Min(100, rabatt) / 100.0, 2) : Math.Min(rabatt, summe);
        }
        public double Summe { get { double n = Netto; return MwSt ? n + Math.Round(n * MwStSatz / 100.0, 2) : n; } }
        public string KundeKurz { get { return ((Kunde ?? "").Replace("\r", "").Split('\n').FirstOrDefault(x => x.Trim().Length > 0) ?? "").Trim(); } }

        public AngebotDaten AlsRechnung(Einstellungen st)
        {
            var r = Kopie();
            r.Art = "Rechnung"; r.BezugNr = Nr; r.Tage = 14; r.Leistungsdatum = DateTime.Today; r.Steuernummer = st.Steuernummer;
            if (!string.IsNullOrWhiteSpace(st.RechnungAbsender)) r.Absender = st.RechnungAbsender;
            r.Fuss = string.IsNullOrWhiteSpace(st.RechnungFuss) ? "Vielen Dank für Ihren Auftrag!" : st.RechnungFuss;
            if (string.IsNullOrEmpty(r.Zahlung) || r.Zahlung == "Keine Angabe") r.Zahlung = "Vorkasse per Überweisung oder PayPal";
            return r;
        }

        public AngebotDaten Kopie()
        {
            return new AngebotDaten { RabattGrund = RabattGrund, Rabatt = Rabatt, RabattProzent = RabattProzent, Art = Art, Zahlung = Zahlung, ZahlDaten = ZahlDaten, Lieferung = Lieferung, MwSt = MwSt, MwStSatz = MwStSatz, Tage = Tage, Absender = Absender, Kunde = Kunde, Fuss = Fuss, Klein = Klein, Technik = Technik, Status = "offen", Datum = DateTime.Now,
                Posten = (Posten ?? new List<AngebotPosten>()).Select(x => new AngebotPosten { Datei = x.Datei, Text = x.Text, Menge = x.Menge, Preis = x.Preis, Versand = x.Versand, Manuell = x.Manuell, KostenStk = x.KostenStk }).ToList() };
        }
    }

    public static class AngebotSpeicher
    {
        static string DateiFuer(string art) { return Path.Combine(Bibliothek.DatenOrdner, art == "Rechnung" ? "rechnungen.json" : "angebote.json"); }
        static System.Web.Script.Serialization.JavaScriptSerializer Js() { return new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        public static event Action Geaendert;

        public static List<AngebotDaten> Alle(string art = "Angebot")
        {
            string Datei = DateiFuer(art);
            try { if (File.Exists(Datei)) return Js().Deserialize<List<AngebotDaten>>(File.ReadAllText(Datei, Encoding.UTF8)) ?? new List<AngebotDaten>(); }
            catch (Exception) { }
            return new List<AngebotDaten>();
        }

        static void Schreiben(List<AngebotDaten> l, string art)
        {
            string Datei = DateiFuer(art);
            string tmp = Datei + ".tmp";
            File.WriteAllText(tmp, Js().Serialize(l), Encoding.UTF8);
            if (File.Exists(Datei)) File.Replace(tmp, Datei, null); else File.Move(tmp, Datei);
            var h = Geaendert; if (h != null) h();
        }

        // ersetzt das Angebot mit derselben Nummer (bzw. haengt es an)
        public static void Speichern(AngebotDaten a)
        {
            string art = a.IstRechnung ? "Rechnung" : "Angebot";
            var l = Alle(art);
            int i = l.FindIndex(x => string.Equals(x.Nr, a.Nr, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) l[i] = a; else l.Add(a);
            Schreiben(l, art);
        }

        public static void Loeschen(string nr)
        {
            var l = Alle(); l.RemoveAll(x => string.Equals(x.Nr, nr, StringComparison.OrdinalIgnoreCase)); Schreiben(l, "Angebot");
        }
    }

    // ------------------------------------------------------------------ Angebot verschicken
    public static class AngebotSenden
    {
        static string Absender(AngebotDaten a)
        {
            return ((a.Absender ?? "").Replace("\r", "").Split('\n').FirstOrDefault(x => x.Trim().Length > 0) ?? "Ben's 3D Studio").Trim();
        }

        static string Anrede(AngebotDaten a)
        {
            string k = a.KundeKurz;
            return k.Length > 0 && !k.Contains("@") && !k.Any(char.IsDigit) ? "Hallo " + k + "," : "Hallo,";
        }

        public static string Nachricht(AngebotDaten a)
        {
            if (a.IstRechnung)
                return Anrede(a) + "\n\nvielen Dank für Ihren Auftrag! Anbei erhalten Sie meine Rechnung " + a.Nr + " über " + Fmt.Eur(a.Summe) + ".\n"
                    + "Bitte zahlen Sie bis zum " + a.Faellig.ToString("dd.MM.yyyy") + (string.IsNullOrEmpty(a.ZahlDaten) ? "" : " (" + a.ZahlDaten + ")") + ".\n\n"
                    + "Viele Grüße\n" + Absender(a) + "\n" + Angebot.EMAIL;
            return Anrede(a) + "\n\nanbei erhalten Sie mein Angebot " + a.Nr + " über " + Fmt.Eur(a.Summe) + ". Es ist " + Math.Max(1, a.Tage) + " Tage gültig." + (Liefertermin.Satz(a).Length > 0 ? " Fertigstellung " + Liefertermin.Satz(a) + "." : "") + "\n\n"
                + "Bei Fragen melden Sie sich gern.\n\nViele Grüße\n" + Absender(a) + "\n" + Angebot.EMAIL;
        }

        static string Suche(string text, string muster)
        {
            var m = System.Text.RegularExpressions.Regex.Match(text ?? "", muster);
            return m.Success ? m.Value.Trim() : "";
        }

        public static string MailAusKunde(AngebotDaten a) { return Suche(a.Kunde, @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}"); }

        // Telefonnummer international ohne + (z. B. 4917612345678)
        public static string TelefonInternational(string roh)
        {
            string t = new string((roh ?? "").Where(c => char.IsDigit(c) || c == '+').ToArray());
            if (t.StartsWith("+")) return t.Substring(1).Replace("+", "");
            if (t.StartsWith("00")) return t.Substring(2);
            if (t.StartsWith("0")) return "49" + t.Substring(1);
            return t;
        }

        public static string TelefonAusKunde(AngebotDaten a)
        {
            foreach (var z in (a.Kunde ?? "").Replace("\r", "").Split('\n'))
            {
                if (z.Contains("@")) continue;
                string t = Suche(z, @"(\+|00)?[0-9][0-9 /()\-]{6,}[0-9]");
                if (new string(t.Where(char.IsDigit).ToArray()).Length >= 7 && !System.Text.RegularExpressions.Regex.IsMatch(z, @"^\s*\d{5}\s+\D")) return t;
            }
            return "";
        }

        static string Eingabe(IWin32Window owner, string titel, string frage, string vorgabe)
        {
            using (var f = new Form { Text = titel, Width = 440, Height = 170, StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = Design.Schrift(10f), BackColor = Design.Flaeche })
            {
                var l = new Label { Left = 14, Top = 12, Width = 400, Height = 22, Text = frage };
                var t = new TextBox { Left = 14, Top = 38, Width = 396, Text = vorgabe ?? "" };
                var ok = new Button { Text = "OK", Left = 230, Top = 76, Width = 86, Height = 32, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 324, Top = 76, Width = 86, Height = 32, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                f.Controls.AddRange(new Control[] { l, t, ok, ab }); f.AcceptButton = ok; f.CancelButton = ab;
                return f.ShowDialog(owner) == DialogResult.OK ? t.Text.Trim() : null;
            }
        }

        static bool PdfDa(IWin32Window owner, AngebotDaten a)
        {
            if (!string.IsNullOrEmpty(a.Pdf) && File.Exists(a.Pdf)) return true;
            MessageBox.Show(owner, "Die PDF dazu gibt es nicht mehr – bitte zuerst mit „Bearbeiten“ neu speichern.", "Angebot senden");
            return false;
        }

        static void InZwischenablage(string pfad)
        {
            try { var l = new System.Collections.Specialized.StringCollection(); l.Add(pfad); Clipboard.SetFileDropList(l); } catch (Exception) { }
        }

        static void ImOrdnerZeigen(string pfad)
        {
            try { Process.Start("explorer.exe", "/select,\"" + pfad + "\""); } catch (Exception) { }
        }

        // ---------------- WhatsApp: Chat oeffnen, Text vorbelegt, PDF liegt in der Zwischenablage (Strg+V)
        public static void WhatsApp(IWin32Window owner, AngebotDaten a)
        {
            if (!PdfDa(owner, a)) return;
            string tel = TelefonAusKunde(a);
            tel = Eingabe(owner, "Per WhatsApp senden", "Handynummer des Kunden (leer = Kontakt in WhatsApp selbst wählen):", tel);
            if (tel == null) return;
            string nr = TelefonInternational(tel);
            string roh = Nachricht(a);
            if (!a.IstRechnung && LagerRef != null && LagerRef.ServerDa)
            {
                // Antwort-Links, damit die Antwort des Kunden im Programm ankommt
                try
                {
                    Cursor.Current = Cursors.WaitCursor;
                    var r = LagerRef.Server("ang_reg", new Dictionary<string, object> {
                        { "angebot", new Dictionary<string, object> { { "nr", a.Nr }, { "name", a.KundeKurz }, { "summe", Fmt.Eur(a.Summe) } } },
                        { "mail", MailAusKunde(a) ?? "" } });
                    object ja, nein, frage;
                    if (r.TryGetValue("ja", out ja) && r.TryGetValue("nein", out nein) && r.TryGetValue("frage", out frage))
                    {
                        string gruss = "\n\nViele Grüße";
                        int gi = roh.LastIndexOf(gruss, StringComparison.Ordinal);
                        string links = "\n\nSo können Sie antworten:\n✅ Angebot annehmen: " + ja + "\n❌ Ablehnen: " + nein + "\n❓ Frage stellen: " + frage;
                        roh = gi >= 0 ? roh.Substring(0, gi) + links + roh.Substring(gi) : roh + links;
                    }
                }
                catch (Exception) { }
                finally { Cursor.Current = Cursors.Default; }
            }
            string text = Uri.EscapeDataString(roh);
            InZwischenablage(a.Pdf);
            bool ok = false;
            try { Process.Start(new ProcessStartInfo("whatsapp://send?" + (nr.Length > 0 ? "phone=" + nr + "&" : "") + "text=" + text) { UseShellExecute = true }); ok = true; } catch (Exception) { }
            if (!ok)
                try { Process.Start(new ProcessStartInfo(nr.Length > 0 ? "https://wa.me/" + nr + "?text=" + text : "https://web.whatsapp.com/send?text=" + text) { UseShellExecute = true }); ok = true; } catch (Exception) { }
            MessageBox.Show(owner, (ok ? "WhatsApp wird geöffnet, der Text steht schon im Chat.\n\n" : "WhatsApp ließ sich nicht öffnen.\n\n")
                + "Die PDF liegt in der Zwischenablage: im Chat einfach Strg+V drücken und senden.", "Per WhatsApp senden", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------------- E-Mail: mit Anhang ueber das Standard-Mailprogramm (MAPI, z. B. Outlook/Thunderbird), sonst mailto + PDF in der Zwischenablage
        public static Lager LagerRef;   // fuer den Versand ueber den eigenen Server

        public static void Email(IWin32Window owner, AngebotDaten a)
        {
            if (!PdfDa(owner, a)) return;
            // bevorzugt direkt aus dem Programm ueber den eigenen Google-Server (mit Anhang)
            if (LagerRef != null && LagerRef.ServerDa)
            {
                string zu = MailAusKunde(a);
                AnfragenDienst.AntwortDialog(owner, LagerRef, null, zu, a.KundeKurz, a.Pdf, (a.IstRechnung ? "Rechnung " : "Angebot ") + a.Nr + " – " + Absender(a), Nachricht(a));
                return;
            }
            string mail = MailAusKunde(a);
            mail = Eingabe(owner, "Per E-Mail senden", "E-Mail-Adresse des Kunden:", mail);
            if (mail == null) return;
            string betreff = (a.IstRechnung ? "Rechnung " : "Angebot ") + a.Nr + " – " + Absender(a);
            string text = Nachricht(a);
            int r = Mapi.Senden(owner, mail, betreff, text, a.Pdf);
            if (r == 0 || r == 1) return; // gesendet bzw. vom Nutzer abgebrochen
            InZwischenablage(a.Pdf);
            try
            {
                Process.Start(new ProcessStartInfo("mailto:" + Uri.EscapeDataString(mail) + "?subject=" + Uri.EscapeDataString(betreff) + "&body=" + Uri.EscapeDataString(text)) { UseShellExecute = true });
                MessageBox.Show(owner, "Die E-Mail ist vorbereitet. Dein Mailprogramm kann Anhänge nicht automatisch übernehmen –\ndie PDF liegt in der Zwischenablage: in der E-Mail Strg+V drücken (oder aus dem geöffneten Ordner hineinziehen).", "Per E-Mail senden", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ImOrdnerZeigen(a.Pdf);
            }
            catch (Exception ex) { MessageBox.Show(owner, "Es ist kein E-Mail-Programm eingerichtet: " + ex.Message, "Per E-Mail senden"); ImOrdnerZeigen(a.Pdf); }
        }

        static class Mapi
        {
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
            class MapiMessage
            {
                public int reserved; public string subject; public string noteText; public string messageType; public string dateReceived; public string conversationID;
                public int flags; public IntPtr originator; public int recipCount; public IntPtr recips; public int fileCount; public IntPtr files;
            }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
            class MapiRecipDesc { public int reserved; public int recipClass; public string name; public string address; public int eIDSize; public IntPtr entryID; }
            [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
            class MapiFileDesc { public int reserved; public int flags; public int position; public string path; public string name; public IntPtr type; }

            [System.Runtime.InteropServices.DllImport("MAPI32.DLL", CharSet = System.Runtime.InteropServices.CharSet.Ansi)]
            static extern int MAPISendMail(IntPtr session, IntPtr hwnd, MapiMessage message, int flags, int reserved);

            // 0 = ok, 1 = abgebrochen, sonst Fehler
            public static int Senden(IWin32Window owner, string an, string betreff, string text, string datei)
            {
                IntPtr rp = IntPtr.Zero, fp = IntPtr.Zero;
                try
                {
                    var msg = new MapiMessage { subject = betreff, noteText = text.Replace("\n", "\r\n") };
                    if (!string.IsNullOrWhiteSpace(an))
                    {
                        var r = new MapiRecipDesc { recipClass = 1, name = an, address = "SMTP:" + an };
                        rp = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(typeof(MapiRecipDesc)));
                        System.Runtime.InteropServices.Marshal.StructureToPtr(r, rp, false);
                        msg.recipCount = 1; msg.recips = rp;
                    }
                    var f = new MapiFileDesc { position = -1, path = datei, name = Path.GetFileName(datei) };
                    fp = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(typeof(MapiFileDesc)));
                    System.Runtime.InteropServices.Marshal.StructureToPtr(f, fp, false);
                    msg.fileCount = 1; msg.files = fp;
                    IntPtr h = owner != null ? owner.Handle : IntPtr.Zero;
                    return MAPISendMail(IntPtr.Zero, h, msg, 0x1 | 0x8, 0); // LOGON_UI | DIALOG
                }
                catch (Exception) { return -1; }
                finally
                {
                    if (rp != IntPtr.Zero) { System.Runtime.InteropServices.Marshal.DestroyStructure(rp, typeof(MapiRecipDesc)); System.Runtime.InteropServices.Marshal.FreeHGlobal(rp); }
                    if (fp != IntPtr.Zero) { System.Runtime.InteropServices.Marshal.DestroyStructure(fp, typeof(MapiFileDesc)); System.Runtime.InteropServices.Marshal.FreeHGlobal(fp); }
                }
            }
        }
    }
}
