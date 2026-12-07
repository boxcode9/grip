// Octo - --render for the glass popups: the Osd HUD, the quick menu, the pointer ring, the tray icons
// and the tray hover card, each at 100 % and 150 %, over the sample desktop with real glass made from
// it; the HUD / card / ring again at Clear (level 0) and Tinted over a bright busy backdrop. Also
// overlays-cost.txt (frame costs, and what the engine's cache holds after each surface closes).
// Nothing is shown on screen.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;

static partial class Preview
{
    static partial void RenderOverlays(string outDir)
    {
        var cost = new StringBuilder();
        foreach (float k in new[] { 1f, 1.5f })
        {
            string pct = "-" + (int)(k * 100);
            OsdShot(outDir, "osd-couch-on" + pct, "Couch Mode On", "Playnite  ·  Stays Awake", TrayArt.Pad, k);
            OsdShot(outDir, "osd-couch-off" + pct, "Couch Mode Off", "", TrayArt.Paused, k);
            OsdShot(outDir, "osd-ls-on" + pct, "Lossless Scaling On", "", TrayArt.Scaling, k);
            OsdShot(outDir, "osd-ls-off" + pct, "Lossless Scaling Off", "", TrayArt.Paused, k);
            OsdShot(outDir, "osd-mics-muted" + pct, "Mics Muted", "2 Mics", TrayArt.Paused, k);
            OsdShot(outDir, "osd-mics-on" + pct, "Mics On", "2 Mics", TrayArt.Pad, k);
            OsdShot(outDir, "osd-keep-awake" + pct, "Keep Awake On", "", TrayArt.Pad, k);
            OsdShot(outDir, "osd-mode-flip" + pct, "Scaling", "Claude  ·  For Now", TrayArt.Scaling, k);
            OsdShot(outDir, "osd-mode-auto" + pct, "Scaling", "Notepad  ·  Auto", TrayArt.Scaling, k);
            OsdShot(outDir, "osd-pad-connected" + pct, "Gamepad Connected", "Pad Mouse Off  ·  " + Lg.PadCombo, TrayArt.Pad, k);
            OsdShot(outDir, "osd-pad-on" + pct, "Pad Mouse On", Lg.PadCombo + " to Turn Off", TrayArt.Pad, k);
            OsdShot(outDir, "osd-pad-off" + pct, "Pad Mouse Off", Lg.PadCombo + " to Turn On", TrayArt.Paused, k);
            OsdShot(outDir, "osd-running" + pct, "Grip Running", "Dictation  ·  Claude", TrayArt.Dictation, k);
            OsdShot(outDir, "osd-error" + pct, "Couldn't start Playnite", "The system cannot find the file specified", TrayArt.Paused, k);
            LevelsShot(outDir, "osd-levels-bright" + pct, k);

            var labels = QuickLabels();
            QuickShot(outDir, "quick-menu-empty" + pct, labels, -1, null, k);
            QuickShot(outDir, "quick-menu-pick-up" + pct, labels, 0, null, k);
            QuickShot(outDir, "quick-menu-pick-right" + pct, labels, 2, null, k);
            QuickShot(outDir, "quick-menu-pick-upleft" + pct, labels, 7, null, k);
            var glide = new QuickMotion { Angle = QuickMenuOverlay.SlotAngle(2) + 0.45f, Lens = 1f, Stretch = 0.16f, Hub = 0.5f };
            glide.Pop[2] = 0.45f; glide.Pop[3] = 0.55f;
            QuickShot(outDir, "quick-menu-gliding" + pct, labels, 3, glide, k);
            GlideStrip(outDir, "quick-menu-glide-strip" + pct, labels, k);

            float[] ts = { 0.10f, 0.30f, 0.70f };
            for (int i = 0; i < ts.Length; i++) RingShot(outDir, "pointer-ring-t" + i + pct, ts[i], k, -2);
            RingShot(outDir, "pointer-ring-clear" + pct, 0.40f, k, 0);
            RingShot(outDir, "pointer-ring-tinted" + pct, 0.40f, k, 100);
            RingShot(outDir, "pointer-ring-solid" + pct, 0.40f, k, -1);

            TipShot(outDir, "traytip" + pct, "Grip - dictation (claude.exe) · pad on · LS on", TrayArt.Dictation, false, k);
            TipShot(outDir, "traytip-paused" + pct, "Grip - paused · pad paused", TrayArt.Paused, true, k);
            cost.AppendLine(OverlayCost(k));
        }
        // the names the base preview uses, glass versions
        QuickShot(outDir, "quick-menu", QuickLabels(), 2, null, 1f);
        RingShot(outDir, "pointer-ring", 0.30f, 1f, -2);
        TrayShots(outDir);
        cost.AppendLine(CacheAfterClose());
        File.WriteAllText(Path.Combine(outDir, "overlays-cost.txt"), cost.ToString());
    }

