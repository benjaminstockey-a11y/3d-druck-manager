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
        ToolStripLabel preisStatus; ToolStripButton bMax;
        Lager lager; FilamentAnsicht filamentAnsicht; TeileAnsicht teileAnsicht; Control modellAnsicht;
        ToolStripButton navStart, navModelle, navFilament, navTeile; StartAnsicht startAnsicht; ToolStripLabel seite; WarteschlangeAnsicht warteAnsicht; AssistentAnsicht assAnsicht; HistorieAnsicht histAnsicht; WartungAnsicht wartAnsicht; AngeboteAnsicht angAnsicht; RechnungenAnsicht reAnsicht; AnfragenAnsicht anfAnsicht; Button bWarte, bAngebot; ToolStripLabel sortLabel; Button bGedruckt;

        ToolStrip leiste; ToolStripButton bUpdate; Updater.Info updateInfo; ToolStripTextBox suche; ToolStripComboBox sortierung; ToolStripLabel statusLabel;
        ListBox projektListe; ListView liste; ImageList bilder;
        Panel details; PictureBox grossBild; Label lName, lProjekt, lWerte, lKosten, lKostenW, lVerkauf, lVerkaufTitel, lGrund, lQuelle;
        ComboBox cbProfil; CheckBox chkStuetzen; NumericUpDown nStueck, nPlatte; Label lReicht, lStueck, lProjektPreis, lSelbst, lSelbstW, lAuf, lAufW, lGesamt; bool stueckSetzen; Button bOeffnen, bProfil, bProjekt, bOrdner, bVerschieben;
        NotifyIcon tray;

        List<Eintrag> sichtbar = new List<Eintrag>();
        readonly Dictionary<string, int> bildIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Eintrag aktuell;
        Eintrag letzteMeldung;
        volatile bool geaendert;
        volatile string statusText;
        Timer uiTimer;
        string letzteProjektSignatur = "";
        const string ALLE = "★ Alle Dateien", NEU = "★ Neu (letzte 7 Tage)", FAV = "★ Favoriten";

        public Hauptfenster(Bibliothek b, bool versteckt)
        {
            bib = b; startVersteckt = versteckt;
            Text = Programm.Anzeige;
            Icon = Programm.AppIcon();
            Width = 1400; Height = 880; MinimumSize = new Size(1000, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9.5f);
            BackColor = Hell;
            lager = new Lager(bib);
            lager.Laden();
            lager.UiAufruf = a => { try { if (IsHandleCreated && InvokeRequired) Invoke(a); else a(); } catch (Exception) { a(); } };
            lager.VorhandeneSpuleFragen = SpuleFragen;
            lager.WaageBestaetigen = g =>
            {
                var owner = Form.ActiveForm ?? (Visible ? (IWin32Window)this : null);
                return SpulenDialog.Fragen(owner, "⚖ Waage erkannt", g > 0 ? "Auf dem Foto erkannt: " + Fmt.Gramm(g) + " (mit Spule). Stimmt die Zahl? Sonst bitte korrigieren."
                    : "Auf dem Foto wurde keine Zahl erkannt – bitte das Gewicht von der Waage eintippen.", Filament.StandardLeerspule, 1000, g > 0 ? g : Filament.StandardLeerspule + 500);
            };
            lager.Hinweis += (titel, text) => BeginInvokeSicher(() => { tray.ShowBalloonTip(8000, titel, text, ToolTipIcon.Info); statusLabel.Text = titel; });
            lager.Meldung += m => BeginInvokeSicher(() => { statusLabel.Text = m; if (filamentAnsicht != null) filamentAnsicht.Aktualisieren(); });
            lager.FotoErkannt += (m, f) => BeginInvokeSicher(() =>
            {
                PreisAbruf.Anstossen(lager, false);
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
                if (st != null) { statusText = null; if (st != statusLabel.Text) statusLabel.Text = st; }
                // Meldungen oben rechts nach 15 s ausblenden
                if (statusLabel.Text != gesehenText)
                {
                    string voll = statusLabel.Text ?? "";
                    statusLabel.ToolTipText = voll;
                    string kurz = Kuerzen(voll, statusLabel.Font, statusLabel.Width - 12);
                    if (kurz != voll) statusLabel.Text = kurz;
                    gesehenText = statusLabel.Text; gesehenZeit = DateTime.Now;
                }
                else if (gesehenText.Length > 0 && (DateTime.Now - gesehenZeit).TotalSeconds > 15) { statusLabel.Text = ""; gesehenText = ""; }
                PreisStatusZeigen();
                StartZahlen();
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
            // Shops und Preise der Filamente: 20 s nach dem Start, danach stuendlich pruefen (abgerufen wird je Sorte alle 12 Std.)
            var preisTimer = new Timer { Interval = 20000 };
            preisTimer.Tick += (s, a) =>
            {
                preisTimer.Interval = 3600 * 1000;
                PreisAbruf.Anstossen(lager, false);
                TrocknenPruefen();
                var st = bib.Einst;
                var tb = new System.Threading.Thread(() => Sicherung.WennFaellig(st, bib.SpeichereEinst)) { IsBackground = true };
                tb.Start();
            };
            preisTimer.Start();
            // neue oder geaenderte Sorte (Handy, Foto, "Neue Sorte", Bearbeiten): Shops und Preis gleich holen
            var preisNeu = new Timer { Interval = 2500 };
            preisNeu.Tick += (s, a) => { preisNeu.Stop(); PreisAbruf.Anstossen(lager, false); };
            // Kundenanfragen und Angebots-Antworten alle 2 Minuten abholen, bei neuen eine Meldung
            var anfTimer = new Timer { Interval = 15000 };
            anfTimer.Tick += (s, a) =>
            {
                anfTimer.Interval = 2 * 60 * 1000;
                if (!lager.ServerDa) return;
                new System.Threading.Thread(() =>
                {
                    try
                    {
                        var kunden = AnfragenDienst.KundenAntwortenAbholen(lager);
                        if (kunden.Count > 0)
                            BeginInvokeSicher(() =>
                            {
                                string m = kunden[0];
                                if (angAnsicht != null && angAnsicht.Visible) angAnsicht.Aktualisieren();
                                tray.ShowBalloonTip(15000, kunden.Count == 1 ? "Antwort auf ein Angebot" : kunden.Count + " Antworten auf Angebote", m.Length > 200 ? m.Substring(0, 200) + " …" : m, ToolTipIcon.Info);
                            });
                        var l = AnfragenDienst.Abrufen(lager);
                        var gesehen = new HashSet<string>((bib.Einst.AnfragenGesehen ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                        var neu = l.Where(x => x.Status == "neu" && !gesehen.Contains(x.Nr)).ToList();
                        BeginInvokeSicher(() =>
                        {
                            if (neu.Count > 0)
                            {
                                tray.ShowBalloonTip(10000, neu.Count == 1 ? "Neue Anfrage von " + neu[0].Name : neu.Count + " neue Anfragen",
                                    neu.Count == 1 ? (neu[0].Was ?? "").Replace("\n", " ").Substring(0, Math.Min(120, (neu[0].Was ?? "").Length)) : string.Join(", ", neu.Select(x => x.Name)), ToolTipIcon.Info);
                                bib.Einst.AnfragenGesehen = string.Join(";", l.Select(x => x.Nr));
                                bib.SpeichereEinst();
                            }
                            if (startAnsicht.Visible) StartZahlen();
                        });
                    }
                    catch (Exception) { }
                }) { IsBackground = true }.Start();
            };
            anfTimer.Start();
            // Handy-Bestandsseite aktuell halten (nur wenn sie einmal eingerichtet wurde)
            var handyTimer = new Timer { Interval = 45000 };
            handyTimer.Tick += (s, a) =>
            {
                handyTimer.Stop();
                if (string.IsNullOrEmpty(bib.Einst.BestandToken)) return;
                var th = new System.Threading.Thread(() => { try { HandyBestand.Hochladen(lager, bib.Einst, bib.SpeichereEinst, false); } catch (Exception) { } }) { IsBackground = true };
                th.Start();
            };
            lager.Teile.ListChanged += (s, a) => { handyTimer.Stop(); handyTimer.Start(); };
            lager.Filamente.ListChanged += (s, a) => { handyTimer.Stop(); handyTimer.Start(); };
            lager.HistorieGeaendert += () => BeginInvokeSicher(() => { handyTimer.Stop(); handyTimer.Start(); });
            lager.Filamente.ListChanged += (s, a) =>
            {
                if (a.ListChangedType == System.ComponentModel.ListChangedType.ItemAdded || a.ListChangedType == System.ComponentModel.ListChangedType.ItemChanged)
                { preisNeu.Stop(); preisNeu.Start(); }
            };
        }

        string gesehenText = ""; DateTime gesehenZeit;

        static string Kuerzen(string t, Font f, int breite)
        {
            if (string.IsNullOrEmpty(t) || breite <= 20 || TextRenderer.MeasureText(t, f).Width <= breite) return t;
            int lo = 0, hi = t.Length;
            while (lo < hi) { int m = (lo + hi + 1) / 2; if (TextRenderer.MeasureText(t.Substring(0, m) + " …", f).Width <= breite) lo = m; else hi = m - 1; }
            return t.Substring(0, lo).TrimEnd() + " …";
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
            var burger = new ToolStripDropDownButton("☰") { ShowDropDownArrow = false, Font = Design.Schrift(14f), ForeColor = Design.KopfText, Padding = new Padding(8, 0, 8, 2), Margin = new Padding(0, 0, 8, 0), ToolTipText = "Menü" };
            var logo = new ToolStripLabel("◆") { Font = Design.Fett(14f), ForeColor = Design.Akzent, Margin = new Padding(0, 0, 6, 0) };
            try { var ic = Programm.AppIcon(); if (ic != null) { logo.Text = ""; logo.Image = new Bitmap(ic.ToBitmap(), new Size(24, 24)); logo.ImageScaling = ToolStripItemImageScaling.None; } } catch (Exception) { }
            var titel = new ToolStripLabel(Programm.Anzeige) { Font = Design.Fett(13f), ForeColor = Color.White, Margin = new Padding(0, 0, 22, 0) };
            navStart = Knopf("Start", (s, a) => Ansicht(3));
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
            // Burger-Menue: alles, was nicht staendig gebraucht wird
            var dd = (ToolStripDropDownMenu)burger.DropDown;
            dd.ShowImageMargin = false; dd.BackColor = Design.Kopf; dd.Renderer = new KopfRenderer(); dd.Padding = new Padding(4, 6, 4, 6);
            Action<string, EventHandler> menue = (t, h) => { var mi = new ToolStripMenuItem(t, null, h) { ForeColor = Design.KopfText, Font = Design.Schrift(10f), Padding = new Padding(6, 6, 24, 6) }; burger.DropDownItems.Add(mi); };
            menue("⌂   Start", (s, a) => Ansicht(3));
            menue("▦   Modelle", (s, a) => Ansicht(0));
            menue("◐   Filament", (s, a) => Ansicht(1));
            menue("⚙   Ersatzteile && Zubehör", (s, a) => Ansicht(2));
            menue("📋   Druck-Warteschlange", (s, a) => Ansicht(4));
            menue("✨   Assistent", (s, a) => Ansicht(10));
            menue("📈   Historie && Statistik", (s, a) => Ansicht(5));
            menue("🛠   Wartung", (s, a) => Ansicht(6));
            menue("📥   Anfragen", (s, a) => Ansicht(9));
            menue("📄   Angebote", (s, a) => Ansicht(7));
            menue("🧾   Rechnungen", (s, a) => Ansicht(8));
            burger.DropDownItems.Add(new ToolStripSeparator());
            menue("⟳   Downloads prüfen", (s, a) => DownloadsPruefen());
            menue("📁   Sammlung im Explorer öffnen", (s, a) => SammlungOeffnen());
            menue("📱   Bestand aufs Handy …", (s, a) => HandyBestand.Zeigen(this, lager, bib.Einst, bib.SpeichereEinst));
            menue("🔍   Doppelte Dateien finden …", (s, a) => DoppelteFinden());
            menue("⚙   Einstellungen", (s, a) => EinstellungenZeigen());
            menue("⬆   Nach Updates suchen", (s, a) => UpdateSuchen(true));
            burger.DropDownItems.Add(new ToolStripSeparator());
            menue("✕   Programm beenden", (s, a) => { wirklichBeenden = true; Close(); });

            bUpdate = Knopf("⬆  Update installieren", (s, a) => UpdateInstallieren());
            bUpdate.Tag = "akzent"; bUpdate.ForeColor = Color.White; bUpdate.Font = Design.Fett(9.5f); bUpdate.Visible = false;
            // Fensterknoepfe (die Windows-Titelleiste ist ausgeblendet)
            var bMin = FensterKnopf("—", (s, a) => WindowState = FormWindowState.Minimized, "fenster");
            bMax = FensterKnopf("☐", (s, a) => MaxUmschalten(), "fenster");
            var bZu = FensterKnopf("✕", (s, a) => Close(), "schliessen");
            // Meldungen und Preis-Status jetzt oben rechts statt in einer Leiste unten
            statusLabel = new ToolStripLabel("") { ForeColor = Design.KopfLeise, Font = Design.Schrift(8.75f), AutoSize = false, Width = 330, TextAlign = ContentAlignment.MiddleRight, Margin = new Padding(0, 0, 10, 0) };
            preisStatus = new ToolStripLabel("") { ForeColor = Design.KopfLeise, Font = Design.Schrift(8.75f), Margin = new Padding(0, 0, 14, 0) };
            foreach (ToolStripItem k in new ToolStripItem[] { bZu, bMax, bMin, bUpdate, preisStatus, statusLabel }) k.Alignment = ToolStripItemAlignment.Right;
            sortLabel = new ToolStripLabel("Sortieren") { ForeColor = Design.KopfLeise, Margin = new Padding(4, 0, 6, 0) };
            logo.Click += (s, a) => Ansicht(3); titel.Click += (s, a) => Ansicht(3);
            seite = new ToolStripLabel("") { ForeColor = Design.KopfLeise, Font = Design.Schrift(11f), Margin = new Padding(0, 0, 22, 0) };
            titel.Margin = new Padding(0, 0, 10, 0);
            titel.ToolTipText = logo.ToolTipText = "Zur Startseite";
            leiste.Items.AddRange(new ToolStripItem[] { burger, logo, titel, seite, suche, sortLabel, sortierung,
                bZu, bMax, bMin, bUpdate, preisStatus, statusLabel });
            leiste.Padding = new Padding(10, 6, 0, 6);
            leiste.CanOverflow = false;   // sonst weisses Kaestchen rechts, wenn der Platz knapp ist
            FensterZiehen(leiste);

            // links: Projekte
            projektListe = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = Design.Schrift(9.75f), DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 34, BackColor = Design.Zart };
            projektListe.DrawItem += ProjektZeichnen;
            projektListe.SelectedIndexChanged += (s, a) => FuelleListe();
            var pm = new ContextMenuStrip();
            pm.Items.Add("Projekt umbenennen …", null, (s, a) => ProjektUmbenennen());
            pm.Items.Add("Ganzes Projekt mit Profil im Slicer öffnen", null, (s, a) => ProjektMitProfil(null));
            projektListe.ContextMenuStrip = pm;
            var linksTitel = new Label { Text = "Projekte", Dock = DockStyle.Top, Height = 40, Font = Design.Fett(11f), ForeColor = Design.Text, Padding = new Padding(8, 10, 0, 0), BackColor = Design.Zart };
            var linksKarte = new RundPanel { Karte = Design.Zart, Dock = DockStyle.Fill, Padding = new Padding(6, 6, 6, 10) };
            linksKarte.Controls.Add(projektListe); linksKarte.Controls.Add(linksTitel);
            var links = new Panel { Dock = DockStyle.Fill, BackColor = Design.Grund, Padding = new Padding(12, 12, 0, 12) };
            links.Controls.Add(linksKarte);

            // Mitte: Dateien mit Vorschaubildern
            // die ImageList gibt nur die Kachelgroesse vor; die Vorschaubilder liegen in "vorschauen" und werden selbst gezeichnet
            bilder = new ImageList { ImageSize = new Size(156, 186), ColorDepth = ColorDepth.Depth32Bit };
            bilder.Images.Add(new Bitmap(156, 186));
            vorschauen.Add(LeerBild());
            liste = new KartenListe { Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = bilder, VirtualMode = true, BorderStyle = BorderStyle.None, BackColor = Design.Grund, MultiSelect = true, HideSelection = false, OwnerDraw = true };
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
            lm.Items.Add("＋ Zur Druck-Warteschlange", null, (s, a) => ZurWarteschlange());
            lm.Items.Add("📄 Angebot für Auswahl …", null, (s, a) => AngebotErstellen());
            lm.Items.Add("★ Favorit an/aus", null, (s, a) => FavoritUmschalten());
            lm.Items.Add("🏷 Schlagworte …", null, (s, a) => SchlagworteBearbeiten());
            lm.Items.Add(new ToolStripSeparator());
            lm.Items.Add("Neu auswerten (Bild, Gewicht, Zeit)", null, (s, a) => { foreach (var e in Auswahl()) { bildIndexEntfernen(e); bib.NeuAuswerten(e); } });
            lm.Items.Add("Im Ordner zeigen", null, (s, a) => ImOrdner());
            liste.ContextMenuStrip = lm;

            // rechts: Details
            details = new Panel { Dock = DockStyle.Fill, BackColor = Design.Zart, Padding = new Padding(6), AutoScroll = true };
            BaueDetails();
            var detailsKarte = new RundPanel { Karte = Design.Zart, Dock = DockStyle.Fill, Padding = new Padding(4, 8, 4, 8) };
            detailsKarte.Controls.Add(details);
            var rechts = new Panel { Dock = DockStyle.Fill, BackColor = Design.Grund, Padding = new Padding(0, 12, 12, 12) };
            rechts.Controls.Add(detailsKarte);

            var splitRechts = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2, SplitterWidth = 6, BackColor = Design.Grund };
            var listeRahmen = new Panel { Dock = DockStyle.Fill, BackColor = Design.Grund, Padding = new Padding(6, 12, 0, 0) };
            listeRahmen.Controls.Add(liste);
            splitRechts.Panel1.Controls.Add(listeRahmen);
            splitRechts.Panel2.Controls.Add(rechts);
            var splitLinks = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 6, BackColor = Design.Grund };
            splitLinks.Panel1.Controls.Add(links);
            splitLinks.Panel2.Controls.Add(splitRechts);
            // Inhalt: Modelle, Filament, Ersatzteile – je nach Reiter
            modellAnsicht = splitLinks;
            filamentAnsicht = new FilamentAnsicht(lager) { Visible = false };
            filamentAnsicht.FotoOrdner = () => string.IsNullOrWhiteSpace(bib.Einst.FotoOrdner) ? Lager.StandardFotoOrdner : bib.Einst.FotoOrdner;
            teileAnsicht = new TeileAnsicht(lager) { Visible = false };
            startAnsicht = new StartAnsicht { Dock = DockStyle.Fill, Visible = false };
            startAnsicht.Modelle.Click += (s, a) => Ansicht(0);
            startAnsicht.Filament.Click += (s, a) => Ansicht(1);
            startAnsicht.Teile.Click += (s, a) => Ansicht(2);
            startAnsicht.Downloads.Click += (s, a) => DownloadsPruefen();
            startAnsicht.Sammlung.Click += (s, a) => SammlungOeffnen();
            startAnsicht.Einstellungen.Click += (s, a) => EinstellungenZeigen();
            startAnsicht.Warteschlange.Click += (s, a) => Ansicht(4);
            startAnsicht.Historie.Click += (s, a) => Ansicht(5);
            startAnsicht.Wartung.Click += (s, a) => Ansicht(6);
            warteAnsicht = new WarteschlangeAnsicht(lager, bib) { Visible = false };
            warteAnsicht.ImSlicerOeffnen = l => { try { Slicer.Oeffne(bib.Einst, l.Select(x => bib.Pfad(x))); statusLabel.Text = l.Count + " Datei(en) im Slicer geöffnet"; } catch (Exception ex) { Fehler(ex); } };
            warteAnsicht.Zeigen = e => Zeige(e);
            warteAnsicht.Gedruckt = (e, n) => GedrucktDialog(e, n);
            assAnsicht = new AssistentAnsicht(lager, bib) { Visible = false };
            int faelligVorher = WartungAnsicht.Faellig(lager).Count;
            assAnsicht.Gebucht = (p, sorte, gut) =>
            {
                statusLabel.Text = (gut ? "Gedruckt: " : "Fehldruck gebucht: ") + p.Titel + (sorte != null ? " – " + sorte.Name + ": noch " + sorte.Bestand : "");
                if (sorte != null && sorte.Nachbestellen > 0) tray.ShowBalloonTip(6000, "Filament nachbestellen", sorte.Name + ": nur noch " + sorte.Voll + " volle Rolle(n), Mindestbestand " + sorte.Mindest + ".", ToolTipIcon.Warning);
                var faellig = WartungAnsicht.Faellig(lager);
                if (faellig.Count > faelligVorher) tray.ShowBalloonTip(8000, "🛠 Wartung fällig: " + p.Drucker.Name, string.Join("\n", faellig.Where(w => w.Drucker == p.Drucker.Name).Select(w => w.Aufgabe)), ToolTipIcon.Info);
                faelligVorher = faellig.Count;
            };
            startAnsicht.Assistent.Click += (s, a) => Ansicht(10);
            histAnsicht = new HistorieAnsicht(lager) { Visible = false };
            wartAnsicht = new WartungAnsicht(lager) { Visible = false };
            angAnsicht = new AngeboteAnsicht(lager, bib) { Visible = false };
            reAnsicht = new RechnungenAnsicht(lager, bib) { Visible = false };
            anfAnsicht = new AnfragenAnsicht(lager, bib) { Visible = false };
            startAnsicht.Anfragen.Click += (s, a) => Ansicht(9);
            AngebotSenden.LagerRef = lager;
            startAnsicht.Rechnungen.Click += (s, a) => Ansicht(8);
            startAnsicht.Angebote.Click += (s, a) => Ansicht(7);
            var inhalt = new Panel { Dock = DockStyle.Fill };
            inhalt.Controls.Add(startAnsicht);
            inhalt.Controls.Add(warteAnsicht); inhalt.Controls.Add(assAnsicht); inhalt.Controls.Add(histAnsicht); inhalt.Controls.Add(wartAnsicht); inhalt.Controls.Add(angAnsicht); inhalt.Controls.Add(reAnsicht); inhalt.Controls.Add(anfAnsicht);
            inhalt.Controls.Add(splitLinks); inhalt.Controls.Add(filamentAnsicht); inhalt.Controls.Add(teileAnsicht);
            Controls.Add(inhalt);
            Controls.Add(leiste);
            Ansicht(3);
            Load += (s, a) =>
            {
                splitLinks.SplitterDistance = 280;
                splitRechts.SplitterDistance = Math.Max(300, splitRechts.Width - 410);
                Aktualisieren();
            };

            // Tray
            tray = new NotifyIcon { Icon = Programm.AppIcon(), Text = Programm.Anzeige, Visible = true };
            var tm = new ContextMenuStrip();
            tm.Items.Add("Öffnen", null, (s, a) => Zeigen());
            tm.Items.Add("Downloads jetzt prüfen", null, (s, a) => bib.DownloadsJetztPruefen());
            tm.Items.Add(new ToolStripSeparator());
            tm.Items.Add("Beenden", null, (s, a) => { wirklichBeenden = true; Close(); });
            tray.ContextMenuStrip = tm;
            tray.DoubleClick += (s, a) => Zeigen();
            tray.BalloonTipClicked += (s, a) => { Zeigen(); if (letzteMeldung != null) Zeige(letzteMeldung); };
        }

        ToolStripButton FensterKnopf(string text, EventHandler h, string art)
        {
            var k = new ToolStripButton(text) { ForeColor = Design.KopfText, Tag = art, AutoSize = false, Width = 46, Height = 36, Margin = new Padding(0), Font = Design.Schrift(10.5f) };
            k.Click += h; return k;
        }

        void MaxUmschalten()
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        // ------------------------------------------------------------ eigene Titelleiste
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ReleaseCapture();
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetrics(int i);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct RECT { public int left, top, right, bottom; }

        DateTime letzterKlick; Point letzterPunkt;
        void FensterZiehen(ToolStrip t)
        {
            t.MouseMove += (s, e) =>
            {
                bool oben = WindowState == FormWindowState.Normal && e.Y < 5 && t.GetItemAt(e.Location) == null;
                t.Cursor = oben ? Cursors.SizeNS : Cursors.Default;
            };
            t.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || t.GetItemAt(e.Location) != null) return;
                if (WindowState == FormWindowState.Normal && e.Y < 5)
                { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)12, IntPtr.Zero); return; }   // oben: Groesse aendern
                var jetzt = DateTime.Now;
                if ((jetzt - letzterKlick).TotalMilliseconds < SystemInformation.DoubleClickTime &&
                    Math.Abs(e.X - letzterPunkt.X) < 6 && Math.Abs(e.Y - letzterPunkt.Y) < 6)
                { letzterKlick = DateTime.MinValue; MaxUmschalten(); return; }
                letzterKlick = jetzt; letzterPunkt = e.Location;
                ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);   // wie Titelleiste: verschieben, an den Rand ziehen
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);   // Rahmen neu berechnen
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (bMax != null) bMax.Text = WindowState == FormWindowState.Maximized ? "❐" : "☐";
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0083 && m.WParam != IntPtr.Zero)   // WM_NCCALCSIZE: Titelleiste weg, Rand zum Ziehen bleibt
            {
                var r = (RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(RECT));
                int obenAlt = r.top;
                base.WndProc(ref m);
                r = (RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(m.LParam, typeof(RECT));
                r.top = obenAlt + (WindowState == FormWindowState.Maximized ? GetSystemMetrics(33) + GetSystemMetrics(92) : 0);
                System.Runtime.InteropServices.Marshal.StructureToPtr(r, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == 0x0086) { m.LParam = (IntPtr)(-1); }   // WM_NCACTIVATE: Windows-Titel nicht neu malen
            base.WndProc(ref m);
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
            grossBild = new PictureBox { Left = 14, Top = 6, Width = 340, Height = 190, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Design.Zart };
            details.Controls.Add(grossBild);
            lName = Lab(202, 11.5f, FontStyle.Bold, Color.Black, 42);
            lProjekt = Lab(244, 9f, FontStyle.Regular, Color.DimGray, 20);
            lWerte = Lab(266, 9.5f, FontStyle.Regular, Color.Black, 56); lWerte.Width = 214;
            var lPlatte = Lab(266, 8.5f, FontStyle.Regular, Color.DimGray, 18); lPlatte.Left = 230; lPlatte.Width = 124; lPlatte.Text = "Teile auf der Platte"; lPlatte.TextAlign = ContentAlignment.TopRight;
            nPlatte = new NumericUpDown { Left = 294, Top = 286, Width = 60, Minimum = 1, Maximum = 500, Value = 1, TextAlign = HorizontalAlignment.Right };
            new ToolTip().SetToolTip(nPlatte, "Wie viele gleiche Teile liegen beim Druck dieser Datei auf der Platte?\nGewicht, Druckzeit und Arbeit werden darauf verteilt – Preise gelten dann je Stück.");
            nPlatte.ValueChanged += (s, a) =>
            {
                if (stueckSetzen || aktuell == null || aktuell.Platte == (int)nPlatte.Value) return;
                aktuell.ProPlatte = (int)nPlatte.Value;
                bib.Speichern(); liste.Invalidate();
                ZeigeDetails(aktuell, true);
            };
            nPlatte.TextChanged += (s, a) => { int v; if (int.TryParse(nPlatte.Text, out v) && v >= 1 && v <= 500 && v != nPlatte.Value) nPlatte.Value = v; };
            details.Controls.Add(nPlatte);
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
            lStueck = Lab(490, 8.5f, FontStyle.Regular, Color.DimGray, 18); lStueck.Left = 270; lStueck.Width = 84; lStueck.Text = "Stück"; lStueck.TextAlign = ContentAlignment.TopRight;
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
            bWarte = Btn("＋  Zur Druck-Warteschlange", 966, (s, a) => ZurWarteschlange(), false);
            bAngebot = Btn("📄  Angebot als PDF …", 1004, (s, a) => AngebotErstellen(), false);
            lReicht = Lab(1048, 9f, FontStyle.Regular, Color.Black, 64);
            ZeigeDetails(null);
        }
        string vorschlagText = "";

        // Etikett einer Sorte erkannt, die es schon gibt: volle Rolle oder angebrochen (gewogen)?
        double SpuleFragen(Filament f, bool neu)
        {
            string info = neu ? "Neue Sorte erkannt. Ist die Spule voll oder schon angebrochen?"
                : "Diese Sorte gibt es schon: " + f.Voll + " volle Rolle(n)" + (f.Angebrochen > 0 ? " + " + Fmt.Gramm(f.Angebrochen) + " Rest" : "") + ". Die neue Spule wird ergänzt – voll oder angebrochen?";
            var owner = Form.ActiveForm ?? (Visible ? (IWin32Window)this : null);
            return SpulenDialog.Fragen(owner, f.Name, info, f.Leerspule, f.Rollengewicht);
        }

        // einmal am Tag melden, welche offenen Rollen getrocknet werden sollten
        DateTime trocknenGemeldet;
        void TrocknenPruefen()
        {
            if (trocknenGemeldet.Date == DateTime.Today) return;
            var l = lager.Filamente.Where(f => f.TrocknenFaellig).ToList();
            if (l.Count == 0) return;
            trocknenGemeldet = DateTime.Today;
            tray.ShowBalloonTip(8000, "💧 Filament trocknen", string.Join("\n", l.Select(f => f.Name + " – seit " + (int)(DateTime.Now - f.Geoeffnet).TotalDays + " Tagen offen")), ToolTipIcon.Info);
            if (filamentAnsicht != null) filamentAnsicht.Aktualisieren();
        }

        void DownloadsPruefen()
        {
            int n = bib.DownloadsJetztPruefen();
            statusLabel.Text = n == 0 ? "Keine neuen 3D-Dateien in Downloads" : n + " Datei(en) werden übernommen …";
        }

        void SammlungOeffnen() { try { Process.Start("explorer.exe", "\"" + bib.Einst.Bibliothek + "\""); } catch (Exception ex) { Fehler(ex); } }

        // Zahlen auf den Kacheln der Startseite
        void StartZahlen()
        {
            if (startAnsicht == null || !startAnsicht.Visible) return;
            int dateien, neu;
            lock (bib.Sperre) { dateien = bib.Eintraege.Count; neu = bib.Eintraege.Count(e => (DateTime.Now - e.Hinzu).TotalDays <= 7); }
            startAnsicht.Modelle.Info(dateien + " Dateien" + (neu > 0 ? " · " + neu + " neu" : ""), "");
            double g = 0; int fNach = 0;
            foreach (var f in lager.Filamente) { g += f.Voll * f.Rollengewicht + f.Angebrochen; if (f.Nachbestellen > 0) fNach++; }
            startAnsicht.Filament.Info(lager.Filamente.Count + (lager.Filamente.Count == 1 ? " Sorte" : " Sorten") + " · " + Fmt.Gramm(g), fNach > 0 ? "⚠ " + fNach + " nachbestellen" : "");
            int tNach = 0; foreach (var t in lager.Teile) if (t.Nachbestellen > 0) tNach++;
            startAnsicht.Teile.Info(lager.Teile.Count + (lager.Teile.Count == 1 ? " Teil" : " Teile"), tNach > 0 ? "⚠ " + tNach + " nachbestellen" : "");
            startAnsicht.Warteschlange.Info(lager.Warteschlange.Count > 0 ? lager.Warteschlange.Count + " vorgemerkt" : "", "");
            var heute = DateTime.Now;
            int imMonat = lager.Drucke.Count(d => d.Zeit.Year == heute.Year && d.Zeit.Month == heute.Month);
            startAnsicht.Historie.Info(imMonat > 0 ? imMonat + " Drucke im Monat" : "", "");
            int faellig = WartungAnsicht.Faellig(lager).Count;
            startAnsicht.Wartung.Info("", faellig > 0 ? "⚠ " + faellig + " fällig" : "");
            int offeneAng = AngebotSpeicher.Alle().Count(x => x.Status != "angenommen" && x.Status != "abgelehnt");
            startAnsicht.Angebote.Info(offeneAng > 0 ? offeneAng + " offen" : "", "");
            var reOffen = AngebotSpeicher.Alle("Rechnung").Where(x => x.Status == "offen").ToList();
            int reUeber = reOffen.Count(x => x.Ueberfaellig);
            int anfNeu = AnfragenDienst.Letzte.Count(x => x.Status == "neu");
            startAnsicht.Anfragen.Info(AnfragenDienst.Letzte.Count > 0 ? AnfragenDienst.Letzte.Count + " gesamt" : "", anfNeu > 0 ? "● " + anfNeu + " neu" : "");
            startAnsicht.Rechnungen.Info(reOffen.Count > 0 ? reOffen.Count + " offen" : "", reUeber > 0 ? "⚠ " + reUeber + " überfällig" : "");
        }

        void Ansicht(int n)
        {
            modellAnsicht.Visible = n == 0; filamentAnsicht.Visible = n == 1; teileAnsicht.Visible = n == 2; startAnsicht.Visible = n == 3;
            warteAnsicht.Visible = n == 4; histAnsicht.Visible = n == 5; wartAnsicht.Visible = n == 6; angAnsicht.Visible = n == 7; reAnsicht.Visible = n == 8; anfAnsicht.Visible = n == 9; assAnsicht.Visible = n == 10;
            if (n == 10) assAnsicht.Aktualisieren();
            if (n == 9) anfAnsicht.Aktualisieren();
            if (n == 8) reAnsicht.Aktualisieren();
            if (n == 7) angAnsicht.Aktualisieren();
            if (n == 3) StartZahlen();
            if (n == 4) warteAnsicht.Aktualisieren();
            if (n == 5) histAnsicht.Aktualisieren();
            if (n == 6) wartAnsicht.Aktualisieren();
            if (seite != null) seite.Text = n == 0 ? "›  Modelle" : n == 1 ? "›  Filament" : n == 2 ? "›  Ersatzteile && Zubehör" : n == 4 ? "›  Druck-Warteschlange" : n == 5 ? "›  Historie && Statistik" : n == 6 ? "›  Wartung" : n == 7 ? "›  Angebote" : n == 8 ? "›  Rechnungen" : n == 9 ? "›  Anfragen" : n == 10 ? "›  Assistent" : "";
            navStart.Tag = n == 3 ? "aktiv" : null; navStart.ForeColor = n == 3 ? Color.White : Design.KopfLeise;
            var navs = new[] { navModelle, navFilament, navTeile };
            for (int i = 0; i < navs.Length; i++) { navs[i].Tag = i == n ? "aktiv" : null; navs[i].ForeColor = i == n ? Color.White : Design.KopfLeise; }
            suche.Visible = sortLabel.Visible = sortierung.Visible = n == 0;
            if (n == 1) filamentAnsicht.Aktualisieren();
            if (n == 2) teileAnsicht.Aktualisieren();
            leiste.Invalidate();
        }

        // "Reicht das noch?" – Filamentbedarf gegen den Bestand
        void ReichtZeigen(double bedarf)
        {
            if (bedarf <= 0 || lager.Filamente.Count == 0) { lReicht.Text = ""; return; }
            var letzte = lager.Filamente.FirstOrDefault(f => f.Name == lager.LetzteSorte);
            int reicht = lager.Filamente.Count(f => f.Voll * f.Rollengewicht + f.Angebrochen >= bedarf);
            string t = "FILAMENT: braucht " + Fmt.Gramm(bedarf);
            Color c = Design.Gruen;
            if (letzte != null)
            {
                double da = letzte.Voll * letzte.Rollengewicht + letzte.Angebrochen;
                if (letzte.Angebrochen >= bedarf) t += "\n✓ " + letzte.Name + ": Rest der offenen Rolle reicht (" + Fmt.Gramm(letzte.Angebrochen) + ")";
                else if (da >= bedarf) t += "\n✓ " + letzte.Name + ": reicht – " + (letzte.Angebrochen > 0 ? "Rest " + Fmt.Gramm(letzte.Angebrochen) + " zu wenig, neue Rolle nötig" : "neue Rolle anbrechen");
                else { t += "\n✗ " + letzte.Name + ": nur " + Fmt.Gramm(da) + " da"; c = Orange; }
            }
            t += "\nReicht bei " + reicht + " von " + lager.Filamente.Count + " Sorten";
            lReicht.Text = t; lReicht.ForeColor = reicht == 0 ? Orange : c;
        }

        // Druck fertig: Filamentverbrauch (Gewicht x Stueck) von einer Sorte abziehen
        void Gedruckt() { if (aktuell != null) GedrucktDialog(aktuell, Preis.Drucke(aktuell, (int)nStueck.Value)); }

        void AngebotErstellen()
        {
            var l = Auswahl().ToList();
            if (l.Count == 0 && aktuell != null) l.Add(aktuell);
            if (l.Count == 0) return;
            Angebot.Dialog(this, bib, lager, l.Select(x => new KeyValuePair<Eintrag, int>(x, l.Count == 1 ? (int)nStueck.Value : 1)).ToList());
        }

        void FavoritUmschalten()
        {
            var l = Auswahl().ToList(); if (l.Count == 0) return;
            bool an = !l.All(x => x.Favorit);
            foreach (var x in l) x.Favorit = an;
            bib.Speichern(); letzteProjektSignatur = ""; Aktualisieren(); liste.Invalidate();
            if (aktuell != null) ZeigeDetails(aktuell, true);
        }

        void SchlagworteBearbeiten()
        {
            var l = Auswahl().ToList(); if (l.Count == 0) return;
            string vorher = l.Count == 1 ? (l[0].Schlagworte ?? "") : "";
            using (var d = new Form { Text = "Schlagworte", Width = 460, Height = 190, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Design.Schrift(10f), BackColor = Design.Flaeche })
            {
                var lb = new Label { Left = 16, Top = 14, Width = 420, Height = 36, ForeColor = Design.Leise, Text = (l.Count == 1 ? l[0].Name : l.Count + " Dateien") + " – z. B. „geschenk weihnachten deko“. Die Suche findet sie dann." };
                var tb = new TextBox { Left = 16, Top = 56, Width = 420, Text = vorher };
                var ok = new Button { Text = "Speichern", Left = 226, Top = 98, Width = 100, Height = 30, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 336, Top = 98, Width = 100, Height = 30, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                d.Controls.AddRange(new Control[] { lb, tb, ok, ab }); d.AcceptButton = ok; d.CancelButton = ab;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                string neu = string.Join(" ", tb.Text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().ToLowerInvariant()).Distinct());
                foreach (var x in l)
                    x.Schlagworte = l.Count == 1 ? neu : string.Join(" ", ((x.Schlagworte ?? "") + " " + neu).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Distinct());
                bib.Speichern();
                if (aktuell != null) ZeigeDetails(aktuell, true);
            }
        }

        // gleiche Dateien finden: exakt gleicher Inhalt ODER gleiches Modell (3MF mit gleicher Geometrie, die der Slicer
        // nur mit anderen Zusatzdaten gespeichert hat, z. B. "Modell (2).3mf"; STL mit anderer Kopfzeile)
        void DoppelteFinden()
        {
            List<Eintrag> alle; lock (bib.Sperre) alle = bib.Eintraege.ToList();
            Cursor = Cursors.WaitCursor; statusLabel.Text = "Suche doppelte Dateien …";
            var gruppen = new List<List<Eintrag>>();
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var kandidaten = new HashSet<Eintrag>();
                    foreach (var g in alle.GroupBy(e => { try { return new FileInfo(bib.Pfad(e)).Length; } catch (Exception) { return -1L; } }).Where(g => g.Key > 0 && g.Count() > 1))
                        foreach (var e in g) kandidaten.Add(e);
                    foreach (var g in alle.GroupBy(e => NameStamm(e.Datei)).Where(g => g.Count() > 1))
                        foreach (var e in g) kandidaten.Add(e);
                    var nachSchluessel = new Dictionary<string, List<Eintrag>>();
                    foreach (var e in kandidaten)
                    {
                        string k = ModellSchluessel(bib.Pfad(e)); if (k == null) continue;
                        List<Eintrag> l; if (!nachSchluessel.TryGetValue(k, out l)) nachSchluessel[k] = l = new List<Eintrag>();
                        l.Add(e);
                    }
                    foreach (var l in nachSchluessel.Values.Where(x => x.Count > 1))
                        gruppen.Add(l.OrderBy(x => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(x.Datei), @"\(\d+\)|kopie|copy|\+", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? 1 : 0)
                            .ThenBy(x => Path.GetFileName(x.Datei).Length).ThenByDescending(x => x.Hinzu).ToList());
                }
                catch (Exception) { }
                BeginInvokeSicher(() => { Cursor = Cursors.Default; statusLabel.Text = ""; DoppelteZeigen(gruppen); });
            }) { IsBackground = true };
            t.Start();
        }

        static string NameStamm(string datei)
        {
            string n = Path.GetFileNameWithoutExtension(datei ?? "").Replace('+', ' ').Replace('_', ' ');
            n = System.Text.RegularExpressions.Regex.Replace(n, @"\s*\(\d+\)\s*$", "");
            return (string.Join(" ", n.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) + Path.GetExtension(datei ?? "")).ToLowerInvariant();
        }

        // Inhalt, auf den es ankommt: bei 3MF nur die Modell-Geometrie, bei Binaer-STL ohne die 80-Byte-Kopfzeile
        static string ModellSchluessel(string pfad)
        {
            try
            {
                string e = Path.GetExtension(pfad).ToLowerInvariant();
                using (var md5 = System.Security.Cryptography.MD5.Create())
                {
                    if (e == ".3mf")
                    {
                        using (var fs = File.OpenRead(pfad))
                        using (var z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read))
                        {
                            var teile = z.Entries.Where(x => x.FullName.StartsWith("3D/", StringComparison.OrdinalIgnoreCase) && x.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.FullName).ToList();
                            if (teile.Count == 0) return null;
                            var sb = new System.Text.StringBuilder("3mf:");
                            foreach (var x in teile) using (var st = x.Open()) sb.Append(x.FullName).Append('=').Append(BitConverter.ToString(md5.ComputeHash(st))).Append(';');
                            return sb.ToString();
                        }
                    }
                    byte[] d = File.ReadAllBytes(pfad);
                    if (e == ".stl" && d.Length > 84 && !(d[0] == 's' && d[1] == 'o' && d[2] == 'l' && d[3] == 'i' && d[4] == 'd'))
                        return "stl:" + BitConverter.ToString(md5.ComputeHash(d, 80, d.Length - 80));
                    return e + ":" + BitConverter.ToString(md5.ComputeHash(d));
                }
            }
            catch (Exception) { return null; }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct SHFILEOPSTRUCT { public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags; public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle; }
        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

        // in den Papierkorb (wiederherstellbar)
        static bool InPapierkorb(string pfad)
        {
            var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = pfad + "\0\0", fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400 };
            return SHFileOperation(ref op) == 0 && !File.Exists(pfad);
        }

        void DoppelteZeigen(List<List<Eintrag>> gruppen)
        {
            if (gruppen.Count == 0) { MessageBox.Show(this, "Keine doppelten Dateien gefunden ✓", "Doppelte Dateien"); return; }
            int ueberzahl = gruppen.Sum(g => g.Count - 1);
            long platz = gruppen.Sum(g => { try { return new FileInfo(bib.Pfad(g[0])).Length * (g.Count - 1); } catch (Exception) { return 0L; } });
            using (var d = new Form { Text = "Doppelte Dateien", Width = 760, Height = 520, StartPosition = FormStartPosition.CenterParent, Font = Design.Schrift(9.75f), BackColor = Design.Flaeche, MinimizeBox = false })
            {
                var kopf = new Label { Dock = DockStyle.Top, Height = 54, Padding = new Padding(14, 10, 14, 0), UseMnemonic = false,
                    Text = gruppen.Count + " Datei(en) liegen mehrfach vor (" + ueberzahl + " Kopien, " + (platz / 1048576.0).ToString("0.0") + " MB).\nAngehakte Kopien kommen in den Papierkorb (wiederherstellbar). Die Datei mit dem saubersten Namen bleibt." };
                var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, BorderStyle = BorderStyle.None };
                lv.Columns.Add("Datei", 430); lv.Columns.Add("Projekt", 200); lv.Columns.Add("Hinzugefügt", 100);
                foreach (var g in gruppen)
                    for (int i = 0; i < g.Count; i++)
                    {
                        var it = new ListViewItem(new[] { (i == 0 ? "✓ behalten: " : "   Kopie: ") + g[i].Datei, g[i].Projekt ?? "", g[i].Hinzu.ToString("dd.MM.yyyy") }) { Checked = i > 0, Tag = i > 0 ? g[i] : null };
                        if (i == 0) it.ForeColor = Design.Gruen;
                        lv.Items.Add(it);
                    }
                lv.ItemCheck += (s, a) => { if (lv.Items[a.Index].Tag == null) a.NewValue = CheckState.Unchecked; };
                var unten = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 52, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10) };
                var ok = new Button { Text = "Angehakte in den Papierkorb", AutoSize = true, Height = 32, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                unten.Controls.Add(ab); unten.Controls.Add(ok);
                d.Controls.Add(lv); d.Controls.Add(unten); d.Controls.Add(kopf);
                d.CancelButton = ab;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                // die behaltene Datei bekommt die besten Werte der Gruppe (selbst geslict > automatisch > geschaetzt)
                foreach (var g in gruppen)
                {
                    var bester = g.Where(x => x.Quelle == 3).OrderByDescending(x => x.Sekunden).FirstOrDefault();
                    if (bester != null && g[0].Quelle != 3)
                    { g[0].Gramm = bester.Gramm; g[0].Sekunden = bester.Sekunden; g[0].Quelle = 3; }
                }
                int n = 0;
                foreach (ListViewItem it in lv.Items)
                {
                    var e = it.Tag as Eintrag; if (e == null || !it.Checked) continue;
                    try
                    {
                        string q = bib.Pfad(e);
                        if (InPapierkorb(q)) { n++; if (File.Exists(q + ".png")) InPapierkorb(q + ".png"); }
                    }
                    catch (Exception) { }
                }
                var t = new System.Threading.Thread(() => { bib.Abgleichen(); bib.Speichern(); BeginInvokeSicher(() => { letzteProjektSignatur = ""; Aktualisieren(); statusLabel.Text = n + " doppelte Datei(en) in den Papierkorb gelegt"; }); }) { IsBackground = true };
                t.Start();
            }
        }

        void ZurWarteschlange()
        {
            var l = Auswahl().ToList();
            if (l.Count == 0 && aktuell != null) l.Add(aktuell);
            if (l.Count == 0) return;
            warteAnsicht.Hinzufuegen(l, l.Count == 1 ? Preis.Drucke(l[0], (int)nStueck.Value) : 1);
            statusLabel.Text = (l.Count == 1 ? l[0].Name : l.Count + " Dateien") + " zur Druck-Warteschlange hinzugefügt (" + lager.Warteschlange.Count + " vorgemerkt)";
        }

        // Druck fertig: Filament abziehen, in die Historie eintragen, Wartung pruefen
        bool GedrucktDialog(Eintrag e, int stk)
        {
            if (e == null) return false;
            if (stk < 1) stk = 1;
            double vorschlag = Math.Round(e.Gramm * stk);
            using (var f = new Form { Text = "Gedruckt: " + e.Name, Width = 500, Height = 270, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font, BackColor = Design.Flaeche })
            {
                var l1 = new Label { Text = "Welches Filament wurde verwendet?", Left = 16, Top = 16, Width = 450 };
                var cb = new ComboBox { Left = 16, Top = 40, Width = 452, DropDownStyle = ComboBoxStyle.DropDownList };
                cb.Items.Add("– kein Filament abziehen –");
                foreach (var x in lager.Filamente) cb.Items.Add(x.Name + "  (" + x.Bestand + ")" + (x.Voll * x.Rollengewicht + x.Angebrochen < vorschlag ? "  ✗ reicht nicht" : ""));
                int vor = lager.Filamente.ToList().FindIndex(x => x.Name == lager.LetzteSorte);
                cb.SelectedIndex = vor >= 0 ? vor + 1 : (lager.Filamente.Count > 0 ? 1 : 0);
                var l2 = new Label { Text = "Verbrauch (" + (stk > 1 ? stk + " Stück, " : "") + "Gewicht laut Slicer):", Left = 16, Top = 80, Width = 300 };
                var n = new NumericUpDown { Left = 320, Top = 78, Width = 90, Minimum = 0, Maximum = 100000, DecimalPlaces = 0, Value = (decimal)Math.Max(0, vorschlag), TextAlign = HorizontalAlignment.Right };
                var lg = new Label { Text = "g", Left = 416, Top = 80, Width = 30 };
                var l3 = new Label { Text = "Drucker:", Left = 16, Top = 118, Width = 100 };
                var cd = new ComboBox { Left = 120, Top = 115, Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
                cd.Items.AddRange(Wartung.DruckerListe);
                cd.SelectedIndex = Math.Max(0, Array.IndexOf(Wartung.DruckerListe, lager.LetzterDrucker));
                var ok = new Button { Text = "Gedruckt ✓", Left = 260, Top = 170, Width = 104, Height = 32, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 370, Top = 170, Width = 100, Height = 32, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                f.Controls.AddRange(new Control[] { l1, cb, l2, n, lg, l3, cd, ok, ab }); f.AcceptButton = ok; f.CancelButton = ab;
                if (f.ShowDialog(this) != DialogResult.OK) return false;
                double gramm = (double)n.Value;
                string drucker = Wartung.DruckerListe[Math.Max(0, cd.SelectedIndex)];
                Filament sorte = cb.SelectedIndex > 0 ? lager.Filamente[cb.SelectedIndex - 1] : null;
                if (sorte != null)
                {
                    sorte.Verbrauche(gramm);
                    lager.LetzteSorte = sorte.Name;
                    lager.Filamente.ResetItem(cb.SelectedIndex - 1);
                }
                var p = Preis.Fuer(e, bib.Einst); int nP = e.Platte;
                var vorherFaellig = WartungAnsicht.Faellig(lager).Count;
                lager.Drucke.Add(new Druck { Zeit = DateTime.Now, Datei = e.Datei, Name = e.Name, Stueck = stk, Gramm = gramm, Sekunden = e.Sekunden * stk,
                    Sorte = sorte != null ? sorte.Name : "", Drucker = drucker, Kosten = p.Selbstkosten * nP * stk, Verkauf = p.Verkauf * nP * stk });
                lager.LetzterDrucker = drucker;
                lager.Speichern();
                lager.HistorieMelden();
                statusLabel.Text = "Gedruckt: " + e.Name + (sorte != null ? " – " + Fmt.Gramm(gramm) + " von " + sorte.Name + " abgezogen, noch " + sorte.Bestand : "");
                if (sorte != null && sorte.Nachbestellen > 0) tray.ShowBalloonTip(6000, "Filament nachbestellen", sorte.Name + ": nur noch " + sorte.Voll + " volle Rolle(n), Mindestbestand " + sorte.Mindest + ".", ToolTipIcon.Warning);
                var faellig = WartungAnsicht.Faellig(lager).Where(w => w.Drucker == drucker).ToList();
                if (faellig.Count > 0 && WartungAnsicht.Faellig(lager).Count > vorherFaellig)
                    tray.ShowBalloonTip(8000, "🛠 Wartung fällig: " + drucker, string.Join("\n", faellig.Select(w => w.Aufgabe)), ToolTipIcon.Info);
                return true;
            }
        }

        // ------------------------------------------------------------ Zeichnen
        void ProjektZeichnen(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(Design.Zart)) g.FillRectangle(b, e.Bounds);
            string eintrag = projektListe.Items[e.Index] as string ?? "";
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var r = new Rectangle(e.Bounds.X + 4, e.Bounds.Y + 2, e.Bounds.Width - 8, e.Bounds.Height - 4);
            if (sel) Design.FuelleRund(g, r, 8, Color.FromArgb(219, 231, 254), null);
            string name = eintrag, zahl = "";
            if (eintrag.StartsWith(ALLE)) { name = "Alle Dateien"; lock (bib.Sperre) zahl = bib.Eintraege.Count.ToString(); }
            else if (eintrag.StartsWith(NEU)) { name = "Neu (7 Tage)"; int i = eintrag.LastIndexOf('('); zahl = i > 0 ? eintrag.Substring(i + 1).TrimEnd(')') : ""; }
            else if (eintrag.StartsWith(FAV)) { name = "Favoriten"; int i = eintrag.LastIndexOf('('); zahl = i > 0 ? eintrag.Substring(i + 1).TrimEnd(')') : ""; }
            else { string p = ProjektVon(eintrag); if (p != eintrag) { zahl = eintrag.Substring(p.Length).Trim().Trim('(', ')'); name = p; } }
            bool fest = eintrag.StartsWith("★");
            var font = fest || sel ? Design.Fett(9.75f) : projektListe.Font;
            int rechts = r.Right - 6;
            if (zahl.Length > 0)
                rechts -= Design.Plakette(g, zahl, Design.Schrift(8f), rechts, r.Y + (r.Height - 18) / 2, sel ? Design.Akzent : Design.GrauHell, sel ? Color.White : Design.Leise, true) + 6;
            var tr = new Rectangle(r.X + 10, r.Y, rechts - r.X - 10, r.Height);
            TextRenderer.DrawText(g, (fest ? (eintrag.StartsWith(ALLE) ? "▦  " : eintrag.StartsWith(FAV) ? "★  " : "✦  ") : "") + name, font, tr, sel ? Design.Akzent : Design.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (eintrag.StartsWith(FAV)) using (var pen = new Pen(Design.Rand)) g.DrawLine(pen, r.X + 8, e.Bounds.Bottom - 1, r.Right - 8, e.Bounds.Bottom - 1);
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
            var karte = new Rectangle(b.X + 6, b.Y + 4, Math.Min(b.Width, 180) - 12, Math.Max(b.Height, 214) - 10);
            bool sel = liste.SelectedIndices.Contains(i);
            Design.FuelleRund(g, karte, 16, sel ? Design.ZartHover : Design.Zart, null);
            if (sel) using (var p = new Pen(Design.Akzent, 2f)) using (var pfad = Design.Rund(karte, 16)) g.DrawPath(p, pfad);
            int bi = BildFuer(e);
            int bx = karte.X + (karte.Width - 128) / 2, by = karte.Y + 10;
            if (bi >= 0 && bi < vorschauen.Count) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(vorschauen[bi], bx, by, 128, 128); }
            // Dateityp oben links, Favorit oben rechts
            Design.Plakette(g, e.Endung, Design.Fett(7f), karte.X + 8, karte.Y + 8, Design.Flaeche, Design.Leise, false);
            if (e.Favorit) TextRenderer.DrawText(g, "★", Design.Fett(13f), new Rectangle(karte.Right - 28, karte.Y + 4, 24, 24), Color.FromArgb(234, 179, 8), TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            var nameR = new Rectangle(karte.X + 8, by + 132, karte.Width - 16, 34);
            TextRenderer.DrawText(g, Path.GetFileNameWithoutExtension(e.Name), Design.Schrift(8.75f), nameR, Design.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            if (e.Quelle > 0)
            {
                bool schaetz = e.Quelle == 2 || (e.Quelle == 4 && (e.Virtuell ?? "").Contains("nur Modelle"));
                string preis = (schaetz ? "≈ " : "") + Fmt.Eur(Preis.Fuer(e, bib.Einst).Verkauf) + (e.Platte > 1 ? " /Stk." : "");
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
            string lang;
            if (bib.Einst.VirtuellAus) { t = "Preise: Slicer aus"; lang = "Hintergrund-Slicer ist in den Einstellungen ausgeschaltet"; }
            else if (offen > 0) { t = "⟳  Preise: noch " + offen; lang = "Hintergrund-Slicer: " + (vs.Length > 0 ? vs + " – " : "") + "noch " + offen + " Dateien"; }
            else { t = "✓  Preise aktuell"; lang = "Alle Preise sind berechnet"; }
            if (t != preisStatus.Text) preisStatus.Text = t;
            if (lang != preisStatus.ToolTipText) preisStatus.ToolTipText = lang;
            if (offen != letzteOffen) { letzteOffen = offen; liste.Invalidate(); }
        }

        static Bitmap LeerBild()
        {
            var b = new Bitmap(128, 128);
            using (var g = Graphics.FromImage(b)) g.Clear(Design.Zart);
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
                Text = Programm.Anzeige + " – " + bib.Eintraege.Count + " Dateien";
            }
            // Projekte mit mehreren Dateien zuerst, danach Einzeldateien
            var eintraege = new List<string>();
            foreach (string p in projekte.OrderBy(q => { int c; zaehl.TryGetValue(q, out c); return c > 1 ? 0 : 1; }).ThenBy(q => q, StringComparer.CurrentCultureIgnoreCase))
            {
                int n; zaehl.TryGetValue(p, out n);
                eintraege.Add(n > 1 ? p + "  (" + n + ")" : p);
            }
            int fav; lock (bib.Sperre) fav = bib.Eintraege.Count(e => e.Favorit);
            string sig = neu + "|" + fav + "|" + string.Join("\n", eintraege);
            if (sig == letzteProjektSignatur) { FuelleListe(); return; }
            letzteProjektSignatur = sig;
            projektListe.BeginUpdate();
            projektListe.Items.Clear();
            projektListe.Items.Add(ALLE);
            projektListe.Items.Add(NEU + " (" + neu + ")");
            projektListe.Items.Add(FAV + " (" + fav + ")");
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
                l = l.Where(e => { string t = (e.Datei + " " + (e.Projekt ?? "") + " " + (e.Schlagworte ?? "")).ToLowerInvariant().Replace('+', ' ').Replace('_', ' '); return woerter.All(w => t.Contains(w)); }).ToList();
            }
            else if (sel != null && sel.StartsWith(NEU)) l = l.Where(e => (DateTime.Now - e.Hinzu).TotalDays <= 7).ToList();
            else if (sel != null && sel.StartsWith(FAV)) l = l.Where(e => e.Favorit).ToList();
            else if (sel != null && sel != ALLE) { string p = ProjektVon(sel); l = l.Where(e => string.Equals(e.Projekt ?? "", p, StringComparison.OrdinalIgnoreCase)).ToList(); }
            switch (sortierung.SelectedIndex)
            {
                case 1: l = l.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); break;
                case 2: l = l.OrderByDescending(e => e.Quelle > 0 ? Preis.Fuer(e, bib.Einst).Verkauf : -1).ToList(); break;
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
                            using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; using (var ia = new System.Drawing.Imaging.ImageAttributes()) { ia.SetWrapMode(WrapMode.TileFlipXY); g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(img, new Rectangle(0, 0, 128, 128), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel, ia); } }
                            b.MakeTransparent(VorschauGrund);   // graues Quadrat hinter dem Modell weg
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
        static readonly Color VorschauGrund = Color.FromArgb(245, 245, 247);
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
            if (!modellAnsicht.Visible) Ansicht(0);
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
            if (nPlatte != null) { stueckSetzen = true; nPlatte.Value = e != null ? Math.Min(500, e.Platte) : 1; nPlatte.Enabled = e != null; stueckSetzen = false; }
            gezeigtAnalysiert = e != null && e.Analysiert;
            detailSignatur = e == null ? "" : e.Quelle + "|" + e.Gramm + "|" + e.Sekunden + "|" + e.Virtuell;
            bool da = e != null;
            foreach (Control c in new Control[] { cbProfil, chkStuetzen, bOeffnen, bProfil, bProjekt, bOrdner, bVerschieben, bGedruckt, bWarte, bAngebot }) c.Enabled = da;
            if (grossBild.Image != null) { var alt = grossBild.Image; grossBild.Image = null; alt.Dispose(); }
            lReicht.Text = "";
            if (!da)
            {
                lName.Text = "Keine Datei ausgewählt"; lProjekt.Text = ""; lProjektPreis.Text = ""; lWerte.Text = "Links ein Projekt wählen, dann eine Datei anklicken."; lQuelle.Text = "";
                lKosten.Text = ""; lKostenW.Text = ""; lSelbst.Text = ""; lSelbstW.Text = ""; lAuf.Text = ""; lAufW.Text = ""; lGesamt.Text = ""; lVerkauf.Text = ""; lVerkaufTitel.Text = ""; lGrund.Text = ""; vorschlagText = "";
                return;
            }
            try
            {
                string p = bib.Bild(e);
                if (File.Exists(p)) using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) { var gb = new Bitmap(Image.FromStream(fs)); gb.MakeTransparent(VorschauGrund); grossBild.Image = gb; }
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
                double summe = druckbarImProjekt.Sum(x => Preis.Fuer(x, bib.Einst).Verkauf);
                projektPreis = "\nAlle " + druckbarImProjekt.Count + " Teile zusammen: " + (druckbarImProjekt.Any(x => x.Quelle == 2) ? "≈ " : "") + Fmt.Eur(summe);
            }
            lProjekt.Text = (e.Favorit ? "★ " : "") + "Projekt: " + e.Projekt + (n > 1 ? "  (" + n + " Dateien)" : "") + (string.IsNullOrWhiteSpace(e.Schlagworte) ? "" : "  ·  🏷 " + e.Schlagworte);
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
                bool grob = e.Quelle == 4 && (e.Virtuell ?? "").Contains("nur Modelle");
                string pre = e.Quelle == 2 || grob ? "≈ " : "";
                lWerte.Text = "Gewicht: " + pre + Fmt.Gramm(e.Gramm) + "\nDruckzeit: " + pre + Fmt.Zeit(e.Sekunden) + "\nGröße: " + groesse;
                bool kommt = bib.BrauchtVirtuell(e) && !bib.Einst.VirtuellAus;
                if (kommt) bib.VirtuellVorziehen(e);
                string fehler = (e.Virtuell ?? "").StartsWith("Fehler") ? "\nHintergrund-Slicer: " + e.Virtuell.Substring(7).Trim() : "";
                if (e.Quelle == 2) { lQuelle.Text = kommt ? "Vorläufig geschätzt – wird gerade im Hintergrund mit deinem Kobra-X-Profil geslict." : "Geschätzt aus dem Modell (Wände ca. 1 mm, 15 % Füllung, PLA)." + fehler; lQuelle.ForeColor = Orange; }
                else if (grob) { lQuelle.Text = "≈ Nur grob: Das Projekt ließ sich im Hintergrund nicht mit seinen eigenen Einstellungen slicen (z. B. mehrfarbig) – berechnet wurde nur das Modell, einfarbig. Einmal im Slicer slicen, dann übernimmt das Programm die echten Werte."; lQuelle.ForeColor = Orange; }
                else if (e.Quelle == 4) { lQuelle.Text = string.IsNullOrEmpty(e.Virtuell) ? "✓ Automatisch geslict – wird gerade neu berechnet" : "✓ Automatisch im Hintergrund geslict (Kobra X, " + ((e.Virtuell ?? "").StartsWith("eigene") ? "" : "Profil ") + e.Virtuell + ")"; lQuelle.ForeColor = Gruen; }
                else if (e.Quelle == 3) { lQuelle.Text = "✓ Von dir geslict (Werte aus deinem Slicer)"; lQuelle.ForeColor = Gruen; }
                else { lQuelle.Text = kommt ? "Werte vom Ersteller – wird gerade im Hintergrund für deinen Kobra X neu geslict." : "Werte aus der Datei – vom Ersteller geslict, evtl. mit anderem Drucker/Profil." + fehler; lQuelle.ForeColor = Color.DimGray; }
                int stk = (int)nStueck.Value;
                var x = Preis.FuerMenge(e, stk, bib.Einst); int drucke = Preis.Drucke(e, stk);
                lKosten.Text = string.Format("Filament (+{0:0} % Fehldrucke)\nStrom\nVerschleiß Drucker\nArbeitszeit ({1:0} min)", bib.Einst.Fehldruck, bib.Einst.ArbeitMin);
                lKostenW.Text = Fmt.Eur(x.Filament) + "\n" + Fmt.Eur(x.Strom) + "\n" + Fmt.Eur(x.Verschleiss) + "\n" + Fmt.Eur(x.Arbeit);
                lSelbst.Text = "= Selbstkosten je Stück"; lSelbstW.Text = Fmt.Eur(x.Selbstkosten);
                double aufschlag = x.Selbstkosten * bib.Einst.Aufschlag / 100.0;
                double rest = x.Verkauf - x.Selbstkosten - aufschlag;
                bool mindest = x.Verkauf <= bib.Einst.Mindestpreis + 0.001 && x.Selbstkosten + aufschlag < bib.Einst.Mindestpreis;
                lAuf.Text = string.Format("+ {0:0} % Gewinnaufschlag\n", bib.Einst.Aufschlag) + (x.Rabatt > 0 ? "− " + x.Rabatt.ToString("0.#") + " % Mengenrabatt (ab " + stk + " Stk.), gerundet" : mindest ? "+ bis zum Mindestpreis" : "+ aufgerundet auf " + Fmt.Eur(bib.Einst.Runden).Replace(" €", "") + " €");
                lAufW.Text = Fmt.Eur(aufschlag) + "\n" + Fmt.Eur(rest);
                lVerkaufTitel.Text = "Verkauf je Stück (Gewinn " + Fmt.Eur(x.Gewinn) + ")";
                lVerkauf.Text = pre + Fmt.Eur(x.Verkauf);
                lGesamt.Text = stk > 1 || e.Platte > 1 ? string.Format("{0} Stück: {1}{2} – Gewinn {3}{4}", stk, pre, Fmt.Eur(x.Verkauf * stk), Fmt.Eur(x.Gewinn * stk), e.Platte > 1 ? "  ·  " + drucke + (drucke == 1 ? " Druck" : " Drucke") : "") : "";
                ReichtZeigen(e.Gramm * drucke);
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
            using (var f = new Form { Text = Programm.Anzeige, Width = 460, Height = 180, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, Font = Font })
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
            string preis = e.Quelle > 0 ? ((e.Quelle == 2 ? "≈ " : "") + Fmt.Eur(Preis.Fuer(e, bib.Einst).Material) + " Kosten · Verkauf " + Fmt.Eur(Preis.Fuer(e, bib.Einst).Verkauf) + (e.Platte > 1 ? " je Stück" : "")) : "";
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
                        if (neu) tray.ShowBalloonTip(6000, "Update verfügbar", Programm.Anzeige + " " + info.Version + " ist da. Zum Installieren oben auf „Update installieren“ klicken.", ToolTipIcon.Info);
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

        void Fehler(Exception ex) { MessageBox.Show(this, ex.Message, Programm.Anzeige, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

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
                if (!hinweisGezeigt) { tray.ShowBalloonTip(4000, Programm.Anzeige + " läuft weiter", "Neue 3D-Dateien in Downloads werden weiter automatisch übernommen. Beenden über das Symbol unten rechts.", ToolTipIcon.Info); hinweisGezeigt = true; }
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
