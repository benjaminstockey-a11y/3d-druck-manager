using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DruckManager
{
    // Einheitliche Farben, Schriften und Zeichenhilfen fuer die Oberflaeche
    public static class Design
    {
        public static readonly Color Kopf = Color.FromArgb(15, 23, 42);          // Kopfleiste
        public static readonly Color KopfHover = Color.FromArgb(39, 50, 72);
        public static readonly Color KopfText = Color.FromArgb(226, 232, 240);
        public static readonly Color KopfLeise = Color.FromArgb(148, 163, 184);
        public static readonly Color Akzent = Color.FromArgb(37, 99, 235);
        public static readonly Color AkzentHover = Color.FromArgb(29, 78, 216);
        public static readonly Color AkzentHell = Color.FromArgb(239, 246, 255);
        public static readonly Color Grund = Color.FromArgb(241, 245, 249);        // Fensterhintergrund
        public static readonly Color Flaeche = Color.White;
        public static readonly Color Rand = Color.FromArgb(226, 232, 240);
        public static readonly Color RandStark = Color.FromArgb(203, 213, 225);
        public static readonly Color Text = Color.FromArgb(15, 23, 42);
        public static readonly Color Leise = Color.FromArgb(100, 116, 139);
        public static readonly Color Gruen = Color.FromArgb(21, 128, 61);
        public static readonly Color GruenHell = Color.FromArgb(220, 252, 231);
        public static readonly Color Orange = Color.FromArgb(180, 83, 9);
        public static readonly Color OrangeHell = Color.FromArgb(254, 243, 199);
        public static readonly Color GrauHell = Color.FromArgb(241, 245, 249);

        static readonly System.Collections.Generic.Dictionary<string, Font> schriften = new System.Collections.Generic.Dictionary<string, Font>();
        static Font Hole(string name, float g)
        {
            string k = name + "|" + g;
            lock (schriften)
            {
                Font f;
                if (!schriften.TryGetValue(k, out f)) { f = new Font(name, g); schriften[k] = f; }
                return f;
            }
        }
        public static Font Schrift(float g) { return Hole("Segoe UI", g); }
        public static Font Fett(float g) { return Hole("Segoe UI Semibold", g); }

        public static GraphicsPath Rund(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FuelleRund(Graphics g, Rectangle r, int radius, Color fuell, Color? rand)
        {
            using (var p = Rund(r, radius))
            {
                using (var b = new SolidBrush(fuell)) g.FillPath(b, p);
                if (rand.HasValue) using (var pen = new Pen(rand.Value)) g.DrawPath(pen, p);
            }
        }

        // kleine Plakette (z. B. Preis, Anzahl); gibt die Breite zurueck
        public static int Plakette(Graphics g, string text, Font f, int x, int y, Color hinter, Color schrift, bool rechtsbuendig)
        {
            var sz = TextRenderer.MeasureText(g, text, f, Size.Empty, TextFormatFlags.NoPadding);
            int w = sz.Width + 12, h = sz.Height + 4;
            var r = new Rectangle(rechtsbuendig ? x - w : x, y, w, h);
            FuelleRund(g, r, h / 2, hinter, null);
            TextRenderer.DrawText(g, text, f, r, schrift, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            return w;
        }

        public static void Knopf(Button b, bool haupt)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            b.Font = haupt ? Fett(9.5f) : Schrift(9.5f);
            b.BackColor = haupt ? Akzent : Flaeche;
            b.ForeColor = haupt ? Color.White : Text;
            b.FlatAppearance.BorderSize = haupt ? 0 : 1;
            b.FlatAppearance.BorderColor = RandStark;
            b.FlatAppearance.MouseOverBackColor = haupt ? AkzentHover : GrauHell;
            b.FlatAppearance.MouseDownBackColor = haupt ? AkzentHover : Rand;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

        // grauer Platzhaltertext in einem Textfeld
        public static void Platzhalter(TextBox tb, string text)
        {
            EventHandler setzen = (s, a) => { try { SendMessage(tb.Handle, 0x1501, (IntPtr)1, text); } catch (Exception) { } };
            if (tb.IsHandleCreated) setzen(tb, EventArgs.Empty); else tb.HandleCreated += setzen;
        }

        // Abstand der Kacheln in der Dateiansicht
        public static void KachelAbstand(ListView lv, int b, int h)
        {
            try { SendMessage(lv.Handle, 0x1000 + 53, IntPtr.Zero, (IntPtr)((h << 16) | (b & 0xFFFF))); } catch (Exception) { }
        }
    }

    // flache, dunkle Kopfleiste mit runden Hover-Flaechen
    public class KopfRenderer : ToolStripProfessionalRenderer
    {
        public KopfRenderer() { RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Design.Kopf)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int x = e.Item.Width / 2;
            using (var p = new Pen(Design.KopfHover)) e.Graphics.DrawLine(p, x, 6, x, e.Item.Height - 6);
        }
        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var b = e.Item as ToolStripButton;
            var r = new Rectangle(0, 2, e.Item.Width - 1, e.Item.Height - 5);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (b != null && b.Tag as string == "aktiv")
            {
                Design.FuelleRund(e.Graphics, r, 6, Design.KopfHover, null);
                using (var br = new SolidBrush(Design.Akzent)) e.Graphics.FillRectangle(br, 10, e.Item.Height - 4, e.Item.Width - 20, 2);
            }
            else if (b != null && b.Tag as string == "akzent")
                Design.FuelleRund(e.Graphics, r, 6, e.Item.Selected ? Color.FromArgb(22, 101, 52) : Design.Gruen, null);
            else if (e.Item.Selected || e.Item.Pressed)
                Design.FuelleRund(e.Graphics, r, 6, Design.KopfHover, null);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.ForeColor;
            base.OnRenderItemText(e);
        }
    }

    // helle Statusleiste unten
    public class FussRenderer : ToolStripProfessionalRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Design.Flaeche)) e.Graphics.FillRectangle(b, e.AffectedBounds);
            using (var p = new Pen(Design.Rand)) e.Graphics.DrawLine(p, 0, 0, e.AffectedBounds.Width, 0);
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }
    }
}
