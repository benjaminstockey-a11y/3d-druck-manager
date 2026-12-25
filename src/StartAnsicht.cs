using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DruckManager
{
    // Startseite wie in der Service-Mappe: grosse Kacheln, dahinter das Logo als Wasserzeichen
    public class StartAnsicht : Panel
    {
        public readonly Kachel Modelle, Filament, Teile;
        public readonly Kachel Downloads, Sammlung, Einstellungen, Warteschlange, Historie, Wartung, Angebote, Rechnungen, Anfragen, Assistent;
        readonly Label titel, unter;

        public StartAnsicht()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Design.Grund;
            titel = new Label { Text = "Übersicht", Font = Design.Fett(20f), ForeColor = Design.Text, AutoSize = true, BackColor = Color.Transparent, UseMnemonic = false };
            unter = new Label { Text = "Wähle einen Bereich", Font = Design.Schrift(10.5f), ForeColor = Design.Leise, AutoSize = true, BackColor = Color.Transparent, UseMnemonic = false };
            Modelle = new Kachel("▦", "Modelle", "3D-Dateien, Projekte und Preise", true);
            Filament = new Kachel("🧵", "Filament", "Rollen, Bestand und Nachbestellen", true);
            Teile = new Kachel("🔧", "Ersatzteile & Zubehör", "Kobra X, Kobra 3 V2, Schrauben, NFC-Chips …", true);
            Warteschlange = new Kachel("📋", "Druck-Warteschlange", "Vorgemerkte Drucke, Zeit und Kosten", false);
            Historie = new Kachel("📈", "Historie & Statistik", "Was wann gedruckt wurde", false);
            Wartung = new Kachel("🛠", "Wartung", "Düse, Riemen, Schmieren – nach Druckstunden", false);
            Anfragen = new Kachel("📥", "Anfragen", "Von deiner QR-Seite, antworten", false);
            Angebote = new Kachel("📄", "Angebote", "Erstellen, bearbeiten, Status", false);
            Rechnungen = new Kachel("🧾", "Rechnungen", "Aus Angeboten, bezahlt, überfällig", false);
            Downloads = new Kachel("⟳", "Downloads prüfen", "Neue 3D-Dateien übernehmen", false);
            Sammlung = new Kachel("📁", "Sammlung öffnen", "Ordner im Explorer zeigen", false);
            Einstellungen = new Kachel("⚙", "Einstellungen", "Ordner, Slicer, Preise, Updates", false);
            Assistent = new Kachel("✨", "Assistent", "Aufträge für den Slicer vorbereiten", false);
            Controls.Add(titel); Controls.Add(unter);
            foreach (var k in Alle()) Controls.Add(k);
        }

        IEnumerable<Kachel> Alle() { return new[] { Modelle, Filament, Teile, Warteschlange, Historie, Wartung, Anfragen, Angebote, Rechnungen, Downloads, Sammlung, Einstellungen, Assistent }; }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (titel == null) return;
            int breite = Math.Min(1180, ClientSize.Width - 80);
            int x0 = (ClientSize.Width - breite) / 2;
            int abst = 18;
            int y = Math.Max(24, ClientSize.Height / 2 - 270);
            titel.Location = new Point(x0, y);
            unter.Location = new Point(x0 + 2, y + 44);
            y += 86;
            int spalten = breite < 700 ? 1 : 3;
            int kb = (breite - abst * (spalten - 1)) / spalten;
            // Assistent rechts neben der Ueberschrift
            if (spalten == 1) { Assistent.Bounds = new Rectangle(x0, y, kb, 84); y += 84 + abst; }
            else Assistent.Bounds = new Rectangle(x0 + 2 * (kb + abst), y - 92, kb, 84);
            var gross = new[] { Modelle, Filament, Teile };
            for (int i = 0; i < gross.Length; i++)
            {
                int sp = i % spalten, ze = i / spalten;
                gross[i].Bounds = new Rectangle(x0 + sp * (kb + abst), y + ze * (176 + abst), kb, 176);
            }
            y += ((gross.Length + spalten - 1) / spalten) * (176 + abst) + 8;
            var klein = new[] { Anfragen, Angebote, Rechnungen, Warteschlange, Historie, Wartung, Downloads, Sammlung, Einstellungen };
            int sk = spalten == 1 ? 1 : 3, kk = (breite - abst * (sk - 1)) / sk;
            for (int i = 0; i < klein.Length; i++)
            {
                int sp = i % sk, ze = i / sk;
                klein[i].Bounds = new Rectangle(x0 + sp * (kk + abst), y + ze * (84 + abst), kk, 84);
            }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            var l = Logo.Bild;
            if (l == null) return;
            // grosses, blasses Logo mittig hinter den Kacheln
            double f = Math.Min(ClientSize.Width * 0.8 / l.Width, ClientSize.Height * 0.8 / l.Height);
            int w = (int)(l.Width * f), h = (int)(l.Height * f);
            var r = new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.10f });
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(l, r, 0, 0, l.Width, l.Height, GraphicsUnit.Pixel, ia);
            }
        }
    }

    // einzelne Kachel: Symbol in hellem Feld, Titel, kurze Beschreibung, darunter eine Zahl-Zeile
    public class Kachel : Control
    {
        readonly string symbol, titel, text; readonly bool gross;
        string info = "", warnung = "";
        bool ueber;

        public Kachel(string symbol, string titel, string text, bool gross)
        {
            this.symbol = symbol; this.titel = titel; this.text = text; this.gross = gross;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            AccessibleName = titel; AccessibleRole = AccessibleRole.PushButton;
        }

        public void Info(string zeile, string warn)
        {
            zeile = zeile ?? ""; warn = warn ?? "";
            if (zeile == info && warn == warnung) return;
            info = zeile; warnung = warn; Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { ueber = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { ueber = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int lift = ueber ? 2 : 0;
            var karte = new Rectangle(1, 3 - lift, Width - 3, Height - 7);
            // Schatten
            var sch = karte; sch.Offset(0, ueber ? 5 : 3);
            using (var b = new SolidBrush(Color.FromArgb(ueber ? 30 : 16, 15, 23, 42))) using (var p = Design.Rund(sch, 16)) g.FillPath(b, p);
            Design.FuelleRund(g, karte, 16, Design.Flaeche, ueber ? Design.Akzent : Design.Rand);
            if (ueber) using (var pen = new Pen(Design.Akzent, 1.5f)) using (var p = Design.Rund(karte, 16)) g.DrawPath(pen, p);

            int pad = gross ? 22 : 16, ic = gross ? 54 : 44;
            var icon = new Rectangle(karte.X + pad, karte.Y + (gross ? pad : (karte.Height - ic) / 2), ic, ic);
            Design.FuelleRund(g, icon, 12, Design.AkzentHell, null);
            using (var f = new Font("Segoe UI Emoji", gross ? 20f : 16f))
                TextRenderer.DrawText(g, symbol, f, icon, Design.Akzent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            var fl = TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
            if (gross)
            {
                int y = icon.Bottom + 14;
                TextRenderer.DrawText(g, titel, Design.Fett(14f), new Rectangle(karte.X + pad, y, karte.Width - 2 * pad, 28), Design.Text, fl);
                TextRenderer.DrawText(g, text, Design.Schrift(9.75f), new Rectangle(karte.X + pad, y + 28, karte.Width - 2 * pad, 22), Design.Leise, fl);
                // rechts oben: Zahlen bzw. Warnung als Plakette
                int rx = karte.Right - pad;
                int py = karte.Y + pad + 4;
                if (warnung.Length > 0) rx -= Design.Plakette(g, warnung, Design.Fett(8.5f), rx, py, Design.OrangeHell, Design.Orange, true) + 6;
                if (info.Length > 0) Design.Plakette(g, info, Design.Fett(8.5f), rx, py, Design.GrauHell, Design.Leise, true);
                TextRenderer.DrawText(g, "Öffnen  →", Design.Fett(9f), new Rectangle(karte.X + pad, karte.Bottom - 30, karte.Width - 2 * pad, 20), ueber ? Design.Akzent : Design.RandStark, fl);
            }
            else
            {
                int x = icon.Right + 14;
                TextRenderer.DrawText(g, titel, Design.Fett(11f), new Rectangle(x, karte.Y + karte.Height / 2 - 22, karte.Right - x - pad, 24), Design.Text, fl);
                TextRenderer.DrawText(g, text, Design.Schrift(9f), new Rectangle(x, karte.Y + karte.Height / 2 + 1, karte.Right - x - pad, 20), Design.Leise, fl);
                int rx = karte.Right - pad, py = karte.Y + 10;
                if (warnung.Length > 0) rx -= Design.Plakette(g, warnung, Design.Fett(8f), rx, py, Design.OrangeHell, Design.Orange, true) + 6;
                else if (info.Length > 0) Design.Plakette(g, info, Design.Fett(8f), rx, py, Design.GrauHell, Design.Leise, true);
            }
        }
    }
}
