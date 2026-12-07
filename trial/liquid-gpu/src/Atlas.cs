// LiquidTrial - every piece of text and every symbol, rendered once per scale with GDI+ (Inter, white,
// antialiased, never ClearType) into one R8G8 atlas: r = coverage, g = a soft halo (blurred coverage)
// that darkens the glass a touch under the ink so white text holds up over busy backdrops.
// After this, changing labels (caps, 123, typing) only rewrites constants: no CPU text per frame.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;

sealed class Glyph
{
    public int X, Y, Wd, Ht;          // atlas texels (with padding)
    public float OffX, OffY;          // box top-left relative to the anchor (petal: target centre; text: pen at line top)
    public float Adv;                 // text: advance
}

sealed class Atlas
{
    public const int Width = 1024;
    public int Height;
    public byte[] Px;                 // RG8, Width x Height
    public readonly Dictionary<char, Glyph> Petal = new Dictionary<char, Glyph>();
    public readonly Dictionary<char, Glyph> Field = new Dictionary<char, Glyph>();
    public readonly Dictionary<char, Glyph> Caption = new Dictionary<char, Glyph>();
    public readonly Dictionary<string, Glyph> Icon = new Dictionary<string, Glyph>();
    public float FieldLineH, CaptionLineH;
    public float K;

    // packing
    int penX, penY, shelfH;
    readonly List<byte[]> rows = new List<byte[]>();

    static PrivateFontCollection pfc;
    static readonly Dictionary<string, FontFamily> fam = new Dictionary<string, FontFamily>();

    public static string FontDir;

    static void LoadFonts()
    {
        if (pfc != null) return;
        pfc = new PrivateFontCollection();
        foreach (var f in new[] { "Inter-Regular.ttf", "Inter-Medium.ttf", "Inter-SemiBold.ttf", "Inter-Bold.ttf", "InterDisplay-Regular.ttf", "InterDisplay-Medium.ttf", "InterDisplay-SemiBold.ttf" })
        {
            string p = Path.Combine(FontDir ?? "", f);
            if (File.Exists(p)) pfc.AddFontFile(p);
        }
        foreach (var ff in pfc.Families) fam[ff.Name] = ff;
    }

    public static bool InterLoaded { get { LoadFonts(); return fam.ContainsKey("Inter"); } }