    static string[] QuickLabels()
    {
        string ini = Path.Combine(Path.GetDirectoryName(System.Windows.Forms.Application.ExecutablePath), "octo.ini");
        var qpc = PadConfig.From(Ini.Parse(File.Exists(ini) ? File.ReadAllText(ini) : ""));
        var l = new string[8];
        for (int i = 0; i < 8; i++) l[i] = qpc.QuickLabel[i];
        return l;
    }

    /// The popup at the top-centre of a sample screen's top strip (the white window is the hard case).
    static void OsdShot(string outDir, string name, string title, string sub, Color tint, float k)
    {
        int W = (int)(980 * k), H = (int)(150 * k);
        var wa = new Rectangle(0, 0, W, H);
        var c = Osd.Content(title, sub, tint, null);
        SizeF cap = HudArt.Measure(c, k, Math.Min(W - 48 * k, 560 * k));
        Rectangle win = Osd.Place(wa, cap, k);
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            using (var src = GlassSource.FromImage(screen, wa, 18f * k))
            using (var card = HudArt.Render(c, cap, k, src, win))
            using (var g = Graphics.FromImage(screen))
                g.DrawImage(card, win.X, win.Y, card.Width, card.Height);
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// The HUD and the tray card over a white page at Clear (0), 15, the default (35), Tinted (100) and
    /// solid: the text floor shows at Clear, half at 15, and is gone by the default.
    static void LevelsShot(string outDir, string name, float k)
    {
        int lv0 = (int)Math.Round(Glass.Level * 100);
        int[] levels = { 0, 15, 35, 100, -1 };
        int W = (int)(820 * k), rowH = (int)(96 * k), H = rowH * levels.Length;
        using (var sheet = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(sheet))
                for (int r = 0; r < levels.Length; r++)
                {
                    int lv = levels[r];
                    Glass.Configure(lv < 0 ? 35 : lv, false);
                    using (var bg = BrightPage(W, rowH, k))
                    {
                        string tag = lv < 0 ? "solid" : "glass " + lv;
                        var c = Osd.Content("Couch mode on", tag + "  ·  Playnite Fullscreen  ·  PC stays awake", TrayArt.Pad, null);
                        SizeF cap = HudArt.Measure(c, k, 430 * k);
                        Size ws = HudArt.WindowSize(cap, k);
                        var win = new Rectangle((int)(6 * k), (int)(-4 * k), ws.Width, ws.Height);
                        string title, sub;
                        TrayTip.Split("Grip - dictation (claude.exe) · pad on", out title, out sub);
                        Bitmap octo;
                        float kc = k * TrayTip.Compact;
                        var tc = TrayTip.Card(title, sub, TrayArt.Dictation, false, kc, out octo);
                        SizeF tcap = HudArt.Measure(tc, kc, 300 * kc);
                        Size tws = HudArt.WindowSize(tcap, kc);
                        var twin = new Rectangle(W - tws.Width - (int)(4 * k), (int)(-4 * k), tws.Width, tws.Height);
                        using (octo)
                        using (var src = lv < 0 ? null : GlassSource.FromImage(bg, new Rectangle(0, 0, W, rowH), 18f * k))
                        using (var card = HudArt.Render(c, cap, k, src, win))
                        using (var tip = HudArt.Render(tc, tcap, kc, src, twin))
                        using (var gb = Graphics.FromImage(bg))
                        {
                            gb.DrawImage(card, win.X, win.Y, card.Width, card.Height);
                            gb.DrawImage(tip, twin.X, twin.Y, tip.Width, tip.Height);
                        }
                        g.DrawImage(bg, 0, r * rowH, W, rowH);
                    }
                }
            sheet.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
        Glass.Configure(lv0, false);
    }

    /// A white document window: dark text lines, a pale selection band and a coloured link (the hard
    /// case for clear glass).
    static Bitmap BrightPage(int w, int h, float k)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        using (var f = new Font("Segoe UI", 14f * k, GraphicsUnit.Pixel))
        using (var ink = new SolidBrush(Color.FromArgb(30, 30, 34)))
        using (var link = new SolidBrush(Color.FromArgb(0, 102, 204)))
        using (var sel = new SolidBrush(Color.FromArgb(200, 222, 255)))
        {
            g.Clear(Color.White);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.FillRectangle(sel, 0, 40 * k, w, 20 * k);
            for (int y = (int)(4 * k), i = 0; y < h; y += (int)(19 * k), i++)
            {
                g.DrawString("The quick brown fox jumps over the lazy dog  ·  Sample document text in a bright window  ·  12:34", f, ink, 8 * k - i * 23 * k % (90 * k), y);
                g.DrawString("octo.ini", f, link, 330 * k + i * 37 * k % (120 * k), y);
            }
        }
        return bmp;
    }

