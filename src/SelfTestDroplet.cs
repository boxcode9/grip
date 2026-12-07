// Octo - deterministic drop motion checks. No displayed windows or input.
using System;
using System.Drawing;

static partial class SelfTest
{
    static partial void ChecksDroplet()
    {
        Check("droplet: window reaches monitor top even below a tall reserved working area",
              Droplet.Rows(252, 0, 1) == 252 && Droplet.Rows(-828, -1080, 1) == 252,
              "rows " + Droplet.Rows(252, 0, 1));
        Check("droplet: no edge and window above edge need no extra rows",
              Droplet.Rows(20, int.MinValue, 1) == 0 && Droplet.Rows(-20, 0, 1) == 0, null);
        Check("droplet: screen pixels are not scaled a second time",
              Droplet.Rows(75, 0, 1.5f) == 75, null);
        foreach (float k in new float[] { 1f, 1.5f, 2f })
        {
            foreach (float height in new float[] { 42, 58 })
            {
                var cap = new SizeF(340 * k, height * k);
                var play = HudArt.DropFor(cap, k, (int)(50 * k), DropPlay.Appear, 0);
                var rest = play.Rest;
                float cx = play.Cx;
                var p = new DropPose();
                string id = "droplet " + k + "x h" + height + ": ";
                Droplet.Appear(0.03f, cx, 0, rest, p);
                Check(id + "bead emerges across the top edge without ink",
                      p.Body.Top < 0 && p.Body.Bottom > 0 && p.PoolR > 0 && p.Symbol == 0 && p.Words == 0, p.Body.ToString());
                bool falls = true, compact = true, finite = true;
                float lastY = -1;
                for (int i = 0; i <= 180; i++)
                {
                    float t = Droplet.SwellSec + Droplet.FallSec * i / 180f;
                    Droplet.Appear(t, cx, 0, rest, p);
                    falls &= p.Cy >= lastY; lastY = p.Cy;
                    compact &= p.Body.Width <= rest.Height && p.Words == 0;
                    finite &= !float.IsNaN(p.Cy) && !float.IsInfinity(p.Cy) && p.Hx > 0 && p.Hy > 0;
                }
                Check(id + "falls downward as a compact bead before any words", falls && compact && finite, null);
                Droplet.Appear(Droplet.LandAt - 0.00001f, cx, 0, rest, p);
                RectangleF before = p.Body;
                Droplet.Appear(Droplet.LandAt, cx, 0, rest, p);
                Check(id + "landing is continuous in position and size",
                      Math.Abs(before.Y - p.Body.Y) < 0.02f * k && Math.Abs(before.Width - p.Body.Width) < 0.02f * k &&
                      Math.Abs(before.Height - p.Body.Height) < 0.02f * k && Math.Abs(p.Body.Bottom - rest.Bottom) < 0.01f, p.Body.ToString());
                float landH = p.Hy;
                Droplet.Appear(Droplet.LandAt + 0.02f, cx, 0, rest, p);
                Check(id + "landing squashes before sideways expansion", p.Hy < landH && p.Body.Width < rest.Height * 1.1f, null);
                Droplet.Appear(Droplet.LandAt + 0.18f, cx, 0, rest, p);
                Check(id + "landed bead expands and reveals content", p.Body.Width > rest.Width * 0.8f && p.Symbol > 0.9f && p.Words > 0.8f, null);
                Check(id + "readability precedes bounded completion", Droplet.ReadableAt(rest) < play.Sec && play.Sec <= Droplet.MaxAppearSec, null);
                var frame = new GpuFrame();
                play.Fill(frame, 0.2f);
                Check(id + "frame program ends at exact resting capsule",
                      !play.Fill(frame, play.Sec) && frame.Count == 2 && frame.InkBase && frame.InkFeather == 0 && frame.InkOpacity == 1 &&
                      frame.Data[0] == cx && frame.Data[1] == rest.Y + rest.Height / 2 && frame.Data[2] == rest.Width / 2 &&
                      frame.Data[3] == rest.Height / 2 && play.NowW == rest.Width, null);
                var leave = HudArt.DropFor(cap, k, (int)(50 * k), DropPlay.Leave, 0);
                leave.Fill(frame, 0);
                Check(id + "exit starts at rest", frame.Data[2] == rest.Width / 2 && frame.Data[1] == rest.Y + rest.Height / 2, null);
                Droplet.Leave(Droplet.LeaveSec, cx, 0, rest, rest.Width, p);
                Check(id + "exit ends above edge and clears all ink",
                      p.Body.Bottom < 0 && !leave.Fill(frame, leave.Sec) && frame.Count == 0 && frame.Opacity == 0 && !frame.InkBase, null);
                Droplet.Appear(0.22f, cx, 0, rest, p);
                float matched = Droplet.AppearTimeAt(p.Cy, cx, 0, rest);
                Check(id + "reverse lookup preserves falling height", Math.Abs(matched - 0.22f) < 0.0001f, matched.ToString());
                play.T0 = 0.2f;
                var other = HudArt.DropFor(cap, k, (int)(50 * k), DropPlay.Appear, 0);
                var expected = new GpuFrame();
                play.Fill(frame, 0.04f); other.Fill(expected, 0.24f);
                Check(id + "handover time offset matches uninterrupted motion",
                      Math.Abs(frame.Data[1] - expected.Data[1]) < 0.001f && Math.Abs(frame.Data[2] - expected.Data[2]) < 0.001f, null);
                play.T0 = 0;
                play.Fill(frame, 0.42f); play.Fill(frame, 0.1f); play.Fill(frame, 0.42f);
                other.Fill(expected, 0.42f);
                Check(id + "random access is independent of previous frames",
                      frame.Data[0] == expected.Data[0] && frame.Data[1] == expected.Data[1] && frame.Data[2] == expected.Data[2] &&
                      frame.InkRight == expected.InkRight && frame.InkEdge == expected.InkEdge, null);
                frame.CopyTo(expected);
                Check(id + "GPU submission copies the ink wipe",
                      frame.InkLeft == expected.InkLeft && frame.InkRight == expected.InkRight && frame.InkSplit == expected.InkSplit &&
                      frame.InkFeather == expected.InkFeather && frame.InkEdge == expected.InkEdge, null);
            }
        }
        ChecksDropletLifecycle();
    }

