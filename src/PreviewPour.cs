// Octo - --gpurender: the liquid motion of menus (LiquidGhost), as film strips over the sample screen:
// gpu-pour-open.png (the tray menu pouring out of the pointer's corner), gpu-pour-sub.png (a submenu
// out of its parent row's edge) and gpu-pour-close.png (the menu draining away). Each cell is one
// frame, drawn by the same frame program the render thread plays, at the time written under it.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static partial class Preview
{
    static void RenderGpuPour(string outDir)
    {
        if (!GpuHost.Available) return;
        try
        {
            foreach (bool bright in new[] { false, true })
            {
                var sc = TrayScene(1f, bright, false);
                try
                {
                    Rectangle at = sc.Menus[0].At;
                    using (var with = Compose(sc))
                    using (var bg = new Bitmap(sc.W, sc.H, PixelFormat.Format32bppArgb))
                    using (var face = with.Clone(at, PixelFormat.Format32bppArgb))
                    {
                        using (var g = Graphics.FromImage(bg)) { Screenful(g, sc.W, sc.H, sc.K, sc.Bright); if (sc.Content != null) sc.Content(g); }
                        string tag = bright ? "-bright" : "";
                        // the pointer at the menu's lower right corner, as a tray menu opens
                        var drop = Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22);
                        PourStrip(outDir, "gpu-pour-open" + tag, bg, face, at, drop, false, Pour.Open, new[] { 0.012f, 0.035f, 0.06f, 0.09f, 0.13f, 0.19f, 0.40f });
                        PourStrip(outDir, "gpu-pour-close" + tag, bg, face, at, drop, false, Pour.Drain, new[] { 0f, 0.02f, 0.04f, 0.065f, 0.095f, 0.14f });
                        if (!bright)
                        {
                            var row = new Rectangle(at.X - 200, at.Y + 120, 200, 30);
                            PourStrip(outDir, "gpu-pour-sub", bg, face, at, Liquid.SlitAt(at, row, 12), true, Pour.Open, new[] { 0.012f, 0.035f, 0.06f, 0.09f, 0.13f, 0.19f, 0.40f });
                        }
                    }
                }
                finally
                {
                    if (sc.Cleanup != null) sc.Cleanup();
                    TrayMenu.PreviewScale = 0;
                }
            }
        }
        catch (Exception ex) { Log.Write("app", "pour previews failed: " + ex); }
    }

    static void PourStrip(string outDir, string name, Bitmap bg, Bitmap face, Rectangle at, RectangleF drop, bool leadX, int mode, float[] times)
    {
        int pad = Liquid.Pad(at, 1f);
        var win = Rectangle.Intersect(Rectangle.Inflate(at, pad, pad), new Rectangle(0, 0, bg.Width, bg.Height));
        int[] back = Cut(bg, win);
        var p = new Pour();
        p.Mode = mode;
        var a = new RectangleF(at.X - win.X, at.Y - win.Y, at.Width, at.Height);
        var d = new RectangleF(drop.X - win.X, drop.Y - win.Y, drop.Width, drop.Height);
        p.From = mode == Pour.Open ? d : a;
        p.To = mode == Pour.Open ? a : d;
        p.FromRadius = mode == Pour.Open ? Math.Min(d.Width, d.Height) / 2 : TrayMenu.Radius;
        p.ToRadius = mode == Pour.Open ? TrayMenu.Radius : Math.Min(d.Width, d.Height) / 2;
        p.LeadX = leadX; p.Picture = true; p.K = 1;
        p.Sec = mode == Pour.Open ? Liquid.PourSec(p.From, p.To, leadX) : Liquid.DrainSec;
        int cw = win.Width, ch = win.Height + 22;
        using (var strip = new Bitmap(cw * times.Length, ch, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(strip))
        using (var f = new Font("Segoe UI", 12f, GraphicsUnit.Pixel))
        {
            g.Clear(Color.FromArgb(24, 24, 26));
            for (int i = 0; i < times.Length; i++)
            {
                g.DrawImage(bg, new Rectangle(i * cw, 0, win.Width, win.Height), win, GraphicsUnit.Pixel);
                using (var frame = LiquidGhost.FrameForTest(p, win.Size, back, face, times[i]))
                {
                    if (frame == null) return;
                    g.CompositingMode = CompositingMode.SourceOver;
                    g.DrawImage(frame, i * cw, 0, win.Width, win.Height);
                }
                g.DrawString((int)Math.Round(times[i] * 1000) + " ms" + (times[i] >= p.Sec ? " (landed, " + (int)Math.Round(p.Sec * 1000) + ")" : ""), f, Brushes.White, i * cw + 8, win.Height + 3);
            }
            strip.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }
}
