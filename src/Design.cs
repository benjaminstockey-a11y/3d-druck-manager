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

        // Knopf mit abgerundeten Ecken (selbst gezeichnet)
        class KnopfZustand { public bool Ueber, Gedrueckt, Haupt; }
        static readonly System.Collections.Generic.Dictionary<Button, KnopfZustand> knopfZustand = new System.Collections.Generic.Dictionary<Button, KnopfZustand>();

        public static void Knopf(Button b, bool haupt)
        {
            KnopfAlt(b, haupt);
            KnopfZustand z;
            if (knopfZustand.TryGetValue(b, out z)) { z.Haupt = haupt; b.Invalidate(); return; }
            z = new KnopfZustand { Haupt = haupt };
            knopfZustand[b] = z;
            b.MouseEnter += (s, e) => { z.Ueber = true; b.Invalidate(); };
            b.MouseLeave += (s, e) => { z.Ueber = false; z.Gedrueckt = false; b.Invalidate(); };
            b.MouseDown += (s, e) => { z.Gedrueckt = true; b.Invalidate(); };
            b.MouseUp += (s, e) => { z.Gedrueckt = false; b.Invalidate(); };
            b.Disposed += (s, e) => knopfZustand.Remove(b);
            b.Paint += (s, e) =>
            {
                var g = e.Graphics;
                Color hinter = b.Parent != null ? b.Parent.BackColor : Grund;
                if (hinter.A < 255) hinter = Flaeche;
                g.Clear(hinter);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new Rectangle(0, 0, b.Width - 1, b.Height - 1);
                Color f;
                if (!b.Enabled) f = GrauHell;
                else if (z.Haupt) f = z.Gedrueckt || z.Ueber ? AkzentHover : Akzent;
                else f = z.Gedrueckt ? Rand : z.Ueber ? GrauHell : Flaeche;
                FuelleRund(g, r, Math.Min(10, b.Height / 2), f, z.Haupt ? (Color?)null : RandStark);
                TextRenderer.DrawText(g, b.Text, b.Font, r, !b.Enabled ? Leise : z.Haupt ? Color.White : Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | (b.UseMnemonic ? 0 : TextFormatFlags.NoPrefix));
            };
            b.Invalidate();
        }

        static void KnopfAlt(Button b, bool haupt)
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

    // Logo: zuerst %APPDATA%\3D-Druck-Manager\logo.png (falls vorhanden), sonst das eingebaute
    public static class Logo
    {
        static Image logo; static bool geladen;
        public static Image Bild
        {
            get
            {
                if (geladen) return logo;
                geladen = true;
                try
                {
                    string eigen = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3D-Druck-Manager", "logo.png");
                    if (System.IO.File.Exists(eigen)) { using (var fs = System.IO.File.OpenRead(eigen)) logo = new Bitmap(Image.FromStream(fs)); return logo; }
                    var st = typeof(Logo).Assembly.GetManifestResourceStream("DruckManager.logo.png");
                    if (st != null) using (st) logo = new Bitmap(Image.FromStream(st));
                }
                catch (Exception) { logo = null; }
                return logo;
            }
        }

        // blasses Wasserzeichen in passender Groesse (wird gecacht)
        static Bitmap wz; static Size wzFuer;
        public static Bitmap Wasserzeichen(Size flaeche)
        {
            var l = Bild; if (l == null || flaeche.Width < 50 || flaeche.Height < 50) return null;
            double f = Math.Min(flaeche.Width * 0.62 / l.Width, flaeche.Height * 0.62 / l.Height);
            var ziel = new Size(Math.Max(1, (int)(l.Width * f)), Math.Max(1, (int)(l.Height * f)));
            if (wz != null && wzFuer == ziel) return wz;
            var b = new Bitmap(ziel.Width, ziel.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(b))
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                var cm = new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.07f };
                ia.SetColorMatrix(cm);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(l, new Rectangle(Point.Empty, ziel), 0, 0, l.Width, l.Height, GraphicsUnit.Pixel, ia);
            }
            if (wz != null) wz.Dispose();
            wz = b; wzFuer = ziel; return wz;
        }
    }

    // weisse Karte mit runden Ecken auf dem grauen Grund; Inhalt sitzt im Padding
    public class RundPanel : Panel
    {
        public int Radius = 14;
        public Color Karte = Design.Flaeche;
        public RundPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Design.Grund; Padding = new Padding(10);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Design.FuelleRund(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1), Radius, Karte, Design.Rand);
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
            using (var p = new Pen(Design.KopfHover))
            {
                if (e.Vertical) { int x = e.Item.Width / 2; e.Graphics.DrawLine(p, x, 6, x, e.Item.Height - 6); }
                else { int y = e.Item.Height / 2; e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y); }
            }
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
            else if (b != null && b.Tag as string == "schliessen")
            { if (e.Item.Selected || e.Item.Pressed) using (var br = new SolidBrush(Color.FromArgb(220, 38, 38))) e.Graphics.FillRectangle(br, 0, 0, e.Item.Width, e.Item.Height); }
            else if (b != null && b.Tag as string == "fenster")
            { if (e.Item.Selected || e.Item.Pressed) using (var br = new SolidBrush(Design.KopfHover)) e.Graphics.FillRectangle(br, 0, 0, e.Item.Width, e.Item.Height); }
            else if (b != null && b.Tag as string == "akzent")
                Design.FuelleRund(e.Graphics, r, 6, e.Item.Selected ? Color.FromArgb(22, 101, 52) : Design.Gruen, null);
            else if (e.Item.Selected || e.Item.Pressed)
                Design.FuelleRund(e.Graphics, r, 6, Design.KopfHover, null);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (e.Item.Owner is ToolStripDropDown)
                Design.FuelleRund(e.Graphics, new Rectangle(4, 1, e.Item.Width - 8, e.Item.Height - 2), 6, Design.KopfHover, null);
            else
                Design.FuelleRund(e.Graphics, new Rectangle(0, 2, e.Item.Width - 1, e.Item.Height - 5), 6, Design.KopfHover, null);
        }
        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Design.FuelleRund(e.Graphics, new Rectangle(0, 2, e.Item.Width - 1, e.Item.Height - 5), 6, Design.KopfHover, null);
        }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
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
