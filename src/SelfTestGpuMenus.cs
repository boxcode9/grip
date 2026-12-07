// Octo - self-test checks for C4: the Frost control and the GPU switches in Settings > General (they
// round-trip octo.ini and preview live like the Glass slider), and the tray menu's glass drawn by the
// GPU against the software renderer's (same outline, same alpha, same picture within the new light).
// No window is shown.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class SelfTest
{
    static partial void ChecksGpuMenus()
    {
        int lv0 = (int)Math.Round(Glass.Level * 100), fr0 = Glass.FrostPct;
        bool gpu0 = GpuHost.Enabled, ign0 = SettingsWindow.GlassIgnoresWindows, solid0 = MacUi.SolidOverride;
        var hook0 = SettingsWindow.ConfirmHook;
        string path = Path.Combine(Path.GetTempPath(), "octo-selftest-c4-" + Guid.NewGuid().ToString("N") + ".ini");
        try
        {
            SettingsWindow.GlassIgnoresWindows = true;          // not this PC's Windows transparency setting
            SettingsWindow.ConfirmHook = delegate { return MacSheetChoice.DontSave; };
            Glass.Configure(Glass.DefaultLevel, false, -1);
            FrostPickerChecks();
            FrostSettingsChecks(path);
            SwitchChecks(path);
            MenuFrostChecks();
            MenuGpuChecks();
        }
        catch (Exception ex) { Check("c4: menus and settings", false, ex.ToString()); }
        finally
        {
            SettingsWindow.GlassIgnoresWindows = ign0;
            SettingsWindow.ConfirmHook = hook0;
            MacUi.SolidOverride = solid0;
            GpuHost.Configure(gpu0);
            Glass.Configure(lv0, false, fr0);
            TrayMenu.ClearPreview();
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }   // a test temp file left in %TEMP% is harmless
        }
    }

    // the control alone: Auto follows Glass, moving the slider takes over, the chip gives it back
    static void FrostPickerChecks()
    {
        using (var fp = new MacFrostPicker(-1, 35))
        {
            int raised = 0;
            fp.FrostChanged += delegate { raised++; };
            Check("frost picker: Auto by default, showing the Glass level, drawn quiet",
                  fp.Frost == -1 && fp.Auto.Checked && fp.Slider.Value == 35 && fp.Slider.Quiet, fp.Frost + " " + fp.Slider.Value);
            fp.Follow(60);
            Check("frost picker: on Auto the slider goes with the Glass slider (no change of its own)",
                  fp.Frost == -1 && fp.Slider.Value == 60 && raised == 0, fp.Slider.Value + " raised " + raised);
            fp.Slider.Value = 20;
            Check("frost picker: moving the slider takes over (Auto off, one change)",
                  fp.Frost == 20 && !fp.Auto.Checked && !fp.Slider.Quiet && raised == 1, fp.Frost + " raised " + raised);
            fp.Follow(80);
            Check("frost picker: its own value stays when Glass moves", fp.Frost == 20 && fp.Slider.Value == 20 && raised == 1, fp.Frost.ToString());
            fp.Auto.Checked = true;
            Check("frost picker: the chip puts Auto back (slider on the Glass level again)",
                  fp.Frost == -1 && fp.Slider.Value == 80 && fp.Slider.Quiet && raised == 2, fp.Slider.Value + " raised " + raised);
            fp.Frost = 55;
            Check("frost picker: set to a number from Auto = one change", fp.Frost == 55 && !fp.Auto.Checked && raised == 3, fp.Frost + " raised " + raised);
            fp.Frost = -1;
            Check("frost picker: set to Auto", fp.Frost == -1 && fp.Auto.Checked && raised == 4, fp.Frost + " raised " + raised);
            Check("frost picker: a slider and a check box for screen readers",
                  fp.Slider.AccessibilityObject.Role == AccessibleRole.Slider && fp.Auto.AccessibleName == "Frost follows Glass", fp.Auto.AccessibleName);
            Size chip = fp.Auto.Preferred, sl = fp.Slider.Preferred;
            fp.Size = fp.Preferred;
            fp.PerformLayout();
            float line = fp.Slider.Top + fp.Slider.Track.Y + fp.Slider.Track.Height / 2f, mid = fp.Auto.Top + fp.Auto.Height / 2f;
            Check("frost picker: chip left of the slider, on the track's line, nothing overlapping",
                  fp.Auto.Right <= fp.Slider.Left + (int)MacUi.Ring && fp.Slider.Right == fp.Width && Math.Abs(line - mid) <= 1f && fp.Auto.Left >= 0 &&
                  fp.Width == chip.Width + sl.Width + (int)(MacFrostPicker.Gap - MacUi.Ring),
                  "chip " + fp.Auto.Bounds + " slider " + fp.Slider.Bounds + " line " + line + " mid " + mid);
        }
        using (var gp = new MacGlassPicker(35))
        using (var fp = new MacFrostPicker(-1, 35))
            Check("frost picker: its track lines up with the Glass slider's (same width, both right-aligned)",
                  gp.Slider.Preferred.Width == fp.Slider.Preferred.Width && gp.Slider.Right == gp.Width && fp.Slider.Right == fp.Width, null);
    }

    // in the window: saved as [general] frost, read back, previewed live, restored on close
    static void FrostSettingsChecks(string path)
    {
        using (var s = new SettingsWindow(path))
        {
            var fp = s.FrostPicker;
            var general = s.Page(3);
            int row = -1, glassRow = -1;
            var rows = CardTitled(general, "Appearance").Rows;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Ctl == fp) row = i;
                if (rows[i].Ctl == s.GlassPicker) glassRow = i;
            }
            Check("settings frost: the row right under Glass, in Appearance", fp != null && glassRow >= 0 && row == glassRow + 1 && rows[row].Label == "Frost",
                  "glass row " + glassRow + " frost row " + row);
            Check("settings frost: help says what each slider does", rows[glassRow].Hint.IndexOf("clear or tinted", StringComparison.OrdinalIgnoreCase) >= 0 &&
                  rows[row].Hint.IndexOf("blurred", StringComparison.OrdinalIgnoreCase) >= 0, rows[glassRow].Hint + " / " + rows[row].Hint);
            Check("settings frost: Auto with no file, nothing unsaved", fp.Frost == -1 && !s.Dirty && !s.GlassPreviewActive, fp.Frost.ToString());
            // the Glass slider drags the Auto frost slider along
            s.GlassPicker.Slider.Value = 70;
            Check("settings frost: on Auto it follows the Glass slider", fp.Slider.Value == 70 && fp.Frost == -1, fp.Slider.Value.ToString());
            s.GlassPicker.Slider.Value = Glass.DefaultLevel;
            Check("settings frost: Glass back = nothing unsaved (Auto never counts as a change)", !s.Dirty, null);
            // live preview, like Glass
            fp.Frost = 0;
            s.ApplyLiveGlass();
            Check("settings frost: the glass follows it live (frost 0 = nearly sharp)", Glass.FrostPct == 0 && Glass.Frost < 0.01f && Glass.BlurScale < 0.2f, Glass.FrostPct.ToString());
            Check("settings frost: unsaved frost = a change and a live preview", s.Dirty && s.GlassPreviewActive, null);
            fp.Frost = 100;
            s.ApplyLiveGlass();
            Check("settings frost: 100 = heavy blur at the same glass level", Glass.FrostPct == 100 && Glass.BlurScale > 1.1f && Math.Abs(Glass.Level - Glass.DefaultLevel / 100f) < 0.001f, Glass.BlurScale.ToString());
            s.RestoreGlass();
            Check("settings frost: closing unsaved puts the saved frost back", Glass.FrostPct == -1, Glass.FrostPct.ToString());
            fp.Frost = -1;
            Check("settings frost: back on Auto = nothing unsaved, no preview", !s.Dirty && !s.GlassPreviewActive, null);
            // solid glass: nothing to blur
            MacUi.SolidOverride = true;
            s.RefreshGlassUi();
            Check("settings frost: off while glass is solid", !fp.Slider.Enabled && !fp.Auto.Enabled, null);
            MacUi.SolidOverride = false;
            s.RefreshGlassUi();
            Check("settings frost: back when glass is see-through again", fp.Slider.Enabled && fp.Auto.Enabled, null);
        }

        // round trips: 0, 55, 100, then auto again
        foreach (int v in new[] { 0, 55, 100, -1 })
        {
            string want = Glass.FrostText(v), name = "settings frost: " + want;
            bool saved;
            using (var s = new SettingsWindow(path))
            {
                s.FrostPicker.Frost = v;
                saved = s.SaveForTest();
                Check(name + " saves and leaves nothing unsaved", saved && !s.Dirty, null);
            }
            string text = File.Exists(path) ? File.ReadAllText(path) : "";
            var ini = Ini.Parse(text);
            Check(name + " is written as [general] frost = " + want, ini.Get("general", "frost", "?") == want && Glass.ParseFrost(ini.Get("general", "frost", "?")) == v,
                  ini.Get("general", "frost", "?"));
            using (var s = new SettingsWindow(path))
                Check(name + " is read back by the window", s.FrostPicker.Frost == v && s.FrostPicker.Auto.Checked == (v < 0) && !s.Dirty &&
                      (v < 0 || s.FrostPicker.Slider.Value == v), s.FrostPicker.Frost.ToString());
        }
        // a hand-edited value: normalised, not a pending change
        File.WriteAllText(path, Ini.SetInText(File.ReadAllText(path), "general", "frost", "Auto"));
        using (var s = new SettingsWindow(path))
            Check("settings frost: \"Auto\" typed in the file reads as Auto, nothing unsaved", s.FrostPicker.Frost == -1 && !s.Dirty, null);
        File.WriteAllText(path, Ini.SetInText(File.ReadAllText(path), "general", "frost", "250"));
        using (var s = new SettingsWindow(path))
            Check("settings frost: a value past 100 in the file shows as 100", s.FrostPicker.Frost == 100, s.FrostPicker.Frost.ToString());
        File.WriteAllText(path, Ini.SetInText(File.ReadAllText(path), "general", "frost", "auto"));
    }

    // Advanced: GPU glass and Live glass
    static void SwitchChecks(string path)
    {
        using (var s = new SettingsWindow(path))
        {
            var general = s.Page(3);
            MacCard adv = null;
            foreach (var c in general.Cards) if (c.Title == "Advanced") adv = c;
            var gpu = s.ControlFor("general", "gpu") as MacSwitch;
            var live = s.ControlFor("general", "glass_live") as MacSwitch;
            string note = null;
            if (adv != null) foreach (var r in adv.Rows) if (r.Ctl == gpu) note = r.Label + " | " + r.Hint;
            Check("settings advanced: a group with the GPU glass switch, on by default, with its note",
                  adv != null && gpu != null && gpu.Checked && note == "GPU Glass | Off uses the software renderer", note);   // Title Case labels (12-06)
            Check("settings advanced: Live glass switch, on by default", live != null && live.Checked && adv != null && adv.Contains(live), null);
            if (gpu == null || live == null) return;
            gpu.Checked = false;
            Check("settings gpu: switching it is an unsaved change", s.Dirty, null);
            Check("settings gpu: saves", s.SaveForTest() && !s.Dirty, null);
        }
        var ini = Ini.Parse(File.ReadAllText(path));
        Check("settings gpu: written as [general] gpu = off", ini.Get("general", "gpu", "?") == "off" && !ini.GetBool("general", "gpu", true), ini.Get("general", "gpu", "?"));
        using (var s = new SettingsWindow(path))
        {
            var gpu = (MacSwitch)s.ControlFor("general", "gpu");
            var live = (MacSwitch)s.ControlFor("general", "glass_live");
            Check("settings gpu: off is read back", !gpu.Checked && !s.Dirty, null);
            gpu.Checked = true;
            live.Checked = false;
            Check("settings gpu: on again + live glass off save", s.SaveForTest(), null);
        }
        ini = Ini.Parse(File.ReadAllText(path));
        Check("settings gpu: written as gpu = on, glass_live = off", ini.GetBool("general", "gpu", false) && !ini.GetBool("general", "glass_live", true),
              ini.Get("general", "gpu", "?") + " " + ini.Get("general", "glass_live", "?"));
        // what the app does with the switch: the software engine takes over, and comes back
        GpuHost.Configure(false);
        Check("gpu = off: no GPU glass, no GPU windows", !GpuHost.Enabled && !GpuHost.Ready && !GpuHost.Available, null);
        GpuHost.Configure(true);
        Check("gpu = on: the engine may come back", GpuHost.Enabled, null);
    }

    // the menus' blur follows Frost, with the floor that keeps their text readable
    static void MenuFrostChecks()
    {
        Glass.Configure(35, false, -1);
        float auto = TrayMenu.PanelBlur(1f);
        Glass.Configure(35, false, 0);
        float sharp = TrayMenu.PanelBlur(1f), sharpText = TrayMenu.TextBlur(1f);
        Glass.Configure(35, false, 100);
        float frosted = TrayMenu.PanelBlur(1f), frostedText = TrayMenu.TextBlur(1f);
        Check("menus: the panel's blur follows Frost (0 < auto at glass 35 < 100), clear like the beads (round 7)", sharp < auto && auto < frosted && sharp < 1f && frosted > 4f && frosted < 7f,
              sharp + " " + auto + " " + frosted);
        Check("menus: behind the rows never under " + TrayMenu.TextFrost + " px, whatever Frost says", sharpText >= TrayMenu.TextFrost - 0.01f && Math.Abs(frostedText - Math.Max(frosted, TrayMenu.TextFrost)) < 0.01f, sharpText + " " + frostedText);
        Glass.Configure(Glass.DefaultLevel, false, -1);
    }

    // the tray menu's glass: GPU against the software renderer
    static void MenuGpuChecks()
    {
        GpuHost.Configure(true);
        if (!GpuHost.Available) { Check("gpu menus: (GPU not available here: the software renderer draws them, picture checks skipped)", true, null); return; }
        foreach (float k in new[] { 1f, 1.5f })
        {
            int W = (int)(307 * k), H = (int)(294 * k);
            string at = k == 1f ? "" : " @1.5x";
            using (var bg = new Bitmap(W, H, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bg))
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, W, H), Color.FromArgb(30, 60, 160), Color.FromArgb(250, 200, 90), 30f))
                {
                    g.FillRectangle(br, 0, 0, W, H);
                    g.FillRectangle(Brushes.White, 0, H / 3, W / 3, H / 2);
                }
                using (var src = GlassSource.FromImage(bg, new Rectangle(0, 0, W, H), TrayMenu.SnapshotBlur(k)))
                using (var under = src.Under(new Rectangle(0, 0, W, H)))
                using (var path = TrayMenu.Shape(W, H, k))
                {
                    float lum = src.Lum(new RectangleF(0, 0, W, H));
                    GpuHost.Configure(false);
                    LiquidEngine.Clear();
                    using (var cpu = MenuPane(path, under, W, H, lum, k))
                    {
                        GpuHost.Configure(true);
                        LiquidEngine.Clear();
                        int g0 = GpuGlass.Built;
                        using (var gpu = MenuPane(path, under, W, H, lum, k))
                        {
                            Check("gpu menus: the panel is built on the GPU" + at, GpuGlass.Built == g0 + 1, "built " + (GpuGlass.Built - g0));
                            int[] a = Glass.Pixels(cpu, PixelFormat.Format32bppPArgb), b = Glass.Pixels(gpu, PixelFormat.Format32bppPArgb);
                            long inter = 0, union = 0, maxDa = 0, dRgb = 0, n = 0;
                            for (int j = 0; j < a.Length; j++)
                            {
                                int aa = (a[j] >> 24) & 255, ab = (b[j] >> 24) & 255;
                                inter += Math.Min(aa, ab); union += Math.Max(aa, ab);
                                maxDa = Math.Max(maxDa, Math.Abs(aa - ab));
                                if (aa == 255 && ab == 255)
                                {
                                    dRgb += Math.Abs(((a[j] >> 16) & 255) - ((b[j] >> 16) & 255)) + Math.Abs(((a[j] >> 8) & 255) - ((b[j] >> 8) & 255)) + Math.Abs((a[j] & 255) - (b[j] & 255));
                                    n += 3;
                                }
                            }
                            double iou = union == 0 ? 0 : (double)inter / union, mean = n == 0 ? 999 : (double)dRgb / n;
                            Check("gpu menus: the software panel's outline (alpha IoU >= 0.98)" + at, iou >= 0.98, "IoU " + iou.ToString("0.0000"));
                            Check("gpu menus: identical alpha, pixel for pixel (the window region and the shadow's corner pixels stay as they were)" + at,
                                  maxDa <= 1, "max alpha difference " + maxDa);
                            Check("gpu menus: the same glass (mean colour within 24)" + at, mean < 24, "mean abs difference " + mean.ToString("0.0"));
                        }
                    }
                }
            }
        }
        // the whole tray menu as the previews compose it (rows, text bed, shadow, region): GPU against software
        foreach (bool bright in new[] { false, true })
        {
            GpuHost.Configure(false);
            LiquidEngine.Clear();
            using (var cpu = Preview.TrayPictureForTest(1f, bright))
            {
                GpuHost.Configure(true);
                LiquidEngine.Clear();
                using (var gpu = Preview.TrayPictureForTest(1f, bright))
                {
                    bool same = cpu.Size == gpu.Size;
                    double mean = 999;
                    int far = 0;
                    if (same)
                    {
                        int[] a = Glass.Pixels(cpu, PixelFormat.Format32bppArgb), b = Glass.Pixels(gpu, PixelFormat.Format32bppArgb);
                        long d = 0;
                        for (int j = 0; j < a.Length; j++)
                        {
                            int dj = Math.Abs(((a[j] >> 16) & 255) - ((b[j] >> 16) & 255)) + Math.Abs(((a[j] >> 8) & 255) - ((b[j] >> 8) & 255)) + Math.Abs((a[j] & 255) - (b[j] & 255));
                            d += dj;
                            if (dj > 3 * 70) far++;
                        }
                        mean = d / (3.0 * a.Length);
                    }
                    string on = bright ? " (bright screen)" : " (dark screen)";
                    Check("gpu menus: the tray menu lays out the same" + on, same, cpu.Size + " " + gpu.Size);
                    Check("gpu menus: the tray menu is the same picture, new light (mean within 6, no pixel far off)" + on, mean < 6 && far == 0,
                          "mean " + mean.ToString("0.00") + " far " + far);
                }
            }
        }
    }

    static Bitmap MenuPane(GraphicsPath path, Bitmap under, int w, int h, float lum, float k)
    {
        var b = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(b))
        {
            Theme.Smooth(g);
            Glass.Liquid(g, path, under, lum, k, TrayMenu.MenuGlass(lum));
        }
        return b;
    }
}
