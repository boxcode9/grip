// Grip - self-test checks for the backdrop of a GPU overlay that is already on screen. Found on the
// real screen (--gpulive): a DirectComposition window is in a plain screen grab, so a snapshot taken
// while the overlay is visible would have the overlay's own glass in it. LayeredOverlay.GpuBehind
// takes the part the window covers from the backdrop it already has. Here the screen grab is a
// stand-in that paints a marker colour wherever the "window" is. No window is shown.
using System;
using System.Drawing;
using System.Windows.Forms;

static partial class SelfTest
{
    const int GhostMark = unchecked((int)0xFFFF00FF);

    // what the pretend screen shows at (x, y): never the marker
    static int ScreenAt(int x, int y) { return unchecked((int)0xFF000000) | ((x * 7 + y * 13) & 255) << 8 | ((x ^ y) & 127); }

    static int[] PretendGrab(Rectangle area, Rectangle ghost)
    {
        var px = new int[area.Width * area.Height];
        for (int y = 0; y < area.Height; y++)
            for (int x = 0; x < area.Width; x++)
            {
                int sx = area.X + x, sy = area.Y + y;
                px[y * area.Width + x] = ghost.Contains(sx, sy) ? GhostMark : ScreenAt(sx, sy);
            }
        return px;
    }

    // marker pixels in a backdrop, and pixels that are not what the pretend screen shows there
    static void Judge(int[] px, Rectangle at, out int ghosts, out int wrong)
    {
        ghosts = 0; wrong = 0;
        if (px == null || px.Length != at.Width * at.Height) { ghosts = wrong = -1; return; }
        for (int y = 0; y < at.Height; y++)
            for (int x = 0; x < at.Width; x++)
            {
                int c = px[y * at.Width + x];
                if (c == GhostMark) ghosts++;
                else if (c != ScreenAt(at.X + x, at.Y + y)) wrong++;
            }
    }

