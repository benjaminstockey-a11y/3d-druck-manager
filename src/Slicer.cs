using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DruckManager
{
    public static partial class Slicer
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ---------------- Slicer-Programm finden
        public static string Finde(Einstellungen st)
        {
            if (!string.IsNullOrEmpty(st.SlicerExe) && File.Exists(st.SlicerExe)) return st.SlicerExe;
            var orte = new List<string>();
            foreach (string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
            {
                if (string.IsNullOrEmpty(pf)) continue;
                orte.Add(Path.Combine(pf, "AnycubicSlicerNext"));
                orte.Add(Path.Combine(pf, "Anycubic Slicer Next"));
            }
            foreach (string o in orte)
            {
                if (!Directory.Exists(o)) continue;
                var exes = Directory.GetFiles(o, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(f => !Path.GetFileName(f).ToLowerInvariant().Contains("crash") && !Path.GetFileName(f).ToLowerInvariant().Contains("unins")).ToList();
                var best = exes.FirstOrDefault(f => Path.GetFileName(f).ToLowerInvariant().Contains("slicer")) ?? exes.FirstOrDefault();
                if (best != null) return best;
            }
            return null;
        }

        // offenesFenster: an einen schon laufenden Slicer uebergeben. Ein zweites Fenster wuerde das erste aus der Anycubic-Cloud abmelden.
        public static void Oeffne(Einstellungen st, IEnumerable<string> dateien, bool offenesFenster = false)
        {
            string exe = Finde(st);
            var l = dateien.ToList();
            if (exe != null)
            {
                string args = string.Join(" ", l.Select(d => "\"" + d + "\""));
                var psi = new ProcessStartInfo(exe, (offenesFenster ? "--single-instance " : "") + args);
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.UseShellExecute = false;
                Process.Start(psi);
            }
            else
            {
                // ohne gefundenen Slicer: Windows-Verknuepfung der Datei verwenden
                foreach (string d in l) Process.Start(new ProcessStartInfo(d) { UseShellExecute = true });
            }
        }

        // ---------------- Vorlage (Kobra-X-Einstellungen aus einer eigenen 3MF)
        public static string FindeVorlage(Bibliothek b, out string info)
        {
            info = "";
            if (!string.IsNullOrEmpty(b.Einst.Vorlage3mf) && File.Exists(b.Einst.Vorlage3mf) && LeseSettings(b.Einst.Vorlage3mf) != null)
            { info = Path.GetFileName(b.Einst.Vorlage3mf); return b.Einst.Vorlage3mf; }
            List<Eintrag> l;
            lock (b.Sperre) l = b.Eintraege.Where(e => e.Datei.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)).ToList();
            string best = null; DateTime bestZeit = DateTime.MinValue;
            foreach (var e in l)
            {
                string p = b.Pfad(e);
                DateTime t; try { t = File.GetLastWriteTime(p); } catch (Exception) { continue; }
                if (t <= bestZeit) continue;
                var s = LeseSettings(p);
                if (s == null) continue;
                object pm; if (!s.TryGetValue("printer_model", out pm) || pm == null || !pm.ToString().ToLowerInvariant().Contains("kobra x")) continue;
                best = p; bestZeit = t;
            }
            if (best != null) info = Path.GetFileName(best);
            return best;
        }

        static JavaScriptSerializer Js() { var j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; return j; }

        public static Dictionary<string, object> LeseSettings(string drei)
        {
            try
            {
                using (var z = ZipFile.OpenRead(drei))
                {
                    var en = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals("Metadata/project_settings.config", StringComparison.OrdinalIgnoreCase));
                    if (en == null) return null;
                    using (var r = new StreamReader(en.Open(), Encoding.UTF8))
                        return Js().Deserialize<Dictionary<string, object>>(r.ReadToEnd());
                }
            }
            catch (Exception) { return null; }
        }
        static string LeseVersion(string drei)
        {
            try
            {
                using (var z = ZipFile.OpenRead(drei))
                {
                    var en = z.GetEntry("3D/3dmodel.model");
                    if (en == null) return "BambuStudio-01.03.09.04";
                    using (var r = new StreamReader(en.Open(), Encoding.UTF8))
                    {
                        char[] buf = new char[4000]; int n = r.Read(buf, 0, buf.Length);
                        string s = new string(buf, 0, n);
                        const string marke = "name=\"Application\">";
                        int i = s.IndexOf(marke, StringComparison.Ordinal);
                        if (i >= 0) { i += marke.Length; int j = s.IndexOf('<', i); if (j > i) return s.Substring(i, j - i); }
                    }
                }
            }
            catch (Exception) { }
            return "BambuStudio-01.03.09.04";
        }

        // ---------------- 3MF mit Profil bauen
        struct V3 : IEquatable<V3>
        {
            public float X, Y, Z;
            public bool Equals(V3 o) { return X == o.X && Y == o.Y && Z == o.Z; }
            public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397 ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode(); } }
        }

        class Teil { public string Name; public List<float> Netz; public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ; }

        // liefert den Pfad der erzeugten Datei
        public static string BaueProjekt(Bibliothek b, List<Eintrag> dateien, Profil profil, bool stuetzen, string titel, out string hinweis, string zielOrdner = null)
        {
            hinweis = "";
            string vinfo;
            string vorlage = FindeVorlage(b, out vinfo);
            if (vorlage == null) throw new Exception("Keine Vorlage gefunden. Bitte einmal ein Modell im Anycubic Slicer Next für den Kobra X als Projekt (.3mf) speichern und in die Sammlung legen – oder in den Einstellungen eine Vorlage wählen.");
            var settings = LeseSettings(vorlage);
            string version = LeseVersion(vorlage);

            var geaendert = new List<string>();
            foreach (var kv in profil.Werte) { settings[kv.Key] = kv.Value; geaendert.Add(kv.Key); }
            settings["enable_support"] = stuetzen ? "1" : "0"; geaendert.Add("enable_support");
            if (stuetzen) { settings["support_type"] = "tree(auto)"; geaendert.Add("support_type"); }
            MarkiereGeaendert(settings, geaendert);

            // Druckbett
            double bettX = 260, bettY = 260;
            object pa;
            if (settings.TryGetValue("printable_area", out pa) && pa is System.Collections.IEnumerable && !(pa is string))
            {
                double mx = 0, my = 0;
                foreach (object o in (System.Collections.IEnumerable)pa)
                {
                    var p = o.ToString().Split('x');
                    if (p.Length == 2) { double a, c; if (double.TryParse(p[0], NumberStyles.Float, IC, out a)) mx = Math.Max(mx, a); if (double.TryParse(p[1], NumberStyles.Float, IC, out c)) my = Math.Max(my, c); }
                }
                if (mx > 50 && my > 50) { bettX = mx; bettY = my; }
            }

            // Netze laden
            var teile = new List<Teil>();
            foreach (var e in dateien)
            {
                List<float> t = null;
                try { t = Analyse.LadeNetz(b.Pfad(e)); } catch (Exception) { }
                if (t == null || t.Count < 9) { hinweis += Path.GetFileName(e.Datei) + " übersprungen (kein Modell). "; continue; }
                var tl = new Teil { Name = Path.GetFileName(e.Datei), Netz = t, MinX = float.MaxValue, MinY = float.MaxValue, MinZ = float.MaxValue, MaxX = float.MinValue, MaxY = float.MinValue, MaxZ = float.MinValue };
                for (int i = 0; i + 2 < t.Count; i += 3)
                {
                    if (t[i] < tl.MinX) tl.MinX = t[i]; if (t[i] > tl.MaxX) tl.MaxX = t[i];
                    if (t[i + 1] < tl.MinY) tl.MinY = t[i + 1]; if (t[i + 1] > tl.MaxY) tl.MaxY = t[i + 1];
                    if (t[i + 2] < tl.MinZ) tl.MinZ = t[i + 2]; if (t[i + 2] > tl.MaxZ) tl.MaxZ = t[i + 2];
                }
                teile.Add(tl);
            }
            if (teile.Count == 0) throw new Exception("Keine der Dateien enthält ein druckbares Modell (STEP/SCAD/G-Code können nicht umgewandelt werden).");
            // hohe Teile zuerst – so passen mehr Teile auf eine Platte
            teile = teile.OrderByDescending(t => t.MaxY - t.MinY).ToList();

            string ordner = zielOrdner ?? Path.Combine(b.Einst.Bibliothek, "_Slicer");
            Directory.CreateDirectory(ordner);
            string ziel = Path.Combine(ordner, Bibliothek.Sauber(titel) + " - " + profil.Name.Split(' ')[0] + (stuetzen ? " mit Stützen" : "") + ".3mf");
            foreach (char c in Path.GetInvalidFileNameChars()) if (c != '\\' && c != ':') ziel = ziel.Replace(c.ToString(), "");
            if (File.Exists(ziel)) File.Delete(ziel);

            // Anordnung: Reihen auf dem Bett; passt es nicht mehr, kommt eine neue Druckplatte dazu
            const double rand = 8, abstand = 8;
            var platteVon = new int[teile.Count];
            var pos = new List<double[]>();
            int platte = 0; double x = rand, y = rand, reiheH = 0; bool leer = true;
            for (int i = 0; i < teile.Count; i++)
            {
                var tl = teile[i];
                double w = tl.MaxX - tl.MinX, h = tl.MaxY - tl.MinY;
                if (w > bettX - 2 * rand || h > bettY - 2 * rand) hinweis += tl.Name + " ist größer als das Druckbett. ";
                if (x + w > bettX - rand && !leer && x > rand) { x = rand; y += reiheH + abstand; reiheH = 0; }
                if (y + h > bettY - rand && !leer) { platte++; x = rand; y = rand; reiheH = 0; }
                platteVon[i] = platte;
                pos.Add(new double[] { x + w / 2, y + h / 2 });
                x += w + abstand; reiheH = Math.Max(reiheH, h); leer = false;
            }
            int platten = platte + 1;
            // je Platte die Gruppe zentrieren und an die Position der Platte im Slicer schieben
            int spalten = (int)Math.Ceiling(Math.Sqrt(platten));
            for (int pl = 0; pl < platten; pl++)
            {
                double gx0 = double.MaxValue, gy0 = double.MaxValue, gx1 = double.MinValue, gy1 = double.MinValue;
                for (int i = 0; i < teile.Count; i++)
                {
                    if (platteVon[i] != pl) continue;
                    double w = teile[i].MaxX - teile[i].MinX, h = teile[i].MaxY - teile[i].MinY;
                    gx0 = Math.Min(gx0, pos[i][0] - w / 2); gx1 = Math.Max(gx1, pos[i][0] + w / 2);
                    gy0 = Math.Min(gy0, pos[i][1] - h / 2); gy1 = Math.Max(gy1, pos[i][1] + h / 2);
                }
                double ox = (pl % spalten) * bettX * 1.2, oy = -(pl / spalten) * bettY * 1.2;   // Plattenabstand wie im Slicer (1/5 Bettbreite)
                double dx = bettX / 2 - (gx0 + gx1) / 2 + ox, dy = bettY / 2 - (gy0 + gy1) / 2 + oy;
                for (int i = 0; i < teile.Count; i++) if (platteVon[i] == pl) { pos[i][0] += dx; pos[i][1] += dy; }
            }
            if (platten > 1) hinweis += "Auf " + platten + " Druckplatten verteilt. ";

            using (var fs = new FileStream(ziel, FileMode.CreateNew))
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                Schreibe(z, "[Content_Types].xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">\n" +
                    " <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>\n" +
                    " <Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/>\n" +
                    " <Default Extension=\"png\" ContentType=\"image/png\"/>\n" +
                    " <Default Extension=\"gcode\" ContentType=\"text/x.gcode\"/>\n</Types>\n");
                Schreibe(z, "_rels/.rels",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n" +
                    " <Relationship Target=\"/3D/3dmodel.model\" Id=\"rel-1\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n</Relationships>\n");

                var rels = new StringBuilder();
                rels.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n");
                var haupt = new StringBuilder();
                string heute = DateTime.Now.ToString("yyyy-MM-dd");
                haupt.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" xmlns:BambuStudio=\"http://schemas.bambulab.com/package/2021\" xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n");
                haupt.Append(" <metadata name=\"Application\">" + Xml(version) + "</metadata>\n <metadata name=\"BambuStudio:3mfVersion\">1</metadata>\n");
                haupt.Append(" <metadata name=\"CreationDate\">" + heute + "</metadata>\n <metadata name=\"ModificationDate\">" + heute + "</metadata>\n <metadata name=\"Title\">" + Xml(titel) + "</metadata>\n <resources>\n");
                var build = new StringBuilder();
                var ms = new StringBuilder();
                ms.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<config>\n");
                var plates = new StringBuilder[platten];
                for (int pl = 0; pl < platten; pl++)
                    plates[pl] = new StringBuilder("  <plate>\n    <metadata key=\"plater_id\" value=\"" + (pl + 1) + "\"/>\n    <metadata key=\"plater_name\" value=\"\"/>\n    <metadata key=\"locked\" value=\"false\"/>\n");
                var assemble = new StringBuilder();

                for (int i = 0; i < teile.Count; i++)
                {
                    var tl = teile[i];
                    int meshId = 2 * i + 1, objId = 2 * i + 2;
                    string objPfad = "3D/Objects/object_" + (i + 1) + ".model";
                    double cx = (tl.MinX + tl.MaxX) / 2.0, cy = (tl.MinY + tl.MaxY) / 2.0, cz = (tl.MinZ + tl.MaxZ) / 2.0;
                    SchreibeNetz(z, objPfad, meshId, tl.Netz, cx, cy, cz);
                    rels.Append(" <Relationship Target=\"/" + objPfad + "\" Id=\"rel-" + (i + 1) + "\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n");
                    haupt.Append("  <object id=\"" + objId + "\" p:UUID=\"" + Uuid(objId, 1) + "\" type=\"model\">\n   <components>\n");
                    haupt.Append("    <component p:path=\"/" + objPfad + "\" objectid=\"" + meshId + "\" p:UUID=\"" + Uuid(objId, 2) + "\" transform=\"1 0 0 0 1 0 0 0 1 0 0 0\"/>\n   </components>\n  </object>\n");
                    string tr = "1 0 0 0 1 0 0 0 1 " + F(pos[i][0]) + " " + F(pos[i][1]) + " " + F((tl.MaxZ - tl.MinZ) / 2.0);
                    build.Append("  <item objectid=\"" + objId + "\" p:UUID=\"" + Uuid(objId, 3) + "\" transform=\"" + tr + "\" printable=\"1\"/>\n");
                    ms.Append("  <object id=\"" + objId + "\">\n    <metadata key=\"name\" value=\"" + Xml(tl.Name) + "\"/>\n    <metadata key=\"extruder\" value=\"1\"/>\n");
                    ms.Append("    <part id=\"" + meshId + "\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"" + Xml(tl.Name) + "\"/>\n      <metadata key=\"matrix\" value=\"1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1\"/>\n    </part>\n  </object>\n");
                    plates[platteVon[i]].Append("    <model_instance>\n      <metadata key=\"object_id\" value=\"" + objId + "\"/>\n      <metadata key=\"instance_id\" value=\"0\"/>\n      <metadata key=\"identify_id\" value=\"" + (100 + i) + "\"/>\n    </model_instance>\n");
                    assemble.Append("   <assemble_item object_id=\"" + objId + "\" instance_id=\"0\" transform=\"" + tr + "\" offset=\"0 0 0\" />\n");
                }
                haupt.Append(" </resources>\n <build p:UUID=\"" + Uuid(9999, 9) + "\">\n").Append(build).Append(" </build>\n</model>\n");
                rels.Append("</Relationships>\n");
                foreach (var pb in plates) { pb.Append("  </plate>\n"); ms.Append(pb); }
                ms.Append("  <assemble>\n").Append(assemble).Append("  </assemble>\n</config>\n");

                Schreibe(z, "3D/3dmodel.model", haupt.ToString());
                Schreibe(z, "3D/_rels/3dmodel.model.rels", rels.ToString());
                Schreibe(z, "Metadata/model_settings.config", ms.ToString());
                Schreibe(z, "Metadata/project_settings.config", Js().Serialize(settings));
            }
            if (vinfo.Length > 0) hinweis += "Drucker-, Filament- und Grundeinstellungen aus: " + vinfo + ". ";
            return ziel;
        }

        // Der Slicer uebernimmt aus dem Projekt nur Werte, die in "different_settings_to_system" (erster Eintrag = Prozess) stehen;
        // alle anderen setzt er auf das Systemprofil zurueck. Deshalb die geaenderten Schluessel dort eintragen.
        static void MarkiereGeaendert(Dictionary<string, object> settings, List<string> keys)
        {
            object o;
            var liste = new List<object>();
            if (settings.TryGetValue("different_settings_to_system", out o) && o is System.Collections.IEnumerable && !(o is string))
                foreach (object x in (System.Collections.IEnumerable)o) liste.Add(x == null ? "" : x.ToString());
            if (liste.Count == 0) liste.Add("");
            var vorhanden = new List<string>(liste[0].ToString().Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (string k in keys) if (!vorhanden.Contains(k)) vorhanden.Add(k);
            vorhanden.Sort(StringComparer.Ordinal);
            liste[0] = string.Join(";", vorhanden);
            settings["different_settings_to_system"] = liste;
        }

        // ---------------- 3MF mit Farben/Bemalung behalten, nur Einstellungen tauschen
        public static bool HatSlicerDaten(string drei) { return LeseSettings(drei) != null; }

        static int AnzahlFilamente(Dictionary<string, object> s)
        {
            object o;
            if (s.TryGetValue("filament_colour", out o) && o is System.Collections.ICollection) return ((System.Collections.ICollection)o).Count;
            if (s.TryGetValue("filament_settings_id", out o) && o is System.Collections.ICollection) return ((System.Collections.ICollection)o).Count;
            return 1;
        }
        static System.Collections.ArrayList Passe(System.Collections.ICollection liste, int n)
        {
            var r = new System.Collections.ArrayList();
            object letzter = null;
            foreach (object x in liste) { if (r.Count < n) r.Add(x); letzter = x; }
            while (r.Count < n) r.Add(letzter);
            return r;
        }

        public static string ProfilIn3mf(Bibliothek b, Eintrag e, Profil profil, bool stuetzen, out string hinweis, string zielOrdner = null)
        {
            hinweis = "";
            string quelle = b.Pfad(e);
            var orig = LeseSettings(quelle);
            if (orig == null) throw new Exception("Diese 3MF enthält keine Slicer-Einstellungen.");
            object pm; orig.TryGetValue("printer_model", out pm);
            bool kobraX = pm != null && pm.ToString().ToLowerInvariant().Contains("kobra x");
            Dictionary<string, object> neu;
            if (kobraX) neu = orig;
            else
            {
                string vinfo;
                string vorlage = FindeVorlage(b, out vinfo);
                if (vorlage == null) throw new Exception("Keine Kobra-X-Vorlage gefunden (eine im Slicer gespeicherte Kobra-X-3MF in der Sammlung).");
                neu = LeseSettings(vorlage);
                int nT = AnzahlFilamente(neu), nO = AnzahlFilamente(orig);
                // alle Werte, die je Filament gespeichert sind, auf die Farbanzahl der Datei bringen
                foreach (string k in new List<string>(neu.Keys))
                {
                    var c = neu[k] as System.Collections.ICollection;
                    if (c == null || neu[k] is string) continue;
                    if (k == "different_settings_to_system")
                    {
                        // [Prozess, Filament 1..n, Drucker]
                        var alt = new System.Collections.ArrayList(c);
                        if (alt.Count >= 2)
                        {
                            var r = new System.Collections.ArrayList();
                            r.Add(alt[0]);
                            for (int i = 0; i < nO; i++) r.Add(i + 1 < alt.Count - 1 ? alt[i + 1] : "");
                            r.Add(alt[alt.Count - 1]);
                            neu[k] = r;
                        }
                        continue;
                    }
                    if (nT > 1 && c.Count == nT && nO != nT) neu[k] = Passe(c, nO);
                }
                object farben;
                if (orig.TryGetValue("filament_colour", out farben)) neu["filament_colour"] = farben;
                hinweis = "Drucker auf Kobra X umgestellt (vorher: " + (pm ?? "unbekannt") + "), Farben übernommen. Bitte Filamente im Slicer kurz prüfen. ";
            }
            var geaendert = new List<string>();
            foreach (var kv in profil.Werte) { neu[kv.Key] = kv.Value; geaendert.Add(kv.Key); }
            neu["enable_support"] = stuetzen ? "1" : "0"; geaendert.Add("enable_support");
            if (stuetzen) { neu["support_type"] = "tree(auto)"; geaendert.Add("support_type"); }
            MarkiereGeaendert(neu, geaendert);

            string ordner = zielOrdner ?? Path.Combine(b.Einst.Bibliothek, "_Slicer");
            Directory.CreateDirectory(ordner);
            string ziel = Path.Combine(ordner, Bibliothek.Sauber(Path.GetFileNameWithoutExtension(e.Datei)) + " - " + profil.Name.Split(' ')[0] + (stuetzen ? " mit Stützen" : "") + ".3mf");
            foreach (char ch in Path.GetInvalidFileNameChars()) if (ch != '\\' && ch != ':') ziel = ziel.Replace(ch.ToString(), "");
            if (File.Exists(ziel)) File.Delete(ziel);

            using (var zq = ZipFile.OpenRead(quelle))
            using (var fs = new FileStream(ziel, FileMode.CreateNew))
            using (var zz = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var en in zq.Entries)
                {
                    string n = en.FullName.Replace('\\', '/');
                    string nl = n.ToLowerInvariant();
                    // alte Slicer-Ergebnisse weglassen (passen nicht mehr zu den neuen Einstellungen)
                    if (nl.EndsWith(".gcode") || nl.EndsWith(".gcode.md5") || nl == "metadata/slice_info.config") continue;
                    if (nl == "metadata/project_settings.config") { Schreibe(zz, en.FullName, Js().Serialize(neu)); continue; }
                    var ne = zz.CreateEntry(en.FullName, CompressionLevel.Optimal);
                    using (var a = en.Open()) using (var z = ne.Open()) a.CopyTo(z);
                }
            }
            return ziel;
        }

        // Gewicht/Zeit einer geslicten Datei (.3mf mit slice_info oder .gcode) und wie oft welches Objekt auf der Platte liegt
        public static bool LeseSliceErgebnis(string pfad, out double gramm, out double sek, out Dictionary<string, int> objekte)
        {
            gramm = 0; sek = 0; objekte = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            string ext = Path.GetExtension(pfad).ToLowerInvariant();
            if (ext == ".3mf")
            {
                using (var z = ZipFile.OpenRead(pfad))
                {
                    var en = z.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals("Metadata/slice_info.config", StringComparison.OrdinalIgnoreCase));
                    if (en == null) return false;
                    var xs = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };
                    using (var st = en.Open())
                    using (var x = System.Xml.XmlReader.Create(st, xs))
                        while (x.Read())
                        {
                            if (x.NodeType != System.Xml.XmlNodeType.Element) continue;
                            if (x.LocalName == "metadata")
                            {
                                string k = x.GetAttribute("key"), v = x.GetAttribute("value");
                                double d; double.TryParse(v, NumberStyles.Float, IC, out d);
                                if (k == "prediction") sek += d; else if (k == "weight") gramm += d;
                            }
                            else if (x.LocalName == "object")
                            {
                                string n = x.GetAttribute("name"); string sk = x.GetAttribute("skipped");
                                if (string.IsNullOrEmpty(n) || sk == "true") continue;
                                int c; objekte[n] = objekte.TryGetValue(n, out c) ? c + 1 : 1;
                            }
                        }
                }
                return gramm > 0;
            }
            if (ext == ".gcode" || ext == ".gco")
            {
                using (var r = new StreamReader(pfad, Encoding.UTF8)) Kosten.GcodeInfo(r, out gramm, out sek);
                objekte = ObjekteAusGcode(pfad);
                return gramm > 0;
            }
            return false;
        }

        // Welche Objekte liegen auf der geslicten Platte? source_info: "name":"<Objekt>_id_<n>_copy_<k>"
        public static Dictionary<string, int> ObjekteAusGcode(string pfad)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var fs = new FileStream(pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(fs, Encoding.UTF8))
                {
                    string zeile; int n = 0;
                    while ((zeile = r.ReadLine()) != null && n++ < 120)
                    {
                        if (!zeile.Contains("source_info")) continue;
                        foreach (Match m in Regex.Matches(zeile, "\"name\":\"((?:[^\"\\\\]|\\\\.)*)\""))
                        {
                            string name = Regex.Replace(m.Groups[1].Value, @"_id_\d+_copy_\d+$", "");
                            if (name.Length == 0) continue;
                            int c; d[name] = d.TryGetValue(name, out c) ? c + 1 : 1;
                        }
                        break;
                    }
                }
            }
            catch (Exception) { }
            return d;
        }
        public static string Schluessel(string s) { return Regex.Replace((s ?? "").ToLowerInvariant(), "[^a-z0-9äöüß]", ""); }

        static string F(double v) { return v.ToString("0.######", IC); }
        static string Xml(string s) { return System.Security.SecurityElement.Escape(s ?? ""); }
        static string Uuid(int a, int b) { return string.Format("{0:x8}-{1:x4}-4000-8000-{2:x12}", a, b, (long)a * 1000 + b); }
        static void Schreibe(ZipArchive z, string name, string inhalt)
        {
            var en = z.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(en.Open(), new UTF8Encoding(false))) w.Write(inhalt);
        }

        static void SchreibeNetz(ZipArchive z, string name, int id, List<float> t, double cx, double cy, double cz)
        {
            var map = new Dictionary<V3, int>();
            var verts = new List<V3>();
            var idx = new int[t.Count / 3];
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                var v = new V3 { X = (float)(t[i] - cx), Y = (float)(t[i + 1] - cy), Z = (float)(t[i + 2] - cz) };
                int k; if (!map.TryGetValue(v, out k)) { k = verts.Count; map[v] = k; verts.Add(v); }
                idx[i / 3] = k;
            }
            var en = z.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(en.Open(), new UTF8Encoding(false), 1 << 16))
            {
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" xmlns:BambuStudio=\"http://schemas.bambulab.com/package/2021\" xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n");
                w.Write(" <metadata name=\"BambuStudio:3mfVersion\">1</metadata>\n <resources>\n  <object id=\"" + id + "\" p:UUID=\"" + Uuid(id, 7) + "\" type=\"model\">\n   <mesh>\n    <vertices>\n");
                foreach (var v in verts) { w.Write("     <vertex x=\""); w.Write(v.X.ToString("R", IC)); w.Write("\" y=\""); w.Write(v.Y.ToString("R", IC)); w.Write("\" z=\""); w.Write(v.Z.ToString("R", IC)); w.Write("\"/>\n"); }
                w.Write("    </vertices>\n    <triangles>\n");
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    int a = idx[i], bb = idx[i + 1], c = idx[i + 2];
                    if (a == bb || bb == c || a == c) continue;   // entartete Dreiecke weglassen
                    w.Write("     <triangle v1=\""); w.Write(a); w.Write("\" v2=\""); w.Write(bb); w.Write("\" v3=\""); w.Write(c); w.Write("\"/>\n");
                }
                w.Write("    </triangles>\n   </mesh>\n  </object>\n </resources>\n <build/>\n</model>\n");
            }
        }
    }
}
