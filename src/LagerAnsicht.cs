using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    // Gemeinsamer Aufbau fuer "Filament" und "Ersatzteile & Zubehoer": Kopf mit Zusammenfassung, Knopfleiste, Tabelle
    public abstract class LagerAnsicht : Panel
    {
        protected readonly Lager lager;
        protected readonly DataGridView tabelle;
        protected readonly Label titel, zusammenfassung;
        protected readonly FlowLayoutPanel knoepfe;
        protected readonly CheckBox nurNachbestellen;

        protected LagerAnsicht(Lager l, string ueberschrift)
        {
            lager = l;
            Dock = DockStyle.Fill; BackColor = Design.Grund; Padding = new Padding(24, 18, 24, 18);

            var kopf = new Panel { Dock = DockStyle.Top, Height = 82, BackColor = Design.Grund };
            titel = new Label { Text = ueberschrift, Font = Design.Fett(16f), ForeColor = Design.Text, AutoSize = true, Left = 0, Top = 0, UseMnemonic = false };
            zusammenfassung = new Label { Text = "", Font = Design.Schrift(9.5f), ForeColor = Design.Leise, AutoSize = true, Left = 2, Top = 38, UseMnemonic = false };
            kopf.Controls.Add(titel); kopf.Controls.Add(zusammenfassung);

            knoepfe = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, BackColor = Design.Grund, WrapContents = false, Padding = new Padding(0, 4, 0, 6) };
            nurNachbestellen = new CheckBox { Text = "Nur nachzubestellende", AutoSize = true, Margin = new Padding(14, 9, 0, 0), ForeColor = Design.Text, Font = Design.Schrift(9.5f) };
            nurNachbestellen.CheckedChanged += (s, a) => Filtern();

            tabelle = new DataGridView
            {
                Dock = DockStyle.Fill, BackgroundColor = Design.Flaeche, BorderStyle = BorderStyle.None, AllowUserToAddRows = false, AllowUserToResizeRows = false,
                RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false, AutoGenerateColumns = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 40, EnableHeadersVisualStyles = false, CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal, GridColor = Design.Rand,
                Font = Design.Schrift(9.5f), EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2
            };
            tabelle.RowTemplate.Height = 34;
            tabelle.ColumnHeadersDefaultCellStyle.BackColor = Design.Flaeche;
            tabelle.ColumnHeadersDefaultCellStyle.ForeColor = Design.Leise;
            tabelle.ColumnHeadersDefaultCellStyle.Font = Design.Fett(8.75f);
            tabelle.ColumnHeadersDefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            tabelle.ColumnHeadersDefaultCellStyle.SelectionBackColor = Design.Flaeche;
            tabelle.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            tabelle.DefaultCellStyle.SelectionBackColor = Design.AkzentHell;
            tabelle.DefaultCellStyle.SelectionForeColor = Design.Text;
            tabelle.DefaultCellStyle.ForeColor = Design.Text;
            tabelle.DefaultCellStyle.Padding = new Padding(6, 0, 0, 0);
            tabelle.CellFormatting += (s, a) =>
            {
                if (a.ColumnIndex < 0 || a.RowIndex < 0) return;
                if (tabelle.Columns[a.ColumnIndex].DataPropertyName == "Status" && a.Value is string)
                {
                    bool warn = ((string)a.Value).StartsWith("⚠");
                    a.CellStyle.ForeColor = warn ? Design.Orange : Design.Gruen;
                    a.CellStyle.Font = Design.Fett(9f);
                }
                if (tabelle.Columns[a.ColumnIndex].DataPropertyName == "Link" && a.Value is string && ((string)a.Value).Length > 0)
                    a.CellStyle.ForeColor = Design.Akzent;
            };
            tabelle.CellDoubleClick += (s, a) =>
            {
                if (a.RowIndex < 0 || a.ColumnIndex < 0) return;
                if (tabelle.Columns[a.ColumnIndex].DataPropertyName == "Link") ShopOeffnen();
            };
            tabelle.CellEndEdit += (s, a) => { lager.Speichern(); Aktualisieren(); };
            tabelle.DataError += (s, a) => { a.ThrowException = false; MessageBox.Show(this, "Bitte eine gültige Zahl eingeben.", "3D-Druck-Manager"); };

            var rahmen = new Panel { Dock = DockStyle.Fill, BackColor = Design.Rand, Padding = new Padding(1) };
            rahmen.Controls.Add(tabelle);
            Controls.Add(rahmen); Controls.Add(knoepfe); Controls.Add(kopf);
        }

        protected Button Knopf(string text, bool haupt, EventHandler h)
        {
            var b = new Button { Text = text, AutoSize = true, Height = 32, Padding = new Padding(10, 0, 10, 0), Margin = new Padding(0, 0, 8, 0) };
            Design.Knopf(b, haupt);
            b.Click += h; knoepfe.Controls.Add(b); return b;
        }

        protected void SpaltenEinrichten()
        {
            tabelle.AutoGenerateColumns = false;   // Spalten nur einmal erzeugen
            foreach (DataGridViewColumn c in tabelle.Columns)
            {
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                if (c.DataPropertyName == "Status" || c.DataPropertyName == "Bestand") { c.ReadOnly = true; c.DefaultCellStyle.BackColor = Design.GrauHell; }
                if (c.ValueType == typeof(double) || c.ValueType == typeof(int)) { c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight; c.FillWeight = 55; }
                if (c.DataPropertyName == "Preis") c.DefaultCellStyle.Format = "0.00";
                if (c.DataPropertyName == "Notiz" || c.DataPropertyName == "Link") c.FillWeight = 120;
            }
        }

        protected abstract void Filtern();
        public abstract void Aktualisieren();
        protected abstract string LinkDerAuswahl();

        protected void ShopOeffnen()
        {
            string url = (LinkDerAuswahl() ?? "").Trim();
            if (!(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            { MessageBox.Show(this, "Für diese Zeile ist kein Shop-Link (https://…) eingetragen.", "3D-Druck-Manager"); return; }
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "3D-Druck-Manager"); }
        }

        protected T Auswahl<T>() where T : class
        {
            if (tabelle.CurrentRow == null) return null;
            return tabelle.CurrentRow.DataBoundItem as T;
        }

        // nach einer Aenderung die Zeile neu anzeigen
        protected void Neu<T>(BindingList<T> l, T x) { int i = l.IndexOf(x); if (i >= 0) l.ResetItem(i); lager.Speichern(); Aktualisieren(); }
    }

    // ------------------------------------------------------------------ Filament
    public class FilamentAnsicht : LagerAnsicht
    {
        readonly BindingSource quelle;
        public Func<string> FotoOrdner;

        public FilamentAnsicht(Lager l) : base(l, "Filament")
        {
            quelle = new BindingSource { DataSource = lager.Filamente };
            tabelle.DataSource = quelle;
            Knopf("＋  Neue Sorte", true, (s, a) => { var f = new Filament(); lager.Filamente.Add(f); lager.Speichern(); Markiere(f); });
            Knopf("📱  Mit dem Handy", false, (s, a) =>
            {
                if (!lager.ServerDa)
                {
                    MessageBox.Show(this, "Für das Handy wird der eigene Google-Server gebraucht.\nIn den Einstellungen unter „Filament-Fotos“ die Web-App-Adresse und den Schlüssel eintragen.", "3D-Druck-Manager");
                    return;
                }
                using (var d = new HandyDialog(lager)) d.ShowDialog(this);
                Aktualisieren();
            });
            Knopf("📷  Foto einlesen …", false, (s, a) => FotoWaehlen());
            Knopf("＋1 Rolle", false, (s, a) => { var f = Auswahl<Filament>(); if (f != null) { f.Voll++; Neu(lager.Filamente, f); } });
            Knopf("Rolle anbrechen", false, (s, a) =>
            {
                var f = Auswahl<Filament>(); if (f == null) return;
                if (f.Voll <= 0) { MessageBox.Show(this, "Keine volle Rolle mehr vorhanden.", "3D-Druck-Manager"); return; }
                f.Voll--; f.Angebrochen += f.Rollengewicht > 0 ? f.Rollengewicht : 1000; Neu(lager.Filamente, f);
            });
            Knopf("Rest leer", false, (s, a) => { var f = Auswahl<Filament>(); if (f != null) { f.Angebrochen = 0; Neu(lager.Filamente, f); } });
            Knopf("🛒  Shop öffnen", false, (s, a) => ShopOeffnen());
            Knopf("Löschen", false, (s, a) =>
            {
                var f = Auswahl<Filament>(); if (f == null) return;
                if (MessageBox.Show(this, "Sorte „" + f.Name + "“ löschen?", "3D-Druck-Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                lager.Filamente.Remove(f); lager.Speichern(); Aktualisieren();
            });
            knoepfe.Controls.Add(nurNachbestellen);
            tabelle.DataBindingComplete += (s, a) => SpaltenEinrichten();
            lager.Filamente.ListChanged += (s, a) => Aktualisieren();
            Aktualisieren();
        }

        void Markiere(Filament f)
        {
            foreach (DataGridViewRow r in tabelle.Rows) if (r.DataBoundItem == f) { tabelle.CurrentCell = r.Cells[0]; tabelle.BeginEdit(true); break; }
        }

        void FotoWaehlen()
        {
            using (var d = new OpenFileDialog { Filter = "Fotos|*.jpg;*.jpeg;*.png;*.bmp", Title = "Foto vom Etikett der Filamentrolle" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Cursor = Cursors.WaitCursor;
                string pfad = d.FileName;
                var t = new System.Threading.Thread(() =>
                {
                    string meldung; Filament sorte = null;
                    try { meldung = lager.FotoEinlesen(pfad, true, out sorte); } catch (Exception ex) { meldung = "Foto konnte nicht gelesen werden: " + ex.Message; }
                    try { BeginInvoke(new Action(() => { Cursor = Cursors.Default; if (sorte != null) Markiere(sorte); MessageBox.Show(this, meldung, "Filament-Foto"); })); } catch (Exception) { }
                });
                t.IsBackground = true; t.Start();
            }
        }

        protected override void Filtern()
        {
            try { FilternIntern(); } catch (Exception) { }
        }
        void FilternIntern()
        {
            tabelle.CurrentCell = null;
            var cm = (CurrencyManager)BindingContext[tabelle.DataSource];
            cm.SuspendBinding();
            foreach (DataGridViewRow r in tabelle.Rows)
            {
                var f = r.DataBoundItem as Filament;
                r.Visible = !nurNachbestellen.Checked || (f != null && f.Nachbestellen > 0);
            }
            cm.ResumeBinding();
        }

        public override void Aktualisieren()
        {
            var l = lager.Filamente.ToList();
            int nach = l.Count(f => f.Nachbestellen > 0);
            double kosten = l.Sum(f => f.Nachbestellen * f.Preis);
            double gesamt = l.Sum(f => f.Voll * f.Rollengewicht + f.Angebrochen);
            string ordner = FotoOrdner != null ? FotoOrdner() : "";
            zusammenfassung.Text = l.Count + " Sorten · " + l.Sum(f => f.Voll) + " volle Rollen · " + (gesamt / 1000.0).ToString("0.0") + " kg Bestand" +
                (nach > 0 ? "   ·   ⚠ " + nach + " Sorte(n) nachbestellen" + (kosten > 0 ? " (ca. " + Fmt.Eur(kosten) + ")" : "") : "   ·   ✓ nichts nachzubestellen") +
                (ordner.Length > 0 ? "\nFotos vom Etikett in diesen Ordner legen, dann werden sie automatisch eingelesen: " + ordner : "");
            zusammenfassung.ForeColor = nach > 0 ? Design.Orange : Design.Leise;
            if (nurNachbestellen.Checked) Filtern();
            tabelle.Invalidate();
        }

        protected override string LinkDerAuswahl() { var f = Auswahl<Filament>(); return f == null ? null : f.Link; }
    }

    // ------------------------------------------------------------------ Ersatzteile & Zubehoer
    public class TeileAnsicht : LagerAnsicht
    {
        readonly BindingSource quelle;
        readonly ComboBox filter;

        public TeileAnsicht(Lager l) : base(l, "Ersatzteile & Zubehör")
        {
            quelle = new BindingSource { DataSource = lager.Teile };
            tabelle.DataSource = quelle;
            Knopf("＋  Neues Teil", true, (s, a) => { var t = new Teil(); string k = filter.SelectedIndex > 0 ? (string)filter.SelectedItem : "Zubehör"; t.Kategorie = k; lager.Teile.Add(t); lager.Speichern(); Markiere(t); });
            Knopf("＋1", false, (s, a) => { var t = Auswahl<Teil>(); if (t != null) { t.Anzahl++; Neu(lager.Teile, t); } });
            Knopf("−1  Verbraucht", false, (s, a) => { var t = Auswahl<Teil>(); if (t != null && t.Anzahl > 0) { t.Anzahl--; Neu(lager.Teile, t); } });
            Knopf("🛒  Shop öffnen", false, (s, a) => ShopOeffnen());
            Knopf("Löschen", false, (s, a) =>
            {
                var t = Auswahl<Teil>(); if (t == null) return;
                if (MessageBox.Show(this, "„" + t.Name + "“ löschen?", "3D-Druck-Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                lager.Teile.Remove(t); lager.Speichern(); Aktualisieren();
            });
            filter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Margin = new Padding(14, 5, 0, 0), Font = Design.Schrift(9.5f), FlatStyle = FlatStyle.Flat };
            filter.Items.Add("Alle Kategorien"); foreach (string k in Teil.Kategorien) filter.Items.Add(k);
            filter.SelectedIndex = 0;
            filter.SelectedIndexChanged += (s, a) => Filtern();
            knoepfe.Controls.Add(filter);
            knoepfe.Controls.Add(nurNachbestellen);
            tabelle.DataBindingComplete += (s, a) => { SpaltenEinrichten(); KategorieAlsAuswahl(); };
            lager.Teile.ListChanged += (s, a) => Aktualisieren();
            Aktualisieren();
        }

        bool kategorieFertig;
        void KategorieAlsAuswahl()
        {
            if (kategorieFertig) return;
            var alt = tabelle.Columns.Cast<DataGridViewColumn>().FirstOrDefault(c => c.DataPropertyName == "Kategorie");
            if (alt == null) return;
            kategorieFertig = true;
            var neu = new DataGridViewComboBoxColumn { DataPropertyName = "Kategorie", HeaderText = "Kategorie", Name = "KategorieAuswahl", FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
            neu.Items.AddRange(Teil.Kategorien);
            // eigene Kategorien aus den Daten auch erlauben
            foreach (var t in lager.Teile) if (!string.IsNullOrEmpty(t.Kategorie) && !neu.Items.Contains(t.Kategorie)) neu.Items.Add(t.Kategorie);
            int i = alt.Index;
            tabelle.Columns.Remove(alt);
            tabelle.Columns.Insert(i, neu);
        }

        void Markiere(Teil t)
        {
            foreach (DataGridViewRow r in tabelle.Rows) if (r.DataBoundItem == t) { tabelle.CurrentCell = r.Cells[0]; tabelle.BeginEdit(true); break; }
        }

        protected override void Filtern()
        {
            try { FilternIntern(); } catch (Exception) { }
        }
        void FilternIntern()
        {
            tabelle.CurrentCell = null;
            var cm = (CurrencyManager)BindingContext[tabelle.DataSource];
            cm.SuspendBinding();
            foreach (DataGridViewRow r in tabelle.Rows)
            {
                var t = r.DataBoundItem as Teil;
                bool ok = t != null;
                if (ok && filter.SelectedIndex > 0) ok = string.Equals(t.Kategorie, (string)filter.SelectedItem, StringComparison.OrdinalIgnoreCase);
                if (ok && nurNachbestellen.Checked) ok = t.Nachbestellen > 0;
                r.Visible = ok;
            }
            cm.ResumeBinding();
        }

        public override void Aktualisieren()
        {
            var l = lager.Teile.ToList();
            int nach = l.Count(t => t.Nachbestellen > 0);
            double kosten = l.Sum(t => t.Nachbestellen * t.Preis);
            var jeKat = Teil.Kategorien.Select(k => k + ": " + l.Where(t => t.Kategorie == k).Sum(t => t.Anzahl)).ToList();
            zusammenfassung.Text = l.Count + " Teile · " + string.Join(" · ", jeKat) +
                (nach > 0 ? "   ·   ⚠ " + nach + " Teil(e) nachbestellen" + (kosten > 0 ? " (ca. " + Fmt.Eur(kosten) + ")" : "") : "   ·   ✓ nichts nachzubestellen");
            zusammenfassung.ForeColor = nach > 0 ? Design.Orange : Design.Leise;
            if (nurNachbestellen.Checked || (filter != null && filter.SelectedIndex > 0)) Filtern();
            tabelle.Invalidate();
        }

        protected override string LinkDerAuswahl() { var t = Auswahl<Teil>(); return t == null ? null : t.Link; }
    }
}
