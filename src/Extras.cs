using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace DruckManager
{
    // ------------------------------------------------------------ automatische Datensicherung
    public static class Sicherung
    {
        public static string StandardOrdner
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "3D-Druck-Manager Sicherung"); }
        }

        public static string Ordner(Einstellungen st) { return string.IsNullOrWhiteSpace(st.SicherungOrdner) ? StandardOrdner : st.SicherungOrdner; }

        // einmal am Tag beim Start / im Hintergrund
        public static void WennFaellig(Einstellungen st, Action speichern)
        {
            if (st.SicherungAus) return;
            if ((DateTime.Now - st.LetzteSicherung).TotalHours < 24) return;
            try { Jetzt(st); st.LetzteSicherung = DateTime.Now; if (speichern != null) speichern(); } catch (Exception) { }
        }

        // ZIP mit allen Daten (Bestand, Sammlungs-Index, Einstellungen, Druckhistorie …); die 14 neuesten bleiben
        public static string Jetzt(Einstellungen st)
        {
            string ziel = Ordner(st);
            Directory.CreateDirectory(ziel);
            string datei = Path.Combine(ziel, "3D-Druck-Manager " + DateTime.Now.ToString("yyyy-MM-dd HH-mm") + ".zip");
            string tmp = datei + ".tmp";
            if (File.Exists(tmp)) File.Delete(tmp);
            using (var fs = new FileStream(tmp, FileMode.Create))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (string f in Directory.GetFiles(Bibliothek.DatenOrdner, "*.json"))
                {
                    if (f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    var e = zip.CreateEntry(Path.GetFileName(f), CompressionLevel.Optimal);
                    using (var src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var dst = e.Open()) src.CopyTo(dst);
                }
            }
            if (File.Exists(datei)) File.Delete(datei);
            File.Move(tmp, datei);
            foreach (var alt in new DirectoryInfo(ziel).GetFiles("3D-Druck-Manager *.zip").OrderByDescending(x => x.LastWriteTime).Skip(14))
                try { alt.Delete(); } catch (Exception) { }
            return datei;
        }
    }

    // ------------------------------------------------------------ Trocknen
    public static class Trocknung
    {
        // nach wie vielen Tagen offen eine Rolle getrocknet werden sollte
        public static int Tage(string material)
        {
            string m = (material ?? "").ToUpperInvariant();
            if (m.Contains("TPU") || m.Contains("TPE") || m.Contains("PA") || m.Contains("NYLON") || m.Contains("PVA") || m.Contains("PC")) return 7;
            if (m.Contains("PETG") || m.Contains("ASA") || m.Contains("ABS") || m.Contains("PET")) return 21;
            return 45;   // PLA & Co.
        }
    }

    // ------------------------------------------------------------ Einkaufsliste
    public static class Einkaufsliste
    {
        class Posten { public string Was; public int Menge; public ShopLinks.Shop Shop; public double Preis; }

        public static void Zeigen(IWin32Window owner, Lager lager)
        {
            var l = new List<Posten>();
            foreach (var f in lager.Filamente.Where(x => x.Nachbestellen > 0))
                l.Add(Neu("🧵 " + f.Name, f.Nachbestellen, f.Link, f.Preis));
            foreach (var t in lager.Teile.Where(x => x.Nachbestellen > 0))
                l.Add(Neu("🔧 " + t.Name, t.Nachbestellen, t.Link, t.Preis));

            using (var d = new Form { Text = "Einkaufsliste", Width = 820, Height = 520, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(10f), BackColor = Design.Grund, MinimizeBox = false, ShowInTaskbar = false })
            {
                var kopf = new Label { Dock = DockStyle.Top, Height = 56, Padding = new Padding(16, 12, 16, 0), Font = Design.Fett(14f), ForeColor = Design.Text, UseMnemonic = false,
                    Text = l.Count == 0 ? "Nichts nachzubestellen ✓" : "Einkaufsliste – " + l.Count + " Posten, ca. " + Fmt.Eur(l.Sum(x => x.Preis * x.Menge)) };
                var g = new DataGridView
                {
                    Dock = DockStyle.Fill, BackgroundColor = Design.Flaeche, BorderStyle = BorderStyle.None, RowHeadersVisible = false, AllowUserToAddRows = false,
                    ReadOnly = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                    CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Design.Rand, EnableHeadersVisualStyles = false, ColumnHeadersHeight = 36
                };
                g.RowTemplate.Height = 34;
                g.ColumnHeadersDefaultCellStyle.BackColor = Design.Flaeche; g.ColumnHeadersDefaultCellStyle.ForeColor = Design.Leise; g.ColumnHeadersDefaultCellStyle.Font = Design.Fett(8.75f);
                g.DefaultCellStyle.SelectionBackColor = Design.AkzentHell; g.DefaultCellStyle.SelectionForeColor = Design.Text;
                g.Columns.Add("was", "Was"); g.Columns.Add("menge", "Menge"); g.Columns.Add("shop", "Günstigster Shop"); g.Columns.Add("preis", "Preis"); g.Columns.Add("summe", "Summe");
                g.Columns[0].FillWeight = 220; g.Columns[1].FillWeight = 50; g.Columns[2].FillWeight = 110; g.Columns[3].FillWeight = 60; g.Columns[4].FillWeight = 60;
                foreach (int i in new[] { 1, 3, 4 }) g.Columns[i].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                foreach (var p in l)
                    g.Rows.Add(p.Was, p.Menge + (p.Was.StartsWith("🧵") ? " Rolle(n)" : " Stück"), p.Shop != null ? p.Shop.Name : "– kein Shop –",
                        p.Preis > 0 ? Fmt.Eur(p.Preis) : "–", p.Preis > 0 ? Fmt.Eur(p.Preis * p.Menge) : "–");
                g.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0 && l[a.RowIndex].Shop != null) ShopLinks.Oeffnen(d, l[a.RowIndex].Shop); };

                var unten = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 54, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10), BackColor = Design.Grund };
                var zu = new Button { Text = "Schließen", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
                var alle = new Button { Text = "🛒  Alle Shops öffnen", AutoSize = true, Height = 32 };
                var kopie = new Button { Text = "📋  Als Text kopieren", AutoSize = true, Height = 32 };
                Design.Knopf(zu, false); Design.Knopf(alle, true); Design.Knopf(kopie, false);
                alle.Enabled = l.Any(x => x.Shop != null);
                alle.Click += (s, a) =>
                {
                    // gleiche Adresse nur einmal oeffnen
                    foreach (var sh in l.Where(x => x.Shop != null).Select(x => x.Shop).GroupBy(x => x.Url).Select(x => x.First()))
                    { ShopLinks.Oeffnen(d, sh); System.Threading.Thread.Sleep(400); }
                };
                kopie.Click += (s, a) =>
                {
                    var sb = new StringBuilder("Einkaufsliste 3D-Druck (" + DateTime.Now.ToString("dd.MM.yyyy") + ")\r\n");
                    foreach (var p in l)
                        sb.AppendLine("- " + p.Was.Substring(2).Trim() + ": " + p.Menge + (p.Shop != null ? " – " + p.Shop.Name + (p.Preis > 0 ? " " + Fmt.Eur(p.Preis) : "") + " – " + p.Shop.Url : ""));
                    if (l.Any(x => x.Preis > 0)) sb.AppendLine("Summe ca. " + Fmt.Eur(l.Sum(x => x.Preis * x.Menge)));
                    try { Clipboard.SetText(sb.ToString()); kopie.Text = "✓  Kopiert"; } catch (Exception) { }
                };
                unten.Controls.Add(zu); unten.Controls.Add(alle); unten.Controls.Add(kopie);
                var hinweis = new Label { Dock = DockStyle.Bottom, Height = 24, Padding = new Padding(16, 4, 0, 0), ForeColor = Design.Leise, Font = Design.Schrift(8.75f), Text = "Doppelklick auf eine Zeile öffnet den Shop." };
                var rahmen = new RundPanel { Dock = DockStyle.Fill, Padding = new Padding(10) };
                rahmen.Controls.Add(g);
                var aussen = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 0, 14, 0), BackColor = Design.Grund };
                aussen.Controls.Add(rahmen);
                d.Controls.Add(aussen); d.Controls.Add(hinweis); d.Controls.Add(unten); d.Controls.Add(kopf);
                d.CancelButton = zu;
                d.ShowDialog(owner);
            }
        }

        static Posten Neu(string was, int menge, string link, double preis)
        {
            var shops = ShopLinks.Lesen(link);
            var mitPreis = shops.Where(s => s.Preis > 0).OrderBy(s => s.Preis).FirstOrDefault();
            var shop = mitPreis ?? shops.FirstOrDefault();
            return new Posten { Was = was, Menge = menge, Shop = shop, Preis = mitPreis != null ? mitPreis.Preis : preis };
        }
    }

    // ------------------------------------------------------------ Bestand aufs Handy (ueber den eigenen Google-Server)
    public static class HandyBestand
    {
        static string letzte = "";
        static readonly object sperre = new object();

        static Dictionary<string, object> Shop(string link)
        {
            var l = ShopLinks.Lesen(link);
            var s = l.Where(x => x.Preis > 0).OrderBy(x => x.Preis).FirstOrDefault() ?? l.FirstOrDefault();
            if (s == null) return null;
            return new Dictionary<string, object> { { "n", s.Name }, { "u", s.Url }, { "p", s.Preis } };
        }

        public static Dictionary<string, object> Daten(Lager lager)
        {
            var fil = lager.Filamente.Select(f => (object)new Dictionary<string, object> {
                { "n", f.Name }, { "f", f.Farbe ?? "" }, { "m", f.Material ?? "" }, { "voll", f.Voll }, { "rest", Math.Round(f.Angebrochen) },
                { "best", f.Bestand }, { "nach", f.Nachbestellen }, { "trock", f.TrocknenFaellig }, { "shop", Shop(f.Link) } }).ToList();
            var tei = lager.Teile.Select(t => (object)new Dictionary<string, object> {
                { "n", t.Name ?? "" }, { "k", t.Kategorie ?? "" }, { "anz", t.Anzahl }, { "min", t.Mindest }, { "nach", t.Nachbestellen }, { "shop", Shop(t.Link) } }).ToList();
            return new Dictionary<string, object> { { "filamente", fil }, { "teile", tei }, { "warte", lager.Warteschlange.Count } };
        }

        public static string Token(Einstellungen st, Action speichern)
        {
            if (string.IsNullOrEmpty(st.BestandToken) || st.BestandToken.Length < 20)
            {
                st.BestandToken = (Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")).Substring(0, 40);
                if (speichern != null) speichern();
            }
            return st.BestandToken;
        }

        // hochladen, wenn sich etwas geaendert hat (oder mitQr = fuer die Anzeige des QR-Codes)
        public static Dictionary<string, object> Hochladen(Lager lager, Einstellungen st, Action speichern, bool mitQr)
        {
            if (!lager.ServerDa) return null;
            Dictionary<string, object> daten = null;
            lager.UiAufrufSicher(() => daten = Daten(lager));
            string sig = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(daten);
            lock (sperre)
            {
                if (!mitQr && sig == letzte) return null;
                var r = lager.Server("bestand", new Dictionary<string, object> { { "lesetoken", Token(st, speichern) }, { "daten", daten }, { "qr", mitQr } });
                if (r.ContainsKey("ok") && r["ok"] is bool && (bool)r["ok"]) letzte = sig;
                return r;
            }
        }

        public static void Zeigen(IWin32Window owner, Lager lager, Einstellungen st, Action speichern)
        {
            if (!lager.ServerDa) { MessageBox.Show(owner, "Dafür wird der eigene Google-Server gebraucht (Einstellungen → Filament-Fotos).", "Bestand aufs Handy"); return; }
            Dictionary<string, object> r;
            try { r = Hochladen(lager, st, speichern, true); }
            catch (Exception ex) { MessageBox.Show(owner, "Server nicht erreichbar: " + ex.Message, "Bestand aufs Handy"); return; }
            if (r == null || !r.ContainsKey("qr")) { MessageBox.Show(owner, "Der Server kennt diese Funktion noch nicht – bitte den Google-Server aktualisieren.\n" + (r != null && r.ContainsKey("error") ? r["error"] : ""), "Bestand aufs Handy"); return; }
            using (var d = new Form { Text = "Bestand aufs Handy", Width = 430, Height = 560, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Design.Schrift(10f), BackColor = Design.Flaeche })
            {
                var pb = new PictureBox { Left = 50, Top = 16, Width = 310, Height = 310, SizeMode = PictureBoxSizeMode.Zoom };
                try { pb.Image = Image.FromStream(new MemoryStream(Convert.FromBase64String(r["qr"] as string))); } catch (Exception) { }
                var l = new Label { Left = 20, Top = 336, Width = 380, Height = 120, ForeColor = Design.Text, Text =
                    "QR-Code einmal mit dem Handy scannen und die Seite als Lesezeichen bzw. „Zum Startbildschirm hinzufügen“ speichern.\n\nDort siehst du jederzeit Filament, Ersatzteile und die Einkaufsliste – das Programm aktualisiert den Stand automatisch." };
                var url = r.ContainsKey("url") ? r["url"] as string : "";
                var kopie = new Button { Text = "Link kopieren", Left = 20, Top = 466, Width = 170, Height = 32 };
                var zu = new Button { Text = "Schließen", Left = 230, Top = 466, Width = 170, Height = 32, DialogResult = DialogResult.Cancel };
                kopie.Click += (s, a) => { try { Clipboard.SetText(url); kopie.Text = "✓ Kopiert"; } catch (Exception) { } };
                Design.Knopf(kopie, false); Design.Knopf(zu, true);
                d.Controls.AddRange(new Control[] { pb, l, kopie, zu }); d.CancelButton = zu;
                d.ShowDialog(owner);
            }
        }
    }
}
