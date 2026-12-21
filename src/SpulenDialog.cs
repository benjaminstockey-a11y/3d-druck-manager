using System;
using System.Drawing;
using System.Windows.Forms;

namespace DruckManager
{
    // Frage "volle Rolle oder angebrochen (gewogen)?"
    // Rueckgabe: -1 = abgebrochen, 0 = volle Rolle, >0 = gewogenes Gewicht MIT Spule (g)
    public static class SpulenDialog
    {
        public static double Fragen(IWin32Window owner, string titel, string info, double leer, double inhalt, double vorschlag = 0)
        {
            if (leer <= 0) leer = Filament.StandardLeerspule;
            if (inhalt <= 0) inhalt = 1000;
            using (var d = new Form { Text = "Volle Rolle oder Rest?", Width = 540, Height = 310, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
                MinimizeBox = false, MaximizeBox = false, Font = Design.Schrift(10f), BackColor = Design.Flaeche, TopMost = true, ShowInTaskbar = false })
            {
                var l1 = new Label { Left = 18, Top = 16, Width = 490, Height = 28, UseMnemonic = false, Font = Design.Fett(12f), ForeColor = Design.Text, Text = titel };
                var l2 = new Label { Left = 18, Top = 48, Width = 490, Height = 40, UseMnemonic = false, ForeColor = Design.Leise, Text = info };
                var rVoll = new RadioButton { Left = 22, Top = 94, Width = 470, Text = "Volle Rolle (ungeöffnet)", Checked = vorschlag <= 0 };
                var rTeil = new RadioButton { Left = 22, Top = 126, Width = 300, Text = "Angebrochen – gewogen mit Spule:", Checked = vorschlag > 0 };
                var n = new NumericUpDown { Left = 326, Top = 124, Width = 90, Minimum = 0, Maximum = 5000, DecimalPlaces = 0, TextAlign = HorizontalAlignment.Right,
                    Value = (decimal)Math.Min(5000, Math.Max(0, vorschlag > 0 ? vorschlag : leer + inhalt / 2)) };
                var lg = new Label { Left = 422, Top = 127, Width = 30, Text = "g" };
                var l3 = new Label { Left = 40, Top = 156, Width = 470, Height = 20, ForeColor = Design.Leise, Font = Design.Schrift(8.75f) };
                Action rechne = () => l3.Text = "→ " + Fmt.Gramm(Math.Max(0, (double)n.Value - leer)) + " Filament (leere Spule " + Fmt.Gramm(leer) + " abgezogen)";
                n.ValueChanged += (s, a) => { rTeil.Checked = true; rechne(); };
                n.Enter += (s, a) => rTeil.Checked = true;
                rechne();
                var ok = new Button { Text = "Weiter", Left = 274, Top = 208, Width = 110, Height = 34, DialogResult = DialogResult.OK };
                var ab = new Button { Text = "Abbrechen", Left = 390, Top = 208, Width = 120, Height = 34, DialogResult = DialogResult.Cancel };
                Design.Knopf(ok, true); Design.Knopf(ab, false);
                d.Controls.AddRange(new Control[] { l1, l2, rVoll, rTeil, n, lg, l3, ok, ab });
                d.AcceptButton = ok; d.CancelButton = ab;
                var erg = owner != null ? d.ShowDialog(owner) : d.ShowDialog();
                if (erg != DialogResult.OK) return -1;
                if (rVoll.Checked) return 0;
                return Math.Max(1, (double)n.Value);
            }
        }
    }
}
