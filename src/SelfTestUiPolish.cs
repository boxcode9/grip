// Octo - self-test checks for the UI polish pass (after H9's first look at the GPU build, 12-05):
// text that survives a page repainted in thin bands (the "stripes" in Settings), and what came after.
// No window is shown.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class SelfTest
{
    static int DifferentPixels(Bitmap a, Bitmap b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return -1;
        var ra = new Rectangle(0, 0, a.Width, a.Height);
        var da = a.LockBits(ra, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        var db = b.LockBits(ra, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        int n = 0;
        try
        {
            var pa = new int[a.Width];
            var pb = new int[a.Width];
            for (int y = 0; y < a.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(da.Scan0 + y * da.Stride, pa, 0, a.Width);
                System.Runtime.InteropServices.Marshal.Copy(db.Scan0 + y * db.Stride, pb, 0, a.Width);
                for (int x = 0; x < a.Width; x++) if ((pa[x] & 0xFFFFFF) != (pb[x] & 0xFFFFFF)) n++;
            }
        }
        finally { a.UnlockBits(da); b.UnlockBits(db); }
        return n;
    }

    // a card painted in one go, and the same card painted band by band (as a smooth scroll repaints it)
    static int BandDifference(MacCard card, int band)
    {
        int w = card.Width, h = card.Height;
        using (var whole = new Bitmap(w, h, PixelFormat.Format32bppRgb))
        using (var parts = new Bitmap(w, h, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(whole)) card.PaintForTest(g, new Rectangle(0, 0, w, h));
            // as WinForms' double buffer does it: each band is painted into the buffer with the band as
            // the clip, and only the band goes to the screen
            using (var buffer = new Bitmap(w, h, PixelFormat.Format32bppRgb))
            using (var screen = Graphics.FromImage(parts))
                for (int y = 0; y < h; y += band)
                {
                    var clip = new Rectangle(0, y, w, Math.Min(band, h - y));
                    using (var g = Graphics.FromImage(buffer))
                    {
                        g.SetClip(clip);
                        card.PaintForTest(g, clip);
                    }
                    screen.DrawImage(buffer, clip, clip, GraphicsUnit.Pixel);
                }
            return DifferentPixels(whole, parts);
        }
    }

    static int Rgb(Bitmap b, int x, int y) { return b.GetPixel(x, y).ToArgb() & 0xFFFFFF; }
    static int Lum(int rgb) { return (rgb >> 16 & 255) + (rgb >> 8 & 255) + (rgb & 255); }

    // the Settings window as glass: one backdrop under the cards, the bars and the controls
    static void ChecksSettingsGlass(SettingsWindow s, MacCard adv)
    {
        bool solid0 = MacUi.SolidOverride;
        try
        {
            MacUi.SolidOverride = false;
            if (!MacAmbient.On) { Check("settings glass: the backdrop is on when transparency is", false, "off"); return; }

            // the backdrop's tile wraps without a seam
            float worst = 0;
            for (int i = 0; i < 1024; i += 37)
            {
                float r0, g0, b0, r1, g1, b1;
                MacAmbient.ColourAt(i, 0, out r0, out g0, out b0);
                MacAmbient.ColourAt(i, MacAmbient.TileSize - 1, out r1, out g1, out b1);
                worst = Math.Max(worst, Math.Max(Math.Abs(r0 - r1), Math.Max(Math.Abs(g0 - g1), Math.Abs(b0 - b1))));
            }
            // across it repeats mirrored: a window wider than the tile has the same colour either side of the fold
            bool folds = MacAmbient.Fold(0) == 0 && MacAmbient.Fold(MacAmbient.TileSize - 1) == MacAmbient.TileSize - 1 && MacAmbient.Fold(MacAmbient.TileSize) == MacAmbient.TileSize - 1 &&
                         MacAmbient.Fold(2 * MacAmbient.TileSize - 1) == 0 && MacAmbient.Fold(2 * MacAmbient.TileSize) == 0 && MacAmbient.Fold(-1) == 0;
            float mr, mg, mb;
            MacAmbient.ColourAt(MacAmbient.TileSize - 1, 400, out mr, out mg, out mb);
            Color wcol = Theme.Mac.Window;
            Check("settings glass: the backdrop wraps down the page with no seam, repeats mirrored across, and still has colour at the fold (no dark band in a wide window)",
                  worst < 1f && folds && Math.Abs(mr - wcol.R) + Math.Abs(mg - wcol.G) + Math.Abs(mb - wcol.B) > 12, worst.ToString("0.00") + " " + folds + " " + (int)mr + "," + (int)mg + "," + (int)mb);

            // a control in a card paints, as its own background, exactly the card under it
            Control sw = null;
            foreach (var r in adv.Rows) if (r.Ctl is MacSwitch) { sw = r.Ctl; break; }
            if (sw == null) Check("settings glass: the Advanced card has a switch", false, "none");
            else
            {
                int ox = 0, oy = 0;
                for (Control p = sw; p != null && p != adv; p = p.Parent) { ox += p.Left; oy += p.Top; }
                using (var whole = new Bitmap(adv.Width, adv.Height, PixelFormat.Format32bppRgb))
                using (var under = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                using (var part = new Bitmap(sw.Width, sw.Height, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(whole)) adv.PaintForTest(g, new Rectangle(0, 0, adv.Width, adv.Height));
                    using (var g = Graphics.FromImage(under)) MacUi.PaintBehind(sw, g);
                    using (var g = Graphics.FromImage(part)) g.DrawImage(whole, new Rectangle(0, 0, sw.Width, sw.Height), new Rectangle(ox, oy, sw.Width, sw.Height), GraphicsUnit.Pixel);
                    int d = DifferentPixels(under, part);
                    Check("settings glass: a control's background is the card's glass at that spot, to the pixel", d == 0, d + " px differ");

                    // glass, not a flat fill: the backdrop's colour comes through, and differs across the card
                    int a = Rgb(whole, adv.Width / 2, 8), group = Theme.Mac.Group.ToArgb() & 0xFFFFFF;
                    MacUi.SolidOverride = true;
                    using (var flat = new Bitmap(adv.Width, adv.Height, PixelFormat.Format32bppRgb))
                    {
                        using (var g = Graphics.FromImage(flat)) adv.PaintForTest(g, new Rectangle(0, 0, adv.Width, adv.Height));
                        int f = Rgb(flat, adv.Width / 2, 8);
                        Check("settings glass: transparency off = the flat card it was; on = glass over the backdrop", f == group && a != group,
                              "flat " + f.ToString("X6") + " glass " + a.ToString("X6"));
                    }
                    MacUi.SolidOverride = false;
                }
            }

            // the window is one surface: the backdrop's colour is there from the left edge on
            {
                Color wc = Theme.Mac.Window;
                bool whole = MacAmbient.Envelope(0) == 1 && MacAmbient.Envelope(500) == 1;
                float r0, g0, b0;
                MacAmbient.ColourAt(0, 110, out r0, out g0, out b0);
                Check("settings glass: the backdrop's colour reaches the window's left edge (no dark strip where the sidebar was)",
                      whole && (r0 != wc.R || g0 != wc.G || b0 != wc.B) && b0 > wc.B + 20, r0 + " " + g0 + " " + b0);
            }

            // motion: only on a window that is really on screen; this one is not, so everything is at once
            {
                s.ShowPage(1);
                var d1 = s.Toolbar.DropRect;
                Check("settings motion: off screen the selection drop is under the new tab at once",
                      Math.Abs(d1.Left - s.NavForTest(1).Left) < 1 && Math.Abs(d1.Right - s.NavForTest(1).Right) < 1, d1.ToString());
                bool snapped = s.NavForTest(1).SelectionShown == 1 && s.NavForTest(3).SelectionShown == 0 && s.Page(1).EnterOffset == 0 && s.Toolbar.Title == s.Page(1).Title;
                s.ShowPage(3);
                Check("settings motion: a window that is not on screen switches pages at once (selection, page, title)",
                      snapped && s.NavForTest(3).SelectionShown == 1 && s.NavForTest(1).SelectionShown == 0 && s.Page(3).EnterOffset == 0 && !MacUi.Moving(s.Toolbar), null);
            }

            // the toolbar: the page's backdrop carried on (nothing under it), a darker pane with a hairline
            // once content has scrolled under it
            var tb = s.Toolbar;
            var page = s.Page(3);
            page.ScrollTo(0, true);
            int px = 100, py = tb.Height - 4;
            // Opaque Settings intentionally replaces the old scrolling coloured ambient tile.
            // Keep the seam assertion: toolbar and viewport must have the same material.
            Color material = MacAmbient.SettingsMaterial;
            float er = material.R, eg = material.G, eb = material.B;
            using (var top = new Bitmap(tb.Width, tb.Height, PixelFormat.Format32bppRgb))
            using (var scrolled = new Bitmap(tb.Width, tb.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(top)) tb.PaintBackdrop(g, Point.Empty);
                int c = Rgb(top, px, py);
                bool same = Math.Abs((c >> 16 & 255) - er) <= 2 && Math.Abs((c >> 8 & 255) - eg) <= 2 && Math.Abs((c & 255) - eb) <= 2;
                Check("settings opaque: at the top toolbar matches the fixed viewport material", same && tb.Edge < 0.01f,
                      c.ToString("X6") + " vs " + (int)er + "," + (int)eg + "," + (int)eb + " edge " + tb.Edge);
                page.ScrollTo(Math.Min(page.MaxScroll, 200), true);
                using (var g = Graphics.FromImage(scrolled)) tb.PaintBackdrop(g, Point.Empty);
                int body = Rgb(scrolled, px, tb.Height - 4), line = Rgb(scrolled, px, tb.Height - 1);
                Check("settings glass: content under toolbar dissolves without a border", page.MaxScroll > 30 && tb.Edge == 0 && page.Edges.Top.Active && Math.Abs(Lum(line) - Lum(body)) < 6,
                      "edge " + tb.Edge + " body " + body.ToString("X6") + " line " + line.ToString("X6"));
                page.ScrollTo(0, true);
            }
        }
        finally { MacUi.SolidOverride = solid0; }
    }

    // the popup grows out of its symbol's circle (GPU)
    static void ChecksPopupMorph()
    {
        float h = 58, full = 340;
        var capIn = new RectangleF(30, 12, full, h);
        var mid = HudWindow.MorphCapsule(capIn, 120);
        Check("popup morph: the capsule grows about its centre; words come in between a third and nine tenths of the way",
              Math.Abs(mid.X + mid.Width / 2 - (capIn.X + capIn.Width / 2)) < 0.01f && mid.Width == 120 && mid.Y == capIn.Y &&
              HudWindow.WordsAlpha(h, full, h) == 0 && HudWindow.WordsAlpha(h + (full - h) * 0.3f, full, h) < 0.01f &&
              HudWindow.WordsAlpha(h + (full - h) * 0.6f, full, h) > 0.3f && HudWindow.WordsAlpha(full, full, h) == 1, mid.ToString());
        if (!Theme.AnimationsOnCached) return;
        // Retain coverage of the old circle-morph fallback; the normal droplet is checked separately.
        bool dropOff = Droplet.Off;
        Droplet.Off = true;
        try
        {
        using (var osd = new Osd())
        {
            osd.TestHidden = true;
            osd.Flash("Couch mode on", "Playnite Fullscreen", Color.FromArgb(52, 199, 89), 400);
            if (osd.GpuActive)
            {
                SizeF cap = osd.CapForTest;
                float k = osd.ScaleForTest, w0 = osd.MorphWidthForTest;
                var c = HudArt.CapsuleIn(cap, k);
                var ink = osd.ShownInkForTest;
                int stray = -1;
                if (ink != null)
                {
                    // nothing drawn outside the circle the capsule is at first
                    stray = 0;
                    int x0 = (int)Math.Ceiling(c.X + (c.Width + cap.Height) / 2f) + 1;
                    for (int y = 0; y < ink.Height; y += 2)
                        for (int x = x0; x < ink.Width; x += 2) if (ink.GetPixel(x, y).A > 8) stray++;
                }
                for (int i = 0; i < 110; i++) { osd.StepForTest(); System.Threading.Thread.Sleep(8); }
                float w1 = osd.MorphWidthForTest;
                Check("popup morph: starts as its symbol's circle (no words yet), ends at the message's width with the whole ink",
                      Math.Abs(w0 - cap.Height) < 1.5f && stray == 0 && Math.Abs(w1 - cap.Width) < 0.5f && osd.ShownInkForTest == null && !osd.GpuLink.Failed,
                      w0 + " -> " + w1 + " of " + cap.Width + ", stray " + stray);
            }
            osd.HideNow();
        }
        }
        finally { Droplet.Off = dropOff; }
    }

    // menus fade in and out
    static void ChecksMenuMotion()
    {
        Check("menu motion: opening goes from nearly clear to resting opacity, never back to exactly 1 (the layered style would drop)",
              MenuMotion.OpenOpacity(0, 110) == MenuMotion.Start && MenuMotion.OpenOpacity(55, 110) > 0.8 && MenuMotion.OpenOpacity(110, 110) == MenuMotion.Resting &&
              MenuMotion.OpenOpacity(500, 110) == MenuMotion.Resting && MenuMotion.Resting < 1 && Math.Round(MenuMotion.Resting * 255) == 255,
              MenuMotion.OpenOpacity(55, 110).ToString("0.000"));
        Check("menu motion: the closing picture fades from the menu's alpha to nothing, fastest first",
              MenuMotion.GhostAlpha(0, 160, 255) == 255 && MenuMotion.GhostAlpha(80, 160, 255) < 80 && MenuMotion.GhostAlpha(160, 160, 255) == 0 && MenuMotion.GhostAlpha(0, 160, 128) == 128,
              MenuMotion.GhostAlpha(80, 160, 255).ToString());

        // the closing picture: the menu's own pixels inside its shape, real alpha around it (shadow), clear outside
        int w = 220, h = 300;
        using (var face = new Bitmap(w, h, PixelFormat.Format32bppArgb))
        {
            // colour with alpha 0, as GDI can leave it
            var fd = face.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var raw = new int[w * h];
            for (int i = 0; i < raw.Length; i++) raw[i] = 0x00C8285A;
            System.Runtime.InteropServices.Marshal.Copy(raw, 0, fd.Scan0, raw.Length);
            face.UnlockBits(fd);
            Point off;
            using (var pic = MenuMotion.Picture(face, null, 1f, out off))
            {
                Color mid = pic.GetPixel(-off.X + w / 2, -off.Y + h / 2), corner = pic.GetPixel(0, 0);
                Color under = pic.GetPixel(-off.X + w / 2, Math.Min(pic.Height - 1, -off.Y + h + 6));
                Check("menu motion: the closing picture = the menu's drawing (opaque) in its shape, its shadow under it, nothing at the far corner",
                      off.X < 0 && off.Y < 0 && pic.Width > w && mid.A == 255 && mid.R == 200 && mid.B == 90 && corner.A < 6 && under.A > 20 && under.A < 250,
                      off + " mid " + mid + " corner " + corner.A + " under " + under.A);
            }
        }

        // the fade thread: a picture far off every screen goes up, fades and is destroyed
        if (Theme.AnimationsOnCached)
        {
            int shown0 = MenuGhosts.Shown, done0 = MenuGhosts.Finished, refused0 = MenuGhosts.Refused;
            using (var bmp = new Bitmap(16, 16, PixelFormat.Format32bppPArgb))
            {
                using (var g = Graphics.FromImage(bmp)) g.Clear(Color.FromArgb(255, 30, 30, 30));
                MenuGhosts.Show(bmp.GetHbitmap(Color.FromArgb(0)), new Rectangle(-30000, -30000, 16, 16), 255);
            }
            bool up = MenuGhosts.Shown == shown0 + 1;           // Show waits until the picture is up
            bool gone = WaitFor(delegate { return MenuGhosts.Finished == done0 + 1 && MenuGhosts.Live == 0; }, 2000);
            Check("menu motion: a closing picture is up before Show returns, fades on its own thread and is destroyed", up && gone && MenuGhosts.Refused == refused0,
                  "shown " + (MenuGhosts.Shown - shown0) + " finished " + (MenuGhosts.Finished - done0) + " refused " + (MenuGhosts.Refused - refused0) + " live " + MenuGhosts.Live);
        }
    }

    static partial void ChecksUiPolish()
    {
        try { ChecksPopupMorph(); } catch (Exception ex) { Check("popup morph", false, ex.ToString()); }
        try { ChecksMenuMotion(); } catch (Exception ex) { Check("menu motion", false, ex.ToString()); }
        var hook0 = SettingsWindow.ConfirmHook;
        bool ign0 = SettingsWindow.GlassIgnoresWindows;
        string path = Path.Combine(Path.GetTempPath(), "octo-selftest-ui-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            SettingsWindow.GlassIgnoresWindows = true;
            SettingsWindow.ConfirmHook = delegate { return MacSheetChoice.DontSave; };
            using (var s = new SettingsWindow(path))
            {
                s.OpenGroupForRender("Advanced", true);
                s.OpenGroupForRender("Mics", true);
                IntPtr made = s.Handle;
                s.ShowPage(3);
                s.RelayoutForRender();
                MacCard adv = null, mics = null;
                foreach (var c in s.Page(3).Cards)
                {
                    if (c.Title == "Advanced") adv = c;
                    if (c.Title == "Mics") mics = c;
                }
                if (adv == null || mics == null || !adv.IsOpen || adv.Rows.Count < 2 || adv.Height < 100)
                    Check("settings: the Advanced and Mics cards are there, open", false, adv == null ? "no card" : adv.Height + " px, " + adv.Rows.Count + " rows");
                else
                {
                    int d1 = BandDifference(adv, 1), d2 = BandDifference(adv, 2), d3 = BandDifference(adv, 3), d7 = BandDifference(mics, 7), m1 = BandDifference(mics, 1);
                    Check("settings: a card repainted in bands of 1, 2, 3 or 7 px (smooth scrolling) is the card painted whole: no text row lost",
                          d1 == 0 && d2 == 0 && d3 == 0 && d7 == 0 && m1 == 0, d1 + " " + d2 + " " + d3 + " " + d7 + " " + m1 + " px differ");
                    ChecksSettingsGlass(s, adv);
                }
            }
        }
        catch (Exception ex) { Check("ui polish", false, ex.ToString()); }
        finally
        {
            SettingsWindow.ConfirmHook = hook0;
            SettingsWindow.GlassIgnoresWindows = ign0;
            try { File.Delete(path); } catch (Exception) { }   // a test temp file left in %TEMP% is harmless
        }
    }
}
