// Octo - self-test checks for the liquid motion (Liquid, Pour, LiquidGhost, WindowPour), the frame
// clock and the keep-awake holds. Nothing is shown: ghosts stay hidden, and the one window that is
// "shown" is cloaked, off every screen, not in the taskbar and never activated.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static partial class SelfTest
{
    static void Note(string text) { report.AppendLine("NOTE  " + text); }

    static bool Near(RectangleF a, RectangleF b, float eps)
    {
        return Math.Abs(a.Left - b.Left) <= eps && Math.Abs(a.Top - b.Top) <= eps && Math.Abs(a.Right - b.Right) <= eps && Math.Abs(a.Bottom - b.Bottom) <= eps;
    }

    static RectangleF GlassOf(GpuFrame f)
    {
        float cx = f.Data[0], cy = f.Data[1], hx = f.Data[2], hy = f.Data[3];
        return new RectangleF(cx - hx, cy - hy, 2 * hx, 2 * hy);
    }

    static Pour MenuPour(int mode)
    {
        var p = new Pour();
        var at = new RectangleF(80, 80, 260, 320);
        var drop = new RectangleF(318, 378, 22, 22);
        p.Mode = mode;
        p.From = mode == Pour.Open ? drop : at;
        p.To = mode == Pour.Open ? at : drop;
        p.FromRadius = mode == Pour.Open ? 11 : 14;
        p.ToRadius = mode == Pour.Open ? 14 : 11;
        p.Picture = true;
        p.Sec = mode == Pour.Open ? Liquid.PourSec(p.From, p.To, false) : mode == Pour.Drain ? Liquid.DrainSec : Liquid.FadeSec;
        return p;
    }

    static void ChecksLiquidMaths()
    {
        // ---- springs
        {
            float t = Liquid.Settle(300, Liquid.LeadResponse, Liquid.LeadDamping, Liquid.LandPx);
            float worst = 0;
            for (float x = t; x < t + 0.5f; x += 0.002f) worst = Math.Max(worst, Math.Abs(1 - Lg.SpringStep(x, Liquid.LeadResponse, Liquid.LeadDamping)) * 300);
            Check("liquid: a pour lands once its swing is under " + Liquid.LandPx + " px, and stays under it",
                  t > 0.1f && t < 0.45f && worst <= Liquid.LandPx * 1.02f && Liquid.Settle(1, 0.24f, 0.74f, Liquid.LandPx) == 0 &&
                  Liquid.Settle(600, Liquid.LeadResponse, Liquid.LeadDamping, Liquid.LandPx) > t, t.ToString("0.000") + " s, worst after " + worst.ToString("0.00") + " px");
            float peak = 0;
            for (float x = 0; x < 0.6f; x += 0.002f) peak = Math.Max(peak, Lg.SpringStep(x, Liquid.LeadResponse, Liquid.LeadDamping));
            Check("liquid: the leading axis swings past its place a little (2 to 6 %), not more", peak > 1.02f && peak < 1.06f, peak.ToString("0.000"));
        }
        {
            var menu = new Rectangle(1000, 500, 260, 320);
            float open = Liquid.PourSec(Liquid.DropAt(menu, new Point(1260, 820), 22), menu, false);
            var win = new Rectangle(400, 200, 800, 700);
            float w = Liquid.PourSec(Liquid.PaneOf(win, 0.9f, 14), win, false);
            Check("liquid: a menu pours in under half a second, a window quicker (it starts nearly whole)",
                  open >= Liquid.MinPourSec && open <= Liquid.MaxPourSec && w >= Liquid.MinPourSec && w < open, open.ToString("0.000") + " / " + w.ToString("0.000"));
        }

        // ---- shapes
        {
            var a = new RectangleF(10, 20, 30, 40);
            var b = new RectangleF(100, 200, 300, 400);
            var over = Liquid.Mix(a, b, 1.05f, 1f);
            var thin = Liquid.Mix(new RectangleF(0, 0, 10, 10), new RectangleF(50, 50, 0, 0), 1.2f, 1.2f);
            Check("liquid: the pane goes edge by edge from the drop to its place; a swing carries the far edges past it; never thinner than 1 px",
                  Near(Liquid.Mix(a, b, 0, 0), a, 0.001f) && Near(Liquid.Mix(a, b, 1, 1), b, 0.001f) && over.Right > b.Right + 10 && over.Left > b.Left &&
                  Math.Abs(over.Top - b.Top) < 0.001f && thin.Width >= 1 && thin.Height >= 1, over + " " + thin);
            var at = new Rectangle(1000, 500, 260, 320);
            var d1 = Liquid.DropAt(at, new Point(1400, 900), 22);
            var d2 = Liquid.DropAt(at, new Point(1100, 600), 22);
            Check("liquid: a root menu's drop sits at the pointer, kept inside the menu",
                  d1.Right == at.Right && d1.Bottom == at.Bottom && d1.Width == 22 && Math.Abs(d2.X + 11 - 1100) < 0.01f && Math.Abs(d2.Y + 11 - 600) < 0.01f, d1 + " " + d2);
            var rowLeft = new Rectangle(760, 620, 240, 30);
            var rowRight = new Rectangle(1260, 620, 240, 30);
            var s1 = Liquid.SlitAt(at, rowLeft, 12);
            var s2 = Liquid.SlitAt(at, rowRight, 12);
            var s3 = Liquid.SlitAt(at, new Rectangle(760, 900, 240, 30), 12);
            Check("liquid: a submenu's drop is a slit on the edge that faces its parent row, as tall as the row, inside the submenu",
                  s1.Left == at.Left && s1.Width == 12 && s1.Top == 620 && s1.Height == 30 && s2.Right == at.Right && s2.Width == 12 && s3.Bottom == at.Bottom, s1 + " " + s2 + " " + s3);
            var pane = Liquid.PaneOf(new Rectangle(400, 200, 800, 700), 0.9f, 14);
            Check("liquid: a window's drop is the same pane a little smaller about its centre, a touch lower",
                  Math.Abs(pane.Width - 720) < 0.01f && Math.Abs(pane.Height - 630) < 0.01f && Math.Abs(pane.X - 440) < 0.01f && Math.Abs(pane.Y - 249) < 0.01f, pane.ToString());
            Check("liquid: the ghost window leaves room for the shadow and the swing", Liquid.Pad(at, 1f) >= 64 + 16 && Liquid.Pad(at, 1.5f) > Liquid.Pad(at, 1f), Liquid.Pad(at, 1f).ToString());
        }

        // ---- the frames of a pour
        var f = new GpuFrame();
        {
            var p = MenuPour(Pour.Open);
            bool more0 = p.Fill(f, 0);
            var r0 = GlassOf(f);
            float ink0 = f.InkOpacity, sh0 = f.Shadow;
            bool tied = true, swung = false, inkRises = true;
            float lastInk = 0;
            for (float t = 0; t < p.Sec; t += 1f / 180f)
            {
                p.Fill(f, t);
                var g = GlassOf(f);
                if (!Near(g, new RectangleF(f.InkX, f.InkY, f.InkW, f.InkH), 0.01f) || f.NBase != 1 || f.InkClip != 1 || f.InkHalo != 0) tied = false;
                if (g.Width > p.To.Width + 2 || g.Height > p.To.Height + 2) swung = true;
                if (f.InkOpacity < lastInk - 0.0001f) inkRises = false;
                lastInk = f.InkOpacity;
            }
            bool moreEnd = p.Fill(f, p.Sec);
            var rEnd = GlassOf(f);
            Check("liquid: an opening starts as the bare drop (no picture, no shadow yet)", more0 && Near(r0, p.From, 0.01f) && ink0 == 0 && sh0 == 0, r0 + " ink " + ink0);
            Check("liquid: every frame of an opening carries the picture stretched over the glass and cut to it, and the pane swings past its place on the way",
                  tied && swung && inkRises, "tied " + tied + " swung " + swung + " ink rises " + inkRises);
            Check("liquid: an opening's last frame is the thing exactly in its place, whole and opaque",
                  !moreEnd && Near(rEnd, p.To, 0.001f) && f.InkOpacity == 1 && f.Opacity == 1 && f.GlassOpacity == 1 && Math.Abs(f.Data[4] - 14) < 0.001f, rEnd + " ink " + f.InkOpacity);
            Check("liquid: the pour remembers where it is (for turning round)", Near(p.Now, p.To, 0.001f) && p.NowInk == 1, p.Now.ToString());
        }
        {
            var p = MenuPour(Pour.Drain);
            bool more0 = p.Fill(f, 0);
            var r0 = GlassOf(f);
            float ink0 = f.InkOpacity;
            bool noSwing = true, shrinks = true;
            float lastW = r0.Width;
            for (float t = 0; t < p.Sec; t += 1f / 180f)
            {
                p.Fill(f, t);
                var g = GlassOf(f);
                if (g.Width > p.From.Width + 0.01f || g.Width < p.To.Width - 0.5f) noSwing = false;
                if (g.Width > lastW + 0.01f) shrinks = false;
                lastW = g.Width;
            }
            p.Fill(f, p.Sec * 0.5f);
            float inkMid = f.InkOpacity, glassMid = f.GlassOpacity;
            bool moreEnd = p.Fill(f, p.Sec);
            Check("liquid: a closing starts as the thing itself and draws back into its drop without a swing",
                  more0 && Near(r0, p.From, 0.01f) && ink0 == 1 && noSwing && shrinks, r0 + " ink " + ink0 + " no swing " + noSwing + " shrinks " + shrinks);
            Check("liquid: in a closing the picture goes first, then the glass; the last frame is empty",
                  inkMid < 0.05f && glassMid > inkMid && !moreEnd && f.Opacity == 0, "mid ink " + inkMid + " glass " + glassMid + " end opacity " + f.Opacity);
            p.InkFrom = 0.4f;
            p.Fill(f, 0);
            Check("liquid: a pour turned round half way starts from the picture as far in as it was", Math.Abs(f.InkOpacity - 0.4f) < 0.001f, f.InkOpacity.ToString());
        }
        {
            var p = MenuPour(Pour.Fade);
            p.From = p.To = new RectangleF(80, 80, 260, 320);
            p.Fill(f, 0);
            float o0 = f.Opacity;
            var r0 = GlassOf(f);
            p.Fill(f, p.Sec / 2);
            float o1 = f.Opacity;
            bool more = p.Fill(f, p.Sec);
            Check("liquid: landed, the ghost fades off the real thing in place, without a shadow of its own",
                  o0 == 1 && o1 > 0.2f && o1 < 0.8f && !more && f.Opacity == 0 && f.Shadow == 0 && Near(r0, p.To, 0.001f) && Near(GlassOf(f), p.To, 0.001f), o0 + " " + o1 + " " + f.Opacity);
        }
    }

    static void ChecksLiquidGpu()
    {
        if (!GpuHost.Available) { Check("liquid gpu: (GPU not available here: checks skipped)", true, null); return; }
        int W = 420, H = 480;
        var back = new int[W * H];
        for (int i = 0; i < back.Length; i++) back[i] = unchecked((int)0xFF606060);
        using (var face = new Bitmap(260, 320, PixelFormat.Format32bppArgb))
        {
            // left half red, right half blue, alpha 0 as GDI can leave it
            var fd = face.LockBits(new Rectangle(0, 0, 260, 320), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var raw = new int[260 * 320];
            for (int y = 0; y < 320; y++) for (int x = 0; x < 260; x++) raw[y * 260 + x] = x < 130 ? 0x00E01010 : 0x001010E0;
            System.Runtime.InteropServices.Marshal.Copy(raw, 0, fd.Scan0, raw.Length);
            face.UnlockBits(fd);

            var p = MenuPour(Pour.Open);
            using (var end = LiquidGhost.FrameForTest(p, new Size(W, H), back, face, p.Sec))
            {
                if (end == null) { Check("liquid gpu: a pour's frame can be drawn offscreen", false, GpuHost.Status); return; }
                Color l = end.GetPixel(80 + 65, 240), r = end.GetPixel(80 + 195, 240), corner = end.GetPixel(81, 81), far = end.GetPixel(4, 4), edge = end.GetPixel(80 + 130, 82);
                Check("liquid gpu: landed, the ghost shows the thing's picture over its whole place, opaque",
                      l.A == 255 && l.R > 200 && l.B < 40 && r.A == 255 && r.B > 200 && r.R < 40 && edge.A == 255 && edge.R + edge.B > 180, l + " " + r + " " + edge);
                Check("liquid gpu: the picture is cut to the glass's round corner, and nothing is drawn far from the pane",
                      !(corner.A == 255 && corner.R > 200 && corner.B < 40) && far.A < 8, corner + " far " + far.A);
            }
            using (var start = LiquidGhost.FrameForTest(p, new Size(W, H), back, face, 0.004f))
            {
                Color drop = start.GetPixel(329, 389), mid = start.GetPixel(210, 240);
                Check("liquid gpu: it starts as a drop of glass where it comes from: no picture yet, nothing where the thing will be",
                      drop.A > 20 && !(drop.R > 180 && drop.G < 60) && !(drop.B > 180 && drop.G < 60) && mid.A < 8, drop + " mid " + mid.A);
            }
            // half way: the picture is stretched over the pane as it is (left half red, right half blue)
            float tm = 0.075f;
            using (var mid = LiquidGhost.FrameForTest(p, new Size(W, H), back, face, tm))
            {
                var now = p.Now;
                Color l = mid.GetPixel((int)(now.Left + now.Width * 0.25f), (int)(now.Top + now.Height / 2)), r = mid.GetPixel((int)(now.Left + now.Width * 0.75f), (int)(now.Top + now.Height / 2));
                Check("liquid gpu: on the way the picture rides on the pane, stretched to it (not at its final place)",
                      now.Width < 250 && now.Width > 40 && l.R > l.B + 30 && r.B > r.R + 30, now + " " + l + " " + r);
            }
            var d = MenuPour(Pour.Drain);
            using (var gone = LiquidGhost.FrameForTest(d, new Size(W, H), back, face, d.Sec))
            {
                int any = 0;
                for (int y = 0; y < H; y += 7) for (int x = 0; x < W; x += 7) if (gone.GetPixel(x, y).A > 2) any++;
                Check("liquid gpu: a closing's last frame is empty (nothing left on the screen)", any == 0, any + " px");
            }
            using (var solid = LiquidGhost.FrameForTest(d, new Size(W, H), null, face, 0))
            {
                Color c = solid == null ? Color.Empty : solid.GetPixel(210, 240);
                Check("liquid gpu: with no picture of what is behind (a window that moved), the closing still starts as the thing itself", c.A == 255 && (c.R > 200 || c.B > 200), c.ToString());
            }
        }

        // ---- the ghost's life: pour in -> land -> fade off; turned round; drained. Hidden windows.
        if (!Liquid.On) { Note("liquid: animations or transparency are off here: the ghost's life was not run"); return; }
        bool keep = LiquidGhost.TestKeepHidden;
        var grab0 = LayeredOverlay.GrabForTest;
        LiquidGhost.TestKeepHidden = true;
        LayeredOverlay.GrabForTest = delegate(Rectangle a) { var px = new int[a.Width * a.Height]; for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF405060); return px; };
        try
        {
            var at = new Rectangle(-20000, -20000, 240, 300);
            var owner = new object();
            int landedCalls = 0;
            int poured0 = LiquidGhost.Poured, landed0 = LiquidGhost.Landed, late0 = LiquidGhost.Late;
            using (var face = new Bitmap(240, 300, PixelFormat.Format32bppArgb))
            {
                bool began = LiquidGhost.Open(owner, at, Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22), 14, 1f, face, false, delegate { landedCalls++; });
                var g = LiquidGhost.Of(owner);
                bool phase1 = g != null && g.PhaseForTest == 1 && !g.Visible;
                bool landed = WaitFor(delegate { return landedCalls == 1; }, 3000);
                bool idle = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                Check("liquid ghost: a pour plays on the render thread, lands (the real thing is switched on once), fades off and frees its window",
                      began && phase1 && landed && idle && landedCalls == 1 && LiquidGhost.Poured == poured0 + 1 && LiquidGhost.Landed == landed0 + 1 && LiquidGhost.Late == late0,
                      "began " + began + " phase1 " + phase1 + " landed " + landed + " idle " + idle + " calls " + landedCalls + " late " + (LiquidGhost.Late - late0));

                // closed while it pours in: it turns round, the real thing is never switched on
                int calls2 = 0, rev0 = LiquidGhost.Reversed;
                bool began2 = LiquidGhost.Open(owner, at, Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22), 14, 1f, face, false, delegate { calls2++; });
                bool turned = LiquidGhost.Reverse(owner);
                var g2 = LiquidGhost.Of(owner);
                bool phase3 = g2 != null && g2.PhaseForTest == 3 && g2.PourForTest.Mode == Pour.Drain;
                bool idle2 = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                Check("liquid ghost: closed while it pours in, the pour turns round where it is and the real thing is never switched on",
                      began2 && turned && phase3 && idle2 && calls2 == 0 && LiquidGhost.Reversed == rev0 + 1 && !LiquidGhost.Reverse(owner),
                      "began " + began2 + " turned " + turned + " phase3 " + phase3 + " idle " + idle2 + " calls " + calls2);

                // a normal close: into the drop its opening came from
                int dr0 = LiquidGhost.Drained;
                bool closing = LiquidGhost.Close(owner, at, 14, 1f, face);
                var g3 = LiquidGhost.Of(owner);
                bool toDrop = g3 != null && g3.PhaseForTest == 3 && Math.Abs(g3.PourForTest.To.Width - 22) < 0.01f && g3.PourForTest.To.Right > g3.PourForTest.From.Right - 1;
                bool idle3 = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                Check("liquid ghost: a close drains the thing back into the drop its opening came from, then frees its window",
                      closing && toDrop && idle3 && LiquidGhost.Drained == dr0 + 1, "closing " + closing + " to drop " + toDrop + " idle " + idle3);

                // behind a closing's glass: what its opening grabbed while that is fresh, a new grab otherwise
                {
                    int rg0 = LiquidGhost.Regrabbed;
                    var o2 = new object();
                    bool b5 = LiquidGhost.Open(o2, at, Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22), 14, 1f, face, false, delegate { });
                    bool c5 = LiquidGhost.Close(o2, at, 14, 1f, face);
                    int fresh = LiquidGhost.Regrabbed - rg0;
                    LiquidGhost.Forget(o2);
                    bool c6 = LiquidGhost.Close(new object(), at, 14, 1f, face);
                    int taken = LiquidGhost.Regrabbed - rg0 - fresh;
                    bool idle5 = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                    Check("liquid ghost: a closing refracts what its opening grabbed while that is fresh, and grabs the screen anew when it has nothing",
                          b5 && c5 && c6 && fresh == 0 && taken == 1 && idle5, "open " + b5 + " close " + c5 + "/" + c6 + " regrabs " + fresh + "/" + taken + " idle " + idle5);
                }

                // the owner goes away mid-pour without a close: the ghost ends, the real thing is not touched
                int calls4 = 0;
                bool began4 = LiquidGhost.Open(owner, at, Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22), 14, 1f, face, false, delegate { calls4++; });
                LiquidGhost.Forget(owner);
                Check("liquid ghost: a thing that is gone takes its ghost with it at once", began4 && LiquidGhost.Of(owner) == null && LiquidGhost.LiveForTest == 0 && calls4 == 0, calls4.ToString());

                // more things at once than there are ghosts: the extra one is refused (it fades the old way)
                var owners = new object[8];
                int got = 0;
                for (int i = 0; i < owners.Length; i++)
                {
                    owners[i] = new object();
                    if (LiquidGhost.Open(owners[i], at, Liquid.DropAt(at, new Point(at.Right, at.Bottom), 22), 14, 1f, null, false, delegate { })) got++;
                }
                foreach (var o in owners) LiquidGhost.Forget(o);
                Check("liquid ghost: no more ghosts than its pool holds; the rest are told to show themselves", got == 6 && LiquidGhost.LiveForTest == 0, got.ToString());
            }
            Check("liquid ghost: none of this counted as trouble", !Liquid.Broken, null);
        }
        finally
        {
            LiquidGhost.TestKeepHidden = keep;
            LayeredOverlay.GrabForTest = grab0;
        }
    }

    static void ChecksWindowPour()
    {
        using (var one = new Bitmap(60, 40, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(one)) g.Clear(Color.Black);
            bool blank = WindowPour.Blank(one);
            one.SetPixel(30, 20, Color.White);
            using (var g = Graphics.FromImage(one)) g.FillRectangle(Brushes.Gray, 0, 0, 30, 40);
            Check("window pour: a surface of one colour counts as never drawn", blank && !WindowPour.Blank(one), null);
        }
        if (!GpuHost.Available || !Liquid.On) { Note("window pour: no GPU, or animations / transparency off: the Settings window's pour was not run"); return; }

        bool keep = LiquidGhost.TestKeepHidden, render0 = SettingsWindow.RenderMode, ign0 = SettingsWindow.GlassIgnoresWindows;
        var grab0 = LayeredOverlay.GrabForTest;
        var hook0 = SettingsWindow.ConfirmHook;
        string path = Path.Combine(Path.GetTempPath(), "octo-selftest-pour-" + Guid.NewGuid().ToString("N") + ".ini");
        LiquidGhost.TestKeepHidden = true;
        LayeredOverlay.GrabForTest = delegate(Rectangle a) { return new int[a.Width * a.Height]; };
        SettingsWindow.RenderMode = true;               // shown without activation
        SettingsWindow.GlassIgnoresWindows = true;
        SettingsWindow.ConfirmHook = delegate { return MacSheetChoice.DontSave; };
        try
        {
            int poured0 = LiquidGhost.Poured, drained0 = LiquidGhost.Drained, landed0 = LiquidGhost.Landed;
            var s = new SettingsWindow(path);
            try
            {
                s.ShowInTaskbar = false;
                s.StartPosition = FormStartPosition.Manual;
                s.Location = new Point(-30000, -30000);
                s.Pours = true;
                WindowPour.LastPicture = "";
                s.Show();
                bool cloakedAtShow = s.CloakedForTest;
                // (the Shown event comes through the message queue)
                bool began = WaitFor(delegate { return LiquidGhost.Poured == poured0 + 1; }, 3000);
                string how = WindowPour.LastPicture;
                double ms = WindowPour.LastOpenMs;
                // the cloaked window's surface against the window printing itself
                int differ = -1;
                using (var surf = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppArgb))
                using (var print = new Bitmap(s.Width, s.Height, PixelFormat.Format32bppArgb))
                {
                    if (WindowPour.Surface(s.Handle, surf))
                    {
                        s.DrawToBitmap(print, new Rectangle(0, 0, s.Width, s.Height));
                        differ = 0;
                        for (int y = 5; y < s.Height; y += 11)
                            for (int x = 5; x < s.Width; x += 11)
                            {
                                Color a = surf.GetPixel(x, y), b = print.GetPixel(x, y);
                                if (Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) > 24) differ++;
                            }
                    }
                }
                bool landed = WaitFor(delegate { return !s.CloakedForTest; }, 3000);
                bool idle = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                Note("window pour: picture by " + how + ", start cost " + ms.ToString("0") + " ms on the UI thread; cloaked surface vs print: " + (differ < 0 ? "surface unreadable" : differ + " sample px differ"));
                Check("window pour: Settings stays cloaked while its ghost pours it open, and is uncloaked when the pour lands",
                      cloakedAtShow && began && landed && idle && LiquidGhost.Landed == landed0 + 1 && (how == "surface" || how == "print"),
                      "cloaked " + cloakedAtShow + " began " + began + " landed " + landed + " idle " + idle + " picture " + how);
                // Windows asks every window before a shutdown; the shutdown may be called off after
                // that, so being asked must not drain or cloak the window
                bool asked = s.ClosingForTest(CloseReason.WindowsShutDown);
                Check("window pour: a shutdown that only asks leaves Settings up and uncloaked",
                      asked && !s.CloakedForTest && s.Visible && LiquidGhost.Drained == drained0 && LiquidGhost.LiveForTest == 0,
                      "asked " + asked + " cloaked " + s.CloakedForTest + " drained " + (LiquidGhost.Drained - drained0));
                int regrab0 = LiquidGhost.Regrabbed;
                s.Close();
                bool drained = LiquidGhost.Drained == drained0 + 1;
                bool idle2 = WaitFor(delegate { return LiquidGhost.LiveForTest == 0; }, 2000);
                // (an opaque window: its closing glass shows the window itself, grabbed then, not the
                // screen that was behind it when it opened)
                Check("window pour: closing Settings leaves a ghost that drains away after the window is gone, over a grab taken at the close",
                      drained && idle2 && s.IsDisposed && LiquidGhost.Regrabbed == regrab0 + 1, "drained " + drained + " idle " + idle2 + " regrabs " + (LiquidGhost.Regrabbed - regrab0));
            }
            finally { if (!s.IsDisposed) s.Dispose(); }
        }
        finally
        {
            LiquidGhost.TestKeepHidden = keep;
            LayeredOverlay.GrabForTest = grab0;
            SettingsWindow.RenderMode = render0;
            SettingsWindow.GlassIgnoresWindows = ign0;
            SettingsWindow.ConfirmHook = hook0;
            try { File.Delete(path); } catch (Exception) { }   // a test temp file left in %TEMP% is harmless
        }
    }

    static void ChecksFrameClock()
    {
        // by hand: a step runs once a frame with the frame's time, until it says it is done
        {
            int n = 0;
            float sum = 0;
            Func<float, bool> step = delegate(float dt) { n++; sum += dt; return n < 3; };
            FrameClock.Run(step);
            FrameClock.Run(step);                        // the same step twice is one step
            bool running = FrameClock.Running;
            for (int i = 0; i < 5; i++) FrameClock.StepForTest(0.004f);
            Check("frame clock: a step runs once per frame until it returns false; adding it twice does not run it twice",
                  running && n == 3 && Math.Abs(sum - 0.012f) < 1e-5f, n + " runs, " + sum);
        }
        // for real: paced by the compositor, on the UI thread
        {
            int n = 0;
            float min = 1, max = 0;
            int thread = System.Threading.Thread.CurrentThread.ManagedThreadId, other = 0;
            FrameClock.Reset();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            FrameClock.Run(delegate(float dt)
            {
                n++;
                if (System.Threading.Thread.CurrentThread.ManagedThreadId != thread) other++;
                if (n > 1) { min = Math.Min(min, dt); max = Math.Max(max, dt); }
                return n < 24;
            });
            // (pumped without sleeping: a Sleep here would be the pace measured)
            while (n < 24 && sw.ElapsedMilliseconds < 3000) { Application.DoEvents(); System.Threading.Thread.Yield(); }
            bool done = n >= 24;
            double ms = sw.Elapsed.TotalMilliseconds;
            Note("frame clock: 24 frames in " + ms.ToString("0") + " ms here (" + FrameClock.Report() + ")");
            Check("frame clock: frames come from the compositor's pace on the UI thread, each with its real time (0.5 to 50 ms), and stop when nothing moves",
                  done && other == 0 && min >= 0.0005f && max <= 0.05f && FrameClock.Frames >= 24 && ms < 2500, "done " + done + " n " + n + " dt " + min + ".." + max + " in " + ms.ToString("0") + " ms");
        }
    }

    static void ChecksAwakeHolds()
    {
        bool was = Awake.User;
        try
        {
            Awake.SetUser(false);
            bool off0 = !Awake.RequestHeld;
            Awake.SetUser(true);
            bool on = Awake.On, held = Awake.RequestHeld;
            Awake.SetUser(false);
            bool off1 = !Awake.On && !Awake.RequestHeld;
            Check("keep awake: on holds a power request of Octo's own for the display and the system (not only the thread's execution state); off releases it",
                  off0 && on && held && off1, "off " + off0 + " on " + on + " held " + held + " released " + off1);
            Check("keep awake: the idle timers are also reset on a heartbeat well inside the shortest sleep timeout", Awake.BeatMs >= 5000 && Awake.BeatMs <= 45000, Awake.BeatMs.ToString());
            // 12-08: the hold is published for idle-shutdown scripts (a test key, never the live one)
            const string TestKey = @"Software\Octo-SelfTest-Awake";
            Check("keep awake: the self-test never publishes to the live key unless asked", !Awake.Publish, null);
            Awake.Publish = true;
            Awake.UseStateKey(TestKey);
            Awake.SetUser(false);
            object v0 = R12AwakeValue(TestKey);
            Awake.SetUser(true);
            object v1 = R12AwakeValue(TestKey);
            Awake.SetCouch(true); Awake.SetUser(false);
            object vc = R12AwakeValue(TestKey);
            Awake.Exit();
            object vx = R12AwakeValue(TestKey);
            Check("keep awake: published as KeepAwake (0 off, 1 on, 1 in couch mode, 0 after exit) for idle-shutdown scripts",
                  Equals(v0, 0) && Equals(v1, 1) && Equals(vc, 1) && Equals(vx, 0), v0 + " " + v1 + " " + vc + " " + vx);
        }
        finally
        {
            Awake.Publish = false;
            Awake.UseStateKey(@"Software\Octo");
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Octo-SelfTest-Awake", false); } catch (Exception) { }
            Awake.SetCouch(false);
            Awake.SetUser(was);
        }
    }

    static object R12AwakeValue(string key)
    {
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)) return k == null ? null : k.GetValue(Awake.StateValue);
    }

    static void ChecksLiquidTouches()
    {
        // the notification capsule: thinner while it spreads, never at rest
        {
            var full = new RectangleF(20, 10, 300, 48);
            var fast = HudWindow.MorphCapsule(full, 200, HudWindow.Squash(9f));
            var rest = HudWindow.MorphCapsule(full, 300, HudWindow.Squash(0f));
            Check("liquid popup: the capsule is a little thinner about its middle while it spreads (7 % at most), and exactly itself at rest",
                  HudWindow.Squash(0) == 0 && HudWindow.Squash(100) == 0.07f && HudWindow.Squash(-100) == 0.07f && fast.Height < 48 && fast.Height >= 48 * 0.93f - 0.01f &&
                  Math.Abs(fast.Y + fast.Height / 2 - 34) < 0.01f && Near(rest, full, 0.001f), fast + " " + rest);
        }
        Check("liquid card: an opening card may swing a little past its height (under 10 %)", MacCard.Swing > 1.01f && MacCard.Swing < 1.1f, MacCard.Swing.ToString());

        // the logo: a bead of glass
        using (var pic = MacLogo.Picture(64))
        {
            Color corner = pic.GetPixel(0, 0), top = pic.GetPixel(22, 8), low = pic.GetPixel(32, 58), mid = pic.GetPixel(32, 28), side = pic.GetPixel(4, 40);
            Check("logo: a bead of violet glass (clear outside its round corners, lighter where the light enters at the top than at the bottom) with the white octopus in it",
                  corner.A == 0 && top.A > 200 && low.A > 200 && top.R + top.G + top.B > low.R + low.G + low.B + 40 && low.B > low.R && low.B > low.G + 40 &&
                  mid.R > 235 && mid.G > 235 && mid.B > 235 && side.A > 200 && side.B > side.G + 40, corner.A + " top " + top + " low " + low + " mid " + mid);
        }
        using (var path = MacLogo.Bead(new RectangleF(0, 0, 100, 100)))
        {
            var b = path.GetBounds();
            Check("logo: its outline is a superellipse that fills its square and has no flat corner cut",
                  Math.Abs(b.Width - 100) < 0.5f && Math.Abs(b.Height - 100) < 0.5f && path.IsVisible(12f, 12f) && !path.IsVisible(3f, 3f) && path.IsVisible(50f, 1f), b.ToString());
        }
        using (var ico = MacLogo.WindowIcon())
        using (var big = new Icon(ico, 48, 48))
        using (var small = new Icon(ico, 16, 16))
            Check("logo: the window icon carries every size Windows asks for (the bead from 24 px, the plain octopus under that)", big.Width == 48 && small.Width == 16, big.Width + " " + small.Width);
    }

    static void ChecksLiquidWindow()
    {
        var vs = SystemInformation.VirtualScreen;
        // in a corner of the desktop: the ghost's window is cut to the desktop, the thing still in it
        var at = new Rectangle(vs.X + 10, vs.Y + 10, 300, 200);
        var plain = Rectangle.Inflate(at, Liquid.Pad(at, 1.5f), Liquid.Pad(at, 1.5f));
        var win = LiquidGhost.WinFor(at, 1.5f);
        // a thing larger than the desktop, and one that is nowhere on it
        var huge = new Rectangle(vs.X - 50, vs.Y - 50, vs.Width + 100, vs.Height + 100);
        var away = new Rectangle(vs.X - 30000, vs.Y - 30000, 300, 200);
        Check("liquid ghost: its window keeps to the desktop (Windows.Forms cuts a larger one down); a thing off the desktop keeps the plain one",
              win == Rectangle.Intersect(plain, vs) && win.Contains(at) && win.X == vs.X && win.Y == vs.Y && win != plain &&
              LiquidGhost.WinFor(huge, 1f) == vs &&
              LiquidGhost.WinFor(away, 1f) == Rectangle.Inflate(away, Liquid.Pad(away, 1f), Liquid.Pad(away, 1f)),
              win + " of " + plain + " in " + vs);
    }

    static partial void ChecksLiquid()
    {
        try { ChecksLiquidWindow(); } catch (Exception ex) { Check("liquid window", false, ex.ToString()); }
        try { ChecksLiquidTouches(); } catch (Exception ex) { Check("liquid touches", false, ex.ToString()); }
        try { ChecksLiquidMaths(); } catch (Exception ex) { Check("liquid maths", false, ex.ToString()); }
        try { ChecksLiquidGpu(); } catch (Exception ex) { Check("liquid gpu", false, ex.ToString()); }
        try { ChecksWindowPour(); } catch (Exception ex) { Check("window pour", false, ex.ToString()); }
        try { ChecksFrameClock(); } catch (Exception ex) { Check("frame clock", false, ex.ToString()); }
        try { ChecksAwakeHolds(); } catch (Exception ex) { Check("keep awake", false, ex.ToString()); }
    }
}
