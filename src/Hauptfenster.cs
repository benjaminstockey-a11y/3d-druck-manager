using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace DruckManager
{
    public class Hauptfenster : Form
    {
        readonly Bibliothek bib;
        readonly bool startVersteckt;
        bool wirklichBeenden;

        // Farben
        static readonly Color Dunkel = Design.Text;
        static readonly Color Hell = Design.Grund;
        static readonly Color Gruen = Design.Gruen;
        static readonly Color Orange = Design.Orange;
        ToolStripStatusLabel preisStatus;
        Lager lager; FilamentAnsicht filamentAnsicht; TeileAnsicht teileAnsicht; Control modellAnsicht;
        ToolStripButton navModelle, navFilament, navTeile; ToolStripLabel sortLabel; Button bGedruckt;

        ToolStrip leiste; ToolStripButton bUpdate; Updater.Info updateInfo; ToolStripTextBox suche; ToolStripComboBox sortierung; ToolStripLabel statusLabel;
        ListBox projektListe; ListView liste; ImageList bilder;
        Panel details; PictureBox grossBild; Label lName, lProjekt, lWerte, lKosten, lKostenW, lVerkauf, lVerkaufTitel, lGrund, lQuelle;
        ComboBox cbProfil; CheckBox chkStuetzen; NumericUpDown nStueck; Label lStueck, lProjektPreis, lSelbst, lSelbstW, lAuf, lAufW, lGesamt; bool stueckSetzen; Button bOeffnen, bProfil, bProjekt, bOrdner, bVerschieben;
        NotifyIcon tray;

        List<Eintrag> sichtbar = new List<Eintrag>();
        readonly Dictionary<string, int> bildIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Eintrag aktuell;
        Eintrag letzteMeldung;
        volatile bool geaendert;
        volatile string statusText;
        Timer uiTimer;
        string letzteProjektSignatur = "";
        const string ALLE = "★ Alle Dateien", NEU = "★ Neu (letzte 7 Tage)";

        public Hauptfenster(Bibliothek b, bool versteckt)
        {
            bib = b; startVersteckt = versteckt;
            Text = "3D-Druck-Manager";
            Icon = Programm.AppIcon();
            Width = 1400; Height = 880; MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Hell;
            lager = new Lager(bib);
            lager.Laden();
            lager.UiAufruf = a => { try { if (IsHandleCreated && InvokeRequired) Invoke(a); else a(); } catch (Exception) { a(); } };
            lager.FotoErkannt += (m, f) => BeginInvokeSicher(() =>
            {
                tray.ShowBalloonTip(6000, "Filament-Foto eingelesen", m, ToolTipIcon.Info);
                statusLabel.Text = m;
                if (filamentAnsicht != null) filamentAnsicht.Aktualisieren();
            });
            Baue();
            try { lager.FotosBeobachten(); } catch (Exception) { }
            // Hintergrund-Meldungen nur gesammelt uebernehmen, damit die Oberflaeche flüssig bleibt
            bib.Geaendert += () => { geaendert = true; };
            bib.Status += s => { statusText = s; };
            bib.Neu += (e, h) => BeginInvokeSicher(() => NeueDateiMeldung(e, h));
            bib.SlicerWerte += l => BeginInvokeSicher(() =>
            {
                if (aktuell != null && l.Contains(aktuell)) ZeigeDetails(aktuell, true);
                tray.ShowBalloonTip(5000, "Preis aktualisiert", "Echte Werte vom Slicer übernommen:\n" + string.Join(", ", l.Select(x => x.Name)), ToolTipIcon.Info);
            });
            uiTimer = new Timer { Interval = 700 };
            uiTimer.Tick += (s, a) =>
            {
                string st = statusText;
                if (st != null && st != statusLabel.Text) statusLabel.Text = st;
                PreisStatusZeigen();
                if (geaendert)
                {
                    geaendert = false; Aktualisieren();
                    // Werte der angezeigten Datei haben sich geaendert (z. B. Hintergrund-Slicer fertig) -> Details neu
                    var ak = aktuell;
                    if (ak != null)
                    {
                        string sig = ak.Quelle + "|" + ak.Gramm + "|" + ak.Sekunden + "|" + ak.Virtuell;
                        if (sig != detailSignatur) ZeigeDetails(ak, true);
                    }
                }
                else if (bildNeu && Visible) { bildNeu = false; liste.Invalidate(); }
            };
            uiTimer.Start();
            // Updates: 1 Minute nach dem Start, danach alle 6 Stunden
            var updTimer = new Timer { Interval = 60000 };
            updTimer.Tick += (s, a) => { updTimer.Interval = 6 * 3600 * 1000; UpdateSuchen(false); };
            updTimer.Start();
        }

        void BeginInvokeSicher(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (Exception) { }
        }

        protected override void SetVisibleCore(bool value)
        {
            if (startVersteckt && !IsHandleCreated) { CreateHandle(); value = false; }
            base.SetVisibleCore(value);
        }

        // ------------------------------------------------------------ Aufbau
        void Baue()
        {
            // Kopfleiste
            leiste = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, BackColor = Design.Kopf, ForeColor = Design.KopfText, Padding = new Padding(14, 10, 14, 10), Renderer = new KopfRenderer(), AutoSize = true, Font = Design.Schrift(9.5f) };
            var logo = new ToolStripLabel("◆") { Font = Design.Fett(14f), ForeColor = Design.Akzent, Margin = new Padding(0, 0, 6, 0) };
            var titel = new ToolStripLabel("3D-Druck-Manager") { Font = Design.Fett(13f), ForeColor = Color.White, Margin = new Padding(0, 0, 22, 0) };
            navModelle = Knopf("Modelle", (s, a) => Ansicht(0));
            navFilament = Knopf("Filament", (s, a) => Ansicht(1));
            navTeile = Knopf("Ersatzteile && Zubehör", (s, a) => Ansicht(2));
            navTeile.Margin = new Padding(3, 0, 22, 0);
            suche = new ToolStripTextBox { Width = 260, AutoSize = false, BorderStyle = BorderStyle.FixedSingle, Font = Design.Schrift(10f), Margin = new Padding(0, 2, 10, 2) };
            suche.TextBox.Width = 260;
            Design.Platzhalter(suche.TextBox, "Dateien und Projekte durchsuchen …");
            suche.TextChanged += (s, a) => FuelleListe();
            sortierung = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, FlatStyle = FlatStyle.Flat, Font = Design.Schrift(9.5f) };
            sortierung.Items.AddRange(new object[] { "Neueste zuerst", "Name", "Verkaufspreis", "Druckzeit", "Gewicht" });
            sortierung.SelectedIndex = 0;
            sortierung.SelectedIndexChanged += (s, a) => FuelleListe();
            var bDownloads = Knopf("⟳  Downloads prüfen", (s, a) => { int n = bib.DownloadsJetztPruefen(); statusLabel.Text = n == 0 ? "Keine neuen 3D-Dateien in Downloads" : n + " Datei(en) werden übernommen …"; });
            var bSammlung = Knopf("📁  Sammlung", (s, a) => Process.Start("explorer.exe", "\"" + bib.Einst.Bibliothek + "\""));
            var bEinst = Knopf("⚙  Einstellungen", (s, a) => EinstellungenZeigen());
            bUpdate = Knopf("⬆  Update installieren", (s, a) => UpdateInstallieren());
            bUpdate.Tag = "akzent"; bUpdate.ForeColor = Color.White; bUpdate.Font = Design.Fett(9.5f); bUpdate.Visible = false;
            foreach (ToolStripItem k in new ToolStripItem[] { bDownloads, bSammlung, bEinst, bUpdate }) k.Alignment = ToolStripItemAlignment.Right;
            sortLabel = new ToolStripLabel("Sortieren") { ForeColor = Design.KopfLeise, Margin = new Padding(4, 0, 6, 0) };
            leiste.Items.AddRange(new ToolStripItem[] { logo, titel, navModelle, navFilament, navTeile, suche, sortLabel, sortierung,
                bEinst, bSammlung, bDownloads, bUpdate });

            // Statusleiste unten
            var fuss = new StatusStrip { Renderer = new FussRenderer(), SizingGrip = false, Font = Design.Schrift(9f), Padding = new Padding(12, 3, 12, 3) };
            statusLabel = new ToolStripStatusLabel("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Design.Leise };
            preisStatus = new ToolStripStatusLabel("") { ForeColor = Design.Leise };
            fuss.Items.AddRange(new ToolStripItem[] { statusLabel, preisStatus });

            // links: Projekte
            projektListe = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = Design.Schrift(9.75f), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 32, BackColor = Design.Flaeche };
            projektListe.DrawItem += ProjektZeichnen;
            projektListe.SelectedIndexChanged += (s, a) => FuelleListe();
            var pm = new ContextMenuStrip();
            pm.Items.Add("Projekt umbenennen …", null, (s, a) => ProjektUmbenennen());
            pm.Items.Add("Ganzes Projekt mit Profil im Slicer öffnen", null, (s, a) => ProjektMitProfil(null));
            projektListe.ContextMenuStrip = pm;
            var linksTitel = new Label { Text = "PROJEKTE", Dock = DockStyle.Top, Height = 40, Font = Design.Fett(8.5f), ForeColor = Design.Leise, Padding = new Padding(14, 16, 0, 0), BackColor = Design.Flaeche };
            var links = new Panel { Dock = DockStyle.Fill, BackColor = Design.Flaeche, Padding = new Padding(6, 0, 6, 6) };
            links.Controls.Add(projektListe); links.Controls.Add(linksTitel);

            // Mitte: Dateien mit Vorschaubildern
            // die ImageList gibt nur die Kachelgroesse vor; die Vorschaubilder liegen in "vorschauen" und werden selbst gezeichnet
            bilder = new ImageList { ImageSize = new Size(156, 186), ColorDepth = ColorDepth.Depth32Bit };
            bilder.Images.Add(new Bitmap(156, 186));
            vorschauen.Add(LeerBild());
            liste = new ListView { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = bilder, VirtualMode = true, BorderStyle = BorderStyle.None, BackColor = Design.Grund, MultiSelect = true, HideSelection = false, OwnerDraw = true };
            liste.DrawItem += KarteZeichnen;
            liste.HandleCreated += (s, a) => Design.KachelAbstand(liste, 184, 226);
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(liste, true, null);
            liste.RetrieveVirtualItem += Liste_RetrieveVirtualItem;
            liste.SelectedIndexChanged += (s, a) => AuswahlGeaendert();
            liste.VirtualItemsSelectionRangeChanged += (s, a) => AuswahlGeaendert();
            liste.DoubleClick += (s, a) => OeffneOriginal();
            var lm = new ContextMenuStrip();
            lm.Items.Add("Im Slicer öffnen (wie die Datei ist)", null, (s, a) => OeffneOriginal());
            lm.Items.Add("Mit Profil im Slicer öffnen", null, (s, a) => MitProfil(Auswahl()));
            lm.Items.Add(new ToolStripSeparator());
            lm.Items.Add("In anderes Projekt verschieben …", null, (s, a) => Verschieben());
            lm.Items.Add("Neues Projekt aus Auswahl …", null, (s, a) => NeuesProjekt());
            lm.Items.Add(new ToolStripSeparator());
            lm.Items.Add("Neu auswerten (Bild, Gewicht, Zeit)", null, (s, a) => { foreach (var e in Auswahl()) { bildIndexEntfernen(e); bib.NeuAuswerten(e); } });
            lm.Items.Add("Im Ordner zeigen", null, (s, a) => ImOrdner());
            liste.ContextMenuStrip = lm;

            // rechts: Details
            details = new Panel { Dock = DockStyle.Fill, BackColor = Design.Flaeche, Padding = new Padding(14), AutoScroll = true };
            BaueDetails();

            var splitRechts = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = 1, BackColor = Design.Rand };
            splitRechts.Panel1.Controls.Add(liste);
            splitRechts.Panel2.Controls.Add(details);
            var splitLinks = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 1, BackColor = Design.Rand };
            splitLinks.Panel1.Controls.Add(links);
            splitLinks.Panel2.Controls.Add(splitRechts);
            // Inhalt: Modelle, Filament, Ersatzteile – je nach Reiter
            modellAnsicht = splitLinks;
            filamentAnsicht = new FilamentAnsicht(lager) { Visible = false };
            filamentAnsicht.FotoOrdner = () => string.IsNullOrWhiteSpace(bib.Einst.FotoOrdner) ? Lager.StandardFotoOrdner : bib.Einst.FotoOrdner;
            teileAnsicht = new TeileAnsicht(lager) { Visible = false };
            var inhalt = new Panel { Dock = DockStyle.Fill };
            inhalt.Controls.Add(splitLinks); inhalt.Controls.Add(filamentAnsicht); inhalt.Controls.Add(teileAnsicht);
            Controls.Add(inhalt);
            Controls.Add(leiste);
            Controls.Add(fuss);
            Ansicht(0);
            Load += (s, a) =>
            {
                splitLinks.SplitterDistance = 270;
                splitRechts.SplitterDistance = Math.Max(300, splitRechts.Width - 390);
                Aktualisieren();
            };

            // Tray
            tray = new NotifyIcon { Icon = Programm.AppIcon(), Text = "3D-Druck-Manager", Visible = true };
            var tm = new ContextMenuStrip();
            tm.Items.Add("Öffnen", null, (s, a) => Zeigen());
            tm.Items.Add("Downloads jetzt prüfen", null, (s, a) => bib.DownloadsJetztPruefen());
            tm.Items.Add(new ToolStripSeparator());
            tm.Items.Add("Beenden", null, (s, a) => { wirklichBeenden = true; Close(); });
            tray.ContextMenuStrip = tm;
            tray.DoubleClick += (s, a) => Zeigen();
            tray.BalloonTipClicked += (s, a) => { Zeigen(); if (letzteMeldung != null) Zeige(letzteMeldung); };
        }

        ToolStripButton Knopf(string text, EventHandler h)
        {
            var k = new ToolStripButton(text) { ForeColor = Design.KopfText, Margin = new Padding(3, 0, 3, 0), Padding = new Padding(8, 4, 8, 4) };
            k.Click += h; return k;
        }

        Label Lab(int y, float size, FontStyle st, Color c, int h)
        {
            if (c == Color.Black) c = Design.Text; else if (c == Color.DimGray) c = Design.Leise;
            var l = new Label { Left = 14, Top = y, Width = 340, Height = h, Font = st == FontStyle.Bold ? Design.Fett(size) : new Font("Segoe UI", size, st), ForeColor = c, AutoSize = false };
            details.Controls.Add(l); return l;
        }
        Button Btn(string t, int y, EventHandler h, bool haupt)
        {
            var b = new Button { Text = t, Left = 14, Top = y, Width = 340, Height = 34 };
            Design.Knopf(b, haupt);
            b.Click += h; details.Controls.Add(b); return b;
        }

        void BaueDetails()
        {
            grossBild = new PictureBox { Left = 14, Top = 6, Width = 340, Height = 190, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Design.GrauHell };
            details.Controls.Add(grossBild);
            lName = Lab(202, 11.5f, FontStyle.Bold, Color.Black, 42);
            lProjekt = Lab(244, 9f, FontStyle.Regular, Color.DimGray, 20);
            lWerte = Lab(266, 9.5f, FontStyle.Regular, Color.Black, 56);
            lQuelle = Lab(322, 8.5f, FontStyle.Italic, Orange, 30);
            lKosten = Lab(354, 9.5f, FontStyle.Regular, Color.Black, 72); lKosten.Width = 230;
            lKostenW = Lab(354, 9.5f, FontStyle.Regular, Color.Black, 72); lKostenW.Left = 244; lKostenW.Width = 110; lKostenW.TextAlign = ContentAlignment.TopRight;
            var sepK = new Label { Left = 14, Top = 428, Width = 340, Height = 1, BackColor = Design.RandStark }; details.Controls.Add(sepK);
            lSelbst = Lab(432, 9.5f, FontStyle.Bold, Color.Black, 19); lSelbst.Width = 230;
            lSelbstW = Lab(432, 9.5f, FontStyle.Bold, Color.Black, 19); lSelbstW.Left = 244; lSelbstW.Width = 110; lSelbstW.TextAlign = ContentAlignment.TopRight;
            lAuf = Lab(451, 9.5f, FontStyle.Regular, Color.DimGray, 36); lAuf.Width = 230;
            lAufW = Lab(451, 9.5f, FontStyle.Regular, Color.DimGray, 36); lAufW.Left = 244; lAufW.Width = 110; lAufW.TextAlign = ContentAlignment.TopRight;
            lVerkaufTitel = Lab(490, 9f, FontStyle.Regular, Gruen, 18); lVerkaufTitel.Width = 250;
            lVerkauf = Lab(508, 21f, FontStyle.Bold, Gruen, 40); lVerkauf.Width = 250;
            lStueck = Lab(490, 8.5f, FontStyle.Regular, Color.DimGray, 18); lStueck.Left = 270; lStueck.Width = 84; lStueck.Text = "Stück/Druck"; lStueck.TextAlign = ContentAlignment.TopRight;
            nStueck = new NumericUpDown { Left = 294, Top = 512, Width = 60, Minimum = 1, Maximum = 200, Value = 1, TextAlign = HorizontalAlignment.Right };
            nStueck.ValueChanged += (s, a) => { if (!stueckSetzen && aktuell != null) ZeigeDetails(aktuell, true); };
            nStueck.TextChanged += (s, a) => { int v; if (int.TryParse(nStueck.Text, out v) && v >= 1 && v <= 200 && v != nStueck.Value) nStueck.Value = v; };
            details.Controls.Add(nStueck);
            lGesamt = Lab(550, 9.5f, FontStyle.Bold, Gruen, 20);
            lProjektPreis = Lab(570, 9f, FontStyle.Regular, Gruen, 20);
            var trenn = new Label { Left = 14, Top = 594, Width = 340, Height = 1, BackColor = Design.Rand }; details.Controls.Add(trenn);
            var lDruck = Lab(602, 8.5f, FontStyle.Bold, Design.Leise, 20); lDruck.Text = "DRUCKEN";
            cbProfil = new ComboBox { Left = 14, Top = 624, Width = 340, DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat };
            foreach (var p in Profil.Alle) cbProfil.Items.Add(p.Name);
            cbProfil.SelectedIndexChanged += (s, a) => { if (cbProfil.SelectedIndex >= 0) lGrund.Text = Profil.Alle[cbProfil.SelectedIndex].Beschreibung + (vorschlagText.Length > 0 ? "\nVorschlag: " + vorschlagText : ""); };
            details.Controls.Add(cbProfil);
            chkStuetzen = new CheckBox { Left = 14, Top = 651, Width = 340, Text = "Stützen (Baumstützen automatisch)" };
            details.Controls.Add(chkStuetzen);
            lGrund = Lab(676, 8.5f, FontStyle.Regular, Color.DimGray, 60);
            bProfil = Btn("▶ Mit diesem Profil im Slicer öffnen", 738, (s, a) => MitProfil(Auswahl()), true);
            bProjekt = Btn("▶ Ganzes Projekt mit Profil öffnen", 776, (s, a) => ProjektMitProfil(aktuell == null ? null : aktuell.Projekt), false);
            bOeffnen = Btn("Im Slicer öffnen (Datei unverändert)", 814, (s, a) => OeffneOriginal(), false);
            bVerschieben = Btn("In anderes Projekt verschieben …", 852, (s, a) => Verschieben(), false);
            bOrdner = Btn("Im Ordner zeigen", 890, (s, a) => ImOrdner(), false);
            bGedruckt = Btn("✓  Gedruckt – Filament abziehen …", 928, (s, a) => Gedruckt(), false);
            ZeigeDetails(null);
        }
        string vorschlagText = "";

        void Ansicht(int n)
        {
            modellAnsicht.Visible = n == 0; filamentAnsicht.Visible = n == 1; teileAnsicht.Visible = n == 2;
            var navs = new[] { navModelle, navFilament, navTeile };
            for (int i = 0; i < navs.Length; i++) { navs[i].Tag = i == n ? "aktiv" : null; navs[i].ForeColor = i == n ? Color.White : Design.KopfLeise; }
            suche.Visible = sortLabel.Visible = sortierung.Visible = n == 0;
            if (n == 1) filamentAnsicht.Aktualisieren();
            if (n == 2) teileAnsicht.Aktualisieren();
            leiste.Invalidate();
        }

        // Druck fertig: Filamentverbrauch (Gewicht x Stueck) von einer Sorte abziehen
        void Gedruckt()
        {
            var e = aktuell; if (e == null) return;
            if (lager.Filamente.Count == 0) { MessageBox.Show(this, "Noch kein Filament angelegt – oben unter „Filament“ eine Sorte anlegen oder ein Etikett-Foto einlesen.", Text); return; }
            double vorschlag = Math.Round(e.Gramm * (double)nStueck.Value);
            using (var f = new Form { Text = "Gedruckt – Filament abziehen", Width = 480, Height = 230, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font, BackColor = Design.Flaeche })
            {
                var l1 = new Label { Text = "Welches Filament wurde verwendet?", Left = 16, Top = 16, Width = 430 };
                var cb = new ComboBox { Left = 16, Top = 40, Width = 432, DropDownStyle = ComboBoxStyle.DropDownList };
                foreach (var x in lager.Filamente) cb.Items.Add(x.Name + "  (" + x.Bestand + ")");
                int vor = lager.Filamente.ToList().FindIndex(x => x.Name == lager.LetzteSorte);
                cb.SelectedIndex = vor >= 0 ? vor : 0;
                var l2 = new Label { Text = "Verbrauch (" + (nStueck.Value > 1 ? nStueck.Value + " Stück, " : "") + "Gewicht laut Slicer):", Left = 16, Top = 78, Width = 300 };
                var n = new NumericUpDown { Left = 320, Top = 76, Width = 90, Minimum = 0, Maximum = 100000, DecimalPlaces = 0, Value = (decimal)Math.Max(0, vorschlag), TextAlign = HorizontalAlignment.Right };
                var lg = new Label { Text = "g", Left = 416, Top = 78, Width = 30 };
                var ok = new Button { Text = "Abziehen", Left = 252, Top = 130, Width = 96, Height = 30, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 354, Top = 130, Width = 96, Height = 30, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                f.Controls.AddRange(new Control[] { l1, cb, l2, n, lg, ok, ab }); f.AcceptButton = ok; f.CancelButton = ab;
                if (f.ShowDialog(this) != DialogResult.OK || cb.SelectedIndex < 0) return;
                var sorte = lager.Filamente[cb.SelectedIndex];
                sorte.Verbrauche((double)n.Value);
                lager.LetzteSorte = sorte.Name;
                lager.Filamente.ResetItem(cb.SelectedIndex);
                lager.Speichern();
                statusLabel.Text = Fmt.Gramm((double)n.Value) + " von " + sorte.Name + " abgezogen – noch " + sorte.Bestand + (sorte.Nachbestellen > 0 ? " · ⚠ nachbestellen" : "");
                if (sorte.Nachbestellen > 0) tray.ShowBalloonTip(6000, "Filament nachbestellen", sorte.Name + ": nur noch " + sorte.Voll + " volle Rolle(n), Mindestbestand " + sorte.Mindest + ".", ToolTipIcon.Warning);
            }
        }

        // ------------------------------------------------------------ Zeichnen
        void ProjektZeichnen(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Design.Flaeche)) g.FillRectangle(b, e.Bounds);
            string eintrag = projektListe.Items[e.Index] as string ?? "";
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4);
            if (sel) Design.FuelleRund(g, r, 6, Design.AkzentHell, null);
            string name = eintrag, zahl = "";
            if (eintrag.StartsWith(ALLE)) { name = "Alle Dateien"; lock (bib.Sperre) zahl = bib.Eintraege.Count.ToString(); }
            else if (eintrag.StartsWith(NEU)) { name = "Neu (7 Tage)"; int i = eintrag.LastIndexOf('('); zahl = i > 0 ? eintrag.Substring(i + 1).TrimEnd(')') : ""; }
            else { string p = ProjektVon(eintrag); if (p != eintrag) { zahl = eintrag.Substring(p.Length).Trim().Trim('(', ')'); name = p; } }
            bool fest = eintrag.StartsWith("★");
            var font = fest || sel ? Design.Fett(9.75f) : projektListe.Font;
            int rechts = r.Right - 6;
            if (zahl.Length > 0)
                rechts -= Design.Plakette(g, zahl, Design.Schrift(8f), rechts, r.Y + (r.Height - 18) / 2, sel ? Design.Akzent : Design.GrauHell, sel ? Color.White : Design.Leise, true) + 6;
            var tr = new Rectangle(r.X + 10, r.Y, rechts - r.X - 10, r.Height);
            TextRenderer.DrawText(g, (fest ? (eintrag.StartsWith(ALLE) ? "▦  " : "✦  ") : "") + name, font, tr, sel ? Design.Akzent : Design.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (eintrag.StartsWith(NEU)) using (var pen = new Pen(Design.Rand)) g.DrawLine(pen, r.X + 8, e.Bounds.Bottom - 1, r.Right - 8, e.Bounds.Bottom - 1);
        }

        void KarteZeichnen(object sender, DrawListViewItemEventArgs a)
        {
            a.DrawDefault = false;
            int i = a.ItemIndex;
            if (i < 0 || i >= sichtbar.Count) return;
            var e = sichtbar[i];
            var g = a.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var b = a.Bounds;
            using (var hg = new SolidBrush(Design.Grund)) g.FillRectangle(hg, b);
            var karte = new Rectangle(b.X + 6, b.Y + 4, Math.Min(b.Width, 180) - 12, Math.Max(b.Height, 214) - 8);
            bool sel = liste.SelectedIndices.Contains(i);
            Design.FuelleRund(g, karte, 10, sel ? Design.AkzentHell : Design.Flaeche, sel ? Design.Akzent : Design.Rand);
            if (sel) using (var p = new Pen(Design.Akzent, 2f)) using (var pfad = Design.Rund(karte, 10)) g.DrawPath(p, pfad);
            int bi = BildFuer(e);
            int bx = karte.X + (karte.Width - 128) / 2, by = karte.Y + 10;
            if (bi >= 0 && bi < vorschauen.Count) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(vorschauen[bi], bx, by, 128, 128); }
            // Dateityp oben links
            Design.Plakette(g, e.Endung, Design.Fett(7f), karte.X + 8, karte.Y + 8, Design.GrauHell, Design.Leise, false);
            var nameR = new Rectangle(karte.X + 8, by + 132, karte.Width - 16, 34);
            TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(e.Name), Design.Schrift(8.75f), nameR, Design.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            if (e.Quelle > 0)
            {
                bool schaetz = e.Quelle == 2;
                string preis = (schaetz ? "≈ " : "") + Fmt.Eur(Preis.Rechne(e.Gramm, e.Sekunden, bib.Einst).Verkauf);
                var f = Design.Fett(8.5f);
                int w = TextRenderer.MeasureText(g, preis, f, Size.Empty, TextFormatFlags.NoPadding).Width + 12;
                Design.Plakette(g, preis, f, karte.X + (karte.Width - w) / 2, karte.Bottom - 26, schaetz ? Design.OrangeHell : Design.GruenHell, schaetz ? Design.Orange : Design.Gruen, false);
            }
            else if (!e.Analysiert)
                TextRenderer.DrawText(g, "wird ausgewertet …", Design.Schrift(8f), new Rectangle(karte.X, karte.Bottom - 26, karte.Width, 20), Design.Leise, TextFormatFlags.HorizontalCenter);
        }

        int letzteOffen = -1;
        void PreisStatusZeigen()
        {
            if (preisStatus == null) return;
            string vs = bib.VirtuellStatus ?? "";
            int offen = bib.VirtuellOffen();
            string t;
            if (bib.Einst.VirtuellAus) t = "Preise: Hintergrund-Slicer aus";
            else if (offen > 0 && vs.Length > 0 && !vs.StartsWith("slict")) t = "Hintergrund-Slicer " + vs + " – " + offen + " Dateien offen";
            else if (offen > 0) t = "⟳  Hintergrund-Slicer: noch " + offen + " Dateien";
            else t = "✓  Alle Preise berechnet";
            if (t != preisStatus.Text) preisStatus.Text = t;
            if (offen != letzteOffen) { letzteOffen = offen; liste.Invalidate(); }
        }

        static Bitmap LeerBild()
        {
            var b = new Bitmap(128, 128);
            using (var g = Graphics.FromImage(b)) g.Clear(Design.GrauHell);
            return b;
        }

        // ------------------------------------------------------------ Daten anzeigen
        void Aktualisieren()
        {
            string alt = projektListe.SelectedItem as string;
            var projekte = bib.Projekte();
            Dictionary<string, int> zaehl;
            int neu;
            lock (bib.Sperre)
            {
                zaehl = bib.Eintraege.GroupBy(e => e.Projekt ?? "", StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
                neu = bib.Eintraege.Count(e => (DateTime.Now - e.Hinzu).TotalDays <= 7);
                Text = "3D-Druck-Manager – " + bib.Eintraege.Count + " Dateien";
            }
            // Projekte mit mehreren Dateien zuerst, danach Einzeldateien
            var eintraege = new List<string>();
            foreach (string p in projekte.OrderBy(q => { int c; zaehl.TryGetValue(q, out c); return c > 1 ? 0 : 1; }).ThenBy(q => q, StringComparer.CurrentCultureIgnoreCase))
            {
                int n; zaehl.TryGetValue(p, out n);
                eintraege.Add(n > 1 ? p + "  (" + n + ")" : p);
            }
            string sig = neu + "|" + string.Join("\n", eintraege);
            if (sig == letzteProjektSignatur) { FuelleListe(); return; }
            letzteProjektSignatur = sig;
            projektListe.BeginUpdate();
            projektListe.Items.Clear();
            projektListe.Items.Add(ALLE);
            projektListe.Items.Add(NEU + " (" + neu + ")");
            foreach (string x in eintraege) projektListe.Items.Add(x);
            projektListe.EndUpdate();
            int idx = alt == null ? 0 : projektListe.Items.IndexOf(alt);
            if (idx < 0 && alt != null) for (int i = 0; i < projektListe.Items.Count; i++) if (ProjektVon((string)projektListe.Items[i]) == ProjektVon(alt)) { idx = i; break; }
            if (projektListe.SelectedIndex != Math.Max(0, idx)) projektListe.SelectedIndex = Math.Max(0, idx);
            else FuelleListe();
        }

        static string ProjektVon(string listeneintrag)
        {
            if (listeneintrag == null) return null;
            int i = listeneintrag.LastIndexOf("  (", StringComparison.Ordinal);
            return i > 0 && listeneintrag.EndsWith(")") ? listeneintrag.Substring(0, i) : listeneintrag;
        }

        void FuelleListe()
        {
            string sel = projektListe.SelectedItem as string;
            string q = (suche.Text ?? "").Trim().ToLowerInvariant();
            List<Eintrag> l;
            lock (bib.Sperre) l = bib.Eintraege.ToList();
            if (q.Length > 0)
            {
                // Suche gilt immer fuer die ganze Sammlung, egal welches Projekt links gewaehlt ist; mehrere Woerter = alle muessen vorkommen
                string[] woerter = q.Replace('+', ' ').Replace('_', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                l = l.Where(e => { string t = (e.Datei + " " + (e.Projekt ?? "")).ToLowerInvariant().Replace('+', ' ').Replace('_', ' '); return woerter.All(w => t.Contains(w)); }).ToList();
            }
            else if (sel != null && sel.StartsWith(NEU)) l = l.Where(e => (DateTime.Now - e.Hinzu).TotalDays <= 7).ToList();
            else if (sel != null && sel != ALLE) { string p = ProjektVon(sel); l = l.Where(e => string.Equals(e.Projekt ?? "", p, StringComparison.OrdinalIgnoreCase)).ToList(); }
            switch (sortierung.SelectedIndex)
            {
                case 1: l = l.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); break;
                case 2: l = l.OrderByDescending(e => e.Quelle > 0 ? Preis.Rechne(e.Gramm, e.Sekunden, bib.Einst).Verkauf : -1).ToList(); break;
                case 3: l = l.OrderByDescending(e => e.Sekunden).ToList(); break;
                case 4: l = l.OrderByDescending(e => e.Gramm).ToList(); break;
                default: l = l.OrderByDescending(e => e.Hinzu).ToList(); break;
            }
            var vorher = new HashSet<Eintrag>();
            foreach (int i in liste.SelectedIndices) if (i >= 0 && i < sichtbar.Count) vorher.Add(sichtbar[i]);
            bool gleich = l.Count == sichtbar.Count && l.SequenceEqual(sichtbar);
            sichtbar = l;
            if (!gleich)
            {
                liste.SelectedIndices.Clear();
                liste.VirtualListSize = l.Count;
                for (int i = 0; i < l.Count; i++) if (vorher.Contains(l[i])) liste.SelectedIndices.Add(i);
            }
            liste.Invalidate();
            if (aktuell != null && !l.Contains(aktuell)) ZeigeDetails(null);
            else if (aktuell != null && aktuell.Analysiert != gezeigtAnalysiert) ZeigeDetails(aktuell);
        }

        void Liste_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs a)
        {
            if (a.ItemIndex < 0 || a.ItemIndex >= sichtbar.Count) { a.Item = new ListViewItem(""); return; }
            var e = sichtbar[a.ItemIndex];
            // fester Text, damit alle Kacheln gleich hoch sind (Name und Preis zeichnet KarteZeichnen)
            a.Item = new ListViewItem(" ", 0);
        }

        // Vorschaubilder im Hintergrund laden, damit die Liste nie blockiert
        readonly Queue<string> bildWarteschlange = new Queue<string>();
        readonly HashSet<string> bildAngefragt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly System.Threading.AutoResetEvent bildSignal = new System.Threading.AutoResetEvent(false);
        System.Threading.Thread bildLader;

        int BildFuer(Eintrag e)
        {
            string p = bib.Bild(e);
            int i;
            if (bildIndex.TryGetValue(p, out i)) return i;
            if (!bildAngefragt.Contains(p))
            {
                bildAngefragt.Add(p);
                lock (bildWarteschlange) bildWarteschlange.Enqueue(p);
                bildSignal.Set();
                if (bildLader == null)
                {
                    bildLader = new System.Threading.Thread(BildLaderSchleife) { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal };
                    bildLader.Start();
                }
            }
            return 0;
        }

        void BildLaderSchleife()
        {
            while (true)
            {
                string p = null;
                lock (bildWarteschlange) if (bildWarteschlange.Count > 0) p = bildWarteschlange.Dequeue();
                if (p == null) { bildSignal.WaitOne(2000); continue; }
                Bitmap b = null;
                try
                {
                    if (File.Exists(p))
                        using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var img = Image.FromStream(fs))
                        {
                            b = new Bitmap(128, 128);
                            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(img, 0, 0, 128, 128); }
                        }
                }
                catch (Exception) { b = null; }
                string pfad = p; Bitmap bild = b;
                BeginInvokeSicher(() =>
                {
                    if (bild == null) { bildAngefragt.Remove(pfad); return; }   // spaeter erneut versuchen (Bild noch nicht erzeugt)
                    vorschauen.Add(bild);
                    bildIndex[pfad] = vorschauen.Count - 1;
                    bildNeu = true;
                });
            }
        }
        bool bildNeu;
        readonly List<Bitmap> vorschauen = new List<Bitmap>();

        void bildIndexEntfernen(Eintrag e) { bildIndex.Remove(bib.Bild(e)); bildAngefragt.Remove(bib.Bild(e)); }

        List<Eintrag> Auswahl()
        {
            var r = new List<Eintrag>();
            foreach (int i in liste.SelectedIndices) if (i >= 0 && i < sichtbar.Count) r.Add(sichtbar[i]);
            if (r.Count == 0 && aktuell != null) r.Add(aktuell);
            return r;
        }

        void AuswahlGeaendert()
        {
            var a = new List<Eintrag>();
            foreach (int i in liste.SelectedIndices) if (i >= 0 && i < sichtbar.Count) a.Add(sichtbar[i]);
            if (a.Count > 0) ZeigeDetails(a[0]);
        }

        void Zeige(Eintrag e)
        {
            projektListe.SelectedIndex = 0;
            suche.Text = "";
            int i = sichtbar.IndexOf(e);
            if (i >= 0) { liste.SelectedIndices.Clear(); liste.SelectedIndices.Add(i); liste.EnsureVisible(i); }
            ZeigeDetails(e);
        }

        bool gezeigtAnalysiert;
        string detailSignatur = "";
        void ZeigeDetails(Eintrag e) { ZeigeDetails(e, false); }
        void ZeigeDetails(Eintrag e, bool nurPreis)
        {
            if (!nurPreis && !ReferenceEquals(e, aktuell) && nStueck != null && nStueck.Value != 1) { stueckSetzen = true; nStueck.Value = 1; stueckSetzen = false; }
            aktuell = e;
            gezeigtAnalysiert = e != null && e.Analysiert;
            detailSignatur = e == null ? "" : e.Quelle + "|" + e.Gramm + "|" + e.Sekunden + "|" + e.Virtuell;
            bool da = e != null;
            foreach (Control c in new Control[] { cbProfil, chkStuetzen, bOeffnen, bProfil, bProjekt, bOrdner, bVerschieben, bGedruckt }) c.Enabled = da;
            if (grossBild.Image != null) { var alt = grossBild.Image; grossBild.Image = null; alt.Dispose(); }
            if (!da)
            {
                lName.Text = "Keine Datei ausgewählt"; lProjekt.Text = ""; lProjektPreis.Text = ""; lWerte.Text = "Links ein Projekt wählen, dann eine Datei anklicken."; lQuelle.Text = "";
                lKosten.Text = ""; lKostenW.Text = ""; lSelbst.Text = ""; lSelbstW.Text = ""; lAuf.Text = ""; lAufW.Text = ""; lGesamt.Text = ""; lVerkauf.Text = ""; lVerkaufTitel.Text = ""; lGrund.Text = ""; vorschlagText = "";
                return;
            }
            try
            {
                string p = bib.Bild(e);
                if (File.Exists(p)) using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) grossBild.Image = new Bitmap(Image.FromStream(fs));
            }
            catch (Exception) { }
            lName.Text = e.Name;
            List<Eintrag> imProjekt; lock (bib.Sperre) imProjekt = bib.Eintraege.Where(x => string.Equals(x.Projekt, e.Projekt, StringComparison.OrdinalIgnoreCase)).ToList();
            int n = imProjekt.Count;
            string projektPreis = "";
            var druckbarImProjekt = imProjekt.Where(x => x.Quelle > 0 && (x.Endung == "STL" || x.Endung == "OBJ")).ToList();
            if (druckbarImProjekt.Count > 1)
            {
                // alle Teile zusammen: Summe der Einzelpreise (jedes Teil mit seiner Arbeitszeit)
                double summe = druckbarImProjekt.Sum(x => Preis.Rechne(x.Gramm, x.Sekunden, bib.Einst).Verkauf);
                projektPreis = "\nAlle " + druckbarImProjekt.Count + " Teile zusammen: " + (druckbarImProjekt.Any(x => x.Quelle == 2) ? "≈ " : "") + Fmt.Eur(summe);
            }
            lProjekt.Text = "Projekt: " + e.Projekt + (n > 1 ? "  (" + n + " Dateien)" : "");
            lProjektPreis.Text = projektPreis.TrimStart('\n');
            string groesse = e.GX > 0 ? string.Format("{0:0} × {1:0} × {2:0} mm", e.GX, e.GY, e.GZ) : "–";
            if (!e.Analysiert)
            {
                lWerte.Text = "Wird gerade ausgewertet …"; lQuelle.Text = ""; lKosten.Text = ""; lKostenW.Text = ""; lSelbst.Text = ""; lSelbstW.Text = ""; lAuf.Text = ""; lAufW.Text = ""; lGesamt.Text = ""; lVerkauf.Text = ""; lVerkaufTitel.Text = "";
            }
            else if (e.Quelle == 0)
            {
                lWerte.Text = "Größe: " + groesse + "\nGewicht/Druckzeit: nicht ermittelbar";
                lQuelle.Text = e.Endung == "STEP" || e.Endung == "STP" ? "STEP-Datei: erst im Slicer oder in Fusion öffnen." : "Keine Werte (z. B. unplausible Modellgröße).";
                lKosten.Text = ""; lKostenW.Text = ""; lSelbst.Text = ""; lSelbstW.Text = ""; lAuf.Text = ""; lAufW.Text = ""; lGesamt.Text = ""; lVerkauf.Text = ""; lVerkaufTitel.Text = "";
            }
            else
            {
                string pre = e.Quelle == 2 ? "≈ " : "";
                lWerte.Text = "Gewicht: " + pre + Fmt.Gramm(e.Gramm) + "\nDruckzeit: " + pre + Fmt.Zeit(e.Sekunden) + "\nGröße: " + groesse;
                bool kommt = bib.BrauchtVirtuell(e) && !bib.Einst.VirtuellAus;
                if (kommt) bib.VirtuellVorziehen(e);
                string fehler = (e.Virtuell ?? "").StartsWith("Fehler") ? "\nHintergrund-Slicer: " + e.Virtuell.Substring(7).Trim() : "";
                if (e.Quelle == 2) { lQuelle.Text = kommt ? "Vorläufig geschätzt – wird gerade im Hintergrund mit deinem Kobra-X-Profil geslict." : "Geschätzt aus dem Modell (Wände ca. 1 mm, 15 % Füllung, PLA)." + fehler; lQuelle.ForeColor = Orange; }
                else if (e.Quelle == 4) { lQuelle.Text = string.IsNullOrEmpty(e.Virtuell) ? "✓ Automatisch geslict – wird gerade neu berechnet" : "✓ Automatisch im Hintergrund geslict (Kobra X, " + ((e.Virtuell ?? "").StartsWith("eigene") ? "" : "Profil ") + e.Virtuell + ")"; lQuelle.ForeColor = Gruen; }
                else if (e.Quelle == 3) { lQuelle.Text = "✓ Von dir geslict (Werte aus deinem Slicer)"; lQuelle.ForeColor = Gruen; }
                else { lQuelle.Text = kommt ? "Werte vom Ersteller – wird gerade im Hintergrund für deinen Kobra X neu geslict." : "Werte aus der Datei – vom Ersteller geslict, evtl. mit anderem Drucker/Profil." + fehler; lQuelle.ForeColor = Color.DimGray; }
                int stk = (int)nStueck.Value;
                var x = Preis.Rechne(e.Gramm, e.Sekunden, bib.Einst, stk);
                lKosten.Text = string.Format("Filament (+{0:0} % Fehldrucke)\nStrom\nVerschleiß Drucker\nArbeitszeit ({1:0} min)", bib.Einst.Fehldruck, bib.Einst.ArbeitMin);
                lKostenW.Text = Fmt.Eur(x.Filament) + "\n" + Fmt.Eur(x.Strom) + "\n" + Fmt.Eur(x.Verschleiss) + "\n" + Fmt.Eur(x.Arbeit);
                lSelbst.Text = "= Selbstkosten je Stück"; lSelbstW.Text = Fmt.Eur(x.Selbstkosten);
                double aufschlag = x.Selbstkosten * bib.Einst.Aufschlag / 100.0;
                double rest = x.Verkauf - x.Selbstkosten - aufschlag;
                bool mindest = x.Verkauf <= bib.Einst.Mindestpreis + 0.001 && x.Selbstkosten + aufschlag < bib.Einst.Mindestpreis;
                lAuf.Text = string.Format("+ {0:0} % Gewinnaufschlag\n", bib.Einst.Aufschlag) + (mindest ? "+ bis zum Mindestpreis" : "+ aufgerundet auf " + Fmt.Eur(bib.Einst.Runden).Replace(" €", "") + " €");
                lAufW.Text = Fmt.Eur(aufschlag) + "\n" + Fmt.Eur(rest);
                lVerkaufTitel.Text = "Verkauf je Stück (Gewinn " + Fmt.Eur(x.Gewinn) + ")";
                lVerkauf.Text = pre + Fmt.Eur(x.Verkauf);
                lGesamt.Text = stk > 1 ? string.Format("{0} Stück: {1}{2} – Gewinn gesamt {3}", stk, pre, Fmt.Eur(x.Verkauf * stk), Fmt.Eur(x.Gewinn * stk)) : "";
            }
            bool st; string grund;
            int vi = Profil.Vorschlag(e, out st, out grund);
            vorschlagText = Profil.Alle[vi].Name + (st ? " mit Stützen" : "") + " – " + grund;
            cbProfil.SelectedIndex = -1; cbProfil.SelectedIndex = vi;
            chkStuetzen.Checked = st;
            bool druckbar = e.Endung == "STL" || e.Endung == "3MF" || e.Endung == "OBJ";
            bProfil.Enabled = druckbar; bProjekt.Enabled = true; cbProfil.Enabled = druckbar; chkStuetzen.Enabled = druckbar;
        }

        // ------------------------------------------------------------ Aktionen
        void OeffneOriginal()
        {
            var a = Auswahl(); if (a.Count == 0) return;
            try { Slicer.Oeffne(bib.Einst, a.Select(e => bib.Pfad(e))); statusLabel.Text = "Im Slicer geöffnet: " + string.Join(", ", a.Select(e => e.Name)); }
            catch (Exception ex) { Fehler(ex); }
        }

        void MitProfil(List<Eintrag> a)
        {
            if (a == null || a.Count == 0) return;
            var druckbar = a.Where(e => e.Endung == "STL" || e.Endung == "3MF" || e.Endung == "OBJ").ToList();
            if (druckbar.Count == 0) { MessageBox.Show(this, "Mit Profil öffnen geht nur bei STL, 3MF und OBJ.", Text); return; }
            var profil = Profil.Alle[Math.Max(0, cbProfil.SelectedIndex)];
            string titel = druckbar.Count == 1 ? Path.GetFileNameWithoutExtension(druckbar[0].Datei) : (druckbar[0].Projekt ?? "Projekt");
            // eine einzelne 3MF mit Slicer-Daten: Farben/Bemalung behalten, nur Einstellungen tauschen
            if (druckbar.Count == 1 && druckbar[0].Endung == "3MF" && Slicer.HatSlicerDaten(bib.Pfad(druckbar[0])))
            {
                Bauen3mf(druckbar[0], profil, chkStuetzen.Checked);
                return;
            }
            if (druckbar.Any(e => e.Endung == "3MF"))
            {
                var r = MessageBox.Show(this, "Bei 3MF-Dateien werden nur die Modelle übernommen – Farben/Bemalung und Einstellungen des Erstellers gehen dabei verloren.\n\nTrotzdem mit dem Profil „" + profil.Name + "“ öffnen?\n(Nein = Datei unverändert öffnen)", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.No) { Slicer.Oeffne(bib.Einst, druckbar.Select(e => bib.Pfad(e))); return; }
            }
            Bauen(druckbar, profil, chkStuetzen.Checked, titel);
        }

        void ProjektMitProfil(string projekt)
        {
            if (projekt == null) projekt = ProjektVon(projektListe.SelectedItem as string);
            if (projekt == null || projekt.StartsWith("★")) { MessageBox.Show(this, "Bitte links ein Projekt auswählen.", Text); return; }
            List<Eintrag> l; lock (bib.Sperre) l = bib.Eintraege.Where(e => string.Equals(e.Projekt, projekt, StringComparison.OrdinalIgnoreCase) && (e.Endung == "STL" || e.Endung == "OBJ" || e.Endung == "3MF")).ToList();
            if (l.Count == 0) { MessageBox.Show(this, "Das Projekt enthält keine STL/OBJ/3MF-Dateien.", Text); return; }
            // bei STL-Projekten nur STL/OBJ nehmen, wenn es zusätzlich fertige 3MF gibt, fragen
            if (l.Any(e => e.Endung == "3MF") && l.Any(e => e.Endung != "3MF"))
            {
                var r = MessageBox.Show(this, "Das Projekt enthält STL-Teile und 3MF-Dateien.\n\nJa = nur die STL/OBJ-Teile zusammen öffnen\nNein = alles (auch 3MF) zusammenfassen", Text, MessageBoxButtons.YesNoCancel);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes) l = l.Where(e => e.Endung != "3MF").ToList();
            }
            Bauen(l, Profil.Alle[Math.Max(0, cbProfil.SelectedIndex)], chkStuetzen.Checked, projekt);
        }

        void Bauen(List<Eintrag> l, Profil profil, bool stuetzen, string titel)
        {
            Cursor = Cursors.WaitCursor; statusLabel.Text = "Erzeuge Slicer-Projekt …";
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    string hinweis;
                    string datei = Slicer.BaueProjekt(bib, l, profil, stuetzen, titel, out hinweis);
                    bib.MerkeSlicerDatei(datei, l);
                    Slicer.Oeffne(bib.Einst, new[] { datei });
                    BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = "Geöffnet mit Profil „" + profil.Name + "“" + (stuetzen ? " + Stützen" : "") + ". Nach dem Slicen im Slicer speichern (Strg+S) – dann kommen die echten Werte hierher. " + hinweis; });
                }
                catch (Exception ex) { BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = ""; Fehler(ex); }); }
            });
            t.IsBackground = true; t.Start();
        }

        void Bauen3mf(Eintrag e, Profil profil, bool stuetzen)
        {
            Cursor = Cursors.WaitCursor; statusLabel.Text = "Übertrage Profil in die 3MF …";
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    string hinweis;
                    string datei = Slicer.ProfilIn3mf(bib, e, profil, stuetzen, out hinweis);
                    bib.MerkeSlicerDatei(datei, new[] { e });
                    Slicer.Oeffne(bib.Einst, new[] { datei });
                    BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = "Geöffnet mit Farben und Profil „" + profil.Name + "“. Nach dem Slicen speichern (Strg+S) – dann kommen die echten Werte hierher. " + hinweis; });
                }
                catch (Exception ex) { BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = ""; Fehler(ex); }); }
            });
            t.IsBackground = true; t.Start();
        }

        void ImOrdner()
        {
            if (aktuell == null) return;
            Process.Start("explorer.exe", "/select,\"" + bib.Pfad(aktuell) + "\"");
        }

        void Verschieben()
        {
            var a = Auswahl(); if (a.Count == 0) return;
            string ziel = ProjektWaehlen("In welches Projekt verschieben?", a[0].Projekt);
            if (ziel != null) bib.SetzeProjekt(a, ziel);
        }
        void NeuesProjekt()
        {
            var a = Auswahl(); if (a.Count == 0) return;
            string n = Eingabe("Name des neuen Projekts:", Bibliothek.Sauber(Path.GetFileNameWithoutExtension(a[0].Datei)));
            if (!string.IsNullOrWhiteSpace(n)) bib.SetzeProjekt(a, n.Trim());
        }
        void ProjektUmbenennen()
        {
            string alt = ProjektVon(projektListe.SelectedItem as string);
            if (alt == null || alt.StartsWith("★")) return;
            string n = Eingabe("Neuer Name für das Projekt „" + alt + "“:", alt);
            if (!string.IsNullOrWhiteSpace(n) && n != alt) bib.ProjektUmbenennen(alt, n.Trim());
        }

        string ProjektWaehlen(string frage, string vorgabe)
        {
            using (var f = new Form { Text = frage, Width = 460, Height = 170, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font })
            {
                var cb = new ComboBox { Left = 14, Top = 16, Width = 414, DropDownStyle = ComboBoxStyle.DropDown, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
                foreach (string p in bib.Projekte()) cb.Items.Add(p);
                cb.Text = vorgabe ?? "";
                var ok = new Button { Text = "OK", Left = 252, Top = 74, Width = 85, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 343, Top = 74, Width = 85, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { cb, ok, ab }); f.AcceptButton = ok; f.CancelButton = ab;
                return f.ShowDialog(this) == DialogResult.OK && cb.Text.Trim().Length > 0 ? cb.Text.Trim() : null;
            }
        }
        string Eingabe(string frage, string vorgabe)
        {
            using (var f = new Form { Text = "3D-Druck-Manager", Width = 460, Height = 180, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font })
            {
                var l = new Label { Text = frage, Left = 14, Top = 12, Width = 414, Height = 22 };
                var tb = new TextBox { Left = 14, Top = 38, Width = 414, Text = vorgabe ?? "" };
                var ok = new Button { Text = "OK", Left = 252, Top = 84, Width = 85, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 343, Top = 84, Width = 85, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { l, tb, ok, ab }); f.AcceptButton = ok; f.CancelButton = ab;
                return f.ShowDialog(this) == DialogResult.OK ? tb.Text : null;
            }
        }

        void EinstellungenZeigen()
        {
            using (var f = new EinstellungenFenster(bib))
            {
                if (f.ShowDialog(this) == DialogResult.OK)
                {
                    bib.SpeichereEinst();
                    bib.UeberwachungAn();
                    bib.BibliothekBeobachten();
                    try { lager.FotosBeobachten(); } catch (Exception) { }
                    filamentAnsicht.Aktualisieren();
                    bildIndex.Clear(); bildAngefragt.Clear(); vorschauen.Clear(); vorschauen.Add(LeerBild());
                    var t = new System.Threading.Thread(() => { bib.Abgleichen(); bib.Speichern(); BeginInvokeSicher(Aktualisieren); bib.Anstossen(); });
                    t.IsBackground = true; t.Start();
                }
            }
        }

        void NeueDateiMeldung(Eintrag e, string hinweis)
        {
            letzteMeldung = e;
            string preis = e.Quelle > 0 ? ((e.Quelle == 2 ? "≈ " : "") + Fmt.Eur(Preis.Rechne(e.Gramm, e.Sekunden, bib.Einst).Material) + " Kosten · Verkauf " + Fmt.Eur(Preis.Rechne(e.Gramm, e.Sekunden, bib.Einst).Verkauf)) : "";
            tray.ShowBalloonTip(6000, "Neue 3D-Datei übernommen", e.Name + (hinweis.Length > 0 ? " (" + hinweis + ")" : "") + "\nProjekt: " + e.Projekt + (preis.Length > 0 ? "\n" + preis : ""), ToolTipIcon.Info);
            statusLabel.Text = "Übernommen: " + e.Name;
        }

        // ------------------------------------------------------------ Updates
        bool updateLaeuft;
        public void UpdateSuchen(bool meldenWennKeins)
        {
            if (updateLaeuft) return;
            updateLaeuft = true;
            bool test = bib.Einst.Testversionen;
            var t = new System.Threading.Thread(() =>
            {
                Updater.Info info = null; string fehler = null;
                try { info = Updater.Pruefen(test); } catch (Exception ex) { fehler = ex.Message; }
                BeginInvokeSicher(() =>
                {
                    updateLaeuft = false;
                    if (info != null)
                    {
                        bool neu = updateInfo == null || updateInfo.Version != info.Version;
                        updateInfo = info;
                        bUpdate.Text = "⬆ Update " + info.Version + (info.Test ? " (Test)" : "") + " installieren";
                        bUpdate.Visible = true;
                        if (neu) tray.ShowBalloonTip(6000, "Update verfügbar", "3D-Druck-Manager " + info.Version + " ist da. Zum Installieren oben auf „Update installieren“ klicken.", ToolTipIcon.Info);
                        if (meldenWennKeins) UpdateInstallieren();
                    }
                    else if (meldenWennKeins)
                        MessageBox.Show(this, fehler != null ? "Update-Prüfung nicht möglich:\n" + fehler : "Du hast die neueste Version (" + AppVersion.Wert + ").", Text);
                });
            });
            t.IsBackground = true; t.Start();
        }

        void UpdateInstallieren()
        {
            if (updateInfo == null) return;
            string hinweise = (updateInfo.Hinweise ?? "").Trim();
            if (hinweise.Length > 600) hinweise = hinweise.Substring(0, 600) + " …";
            if (MessageBox.Show(this, "Version " + updateInfo.Version + " jetzt installieren?" + (hinweise.Length > 0 ? "\n\n" + hinweise : "") + "\n\nDas Programm startet danach neu.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor; statusLabel.Text = "Lade Update …";
            var info = updateInfo;
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    bib.Speichern();
                    Updater.Installieren(info);
                }
                catch (Exception ex) { BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = ""; Fehler(ex); }); }
            });
            t.IsBackground = true; t.Start();
        }

        void Fehler(Exception ex) { MessageBox.Show(this, ex.Message, "3D-Druck-Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        public void Zeigen()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate(); BringToFront();
        }

        bool hinweisGezeigt;
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!wirklichBeenden && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; Hide();
                if (!hinweisGezeigt) { tray.ShowBalloonTip(4000, "3D-Druck-Manager läuft weiter", "Neue 3D-Dateien in Downloads werden weiter automatisch übernommen. Beenden über das Symbol unten rechts.", ToolTipIcon.Info); hinweisGezeigt = true; }
                return;
            }
            tray.Visible = false;
            bib.UeberwachungAus(); bib.Stoppen();
            try { bib.Speichern(); } catch (Exception) { }
            try { lager.Speichern(); } catch (Exception) { }
            base.OnFormClosing(e);
        }
    }
}
