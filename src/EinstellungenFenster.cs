using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DruckManager
{
    public class EinstellungenFenster : Form
    {
        readonly Bibliothek bib;
        TextBox tBib, tUeb, tSlicer, tVorlage, tWeitere, tFotos, tServer, tKey, tSich, tStaffel; CheckBox cSich;
        CheckBox cUeb, cAuto, cTest, cVirt;
        NumericUpDown nFil, nStrom, nWatt, nFehl, nVersch, nArbeit, nLohn, nAuf, nMin, nRund, nStdTag, nPuffer;

        public EinstellungenFenster(Bibliothek b)
        {
            bib = b;
            Text = "Einstellungen – 3D-Druck-Manager";
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Design.Flaeche; ForeColor = Design.Text;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Width = 720; Height = 960;
            var st = b.Einst;
            int y = 14;
            Titel("Ordner", ref y);
            tBib = Pfad("Sammlung (Bibliothek):", st.Bibliothek, true, ref y);
            tUeb = Pfad("Downloads-Ordner:", st.Ueberwacht, true, ref y);
            Controls.Add(new Label { Text = "Weitere Speicherorte\n(einer pro Zeile,\nmit Unterordnern):", Left = 14, Top = y + 3, Width = 185, Height = 60 });
            tWeitere = new TextBox { Left = 200, Top = y, Width = 420, Height = 82, Multiline = true, ScrollBars = ScrollBars.Vertical, WordWrap = false,
                Text = string.Join("\r\n", st.WeitereOrdner ?? Einstellungen.StandardWeitere()) };
            var bW = new Button { Text = "+", Left = 626, Top = y - 1, Width = 50, Height = 26 };
            bW.Click += (s, a) => { using (var d = new FolderBrowserDialog()) if (d.ShowDialog(this) == DialogResult.OK) tWeitere.AppendText((tWeitere.Text.Length > 0 && !tWeitere.Text.EndsWith("\n") ? "\r\n" : "") + d.SelectedPath); };
            Controls.Add(tWeitere); Controls.Add(bW); y += 90;
            cUeb = new CheckBox { Left = 200, Top = y, Width = 480, Text = "Neue 3D-Dateien von diesen Orten automatisch in die Sammlung verschieben", Checked = st.Ueberwachen };
            Controls.Add(cUeb); y += 30;

            Titel("Slicer", ref y);
            string gefunden = Slicer.Finde(st);
            tSlicer = Pfad("Slicer-Programm:", st.SlicerExe, false, ref y);
            Hinweis(string.IsNullOrEmpty(st.SlicerExe) ? (gefunden != null ? "Leer lassen = automatisch: " + gefunden : "Anycubic Slicer Next nicht gefunden – bitte .exe auswählen") : "", ref y);
            tVorlage = Pfad("Vorlage (.3mf vom Kobra X):", st.Vorlage3mf, false, ref y);
            string vinfo; string v = Slicer.FindeVorlage(b, out vinfo);
            Hinweis(string.IsNullOrEmpty(st.Vorlage3mf) ? (v != null ? "Leer lassen = automatisch neueste eigene Kobra-X-3MF: " + vinfo : "Noch keine Kobra-X-3MF in der Sammlung – im Slicer ein Projekt speichern") : "Drucker, Filament und Grundeinstellungen werden aus dieser Datei übernommen", ref y);

            cVirt = new CheckBox { Left = 200, Top = y, Width = 480, Text = "Preise automatisch im Hintergrund mit dem Slicer berechnen", Checked = !st.VirtuellAus };
            Controls.Add(cVirt); y += 30;

            Titel("Filament-Fotos", ref y);
            tFotos = Pfad("Ordner für Etikett-Fotos:", string.IsNullOrWhiteSpace(st.FotoOrdner) ? Lager.StandardFotoOrdner : st.FotoOrdner, true, ref y);
            Controls.Add(new Label { Text = "Google-Server (Web-App):", Left = 14, Top = y + 3, Width = 185 });
            tServer = new TextBox { Left = 200, Top = y, Width = 476, Text = st.ServerUrl ?? "" };
            Controls.Add(tServer); y += 32;
            Controls.Add(new Label { Text = "Server-Schlüssel:", Left = 14, Top = y + 3, Width = 185 });
            tKey = new TextBox { Left = 200, Top = y, Width = 476, Text = st.ServerKey ?? "", UseSystemPasswordChar = true };
            Controls.Add(tKey); y += 32;
            Hinweis("Für „📱 Mit dem Handy“: Google liest die Etiketten (kostenlos). Ohne Server liest die Windows-Texterkennung Fotos aus dem Ordner.", ref y);

            Titel("Datensicherung", ref y);
            tSich = Pfad("Sicherungs-Ordner:", Sicherung.Ordner(st), true, ref y);
            cSich = new CheckBox { Left = 200, Top = y, Width = 250, Text = "Täglich automatisch sichern", Checked = !st.SicherungAus };
            Controls.Add(cSich);
            var bSich = new Button { Text = "Jetzt sichern", Left = 470, Top = y - 3, Width = 206, Height = 28 };
            bSich.Click += (s, a) =>
            {
                Uebernehmen();
                try { string z = Sicherung.Jetzt(bib.Einst); bib.Einst.LetzteSicherung = DateTime.Now; MessageBox.Show(this, "Gesichert:\n" + z, "Datensicherung"); }
                catch (Exception ex) { MessageBox.Show(this, "Sicherung fehlgeschlagen: " + ex.Message, "Datensicherung"); }
            };
            Controls.Add(bSich); Design.Knopf(bSich, false); y += 32;
            Hinweis("ZIP mit Bestand, Index, Einstellungen und Historie; die 14 neuesten bleiben." + (st.LetzteSicherung > DateTime.MinValue ? " Zuletzt: " + st.LetzteSicherung.ToString("dd.MM.yyyy HH:mm") : " Noch keine Sicherung."), ref y);

            Titel("Preise", ref y);
            int y0 = y;
            nFil = Zahl("Filament €/kg", st.Filament, 0.5m, 2, 14, ref y);
            nStrom = Zahl("Strom €/kWh", st.Strom, 0.01m, 2, 14, ref y);
            nWatt = Zahl("Drucker Watt", st.Watt, 10, 0, 14, ref y);
            nFehl = Zahl("Fehldruck-Zuschlag %", st.Fehldruck, 1, 0, 14, ref y);
            nVersch = Zahl("Verschleiß €/h", st.Verschleiss, 0.05m, 2, 14, ref y);
            int y1 = y; y = y0;
            nArbeit = Zahl("Arbeitszeit min/Druck", st.ArbeitMin, 1, 0, 360, ref y);
            nLohn = Zahl("Stundenlohn €/h", st.Stundenlohn, 1, 2, 360, ref y);
            nAuf = Zahl("Gewinnaufschlag %", st.Aufschlag, 5, 0, 360, ref y);
            nMin = Zahl("Mindestpreis €", st.Mindestpreis, 0.5m, 2, 360, ref y);
            nRund = Zahl("Aufrunden auf €", st.Runden, 0.1m, 2, 360, ref y);
            y = Math.Max(y, y1) + 6;
            Controls.Add(new Label { Text = "Mengenrabatt", Left = 14, Top = y + 3, Width = 170 });
            tStaffel = new TextBox { Left = 189, Top = y, Width = 457, Text = st.Mengenrabatt ?? Einstellungen.StaffelStandard };
            Controls.Add(tStaffel); y += 28;
            Hinweis("Stückzahl:Rabatt in %, mit ; getrennt – z. B. „5:10; 10:15; 25:20“ = ab 5 Stück 10 %, ab 10 Stück 15 %, ab 25 Stück 20 %. Leer = kein Mengenrabatt. Gilt im Angebot, in der Rechnung und bei „Stück“ in den Details.", ref y);
            y += 6;

            Titel("Liefertermin im Angebot", ref y);
            int yt = y; nStdTag = Zahl("Druckstunden am Tag", st.DruckStdTag, 1, 1, 14, ref y); y = yt; nPuffer = Zahl("Puffer in Tagen", st.TerminPuffer, 1, 0, 360, ref y);
            Hinweis("So lange läuft jeder Drucker im Schnitt am Tag. Daraus und aus der Warteschlange entsteht der Vorschlag im Angebot.", ref y);
            y += 6;

            cAuto = new CheckBox { Left = 14, Top = y, Width = 600, Text = "Mit Windows starten (im Hintergrund, Downloads überwachen)", Checked = Programm.Autostart };
            Controls.Add(cAuto); y += 30;
            cTest = new CheckBox { Left = 14, Top = y, Width = 330, Text = "Testversionen erhalten", Checked = st.Testversionen };
            Controls.Add(cTest);
            var bUpd = new Button { Text = "Jetzt nach Updates suchen", Left = 400, Top = y - 3, Width = 276, Height = 28 };
            bUpd.Click += (s, a) => { var h = Owner as Hauptfenster; Uebernehmen(); if (h != null) h.UpdateSuchen(true); };
            Controls.Add(bUpd);
            Controls.Add(new Label { Text = "Version " + AppVersion.Wert, Left = 14, Top = y + 30, Width = 300, ForeColor = Color.DimGray });
            y += 64;

            var ok = new Button { Text = "Speichern", Left = Width - 250, Top = y, Width = 105, Height = 30, DialogResult = DialogResult.OK };
            var ab = new Button { Text = "Abbrechen", Left = Width - 136, Top = y, Width = 105, Height = 30, DialogResult = DialogResult.Cancel };
            ok.Click += (s, a) => Uebernehmen();
            Design.Knopf(ok, true); Design.Knopf(ab, false); Design.Knopf(bUpd, false);
            Controls.Add(ok); Controls.Add(ab); AcceptButton = ok; CancelButton = ab;
            Height = y + 90;
            int maxH = Screen.FromPoint(Cursor.Position).WorkingArea.Height - 20;
            if (Height > maxH) { Height = maxH; AutoScroll = true; }
        }

        void Titel(string t, ref int y)
        {
            Controls.Add(new Label { Text = t, Left = 14, Top = y, Width = 660, Height = 24, Font = Design.Fett(10.5f), ForeColor = Design.Akzent });
            y += 28;
        }
        void Hinweis(string t, ref int y)
        {
            if (string.IsNullOrEmpty(t)) return;
            Controls.Add(new Label { Text = t, Left = 200, Top = y - 4, Width = 490, Height = 34, Font = new Font("Segoe UI", 8.5f), ForeColor = Color.DimGray });
            y += 30;
        }
        TextBox Pfad(string titel, string wert, bool ordner, ref int y)
        {
            Controls.Add(new Label { Text = titel, Left = 14, Top = y + 3, Width = 185 });
            var tb = new TextBox { Left = 200, Top = y, Width = 420, Text = wert ?? "" };
            var bt = new Button { Text = "…", Left = 626, Top = y - 1, Width = 50, Height = 26 };
            bt.Click += (s, a) =>
            {
                if (ordner)
                {
                    using (var d = new FolderBrowserDialog { SelectedPath = tb.Text }) if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.SelectedPath;
                }
                else
                {
                    using (var d = new OpenFileDialog { Filter = titel.Contains("Vorlage") ? "3MF-Projekt|*.3mf" : "Programm|*.exe" })
                    {
                        try { if (tb.Text.Length > 0) d.InitialDirectory = Path.GetDirectoryName(tb.Text); } catch (Exception) { }
                        if (d.ShowDialog(this) == DialogResult.OK) tb.Text = d.FileName;
                    }
                }
            };
            Controls.Add(tb); Controls.Add(bt);
            y += 32;
            return tb;
        }
        NumericUpDown Zahl(string titel, double wert, decimal schritt, int stellen, int x, ref int y)
        {
            Controls.Add(new Label { Text = titel, Left = x, Top = y + 3, Width = 170 });
            var n = new NumericUpDown { Left = x + 175, Top = y, Width = 110, Minimum = 0, Maximum = 100000, DecimalPlaces = stellen, Increment = schritt, TextAlign = HorizontalAlignment.Right };
            n.Value = Math.Min(n.Maximum, Math.Max(n.Minimum, (decimal)wert));
            Controls.Add(n); y += 32;
            return n;
        }

        void Uebernehmen()
        {
            var st = bib.Einst;
            st.Bibliothek = tBib.Text.Trim();
            st.Ueberwacht = tUeb.Text.Trim();
            st.Ueberwachen = cUeb.Checked;
            st.WeitereOrdner = new System.Collections.Generic.List<string>();
            foreach (string z in tWeitere.Lines) if (z.Trim().Length > 0 && !st.WeitereOrdner.Contains(z.Trim())) st.WeitereOrdner.Add(z.Trim());
            st.SlicerExe = tSlicer.Text.Trim();
            st.Vorlage3mf = tVorlage.Text.Trim();
            st.Filament = (double)nFil.Value; st.Strom = (double)nStrom.Value; st.Watt = (double)nWatt.Value; st.Fehldruck = (double)nFehl.Value;
            st.Verschleiss = (double)nVersch.Value; st.ArbeitMin = (double)nArbeit.Value; st.Stundenlohn = (double)nLohn.Value; st.Aufschlag = (double)nAuf.Value;
            st.Mengenrabatt = tStaffel.Text.Trim();
            st.Mindestpreis = (double)nMin.Value; st.Runden = (double)nRund.Value;
            st.DruckStdTag = Math.Max(1, Math.Min(24, (double)nStdTag.Value)); st.TerminPuffer = (double)nPuffer.Value;
            st.Testversionen = cTest.Checked;
            st.VirtuellAus = !cVirt.Checked;
            st.FotoOrdner = tFotos.Text.Trim();
            st.ServerUrl = tServer.Text.Trim();
            st.ServerKey = tKey.Text.Trim();
            st.SicherungOrdner = tSich.Text.Trim() == Sicherung.StandardOrdner ? "" : tSich.Text.Trim();
            st.SicherungAus = !cSich.Checked;
            try { Programm.Autostart = cAuto.Checked; } catch (Exception) { }
        }
    }
}