    /// Inter at px pixels (Octo's Fonts.Inter): weight 400 / 500 / 600 / 700, display = the Display cut.
    public static Font Inter(float px, int weight, bool display)
    {
        LoadFonts();
        string name;
        FontStyle style = FontStyle.Regular;
        if (weight >= 700) { name = "Inter"; style = FontStyle.Bold; display = false; }
        else if (weight >= 600) name = display ? "Inter Display SemiBold" : "Inter SemiBold";
        else if (weight >= 500) name = display ? "Inter Display Medium" : "Inter Medium";
        else name = display ? "Inter Display" : "Inter";
        FontFamily ff;
        if (!fam.TryGetValue(name, out ff) && display) fam.TryGetValue(name.Replace("Inter Display", "Inter"), out ff);
        if (ff != null && ff.IsStyleAvailable(style)) return new Font(ff, px, style, GraphicsUnit.Pixel);
        return new Font(weight >= 600 ? "Segoe UI Semibold" : "Segoe UI", px, weight >= 700 ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public const string PetalChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789.,?!'-@#$%&*()_+=;:/\"<>[]~^\\";
    const string SmallMarks = ".,'-:;";

    public static Atlas Build(float k)
    {
        var a = new Atlas { K = k };
        int pad = 3 + (int)Math.Ceiling(3 * 2.4f * k);
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
        {
            // petal letters: Inter Display Medium 31 (tiny marks 1.3x), centred like Octo (letters by the line box, marks by their ink)
            foreach (char ch in PetalChars)
            {
                bool small = SmallMarks.IndexOf(ch) >= 0;
                using (var f = Inter(31 * k * (small ? 1.3f : 1f), 500, true))
                {
                    PointF ink = char.IsLetterOrDigit(ch) ? PointF.Empty : InkOffset(ch.ToString(), f, sf);
                    a.Petal[ch] = a.Render((int)Math.Ceiling(90 * k), pad, 2.4f * k, (g, c) =>
                        g.DrawString(ch.ToString(), f, Brushes.White, new RectangleF(c - ink.X - 40 * k, c - ink.Y - 40 * k, 80 * k, 80 * k), sf));
                }
            }
        }
        // field text: Inter Display 28 (regular), pen-positioned
        using (var f = Inter(28 * k, 400, true))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
        using (var mg = Graphics.FromHwnd(IntPtr.Zero))
        {
            a.FieldLineH = f.GetHeight();
            for (int c = 32; c < 127; c++)
            {
                char ch = (char)c;
                float adv = mg.MeasureString(ch.ToString(), f, PointF.Empty, sf).Width;
                var gl = a.Render((int)Math.Ceiling(70 * k), pad, 2.4f * k, (g, o) => g.DrawString(ch.ToString(), f, Brushes.White, new PointF(o - 30 * k, o - 30 * k), sf));
                gl.OffX += 30 * k; gl.OffY += 30 * k;            // relative to the pen at the line top
                gl.Adv = adv;
                a.Field[ch] = gl;
            }
        }
        // caption: Inter SemiBold 13
        using (var f = Inter(13 * k, 600, false))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces })
        using (var mg = Graphics.FromHwnd(IntPtr.Zero))
        {
            a.CaptionLineH = f.GetHeight();
            string set = "";
            for (int c = 32; c < 127; c++) set += (char)c;
            set += "·";
            foreach (char ch in set)
            {
                char cc = ch;
                float adv = mg.MeasureString(cc.ToString(), f, PointF.Empty, sf).Width;
                var gl = a.Render((int)Math.Ceiling(40 * k), pad, 1.4f * k, (g, o) => g.DrawString(cc.ToString(), f, Brushes.White, new PointF(o - 10 * k, o - 10 * k), sf));
                gl.OffX += 10 * k; gl.OffY += 10 * k;
                gl.Adv = adv;
                a.Caption[cc] = gl;
            }
        }
        // hub glyphs (SF-Symbols-like, 28 px on a 24-unit grid, stroke 2.5)
        foreach (var name in new[] { "shift", "shiftlock", "dismiss", "space", "delete" })
        {
            string n = name;
            a.Icon[n] = a.Render((int)Math.Ceiling(44 * k), pad, 1.5f * k, (g, c) => HubGlyph(g, n, c, c, 28 * k));
        }
        // side panel rows: symbol + word, 140 x 40 at k
        var rowsDef = new[] { new[] { "view", "", "close" }, new[] { "bumper", "LB", "delete" }, new[] { "trigger", "LT", "123" }, new[] { "trigger", "LT", "abc" },
                              new[] { "trigger", "RT", "enter" }, new[] { "bumper", "RB", "space" }, new[] { "menu", "", "live" }, new[] { "menu", "", "still" } };
        foreach (var r in rowsDef)
        {
            var rr = r;
            a.Icon["row:" + rr[2]] = a.RenderBox((int)Math.Ceiling(140 * k), (int)Math.Ceiling(40 * k), pad, 1.5f * k, g => RowArt(g, rr[0], rr[1], rr[2], k));
        }
        a.Finish();
        return a;
    }

    static PointF InkOffset(string ch, Font font, StringFormat sf)
    {
        using (var p = new GraphicsPath())
        {
            p.AddString(ch, font.FontFamily, (int)font.Style, font.Size, new RectangleF(-200, -200, 400, 400), sf);
            var b = p.GetBounds();
            return b.Width > 0 || b.Height > 0 ? new PointF(b.X + b.Width / 2, b.Y + b.Height / 2) : PointF.Empty;
        }
    }

