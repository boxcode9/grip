// Octo - "--render": the Settings window in Liquid Glass (macOS Tahoe look), at 100 % and 150 %.
// The window is built offscreen and see-through (it never shows or takes focus) and drawn piece by
// piece over a wallpaper: the sidebar's live DWM acrylic can't be captured, so it is SIMULATED here
// (the wallpaper blurred and darkened under the sidebar strip, like Windows 11's dark acrylic), then
// the see-through sidebar on top, the content, Windows 11's rounded corners, edge and shadow.
// Files: settings-lg-<100|150>-<state>.png. Reads the ini, never writes it.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class Preview
{
    static partial void RenderSettings(string outDir)
    {
        string ini = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "octo.ini");
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        bool solid0 = Glass.Solid;
        var hook = SettingsWindow.ConfirmHook;
        SettingsWindow.RenderMode = true;
        SettingsWindow.GlassIgnoresWindows = true;          // renders must not depend on this PC's Windows setting
        SettingsWindow.ConfirmHook = delegate { return MacSheetChoice.DontSave; };
        var log = new System.Text.StringBuilder();
        try
        {
            using (var s = new SettingsWindow(ini))
            {
                s.StartPosition = FormStartPosition.Manual;
                s.Location = new Point(-20000, -20000);
                s.ShowInTaskbar = false;
                s.Opacity = 0;
                s.Show();
                Application.DoEvents();
                s.DefaultGroups();
                foreach (float k in new[] { 1f, 1.5f }) SetAt(s, k, outDir, log);
                // what a page costs to paint whole (as its first paint after a switch does), with the
                // cards' backdrop pictures and without
                try
                {
                    for (int page = 0; page < s.PageCount; page++)
                    {
                        s.ShowPage(page);
                        s.RelayoutForRender();
                        Application.DoEvents();
                        double[] ms = new double[3];
                        for (int pass = 0; pass < 3; pass++)
                        {
                            MacCard.CacheBackdrop = pass != 1;
                            MacAmbient.Copies = pass != 2;
                            using (var b = new Bitmap(s.Body.Width, s.Body.Height, PixelFormat.Format32bppArgb))
                            {
                                s.Body.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));       // warm
                                var sw = System.Diagnostics.Stopwatch.StartNew();
                                for (int i = 0; i < 5; i++) s.Body.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                                ms[pass] = sw.Elapsed.TotalMilliseconds / 5;
                            }
                        }
                        MacCard.CacheBackdrop = true;
                        MacAmbient.Copies = true;
                        log.AppendLine("paint page " + (page + 1) + " whole at 150 %: " + ms[0].ToString("0.0") + " ms; without the cards' backdrop pictures " + ms[1].ToString("0.0") +
                                       " ms; with the page colour from a texture brush (as before 12-05) " + ms[2].ToString("0.0") + " ms");
                    }
                }
                finally { MacCard.CacheBackdrop = true; MacAmbient.Copies = true; }
                s.Close();
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("FAILED " + ex);
            Log.Write("app", "settings render failed: " + ex.Message);
        }
        finally
        {
            SettingsWindow.ConfirmHook = hook;
            SettingsWindow.RenderMode = false;
            SettingsWindow.GlassIgnoresWindows = false;
            MacUi.SolidOverride = false;
            Glass.Configure(lv0, solid0, fr0);
        }
        try { File.WriteAllText(Path.Combine(outDir, "settings-lg-renders.txt"), log.ToString()); } catch (Exception fx) { Fault.Note("preview report", fx); }
    }

    static int SetRd(float v) { return (int)Math.Round(v); }

    static void SetAt(SettingsWindow s, float k, string outDir, System.Text.StringBuilder log)
    {
        float cur = s.Toolbar.UiScale;
        if (Math.Abs(cur - k) > 0.001f) s.Scale(new SizeF(k / cur, k / cur));
        s.MinimumSize = Size.Empty;
        s.ClientSize = new Size(SetRd(800 * k), SetRd(700 * k));
        s.PerformLayout();
        s.RelayoutForRender();
        Application.DoEvents();
        string tag = "settings-lg-" + SetRd(k * 100) + "-";
        log.AppendLine(tag + " scale " + s.Toolbar.UiScale.ToString("0.00") + " window " + s.ClientSize.Width + "x" + s.ClientSize.Height);

        string[] names = { "1-mouse", "2-gamepad", "3-pad-buttons", "4-general" };
        for (int i = 0; i < s.PageCount && i < names.Length; i++)
        {
            s.ShowPage(i);
            s.Page(i).ScrollTo(0, true);
            Application.DoEvents();
            SetShot(s, k, Path.Combine(outDir, tag + names[i] + ".png"), log);
        }

        // cost: a top bar repaint (tabs included), and the Appearance swatch fresh (new glass level) / cached
        using (var pb = new Bitmap(s.Toolbar.Width, s.Toolbar.Height, PixelFormat.Format32bppPArgb))
        using (var pg = Graphics.FromImage(pb))
        {
            s.Toolbar.RenderTo(pg);
            var t = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 20; i++) s.Toolbar.RenderTo(pg);
            log.AppendLine("  top bar repaint " + (t.Elapsed.TotalMilliseconds / 20).ToString("0.00") + " ms");
        }
        {
            var gpk = s.GlassPicker;
            int was = gpk.Slider.Value;
            using (var pb = new Bitmap(gpk.Width, gpk.Height))
            {
                gpk.Slider.Value = was == 36 ? 37 : 36;
                s.ApplyLiveGlass();
                var t = System.Diagnostics.Stopwatch.StartNew();
                gpk.DrawToBitmap(pb, new Rectangle(0, 0, pb.Width, pb.Height));
                double fresh = t.Elapsed.TotalMilliseconds;
                t.Restart();
                gpk.DrawToBitmap(pb, new Rectangle(0, 0, pb.Width, pb.Height));
                log.AppendLine("  glass swatch fresh " + fresh.ToString("0.0") + " ms, cached " + t.Elapsed.TotalMilliseconds.ToString("0.0") + " ms");
            }
            gpk.Slider.Value = was;
            s.ApplyLiveGlass();
        }
        // a pop-up list open (an app rule's mode, Mouse buttons page)
        s.ShowPage(0);
        s.Page(0).ScrollTo(0, true);
        Application.DoEvents();
        var pop = SetFirst<MacPopup>(s.Page(0));
        if (pop != null)
        {
            int top = 0;
            for (Control c = pop; c != null && c != s.Page(0).Content; c = c.Parent) top += c.Top;
            s.Page(0).ScrollTo(top - s.Page(0).Height * 0.42f, true);
            pop.OpenForRender(true);
            Application.DoEvents();
            SetPopupShot(s, k, pop, Path.Combine(outDir, tag + "popup.png"), log);
            pop.OpenForRender(false);
            s.Page(0).ScrollTo(0, true);
        }

        // the unsaved-changes sheet
        SetSheetShot(s, k, Path.Combine(outDir, tag + "sheet.png"), log);

        // General > Appearance: clear, default, tinted, knob held, solid
        s.ShowPage(3);
        s.Page(3).ScrollTo(0, true);
        var gp = s.GlassPicker;
        int keep = gp.Slider.Value;
        foreach (int v in new[] { 0, 35, 100 })
        {
            gp.Slider.Value = v;
            s.ApplyLiveGlass();
            Application.DoEvents();
            SetShot(s, k, Path.Combine(outDir, tag + "glass-" + v + ".png"), log);
        }
        // Frost: its own slider at 0 and 100 (Auto is every picture above), each over glass 35
        gp.Slider.Value = 35;
        var fp = s.FrostPicker;
        foreach (int v in new[] { 0, 100 })
        {
            fp.Frost = v;
            s.ApplyLiveGlass();
            Application.DoEvents();
            SetShot(s, k, Path.Combine(outDir, tag + "frost-" + v + ".png"), log);
        }
        fp.Frost = -1;
        s.ApplyLiveGlass();
        // the Advanced group, open
        s.OpenGroupForRender("Advanced", true);
        s.RelayoutForRender();
        s.Page(3).ScrollTo(100000, true);
        Application.DoEvents();
        SetShot(s, k, Path.Combine(outDir, tag + "advanced.png"), log);
        s.OpenGroupForRender("Advanced", false);
        s.RelayoutForRender();
        s.Page(3).ScrollTo(0, true);
        Application.DoEvents();
        gp.Slider.Value = 35;
        s.ApplyLiveGlass();
        gp.Slider.HoldForRender(true);
        var sw = s.GlassFollow;
        sw.HoldForRender(true);
        Application.DoEvents();
        SetShot(s, k, Path.Combine(outDir, tag + "glass-35-held.png"), log);
        gp.Slider.HoldForRender(false);
        sw.HoldForRender(false);
        MacUi.SolidOverride = true;
        s.RefreshGlassUi();                    // slider off, the footer says why
        Application.DoEvents();
        SetShot(s, k, Path.Combine(outDir, tag + "glass-solid.png"), log);
        MacUi.SolidOverride = false;
        s.RefreshGlassUi();
        gp.Slider.Value = keep;
        s.ApplyLiveGlass();
        s.Invalidate(true);

        // the close button hovered, and the window inactive (quiet buttons, quiet selection)
        s.ShowPage(0);
        s.Page(0).ScrollTo(0, true);
        s.LightsForRender(0, -1);
        Application.DoEvents();
        SetShot(s, k, Path.Combine(outDir, tag + "lights-hover.png"), log);
        s.LightsForRender(-1, -1);
        s.ActiveForRender(false);
        Application.DoEvents();
        SetShot(s, k, Path.Combine(outDir, tag + "inactive.png"), log);
        s.ActiveForRender(true);
        Application.DoEvents();
    }

    static T SetFirst<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            var t = c as T;
            if (t != null && t.Visible) return t;
            var inner = SetFirst<T>(c);
            if (inner != null) return inner;
        }
        return null;
    }

    static void SetShot(SettingsWindow s, float k, string file, System.Text.StringBuilder log)
    {
        Rectangle win;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using (var canvas = SetCanvas(s, k, out win))
        {
            canvas.Save(file, ImageFormat.Png);
            log.AppendLine(Path.GetFileName(file) + "  " + canvas.Width + "x" + canvas.Height + "  " + sw.ElapsedMilliseconds + " ms");
        }
    }

    /// The window over a wallpaper, rounded and shadowed like Windows 11 draws it. win = where it sits.
    static Bitmap SetCanvas(SettingsWindow s, float k, out Rectangle win)
    {
        int m = SetRd(44 * k), w = s.ClientSize.Width, h = s.ClientSize.Height;
        var canvas = new Bitmap(w + 2 * m, h + 2 * m, PixelFormat.Format32bppArgb);
        win = new Rectangle(m, m, w, h);
        using (var g = Graphics.FromImage(canvas)) Wallpaper(g, canvas.Width, canvas.Height);
        using (var wall = (Bitmap)canvas.Clone())
        using (var img = SetImage(s, k, wall, win))
        using (var g = Graphics.FromImage(canvas))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            SetFramed(g, img, win, 8 * k, Color.FromArgb(66, 66, 70), k);
        }
        return canvas;
    }

    /// A window image at r with Windows 11's look: soft shadow, rounded corners (rad), a 1 px edge.
    static void SetFramed(Graphics g, Bitmap img, Rectangle r, float rad, Color edge, float k)
    {
        using (var path = Theme.Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), rad))
        {
            using (var sh = Glass.Shadow(path, 16 * k)) sh.Draw(g, 0, 8 * k, 0.62f);
            using (var tb = new TextureBrush(img))
            {
                tb.TranslateTransform(r.X, r.Y);
                g.FillPath(tb, path);
            }
        }
        using (var p = Theme.Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), rad - 0.5f))
        using (var pen = new Pen(edge, 1f))
            g.DrawPath(pen, p);
    }

    /// The window's pixels: the top bar, the page and the bottom bar (the window is opaque: nothing
    /// of the desktop shows through it).
    static Bitmap SetImage(SettingsWindow s, float k, Bitmap wall, Rectangle win)
    {
        int w = s.ClientSize.Width, h = s.ClientSize.Height;
        var img = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(img))
        {
            g.Clear(Theme.Mac.Window);
            SetPaint(g, s.Toolbar);
            SetPaint(g, s.Body);
            SetPaint(g, s.Bar);
        }
        return img;
    }

    static void SetPaint(Graphics g, Control c) { SetPaint(g, c, false); }

    static void SetPaint(Graphics g, Control c, bool hiddenParent)
    {
        if (c.Width <= 0 || c.Height <= 0 || (!hiddenParent && !c.Visible)) return;
        using (var b = new Bitmap(c.Width, c.Height, PixelFormat.Format32bppArgb))
        {
            c.DrawToBitmap(b, new Rectangle(0, 0, c.Width, c.Height));
            g.DrawImageUnscaled(b, c.Left, c.Top);
        }
    }

    /// A pop-up's list open over the window: placed the way MacPopup places it (the checked item over
    /// the button's text), glass from the picture under it.
    static void SetPopupShot(SettingsWindow s, float k, MacPopup pop, string file, System.Text.StringBuilder log)
    {
        Rectangle win;
        using (var canvas = SetCanvas(s, k, out win))
        {
            Point at;
            var menu = pop.PrepareMenu(out at);
            Point inWin = s.PointToClient(pop.PointToScreen(at));
            Size z = Laid(menu);
            var r = new Rectangle(win.X + inWin.X, win.Y + inWin.Y, z.Width, z.Height);
            TrayMenu.PreviewGlass = GlassSource.FromImage(canvas, new Rectangle(0, 0, canvas.Width, canvas.Height), 22f * k);
            TrayMenu.PreviewRect = delegate(ToolStrip t) { return ReferenceEquals(t, menu) ? r : Rectangle.Empty; };
            TrayMenu.PreviewHot = MacUi.CheckedItem(menu);
            try
            {
                using (var snap = Snap(menu))
                using (var g = Graphics.FromImage(canvas))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    SetFramed(g, snap, r, 8 * k, Color.FromArgb(70, 255, 255, 255), k);
                }
                canvas.Save(file, ImageFormat.Png);
                log.AppendLine(Path.GetFileName(file) + "  menu " + r);
            }
            finally
            {
                var pg = TrayMenu.PreviewGlass;
                TrayMenu.ClearPreview();
                if (pg != null) pg.Dispose();
            }
        }
    }

    /// The save-changes sheet centred over the window, its glass from the picture under it.
    static void SetSheetShot(SettingsWindow s, float k, string file, System.Text.StringBuilder log)
    {
        Rectangle win;
        using (var canvas = SetCanvas(s, k, out win))
        using (var sh = new MacSheet("Do you want to save the changes you made?", "Your changes will be lost if you don't save them.", k))
        {
            sh.StartPosition = FormStartPosition.Manual;
            sh.Location = new Point(win.X + (win.Width - sh.Width) / 2, win.Y + (win.Height - sh.Height) / 2);
            sh.UseGlass(GlassSource.FromImage(canvas, new Rectangle(0, 0, canvas.Width, canvas.Height), 26f * k));
            IntPtr hh = sh.Handle;                       // created hidden: never shown
            using (var img = new Bitmap(sh.Width, sh.Height, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(canvas))
            {
                sh.DrawToBitmap(img, new Rectangle(0, 0, sh.Width, sh.Height));
                using (var ig = Graphics.FromImage(img))
                    foreach (Control c in sh.Controls) SetPaint(ig, c, true);   // a never-shown form prints no children
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                SetFramed(g, img, sh.Bounds, 8 * k, Color.FromArgb(84, 84, 90), k);
            }
            canvas.Save(file, ImageFormat.Png);
            log.AppendLine(Path.GetFileName(file) + "  sheet " + sh.Bounds);
        }
    }
}
