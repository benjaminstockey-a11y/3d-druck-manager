using System;
using System.IO;
using System.IO.Compression;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Diagnostics;

namespace DruckManager
{
public static class Prev3D
{
    public const int OUT = 512;
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    static readonly Color BG = Color.FromArgb(245, 245, 247);

    // ---------------------------------------------------------------- Suche
    public static List<string> Scan(string root, string[] exts, string[] skipDirNames, string[] skipDirPrefixes)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir))
                {
                    string ext = Path.GetExtension(f).ToLowerInvariant();
                    foreach (string e in exts) { if (ext == e) { result.Add(f); break; } }
                }
            }
            catch (Exception) { }
            try
            {
                foreach (string d in Directory.EnumerateDirectories(dir))
                {
                    string name = Path.GetFileName(d);
                    bool skip = false;
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) skip = true;
                    }
                    catch (Exception) { skip = true; }
                    foreach (string s in skipDirNames) { if (string.Equals(name, s, StringComparison.OrdinalIgnoreCase)) { skip = true; break; } }
                    foreach (string s in skipDirPrefixes) { if (name.StartsWith(s, StringComparison.OrdinalIgnoreCase)) { skip = true; break; } }
                    if (!skip) stack.Push(d);
                }
            }
            catch (Exception) { }
        }
        return result;
    }

    // Prueft, ob eine .obj-Datei ein 3D-Modell (Text) und keine Programm-Objektdatei ist
    public static bool IsTextObj(string path)
    {
        try
        {
            using (var fs = File.OpenRead(path))
            {
                byte[] buf = new byte[65536];
                int n = fs.Read(buf, 0, buf.Length);
                if (n == 0) return false;
                for (int i = 0; i < n; i++) if (buf[i] == 0) return false;
                string s = Encoding.ASCII.GetString(buf, 0, n);
                return s.StartsWith("v ") || s.Contains("\nv ") || s.Contains("\rv ");
            }
        }
        catch (Exception) { return false; }
    }

    // ---------------------------------------------------------------- Einstieg
    // Liefert die Art der Vorschau als Text
    public static string Make(string src, string png, string openscadExe)
    {
        string ext = Path.GetExtension(src).ToLowerInvariant();
        Bitmap bmp = null;
        string kind = "Platzhalter";
        try
        {
            if (ext == ".3mf")
            {
                using (var z = ZipFile.OpenRead(src))
                {
                    bmp = Thumb3mf(z);
                    if (bmp != null) kind = "Bild aus 3MF";
                    else
                    {
                        var t = Mesh3mf(z);
                        if (t != null && t.Count >= 9) { bmp = RenderMesh(t); kind = "3D-Ansicht"; }
                    }
                }
            }
            else if (ext == ".stl")
            {
                var t = LoadStl(src);
                if (t != null && t.Count >= 9) { bmp = RenderMesh(t); kind = "3D-Ansicht"; }
            }
            else if (ext == ".obj")
            {
                var t = LoadObj(src);
                if (t != null && t.Count >= 9) { bmp = RenderMesh(t); kind = "3D-Ansicht"; }
            }
            else if (ext == ".gcode" || ext == ".gco")
            {
                bmp = GcodeThumb(src);
                if (bmp != null) kind = "Bild aus G-Code";
                else
                {
                    bmp = GcodePaths(src);
                    if (bmp != null) kind = "Druckbahnen";
                }
            }
            else if (ext == ".scad" && !string.IsNullOrEmpty(openscadExe) && File.Exists(openscadExe))
            {
                bmp = Scad(src, openscadExe);
                if (bmp != null) kind = "OpenSCAD-Ansicht";
            }
        }
        catch (Exception)
        {
            if (bmp != null) { bmp.Dispose(); bmp = null; }
        }
        if (bmp == null) { bmp = Placeholder(src); kind = "Platzhalter"; }
        string dir = Path.GetDirectoryName(png);
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        bmp.Save(png, ImageFormat.Png);
        bmp.Dispose();
        return kind;
    }

    // ---------------------------------------------------------------- Bilder einpassen
    static Bitmap FitOnCanvas(Image img)
    {
        var bmp = new Bitmap(OUT, OUT, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(BG);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            double s = Math.Min((OUT - 16.0) / img.Width, (OUT - 16.0) / img.Height);
            int w = Math.Max(1, (int)(img.Width * s));
            int h = Math.Max(1, (int)(img.Height * s));
            g.DrawImage(img, new Rectangle((OUT - w) / 2, (OUT - h) / 2, w, h));
        }
        return bmp;
    }

    static Bitmap FromBytes(byte[] data)
    {
        var ms = new MemoryStream(data);
        using (var img = Image.FromStream(ms))
        {
            if (img.Width < 8 || img.Height < 8) return null;
            return FitOnCanvas(img);
        }
    }

    // ---------------------------------------------------------------- 3MF
    static Bitmap Thumb3mf(ZipArchive z)
    {
        string[] prio = new string[] {
            "metadata/plate_1.png", "metadata/thumbnail.png", "metadata/plate_1.jpg",
            "auxiliaries/.thumbnails/thumbnail_middle.png", "auxiliaries/.thumbnails/thumbnail_3mf.png",
            "metadata/top_1.png" };
        ZipArchiveEntry best = null;
        foreach (string p in prio)
        {
            foreach (var e in z.Entries)
            {
                if (string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), p, StringComparison.OrdinalIgnoreCase)) { best = e; break; }
            }
            if (best != null) break;
        }
        if (best == null)
        {
            foreach (var e in z.Entries)
            {
                string n = e.FullName.ToLowerInvariant();
                if ((n.EndsWith(".png") || n.EndsWith(".jpg") || n.EndsWith(".jpeg")) && (n.Contains("metadata/") || n.Contains("thumbnail"))
                    && !n.Contains("pick_") && !n.Contains("no_light") && !n.Contains("small"))
                { best = e; break; }
            }
        }
        if (best == null || best.Length < 200) return null;
        using (var s = best.Open())
        {
            var ms = new MemoryStream();
            s.CopyTo(ms);
            try { return FromBytes(ms.ToArray()); } catch (Exception) { return null; }
        }
    }

    internal static List<float> Mesh3mf(ZipArchive z)
    {
        var tris = new List<float>();
        foreach (var e in z.Entries)
        {
            if (!e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)) continue;
            var verts = new List<float>();
            using (var s = e.Open())
            {
                var settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Ignore;
                settings.XmlResolver = null;
                using (var r = XmlReader.Create(s, settings))
                {
                    while (r.Read())
                    {
                        if (r.NodeType != XmlNodeType.Element) continue;
                        string ln = r.LocalName;
                        if (ln == "mesh") verts.Clear();
                        else if (ln == "vertex")
                        {
                            verts.Add(F(r.GetAttribute("x"))); verts.Add(F(r.GetAttribute("y"))); verts.Add(F(r.GetAttribute("z")));
                        }
                        else if (ln == "triangle")
                        {
                            int a = I(r.GetAttribute("v1")), b = I(r.GetAttribute("v2")), c = I(r.GetAttribute("v3"));
                            int nv = verts.Count / 3;
                            if (a < 0 || b < 0 || c < 0 || a >= nv || b >= nv || c >= nv) continue;
                            tris.Add(verts[a * 3]); tris.Add(verts[a * 3 + 1]); tris.Add(verts[a * 3 + 2]);
                            tris.Add(verts[b * 3]); tris.Add(verts[b * 3 + 1]); tris.Add(verts[b * 3 + 2]);
                            tris.Add(verts[c * 3]); tris.Add(verts[c * 3 + 1]); tris.Add(verts[c * 3 + 2]);
                        }
                    }
                }
            }
        }
        return tris;
    }

    static float F(string s)
    {
        float v;
        if (s != null && float.TryParse(s, NumberStyles.Float, IC, out v) && !float.IsNaN(v) && !float.IsInfinity(v)) return v;
        return 0f;
    }
    static int I(string s)
    {
        int v;
        if (s != null && int.TryParse(s, NumberStyles.Integer, IC, out v)) return v;
        return -1;
    }

    // ---------------------------------------------------------------- STL
    internal static List<float> LoadStl(string p)
    {
        long len = new FileInfo(p).Length;
        bool asciiHeader = false;
        uint n = 0;
        if (len >= 84)
        {
            using (var fs = File.OpenRead(p))
            {
                byte[] head = new byte[84];
                fs.Read(head, 0, 84);
                string h = Encoding.ASCII.GetString(head, 0, 80).TrimStart();
                asciiHeader = h.StartsWith("solid", StringComparison.OrdinalIgnoreCase);
                n = BitConverter.ToUInt32(head, 80);
                bool sizeOk = (84L + 50L * n == len);
                if (sizeOk || (!asciiHeader && n > 0 && 84L + 50L * n <= len))
                {
                    if (n > 20000000) n = 20000000;
                    var t = new List<float>((int)(n * 9));
                    byte[] buf = new byte[50 * 4096];
                    long done = 0;
                    while (done < n)
                    {
                        int want = (int)Math.Min(4096, n - done);
                        int need = want * 50, got = 0;
                        while (got < need) { int r = fs.Read(buf, got, need - got); if (r <= 0) break; got += r; }
                        int cnt = got / 50;
                        for (int i = 0; i < cnt; i++)
                            for (int k = 0; k < 9; k++) t.Add(BitConverter.ToSingle(buf, i * 50 + 12 + 4 * k));
                        done += cnt;
                        if (cnt < want) break;
                    }
                    return Clean(t);
                }
            }
        }
        var res = new List<float>();
        char[] sep = new char[] { ' ', '\t' };
        foreach (string line in File.ReadLines(p))
        {
            string s = line.Trim();
            if (s.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                string[] a = s.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (a.Length >= 4) { res.Add(F(a[1])); res.Add(F(a[2])); res.Add(F(a[3])); }
            }
        }
        int extra = res.Count % 9;
        if (extra != 0) res.RemoveRange(res.Count - extra, extra);
        return Clean(res);
    }

    static List<float> Clean(List<float> t)
    {
        for (int i = 0; i < t.Count; i++) if (float.IsNaN(t[i]) || float.IsInfinity(t[i]) || Math.Abs(t[i]) > 1e6f) t[i] = 0f;
        return t;
    }

    // ---------------------------------------------------------------- OBJ
    internal static List<float> LoadObj(string p)
    {
        if (!IsTextObj(p)) return null;
        var v = new List<float>();
        var t = new List<float>();
        char[] sep = new char[] { ' ', '\t' };
        foreach (string line in File.ReadLines(p))
        {
            if (line.Length < 2) continue;
            if (line[0] == 'v' && (line[1] == ' ' || line[1] == '\t'))
            {
                string[] a = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                if (a.Length >= 4) { v.Add(F(a[1])); v.Add(F(a[2])); v.Add(F(a[3])); }
            }
            else if (line[0] == 'f' && (line[1] == ' ' || line[1] == '\t'))
            {
                string[] a = line.Split(sep, StringSplitOptions.RemoveEmptyEntries);
                int nv = v.Count / 3;
                var idx = new List<int>();
                for (int i = 1; i < a.Length; i++)
                {
                    string q = a[i]; int sl = q.IndexOf('/'); if (sl >= 0) q = q.Substring(0, sl);
                    int k; if (!int.TryParse(q, NumberStyles.Integer, IC, out k)) continue;
                    k = k < 0 ? nv + k : k - 1;
                    if (k >= 0 && k < nv) idx.Add(k);
                }
                for (int i = 1; i + 1 < idx.Count; i++)
                {
                    int[] tri = new int[] { idx[0], idx[i], idx[i + 1] };
                    foreach (int k in tri) { t.Add(v[k * 3]); t.Add(v[k * 3 + 1]); t.Add(v[k * 3 + 2]); }
                }
            }
        }
        return Clean(t);
    }

    // ---------------------------------------------------------------- Projektion
    // Blick schraeg von vorne-oben (Z ist oben, wie im Slicer)
    const double YAW = -35.0 * Math.PI / 180.0;
    const double ELEV = 30.0 * Math.PI / 180.0;

    static void Project(float x, float y, float z, out float sx, out float sy, out float d)
    {
        double ca = Math.Cos(YAW), sa = Math.Sin(YAW), ce = Math.Cos(ELEV), se = Math.Sin(ELEV);
        double x1 = x * ca - y * sa;
        double y1 = x * sa + y * ca;
        sx = (float)x1;
        sy = (float)(y1 * se + z * ce);
        d = (float)(y1 * ce - z * se);
    }

    // ---------------------------------------------------------------- Netz zeichnen (Z-Puffer)
    static Bitmap RenderMesh(List<float> t)
    {
        int S = OUT * 2;
        int nvert = t.Count / 3;
        float[] px = new float[nvert], py = new float[nvert], pd = new float[nvert];
        float minx = float.MaxValue, maxx = float.MinValue, miny = float.MaxValue, maxy = float.MinValue;
        // Mittelpunkt
        double cx = 0, cy = 0, cz = 0;
        float bx0 = float.MaxValue, bx1 = float.MinValue, by0 = float.MaxValue, by1 = float.MinValue, bz0 = float.MaxValue, bz1 = float.MinValue;
        for (int i = 0; i < nvert; i++)
        {
            float x = t[i * 3], y = t[i * 3 + 1], z = t[i * 3 + 2];
            if (x < bx0) bx0 = x; if (x > bx1) bx1 = x;
            if (y < by0) by0 = y; if (y > by1) by1 = y;
            if (z < bz0) bz0 = z; if (z > bz1) bz1 = z;
        }
        cx = (bx0 + bx1) / 2.0; cy = (by0 + by1) / 2.0; cz = (bz0 + bz1) / 2.0;
        for (int i = 0; i < nvert; i++)
        {
            float sx, sy, d;
            Project((float)(t[i * 3] - cx), (float)(t[i * 3 + 1] - cy), (float)(t[i * 3 + 2] - cz), out sx, out sy, out d);
            px[i] = sx; py[i] = sy; pd[i] = d;
            if (sx < minx) minx = sx; if (sx > maxx) maxx = sx;
            if (sy < miny) miny = sy; if (sy > maxy) maxy = sy;
        }
        float w = maxx - minx, h = maxy - miny;
        float scale = (float)(S * 0.86 / Math.Max(1e-6, Math.Max(w, h)));
        float ox = S / 2f - (minx + maxx) / 2f * scale;
        float oy = S / 2f + (miny + maxy) / 2f * scale;
        for (int i = 0; i < nvert; i++) { px[i] = ox + px[i] * scale; py[i] = oy - py[i] * scale; pd[i] = pd[i] * scale; }

        float[] zb = new float[S * S];
        int[] col = new int[S * S];
        int bg = BG.ToArgb();
        for (int i = 0; i < zb.Length; i++) { zb[i] = float.MaxValue; col[i] = bg; }

        // Licht im Blickraum: x rechts, y oben, z zur Kamera
        double lx = -0.35, ly = 0.55, lz = 0.76;
        double ll = Math.Sqrt(lx * lx + ly * ly + lz * lz); lx /= ll; ly /= ll; lz /= ll;
        int baseR = 64, baseG = 132, baseB = 204;

        int ntri = nvert / 3;
        for (int tIdx = 0; tIdx < ntri; tIdx++)
        {
            int a = tIdx * 3, b = a + 1, c = a + 2;
            float x0 = px[a], y0 = py[a], x1 = px[b], y1 = py[b], x2 = px[c], y2 = py[c];
            // Normale aus Blickraum-Koordinaten (x, -y Bild, -d)
            double ux = x1 - x0, uy = -(y1 - y0), uz = -(pd[b] - pd[a]);
            double vx = x2 - x0, vy = -(y2 - y0), vz = -(pd[c] - pd[a]);
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            double nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            double inten;
            if (nl < 1e-12) inten = 0.6;
            else
            {
                nx /= nl; ny /= nl; nz /= nl;
                double dot = Math.Abs(nx * lx + ny * ly + nz * lz);
                double facing = Math.Abs(nz);
                inten = 0.22 + 0.62 * dot + 0.16 * facing;
            }
            if (inten > 1) inten = 1;
            int cr = (int)(baseR * inten + 40 * inten * inten), cg = (int)(baseG * inten + 50 * inten * inten), cb = (int)(baseB * inten + 45 * inten * inten);
            if (cr > 255) cr = 255; if (cg > 255) cg = 255; if (cb > 255) cb = 255;
            int argb = (255 << 24) | (cr << 16) | (cg << 8) | cb;

            int ix0 = (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2)));
            int ix1 = (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2)));
            int iy0 = (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2)));
            int iy1 = (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2)));
            if (ix1 < 0 || iy1 < 0 || ix0 >= S || iy0 >= S) continue;
            if (ix0 < 0) ix0 = 0; if (iy0 < 0) iy0 = 0; if (ix1 > S - 1) ix1 = S - 1; if (iy1 > S - 1) iy1 = S - 1;

            float area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
            if (Math.Abs(area) < 1e-6f)
            {
                // winziges Dreieck: ein Pixel setzen
                int qx = (int)((x0 + x1 + x2) / 3f), qy = (int)((y0 + y1 + y2) / 3f);
                if (qx >= 0 && qy >= 0 && qx < S && qy < S)
                {
                    float dd = (pd[a] + pd[b] + pd[c]) / 3f; int q = qy * S + qx;
                    if (dd < zb[q]) { zb[q] = dd; col[q] = argb; }
                }
                continue;
            }
            float inv = 1f / area;
            bool drew = false;
            for (int yy = iy0; yy <= iy1; yy++)
            {
                float fy = yy + 0.5f;
                for (int xx = ix0; xx <= ix1; xx++)
                {
                    float fx = xx + 0.5f;
                    float w0 = ((x2 - x1) * (fy - y1) - (y2 - y1) * (fx - x1)) * inv;
                    float w1 = ((x0 - x2) * (fy - y2) - (y0 - y2) * (fx - x2)) * inv;
                    float w2 = 1f - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float dd = w0 * pd[a] + w1 * pd[b] + w2 * pd[c];
                    int q = yy * S + xx;
                    if (dd < zb[q]) { zb[q] = dd; col[q] = argb; }
                    drew = true;
                }
            }
            if (!drew && (ix1 - ix0) <= 2 && (iy1 - iy0) <= 2)
            {
                int qx = (int)((x0 + x1 + x2) / 3f), qy = (int)((y0 + y1 + y2) / 3f);
                if (qx >= 0 && qy >= 0 && qx < S && qy < S)
                {
                    float dd = (pd[a] + pd[b] + pd[c]) / 3f; int q = qy * S + qx;
                    if (dd < zb[q]) { zb[q] = dd; col[q] = argb; }
                }
            }
        }

        // dunkle Kontur an Tiefenspruengen
        int edge = Color.FromArgb(255, 40, 70, 105).ToArgb();
        int[] col2 = (int[])col.Clone();
        for (int yy = 1; yy < S - 1; yy++)
            for (int xx = 1; xx < S - 1; xx++)
            {
                int q = yy * S + xx;
                bool inside = zb[q] != float.MaxValue;
                bool rIn = zb[q + 1] != float.MaxValue, dIn = zb[q + S] != float.MaxValue;
                if (inside != rIn || inside != dIn) { col2[q] = edge; continue; }
                if (inside && rIn && dIn)
                {
                    float jump = Math.Max(Math.Abs(zb[q + 1] - zb[q]), Math.Abs(zb[q + S] - zb[q]));
                    if (jump > S * 0.02f) col2[q] = edge;
                }
            }

        var big = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        var bd = big.LockBits(new Rectangle(0, 0, S, S), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int yy = 0; yy < S; yy++) Marshal.Copy(col2, yy * S, IntPtr.Add(bd.Scan0, yy * bd.Stride), S);
        big.UnlockBits(bd);
        var outBmp = new Bitmap(OUT, OUT, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(big, new Rectangle(0, 0, OUT, OUT));
        }
        big.Dispose();
        return outBmp;
    }

    // ---------------------------------------------------------------- G-Code
    static Bitmap GcodeThumb(string p)
    {
        byte[] best = null;
        StringBuilder cur = null;
        int lines = 0;
        using (var r = new StreamReader(p, Encoding.ASCII))
        {
            string line;
            while ((line = r.ReadLine()) != null)
            {
                lines++;
                string s = line.Trim();
                string low = s.ToLowerInvariant();
                if (low.StartsWith(";") && (low.Contains("thumbnail begin") || low.Contains("thumbnail_png begin") || low.Contains("thumbnail_jpg begin")))
                { cur = new StringBuilder(); continue; }
                if (cur != null && low.StartsWith(";") && (low.Contains("thumbnail end") || low.Contains("thumbnail_png end") || low.Contains("thumbnail_jpg end")))
                {
                    try
                    {
                        byte[] data = Convert.FromBase64String(cur.ToString());
                        if (best == null || data.Length > best.Length) best = data;
                    }
                    catch (Exception) { }
                    cur = null; continue;
                }
                if (cur != null) { cur.Append(s.TrimStart(';').Trim()); continue; }
                if (lines > 6000 && cur == null) break;
            }
        }
        if (best == null) return null;
        try { return FromBytes(best); } catch (Exception) { return null; }
    }

    static Bitmap GcodePaths(string p)
    {
        var seg = new List<float>();
        double x = 0, y = 0, z = 0, e = 0;
        bool relE = false, relXYZ = false;
        foreach (string raw in File.ReadLines(p))
        {
            string line = raw;
            int sc = line.IndexOf(';'); if (sc >= 0) line = line.Substring(0, sc);
            line = line.Trim();
            if (line.Length < 2) continue;
            string up = line.ToUpperInvariant();
            if (up.StartsWith("M83")) { relE = true; continue; }
            if (up.StartsWith("M82")) { relE = false; continue; }
            if (up.StartsWith("G91")) { relXYZ = true; relE = true; continue; }
            if (up.StartsWith("G90")) { relXYZ = false; continue; }
            bool isMove = up.StartsWith("G0 ") || up.StartsWith("G1 ") || up.StartsWith("G2 ") || up.StartsWith("G3 ") || up == "G0" || up == "G1";
            bool isG92 = up.StartsWith("G92");
            if (!isMove && !isG92) continue;
            double nx = x, ny = y, nz = z, ne = e; bool hasE = false, hasXY = false; double ev = 0;
            string[] parts = up.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < parts.Length; i++)
            {
                string tk = parts[i]; if (tk.Length < 2) continue;
                double val; if (!double.TryParse(tk.Substring(1), NumberStyles.Float, IC, out val)) continue;
                char c = tk[0];
                if (isG92) { if (c == 'E') e = val; continue; }
                if (c == 'X') { nx = relXYZ ? x + val : val; hasXY = true; }
                else if (c == 'Y') { ny = relXYZ ? y + val : val; hasXY = true; }
                else if (c == 'Z') { nz = relXYZ ? z + val : val; }
                else if (c == 'E') { hasE = true; ev = val; }
            }
            if (isG92) continue;
            bool extr = false;
            if (hasE)
            {
                if (relE) { extr = ev > 1e-6; }
                else { extr = ev > e + 1e-6; e = ev; }
            }
            if (extr && hasXY) { seg.Add((float)x); seg.Add((float)y); seg.Add((float)z); seg.Add((float)nx); seg.Add((float)ny); seg.Add((float)nz); }
            x = nx; y = ny; z = nz;
        }
        if (seg.Count < 6) return null;
        int nseg = seg.Count / 6;
        float bx0 = float.MaxValue, bx1 = float.MinValue, by0 = float.MaxValue, by1 = float.MinValue, bz0 = float.MaxValue, bz1 = float.MinValue;
        for (int i = 0; i < seg.Count; i += 3)
        {
            float a = seg[i], b = seg[i + 1], c = seg[i + 2];
            if (a < bx0) bx0 = a; if (a > bx1) bx1 = a; if (b < by0) by0 = b; if (b > by1) by1 = b; if (c < bz0) bz0 = c; if (c > bz1) bz1 = c;
        }
        float cx = (bx0 + bx1) / 2, cy = (by0 + by1) / 2, cz = (bz0 + bz1) / 2;
        int npt = seg.Count / 3;
        float[] sx = new float[npt], sy = new float[npt];
        float mnx = float.MaxValue, mxx = float.MinValue, mny = float.MaxValue, mxy = float.MinValue;
        for (int i = 0; i < npt; i++)
        {
            float a, b, d;
            Project(seg[i * 3] - cx, seg[i * 3 + 1] - cy, seg[i * 3 + 2] - cz, out a, out b, out d);
            sx[i] = a; sy[i] = b;
            if (a < mnx) mnx = a; if (a > mxx) mxx = a; if (b < mny) mny = b; if (b > mxy) mxy = b;
        }
        int S = OUT * 2;
        float scale = (float)(S * 0.86 / Math.Max(1e-6, Math.Max(mxx - mnx, mxy - mny)));
        float ox = S / 2f - (mnx + mxx) / 2f * scale, oy = S / 2f + (mny + mxy) / 2f * scale;
        var big = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(big))
        {
            g.Clear(BG);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float zr = Math.Max(1e-3f, bz1 - bz0);
            var pens = new Pen[16];
            for (int k = 0; k < 16; k++)
            {
                double f = k / 15.0;
                int r = (int)(40 + 200 * f), gg = (int)(110 + 40 * f), b = (int)(210 - 170 * f);
                pens[k] = new Pen(Color.FromArgb(255, r, gg, b), 1.6f);
            }
            for (int i = 0; i < nseg; i++)
            {
                int i0 = i * 2, i1 = i * 2 + 1;
                float zz = (seg[i * 6 + 2] - bz0) / zr;
                int k = (int)(zz * 15); if (k < 0) k = 0; if (k > 15) k = 15;
                g.DrawLine(pens[k], ox + sx[i0] * scale, oy - sy[i0] * scale, ox + sx[i1] * scale, oy - sy[i1] * scale);
            }
            foreach (var pn in pens) pn.Dispose();
        }
        var outBmp = new Bitmap(OUT, OUT, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(outBmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(big, new Rectangle(0, 0, OUT, OUT));
        }
        big.Dispose();
        return outBmp;
    }

    // ---------------------------------------------------------------- OpenSCAD
    static Bitmap Scad(string src, string exe)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "scadprev_" + Guid.NewGuid().ToString("N") + ".png");
        var psi = new ProcessStartInfo();
        psi.FileName = exe;
        psi.Arguments = "-o \"" + tmp + "\" --imgsize=1024,1024 --viewall --autocenter --colorscheme=Tomorrow \"" + src + "\"";
        psi.WorkingDirectory = Path.GetDirectoryName(src);
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.RedirectStandardError = true;
        psi.RedirectStandardOutput = true;
        using (var pr = Process.Start(psi))
        {
            pr.ErrorDataReceived += delegate { };
            pr.OutputDataReceived += delegate { };
            pr.BeginErrorReadLine();
            pr.BeginOutputReadLine();
            if (!pr.WaitForExit(90000)) { try { pr.Kill(); } catch (Exception) { } return null; }
        }
        if (!File.Exists(tmp)) return null;
        try
        {
            byte[] data = File.ReadAllBytes(tmp);
            return FromBytes(data);
        }
        finally { try { File.Delete(tmp); } catch (Exception) { } }
    }

    // ---------------------------------------------------------------- Platzhalter
    static Bitmap Placeholder(string src)
    {
        string ext = Path.GetExtension(src).TrimStart('.').ToUpperInvariant();
        string hint;
        if (ext == "STEP" || ext == "STP") hint = "CAD-Datei – Vorschau z. B. in Fusion öffnen";
        else if (ext == "SCAD") hint = "OpenSCAD-Quelltext";
        else if (ext == "GCODE" || ext == "GCO") hint = "Druckdatei ohne Vorschaubild";
        else hint = "Keine Vorschau möglich";
        var bmp = new Bitmap(OUT, OUT, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(BG);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var br = new SolidBrush(Color.FromArgb(255, 220, 224, 230)))
                g.FillRectangle(br, 40, 40, OUT - 80, OUT - 80);
            var fmt = new StringFormat(); fmt.Alignment = StringAlignment.Center; fmt.LineAlignment = StringAlignment.Center;
            using (var f1 = new Font("Segoe UI", 64, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var b1 = new SolidBrush(Color.FromArgb(255, 70, 90, 120)))
                g.DrawString(ext, f1, b1, new RectangleF(40, 90, OUT - 80, 120), fmt);
            using (var f2 = new Font("Segoe UI", 22, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var b2 = new SolidBrush(Color.FromArgb(255, 50, 50, 60)))
                g.DrawString(Path.GetFileNameWithoutExtension(src), f2, b2, new RectangleF(60, 220, OUT - 120, 150), fmt);
            using (var f3 = new Font("Segoe UI", 18, FontStyle.Italic, GraphicsUnit.Pixel))
            using (var b3 = new SolidBrush(Color.FromArgb(255, 110, 110, 120)))
                g.DrawString(hint, f3, b3, new RectangleF(60, 380, OUT - 120, 60), fmt);
        }
        return bmp;
    }
}