    /// The quick menu centred on a sample desktop, glass made from it. m = null: settled on that pick.
    static void QuickShot(string outDir, string name, string[] labels, int sel, QuickMotion m, float k)
    {
        int S = (int)(QuickMenuOverlay.Logical * k), W = (int)(620 * k), H = (int)(520 * k);
        var win = new Rectangle((W - S) / 2, (H - S) / 2, S, S);
        var v = new QuickView { Sel = sel };
        for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, W, H), 22f * k))
            using (var fx = new QuickFx())
            {
                fx.Backdrop = src.Under(win);
                float R = QuickMenuOverlay.DiscR * k;
                fx.Lum = src.Lum(new RectangleF(win.X + S / 2f - R, win.Y + S / 2f - R, 2 * R, 2 * R));
                Bitmap menu;
                if (m == null)
                {
                    var pop = new float[8];
                    if (sel >= 0) pop[sel] = 1;
                    menu = QuickMenuOverlay.Render(v, pop, S, k, fx);
                }
                else menu = QuickMenuOverlay.Render(v, m, S, k, fx);
                using (menu)
                using (var g = Graphics.FromImage(screen))
                    g.DrawImage(menu, win.X, win.Y, S, S);
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// The lens gliding from Record clip (right-up) to Lossless Scaling (right): five crops of the ring
    /// at 0, 25, 50, 75 and 100 % of the way, so the cross-fade and the magnified labels show.
    static void GlideStrip(string outDir, string name, string[] labels, float k)
    {
        int S = (int)(QuickMenuOverlay.Logical * k);
        var v = new QuickView { Sel = 2 };
        for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
        float[] fs = { 0f, 0.25f, 0.5f, 0.75f, 1f };
        int cw = (int)(150 * k), ch = (int)(230 * k);
        using (var strip = new Bitmap(cw * fs.Length, ch, PixelFormat.Format32bppArgb))
        using (var screen = new Bitmap(S, S, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, S, S, 14f * k);
            using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, S, S), 22f * k))
            using (var fx = new QuickFx())
            using (var gs = Graphics.FromImage(strip))
            {
                fx.Backdrop = src.Under(new Rectangle(0, 0, S, S));
                fx.Lum = 0.5f;
                for (int i = 0; i < fs.Length; i++)
                {
                    float f = fs[i];
                    var m = new QuickMotion { Angle = QuickMenuOverlay.SlotAngle(1) + f * (float)(Math.PI / 4), Lens = 1f, Stretch = f > 0 && f < 1 ? 0.12f : 0, Hub = 1 };
                    m.Pop[1] = 1 - f; m.Pop[2] = f;
                    v.Sel = f < 0.5f ? 1 : 2;
                    using (var menu = QuickMenuOverlay.Render(v, m, S, k, fx))
                    using (var frame = (Bitmap)screen.Clone())
                    {
                        using (var g = Graphics.FromImage(frame)) g.DrawImage(menu, 0, 0, S, S);
                        int cx = (int)(S / 2f + QuickMenuOverlay.SlotR * k * 0.85f), cy = (int)(S / 2f - QuickMenuOverlay.SlotR * k * 0.42f);
                        gs.DrawImage(frame, new Rectangle(i * cw, 0, cw, ch), new Rectangle(cx - cw / 2, cy - ch / 2, cw, ch), GraphicsUnit.Pixel);
                    }
                }
            }
            strip.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// The pointer ring at time t, straddling the blue window's edge and the white one (dark and bright
    /// backdrops). level: 0..100 = that glass level, -1 = solid, -2 = the current level.
    static void RingShot(string outDir, string name, float t, float k, int level)
    {
        int lv0 = (int)Math.Round(Glass.Level * 100);
        if (level >= 0) Glass.Configure(level, false);
        int W = (int)(420 * k), H = (int)(260 * k), S = (int)(PointerRing.Logical * k);
        int px = (int)(W * 0.26f) + (int)(6 * k), py = H / 2;
        var win = new Rectangle(px - S / 2, py - S / 2, S, S);
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, W, H, 14f * k);
            using (var src = level == -1 ? null : GlassSource.FromImage(screen, new Rectangle(0, 0, W, H), 5f * k))
            using (var gl = RingGlass.Build(src, win, S, k))
            using (var ring = PointerRing.Render(S, t, k, gl))
            using (var g = Graphics.FromImage(screen))
            {
                g.DrawImage(ring, win.X, win.Y, S, S);
                Arrow(g, px, py, k);
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
        if (level >= 0) Glass.Configure(lv0, false);
    }

    /// The standard Windows arrow pointer, tip at (x, y).
    static void Arrow(Graphics g, float x, float y, float k)
    {
        float[] pts = { 0, 0, 0, 17, 4, 13, 7, 19.5f, 9.5f, 18.5f, 6.8f, 12.3f, 12, 12.3f };
        var p = new PointF[pts.Length / 2];
        for (int i = 0; i < p.Length; i++) p[i] = new PointF(x + pts[2 * i] * k, y + pts[2 * i + 1] * k);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.FillPolygon(Brushes.White, p);
        using (var pen = new Pen(Color.Black, 1f * k) { LineJoin = LineJoin.Round }) g.DrawPolygon(pen, p);
    }

    /// The tray hover card over the bottom-right of a sample screen, above a dark taskbar with the tray icon.
    static void TipShot(string outDir, string name, string tooltip, Color tint, bool sleep, float k)
    {
        int W = (int)(560 * k), H = (int)(230 * k), bar = (int)(48 * k);
        int icon = k >= 1.5f ? 24 : 16, slot = (int)(32 * k);
        var wa = new Rectangle(0, 0, W, H - bar);
        var iconRect = new Rectangle(W - (int)(150 * k), H - bar + (bar - slot) / 2, slot, slot);
        using (var screen = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen))
            {
                Desktop(g, W, H, 14f * k);
                Taskbar(g, new Rectangle(0, H - bar, W, bar), k, false);
                using (var hover = new SolidBrush(Color.FromArgb(22, 255, 255, 255))) g.FillRectangle(hover, iconRect);
                using (var b = TrayArt.TrayBitmap(icon, sleep ? TrayArt.Paused : tint, sleep, sleep ? TrayArt.Paused : TrayArt.Pad))
                    g.DrawImage(b, iconRect.X + (slot - icon) / 2, iconRect.Y + (slot - icon) / 2, icon, icon);
            }
            string title, sub;
            TrayTip.Split(tooltip, out title, out sub);
            Bitmap octo;
            float kc = k * TrayTip.Compact;
            var c = TrayTip.Card(title, sub, sleep ? Color.Empty : tint, sleep, kc, out octo);
            using (octo)
            {
                SizeF cap = HudArt.Measure(c, kc, Math.Min(wa.Width - 24 * kc, 440 * kc));
                PointF anchor;
                Rectangle win = TrayTip.Place(iconRect, wa, cap, kc, out anchor);
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, W, H), 18f * kc))
                using (var card = HudArt.Render(c, cap, kc, src, win))
                using (var g = Graphics.FromImage(screen))
                    g.DrawImage(card, win.X, win.Y, card.Width, card.Height);
            }
            screen.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
        }
    }

    /// A Windows 11 taskbar strip: a few stand-in tray symbols and the clock.
    static void Taskbar(Graphics g, Rectangle r, float k, bool light)
    {
        using (var b = new SolidBrush(light ? Color.FromArgb(238, 238, 240) : Color.FromArgb(30, 30, 32))) g.FillRectangle(b, r);
        using (var p = new Pen(light ? Color.FromArgb(214, 214, 218) : Color.FromArgb(52, 52, 56))) g.DrawLine(p, r.Left, r.Top, r.Right, r.Top);
        Color ink = light ? Color.FromArgb(28, 28, 30) : Color.White;
        float cy = r.Y + r.Height / 2f;
        string[] sys = { Theme.IcoChevronDown, Theme.IcoGlobe, Theme.IcoVolume };
        float x = r.Right - 230 * k;
        foreach (string s in sys) { Lg.Glyph(g, s, 15 * k, new PointF(x, cy), ink); x += 32 * k; }
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using (var f = new Font("Segoe UI", 12f * k, GraphicsUnit.Pixel))
        using (var b = new SolidBrush(ink))
        {
            var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
            g.DrawString("12:34\n04/12/2026", f, b, new RectangleF(r.Right - 100 * k, r.Y, 88 * k, r.Height), sf);
        }
    }

    /// tray-<mode>-<size>.png (the art the tray shows now) at 16 / 20 / 24 / 32 px, the pad-dot variants,
    /// tray-sheet.png (every state on a dark and a light taskbar, 1:1 and magnified, with the classic art)
    /// and tray-strip.png / tray-strip-x3.png (template vs classic at 1:1 in a taskbar, then x3 nearest).
    static void TrayShots(string outDir)
    {
        string[] modes = { "dictation", "scaling", "other", "paused" };
        int[] sizes = { 16, 20, 24, 32 };
        foreach (string m in modes)
        {
            bool paused = m == "paused";
            Color tint = paused ? TrayArt.Paused : TrayArt.For(m);
            foreach (int n in sizes)
                using (var b = TrayIcon(n, tint, paused, Color.Empty, false))
                    b.Save(Path.Combine(outDir, "tray-" + m + "-" + n + ".png"), ImageFormat.Png);
        }
        foreach (int n in sizes)
        {
            using (var b = TrayIcon(n, TrayArt.Dictation, false, TrayArt.Pad, false))
                b.Save(Path.Combine(outDir, "tray-dictation-" + n + "-paddot.png"), ImageFormat.Png);
            using (var b = TrayIcon(n, TrayArt.Paused, true, TrayArt.Paused, false))
                b.Save(Path.Combine(outDir, "tray-paused-" + n + "-paddot.png"), ImageFormat.Png);
            using (var b = TrayIcon(n, TrayArt.Dictation, false, Color.Empty, true))
                b.Save(Path.Combine(outDir, "tray-dictation-" + n + "-light.png"), ImageFormat.Png);
        }

        // the sheet
        var rows = new[]
        {
            new object[] { "dictation", TrayArt.Dictation, false, Color.Empty },
            new object[] { "scaling", TrayArt.Scaling, false, Color.Empty },
            new object[] { "other", TrayArt.Other, false, Color.Empty },
            new object[] { "paused", TrayArt.Paused, true, Color.Empty },
            new object[] { "dictation + pad", TrayArt.Dictation, false, TrayArt.Pad },
            new object[] { "paused + pad off", TrayArt.Paused, true, TrayArt.Paused },
        };
        const int Mag = 6, cellH = 32 * Mag + 8, label = 130;
        var colX = new int[sizes.Length * 2 + 1];
        colX[0] = label;
        for (int i = 0; i < sizes.Length * 2; i++) colX[i + 1] = colX[i] + sizes[i % sizes.Length] * (Mag + 1) + 22;
        int W = colX[colX.Length - 1] + 8, H = 40 + rows.Length * (cellH + 8) * 2;
        using (var sheet = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(sheet))
        using (var f = new Font("Segoe UI", 13f, GraphicsUnit.Pixel))
        {
            g.Clear(Color.FromArgb(60, 60, 64));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawString("left half: dark taskbar  ·  right half: light taskbar  ·  each: 1:1 then x6   (top block: template, bottom block: classic art)", f, Brushes.White, 8, 10);
            for (int block = 0; block < 2; block++)
                for (int r = 0; r < rows.Length; r++)
                {
                    int y = 40 + (block * rows.Length + r) * (cellH + 8);
                    g.DrawString((block == 0 ? "" : "classic ") + (string)rows[r][0], f, Brushes.White, 8, y + cellH / 2 - 8);
                    for (int side = 0; side < 2; side++)
                    {
                        bool light = side == 1;
                        for (int i = 0; i < sizes.Length; i++)
                        {
                            int x = colX[side * sizes.Length + i], n = sizes[i];
                            using (var bg = new SolidBrush(light ? Color.FromArgb(238, 238, 240) : Color.FromArgb(30, 30, 32))) g.FillRectangle(bg, x, y, colX[side * sizes.Length + i + 1] - x - 6, cellH);
                            using (var b = block == 0 ? TrayIcon(n, (Color)rows[r][1], (bool)rows[r][2], (Color)rows[r][3], light)
                                                      : TrayArt.TrayBitmap(n, (Color)rows[r][1], (bool)rows[r][2], (Color)rows[r][3]))
                            {
                                g.DrawImage(b, x + 4, y + 4, n, n);
                                g.DrawImage(b, new Rectangle(x + 4 + n + 6, y + 4, n * Mag, n * Mag), 0, 0, n, n, GraphicsUnit.Pixel);
                            }
                        }
                    }
                }
            sheet.Save(Path.Combine(outDir, "tray-sheet.png"), ImageFormat.Png);
        }
        TrayStrip(outDir, rows);
    }

    /// Each state at 1:1 in a strip of taskbar, as it sits in the tray: template then classic, dark then
    /// light taskbar, at 16 / 20 / 24 px; and the same x3 (nearest) to judge it.
    static void TrayStrip(string outDir, object[][] rows)
    {
        int[] sizes = { 16, 20, 24 };
        const int slot = 40, labelW = 120, rowH = 34;
        int perSide = rows.Length * slot + 16, W = labelW + 2 * perSide + 12, H = 8 + sizes.Length * 2 * rowH;
        using (var strip = new Bitmap(W, H, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(strip))
            using (var f = new Font("Segoe UI", 11f, GraphicsUnit.Pixel))
            {
                g.Clear(Color.FromArgb(60, 60, 64));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                int y = 8;
                foreach (int n in sizes)
                    for (int block = 0; block < 2; block++, y += rowH)
                    {
                        g.DrawString((block == 0 ? "template " : "classic ") + n + " px", f, Brushes.White, 6, y + 9);
                        for (int side = 0; side < 2; side++)
                        {
                            bool light = side == 1;
                            int x0 = labelW + side * (perSide + 6);
                            using (var bg = new SolidBrush(light ? Color.FromArgb(238, 238, 240) : Color.FromArgb(30, 30, 32))) g.FillRectangle(bg, x0, y, perSide, rowH - 4);
                            for (int r = 0; r < rows.Length; r++)
                                using (var b = block == 0 ? TrayIcon(n, (Color)rows[r][1], (bool)rows[r][2], (Color)rows[r][3], light)
                                                          : TrayArt.TrayBitmap(n, (Color)rows[r][1], (bool)rows[r][2], (Color)rows[r][3]))
                                    g.DrawImageUnscaled(b, x0 + 8 + r * slot + (slot - n) / 2, y + (rowH - 4 - n) / 2);
                        }
                    }
            }
            strip.Save(Path.Combine(outDir, "tray-strip.png"), ImageFormat.Png);
            using (var big = new Bitmap(W * 3, H * 3, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(big))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(strip, 0, 0, W * 3, H * 3);
                }
                big.Save(Path.Combine(outDir, "tray-strip-x3.png"), ImageFormat.Png);
            }
        }
    }

    /// The tray art as TrayFade makes it, with the taskbar shade fixed (renders don't follow this PC's theme).
    static Bitmap TrayIcon(int n, Color tint, bool sleep, Color dot, bool light)
    {
        return TrayArt.TrayBitmap(n, tint, sleep, dot);           // round 5: the Grip logo on either taskbar
    }

    /// Frame costs at scale k (no window): quick menu settled / gliding / opening, HUD and ring frames.
    public static string OverlayCost(float k)
    {
        var sb = new StringBuilder();
        int S = (int)(QuickMenuOverlay.Logical * k);
        var labels = QuickLabels();
        var v = new QuickView { Sel = 2 };
        for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
        using (var screen = new Bitmap(S + 200, S + 200, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, screen.Width, screen.Height, 14f * k);
            var win = new Rectangle(100, 100, S, S);
            var sw = Stopwatch.StartNew();
            using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, screen.Width, screen.Height), 22f * k))
            using (var fx = new QuickFx())
            using (var canvas = new Bitmap(S, S, PixelFormat.Format32bppPArgb))
            {
                fx.Backdrop = src.Under(win);
                double snap = sw.Elapsed.TotalMilliseconds;
                var m = new QuickMotion { Angle = QuickMenuOverlay.SlotAngle(2), Lens = 1 };
                m.Pop[2] = 1;
                double t0 = sw.Elapsed.TotalMilliseconds;
                using (var g = Graphics.FromImage(canvas)) QuickMenuOverlay.Draw(g, v, m, S, k, fx);     // builds chrome + one lens
                double build = sw.Elapsed.TotalMilliseconds - t0;
                for (int i = 0; i < 8; i++) { m.Angle = QuickMenuOverlay.SlotAngle(i); v.Sel = i; m.Pop[i] = 1; using (var g = Graphics.FromImage(canvas)) QuickMenuOverlay.Draw(g, v, m, S, k, fx); m.Pop[i] = 0; }
                double lenses = sw.Elapsed.TotalMilliseconds - t0 - build;
                v.Sel = 2;
                m.Pop[2] = 1;
                sb.AppendLine("k=" + k.ToString("0.0") + "  quick menu " + S + " px: snapshot+cut " + snap.ToString("0.0") + " ms, open build " + build.ToString("0.0") +
                              " ms, the other 7 lenses + lens labels " + lenses.ToString("0.0") + " ms (built a frame at a time while idle)");
                m.Angle = QuickMenuOverlay.SlotAngle(2);
                sb.AppendLine("  settled frame " + QCost(canvas, v, m, S, k, fx, delegate(int n) { }));
                // gliding between two slots: the two lens sprites cross-fade, the labels under the lens enlarge
                sb.AppendLine("  gliding frame " + QCost(canvas, v, m, S, k, fx, delegate(int n) { m.Angle = QuickMenuOverlay.SlotAngle(2) + n * 0.04f; m.Stretch = 0.15f; m.Pop[2] = 1 - n / 20f; m.Pop[3] = n / 20f; m.Hub = n / 20f; }));
                // opening / closing as the overlay does it: a full-size frame, then the Scaler
                var scaler = new Scaler();
                using (var flat = new Bitmap(S, S, PixelFormat.Format32bppPArgb))
                {
                    m.Stretch = 0;
                    m.Scale = 1;
                    var so = Stopwatch.StartNew();
                    for (int n = 0; n < 20; n++)
                    {
                        using (var g = Graphics.FromImage(flat)) QuickMenuOverlay.Draw(g, v, m, S, k, fx);
                        scaler.Load(flat);
                        scaler.Draw(canvas, 0.9f + n * 0.005f, new PointF(S / 2f, S / 2f));
                    }
                    sb.AppendLine("  opening frame " + (so.Elapsed.TotalMilliseconds / 20).ToString("0.00") + " ms");
                }
            }
        }
        // HUD: build (glass + text) and a scaled frame
        {
            var c = Osd.Content("Couch mode on", "Playnite Fullscreen  ·  PC stays awake  ·  double-tap Guide to leave", TrayArt.Pad, null);
            SizeF cap = HudArt.Measure(c, k, 560 * k);
            Size ws = HudArt.WindowSize(cap, k);
            using (var screen = new Bitmap(ws.Width + 40, ws.Height + 40, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(screen)) Desktop(g, screen.Width, screen.Height, 14f * k);
                var sw = Stopwatch.StartNew();
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, screen.Width, screen.Height), 18f * k))
                using (var card = HudArt.Render(c, cap, k, src, new Rectangle(20, 20, ws.Width, ws.Height)))
                {
                    double build = sw.Elapsed.TotalMilliseconds;
                    using (var cv = new Bitmap(card.Width, card.Height, PixelFormat.Format32bppPArgb))
                    {
                        var scaler = new Scaler();
                        scaler.Load(card);
                        var s2 = Stopwatch.StartNew();
                        for (int n = 0; n < 20; n++) scaler.Draw(cv, 0.9f + n * 0.005f, new PointF(card.Width / 2f, 12 * k));
                        sb.AppendLine("  HUD " + card.Width + "x" + card.Height + ": build (snapshot + glass + text) " + build.ToString("0.0") + " ms, spring frame " + (s2.Elapsed.TotalMilliseconds / 20).ToString("0.00") + " ms");
                    }
                }
            }
        }
        // ring: glass made once per pulse, then whole frames over the pulse (what the live ring does)
        {
            int s = (int)(PointerRing.Logical * k);
            using (var screen = new Bitmap(s * 2, s * 2, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(screen)) Desktop(g, screen.Width, screen.Height, 14f * k);
                var sw = Stopwatch.StartNew();
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, screen.Width, screen.Height), 5f * k))
                using (var gl = RingGlass.Build(src, new Rectangle(s / 2, s / 2, s, s), s, k))
                using (var cv = new Bitmap(s, s, PixelFormat.Format32bppPArgb))
                {
                    double build = sw.Elapsed.TotalMilliseconds;
                    double worst = 0, total = 0;
                    const int N = 40;
                    for (int n = 0; n < N; n++)
                    {
                        var f = Stopwatch.StartNew();
                        using (var g = Graphics.FromImage(cv))
                        {
                            g.Clear(Color.Transparent);
                            PointerRing.Draw(g, s, n / (float)N, k, gl);
                        }
                        double ms = f.Elapsed.TotalMilliseconds;
                        total += ms;
                        worst = Math.Max(worst, ms);
                    }
                    sb.AppendLine("  pointer ring: glass per pulse (snapshot + 2 Liquid pieces) " + build.ToString("0.0") + " ms, frame avg " + (total / N).ToString("0.00") + " ms, worst " + worst.ToString("0.00") + " ms");
                }
            }
        }
        return sb.ToString();
    }

    static string QCost(Bitmap canvas, QuickView v, QuickMotion m, int S, float k, QuickFx fx, Action<int> setup)
    {
        double worst = 0, total = 0;
        for (int n = 0; n < 20; n++)
        {
            setup(n);
            var sw = Stopwatch.StartNew();
            using (var g = Graphics.FromImage(canvas)) QuickMenuOverlay.Draw(g, v, m, S, k, fx);
            double ms = sw.Elapsed.TotalMilliseconds;
            total += ms;
            worst = Math.Max(worst, ms);
        }
        return (total / 20).ToString("0.00") + " ms (worst " + worst.ToString("0.00") + ")";
    }

    /// What the engine's cache still holds after each surface opens and closes (should not grow).
    static string CacheAfterClose()
    {
        var sb = new StringBuilder("engine cache after close (bytes held before -> after 20 opens):\n");
        float k = 1f;
        using (var screen = new Bitmap(700, 520, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screen)) Desktop(g, screen.Width, screen.Height, 14f);
            var c = Osd.Content("Couch mode on", "Playnite Fullscreen", TrayArt.Pad, null);
            SizeF cap = HudArt.Measure(c, k, 560 * k);
            Size ws = HudArt.WindowSize(cap, k);
            long b0 = LiquidEngine.CachedBytes;
            for (int i = 0; i < 20; i++)
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 700, 520), 18f))
                using (HudArt.Render(c, cap, k, src, new Rectangle(i, 10, ws.Width, ws.Height))) { }
            sb.AppendLine("  HUD / tray card: " + b0 + " -> " + LiquidEngine.CachedBytes);
            b0 = LiquidEngine.CachedBytes;
            var v = new QuickView { Sel = 2 };
            var labels = QuickLabels();
            for (int i = 0; i < 8; i++) v.Labels[i] = labels[i];
            for (int i = 0; i < 20; i++)
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 700, 520), 22f))
                using (var fx = new QuickFx())
                {
                    fx.Backdrop = src.Under(new Rectangle(20, 20, 460, 460));
                    using (QuickMenuOverlay.Render(v, new float[] { 0, 0, 1, 0, 0, 0, 0, 0 }, 460, k, fx)) { }
                }
            sb.AppendLine("  quick menu: " + b0 + " -> " + LiquidEngine.CachedBytes);
            b0 = LiquidEngine.CachedBytes;
            for (int i = 0; i < 20; i++)
                using (var src = GlassSource.FromImage(screen, new Rectangle(0, 0, 700, 520), 5f))
                using (RingGlass.Build(src, new Rectangle(100 + i, 100, 220, 220), 220, k)) { }
            sb.AppendLine("  pointer ring: " + b0 + " -> " + LiquidEngine.CachedBytes);
        }
        return sb.ToString();
    }
}
