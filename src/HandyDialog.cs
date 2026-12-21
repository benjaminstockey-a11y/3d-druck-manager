using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace DruckManager
{
    // „📱 Mit dem Handy“: QR-Code anzeigen, Fotos vom Handy kommen ueber den eigenen Google-Server,
    // Google liest das Etikett, die Sorte wird sofort eingetragen (wie die Typenschilder in der Service-Mappe).
    public class HandyDialog : Form
    {
        readonly Lager lager;
        readonly PictureBox qr;
        readonly Label status;
        readonly ListBox liste;
        readonly Timer timer;
        string token;
        int gelesen;
        bool holt;
        DateTime bis;
        // letzte Spule dieser Sitzung: fehlt etwas, wird das naechste passende Foto (z. B. andere Seite des Etiketts) dazugenommen
        Filament offen; string offenText = ""; bool offenNeu; DateTime offenZeit;

        public HandyDialog(Lager l)
        {
            lager = l;
            Text = "Filament mit dem Handy erfassen";
            Font = Design.Schrift(9.5f); BackColor = Design.Flaeche;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(720, 430);

            qr = new PictureBox { Left = 20, Top = 20, Width = 300, Height = 300, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Design.GrauHell };
            var titel = new Label { Left = 340, Top = 20, Width = 360, Height = 26, Text = "QR-Code mit dem Handy scannen", Font = Design.Fett(12f), ForeColor = Design.Text };
            var hinweis = new Label
            {
                Left = 340, Top = 50, Width = 360, Height = 96, ForeColor = Design.Leise,
                Text = "Dann das Etikett der Spule fotografieren – gerade, scharf und ohne Spiegelung. Google liest Hersteller, Material, Farbe und Gewicht, die Rolle wird sofort im Bestand eingetragen.\nMehrere Spulen nacheinander gehen mit demselben QR-Code (30 Minuten gültig). Fotos von verschiedenen Seiten derselben Spule werden zusammengeführt."
            };
            status = new Label { Left = 340, Top = 150, Width = 360, Height = 22, Font = Design.Fett(9.5f), ForeColor = Design.Akzent, Text = "QR-Code wird erstellt …" };
            var lt = new Label { Left = 340, Top = 178, Width = 360, Height = 20, Text = "ERKANNT", Font = Design.Fett(8.5f), ForeColor = Design.Leise };
            liste = new ListBox { Left = 340, Top = 200, Width = 360, Height = 160, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, HorizontalScrollbar = true };
            var fertig = new Button { Text = "Fertig", Left = 600, Top = 378, Width = 100, Height = 32, DialogResult = DialogResult.OK };
            Design.Knopf(fertig, true);
            Controls.AddRange(new Control[] { qr, titel, hinweis, status, lt, liste, fertig });
            AcceptButton = fertig; CancelButton = fertig;

            timer = new Timer { Interval = 2500 };
            timer.Tick += (s, a) => Abholen();
            Shown += (s, a) => Starten();
            FormClosed += (s, a) =>
            {
                timer.Stop();
                string t = token;
                if (t != null) new System.Threading.Thread(() => { try { lager.Server("ende", new Dictionary<string, object> { { "token", t } }); } catch (Exception) { } }) { IsBackground = true }.Start();
            };
        }

        void Starten()
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    var r = lager.Server("start", null);
                    string tok = r["token"] as string;
                    var bild = Image.FromStream(new MemoryStream(Convert.FromBase64String(r["qr"] as string)));
                    int min = r.ContainsKey("minuten") ? Convert.ToInt32(r["minuten"]) : 30;
                    BeginInvoke(new Action(() =>
                    {
                        token = tok; qr.Image = bild; bis = DateTime.Now.AddMinutes(min);
                        status.Text = "Warte auf Fotos vom Handy …";
                        timer.Start();
                    }));
                }
                catch (Exception ex)
                {
                    try { BeginInvoke(new Action(() => { status.ForeColor = Design.Orange; status.Text = "Fehler: " + ex.Message; })); } catch (Exception) { }
                }
            });
            t.IsBackground = true; t.Start();
        }

        // laeuft im Hintergrund-Thread (nacheinander, nie gleichzeitig)
        string Eintragen(string text)
        {
            double gramm;
            if (Lager.IstWaage(text, out gramm))
            {
                Filament sw;
                string mw = lager.WaageEintragen(gramm, out sw);
                if (sw != null) { offen = sw; offenZeit = DateTime.Now; }
                return mw;
            }
            var erk = Etikett.Auswerten(text);
            if (offen != null && (DateTime.Now - offenZeit).TotalMinutes < 3)
            {
                var alt = Etikett.Auswerten(offenText);
                if ((!alt.Vollstaendig || !erk.Vollstaendig) && alt.PasstZu(erk))
                {
                    // dieselbe Spule: vorige Eintragung zuruecknehmen und beide Fotos zusammen auswerten
                    double vorher = lager.LetzteAntwort(offen);   // schon gefragt? dann nicht noch einmal
                    lager.Zuruecknehmen(offen, offenNeu);
                    string kombi = offenText + "\n" + text;
                    Filament s2; bool neu2;
                    string m2 = lager.TextEintragen(kombi, true, out s2, out neu2, vorher);
                    offen = s2; offenText = kombi; offenNeu = neu2; offenZeit = DateTime.Now;
                    return "↳ zusammengeführt (gleiche Spule): " + m2;
                }
            }
            Filament s; bool neu;
            string m = lager.TextEintragen(text, true, out s, out neu);
            offen = s; offenText = text; offenNeu = neu; offenZeit = DateTime.Now;
            return m;
        }

        void Abholen()
        {
            if (holt || token == null) return;
            if (DateTime.Now > bis) { timer.Stop(); status.ForeColor = Design.Orange; status.Text = "Der QR-Code ist abgelaufen – Fenster schließen und neu öffnen."; return; }
            holt = true;
            string tok = token; int ab = gelesen;
            var t = new System.Threading.Thread(() =>
            {
                var meldungen = new List<string>(); string fehler = null; int neuGelesen = ab; bool abgelaufen = false;
                try
                {
                    var r = lager.Server("ergebnis", new Dictionary<string, object> { { "token", tok }, { "ab", ab } });
                    var texte = r["texte"] as object[] ?? new object[0];
                    foreach (var o in texte)
                    {
                        meldungen.Add(Eintragen(o as string ?? ""));
                        neuGelesen++;
                    }
                }
                catch (Exception ex) { fehler = ex.Message; abgelaufen = ex.Data.Contains("abgelaufen"); }
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        holt = false; gelesen = neuGelesen;
                        foreach (string m in meldungen) liste.Items.Insert(0, DateTime.Now.ToString("HH:mm") + "  " + m);
                        if (meldungen.Count > 0) { status.ForeColor = Design.Gruen; status.Text = "✓ " + gelesen + " Foto(s) verarbeitet – weitere fotografieren oder „Fertig“"; }
                        if (abgelaufen) { timer.Stop(); status.ForeColor = Design.Orange; status.Text = "Der QR-Code ist abgelaufen – Fenster schließen und neu öffnen."; }
                        else if (fehler != null && meldungen.Count == 0) { status.ForeColor = Design.Orange; status.Text = "Verbindung: " + fehler; }
                    }));
                }
                catch (Exception) { }
            });
            t.IsBackground = true; t.Start();
        }
    }
}
