using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    // Mehrere Shops pro Zeile. Gespeichert im Feld "Link" als Zeilen "Name|https://…|Preis" (Preis optional).
    // Ein alter Eintrag, der nur aus einer Adresse besteht, bekommt automatisch einen Namen.
    public static class ShopLinks
    {
        public class Shop { public string Name; public string Url; public double Preis; }

        public static List<Shop> Lesen(string feld)
        {
            var l = new List<Shop>();
            foreach (var roh in (feld ?? "").Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string z = roh.Trim(); if (z.Length == 0) continue;
                int i = z.IndexOf('|');
                string name = i >= 0 ? z.Substring(0, i).Trim() : "";
                string url = i >= 0 ? z.Substring(i + 1).Trim() : z;
                double preis = 0;
                int j = url.LastIndexOf('|');
                if (j >= 0)
                {
                    double.TryParse(url.Substring(j + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out preis);
                    url = url.Substring(0, j).Trim();
                }
                if (url.Length == 0) continue;
                if (name.Length == 0) name = NameAus(url);
                l.Add(new Shop { Name = name, Url = url, Preis = Math.Max(0, preis) });
            }
            return l;
        }

        public static string Schreiben(IEnumerable<Shop> l)
        {
            return string.Join("\n", l.Where(s => s.Url != null && s.Url.Trim().Length > 0)
                .Select(s => ((s.Name ?? "").Trim().Length > 0 ? s.Name.Trim().Replace("|", "/") : NameAus(s.Url)) + "|" + s.Url.Trim().Replace("|", "%7C") +
                    (s.Preis > 0 ? "|" + s.Preis.ToString("0.00", CultureInfo.InvariantCulture) : "")));
        }

        // guenstigster bekannter Preis, 0 = keiner eingetragen
        public static double Guenstigster(string feld)
        {
            var p = Lesen(feld).Where(s => s.Preis > 0).Select(s => s.Preis).ToList();
            return p.Count > 0 ? p.Min() : 0;
        }

        static string Euro(double v) { return v.ToString("0.00", CultureInfo.GetCultureInfo("de-DE")) + " €"; }

        // Was in der Tabelle steht: nur die Namen
        // mit Preis, der guenstigste bekommt einen Stern (nur wenn mehrere Preise da sind)
        public static string Anzeige(string feld)
        {
            var l = Lesen(feld);
            double min = Guenstigster(feld);
            int mitPreis = l.Count(s => s.Preis > 0);
            return string.Join("  ·  ", l.Select(s =>
                (mitPreis > 1 && s.Preis > 0 && s.Preis == min ? "★ " : "") + s.Name + (s.Preis > 0 ? " " + Euro(s.Preis) : "")));
        }

        public static bool HatMehrerePreise(string feld) { return Lesen(feld).Count(s => s.Preis > 0) > 1; }

        public static string NameAus(string url)
        {
            string h = url ?? "";
            try { h = new Uri(GueltigeAdresse(url) ? url.Trim() : "https://" + url.Trim()).Host; } catch { }
            h = h.ToLowerInvariant();
            if (h.StartsWith("www.")) h = h.Substring(4);
            string[] bekannt = { "amazon", "anycubic", "ebay", "3djake", "aliexpress", "bambulab", "prusa", "conrad", "reichelt", "berrybase", "galaxus", "sunlu", "elegoo", "creality" };
            string[] anzeigen = { "Amazon", "Anycubic", "eBay", "3DJake", "AliExpress", "Bambu Lab", "Prusa", "Conrad", "Reichelt", "BerryBase", "Galaxus", "Sunlu", "Elegoo", "Creality" };
            for (int i = 0; i < bekannt.Length; i++) if (h.Contains(bekannt[i])) return anzeigen[i];
            int p = h.IndexOf('.');
            string n = p > 0 ? h.Substring(0, p) : h;
            return n.Length > 0 ? char.ToUpper(n[0]) + n.Substring(1) : "Shop";
        }

        // "18,99", "18.99", "18,99 €" -> 18.99
        public static double PreisLesen(string t)
        {
            t = (t ?? "").Replace("€", "").Replace("EUR", "").Trim();
            if (t.Length == 0) return 0;
            if (t.Contains(",") && t.Contains(".")) t = t.Replace(".", "");
            t = t.Replace(",", ".");
            double v; return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0 ? Math.Round(v, 2) : 0;
        }

        public static bool GueltigeAdresse(string url)
        {
            url = (url ?? "").Trim();
            return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        public static void Oeffnen(IWin32Window owner, Shop s)
        {
            if (!GueltigeAdresse(s.Url)) { MessageBox.Show(owner, "Die Adresse von „" + s.Name + "“ beginnt nicht mit https://.", "3D-Druck-Manager"); return; }
            try { Process.Start(new ProcessStartInfo(s.Url.Trim()) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(owner, ex.Message, "3D-Druck-Manager"); }
        }

        // Fenster zum Bearbeiten: links Name, rechts Internetadresse. Gibt null zurueck bei Abbrechen.
        public static string Bearbeiten(IWin32Window owner, string titel, string feld)
        {
            using (var f = new Form())
            {
                f.Text = "Shops – " + titel; f.Font = Design.Schrift(9.5f); f.BackColor = Design.Grund;
                f.StartPosition = FormStartPosition.CenterParent; f.Size = new Size(860, 380); f.MinimumSize = new Size(520, 260);
                f.ShowInTaskbar = false; f.MinimizeBox = false; f.MaximizeBox = false;

                var hinweis = new Label { Dock = DockStyle.Top, Height = 44, Padding = new Padding(12, 10, 12, 0), ForeColor = Design.Leise, UseMnemonic = false,
                    Text = "Name, Internetadresse und Preis eintragen. In der Liste stehen nur Name und Preis, die Adresse wird dahinter gespeichert.\nDer günstigste Preis wird automatisch als €-Preis übernommen. Name leer lassen = wird aus der Adresse erkannt." };
                var g = new DataGridView
                {
                    Dock = DockStyle.Fill, BackgroundColor = Design.Flaeche, BorderStyle = BorderStyle.None, RowHeadersVisible = false,
                    AllowUserToAddRows = true, AllowUserToDeleteRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    SelectionMode = DataGridViewSelectionMode.CellSelect, EditMode = DataGridViewEditMode.EditOnEnter
                };
                g.RowTemplate.Height = 30;
                g.Columns.Add(new DataGridViewTextBoxColumn { Name = "n", HeaderText = "Name", FillWeight = 30 });
                g.Columns.Add(new DataGridViewTextBoxColumn { Name = "u", HeaderText = "Internetadresse (https://…)", FillWeight = 100 });
                g.Columns.Add(new DataGridViewTextBoxColumn { Name = "p", HeaderText = "Preis (€)", FillWeight = 22 });
                g.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                foreach (var s in Lesen(feld)) g.Rows.Add(s.Name, s.Url, s.Preis > 0 ? s.Preis.ToString("0.00", CultureInfo.GetCultureInfo("de-DE")) : "");
                g.CellEndEdit += (s, a) =>
                {
                    var r = g.Rows[a.RowIndex]; if (r.IsNewRow) return;
                    string n = Convert.ToString(r.Cells[0].Value ?? "").Trim(), u = Convert.ToString(r.Cells[1].Value ?? "").Trim();
                    if (n.Length == 0 && u.Length > 0) r.Cells[0].Value = NameAus(u);
                };

                var unten = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(8, 8, 8, 8), BackColor = Design.Grund };
                var ok = new Button { Text = "Speichern", AutoSize = true, Height = 30, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", AutoSize = true, Height = 30, DialogResult = DialogResult.Cancel };
                var weg = new Button { Text = "Zeile entfernen", AutoSize = true, Height = 30 };
                Design.Knopf(ok, true); Design.Knopf(ab, false); Design.Knopf(weg, false);
                weg.Click += (s, a) => { if (g.CurrentRow != null && !g.CurrentRow.IsNewRow) g.Rows.Remove(g.CurrentRow); };
                unten.Controls.Add(ok); unten.Controls.Add(ab); unten.Controls.Add(weg);
                f.AcceptButton = ok; f.CancelButton = ab;

                var rahmen = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 4, 12, 0), BackColor = Design.Grund };
                rahmen.Controls.Add(g);
                f.Controls.Add(rahmen); f.Controls.Add(unten); f.Controls.Add(hinweis);

                if (f.ShowDialog(owner) != DialogResult.OK) return null;
                g.EndEdit();
                var l = new List<Shop>();
                foreach (DataGridViewRow r in g.Rows)
                {
                    if (r.IsNewRow) continue;
                    string n = Convert.ToString(r.Cells[0].Value ?? "").Trim(), u = Convert.ToString(r.Cells[1].Value ?? "").Trim();
                    if (u.Length == 0) continue;
                    if (!GueltigeAdresse(u)) u = "https://" + u;
                    l.Add(new Shop { Name = n, Url = u, Preis = PreisLesen(Convert.ToString(r.Cells[2].Value ?? "")) });
                }
                return Schreiben(l);
            }
        }
    }
}
