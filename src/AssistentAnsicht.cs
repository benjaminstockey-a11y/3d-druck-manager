using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DruckManager
{
    // Bereitet Auftraege aus der Warteschlange fuer den Slicer vor.
    // Vor jedem Slicen muessen die geladenen Filamente bestaetigt werden.
    public class AssistentAnsicht : SeitenAnsicht
    {
        readonly Lager lager; readonly Bibliothek bib;
        readonly DataGridView t, tp; readonly FilamentTafel tafel;
        readonly Button bOk, bLos, bAuf, bNeu, bAng, bGut, bSchlecht, bWeg;
        SlicerDaten daten; bool bestaetigt, laeuft, fuellt, geladen; string lesefehler;
        List<AssistentTeil> teile = new List<AssistentTeil>();
        List<AssistentProjekt> projekte = new List<AssistentProjekt>();   // bleiben stehen, bis sie abgehakt sind
        public Action<AssistentProjekt, Filament, bool> Gebucht;          // nach dem Abhaken: Projekt, Sorte aus dem Lager (oder null), gelungen

        public AssistentAnsicht(Lager l, Bibliothek b) : base("Assistent")
        {
            lager = l; bib = b; kennzahlen.Visible = false;
            bOk = Knopf("1  Filamente stimmen", true, (s, a) => { bestaetigt = true; Knoepfe(); });
            bLos = Knopf("2  Vorbereiten und slicen", true, (s, a) => Los());
            bAuf = Knopf("3  Im Slicer öffnen", true, (s, a) => Oeffnen());
            bNeu = Knopf("⟳  Filamente neu einlesen", false, (s, a) => { Einlesen(); Vorschlag(); });
            bAng = Knopf("＋  Aus angenommenem Angebot …", false, (s, a) => AngebotWaehlen());

            tafel = new FilamentTafel { Dock = DockStyle.Top, Height = 150 };
            t = Tabelle(); t.MultiSelect = false; t.ShowCellToolTips = true;
            t.Columns.Add(new DataGridViewCheckBoxColumn { Name = "an", HeaderText = "", FillWeight = 22, SortMode = DataGridViewColumnSortMode.NotSortable });
            t.Columns.Add(Spalte("name", "Modell", 150, false));
            t.Columns.Add(Spalte("stk", "Stück", 36, true, false));
            t.Columns.Add(new DataGridViewComboBoxColumn { Name = "drucker", HeaderText = "Drucker", FillWeight = 80, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox });
            t.Columns.Add(new DataGridViewComboBoxColumn { Name = "fil", HeaderText = "Filament", FillWeight = 160, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox });
            t.Columns.Add(new DataGridViewComboBoxColumn { Name = "profil", HeaderText = "Profil", FillWeight = 78, FlatStyle = FlatStyle.Flat, SortMode = DataGridViewColumnSortMode.NotSortable, DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox });
            t.Columns.Add(Spalte("einst", "Einstellungen", 175, false));
            t.Columns.Add(Spalte("warum", "Warum", 260, false));
            // feste Breiten fuer kurze Spalten, der Rest teilt sich den Platz; Begruendung darf umbrechen
            foreach (var kv in new Dictionary<string, int> { { "an", 44 }, { "stk", 60 }, { "profil", 110 }, { "drucker", 140 }, { "fil", 200 } }) { t.Columns[kv.Key].AutoSizeMode = DataGridViewAutoSizeColumnMode.None; t.Columns[kv.Key].Width = kv.Value; }
            foreach (var kv in new Dictionary<string, float> { { "name", 100 }, { "einst", 110 }, { "warum", 210 } }) { t.Columns[kv.Key].FillWeight = kv.Value; t.Columns[kv.Key].DefaultCellStyle.WrapMode = DataGridViewTriState.True; }
            t.RowTemplate.Height = 46;
            // Auswahlfelder klappen mit einem Klick auf
            t.CellClick += (s, a) =>
            {
                if (a.RowIndex < 0 || !(t.Columns[a.ColumnIndex] is DataGridViewComboBoxColumn) || t.Rows[a.RowIndex].ReadOnly) return;
                t.BeginEdit(true); var cb = t.EditingControl as ComboBox; if (cb != null) cb.DroppedDown = true;
            };
            t.DataError += (s, a) => { a.ThrowException = false; };
            t.CurrentCellDirtyStateChanged += (s, a) => { if (t.IsCurrentCellDirty && !(t.CurrentCell is DataGridViewTextBoxCell)) t.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            t.CellValueChanged += (s, a) => { if (!fuellt && a.RowIndex >= 0) Geaendert(a.RowIndex, t.Columns[a.ColumnIndex].Name); };

            tp = Tabelle(); tp.MultiSelect = false;
            tp.Columns.Add(Spalte("name", "Fertige Druckprojekte", 200, false));
            tp.Columns.Add(Spalte("fil", "Drucker und Filament", 150, false));
            tp.Columns.Add(Spalte("pl", "Platten", 45, true));
            tp.Columns.Add(Spalte("zeit", "Druckzeit", 70, true));
            tp.Columns.Add(Spalte("g", "Filament", 60, true));
            tp.Columns.Add(Spalte("best", "Bestand", 140, false));
            tp.Columns.Add(Spalte("status", "Status", 170, false));
            tp.CellDoubleClick += (s, a) => { if (a.RowIndex >= 0) Oeffnen(); };
            tp.SelectionChanged += (s, a) => { if (!fuellt) Knoepfe(); };

            var oben = new RundPanel { Dock = DockStyle.Fill, Padding = new Padding(10, 10, 10, 14) }; oben.Controls.Add(t);
            var unten = new RundPanel { Dock = DockStyle.Bottom, Height = 234, Padding = new Padding(10, 10, 10, 10) }; unten.Controls.Add(tp);
            var fuss = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(4, 8, 0, 0), BackColor = Design.Flaeche, WrapContents = false };
            Func<string, bool, Action, Button> fk = (s, haupt, a) =>
            {
                var b2 = new Button { Text = s, AutoSize = true, Height = 32, Padding = new Padding(10, 0, 10, 0), Margin = new Padding(0, 0, 8, 0), UseMnemonic = false };
                Design.Knopf(b2, haupt); b2.Click += (x, y) => a(); fuss.Controls.Add(b2); return b2;
            };
            bGut = fk("✓  Gedruckt", true, () => Abhaken(true));
            bSchlecht = fk("✗  Hat nicht geklappt", false, () => Abhaken(false));
            bWeg = fk("Aus der Liste nehmen", false, Verwerfen);
            unten.Controls.Add(fuss);
            inhalt.Controls.Add(oben); inhalt.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 12, BackColor = Design.Grund }); inhalt.Controls.Add(unten);
            inhalt.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12, BackColor = Design.Grund }); inhalt.Controls.Add(tafel);
        }

        public override void Aktualisieren()
        {
            if (laeuft) return;
            if (!geladen) { geladen = true; projekte = lager.OffeneDrucke.Select(x => x.AlsProjekt(bib)).Where(x => x != null).ToList(); }
            Einlesen();
            var alt = teile; teile = new List<AssistentTeil>();
            foreach (var v in lager.Warteschlange)
            {
                Eintrag e; lock (bib.Sperre) e = bib.Eintraege.FirstOrDefault(x => string.Equals(x.Datei, v.Datei, StringComparison.OrdinalIgnoreCase));
                if (e == null) continue;
                // Warteschlange zaehlt Drucke; eine STL ist ein einzelnes Teil, auch wenn mehrere auf der Platte lagen
                int n = Math.Min(500, Math.Max(1, v.Stueck) * (e.Endung == "3MF" ? 1 : e.Platte));
                var a = alt.FirstOrDefault(x => x.E == e);
                teile.Add(a != null && a.Vorgabe == n ? a : new AssistentTeil { E = e, Stueck = n, Vorgabe = n });
            }
            // Filamente koennen neu eingelesen sein: alte Zuordnung auf die neuen Objekte uebertragen
            Umhaengen(); Vorschlag();
        }

        void Einlesen()
        {
            bestaetigt = false; lesefehler = null;
            try { daten = SlicerDaten.Lese(); } catch (Exception ex) { daten = null; lesefehler = ex.Message; }
            tafel.Setzen(daten, lesefehler); Umhaengen(); Knoepfe();
        }

        void Umhaengen()
        {
            foreach (var x in teile)
            {
                if (x.Drucker == null || daten == null) { x.Drucker = null; x.Filament = null; x.FilamentFest = x.DruckerFest = false; continue; }
                var d = daten.Drucker.FirstOrDefault(y => y.Name == x.Drucker.Name);
                var f = d == null ? null : d.Filamente.FirstOrDefault(y => Gleich(y, x.Filament));
                x.Drucker = d; x.Filament = f; if (d == null) x.DruckerFest = false; if (f == null) x.FilamentFest = false;
            }
        }
        static bool Gleich(GeladenesFilament a, GeladenesFilament b) { return a != null && b != null && a.Nummer == b.Nummer && a.Preset == b.Preset && a.Farbe == b.Farbe && a.Platz == b.Platz; }
        static string Merkmal(SlicerDaten d) { return d == null ? "" : string.Join("|", d.Drucker.SelectMany(x => x.Filamente.Select(f => x.Maschine + ";" + f.Nummer + ";" + f.Preset + ";" + f.Farbe + ";" + f.Platz))); }

        void Vorschlag()
        {
            if (laeuft) return;
            var offen = teile.Where(x => !x.Gemessen).ToList(); var d = daten;
            if (offen.Count == 0) { Zuordnen(); return; }
            laeuft = true; Knoepfe(); unter.Text = "Modelle werden gemessen …"; Fuellen();
            Im(() => { foreach (var x in offen) { try { Assistent.Messe(bib, x); } catch (Exception ex) { x.Fehler = ex.Message; } x.Gemessen = true; } }, () => { laeuft = false; Zuordnen(); });
        }

        void Zuordnen()
        {
            foreach (var x in teile) if (x.ZuGross) { x.Fehler = null; x.ZuGross = false; }
            if (daten != null) Assistent.Vorschlagen(teile, daten.Drucker, lager);
            Fuellen(); Knoepfe();
        }

        const string AUTO = "Automatisch";
        static string FilText(DruckerStand d, GeladenesFilament f) { return d.Name + " · " + PlatzText(f); }
        static string PlatzText(GeladenesFilament f) { return (f.Platz.Length > 0 ? f.Platz : "Filament " + f.Nummer) + " · " + f.Text; }

        void Fuellen()
        {
            fuellt = true;
            try
            {
                var fc = (DataGridViewComboBoxColumn)t.Columns["fil"]; var pc = (DataGridViewComboBoxColumn)t.Columns["profil"]; var dc = (DataGridViewComboBoxColumn)t.Columns["drucker"];
                t.Rows.Clear(); fc.Items.Clear(); pc.Items.Clear(); dc.Items.Clear();
                fc.Items.Add("–"); dc.Items.Add("–"); pc.Items.Add("–");
                foreach (var p in Profil.Alle) pc.Items.Add(p.Name.Split(' ')[0]);
                foreach (var x in teile)
                {
                    bool gut = x.Fehler == null && x.Filament != null;
                    int i = t.Rows.Add(x.Dabei && x.Fehler == null, x.E.Name, x.Stueck, "–", "–", gut && x.Profil != null ? x.Profil.Name.Split(' ')[0] : "–", gut ? x.Einstellungen : "",
                        x.Fehler != null ? "⚠ " + x.Fehler : x.Warnung.Length > 0 ? "⚠ " + x.Warnung + x.Warum : x.Warum);
                    var r = t.Rows[i]; r.Tag = x;
                    if (gut)
                    {
                        // Vorschlag heisst "Auto: …", damit auch derselbe Drucker bewusst festgelegt werden kann
                        var dz = (DataGridViewComboBoxCell)r.Cells["drucker"]; string auto = x.DruckerFest ? AUTO : "Auto: " + x.Drucker.Name;
                        dz.Items.Add(auto); foreach (var d in daten.Drucker) if (d.Filamente.Count > 0) dz.Items.Add(d.Name);
                        dz.Value = x.DruckerFest ? x.Drucker.Name : auto;
                        // nur zeigen, was im gewaehlten Drucker geladen ist
                        var fz = (DataGridViewComboBoxCell)r.Cells["fil"];
                        foreach (var f in x.Drucker.Filamente) if (!fz.Items.Contains(PlatzText(f))) fz.Items.Add(PlatzText(f));
                        fz.Value = PlatzText(x.Filament);
                        dz.Items.Remove("–"); fz.Items.Remove("–");
                    }
                    if (x.Fehler != null) { r.ReadOnly = true; r.DefaultCellStyle.ForeColor = Design.Leise; }
                    if (x.Fehler != null || x.Warnung.Length > 0) r.Cells["warum"].Style.ForeColor = Design.Orange;
                    r.Cells["warum"].ToolTipText = Convert.ToString(r.Cells["warum"].Value); r.Cells["einst"].ToolTipText = x.Einstellungen + "\nTemperatur und Geschwindigkeit kommen aus dem Anycubic-Profil des Filaments."; r.Cells["name"].ToolTipText = x.E.Name;
                }
                t.CurrentCell = null; t.ClearSelection();
                ProjekteFuellen();
            }
            finally { fuellt = false; }
        }

        void ProjekteFuellen()
        {
            tp.Rows.Clear();
            foreach (var p in projekte)
            {
                bool knapp = false; string best = p.Geslict ? Assistent.BestandText(lager, p, out knapp) : "";
                int i = tp.Rows.Add(p.Titel, FilText(p.Drucker, p.Filament), p.Platten, p.Geslict ? Fmt.Zeit(p.Sekunden) : "–", p.Geslict ? Fmt.Gramm(p.Gramm) : "–", knapp ? "⚠ " + best : best,
                    p.Fehler != null ? "●!" + p.Fehler : p.Geslict ? "●+bereit seit " + (p.Zeit.Date == DateTime.Today ? p.Zeit.ToString("HH:mm") : p.Zeit.ToString("dd.MM. HH:mm")) : "●~wird vorbereitet …");
                tp.Rows[i].Tag = p; if (knapp) tp.Rows[i].Cells["best"].Style.ForeColor = Design.Orange;
                tp.Rows[i].Cells["status"].ToolTipText = p.Fehler ?? ""; tp.Rows[i].Cells["name"].ToolTipText = string.Join("\n", p.Teile.Select(x => x.Stueck + " × " + x.E.Name));
            }
        }

        void Geaendert(int zeile, string spalte)
        {
            var x = t.Rows[zeile].Tag as AssistentTeil; if (x == null || laeuft) return;
            var w = t.Rows[zeile].Cells[spalte].Value;
            if (spalte == "an") x.Dabei = Convert.ToBoolean(w);
            else if (spalte == "stk") { int n; x.Stueck = int.TryParse(Convert.ToString(w), out n) && n > 0 ? Math.Min(500, n) : 1; }
            else if (spalte == "profil")
            {
                var p = Profil.Alle.FirstOrDefault(y => y.Name.Split(' ')[0] == Convert.ToString(w)); x.ProfilFest = p != null; if (p != null) x.Profil = p;
            }
            else if (spalte == "drucker")
            {
                // "Automatisch" gibt Drucker und Filament wieder frei
                var d = daten.Drucker.FirstOrDefault(y => y.Name == Convert.ToString(w));
                x.DruckerFest = d != null; x.FilamentFest = false; if (d != null) x.Drucker = d;
            }
            else if (spalte == "fil")
            {
                x.FilamentFest = false;
                if (x.Drucker != null) foreach (var f in x.Drucker.Filamente) if (PlatzText(f) == Convert.ToString(w)) { x.Filament = f; x.FilamentFest = true; break; }
            }
            else return;
            BeginInvoke(new Action(Zuordnen));
        }

        void Knoepfe()
        {
            int n = teile.Count(x => x.Dabei && x.Fehler == null && x.Filament != null);
            bOk.Enabled = !laeuft && daten != null && !bestaetigt; bOk.Text = bestaetigt ? "✓  Filamente bestätigt" : "1  Filamente stimmen";
            bLos.Enabled = !laeuft && bestaetigt && n > 0; bNeu.Enabled = bAng.Enabled = !laeuft;
            var p = Gewaehlt(); bAuf.Enabled = bGut.Enabled = bSchlecht.Enabled = !laeuft && p != null && p.Geslict; bWeg.Enabled = !laeuft && p != null;
            t.Enabled = !laeuft; tafel.Bestaetigt = bestaetigt;
            if (laeuft) return;
            unter.Text = lesefehler != null ? "Die geladenen Filamente konnten nicht gelesen werden."
                : teile.Count == 0 ? "Die Druck-Warteschlange ist leer. Unter „Modelle“ mit Rechtsklick vormerken oder ein angenommenes Angebot übernehmen."
                : !bestaetigt ? "Prüfe zuerst, ob die angezeigten Filamente wirklich in den Druckern sind. Vorher wird nicht geslict."
                : n == 0 ? "Kein Modell ausgewählt." : n + (n == 1 ? " Modell bereit." : " Modelle bereit.") + " Drucker, Filament und Profil kannst du in der Tabelle noch ändern.";
        }

        AssistentProjekt Gewaehlt() { return tp.CurrentRow != null ? tp.CurrentRow.Tag as AssistentProjekt : null; }

        void Los()
        {
            if (laeuft || !bestaetigt) return;
            t.EndEdit();
            // direkt vor dem Slicen noch einmal nachsehen, was geladen ist
            SlicerDaten neu; try { neu = SlicerDaten.Lese(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, Programm.Anzeige); return; }
            if (Merkmal(neu) != Merkmal(daten))
            {
                daten = neu; bestaetigt = false; tafel.Setzen(daten, null); Umhaengen(); Zuordnen();
                MessageBox.Show(this, "Die geladenen Filamente haben sich geändert. Die Vorschläge sind angepasst – bitte prüfen und noch einmal bestätigen.", Programm.Anzeige); return;
            }
            var l = Assistent.Buendeln(teile); if (l.Count == 0) return;
            // noch nicht abgehakte Projekte bleiben; neu vorbereitete Modelle ersetzen ihr altes Projekt
            projekte = projekte.Where(p => p.Geslict && !p.Teile.All(x => l.Any(q => q.Teile.Any(y => y.E == x.E)))).Concat(l).ToList();
            laeuft = true; var d = daten;
            fuellt = true; ProjekteFuellen(); fuellt = false; Knoepfe(); unter.Text = "Druckprojekte werden vorbereitet …";
            Im(() =>
            {
                for (int i = 0; i < l.Count; i++)
                {
                    var p = l[i]; int nr = i + 1;
                    Ui(() => unter.Text = "Projekt " + nr + " von " + l.Count + " wird geslict: " + p.Titel + " …");
                    try { Slicer.BaueAssistent(bib, d, p); bib.MerkeSlicerDatei(p.Datei, p.Teile.Select(x => x.E)); Assistent.Slice(bib.Einst, p); }
                    catch (Exception ex) { p.Fehler = ex.Message; }
                    Ui(() => { fuellt = true; ProjekteFuellen(); fuellt = false; });
                }
            }, () =>
            {
                // eigene Kopie: spaetere Aenderungen in der Tabelle duerfen das fertige Projekt nicht veraendern
                projekte = projekte.Select(p => p.Geslict && l.Contains(p) ? OffenerDruck.Von(p).AlsProjekt(bib) ?? p : p).ToList(); Merken();
                fuellt = true; ProjekteFuellen(); fuellt = false;
                laeuft = false; bestaetigt = false; Knoepfe();   // naechstes Slicen: Filamente erneut pruefen
                int ok = l.Count(p => p.Geslict);
                unter.Text = ok == l.Count ? "Fertig. Projekt unten auswählen und „Im Slicer öffnen“, dort slicen und den Druck starten. Danach hier „✓ Gedruckt“."
                    : ok + " von " + l.Count + " Projekten fertig. Bei den anderen steht der Grund unten in der Spalte „Status“.";
            });
        }

        void Oeffnen()
        {
            var p = Gewaehlt(); if (p == null || !p.Geslict || laeuft) return;
            if (!File.Exists(p.Datei)) { MessageBox.Show(this, "Die Projektdatei gibt es nicht mehr. Bitte das Modell neu vorbereiten.", Programm.Anzeige); return; }
            try { Slicer.Oeffne(bib.Einst, new[] { p.Datei }, true); unter.Text = "Im Slicer geöffnet: " + p.Titel + ". Beim Drucken " + p.Drucker.Name + (p.Filament.Platz.Length > 0 ? " und " + p.Filament.Platz : "") + " (" + p.Filament.Text + ") wählen."; }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Programm.Anzeige); }
        }

        void Merken() { lager.OffeneDrucke = projekte.Where(p => p.Geslict).Select(OffenerDruck.Von).ToList(); lager.Speichern(); }

        void Abhaken(bool gut)
        {
            var p = Gewaehlt(); if (p == null || !p.Geslict || laeuft) return;
            Filament sorte; if (!Abschluss.Dialog(FindForm(), bib, lager, p, gut, out sorte)) return;
            if (gut) projekte.Remove(p);   // bei einem Fehldruck bleibt das Projekt fuer den naechsten Versuch
            Merken(); bib.Speichern(); lager.HistorieMelden();
            if (Gebucht != null) Gebucht(p, sorte, gut);
            Aktualisieren();
        }

        void Verwerfen()
        {
            var p = Gewaehlt(); if (p == null || laeuft) return;
            if (p.Geslict && MessageBox.Show(this, "„" + p.Titel + "“ aus der Liste nehmen?\n\nEs wird nichts gebucht, der Auftrag bleibt in der Warteschlange.", Programm.Anzeige, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            projekte.Remove(p); Merken(); fuellt = true; ProjekteFuellen(); fuellt = false; Knoepfe();
        }

        void AngebotWaehlen()
        {
            var m = new ContextMenuStrip();
            foreach (var a in AngebotSpeicher.Alle().Where(x => x.Status == "angenommen").OrderByDescending(x => x.Datum).Take(15))
            {
                var pos = (a.Posten ?? new List<AngebotPosten>()).Where(x => !string.IsNullOrEmpty(x.Datei) && !x.Versand).ToList(); if (pos.Count == 0) continue;
                string kunde = ((a.Kunde ?? "").Split('\n')[0]).Trim();
                m.Items.Add(a.Nr + (kunde.Length > 0 ? " · " + kunde.Replace("&", "&&") : "") + " · " + pos.Count + (pos.Count == 1 ? " Modell" : " Modelle"), null, (s, e) => Uebernehmen(pos));
            }
            if (m.Items.Count == 0) m.Items.Add(new ToolStripMenuItem("Kein angenommenes Angebot mit Modellen") { Enabled = false });
            m.Show(bAng, new Point(0, bAng.Height));
        }

        void Uebernehmen(List<AngebotPosten> pos)
        {
            int fehlt = 0;
            foreach (var p in pos)
            {
                Eintrag e; lock (bib.Sperre) e = bib.Eintraege.FirstOrDefault(x => string.Equals(x.Datei, p.Datei, StringComparison.OrdinalIgnoreCase));
                if (e == null) { fehlt++; continue; }
                int n = Preis.Drucke(e, Math.Max(1, p.Menge));
                var v = lager.Warteschlange.FirstOrDefault(x => string.Equals(x.Datei, e.Datei, StringComparison.OrdinalIgnoreCase));
                if (v != null) v.Stueck += n; else lager.Warteschlange.Add(new Vormerkung { Datei = e.Datei, Stueck = n, Hinzu = DateTime.Now });
            }
            lager.Speichern(); Aktualisieren();
            if (fehlt > 0) MessageBox.Show(this, fehlt + " Modell(e) aus dem Angebot sind nicht mehr in der Sammlung.", Programm.Anzeige);
        }

        void Ui(Action a) { try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch (Exception) { } }
        void Im(Action arbeit, Action danach)
        {
            var th = new Thread(() => { try { arbeit(); } finally { Ui(danach); } }); th.IsBackground = true; th.Start();
        }
    }

    // Zeigt je Drucker die geladenen Filamente
    public class FilamentTafel : Control
    {
        SlicerDaten d; string fehler; bool ok;
        public bool Bestaetigt { set { if (ok != value) { ok = value; Invalidate(); } } }
        public FilamentTafel() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true); BackColor = Design.Grund; }
        public void Setzen(SlicerDaten daten, string f) { d = daten; fehler = f; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            var fl = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Design.FuelleRund(g, r, 12, Design.Flaeche, ok ? Design.Gruen : Design.Rand);
            if (d == null)
            {
                TextRenderer.DrawText(g, "Geladene Filamente unbekannt", Design.Fett(11f), new Rectangle(18, 16, Width - 36, 24), Design.Orange, fl);
                TextRenderer.DrawText(g, fehler ?? "", Design.Schrift(9.5f), new Rectangle(18, 44, Width - 36, 60), Design.Text, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak); return;
            }
            bool alt = (DateTime.Now - d.Stand).TotalHours > 12;
            string s = "Vom Slicer zuletzt gespeichert " + (d.Stand.Date == DateTime.Today ? "heute " : "am " + d.Stand.ToString("dd.MM. ")) + d.Stand.ToString("HH:mm") + ". Gewechselt? Im Slicer die Filamente abgleichen, dann „Neu einlesen“.";
            TextRenderer.DrawText(g, s, Design.Schrift(9f), new Rectangle(18, Height - 26, Width - 36, 18), alt ? Design.Orange : Design.Leise, fl);
            // Breite nach Anzahl der Filamente verteilen
            int ges = d.Drucker.Sum(x => Math.Max(2, x.Filamente.Count)), x0 = 18, platz = Width - 36 - 24 * (d.Drucker.Count - 1);
            foreach (var p in d.Drucker)
            {
                int b = platz * Math.Max(2, p.Filamente.Count) / ges;
                TextRenderer.DrawText(g, p.Name, Design.Fett(11f), new Rectangle(x0 - 3, 10, b, 22), Design.Text, fl);
                if (p.Filamente.Any(f => f.Platz.Length == 0 || f.Preset.Contains(" template")))
                    TextRenderer.DrawText(g, "⚠ nicht abgeglichen", Design.Schrift(9f), new Rectangle(x0 + TextRenderer.MeasureText(p.Name, Design.Fett(11f)).Width, 12, Math.Max(10, b - 90), 20), Design.Orange, fl);
                int fb = Math.Min(150, b / Math.Max(1, p.Filamente.Count)), i = 0;
                foreach (var f in p.Filamente)
                {
                    int x = x0 + i++ * fb; var c = new Rectangle(x, 44, 26, 26);
                    using (var br = new SolidBrush(Farben.Wert(f.Farbe))) g.FillEllipse(br, c);
                    using (var pen = new Pen(Design.RandStark)) g.DrawEllipse(pen, c);
                    TextRenderer.DrawText(g, f.Platz.Length > 0 ? f.Platz : "Filament " + f.Nummer, Design.Schrift(8.5f), new Rectangle(x + 30, 47, fb - 34, 20), Design.Leise, fl);
                    TextRenderer.DrawText(g, f.Material, Design.Fett(9.5f), new Rectangle(x - 3, 76, fb - 6, 20), Design.Text, fl);
                    TextRenderer.DrawText(g, f.FarbName, Design.Schrift(9f), new Rectangle(x - 3, 95, fb - 6, 18), Design.Text, fl);
                }
                x0 += b + 24;
                if (p != d.Drucker.Last()) using (var pen = new Pen(Design.Rand)) g.DrawLine(pen, x0 - 13, 14, x0 - 13, Height - 36);
            }
        }
    }
}