    // Freeze only the renderer while driving message transitions; motion time is supplied explicitly.
    // The HWND is never shown and all backdrop pixels are synthetic.
    static void ChecksDropletLifecycle()
    {
        if (!GpuHost.Available || !Theme.AnimationsOnCached) return;
        var grab = LayeredOverlay.GrabForTest;
        bool off = Droplet.Off;
        try
        {
            Droplet.Off = false;
            LayeredOverlay.GrabForTest = delegate(Rectangle r) { return new int[r.Width * r.Height]; };
            lock (GpuHost.Sync)
            using (var hud = new DropTestWindow())
            {
                hud.Notice("First");
                Check("droplet lifecycle: hidden notification starts at actual monitor edge",
                      hud.GpuActive && hud.DroppingForTest && !hud.Visible && hud.Top == -1080 && hud.RowsForTest == 252, null);
                var first = hud.PlayForTest;
                first.Fill(new GpuFrame(), 0.2f);
                hud.Notice("Replacement during fall");
                Check("droplet lifecycle: replacement continues fall instead of restarting",
                      hud.DroppingForTest && hud.PlayForTest != first && Math.Abs(hud.PlayForTest.T0 - 0.2f) < 0.0001f, null);
                hud.PlayForTest.Fill(new GpuFrame(), 0.2f);  // absolute time 0.4: already landed
                hud.Notice("Replacement after landing");
                Check("droplet lifecycle: landed replacement uses ordinary width morph", !hud.DroppingForTest && hud.PlayForTest == null, null);
                hud.DismissForTest();
                Check("droplet lifecycle: dismissal starts reverse drop", hud.LeavingForTest && !hud.Visible, null);
                hud.PlayForTest.Fill(new GpuFrame(), 0.19f);
                float y = hud.PlayForTest.NowY, hy = hud.PlayForTest.NowH;
                hud.Notice("New message during exit");
                var p = new DropPose();
                var next = hud.PlayForTest;
                Droplet.Appear(next.T0, next.Cx, next.Top, next.Rest, p);
                // where it is and how big it is, both (matching the height alone made it shrink by a third
                // in one frame): no worse than the height-only match on the two together, and close on each
                var q = new DropPose();
                Droplet.Appear(Droplet.AppearTimeAt(y, next.Cx, next.Top, next.Rest), next.Cx, next.Top, next.Rest, q);
                float err = Math.Abs(p.Cy - y) + 2 * Math.Abs(p.Hy - hy), errHeightOnly = Math.Abs(q.Cy - y) + 2 * Math.Abs(q.Hy - hy);
                Check("droplet lifecycle: lifted bead reverses near its current height and size",
                      hud.DroppingForTest && hy > 0 && err <= errHeightOnly + 0.01f && Math.Abs(p.Cy - y) < 3 && Math.Abs(p.Hy - hy) < 3,
                      "dy " + (p.Cy - y).ToString("0.00") + " dh " + (p.Hy - hy).ToString("0.00") + " (height only: dh " + (q.Hy - hy).ToString("0.00") + ")");
                hud.DismissForTest();
                Check("droplet lifecycle: dismissal while falling waits for landing", hud.DroppingForTest && !hud.LeavingForTest, null);
                hud.HideNow();
                Check("droplet lifecycle: hide resets motion and hidden presence",
                      !hud.UpHiddenForTest && !hud.DroppingForTest && !hud.LeavingForTest && hud.PlayForTest == null, null);
                Droplet.Off = true;
                hud.Notice("Fallback");
                Check("droplet lifecycle: disabled drop retains circle morph fallback",
                      !hud.DroppingForTest && Math.Abs(hud.MorphWidthForTest - hud.CapForTest.Height) < 0.01f, null);
                hud.HideNow();
            }
        }
        finally { LayeredOverlay.GrabForTest = grab; Droplet.Off = off; }
    }

    sealed class DropTestWindow : HudWindow
    {
        internal DropTestWindow() { TestHidden = true; Morph = true; }
        internal void Notice(string text)
        {
            DropFromY = -1080;
            var c = Osd.Content(text, "Synthetic backdrop", Color.Empty, null);
            var cap = HudArt.Measure(c, 1, 560);
            var size = HudArt.WindowSize(cap, 1);
            var win = new Rectangle(100, -828, size.Width, size.Height);
            Present(c, cap, 1, win, new PointF(size.Width / 2f, size.Height / 2f), 0.9f);
        }
    }
}
