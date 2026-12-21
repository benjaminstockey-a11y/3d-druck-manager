using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DruckManager
{
    public class Kennzahl
    {
        public string Titel, Wert, Unter; public Color Farbe;
        public Kennzahl(string titel, string wert, string unter, Color farbe) { Titel = titel; Wert = wert; Unter = unter; Farbe = farbe; }
    }

    // kleine weisse Karte: Beschriftung, grosse Zahl, darunter ein Hinweis; farbiger Streifen links
    public class KennzahlKarte : Control
    {
        Kennzahl k = new Kennzahl("", "", null, Design.Akzent);
        public KennzahlKarte()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Design.Grund;
        }
        public void Setzen(Kennzahl n)
        {
            if (n.Titel == k.Titel && n.Wert == k.Wert && n.Unter == k.Unter && n.Farbe == k.Farbe) return;
            k = n; Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Design.FuelleRund(g, r, 12, Design.Flaeche, Design.Rand);
            using (var p = Design.Rund(new Rectangle(0, 0, 8, Height - 1), 4))
            using (var clip = Design.Rund(r, 12))
            {
                var alt = g.Clip; g.SetClip(clip);
                using (var b = new SolidBrush(k.Farbe)) g.FillRectangle(b, 0, 0, 4, Height);
                g.Clip = alt;
            }
            var fl = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, k.Titel.ToUpperInvariant(), Design.Fett(7.75f), new Rectangle(16, 9, Width - 24, 16), Design.Leise, fl);
            TextRenderer.DrawText(g, k.Wert, Design.Fett(16f), new Rectangle(14, 24, Width - 22, 30), k.Farbe == Design.Akzent ? Design.Text : k.Farbe, fl);
            if (!string.IsNullOrEmpty(k.Unter))
                TextRenderer.DrawText(g, k.Unter, Design.Schrift(8.25f), new Rectangle(16, Height - 22, Width - 24, 16), Design.Leise, fl);
        }
    }

    // Farbnamen vom Etikett -> Farbpunkt in der Tabelle (auch "Perlschwarz", "Shiny Gold", "Schwarz/Rot")
    public static class Farbmuster
    {
        static readonly string[] namen =
        {
            "schwarz","black","weiss","weiß","white","grau","gray","grey","silber","silver","rot","red","blau","blue","navy",
            "gruen","grün","green","oliv","gelb","yellow","orange","lila","violett","purple","violet","rosa","pink","magenta",
            "braun","brown","beige","haut","gold","bronze","kupfer","copper","tuerkis","türkis","turquoise","cyan","holz","wood",
            "klar","transparent","clear","natur","natural"
        };
        static readonly Color[] farben =
        {
            C(31,41,55),C(31,41,55),C(255,255,255),C(255,255,255),C(255,255,255),C(156,163,175),C(156,163,175),C(156,163,175),C(203,213,225),C(203,213,225),
            C(220,38,38),C(220,38,38),C(37,99,235),C(37,99,235),C(30,58,138),
            C(22,163,74),C(22,163,74),C(22,163,74),C(101,118,52),C(250,204,21),C(250,204,21),C(249,115,22),C(139,92,246),C(139,92,246),C(139,92,246),C(139,92,246),
            C(244,114,182),C(244,114,182),C(217,70,239),
            C(146,64,14),C(146,64,14),C(231,215,181),C(234,192,155),C(212,175,55),C(205,127,50),C(184,115,51),C(184,115,51),C(20,184,166),C(20,184,166),C(20,184,166),C(34,211,238),
            C(180,130,80),C(180,130,80),
            C(226,232,240),C(226,232,240),C(226,232,240),C(240,230,210),C(240,230,210)
        };
        static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        public static List<Color> Erkennen(string text)
        {
            var l = new List<Color>();
            string t = (text ?? "").ToLowerInvariant();
            foreach (var teil in t.Split(new[] { '/', ',', '+', '&', '-' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // im Teil die erste (laengste) bekannte Farbe suchen
                int best = -1, bestLaenge = 0;
                for (int i = 0; i < namen.Length; i++)
                    if (teil.Contains(namen[i]) && namen[i].Length > bestLaenge) { best = i; bestLaenge = namen[i].Length; }
                if (best >= 0) { if (!l.Contains(farben[best])) l.Add(farben[best]); }
            }
            if (l.Count == 0)
            {
                // "Schwarz Rot" ohne Trenner: alle Woerter einzeln
                foreach (var w in t.Split(' '))
                    for (int i = 0; i < namen.Length; i++) if (w.Contains(namen[i]) && !l.Contains(farben[i])) { l.Add(farben[i]); break; }
            }
            if (l.Count > 3) l = l.GetRange(0, 3);
            return l;
        }
    }
}
