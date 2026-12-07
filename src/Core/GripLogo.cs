// Grip - the logo ("Cradle", picked by H9 on 2026-12-06 from design\logo-grip-3.html): his GameSir
// X5s's two glass grips holding a violet screen with a pointer on it. The pictures are rendered from
// that page (brand\grip-logo-source.html, function x8) at every icon size and travel inside the exe
// (brand\grip-<size>.png), so the app shows exactly what H9 approved. 24 px and under are their own
// simplified drawing, not shrunk copies. Pictures are cached; At() hands out copies the caller owns.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;

static class GripLogo
{
    /// The sizes that ship (ascending).
    public static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    static readonly Dictionary<int, Bitmap> pics = new Dictionary<int, Bitmap>();
    static readonly object gate = new object();

    static Bitmap Shipped(int size)
    {
        Bitmap b;
        if (pics.TryGetValue(size, out b)) return b;
        b = null;
        try
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("grip-" + size + ".png"))
                if (s != null)
                    using (var tmp = new Bitmap(s)) b = new Bitmap(tmp);           // detached from the stream
        }
        catch (Exception fx) { Fault.Note("grip logo " + size, fx); b = null; }
        pics[size] = b;
        return b;
    }

    /// True when every shipped size loaded (tests).
    public static bool Loaded
    {
        get { lock (gate) { foreach (int n in Sizes) if (Shipped(n) == null) return false; return true; } }
    }

    /// The logo at size x size px: the shipped picture when there is one, else the next bigger one
    /// scaled down (high quality). Never null (an empty picture if the resources are missing).
    /// Caller owns it.
    public static Bitmap At(int size)
    {
        size = Math.Max(1, size);
        lock (gate)
        {
            Bitmap src = null;
            foreach (int n in Sizes) if (n >= size && (src = Shipped(n)) != null) break;
            if (src == null) for (int i = Sizes.Length - 1; i >= 0 && src == null; i--) src = Shipped(Sizes[i]);
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
            if (src == null) return bmp;
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                if (src.Width == size) g.DrawImageUnscaled(src, 0, 0);
                else
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);                      // no dark fringe at the edges
                        g.DrawImage(src, new Rectangle(0, 0, size, size), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                    }
                }
            }
            return bmp;
        }
    }

    /// Draws the logo into r (a square), from the shipped size closest above it.
    public static void Paint(Graphics g, RectangleF r)
    {
        int px = Math.Max(1, (int)Math.Ceiling(Math.Max(r.Width, r.Height)));
        using (var b = At(px))
        {
            var st = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(b, r);
            g.Restore(st);
        }
    }

    /// A window icon with every shipped size (taskbar, title bar, Alt+Tab). Caller owns it.
    public static Icon WindowIcon()
    {
        var pngs = new List<byte[]>();
        var sizes = new List<int>();
        foreach (int n in Sizes)
            using (var b = At(n))
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
                sizes.Add(n);
            }
        using (var ico = new MemoryStream())
        {
            var w = new BinaryWriter(ico);
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Count);
            int at = 6 + 16 * sizes.Count;
            for (int i = 0; i < sizes.Count; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(at);
                at += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
            w.Flush();
            ico.Position = 0;
            return new Icon(ico);
        }
    }

    /// The tray picture: the logo, the mode dot bottom-right and the gamepad dot top-right (each with
    /// a thin clear ring, as before), the whole logo at half strength when paused. Caller owns it.
    public static Bitmap Tray(int size, Color mode, bool sleep, Color pad)
    {
        int s = Math.Max(16, size);
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppPArgb);
        using (var logo = At(s))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            if (sleep)
                using (var ia = new ImageAttributes())
                {
                    var cm = new ColorMatrix { Matrix33 = 0.5f };
                    ia.SetColorMatrix(cm);
                    g.DrawImage(logo, new Rectangle(0, 0, s, s), 0, 0, s, s, GraphicsUnit.Pixel, ia);
                }
            else g.DrawImageUnscaled(logo, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float d = TrayArt.DotSize(s), gap = s <= 20 ? 1f : 1.5f;
            if (mode.A > 0) Dot(g, TrayArt.ModeDotCentre(s), d, gap, mode);
            if (pad.A > 0) Dot(g, new PointF(s - d / 2f, d / 2f), d, gap, pad);
        }
        return bmp;
    }

    static void Dot(Graphics g, PointF c, float d, float gap, Color col)
    {
        // the clear ring: punch the logo out (SourceCopy writes transparent), then the dot over it
        var mode = g.CompositingMode;
        g.CompositingMode = CompositingMode.SourceCopy;
        float o = d + 2 * gap;
        using (var clear = new SolidBrush(Color.Transparent)) g.FillEllipse(clear, c.X - o / 2f, c.Y - o / 2f, o, o);
        g.CompositingMode = mode;
        using (var b = new SolidBrush(col)) g.FillEllipse(b, c.X - d / 2f, c.Y - d / 2f, d, d);
    }
}
