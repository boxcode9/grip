// Octo - "--render": the Liquid Glass material itself (glass-material-*.png), over a sharp
// colourful backdrop so the lensing at the edges, the rim light and the tint levels are visible.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static partial class Preview
{
    static partial void RenderGlass(string outDir)
    {
        int lv0 = (int)Math.Round(Glass.Level * 100);
        bool fw = false;
        foreach (var lv in new[] { 0, 35, 100, -1 })
        {
            if (lv < 0) GlassTest(outDir, "glass-material-solid", 1f, 35, true);
            else GlassTest(outDir, "glass-material-" + lv, 1f, lv, false);
        }
        GlassTest(outDir, "glass-material-35-150", 1.5f, 35, false);
        // build cost of one fresh piece (what an open pays once; later draws hit the cache)
        var sb = new System.Text.StringBuilder();
        foreach (float k in new[] { 1f, 1.5f })
        {
            int w = (int)(784 * k), h = (int)(576 * k);
            using (var bg = GlassBackdrop(w, h, k))
            using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, w, h), 20f * k))
            using (var under = src.Under(new Rectangle(0, 0, w, h)))
            using (var canvas = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(canvas))
            using (var disc = new GraphicsPath())
            {
                disc.AddEllipse(180 * k, 40 * k, 424 * k, 424 * k);
                LiquidEngine.Clear();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Glass.Liquid(g, disc, under, 0.5f, k);
                double first = sw.Elapsed.TotalMilliseconds;
                sw.Restart();
                Glass.Liquid(g, disc, under, 0.5f, k);
                sb.AppendLine("k=" + k + " disc 424: build " + first.ToString("0.0") + " ms, cached " + sw.Elapsed.TotalMilliseconds.ToString("0.00") + " ms");
            }
        }
        File.WriteAllText(Path.Combine(outDir, "glass-timing.txt"), sb.ToString());
        Glass.Configure(lv0, fw);
    }

    /// A sharp test backdrop: colour bands, stripes and text (so bending shows), with glass pieces on top.
    static Bitmap GlassBackdrop(int w, int h, float k)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(40, 70, 170), Color.FromArgb(220, 90, 60), 20f))
            {
                br.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(28, 60, 160), Color.FromArgb(120, 60, 170), Color.FromArgb(230, 110, 70), Color.FromArgb(250, 200, 90) },
                    Positions = new[] { 0f, 0.4f, 0.75f, 1f }
                };
                g.FillRectangle(br, 0, 0, w, h);
            }
            using (var pen = new Pen(Color.FromArgb(150, 255, 255, 255), 2 * k))
                for (int x = -h; x < w; x += (int)(26 * k)) g.DrawLine(pen, x, 0, x + h, h);
            using (var f = new Font("Segoe UI", 15 * k, FontStyle.Bold, GraphicsUnit.Pixel))
                for (int y = (int)(10 * k), i = 0; y < h; y += (int)(30 * k), i++)
                    g.DrawString("Liquid Glass  ·  octo  ·  refraction  ·  Liquid Glass  ·  octo  ·  refraction", f, i % 2 == 0 ? Brushes.White : Brushes.Black, -i * 40 * k % (200 * k), y);
            g.FillEllipse(Brushes.White, 70 * k, 150 * k, 90 * k, 90 * k);
            g.FillRectangle(Brushes.Black, 520 * k, 30 * k, 60 * k, 220 * k);
        }
        return bmp;
    }

    static void GlassTest(string outDir, string name, float k, int level, bool solidLook)
    {
        int w = (int)(720 * k), h = (int)(300 * k);
        Glass.Configure(level, false);
        using (var bg = GlassBackdrop(w, h, k))
        using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, w, h), 18f * k))
        using (var under = src.Under(new Rectangle(0, 0, w, h)))
        using (var outImg = (Bitmap)bg.Clone())
        {
            var back = solidLook ? null : under;
            using (var g = Graphics.FromImage(outImg))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var card = new RectangleF(40 * k, 40 * k, 300 * k, 140 * k);
                var pill = new RectangleF(40 * k, 206 * k, 300 * k, 54 * k);
                var lens = new RectangleF(390 * k, 60 * k, 180 * k, 180 * k);
                var knob = new RectangleF(606 * k, 110 * k, 80 * k, 50 * k);
                using (var p = Glass.Squircle(card, 26 * k))
                {
                    using (var s = Glass.Shadow(p, 12 * k)) s.Draw(g, 0, 8 * k, 0.25f);
                    Glass.Liquid(g, p, back, src.Lum(card), k);
                }
                using (var p = Glass.Capsule(pill)) Glass.Liquid(g, p, back, src.Lum(pill), k);
                using (var p = new GraphicsPath())
                {
                    p.AddEllipse(lens);
                    Glass.Liquid(g, p, back, src.Lum(lens), k, new LiquidOptions { TintScale = 0.12f, Magnify = 1.15f, Bezel = 22, Refract = 16 });
                }
                using (var p = Glass.Capsule(knob)) Glass.Liquid(g, p, back, src.Lum(knob), k, new LiquidOptions { TintScale = 0.2f, Bezel = 12, Refract = 9 });
                using (var f = Fonts.UiPt(15f * k * 0.75f, 600))
                using (var f2 = Fonts.UiPt(11f * k * 0.75f, 400))
                {
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString("Couch mode on", f, Brushes.White, card.X + 24 * k, card.Y + 40 * k);
                    using (var b2 = new SolidBrush(Theme.Mac.Label2))
                        g.DrawString("glass " + (solidLook ? "solid" : level.ToString()) + "  ·  k " + k, f2, b2, card.X + 24 * k, card.Y + 70 * k);
                    g.DrawString("Settings", f, Brushes.White, pill.X + 24 * k, pill.Y + 15 * k);
                }
            }
            outImg.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }
}