    // ---------------------------------------------------------------- rasterising one piece
    /// Draws into a cell x cell canvas (anchor at its centre), crops to the ink + pad, adds the halo,
    /// packs it. Offsets are relative to the anchor.
    Glyph Render(int cell, int pad, float haloSigma, Action<Graphics, float> draw)
    {
        int[] px;
        using (var bmp = new Bitmap(cell, cell, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                draw(g, cell / 2f);
            }
            px = Pixels(bmp);
        }
        int x0 = cell, y0 = cell, x1 = -1, y1 = -1;
        for (int y = 0; y < cell; y++)
            for (int x = 0; x < cell; x++)
                if (((px[y * cell + x] >> 24) & 255) > 0) { if (x < x0) x0 = x; if (y < y0) y0 = y; if (x > x1) x1 = x; if (y > y1) y1 = y; }
        if (x1 < 0) { x0 = y0 = cell / 2; x1 = y1 = cell / 2; }       // a space: a 1 px empty box
        x0 -= pad; y0 -= pad; x1 += pad; y1 += pad;
        int w = x1 - x0 + 1, h = y1 - y0 + 1;
        var cov = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int sx = x0 + x, sy = y0 + y;
                cov[y * w + x] = sx < 0 || sy < 0 || sx >= cell || sy >= cell ? 0 : ((px[sy * cell + sx] >> 24) & 255) / 255f;
            }
        var gl = Pack(cov, w, h, haloSigma);
        gl.OffX = x0 - cell / 2f;
        gl.OffY = y0 - cell / 2f;
        return gl;
    }

    /// A fixed-size box (panel rows): offsets 0 = its top-left.
    Glyph RenderBox(int w0, int h0, int pad, float haloSigma, Action<Graphics> draw)
    {
        int w = w0 + 2 * pad, h = h0 + 2 * pad;
        int[] px;
        using (var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.TranslateTransform(pad, pad);
                draw(g);
            }
            px = Pixels(bmp);
        }
        var cov = new float[w * h];
        for (int i = 0; i < cov.Length; i++) cov[i] = ((px[i] >> 24) & 255) / 255f;
        var gl = Pack(cov, w, h, haloSigma);
        gl.OffX = -pad;
        gl.OffY = -pad;
        return gl;
    }

    Glyph Pack(float[] cov, int w, int h, float haloSigma)
    {
        var halo = (float[])cov.Clone();
        BlurF(halo, w, h, haloSigma);
        if (penX + w > Width) { penX = 0; penY += shelfH; shelfH = 0; }
        var gl = new Glyph { X = penX, Y = penY, Wd = w, Ht = h };
        while (rows.Count < penY + h) rows.Add(new byte[Width * 2]);
        for (int y = 0; y < h; y++)
        {
            var row = rows[penY + y];
            for (int x = 0; x < w; x++)
            {
                row[(penX + x) * 2] = (byte)Math.Round(Math.Min(1, cov[y * w + x]) * 255);
                row[(penX + x) * 2 + 1] = (byte)Math.Round(Math.Min(1, halo[y * w + x] * 1.7f) * 255);
            }
        }
        penX += w + 1;
        shelfH = Math.Max(shelfH, h + 1);
        return gl;
    }

    void Finish()
    {
        Height = Math.Max(1, rows.Count);
        Px = new byte[Width * 2 * Height];
        for (int y = 0; y < Height; y++) Buffer.BlockCopy(rows[y], 0, Px, y * Width * 2, Width * 2);
        rows.Clear();
    }

    static int[] Pixels(Bitmap b)
    {
        var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            var px = new int[b.Width * b.Height];
            for (int y = 0; y < b.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * b.Width, b.Width);
            return px;
        }
        finally { b.UnlockBits(d); }
    }

    static void BlurF(float[] f, int w, int h, float sigma)
    {
        int r = Math.Max(1, (int)Math.Ceiling(sigma * 3));
        var k = new float[r + 1];
        float s = 0;
        for (int i = 0; i <= r; i++) { k[i] = (float)Math.Exp(-i * i / (2.0 * sigma * sigma)); s += i == 0 ? k[i] : 2 * k[i]; }
        for (int i = 0; i <= r; i++) k[i] /= s;
        var t = new float[f.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float acc = 0;
                for (int i = -r; i <= r; i++) { int xx = x + i; if (xx >= 0 && xx < w) acc += f[y * w + xx] * k[Math.Abs(i)]; }
                t[y * w + x] = acc;
            }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float acc = 0;
                for (int i = -r; i <= r; i++) { int yy = y + i; if (yy >= 0 && yy < h) acc += t[yy * w + x] * k[Math.Abs(i)]; }
                f[y * w + x] = acc;
            }
    }

    // ---------------------------------------------------------------- art (ported from Octo's PetalArt)
    static void HubGlyph(Graphics g, string name, float x, float y, float size)
    {
        float s = size / 24;
        var st = g.Save();
        g.TranslateTransform(x - 12 * s, y - 12 * s);
        g.ScaleTransform(s, s);
        using (var pen = new Pen(Color.White, 2.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            if (name.StartsWith("shift"))
            {
                PointF[] arrow = { new PointF(12, 3.5f), new PointF(20.5f, 12.5f), new PointF(15.5f, 12.5f), new PointF(15.5f, 18), new PointF(8.5f, 18), new PointF(8.5f, 12.5f), new PointF(3.5f, 12.5f) };
                if (name == "shiftlock") { g.FillPolygon(Brushes.White, arrow); g.DrawLine(pen, 8.5f, 21.5f, 15.5f, 21.5f); }
                g.DrawPolygon(pen, arrow);
            }
            else if (name == "dismiss") g.DrawLines(pen, new[] { new PointF(6, 9.5f), new PointF(12, 15.5f), new PointF(18, 9.5f) });
            else if (name == "space") g.DrawLines(pen, new[] { new PointF(4, 10), new PointF(4, 15), new PointF(20, 15), new PointF(20, 10) });
            else if (name == "delete")
            {
                g.DrawPolygon(pen, new[] { new PointF(9, 5.5f), new PointF(20, 5.5f), new PointF(20, 18.5f), new PointF(9, 18.5f), new PointF(3.5f, 12) });
                g.DrawLine(pen, 12, 9.8f, 15.8f, 14.2f);
                g.DrawLine(pen, 15.8f, 9.8f, 12, 14.2f);
            }
        }
        g.Restore(st);
    }

    /// One side-panel row (140 x 40 logical): the controller symbol at x = 33, the word at x = 62.
    static void RowArt(Graphics g, string kind, string label, string word, float k)
    {
        float cy = 20 * k, ix = 33 * k;
        Symbol(g, kind, label, ix, cy, k, 0.78f);
        using (var f = Inter(20 * k, 500, false))
        using (var sf = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            g.DrawString(word, f, Brushes.White, new RectangleF(ix + 29 * k, cy - 20 * k, 140 * k - ix - 29 * k, 40 * k), sf);
    }

    /// SF Symbols ".fill" style: a white shape with its label cut out (Octo's PetalArt.Symbol).
    static void Symbol(Graphics g, string kind, string label, float cx, float cy, float k, float alpha)
    {
        float w = 26, h = 26;
        Font font = null;
        if (kind == "trigger" || kind == "bumper") { w = 34; h = 24; font = Inter(11 * k, 700, false); }
        else if (kind == "circle") font = Inter(14 * k, 700, false);
        int iw = ((int)Math.Ceiling(w * k) + 5) / 2 * 2, ih = ((int)Math.Ceiling(h * k) + 5) / 2 * 2;
        float bx = iw / 2f, by = ih / 2f;
        int[] fill, hole;
        using (var bmp = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = SymbolShape(kind, bx, by, w * k, h * k, k)) gg.FillPath(Brushes.White, p);
            }
            fill = Pixels(bmp);
        }
        using (var bmp = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            using (var gg = Graphics.FromImage(bmp))
            {
                gg.SmoothingMode = SmoothingMode.AntiAlias;
                gg.TextRenderingHint = TextRenderingHint.AntiAlias;
                if (font != null) HoleText(gg, label, font, bx, by + (kind == "trigger" ? 1f : kind == "bumper" ? -0.5f : 0) * k);
                else SymbolHoles(gg, kind, bx, by, k);
            }
            hole = Pixels(bmp);
        }
        for (int i = 0; i < fill.Length; i++)
        {
            int a = (int)(((fill[i] >> 24) & 255) * (255 - ((hole[i] >> 24) & 255)) / 255 * alpha);
            fill[i] = (a << 24) | (a << 16) | (a << 8) | a;
        }
        using (var img = new Bitmap(iw, ih, PixelFormat.Format32bppPArgb))
        {
            var d = img.LockBits(new Rectangle(0, 0, iw, ih), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            for (int y = 0; y < ih; y++) Marshal.Copy(fill, y * iw, d.Scan0 + y * d.Stride, iw);
            img.UnlockBits(d);
            g.DrawImageUnscaled(img, (int)Math.Round(cx - iw / 2f), (int)Math.Round(cy - ih / 2f));
        }
        if (font != null) font.Dispose();
    }

    static GraphicsPath SymbolShape(string kind, float cx, float cy, float w, float h, float k)
    {
        float x = cx - w / 2, y = cy - h / 2;
        var p = new GraphicsPath();
        if (kind == "trigger" || kind == "bumper")
        {
            bool bump = kind == "bumper";
            float t = (bump ? 4 : 12) * k, b = (bump ? 12 : 4) * k;
            p.AddArc(x, y, 2 * t, 2 * t, 180, 90);
            p.AddArc(x + w - 2 * t, y, 2 * t, 2 * t, 270, 90);
            p.AddArc(x + w - 2 * b, y + h - 2 * b, 2 * b, 2 * b, 0, 90);
            p.AddArc(x, y + h - 2 * b, 2 * b, 2 * b, 90, 90);
            p.CloseFigure();
        }
        else p.AddEllipse(x, y, w, h);
        return p;
    }

    static void SymbolHoles(Graphics g, string kind, float cx, float cy, float k)
    {
        using (var pen = new Pen(Color.White, 1.6f * k) { LineJoin = LineJoin.Round })
        {
            if (kind == "view")
            {
                var back = new RectangleF(cx - 6.5f * k, cy - 5.5f * k, 9 * k, 7 * k);
                var front = new RectangleF(cx - 2.5f * k, cy - 1.5f * k, 9 * k, 7 * k);
                using (var fp = RoundRect(front, 1.6f * k))
                using (var bp = RoundRect(back, 1.6f * k))
                {
                    var st = g.Save();
                    g.SetClip(fp, CombineMode.Exclude);
                    g.DrawPath(pen, bp);
                    g.Restore(st);
                    g.DrawPath(pen, fp);
                }
            }
            else if (kind == "menu")
            {
                for (int d = -4; d <= 4; d += 4)
                    using (var p = RoundRect(new RectangleF(cx - 5.5f * k, cy + (d - 0.9f) * k, 11 * k, 1.8f * k), 0.9f * k)) g.FillPath(Brushes.White, p);
            }
        }
    }

    static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = 2 * rad;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    static void HoleText(Graphics g, string text, Font f, float cx, float cy)
    {
        using (var p = new GraphicsPath())
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
        {
            p.AddString(text, f.FontFamily, (int)f.Style, f.Size, PointF.Empty, sf);
            var b = p.GetBounds();
            using (var m = new Matrix())
            {
                m.Translate(cx - (b.X + b.Width / 2), cy - (b.Y + b.Height / 2));
                p.Transform(m);
            }
            g.FillPath(Brushes.White, p);
        }
    }
}