public static class Kosten
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    // Ergebnis: "gramm|sekunden|quelle"  quelle = Slicer oder Schaetzung ; leer = nicht moeglich
    public static string Analyse(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            if (ext == ".gcode" || ext == ".gco")
            {
                double g, s;
                using (var r = new StreamReader(path, Encoding.UTF8)) { GcodeInfo(r, out g, out s); }
                if (s <= 0) s = TimeFromName(Path.GetFileNameWithoutExtension(path));
                if (g > 0) return Fmt(g, s, "Slicer");
                return "";
            }
            if (ext == ".3mf")
            {
                using (var z = ZipFile.OpenRead(path))
                {
                    double g = 0, s = 0;
                    // 1) slice_info.config (Bambu/Orca/Anycubic Next, nur wenn geslict gespeichert)
                    foreach (var e in z.Entries)
                    {
                        if (!e.FullName.EndsWith("slice_info.config", StringComparison.OrdinalIgnoreCase)) continue;
                        using (var st = e.Open())
                        {
                            var xs = new XmlReaderSettings(); xs.DtdProcessing = DtdProcessing.Ignore; xs.XmlResolver = null;
                            using (var x = XmlReader.Create(st, xs))
                            {
                                double used = 0;
                                while (x.Read())
                                {
                                    if (x.NodeType != XmlNodeType.Element) continue;
                                    if (x.LocalName == "metadata")
                                    {
                                        string k = x.GetAttribute("key"), v = x.GetAttribute("value");
                                        if (k == "prediction") s += D(v);
                                        else if (k == "weight") g += D(v);
                                    }
                                    else if (x.LocalName == "filament") used += D(x.GetAttribute("used_g"));
                                }
                                if (g <= 0) g = used;
                            }
                        }
                    }
                    if (g > 0) return Fmt(g, s, "Slicer");
                    // 2) eingebetteter G-Code
                    double gg = 0, ss = 0;
                    foreach (var e in z.Entries)
                    {
                        if (!e.FullName.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)) continue;
                        double a, b;
                        using (var r = new StreamReader(e.Open(), Encoding.UTF8)) { GcodeInfo(r, out a, out b); }
                        gg += a; ss += b;
                    }
                    if (gg > 0) return Fmt(gg, ss, "Slicer");
                    // 3) Schaetzung aus dem Modell
                    return FromMesh(Mesh3mfT(z));
                }
            }
            if (ext == ".stl") return FromMesh(Prev3D.LoadStl(path));
            if (ext == ".obj") return FromMesh(Prev3D.LoadObj(path));
        }
        catch (Exception) { }
        return "";
    }

    static string Fmt(double g, double s, string q)
    {
        return g.ToString("0.##", IC) + "|" + Math.Round(s).ToString(IC) + "|" + q;
    }
    static double D(string v)
    {
        double d; if (v != null && double.TryParse(v.Trim(), NumberStyles.Float, IC, out d)) return d; return 0;
    }
    static double SumList(string v)
    {
        double t = 0; foreach (string p in v.Split(',')) t += D(p); return t;
    }

    // "1d 2h 3m 4s" -> Sekunden
    public static double ParseTime(string v)
    {
        double t = 0; bool any = false;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(v, @"([\d.]+)\s*([dhms])"))
        {
            double n = D(m.Groups[1].Value); any = true;
            switch (m.Groups[2].Value) { case "d": t += n * 86400; break; case "h": t += n * 3600; break; case "m": t += n * 60; break; default: t += n; break; }
        }
        if (!any) t = D(v);
        return t;
    }
    internal static double TimeFromName(string n)
    {
        var m = System.Text.RegularExpressions.Regex.Match(n, @"_((?:\d+d)?(?:\d+h)?(?:\d+m)?(?:\d+s)?)$");
        if (m.Success && m.Groups[1].Value.Length > 0) return ParseTime(m.Groups[1].Value);
        return 0;
    }

    internal static void GcodeInfo(TextReader r, out double grams, out double secs)
    {
        double totalG = 0, sumG = 0, mm = 0, weightList = 0, tEst = 0, tTotal = 0, tCura = 0, cm3 = 0;
        string line;
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length < 6 || line[0] != ';') continue;
            string l = line.ToLowerInvariant();
            int eq = l.IndexOfAny(new char[] { '=', ':' });
            if (l.Contains("total filament used [g]")) { int p = l.IndexOf('=', l.IndexOf("total filament used [g]")); if (p > 0) totalG = D(l.Substring(p + 1).Split(';')[0]); }
            else if (l.Contains("filament used [g]") && eq > 0) sumG = SumList(l.Substring(l.IndexOf('=') + 1).Split(';')[0]);
            else if (l.Contains("total filament weight") && eq > 0) weightList = SumList(l.Substring(eq + 1));
            else if (l.Contains("filament used [mm]") && eq > 0) mm = SumList(l.Substring(l.IndexOf('=') + 1));
            else if (l.Contains("filament used [cm3]") && eq > 0) cm3 = SumList(l.Substring(l.IndexOf('=') + 1));
            else if (l.StartsWith(";filament used:") ) { string v = l.Substring(15).Trim(); if (v.EndsWith("m")) mm = SumList(v.Replace("m", "")) * 1000; }
            else if (l.Contains("estimated printing time (normal mode)") && eq > 0) tEst = ParseTime(l.Substring(l.IndexOf('=') + 1));
            else if (l.Contains("total estimated time") && eq > 0) { int p = l.IndexOf("total estimated time"); tTotal = ParseTime(l.Substring(l.IndexOf(':', p) + 1)); }
            else if (l.StartsWith(";time:")) tCura = D(l.Substring(6));
        }
        grams = totalG > 0 ? totalG : (sumG > 0 ? sumG : (weightList > 0 ? weightList : (cm3 > 0 ? cm3 * 1.24 : (mm > 0 ? mm * Math.PI * 0.875 * 0.875 / 1000.0 * 1.24 : 0))));
        secs = tTotal > 0 ? tTotal : (tEst > 0 ? tEst : tCura);
    }


    // ---- 3MF mit Transformationen (Objekte, Komponenten, Build-Items)
    class Obj3 { public List<float> V = new List<float>(); public List<int> T = new List<int>(); public List<object[]> C = new List<object[]>(); }
    static double[] Ident() { return new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 }; }
    static double[] Tr(string s)
    {
        if (string.IsNullOrEmpty(s)) return Ident();
        var p = s.Split(new char[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 12) return Ident();
        var m = new double[12]; for (int i = 0; i < 12; i++) m[i] = D(p[i]); return m;
    }
    // erst a, dann b
    static double[] Mul(double[] a, double[] b)
    {
        var r = new double[12];
        for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        for (int j = 0; j < 3; j++) r[9 + j] = a[9] * b[j] + a[10] * b[3 + j] + a[11] * b[6 + j] + b[9 + j];
        return r;
    }
    static string Norm(string p) { return p.Replace('\\', '/').TrimStart('/').ToLowerInvariant(); }
    static string Attr(XmlReader x, string local)
    {
        if (x.MoveToFirstAttribute()) { do { if (x.LocalName == local) { string v = x.Value; x.MoveToElement(); return v; } } while (x.MoveToNextAttribute()); x.MoveToElement(); }
        return null;
    }
    internal static List<float> Mesh3mfT(ZipArchive z)
    {
        var objs = new Dictionary<string, Obj3>();
        var items = new List<object[]>();
        string rootName = null;
        foreach (var e in z.Entries)
        {
            if (!e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)) continue;
            string file = Norm(e.FullName);
            if (file == "3d/3dmodel.model") rootName = file;
            var xs = new XmlReaderSettings(); xs.DtdProcessing = DtdProcessing.Ignore; xs.XmlResolver = null;
            using (var st = e.Open())
            using (var x = XmlReader.Create(st, xs))
            {
                Obj3 cur = null; bool inBuild = false;
                while (x.Read())
                {
                    if (x.NodeType == XmlNodeType.EndElement && x.LocalName == "build") { inBuild = false; continue; }
                    if (x.NodeType != XmlNodeType.Element) continue;
                    string ln = x.LocalName;
                    if (ln == "object") { cur = new Obj3(); objs[file + "#" + Attr(x, "id")] = cur; }
                    else if (ln == "vertex" && cur != null) { cur.V.Add((float)D(Attr(x, "x"))); cur.V.Add((float)D(Attr(x, "y"))); cur.V.Add((float)D(Attr(x, "z"))); }
                    else if (ln == "triangle" && cur != null) { cur.T.Add(I(Attr(x, "v1"))); cur.T.Add(I(Attr(x, "v2"))); cur.T.Add(I(Attr(x, "v3"))); }
                    else if (ln == "component" && cur != null)
                    {
                        string path = Attr(x, "path"); string f2 = string.IsNullOrEmpty(path) ? file : Norm(path);
                        cur.C.Add(new object[] { f2 + "#" + Attr(x, "objectid"), Tr(Attr(x, "transform")) });
                    }
                    else if (ln == "build") inBuild = !x.IsEmptyElement;
                    else if (ln == "item" && inBuild && file == "3d/3dmodel.model")
                    {
                        string path = Attr(x, "path"); string f2 = string.IsNullOrEmpty(path) ? file : Norm(path);
                        items.Add(new object[] { f2 + "#" + Attr(x, "objectid"), Tr(Attr(x, "transform")) });
                    }
                }
            }
        }
        var res = new List<float>();
        if (rootName == null || items.Count == 0)
        {
            foreach (var o in objs.Values) Emit(o, objs, Ident(), res, 0);
        }
        else foreach (var it in items) { Obj3 o; if (objs.TryGetValue((string)it[0], out o)) Emit(o, objs, (double[])it[1], res, 0); }
        return res;
    }
    static int I(string s) { int v; if (s != null && int.TryParse(s, NumberStyles.Integer, IC, out v)) return v; return -1; }
    static void Emit(Obj3 o, Dictionary<string, Obj3> objs, double[] m, List<float> res, int depth)
    {
        if (depth > 10 || res.Count > 60000000) return;
        int nv = o.V.Count / 3;
        for (int i = 0; i + 2 < o.T.Count; i += 3)
        {
            int a = o.T[i], b = o.T[i + 1], c = o.T[i + 2];
            if (a < 0 || b < 0 || c < 0 || a >= nv || b >= nv || c >= nv) continue;
            foreach (int k in new int[] { a, b, c })
            {
                double x = o.V[k * 3], y = o.V[k * 3 + 1], zz = o.V[k * 3 + 2];
                res.Add((float)(x * m[0] + y * m[3] + zz * m[6] + m[9]));
                res.Add((float)(x * m[1] + y * m[4] + zz * m[7] + m[10]));
                res.Add((float)(x * m[2] + y * m[5] + zz * m[8] + m[11]));
            }
        }
        foreach (var c in o.C) { Obj3 s; if (objs.TryGetValue((string)c[0], out s)) Emit(s, objs, Mul((double[])c[1], m), res, depth + 1); }
    }

    // Schaetzung: Waende ca. 1 mm + 15 % Fuellung, PLA 1,24 g/cm3, ca. 15 g/h + 10 min Vorbereitung
    static string FromMesh(List<float> t)
    {
        if (t == null || t.Count < 9) return "";
        float mn0 = float.MaxValue, mx0 = float.MinValue, mn1 = float.MaxValue, mx1 = float.MinValue, mn2 = float.MaxValue, mx2 = float.MinValue;
        for (int i = 0; i + 2 < t.Count; i += 3)
        {
            if (t[i] < mn0) mn0 = t[i]; if (t[i] > mx0) mx0 = t[i];
            if (t[i + 1] < mn1) mn1 = t[i + 1]; if (t[i + 1] > mx1) mx1 = t[i + 1];
            if (t[i + 2] < mn2) mn2 = t[i + 2]; if (t[i + 2] > mx2) mx2 = t[i + 2];
        }
        double big = Math.Max(mx0 - mn0, Math.Max(mx1 - mn1, mx2 - mn2));
        if (big < 0.5 || big > 2000) return "";
        double vol = 0, area = 0;
        for (int i = 0; i + 8 < t.Count; i += 9)
        {
            double ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], cx = t[i + 6], cy = t[i + 7], cz = t[i + 8];
            vol += ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx);
            double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
            double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            area += Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2.0;
        }
        vol = Math.Abs(vol) / 6.0;            // mm3
        double shell = Math.Min(vol, area * 1.0);
        double used = shell + 0.15 * Math.Max(0, vol - shell);
        double g = used / 1000.0 * 1.24;
        if (g <= 0.05) return "";
        double s = g / 15.0 * 3600.0 + 600;
        return Fmt(g, s, "Schaetzung");
    }
}

}
