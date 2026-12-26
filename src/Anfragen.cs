using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    // Kundenanfragen von der Anfrage-Seite (docs/anfrage) – liegen auf dem eigenen Google-Server
    public class Anfrage
    {
        public string Nr, Name, Mail, Tel, Was, Menge, Farbe, Termin, Uebergabe, Status, Hinweis;
        public int Anhaenge;
        public DateTime Zeit, Antwort;
        public string Kontakt { get { return string.Join(" · ", new[] { Mail, Tel }.Where(x => !string.IsNullOrWhiteSpace(x))); } }
        public bool HatMail { get { return !string.IsNullOrWhiteSpace(Mail) && Mail.Contains("@"); } }
        public string Details()
        {
            return "Anfrage " + Nr + " vom " + Zeit.ToString("dd.MM.yyyy HH:mm") + "\r\n"
                + "Name: " + Name + "\r\nE-Mail: " + (Mail ?? "–") + "\r\nTelefon: " + (string.IsNullOrEmpty(Tel) ? "–" : Tel) + "\r\n"
                + "Menge: " + (string.IsNullOrEmpty(Menge) ? "–" : Menge) + "   ·   Farbe: " + (string.IsNullOrEmpty(Farbe) ? "–" : Farbe)
                + "   ·   Bis wann: " + (string.IsNullOrEmpty(Termin) ? "–" : Termin) + "   ·   Übergabe: " + (string.IsNullOrEmpty(Uebergabe) ? "–" : Uebergabe) + "\r\n"
                + (Anhaenge > 0 ? "Anhänge: " + Anhaenge + " (in der E-Mail an bens3dstudio@gmail.com)\r\n" : "")
                + "\r\n" + (Was ?? "").Replace("\n", "\r\n");
        }
    }

    public static class AnfragenDienst
    {
        public static List<Anfrage> Letzte = new List<Anfrage>();
        public static event Action Geaendert;

        static string S(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
        static DateTime Ms(Dictionary<string, object> d, string k)
        {
            double ms; return double.TryParse(S(d, k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out ms) && ms > 0
                ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime() : DateTime.MinValue;
        }

        public static List<Anfrage> Abrufen(Lager lager)
        {
            var r = lager.Server("a_liste", null);
            var l = new List<Anfrage>();
            object o;
            if (r.TryGetValue("anfragen", out o) && o is object[])
                foreach (var x in (object[])o)
                {
                    var d = x as Dictionary<string, object>; if (d == null) continue;
                    int anh; int.TryParse(S(d, "anh"), out anh);
                    l.Add(new Anfrage
                    {
                        Nr = S(d, "nr"), Name = S(d, "name"), Mail = S(d, "mail"), Tel = S(d, "tel"), Was = S(d, "was"), Menge = S(d, "menge"), Farbe = S(d, "farbe"),
                        Termin = S(d, "termin"), Uebergabe = S(d, "uebergabe"), Status = string.IsNullOrEmpty(S(d, "status")) ? "neu" : S(d, "status"), Hinweis = S(d, "hinweis"),
                        Anhaenge = anh, Zeit = Ms(d, "zeit"), Antwort = Ms(d, "antwort")
                    });
                }
            Letzte = l;
            var h = Geaendert; if (h != null) h();
            return l;
        }

        // Antworten der Kunden auf Angebote (Antwort-Seite): ins Angebot uebernehmen, neue zurueckgeben
        public static List<string> KundenAntwortenAbholen(Lager lager)
        {
            var meldungen = new List<string>();
            Dictionary<string, object> r;
            try { r = lager.Server("ang_liste", null); } catch (Exception) { return meldungen; }
            object o; if (!r.TryGetValue("antworten", out o) || !(o is object[])) return meldungen;
            var ids = new List<object>();
            foreach (var x in ((object[])o).Reverse())
            {
                var d = x as Dictionary<string, object>; if (d == null) continue;
                object neu; if (!d.TryGetValue("neu", out neu) || !(neu is bool) || !(bool)neu) continue;
                string nr = S(d, "nr"), aktion = S(d, "aktion"), text = S(d, "text"), name = S(d, "name");
                var a = AngebotSpeicher.Alle().FirstOrDefault(y => string.Equals(y.Nr, nr, StringComparison.OrdinalIgnoreCase));
                if (a != null)
                {
                    a.KundenAntwort = aktion; a.KundenText = text; a.KundenZeit = Ms(d, "zeit");
                    if (aktion == "angenommen" && a.Status != "angenommen") a.Status = "angenommen";
                    if (aktion == "abgelehnt" && string.IsNullOrEmpty(a.BezugNr)) a.Status = "abgelehnt";
                    a.Geaendert = DateTime.Now;
                    AngebotSpeicher.Speichern(a);
                }
                meldungen.Add((string.IsNullOrEmpty(name) ? "Kunde" : name) + " – Angebot " + nr + ": " + (aktion == "angenommen" ? "angenommen ✓" : aktion == "abgelehnt" ? "abgelehnt" : "Frage") + (text.Length > 0 ? " – " + text.Replace("\n", " ") : ""));
                ids.Add(S(d, "id"));
            }
            if (ids.Count > 0) { try { lager.Server("ang_gesehen", new Dictionary<string, object> { { "ids", ids.ToArray() } }); } catch (Exception) { } }
            return meldungen;
        }

        public static void Setzen(Lager lager, string nr, string status, string hinweis = null)
        {
            var d = new Dictionary<string, object> { { "nr", nr }, { "status", status } };
            if (hinweis != null) d["hinweis"] = hinweis;
            lager.Server("a_setzen", d);
        }

        public static void Antworten(Lager lager, string nr, string an, string betreff, string text, string pdf, bool kopie, AngebotDaten mitKnoepfen = null)
        {
            var d = new Dictionary<string, object> { { "nr", nr ?? "" }, { "an", an }, { "betreff", betreff }, { "text", text }, { "kopie", kopie } };
            if (mitKnoepfen != null)
                d["angebot"] = new Dictionary<string, object> { { "nr", mitKnoepfen.Nr }, { "name", mitKnoepfen.KundeKurz }, { "summe", Fmt.Eur(mitKnoepfen.Summe) } };
            if (!string.IsNullOrEmpty(pdf) && File.Exists(pdf))
                d["dateien"] = new object[] { new Dictionary<string, object> { { "name", Path.GetFileName(pdf) }, { "mime", "application/pdf" }, { "b64", Convert.ToBase64String(File.ReadAllBytes(pdf)) } } };
            lager.Server("a_antwort", d);
        }

        // Antwort-Fenster: an, Betreff, Text, wahlweise PDF eines Angebots/einer Rechnung
        public static bool AntwortDialog(IWin32Window owner, Lager lager, Anfrage a, string mail, string name, string vorgabePdf, string betreff = null, string text = null)
        {
            if (!lager.ServerDa) { MessageBox.Show(owner, "Dafür wird der eigene Google-Server gebraucht (Einstellungen → Filament-Fotos: Web-App-Adresse und Schlüssel).", Programm.Anzeige); return false; }
            using (var f = new Form { Text = "Antwort an " + (string.IsNullOrEmpty(name) ? mail : name), Width = 720, Height = 600, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(10f), BackColor = Design.Grund, MinimizeBox = false, ShowInTaskbar = false })
            {
                int y = 14;
                Func<string, int, Label> lab = (t, yy) => { var l = new Label { Text = t, Left = 16, Top = yy + 3, Width = 90, ForeColor = Design.Leise }; f.Controls.Add(l); return l; };
                lab("An", y); var tAn = new TextBox { Left = 110, Top = y, Width = 576, Text = mail ?? "", Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top }; f.Controls.Add(tAn); y += 34;
                lab("Betreff", y); var tBet = new TextBox { Left = 110, Top = y, Width = 576, Text = betreff ?? "Ihre Anfrage bei Ben's 3D Studio", Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top }; f.Controls.Add(tBet); y += 34;
                var tText = new TextBox { Left = 16, Top = y, Width = 670, Height = 320, Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom,
                    Text = (text ?? ("Hallo " + (string.IsNullOrEmpty(name) ? "" : name.Split(' ')[0]) + ",\r\n\r\nvielen Dank für Ihre Anfrage!\r\n\r\n\r\n\r\nViele Grüße\r\nBen's 3D Studio\r\n" + Angebot.EMAIL)).Replace("\r\n", "\n").Replace("\n", "\r\n") };
                f.Controls.Add(tText); y += 330;
                // Anhang: Angebote/Rechnungen mit PDF, passende zuerst
                var docs = AngebotSpeicher.Alle("Angebot").Concat(AngebotSpeicher.Alle("Rechnung")).Where(x => !string.IsNullOrEmpty(x.Pdf) && File.Exists(x.Pdf))
                    .OrderByDescending(x => !string.IsNullOrEmpty(name) && (x.Kunde ?? "").IndexOf(name, StringComparison.CurrentCultureIgnoreCase) >= 0).ThenByDescending(x => x.Datum).Take(40).ToList();
                var cAnh = new CheckBox { Left = 16, Top = y + 2, Width = 150, Text = "PDF anhängen:", Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                var cbDoc = new ComboBox { Left = 170, Top = y, Width = 516, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom };
                foreach (var x in docs) cbDoc.Items.Add((x.IstRechnung ? "Rechnung " : "Angebot ") + x.Nr + " · " + x.KundeKurz + " · " + Fmt.Eur(x.Summe));
                int vi = string.IsNullOrEmpty(vorgabePdf) ? -1 : docs.FindIndex(x => string.Equals(x.Pdf, vorgabePdf, StringComparison.OrdinalIgnoreCase));
                if (cbDoc.Items.Count > 0) cbDoc.SelectedIndex = Math.Max(0, vi);
                cAnh.Checked = vi >= 0; cAnh.Enabled = cbDoc.Enabled = docs.Count > 0;
                f.Controls.Add(cAnh); f.Controls.Add(cbDoc); y += 34;
                var cKnopf = new CheckBox { Left = 16, Top = y + 2, Width = 670, Text = "Antwort-Knöpfe für den Kunden (Angebot annehmen / ablehnen / Frage stellen)", Checked = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                f.Controls.Add(cKnopf); y += 30;
                Action knopfSicht = () => { cKnopf.Enabled = cAnh.Checked && cbDoc.SelectedIndex >= 0 && !docs[cbDoc.SelectedIndex].IstRechnung; };
                cAnh.CheckedChanged += (s, e) => knopfSicht(); cbDoc.SelectedIndexChanged += (s, e) => knopfSicht(); knopfSicht();
                var cKopie = new CheckBox { Left = 16, Top = y + 2, Width = 420, Text = "Kopie an bens3dstudio@gmail.com", Checked = true, Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
                f.Controls.Add(cKopie);
                var ok = new Button { Text = "✉  Senden", Left = 470, Top = y, Width = 110, Height = 32, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                var ab = new Button { Text = "Abbrechen", Left = 586, Top = y, Width = 100, Height = 32, DialogResult = DialogResult.Cancel, Anchor = AnchorStyles.Right | AnchorStyles.Bottom };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                f.Controls.Add(ok); f.Controls.Add(ab); f.CancelButton = ab;
                f.ClientSize = new Size(f.ClientSize.Width, y + 46);
                bool gesendet = false;
                ok.Click += (s, e) =>
                {
                    if (!tAn.Text.Contains("@")) { MessageBox.Show(f, "Bitte eine E-Mail-Adresse eintragen.", Programm.Anzeige); return; }
                    string pdf = cAnh.Checked && cbDoc.SelectedIndex >= 0 ? docs[cbDoc.SelectedIndex].Pdf : null;
                    AngebotDaten knoepfe = cKnopf.Enabled && cKnopf.Checked ? docs[cbDoc.SelectedIndex] : null;
                    ok.Enabled = false; ok.Text = "Sendet …"; f.UseWaitCursor = true;
                    try
                    {
                        Antworten(lager, a != null ? a.Nr : null, tAn.Text.Trim(), tBet.Text.Trim(), tText.Text.Replace("\r\n", "\n"), pdf, cKopie.Checked, knoepfe);
                        gesendet = true; f.DialogResult = DialogResult.OK;
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(f, "Senden hat nicht geklappt: " + ex.Message, Programm.Anzeige);
                        ok.Enabled = true; ok.Text = "✉  Senden";
                    }
                    finally { f.UseWaitCursor = false; }
                };
                f.ShowDialog(owner);
                return gesendet;
            }
        }
    }

    // ------------------------------------------------------------------ Seite „Anfragen“
    public class AnfragenAnsicht : SeitenAnsicht
    {
        readonly Lager lager; readonly Bibliothek bib;
        readonly DataGridView t; readonly TextBox details;
        bool laedt;

        public AnfragenAnsicht(Lager l, Bibliothek b) : base("Anfragen")
        {
            lager = l; bib = b;
            unter.Text = "Anfragen von deiner Anfrage-Seite (QR-Code). Antworten gehen per E-Mail an den Kunden, deine Handynummer bleibt privat.";
            t = Tabelle(); t.MultiSelect = false;
            t.Columns.Add(Spalte("datum", "Eingang", 60, false));
            t.Columns.Add(Spalte("name", "Name", 110, false));
            t.Columns.Add(Spalte("kontakt", "Kontakt", 150, false));
            t.Columns.Add(Spalte("was", "Anfrage", 260, false));
            t.Columns.Add(Spalte("menge", "Menge", 45, false));
            t.Columns.Add(Spalte("status", "Status", 100, false));
            details = new TextBox { Dock = DockStyle.Bottom, Height = 150, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None, BackColor = Design.Zart, Font = Design.Schrift(10f) };
            var karte = Karte(t);
            inhalt.Controls.Add(karte);
            var dk = new Panel { Dock = DockStyle.Bottom, Height = 170, Padding = new Padding(0, 12, 0, 0), BackColor = Design.Grund };
            var dkInnen = new RundPanel { Dock = DockStyle.Fill, Padding = new Padding(16, 12, 12, 12), Karte = Design.Zart };
            details.Dock = DockStyle.Fill; dkInnen.Controls.Add(details); dk.Controls.Add(dkInnen);
            inhalt.Controls.Add(dk);
            t.SelectionChanged += (s, a) => { var x = Auswahl(); details.Text = x != null ? x.Details() : ""; };
            t.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0) Oeffnen(); };
            details.DoubleClick += (s, a) => Oeffnen();

            Knopf("⟳  Abrufen", true, (s, a) => Laden(true));
            Knopf("🔍  Öffnen", false, (s, a) => Oeffnen());
            Knopf("✉  Antworten", false, (s, a) => Antworten());
            Knopf("📄  Angebot erstellen", false, (s, a) => AngebotErstellen());
            Knopf("✓  Erledigt", false, (s, a) => StatusSetzen("erledigt"));
            Knopf("Löschen", false, (s, a) =>
            {
                var x = Auswahl(); if (x == null) return;
                if (MessageBox.Show(this, "Anfrage von " + x.Name + " löschen?", Programm.Anzeige, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                StatusSetzen("loeschen");
            });
            AnfragenDienst.Geaendert += () => { if (IsHandleCreated) BeginInvoke(new Action(Zeigen)); };
        }

        // komplette Anfrage in einem eigenen, grossen Fenster lesen
        void Oeffnen()
        {
            var x = Auswahl(); if (x == null) return;
            using (var f = new Form())
            {
                f.Text = "Anfrage " + x.Nr + " – " + x.Name;
                f.Icon = Programm.AppIcon();
                f.StartPosition = FormStartPosition.CenterParent;
                f.Font = Design.Schrift(10f); f.BackColor = Design.Grund;
                var scr = Screen.FromControl(this).WorkingArea;
                f.ClientSize = new Size(Math.Min(820, scr.Width - 80), Math.Min(680, scr.Height - 80));
                f.MinimumSize = new Size(480, 360);

                var kopf = new Panel { Dock = DockStyle.Top, Height = 92, Padding = new Padding(20, 14, 20, 8), BackColor = Design.Flaeche };
                var titel = new Label { Dock = DockStyle.Top, Height = 32, Font = Design.Fett(14f), ForeColor = Design.Text, Text = x.Name + (string.IsNullOrEmpty(x.Status) ? "" : "   ·   " + x.Status), AutoEllipsis = true };
                var zeile = new Label { Dock = DockStyle.Top, Height = 40, ForeColor = Design.Leise, AutoEllipsis = true,
                    Text = "Anfrage " + x.Nr + " vom " + x.Zeit.ToString("dd.MM.yyyy HH:mm") + "\r\n" + (string.IsNullOrEmpty(x.Kontakt) ? "kein Kontakt angegeben" : x.Kontakt) };
                kopf.Controls.Add(zeile); kopf.Controls.Add(titel);

                var fakten = new Label { Dock = DockStyle.Top, Height = 34, Padding = new Padding(20, 8, 20, 0), ForeColor = Design.Text, AutoEllipsis = true,
                    Text = "Menge: " + (string.IsNullOrEmpty(x.Menge) ? "–" : x.Menge) + "     Farbe: " + (string.IsNullOrEmpty(x.Farbe) ? "–" : x.Farbe)
                        + "     Bis wann: " + (string.IsNullOrEmpty(x.Termin) ? "–" : x.Termin) + "     Übergabe: " + (string.IsNullOrEmpty(x.Uebergabe) ? "–" : x.Uebergabe)
                        + (x.Anhaenge > 0 ? "     Anhänge: " + x.Anhaenge + " (in der E-Mail)" : "") };

                var rahmen = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 8, 20, 8), BackColor = Design.Grund };
                var innen = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14), BackColor = Design.Flaeche };
                var text = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                    BorderStyle = BorderStyle.None, BackColor = Design.Flaeche, ForeColor = Design.Text, Font = Design.Schrift(12f),
                    Text = string.IsNullOrWhiteSpace(x.Was) ? "(keine Nachricht)" : x.Was.Replace("\r\n", "\n").Replace("\n", "\r\n") };
                innen.Controls.Add(text); rahmen.Controls.Add(innen);

                var unten = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 58, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(16, 10, 16, 10), BackColor = Design.Grund };
                Func<string, bool, Button> b = (tx, haupt) => { var k = new Button { Text = tx, AutoSize = true, Height = 36, Margin = new Padding(6, 0, 0, 0), Padding = new Padding(10, 0, 10, 0) }; Design.Knopf(k, haupt); unten.Controls.Add(k); return k; };
                var zu = b("Schließen", false); zu.Click += (s, a) => f.Close(); f.CancelButton = zu;
                var ant = b("✉  Antworten", true); ant.Enabled = x.HatMail; ant.Click += (s, a) => { f.Close(); Antworten(); };
                var ang = b("📄  Angebot erstellen", false); ang.Click += (s, a) => { f.Close(); AngebotErstellen(); };
                var kop = b("Text kopieren", false); kop.Click += (s, a) => { try { Clipboard.SetText(x.Details()); kop.Text = "✓ Kopiert"; } catch (Exception) { } };

                f.Controls.Add(rahmen); f.Controls.Add(fakten); f.Controls.Add(kopf); f.Controls.Add(unten);
                f.Shown += (s, a) => { text.SelectionStart = 0; text.SelectionLength = 0; zu.Focus(); };
                f.ShowDialog(this);
            }
        }

        Anfrage Auswahl() { return t.CurrentRow != null ? t.CurrentRow.Tag as Anfrage : null; }

        public override void Aktualisieren() { Zeigen(); Laden(false); }

        void Laden(bool meldung)
        {
            if (laedt) return;
            if (!lager.ServerDa) { details.Text = "Der eigene Google-Server ist nicht eingerichtet (Einstellungen → Filament-Fotos)."; return; }
            laedt = true; Cursor = Cursors.AppStarting;
            new System.Threading.Thread(() =>
            {
                string fehler = null;
                try { AnfragenDienst.Abrufen(lager); } catch (Exception ex) { fehler = ex.Message; }
                try { BeginInvoke(new Action(() => { laedt = false; Cursor = Cursors.Default; if (fehler != null && meldung) MessageBox.Show(this, "Anfragen konnten nicht abgerufen werden: " + fehler, Programm.Anzeige); })); } catch (Exception) { }
            }) { IsBackground = true }.Start();
        }

        void Zeigen()
        {
            string merk = Auswahl() != null ? Auswahl().Nr : null;
            var l = AnfragenDienst.Letzte;
            t.Rows.Clear();
            foreach (var x in l)
            {
                string st = x.Status == "neu" ? "●!neu" : x.Status == "beantwortet" ? "●~beantwortet" + (x.Antwort > DateTime.MinValue ? " " + x.Antwort.ToString("dd.MM.") : "")
                    : x.Status == "erledigt" ? "●+erledigt" : "●~" + x.Status;
                if (!string.IsNullOrEmpty(x.Hinweis)) st += " · " + x.Hinweis;
                int i = t.Rows.Add(x.Zeit.ToString("dd.MM. HH:mm"), x.Name, x.Kontakt, (x.Was ?? "").Replace("\n", " "), x.Menge, st);
                t.Rows[i].Tag = x;
                if (x.Nr == merk) t.CurrentCell = t.Rows[i].Cells[0];
            }
            { var ax = Auswahl(); details.Text = ax != null ? ax.Details() : ""; }
            if (l.Count == 0) details.Text = "Noch keine Anfragen. Sobald jemand über deinen QR-Code anfragt, erscheint sie hier (und als E-Mail bei bens3dstudio@gmail.com).";
            Kennzahlen(
                new Kennzahl("Neu", l.Count(x => x.Status == "neu").ToString(), null, l.Any(x => x.Status == "neu") ? Design.Orange : Design.Akzent),
                new Kennzahl("Beantwortet", l.Count(x => x.Status == "beantwortet").ToString(), null, Design.Akzent),
                new Kennzahl("Erledigt", l.Count(x => x.Status == "erledigt").ToString(), null, Design.Gruen),
                new Kennzahl("Gesamt", l.Count.ToString(), null, Design.Akzent));
        }

        void StatusSetzen(string st, string hinweis = null)
        {
            var x = Auswahl(); if (x == null) return;
            try { AnfragenDienst.Setzen(lager, x.Nr, st == "erledigt" && x.Status == "erledigt" ? "beantwortet" : st, hinweis); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Programm.Anzeige); return; }
            Laden(true);
        }

        void Antworten()
        {
            var x = Auswahl(); if (x == null) return;
            if (!x.HatMail)
            {
                MessageBox.Show(this, x.Name + " hat nur eine Telefonnummer angegeben (" + x.Tel + ").\n\nPer E-Mail geht es deshalb nicht. Wenn du anrufst oder per WhatsApp schreibst, sieht der Kunde deine Nummer – es sei denn, du rufst mit unterdrückter Nummer an.", Programm.Anzeige);
                return;
            }
            if (AnfragenDienst.AntwortDialog(FindForm(), lager, x, x.Mail, x.Name, null)) Laden(false);
        }

        void AngebotErstellen()
        {
            var x = Auswahl(); if (x == null) return;
            var st = bib.Einst;
            int menge; if (!int.TryParse(new string((x.Menge ?? "").TakeWhile(char.IsDigit).ToArray()), out menge) || menge < 1) menge = 1;
            string was = (x.Was ?? "").Replace("\r", "").Replace("\n", " ").Trim();
            if (was.Length > 120) was = was.Substring(0, 117) + " …";
            var d = new AngebotDaten
            {
                Datum = DateTime.Now, Tage = 14, Status = "offen", Klein = st.AngebotKleinunternehmer, Technik = st.AngebotTechnik, MwSt = st.AngebotMwSt, MwStSatz = st.AngebotMwStSatz,
                Absender = string.IsNullOrWhiteSpace(st.AngebotAbsender) ? "Ben's 3D Studio" : st.AngebotAbsender,
                Fuss = string.IsNullOrWhiteSpace(st.AngebotFuss) ? "Vielen Dank für Ihre Anfrage! Alle Teile werden im FDM-3D-Druck gefertigt. Farbe und Material nach Absprache." : st.AngebotFuss,
                Kunde = string.Join("\r\n", new[] { x.Name, x.Mail, x.Tel }.Where(v => !string.IsNullOrWhiteSpace(v))),
                Lieferung = x.Uebergabe == "Abholen" ? "abholung" : x.Uebergabe == "Versand" ? "versand" : x.Uebergabe == "Lieferung" ? "liefern" : "",
                Posten = new List<AngebotPosten> { new AngebotPosten { Text = was.Length > 0 ? was : "Ihre Anfrage", Menge = menge, Preis = 0, KostenStk = 0 } }
            };
            if (!Angebot.Bearbeiten(FindForm(), bib, lager, d, true)) return;
            try { AnfragenDienst.Setzen(lager, x.Nr, x.Status == "neu" ? "beantwortet" : x.Status, "Angebot " + d.Nr); } catch (Exception) { }
            if (x.HatMail && MessageBox.Show(this, "Angebot " + d.Nr + " gleich per E-Mail an " + x.Mail + " schicken?", Programm.Anzeige, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                AnfragenDienst.AntwortDialog(FindForm(), lager, x, x.Mail, x.Name, d.Pdf, "Ihr Angebot " + d.Nr + " – Ben's 3D Studio",
                    "Hallo " + x.Name.Split(' ')[0] + ",\n\nvielen Dank für Ihre Anfrage! Anbei erhalten Sie mein Angebot " + d.Nr + " über " + Fmt.Eur(d.Summe) + ".\nEs ist " + d.Tage + " Tage gültig.\n\nBei Fragen melden Sie sich gern.\n\nViele Grüße\nBen's 3D Studio\n" + Angebot.EMAIL);
            Laden(false);
        }
    }
}
