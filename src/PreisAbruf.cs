using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DruckManager
{
    // Traegt bei jeder Filament-Sorte automatisch die Shops ein:
    //  - Anycubic (de.anycubic3d.com) mit aktuellem Preis, wenn der Hersteller Anycubic ist
    //  - Amazon als Such-Link (ohne Preis – Amazon erlaubt keine automatischen Preisabfragen)
    // Laeuft im Hintergrund beim Start, danach alle 12 Stunden und nach Aenderungen an Hersteller/Material/Farbe.
    public static class PreisAbruf
    {
        const string ANY = "https://de.anycubic3d.com";
        static int laeuft;

        public static void Anstossen(Lager lager, bool alleNeu)
        {
            if (Interlocked.Exchange(ref laeuft, 1) == 1) return;
            var t = new Thread(() =>
            {
                try { Lauf(lager, alleNeu); }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref laeuft, 0); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        static string Sig(Filament f) { return ((f.Hersteller ?? "") + "|" + (f.Material ?? "") + "|" + (f.Farbe ?? "") + "|" + f.Rollengewicht).ToLowerInvariant(); }

        static void Lauf(Lager lager, bool alleNeu)
        {
            List<Filament> liste = null;
            lager.UiAufrufSicher(() => liste = lager.Filamente.ToList());
            if (liste == null) return;
            var faellig = liste.Where(f => alleNeu || f.AutoSig != Sig(f) || (DateTime.Now - f.AutoZeit).TotalHours > 12).ToList();
            if (faellig.Count == 0) return;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var produkte = new Dictionary<string, Produkt>(StringComparer.OrdinalIgnoreCase);
            int mitPreis = 0, geprueft = 0; string fehler = null;
            Log("--- Abruf " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ", " + faellig.Count + " Sorten");
            foreach (var f in faellig)
            {
                string hersteller = (f.Hersteller ?? "").Trim();
                Treffer t = null;
                if (hersteller.IndexOf("anycubic", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try
                    {
                        t = AnycubicSuchen(f, produkte);
                        if (t == null) Log(f.Name + ": kein passendes Produkt/Farbe gefunden");
                        else Log(f.Name + ": " + t.Preis.ToString("0.00", CultureInfo.InvariantCulture) + " € " + t.Url);
                    }
                    catch (Exception ex) { t = null; Log(f.Name + ": " + ex.GetType().Name + ": " + ex.Message); if (fehler == null) fehler = ex.Message; }
                }
                string amazon = AmazonLink(f);
                string sig = Sig(f);
                lager.UiAufrufSicher(() =>
                {
                    var shops = ShopLinks.Lesen(f.Link);
                    if (t != null)
                    {
                        var a = shops.FirstOrDefault(s => (s.Url ?? "").IndexOf("anycubic", StringComparison.OrdinalIgnoreCase) >= 0 || s.Name.Equals("Anycubic", StringComparison.OrdinalIgnoreCase));
                        if (a == null) { a = new ShopLinks.Shop { Name = "Anycubic" }; shops.Insert(0, a); }
                        a.Url = t.Url; a.Preis = t.Preis;
                    }
                    if (amazon != null && !shops.Any(s => (s.Url ?? "").IndexOf("amazon.", StringComparison.OrdinalIgnoreCase) >= 0))
                        shops.Add(new ShopLinks.Shop { Name = "Amazon", Url = amazon });
                    f.Link = ShopLinks.Schreiben(shops);
                    double g = ShopLinks.Guenstigster(f.Link);
                    if (g > 0) f.Preis = g;
                    f.AutoSig = sig; f.AutoZeit = DateTime.Now;
                    int i = lager.Filamente.IndexOf(f);
                    if (i >= 0) lager.Filamente.ResetItem(i);
                });
                geprueft++;
                if (t != null) mitPreis++;
            }
            lager.UiAufrufSicher(() =>
            {
                lager.Speichern();
                lager.Melden("Shops und Preise aktualisiert: " + geprueft + (geprueft == 1 ? " Sorte" : " Sorten") + (mitPreis > 0 ? ", " + mitPreis + " mit Anycubic-Preis" : "") + (fehler != null ? " – Anycubic-Shop nicht erreichbar: " + fehler : ""));
            });
        }

        static string AmazonLink(Filament f)
        {
            string q = string.Join(" ", new[] { f.Hersteller, f.Material, "Filament", (f.Farbe ?? "").Replace("/", " "), f.Rollengewicht >= 1000 ? (f.Rollengewicht / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + "kg" : f.Rollengewicht + "g" }
                .Where(x => !string.IsNullOrWhiteSpace(x) && x.Trim() != "?").Select(x => x.Trim()));
            if (q.Length < 6) return null;
            return "https://www.amazon.de/s?k=" + Uri.EscapeDataString(q).Replace("%20", "+");
        }

        // ------------------------------------------------------------ Anycubic (Shopify)
        class Treffer { public string Url; public double Preis; }
        class Produkt { public string Handle; public string Titel; public List<Variante> Varianten = new List<Variante>(); }
        class Variante { public long Id; public string Titel; public double Preis; public bool Da; }

        static void Log(string z)
        {
            try
            {
                string d = System.IO.Path.Combine(Bibliothek.DatenOrdner, "preisabruf-log.txt");
                var fi = new System.IO.FileInfo(d);
                if (fi.Exists && fi.Length > 200000) fi.Delete();
                System.IO.File.AppendAllText(d, z + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { }
        }

        static string Holen(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36";
            req.Accept = "application/json, text/javascript, */*; q=0.01";
            req.Headers["Accept-Language"] = "de-DE,de;q=0.9";
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            req.Timeout = 20000;
            try
            {
                using (var r = (HttpWebResponse)req.GetResponse())
                using (var sr = new System.IO.StreamReader(r.GetResponseStream(), Encoding.UTF8))
                {
                    string t = sr.ReadToEnd();
                    if (!t.TrimStart().StartsWith("{")) throw new Exception("keine JSON-Antwort (" + (int)r.StatusCode + "): " + t.Substring(0, Math.Min(120, t.Length)));
                    return t;
                }
            }
            catch (WebException ex)
            {
                var r = ex.Response as HttpWebResponse;
                throw new Exception(r != null ? "HTTP " + (int)r.StatusCode + " " + r.StatusDescription + " bei " + url : ex.Message + " bei " + url);
            }
        }

        static string Norm(string s)
        {
            s = (s ?? "").ToLowerInvariant().Replace("ß", "ss").Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue");
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c == '+' ? c : ' ');
            return string.Join(" ", sb.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        }

        // Material aus der Liste -> Produkttitel im Anycubic-Shop
        static string ZielTitel(Filament f, out string suche)
        {
            string m = Norm(f.Material);
            bool mehrfarbig = (f.Farbe ?? "").Contains("/") || Norm(f.Farbe).Split(' ').Length > 1 && (f.Farbe ?? "").Contains(" ");
            suche = m.Split(' ')[0].Replace("+", "");
            if (suche.Length == 0) suche = "PLA";
            if (m == "pla" || m == "pla basic") return "pla basic";
            if (m == "pla+" || m == "pla plus" || m == "pla pro") return "pla+";
            if (m.StartsWith("pla") && (m.Contains("hs") || m.Contains("high speed") || m.Contains("speed"))) return "pla high speed";
            if (m.StartsWith("pla") && m.Contains("silk")) return mehrfarbig ? "pla silk dual tri color" : "pla silk";
            if (m.StartsWith("pla") && m.Contains("matt")) return "pla matte";
            if (m == "petg") return "petg";
            if (m.StartsWith("petg") && (m.Contains("hs") || m.Contains("speed"))) return "petg high speed";
            if (m.StartsWith("tpu")) return m.Contains("68") ? "tpu 68d" : "tpu 95a filament";
            if (m.StartsWith("abs")) return "abs";
            if (m.StartsWith("asa")) return "asa";
            return m;
        }

        static readonly string[] ausschliessen = { "mix", "refill", "angebote", "set", "paket", "bundle", "weihnachtswunderland" };

        // ganzer Filament-Katalog in EINER Anfrage (Einzelabfragen blockt der Shop mit "429 Too Many Requests")
        static List<Produkt> katalog; static DateTime katalogZeit;
        static List<Produkt> Katalog()
        {
            if (katalog != null && (DateTime.Now - katalogZeit).TotalMinutes < 30) return katalog;
            string json;
            try { json = Holen(ANY + "/collections/filament/products.json?limit=250"); }
            catch (Exception) { json = Holen(ANY + "/products.json?limit=250"); }
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = js.DeserializeObject(json) as Dictionary<string, object>;
            var l = new List<Produkt>();
            foreach (var o in (d != null && d.ContainsKey("products") ? d["products"] as object[] : null) ?? new object[0])
            {
                var pd = o as Dictionary<string, object>; if (pd == null) continue;
                var p = new Produkt { Handle = Convert.ToString(pd["handle"]), Titel = Convert.ToString(pd["title"]) };
                foreach (var v in (pd.ContainsKey("variants") ? pd["variants"] as object[] : null) ?? new object[0])
                {
                    var vd = v as Dictionary<string, object>; if (vd == null) continue;
                    double preis; double.TryParse(Convert.ToString(vd["price"], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out preis);
                    p.Varianten.Add(new Variante
                    {
                        Id = Convert.ToInt64(vd["id"]),
                        Titel = Convert.ToString(vd["title"]),
                        Preis = preis,
                        Da = vd.ContainsKey("available") && vd["available"] is bool && (bool)vd["available"]
                    });
                }
                l.Add(p);
            }
            if (l.Count == 0) throw new Exception("Anycubic-Katalog leer");
            katalog = l; katalogZeit = DateTime.Now;
            Log("Katalog geladen: " + l.Count + " Produkte");
            return l;
        }

        static Treffer AnycubicSuchen(Filament f, Dictionary<string, Produkt> cache)
        {
            string suche;
            string ziel = ZielTitel(f, out suche);
            Produkt p = null; int besteWertung = -1;
            foreach (var k in Katalog())
            {
                string titel = Norm(k.Titel);
                if (ausschliessen.Any(a => titel.Split(' ').Contains(a))) continue;
                int w = titel == ziel ? 100 : titel.StartsWith(ziel + " ") ? 60 : ziel.Split(' ').All(z => titel.Split(' ').Contains(z)) ? 40 : -1;
                if (w > besteWertung) { besteWertung = w; p = k; }
            }
            if (besteWertung < 0) p = null;
            if (p == null || p.Varianten.Count == 0) return null;

            // Variante: Farbe passend, Gewicht passend (1 kg)
            string[] farbe = Norm(f.Farbe).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(x => x != "?").ToArray();
            string kg = f.Rollengewicht >= 1000 ? (f.Rollengewicht / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " kg" : f.Rollengewicht + " g";
            Variante beste = null; int bw = -1;
            foreach (var v in p.Varianten)
            {
                string[] teile = v.Titel.Split('/');
                string vf = Norm(teile[0]);
                string vg = teile.Length > 1 ? Norm(teile[1]) : "";
                var vw = vf.Split(' ');
                int w = 0;
                if (farbe.Length > 0)
                {
                    if (vf == string.Join(" ", farbe)) w += 100;
                    else if (farbe.All(x => vw.Contains(x))) w += 70;
                    else if (farbe.All(x => vf.Contains(x))) w += 50;   // z. B. "Perlschwarz" fuer "Schwarz"
                    else continue;
                    w -= Math.Max(0, vw.Length - farbe.Length) * 5;
                }
                if (vg == Norm(kg)) w += 20;
                if (v.Da) w += 5;
                if (w > bw) { bw = w; beste = v; }
            }
            if (beste == null) return null;
            return new Treffer { Url = ANY + "/products/" + p.Handle + "?variant=" + beste.Id, Preis = beste.Preis };
        }

        static object Pfad(Dictionary<string, object> d, params string[] schluessel)
        {
            object o = d;
            foreach (var k in schluessel)
            {
                var dd = o as Dictionary<string, object>;
                if (dd == null || !dd.TryGetValue(k, out o)) return null;
            }
            return o;
        }
    }
}
