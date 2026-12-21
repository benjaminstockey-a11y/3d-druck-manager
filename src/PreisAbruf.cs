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
        static int laeuft; static volatile bool nochmal, nochmalAlle;

        // laeuft schon ein Abruf, wird danach noch einmal geprueft (neue Sorten gehen nicht verloren)
        public static void Anstossen(Lager lager, bool alleNeu)
        {
            if (Interlocked.Exchange(ref laeuft, 1) == 1) { nochmal = true; if (alleNeu) nochmalAlle = true; return; }
            var t = new Thread(() =>
            {
                bool alle = alleNeu;
                try
                {
                    while (true)
                    {
                        nochmal = false; nochmalAlle = false;
                        try { Lauf(lager, alle); } catch (Exception) { }
                        if (!nochmal) break;
                        alle = nochmalAlle;
                        Thread.Sleep(1500);
                    }
                }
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
            int mitPreis = 0, geprueft = 0; string fehler = null; bool gesperrt = false; var sale = new List<string>();
            Log("--- Abruf " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ", " + faellig.Count + " Sorten");
            foreach (var f in faellig)
            {
                string hersteller = (f.Hersteller ?? "").Trim();
                Treffer t = null;
                if (!gesperrt && hersteller.IndexOf("anycubic", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    try
                    {
                        t = AnycubicSuchen(f, produkte);
                        if (t == null) Log(f.Name + ": kein passendes Produkt/Farbe gefunden");
                        else Log(f.Name + ": " + t.Preis.ToString("0.00", CultureInfo.InvariantCulture) + " € " + t.Url);
                    }
                    catch (Gesperrt ex) { t = null; Log(f.Name + ": " + ex.Message); if (fehler == null) fehler = ex.Message; gesperrt = true; }
                    catch (Exception ex) { t = null; Log(f.Name + ": " + ex.GetType().Name + ": " + ex.Message); if (fehler == null) fehler = ex.Message; }
                }
                string amazon = AmazonLink(f);
                string sig = Sig(f);
                lager.UiAufrufSicher(() =>
                {
                    var shops = ShopLinks.Lesen(f.Link);
                    // nach Internetadresse (Host) unterscheiden – im Amazon-Suchlink steht ja auch "Anycubic"
                    foreach (var sh in shops)
                    {
                        string h = Host(sh.Url);
                        if (h.Contains("anycubic") && !sh.Name.Equals("Anycubic", StringComparison.OrdinalIgnoreCase)) sh.Name = "Anycubic";
                        if (h.Contains("amazon.") && !sh.Name.Equals("Amazon", StringComparison.OrdinalIgnoreCase)) sh.Name = "Amazon";
                    }
                    // doppelte Eintraege (gleiche Adresse) entfernen
                    shops = shops.GroupBy(sh => (sh.Url ?? "").Trim().ToLowerInvariant()).Select(gr => gr.First()).ToList();
                    if (t != null)
                    {
                        var a = shops.FirstOrDefault(s => Host(s.Url).Contains("anycubic"));
                        if (a == null) { a = new ShopLinks.Shop { Name = "Anycubic" }; shops.Insert(0, a); }
                        a.Url = t.Url; a.Preis = t.Preis;
                        // Sale: deutlich unter dem hoechsten bisher gesehenen Preis?
                        if (t.Preis > f.AnyNormal) { f.AnyNormal = t.Preis; f.AnyGemeldet = 0; }
                        else if (t.Preis <= f.AnyNormal - 0.5 && Math.Abs(t.Preis - f.AnyGemeldet) > 0.005)
                        {
                            f.AnyGemeldet = t.Preis;
                            sale.Add(f.Name + ": " + Fmt.Eur(t.Preis) + " statt " + Fmt.Eur(f.AnyNormal));
                        }
                    }
                    if (amazon != null && !shops.Any(s => Host(s.Url).Contains("amazon.")))
                        shops.Add(new ShopLinks.Shop { Name = "Amazon", Url = amazon });
                    f.Link = ShopLinks.Schreiben(shops);
                    double g = ShopLinks.Guenstigster(f.Link);
                    if (g > 0) f.Preis = g;
                    f.AutoSig = sig;
                    bool nochmal = t == null && gesperrt && hersteller.IndexOf("anycubic", StringComparison.OrdinalIgnoreCase) >= 0;
                    f.AutoZeit = nochmal ? DateTime.Now.AddHours(-11) : DateTime.Now;   // gebremst: in 1 Stunde erneut
                    int i = lager.Filamente.IndexOf(f);
                    if (i >= 0) lager.Filamente.ResetItem(i);
                });
                geprueft++;
                if (t != null) mitPreis++;
            }
            lager.UiAufrufSicher(() =>
            {
                lager.Speichern();
                if (sale.Count > 0) lager.Hinweisen("🏷 Filament günstiger bei Anycubic", string.Join("\n", sale));
                lager.Melden("Shops und Preise aktualisiert: " + geprueft + (geprueft == 1 ? " Sorte" : " Sorten") + (mitPreis > 0 ? ", " + mitPreis + " mit Anycubic-Preis" : "") + (fehler != null ? " – Anycubic-Shop nicht erreichbar: " + fehler : ""));
            });
        }

        static string Host(string url)
        {
            try { return new Uri((url ?? "").Trim()).Host.ToLowerInvariant(); } catch (Exception) { return ""; }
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
        class Produkt { public string Handle; public string Titel; public double Preis; }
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
                if (r != null && (int)r.StatusCode == 429) throw new Gesperrt("Shop bremst gerade (429) – neuer Versuch in einer Stunde");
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

        // Produkte ueber die Shop-Suche (die nutzt auch die Suchleiste der Webseite).
        // Die Produkt-Detailabfragen (.js/.json) blockt der Shop fuer Programme mit "429 Too Many Requests".
        // Die Suche liefert je Produkt den Preis (alle Farben kosten dort gleich viel).
        static readonly Dictionary<string, List<Produkt>> suchCache = new Dictionary<string, List<Produkt>>(StringComparer.OrdinalIgnoreCase);
        static DateTime suchCacheZeit;
        public class Gesperrt : Exception { public Gesperrt(string m) : base(m) { } }

        static List<Produkt> Suche(string begriff)
        {
            if ((DateTime.Now - suchCacheZeit).TotalMinutes > 30) { suchCache.Clear(); suchCacheZeit = DateTime.Now; }
            List<Produkt> l;
            if (suchCache.TryGetValue(begriff, out l)) return l;
            string json = Holen(ANY + "/search/suggest.json?q=" + Uri.EscapeDataString(begriff) + "&resources%5Btype%5D=product&resources%5Blimit%5D=10");
            var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var d = js.DeserializeObject(json) as Dictionary<string, object>;
            l = new List<Produkt>();
            foreach (var o in (Pfad(d, "resources", "results", "products") as object[]) ?? new object[0])
            {
                var pd = o as Dictionary<string, object>; if (pd == null) continue;
                double preis; double.TryParse(Convert.ToString(pd["price"], CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out preis);
                l.Add(new Produkt { Handle = Convert.ToString(pd["handle"]), Titel = Convert.ToString(pd["title"]), Preis = preis });
            }
            suchCache[begriff] = l;
            Log("Suche \"" + begriff + "\": " + l.Count + " Produkte");
            return l;
        }

        static Treffer AnycubicSuchen(Filament f, Dictionary<string, Produkt> cache)
        {
            string suche;
            string ziel = ZielTitel(f, out suche);
            Produkt p = null; int besteWertung = -1;
            foreach (var k in Suche(suche))
            {
                string titel = Norm(k.Titel);
                if (ausschliessen.Any(a => titel.Split(' ').Contains(a))) continue;
                int w = titel == ziel ? 100 : titel.StartsWith(ziel + " ") ? 60 : ziel.Split(' ').All(z => titel.Split(' ').Contains(z)) ? 40 : -1;
                if (w > besteWertung) { besteWertung = w; p = k; }
            }
            if (p == null || besteWertung < 0 || p.Preis <= 0) return null;
            return new Treffer { Url = ANY + "/products/" + p.Handle, Preis = p.Preis };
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
