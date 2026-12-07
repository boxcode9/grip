// Octo - the logo as glass (12-05, H9: "if it's possible change the logo to glassy something"): the
// octopus inside a bead of violet glass. The bead is see-through (what is under it tints it), lit from
// the top left like every other piece of glass here: a crisp highlight along the upper edge, the light
// gathered again at the bottom (a caustic), a bright rim, and violet light cast on what it lies on.
// Used for the Settings window's top bar and its window icon (taskbar, Alt+Tab). The tray icon stays
// the flat octopus: at 16 px it has to show the mode by its colour, and glass does not survive there.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MacLogo
{
    /// The glass's own colour.
    internal static readonly Color Violet = Color.FromArgb(139, 92, 246);

    /// The bead's outline: a superellipse (no straight sides, no corner where the curve begins), so
    /// it stays round and even at 256 px, where a rounded rectangle's corners show.
    internal static GraphicsPath Bead(RectangleF r)
    {
        const int N = 96;
        const double Power = 2.0 / 3.9;
        var pts = new PointF[N];
        float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, hx = r.Width / 2, hy = r.Height / 2;
        for (int i = 0; i < N; i++)
        {
            double a = 2 * Math.PI * i / N, c = Math.Cos(a), sn = Math.Sin(a);
            pts[i] = new PointF(cx + hx * (float)(Math.Sign(c) * Math.Pow(Math.Abs(c), Power)), cy + hy * (float)(Math.Sign(sn) * Math.Pow(Math.Abs(sn), Power)));
        }
        var p = new GraphicsPath();
        p.AddPolygon(pts);
        return p;
    }

    /// The bead with the octopus in it, in tr (a square). s: UI scale. cast: its coloured shadow (off
    /// for an icon, which has no room around it).
    public static void Paint(Graphics g, RectangleF tr, float s, bool cast)
    {
        var st = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        float w = tr.Width;
        Color deep = Color.FromArgb(76, 40, 190), light = Theme.Mix(Violet, Color.White, 0.42f);

        // violet light on the surface under it, a little below (the light comes from above)
        if (cast)
            for (int i = 4; i >= 1; i--)
                using (var sp = Bead(new RectangleF(tr.X - i * 0.9f * s, tr.Y + (0.6f + i * 1.1f) * s, w + i * 1.8f * s, w)))
                using (var sb = new SolidBrush(Color.FromArgb(30 - i * 6, Violet.R, Violet.G, Violet.B)))
                    g.FillPath(sb, sp);

        using (var path = Bead(tr))
        {
            // the body: see-through violet, lighter where the light enters, deeper below
            using (var lg = new LinearGradientBrush(new RectangleF(tr.X, tr.Y - 1, w, w + 2), Color.White, Color.Black, 90f))
            {
                lg.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(232, light), Color.FromArgb(222, Violet), Color.FromArgb(236, deep) },
                    Positions = new[] { 0f, 0.46f, 1f }
                };
                g.FillPath(lg, path);
            }
            var clip = g.Save();
            g.SetClip(path, CombineMode.Intersect);
            // the caustic: light that went through the bead gathers along its lower edge
            var cr = new RectangleF(tr.X + w * 0.04f, tr.Y + w * 0.52f, w * 0.92f, w * 0.80f);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(cr);
                using (var pg = new PathGradientBrush(gp))
                {
                    pg.CenterPoint = new PointF(cr.X + cr.Width * 0.5f, cr.Y + cr.Height * 0.56f);
                    pg.CenterColor = Color.FromArgb(120, 226, 200, 255);
                    pg.SurroundColors = new[] { Color.FromArgb(0, 226, 200, 255) };
                    g.FillPath(pg, gp);
                }
            }
            // the highlight: soft light entering through the top, strongest left of centre
            var hr = new RectangleF(tr.X - w * 0.22f, tr.Y - w * 0.52f, w * 1.30f, w * 1.04f);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(hr);
                using (var pg = new PathGradientBrush(gp))
                {
                    pg.CenterPoint = new PointF(hr.X + hr.Width * 0.46f, hr.Y + hr.Height * 0.50f);
                    pg.CenterColor = Color.FromArgb(132, 255, 255, 255);
                    pg.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                    g.FillPath(pg, gp);
                }
            }
            // a glint where the light source shows in the corner
            var gr = new RectangleF(tr.X + w * 0.13f, tr.Y + w * 0.09f, w * 0.30f, w * 0.13f);
            using (var gp = new GraphicsPath())
            {
                gp.AddEllipse(gr);
                using (var pg = new PathGradientBrush(gp))
                {
                    pg.CenterColor = Color.FromArgb(150, 255, 255, 255);
                    pg.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                    g.FillPath(pg, gp);
                }
            }
            g.Restore(clip);
        }
        // the rim: bright where the top-left catches the light, a return of light at the bottom right,
        // and a hair of shade just inside it so the edge reads as thickness
        float rw = Math.Max(1f, w / 44f);
        var ri = RectangleF.Inflate(tr, -rw / 2, -rw / 2);
        using (var rp = Bead(ri))
        using (var lg = new LinearGradientBrush(RectangleF.Inflate(tr, 1, 1), Color.White, Color.White, 52f))
        {
            lg.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(210, 255, 255, 255), Color.FromArgb(70, 255, 255, 255), Color.FromArgb(34, 255, 255, 255), Color.FromArgb(120, 240, 225, 255) },
                Positions = new[] { 0f, 0.36f, 0.66f, 1f }
            };
            using (var pen = new Pen(lg, rw)) g.DrawPath(pen, rp);
        }
        if (w >= 40)
        {
            var di = RectangleF.Inflate(tr, -rw * 1.5f, -rw * 1.5f);
            using (var dp = Bead(di))
            using (var pen = new Pen(Color.FromArgb(20, 40, 16, 110), rw))
                g.DrawPath(pen, dp);
        }

        // the octopus, inside the glass: a soft shade of the glass's own deep colour under it
        int os = Math.Max(12, (int)Math.Round(w * 0.74f));
        float ox = tr.X + (w - os) / 2f, oy = tr.Y + (w - os) / 2f + w * 0.02f;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        using (var shade = TrayArt.OctoBitmap(os, Color.FromArgb(52, 22, 140), false, Color.Empty))
        using (var ia = new ImageAttributes())
        {
            var cm = new ColorMatrix();
            cm.Matrix33 = 0.34f;
            ia.SetColorMatrix(cm);
            g.DrawImage(shade, new Rectangle((int)Math.Round(ox), (int)Math.Round(oy + Math.Max(1f, w * 0.045f)), os, os), 0, 0, os, os, GraphicsUnit.Pixel, ia);
        }
        using (var octo = TrayArt.OctoBitmap(os, Color.FromArgb(252, 250, 255), false, Color.Empty))
            g.DrawImage(octo, new Rectangle((int)Math.Round(ox), (int)Math.Round(oy), os, os));
        g.Restore(st);
    }

    /// The bead on its own, size x size (transparent around it).
    public static Bitmap Picture(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                float pad = Math.Max(0.5f, size / 32f);
                Paint(g, new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad), size / 32f, false);
            }
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    /// A window icon in every size Windows asks for: the bead from 24 px up, the plain octopus under
    /// that (the taskbar's and title bar's small icon: too small for glass). Caller owns it.
    public static Icon WindowIcon()
    {
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var pngs = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++)
            using (var b = sizes[i] < 24 ? TrayArt.OctoBitmap(sizes[i], TrayArt.Dictation, false, Color.Empty) : Picture(sizes[i]))
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                pngs[i] = ms.ToArray();
            }
        using (var ico = new MemoryStream())
        {
            var w = new BinaryWriter(ico);
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int at = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(at);
                at += pngs[i].Length;
            }
            for (int i = 0; i < sizes.Length; i++) w.Write(pngs[i]);
            w.Flush();
            ico.Position = 0;
            return new Icon(ico);
        }
    }
}