    static partial void ChecksGpuBackdrop()
    {
        // ---------------------------------------------------------------- the patch itself (pure)
        {
            var dstAt = new Rectangle(100, 200, 10, 8);
            var srcAt = new Rectangle(102, 201, 6, 5);
            var src = new int[srcAt.Width * srcAt.Height];
            for (int y = 0; y < srcAt.Height; y++) for (int x = 0; x < srcAt.Width; x++) src[y * srcAt.Width + x] = (srcAt.X + x) << 12 | (srcAt.Y + y);
            var dst = new int[dstAt.Width * dstAt.Height];
            for (int i = 0; i < dst.Length; i++) dst[i] = -1;
            int unknown = BackdropPatch.Apply(dst, dstAt, src, srcAt, srcAt);
            bool placed = true, kept = true;
            for (int y = 0; y < dstAt.Height; y++)
                for (int x = 0; x < dstAt.Width; x++)
                {
                    int sx = dstAt.X + x, sy = dstAt.Y + y, c = dst[y * dstAt.Width + x];
                    if (srcAt.Contains(sx, sy)) { if (c != (sx << 12 | sy)) placed = false; }
                    else if (c != -1) kept = false;
                }
            Check("backdrop patch: the covered part comes from the old backdrop, pixel for pixel in place", unknown == 0 && placed, "unknown " + unknown);
            Check("backdrop patch: nothing outside the covered part is touched", kept, null);
            for (int i = 0; i < dst.Length; i++) dst[i] = -1;
            unknown = BackdropPatch.Apply(dst, dstAt, src, srcAt, new Rectangle(90, 190, 40, 40));
            Check("backdrop patch: covered pixels the old backdrop does not know are counted and left as grabbed", unknown == 80 - 30 && dst[0] == -1, unknown.ToString());
            Check("backdrop patch: no old backdrop = all of it unknown, nothing written", BackdropPatch.Apply(dst, dstAt, null, Rectangle.Empty, dstAt) == 80, null);
            Check("backdrop patch: a window elsewhere changes nothing", BackdropPatch.Apply(dst, dstAt, src, srcAt, new Rectangle(500, 500, 50, 50)) == 0, null);
            Check("backdrop patch: an old backdrop of the wrong size is not read", BackdropPatch.Apply(dst, dstAt, new int[5], srcAt, srcAt) == 30, null);
        }

        if (!GpuHost.Available) { Check("gpu backdrop: (GPU not available here: overlay checks skipped)", true, null); return; }
        var hook0 = LayeredOverlay.GrabForTest;
        int unknown0 = LayeredOverlay.BackdropUnknown;
        var ghost = Rectangle.Empty;
        try
        {
            LayeredOverlay.GrabForTest = delegate(Rectangle area) { return PretendGrab(area, ghost); };
            int g, w;

            // ------------------------------------------------------------ keyboard: re-snapshot, move + drop, re-place
            KeyboardOverlay.NoHintCount = true;
            using (var kb = new KeyboardOverlay())
            {
                var v = new KbView { Petal = 1, Echo = "hi" };
                Size ls = KeyboardOverlay.LogicalSize;
                kb.CostSetup(ls.Width, ls.Height, 1f, true);
                if (!kb.GpuActive) Check("gpu backdrop: keyboard on the GPU", false, GpuHost.Status);
                else
                {
                    kb.SnapshotForTest();                         // as at open: hidden, a plain grab
                    Judge(kb.BackdropForTest, kb.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: hidden keyboard = the plain screen behind it", g == 0 && w == 0 && kb.BackdropAtForTest == kb.Bounds, g + " " + w);
                    kb.TestOnScreen = true;                       // from here the grab holds the keyboard wherever it is
                    ghost = kb.Bounds;
                    int p0 = LayeredOverlay.BackdropPatches;
                    kb.SnapshotForTest();
                    Judge(kb.BackdropForTest, kb.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: a snapshot with the keyboard on screen never holds the keyboard", g == 0 && w == 0 && LayeredOverlay.BackdropPatches == p0 + 1, g + " ghost px, " + w + " wrong");

                    // move mode: the work area is taken at the start, the drop cuts its glass out of that
                    var mv = new KbView { Petal = 1, Echo = "hi", Moving = true };
                    kb.DragForTest(mv);                           // move begins (the keyboard still where it was)
                    kb.AddMove(40, 30);
                    kb.DragForTest(mv);
                    var moved = kb.Bounds;
                    ghost = moved;
                    kb.DragForTest(v);                            // the drop
                    Judge(kb.BackdropForTest, kb.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: dropped somewhere else, its glass is the screen there, without the keyboard",
                          g == 0 && w == 0 && kb.BackdropAtForTest == moved && moved != new Rectangle(-32000, -32000, ls.Width, ls.Height), g + " ghost px, " + w + " wrong, at " + kb.BackdropAtForTest);

                    // a DPI / display change: placed again (its saved spot, here bottom-centre), grabbed
                    // before the window moves
                    ghost = kb.Bounds;
                    var before = kb.Bounds;
                    kb.ReplaceForTest(new KbView { Petal = 1, Echo = "hi" });
                    Judge(kb.BackdropForTest, kb.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: a display change re-places it and its new glass holds no keyboard",
                          g == 0 && w == 0 && kb.Bounds != before && kb.BackdropAtForTest == kb.Bounds, g + " ghost px, " + w + " wrong, " + before + " -> " + kb.Bounds);
                    Check("gpu backdrop: the GPU link got each backdrop (window-sized)", kb.BackdropForTest != null && kb.BackdropForTest.Length == kb.Width * kb.Height, null);
                    kb.GoneForTest();
                    Check("gpu backdrop: hiding drops it", kb.BackdropForTest == null, null);
                }
            }
            KeyboardOverlay.NoHintCount = false;

            // ------------------------------------------------------------ the popup shown again while it is up (wider text)
            ghost = Rectangle.Empty;
            using (var osd = new Osd())
            {
                osd.TestHidden = true;
                osd.Flash("Saved", "", Color.FromArgb(52, 199, 89), 400);
                if (!osd.GpuActive) Check("gpu backdrop: popup on the GPU", false, GpuHost.Status);
                else
                {
                    var first = osd.BackdropAtForTest;
                    osd.TestOnScreen = true;
                    ghost = osd.Bounds;
                    osd.Flash("Couch mode on", "Playnite Fullscreen  ·  PC stays awake", Color.FromArgb(52, 199, 89), 400);
                    Judge(osd.BackdropForTest, osd.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: a popup replaced while it is up (wider) holds nothing of the old one",
                          g == 0 && w == 0 && osd.BackdropAtForTest.Width > first.Width, g + " ghost px, " + w + " wrong, " + first + " -> " + osd.BackdropAtForTest);
                }
                osd.HideNow();
            }

            // ------------------------------------------------------------ quick menu re-opened / ring flashed again while up
            ghost = Rectangle.Empty;
            using (var qm = new QuickMenuOverlay())
            {
                qm.TestHidden = true;
                var qv = new QuickView { Sel = 2 };
                for (int i = 0; i < 8; i++) qv.Labels[i] = "Slot " + i;
                qm.Target = qv;
                qm.ShowAt();
                if (qm.GpuActive)
                {
                    qm.TestOnScreen = true;
                    ghost = qm.Bounds;
                    qm.ShowAt();
                    Judge(qm.BackdropForTest, qm.BackdropAtForTest, out g, out w);
                    Check("gpu backdrop: the quick menu opened again while it is up holds nothing of itself", g == 0 && w == 0, g + " ghost px, " + w + " wrong");
                }
                else Check("gpu backdrop: quick menu on the GPU", false, GpuHost.Status);
                qm.HideNow();
            }
            Check("gpu backdrop: no pixel was ever left under a window", LayeredOverlay.BackdropUnknown == unknown0, (LayeredOverlay.BackdropUnknown - unknown0).ToString());
        }
        catch (Exception ex) { Check("gpu backdrop: overlays", false, ex.ToString()); }
        finally
        {
            LayeredOverlay.GrabForTest = hook0;
            KeyboardOverlay.NoHintCount = false;
        }
    }
}
