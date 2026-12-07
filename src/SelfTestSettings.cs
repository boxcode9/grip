// Grip - self-test checks for the Settings window's Liquid Glass look (chrome geometry, sidebar,
// slider, live glass, glass sheet). Builds the window hidden (never shown) from a missing ini, so
// it reads nothing personal and writes nothing.
using System;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksSettings()
    {
        // ---- frame: resize zones are inside the window (it has no Windows frame)
        foreach (float k in new[] { 1f, 1.5f })
        {
            var c = new Size((int)(920 * k), (int)(680 * k));
            string tag = " @" + (int)(k * 100) + "%";
            Check("settings chrome: corners resize" + tag,
                  MacChrome.EdgeZone(c, new Point(0, 0), k) == MacChrome.HTTOPLEFT &&
                  MacChrome.EdgeZone(c, new Point(c.Width - 1, c.Height - 1), k) == MacChrome.HTBOTTOMRIGHT &&
                  MacChrome.EdgeZone(c, new Point(c.Width - 1, 0), k) == MacChrome.HTTOPRIGHT &&
                  MacChrome.EdgeZone(c, new Point(0, c.Height - 1), k) == MacChrome.HTBOTTOMLEFT, null);
            Check("settings chrome: edges resize" + tag,
                  MacChrome.EdgeZone(c, new Point(c.Width / 2, 1), k) == MacChrome.HTTOP &&
                  MacChrome.EdgeZone(c, new Point(c.Width / 2, c.Height - 2), k) == MacChrome.HTBOTTOM &&
                  MacChrome.EdgeZone(c, new Point(1, c.Height / 2), k) == MacChrome.HTLEFT &&
                  MacChrome.EdgeZone(c, new Point(c.Width - 2, c.Height / 2), k) == MacChrome.HTRIGHT, null);
            Check("settings chrome: inside is client" + tag,
                  MacChrome.EdgeZone(c, new Point(c.Width / 2, c.Height / 2), k) == MacChrome.HTCLIENT &&
                  MacChrome.EdgeZone(c, new Point((int)(10 * k), (int)(40 * k)), k) == MacChrome.HTCLIENT &&
                  MacChrome.EdgeZone(c, new Point(-1, 5), k) == MacChrome.HTCLIENT, null);
            int ez = MacChrome.EdgePx(k);
            Check("settings chrome: side and bottom resize zones 8 px" + tag,
                  ez == (int)Math.Round(8 * k) &&
                  MacChrome.EdgeZone(c, new Point(c.Width - ez, c.Height / 2), k) == MacChrome.HTRIGHT &&
                  MacChrome.EdgeZone(c, new Point(c.Width - ez - 1, c.Height / 2), k) == MacChrome.HTCLIENT &&
                  MacChrome.EdgeZone(c, new Point(c.Width / 2, c.Height - ez), k) == MacChrome.HTBOTTOM, ez.ToString());
            // the page's scroller (right edge of the window) sits wholly inside the client, clear of the zone
            int thumbRight = c.Width - (int)Math.Ceiling(MacThumb.RightGap(k));
            Check("settings chrome: scroller clear of the right resize zone" + tag,
                  MacChrome.EdgeZone(c, new Point(thumbRight - 1, c.Height / 2), k) == MacChrome.HTCLIENT &&
                  MacChrome.EdgeZone(c, new Point(thumbRight - (int)Math.Ceiling(7 * k), c.Height / 2), k) == MacChrome.HTCLIENT &&
                  MacPage.ThumbW * k >= MacThumb.RightGap(k) + 7 * k, thumbRight + " / " + c.Width);

            // ---- window buttons at the right of the top bar: minimise, zoom, close (Windows' order)
            int bw = (int)Math.Round(760 * k), bh = (int)Math.Round(MacToolbar.Hh * k);
            bool lights = true;
            for (int i = 0; i < 3; i++)
                lights &= MacChrome.ButtonAt(Point.Round(MacChrome.ButtonCentre(i, bw, bh, k)), bw, bh, k) == i;
            var bMin = MacChrome.ButtonCentre(1, bw, bh, k);
            var bZoom = MacChrome.ButtonCentre(2, bw, bh, k);
            var bClose = MacChrome.ButtonCentre(0, bw, bh, k);
            lights &= bMin.X < bZoom.X && bZoom.X < bClose.X;
            lights &= MacChrome.ButtonAt(Point.Round(new PointF(bMin.X - MacChrome.BtnStep * k, bMin.Y)), bw, bh, k) == -1;
            lights &= MacChrome.ButtonAt(Point.Round(new PointF(bw / 2f, bh / 2f)), bw, bh, k) == -1;
            Check("settings chrome: window buttons hit, in Windows' order" + tag, lights, bMin.X + " " + bZoom.X + " " + bClose.X);
            Check("settings chrome: buttons group covers all three, clear of the resize zone" + tag,
                  MacChrome.ButtonsGroup(bw, bh, k).Contains(Point.Round(bMin)) && MacChrome.ButtonsGroup(bw, bh, k).Contains(Point.Round(bClose)) &&
                  bClose.X + MacChrome.BtnD * k / 2 <= bw - MacChrome.EdgePx(k), MacChrome.ButtonsGroup(bw, bh, k).ToString());

            // ---- slider: knob position <-> value round trip, knob inside the track
            var track = new RectangleF(4 * k, 10 * k, 200 * k, 5 * k);
            bool trip = true;
            string bad = null;
            for (int v = 0; v <= 100; v++)
            {
                float x = MacSlider.KnobX(track, v, 0, 100, k);
                int back = MacSlider.ValueAt(track, x, 0, 100, k);
                if (back != v) { trip = false; bad = v + "->" + back; break; }
            }
            Check("settings slider: value <-> knob round trip" + tag, trip, bad);
            float x0 = MacSlider.KnobX(track, 0, 0, 100, k), x1 = MacSlider.KnobX(track, 100, 0, 100, k);
            Check("settings slider: knob stays inside the track" + tag,
                  Math.Abs(x0 - MacSlider.KnobW * k / 2 - track.X) < 0.01f && Math.Abs(track.Right - (x1 + MacSlider.KnobW * k / 2)) < 0.01f, x0 + " " + x1);
            Check("settings slider: clamps past the ends" + tag,
                  MacSlider.ValueAt(track, track.X - 50, 0, 100, k) == 0 && MacSlider.ValueAt(track, track.Right + 50, 0, 100, k) == 100, null);

            // ---- switch knob travel
            var st = new RectangleF(4 * k, 4 * k, MacSwitch.W * k, MacSwitch.Hh * k);
            float kl = MacSwitch.KnobCentre(st, 0, k) - MacSwitch.KnobW * k / 2, kr = MacSwitch.KnobCentre(st, 1, k) + MacSwitch.KnobW * k / 2;
            Check("settings switch: knob rests inside its track" + tag,
                  Math.Abs(kl - (st.X + MacSwitch.Inset * k)) < 0.01f && Math.Abs(kr - (st.Right - MacSwitch.Inset * k)) < 0.01f, kl + " " + kr);
        }

        // ---- the top bar's tabs: where the track sits, and the selection drop
        Check("settings tabs: track centred in the window when there is room", MacToolbar.TrackLeft(760, 400, 100, 640) == 180, MacToolbar.TrackLeft(760, 400, 100, 640).ToString());
        Check("settings tabs: track gives way to the buttons (it ends where they start), and never runs under the logo",
              MacToolbar.TrackLeft(700, 400, 100, 520) == 120 && MacToolbar.TrackLeft(600, 400, 100, 480) == 100,
              MacToolbar.TrackLeft(700, 400, 100, 520) + " " + MacToolbar.TrackLeft(600, 400, 100, 480));
        {
            bool thins = MacToolbar.Thin(100, 100) == 1f && MacToolbar.Thin(60, 100) == 1f;
            float last = 1f;
            for (int wv = 100; wv <= 400; wv += 10)
            {
                float t = MacToolbar.Thin(wv, 100);
                thins &= t <= last + 0.0001f && t >= 0.779f;
                last = t;
            }
            Check("settings tabs: the drop thins as it stretches, never under 78 %", thins && last < 0.8f, last.ToString("0.000"));
        }
        Check("settings tabs: the leading edge is quicker than the trailing one",
              MacToolbar.LeadResponse < MacToolbar.TrailResponse && MacToolbar.LeadDamping <= 1 && MacToolbar.TrailDamping <= 1, null);

        // ---- alpha painting (MacDib)
        try
        {
            using (var target = new Bitmap(8, 8))
            using (var tg = Graphics.FromImage(target))
            {
                var g = MacDib.Shared.Begin(8, 8);
                using (var b = new SolidBrush(Color.FromArgb(128, 255, 255, 255))) g.FillRectangle(b, 0, 0, 4, 8);
                MacDib.Shared.End(g, tg);
                int inP = MacDib.Shared.PixelAt(1, 1), outP = MacDib.Shared.PixelAt(6, 1);
                int a = (inP >> 24) & 255, r = (inP >> 16) & 255;
                Check("settings sidebar: DIB keeps alpha (premultiplied)", Math.Abs(a - 128) <= 2 && Math.Abs(r - a) <= 2 && outP == 0,
                      "0x" + inP.ToString("X8") + " / 0x" + outP.ToString("X8"));
            }
        }
        catch (Exception ex) { Check("settings sidebar: DIB keeps alpha (premultiplied)", false, ex.Message); }

        // ---- the selection drop as painted: lit along its top edge, lighter than the track around it
        try
        {
            using (var bmp = new Bitmap(120, 40, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(20, 20, 24));
                    Theme.Smooth(g);
                    MacToolbar.PaintDrop(g, new RectangleF(10, 5, 100, 30), true, 1f);
                }
                int edge = bmp.GetPixel(60, 5).R, inside = bmp.GetPixel(60, 20).R, outside = bmp.GetPixel(4, 20).R;
                Check("settings tabs: drop lit at its top edge, lighter than the track", edge > inside && inside > outside + 15, edge + " / " + inside + " / " + outside);
            }
        }
        catch (Exception ex) { Check("settings tabs: drop lit at its top edge, lighter than the track", false, ex.Message); }

        // ---- default ini: the Appearance values the window shows
        var dini = Ini.Parse(DefaultIni.Text);
        Check("settings appearance: default glass level = Glass.DefaultLevel",
              dini.GetInt("general", "glass", -1, 0, 100) == Glass.DefaultLevel && dini.GetBool("general", "glass_follow_windows", false), null);

        // ---- swatch sample + piece
        try
        {
            using (var smp = MacGlassPicker.Sample(144, 84, 1.5f))
            {
                var piece = MacGlassPicker.PieceIn(new Size(144, 84), 1.5f);
                Check("settings appearance: swatch sample and glass piece fit", smp.Width == 144 && smp.Height == 84 &&
                      piece.X > 0 && piece.Right < 144 && piece.Y > 0 && piece.Bottom < 84, piece.ToString());
            }
        }
        catch (Exception ex) { Check("settings appearance: swatch sample and glass piece fit", false, ex.Message); }

        // ---- the window itself, hidden, from a missing ini (defaults)
        int lv0 = (int)Math.Round(Glass.Level * 100);
        bool solid0 = Glass.Solid;
        bool ign = SettingsWindow.GlassIgnoresWindows;
        SettingsWindow.GlassIgnoresWindows = true;
        try
        {
            string none = Path.Combine(Path.GetTempPath(), "octo-selftest-missing-" + Guid.NewGuid().ToString("N") + ".ini");
            Glass.Configure(Glass.DefaultLevel, false);
            using (var s = new SettingsWindow(none))
            {
                var gp = s.GlassPicker;
                var general = s.Page(3);
                // 12-06 (#4): Shortcuts comes first on General, then Appearance (Apps Grip Uses only in the app)
                Check("settings appearance: on General, right after Shortcuts", general.Cards.Count > 1 && general.Cards[0].Title == "Shortcuts" && general.Cards[1].Title == "Appearance",
                      general.Cards.Count > 1 ? general.Cards[0].Title + ", " + general.Cards[1].Title : "too few cards");
                Check("settings appearance: slider shows the default level, follow on",
                      gp != null && gp.Slider.Value == Glass.DefaultLevel && s.GlassFollow != null && s.GlassFollow.Checked, null);
                Check("settings appearance: slider is a screen-reader slider with a value",
                      gp != null && gp.Slider.AccessibilityObject.Role == AccessibleRole.Slider && gp.Slider.AccessibilityObject.Value == Glass.DefaultLevel.ToString() &&
                      gp.Slider.AccessibleName == "Glass", gp == null ? null : gp.Slider.AccessibilityObject.Value);
                Check("settings appearance: opening leaves nothing unsaved", !s.Dirty, null);
                Check("settings appearance: no glass preview at open", !s.GlassPreviewActive, null);
                gp.Slider.Value = 80;
                Check("settings appearance: moving the slider is an unsaved change", s.Dirty, null);
                s.ApplyLiveGlass();
                Check("settings appearance: glass follows the slider live", Math.Abs(Glass.Level - 0.80f) < 0.001f, Glass.Level.ToString());
                Check("settings appearance: live unsaved glass = GlassPreviewActive", s.GlassPreviewActive, null);
                s.RestoreGlass();
                Check("settings appearance: closing unsaved puts the saved glass back", Math.Abs(Glass.Level - Glass.DefaultLevel / 100f) < 0.001f, Glass.Level.ToString());
                Check("settings appearance: restored glass = no preview", !s.GlassPreviewActive, null);
                gp.Slider.Value = Glass.DefaultLevel;
                Check("settings appearance: slider back = nothing unsaved", !s.Dirty, null);
                gp.Slider.Value = 60;
                s.ApplyLiveGlass();
                gp.Slider.Value = Glass.DefaultLevel;
                s.ApplyLiveGlass();
                Check("settings appearance: slider back to the saved level = no preview", !s.GlassPreviewActive, null);
                s.RestoreGlass();

                // glass slider: off while glass is solid, and the group's footer says why
                bool so = MacUi.SolidOverride;
                try
                {
                    var app = CardTitled(general, "Appearance");
                    string clearFoot = app.Footer;
                    MacUi.SolidOverride = true;
                    s.RefreshGlassUi();
                    bool off = !gp.Slider.Enabled && app.Footer != null && app.Footer.IndexOf("transparency", StringComparison.OrdinalIgnoreCase) >= 0 && app.Footer != clearFoot;
                    MacUi.SolidOverride = false;
                    s.RefreshGlassUi();
                    Check("settings appearance: solid glass turns the slider off and says why", off, app.Footer);
                    Check("settings appearance: glass again turns it back on", gp.Slider.Enabled && app.Footer == clearFoot && !string.IsNullOrEmpty(clearFoot), app.Footer);
                }
                finally { MacUi.SolidOverride = so; s.RefreshGlassUi(); }

                // chrome hit test on the real (hidden, never shown) window
                IntPtr h = s.Handle;
                s.ClientSize = SettingsFixtureSize(800, 700, s.Toolbar.UiScale);
                s.PerformLayout();
                s.RelayoutForRender();
                var tb = s.Toolbar;
                float tk = tb.UiScale;
                Note("settings DPI context: HWND=" + s.DeviceDpi + " toolbar=" + tk + " client=" + s.ClientSize + " logical=" + s.ClientSize.Width/tk + "x" + s.ClientSize.Height/tk);
                Point lightZoom = s.PointToScreen(Point.Round(new PointF(tb.Left + MacChrome.ButtonCentre(2, tb.Width, tb.Height, tk).X, tb.Top + tb.Height / 2f)));
                Point lightClose = s.PointToScreen(Point.Round(new PointF(tb.Left + MacChrome.ButtonCentre(0, tb.Width, tb.Height, tk).X, tb.Top + tb.Height / 2f)));
                // caption: the bar between the logo and the tabs, and between the tabs and the buttons
                Point caption = s.PointToScreen(new Point(tb.Left + (tb.TrackRect.Right + tb.LightsRect.Left) / 2, tb.Top + tb.Height / 2));
                Point logoSide = s.PointToScreen(new Point(tb.Left + 20, tb.Top + tb.Height / 2));
                Point nav = tb.Items.Count > 0 ? s.PointToScreen(new Point(tb.Left + tb.Items[0].Left + 20, tb.Top + tb.Items[0].Top + 10)) : Point.Empty;
                Point corner = s.PointToScreen(new Point(s.ClientSize.Width - 1, s.ClientSize.Height - 1));
                Check("settings chrome: zoom button = maximise button (snap layouts)", s.HitTest(lightZoom) == MacChrome.HTMAXBUTTON, s.HitTest(lightZoom).ToString());
                Check("settings chrome: close button is the bar's (client)", s.HitTest(lightClose) == MacChrome.HTCLIENT && !s.OwnsPoint(lightClose), null);
                Check("settings chrome: the top bar drags the window (beside the tabs, over the logo)",
                      s.HitTest(caption) == MacChrome.HTCAPTION && s.HitTest(logoSide) == MacChrome.HTCAPTION, s.HitTest(caption) + " " + s.HitTest(logoSide));
                Check("settings chrome: tabs and corners", s.HitTest(nav) == MacChrome.HTCLIENT && s.HitTest(corner) == MacChrome.HTBOTTOMRIGHT,
                      s.HitTest(nav) + " " + s.HitTest(corner));
                Check("settings chrome: no Windows frame (client = window)", s.Size == s.ClientSize, s.Size + " vs " + s.ClientSize);
                {
                    // the tabs sit in their track, in page order, clear of the logo and of the buttons
                    bool laid = tb.Items.Count == s.PageCount && !tb.TrackRect.IsEmpty && !tb.Compact;
                    for (int i = 0; i < tb.Items.Count; i++)
                    {
                        laid &= tb.TrackRect.Contains(tb.Items[i].Bounds);
                        if (i > 0) laid &= tb.Items[i].Left >= tb.Items[i - 1].Right;
                    }
                    laid &= tb.TrackRect.Right < tb.LightsRect.Left && tb.TrackRect.Left > (int)((MacToolbar.LogoX + MacToolbar.Logo) * tk);
                    Check("settings tabs: laid out in the track, clear of logo and buttons", laid, tb.TrackRect + " / " + tb.LightsRect);
                    s.ShowPage(2);
                    var drop = tb.DropRect;
                    Check("settings tabs: the drop lies under the tab picked", Math.Abs(drop.Left - tb.Items[2].Left) < 1 && Math.Abs(drop.Right - tb.Items[2].Right) < 1 && tb.Items[2].Selected,
                          drop + " vs " + tb.Items[2].Bounds);
                    s.ShowPage(0);
                    // a narrow window: the names go, the symbols stay
                    s.MinimumSize = Size.Empty;
                    s.ClientSize = SettingsFixtureSize(420, 700, tk);
                    s.PerformLayout();
                    s.RelayoutForRender();
                    Check("settings tabs: a narrow window keeps the tabs as symbols", tb.Compact && tb.TrackRect.Right < tb.LightsRect.Left && tb.TrackRect.Left >= 0, tb.TrackRect.ToString());
                    s.ClientSize = SettingsFixtureSize(800, 700, tk);
                    s.PerformLayout();
                    s.RelayoutForRender();
                }

                // the page scroller on the real window: never under the right resize edge
                {
                    var pg = s.Page(0);
                    int px = 0, py = 0;
                    for (Control c = pg; c != null && c != s; c = c.Parent) { px += c.Left; py += c.Top; }
                    int tr = px + pg.Width - (int)Math.Ceiling(MacThumb.RightGap(pg.UiScale));
                    Point grab = s.PointToScreen(new Point(tr - 1, py + pg.Height / 2));
                    Check("settings chrome: scroller is client, not the resize edge", s.HitTest(grab) == MacChrome.HTCLIENT,
                          s.HitTest(grab) + " at " + (tr - 1) + " of " + s.ClientSize.Width);
                }

                // swatch: a slider step back to a level it showed draws from cache (no new backdrop)
                {
                    s.ShowPage(3);
                    using (var pb = new Bitmap(Math.Max(1, gp.Width), Math.Max(1, gp.Height)))
                    {
                        var r = new Rectangle(0, 0, pb.Width, pb.Height);
                        Glass.Configure(Glass.DefaultLevel, false);
                        gp.DrawToBitmap(pb, r);
                        Glass.Configure(Glass.DefaultLevel + 1, false);
                        gp.DrawToBitmap(pb, r);
                        int b1 = gp.Builds;
                        Glass.Configure(Glass.DefaultLevel, false);
                        gp.DrawToBitmap(pb, r);
                        gp.DrawToBitmap(pb, r);
                        Check("settings appearance: swatch backdrops cached by blur step, not level",
                              b1 >= 1 && b1 <= 2 && gp.Builds == b1, "builds " + b1 + " then " + gp.Builds);
                    }
                    s.ShowPage(0);
                }

                // the save sheet goes on the owner's screen, inside its work area
                {
                    var sz = new Size(420, 180);
                    Point at = MacSheet.PlaceOver(s, sz);
                    var wa = Screen.FromRectangle(s.Bounds).WorkingArea;
                    Check("settings sheet: placed inside the owner's work area", wa.Contains(new Rectangle(at, sz)), at + " in " + wa);
                }
            }
            Check("settings appearance: disposing restores the glass level", Math.Abs(Glass.Level - Glass.DefaultLevel / 100f) < 0.001f, null);
        }
        catch (Exception ex) { Check("settings window builds hidden", false, ex.ToString()); }
        finally
        {
            SettingsWindow.GlassIgnoresWindows = ign;
            Glass.Configure(lv0, solid0);
        }

        // ---- maximise: the work area of the monitor the window lands on (every monitor; an auto-hide
        // taskbar on that monitor keeps a 1 px edge so it can still come up)
        {
            bool okMax = true;
            string why = null;
            foreach (var scr in Screen.AllScreens)
            {
                var sb = scr.Bounds;
                var prop = new MacChrome.RECT { Left = sb.Left - 8, Top = sb.Top - 8, Right = sb.Right + 8, Bottom = sb.Bottom + 8 };
                MacChrome.RECT r;
                if (!MacChrome.MaximizedRect(prop, out r)) { okMax = false; why = scr.DeviceName + ": no monitor info"; break; }
                var wa = scr.WorkingArea;
                bool inside = r.Left >= wa.Left && r.Top >= wa.Top && r.Right <= wa.Right && r.Bottom <= wa.Bottom &&
                              r.Left - wa.Left <= 1 && r.Top - wa.Top <= 1 && wa.Right - r.Right <= 1 && wa.Bottom - r.Bottom <= 1;
                if (!inside) { okMax = false; why = scr.DeviceName + " " + r.Left + "," + r.Top + "," + r.Right + "," + r.Bottom + " vs " + wa; break; }
            }
            Check("settings chrome: maximise = the work area of the monitor it lands on", okMax, why ?? (Screen.AllScreens.Length + " monitor(s)"));
        }

        // ---- CloseNoAsk (app exit / restart): unsaved edits, no sheet, nothing saved; a plain Close asks
        {
            string none = Path.Combine(Path.GetTempPath(), "octo-selftest-missing-" + Guid.NewGuid().ToString("N") + ".ini");
            var hook0 = SettingsWindow.ConfirmHook;
            bool ign0 = SettingsWindow.GlassIgnoresWindows;
            int lvA = (int)Math.Round(Glass.Level * 100);
            bool solidA = Glass.Solid;
            int asks = 0;
            SettingsWindow w = null, w2 = null;
            SettingsWindow.GlassIgnoresWindows = true;
            SettingsWindow.ConfirmHook = delegate { asks++; return MacSheetChoice.Cancel; };
            try
            {
                w = new SettingsWindow(none);
                IntPtr wh = w.Handle;
                w.GlassPicker.Slider.Value = 80;
                w.Close();
                bool asked = asks == 1 && !w.IsDisposed && w.IsHandleCreated;
                w.CloseNoAsk();
                Check("settings close: Close with unsaved edits asks", asked, asks.ToString());
                Check("settings close: CloseNoAsk asks nothing, closes, saves nothing",
                      asks == 1 && (w.IsDisposed || !w.IsHandleCreated) && !File.Exists(none), asks + " disposed " + w.IsDisposed);
                w2 = new SettingsWindow(none);
                w2.GlassPicker.Slider.Value = 80;
                w2.CloseNoAsk();
                Check("settings close: CloseNoAsk before the window was ever shown", asks == 1 && w2.IsDisposed, null);
            }
            catch (Exception ex) { Check("settings close: CloseNoAsk", false, ex.ToString()); }
            finally
            {
                SettingsWindow.ConfirmHook = hook0;
                SettingsWindow.GlassIgnoresWindows = ign0;
                if (w != null && !w.IsDisposed) w.Dispose();
                if (w2 != null && !w2.IsDisposed) w2.Dispose();
                Glass.Configure(lvA, solidA);
            }
        }

        // ---- leak: a closed Settings window is collected, GDI / USER handles flat over cycles
        {
            string none = Path.Combine(Path.GetTempPath(), "octo-selftest-missing-" + Guid.NewGuid().ToString("N") + ".ini");
            bool ign0 = SettingsWindow.GlassIgnoresWindows;
            int lvA = (int)Math.Round(Glass.Level * 100);
            bool solidA = Glass.Solid;
            SettingsWindow.GlassIgnoresWindows = true;
            try
            {
                SettingsCycle(none);                                      // warm-up (fonts, caches)
                Settle();
                int gdi0 = GuiCount(0), user0 = GuiCount(1);
                const int n = 4;
                var refs = new WeakReference[n];
                for (int i = 0; i < n; i++) refs[i] = SettingsCycle(none);
                Settle();
                int gdi1 = GuiCount(0), user1 = GuiCount(1);
                int alive = 0;
                foreach (var wr in refs) if (wr.IsAlive) alive++;
                Check("settings leak: closed windows are collected", alive == 0, alive + " of " + n + " alive");
                Check("settings leak: GDI / USER handles flat over " + n + " windows",
                      gdi1 - gdi0 <= n && user1 - user0 <= n, "GDI " + (gdi1 - gdi0) + ", USER " + (user1 - user0));
            }
            catch (Exception ex) { Check("settings leak", false, ex.ToString()); }
            finally
            {
                SettingsWindow.GlassIgnoresWindows = ign0;
                Glass.Configure(lvA, solidA);
            }
        }

        // ---- glass sheet: buttons inside, in order, not overlapping (100 % and 150 %)
        foreach (float k in new[] { 1f, 1.5f })
        {
            try
            {
                using (var sh = new MacSheet("Do you want to save the changes you made?", "Your changes will be lost if you don't save them.", k))
                {
                    Control save = null, cancel = null, dont = null;
                    foreach (Control c in sh.Controls)
                    {
                        if (c.Text == "Save") save = c;
                        else if (c.Text == "Cancel") cancel = c;
                        else if (c.Text == "Don't Save") dont = c;
                    }
                    bool ok = save != null && cancel != null && dont != null &&
                              save.Right <= sh.ClientSize.Width && save.Bottom <= sh.ClientSize.Height &&
                              cancel.Right <= save.Left + (int)Math.Ceiling(2 * MacUi.Ring * k) && dont.Right < cancel.Left && dont.Left >= 0;
                    Check("settings sheet: Don't Save | Cancel Save, inside @" + (int)(k * 100) + "%", ok,
                          save == null ? "missing" : dont.Bounds + " " + cancel.Bounds + " " + save.Bounds + " in " + sh.ClientSize);
                }
            }
            catch (Exception ex) { Check("settings sheet builds @" + (int)(k * 100) + "%", false, ex.Message); }
        }
    }

    /// One Settings window, hidden: handle, every page laid out, closed. Only a weak reference comes
    /// back (NoInlining: no stack slot keeps it alive).
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference SettingsCycle(string ini)
    {
        var s = new SettingsWindow(ini);
        IntPtr h = s.Handle;
        s.ClientSize = new Size(920, 680);
        for (int i = 0; i < 4; i++) s.ShowPage(i);
        s.RelayoutForRender();
        s.Close();
        if (!s.IsDisposed) s.Dispose();
        return new WeakReference(s);
    }

    static void Settle()
    {
        for (int i = 0; i < 3; i++)
        {
            Application.DoEvents();
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        GC.Collect();
    }


    /// GDI (0) or USER (1) objects this process holds.
    static int GuiCount(int flags)
    {
        try { return GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, flags); }
        catch (Exception) { return 0; }
    }
}
