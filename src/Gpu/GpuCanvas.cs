// Grip GPU glass - one glass surface's textures: the backdrop chain (sharp copy of what is behind the
// overlay -> 1/2 -> 1/4 -> Gaussian blur -> smoothed luminance) and the overlay's ink layers, plus
// drawing a GpuFrame over them into a swap chain's back buffer or an offscreen target.
// The blur follows Glass.Frost (GpuShapeScene.BlurPx). Everything is made on first use and re-made
// when the size changes; nothing is allocated per frame. Call under GpuHost.Sync.
using System;
using System.Drawing;
using System.Drawing.Imaging;

sealed class GpuCanvas
{
    public int W, H;
    GpuDevice dev;
    int gen = -1;
    public GpuTex Sharp;
    GpuTex half, quarter, tmpH, blurH, tmpQ, blurQ, lum, blurred;
    GpuTex inkBase, inkLens;
    int inkW, inkH;
    Rectangle lensAt;
    GpuTex snap;                              // the snapshot as it was grabbed (live capture draws over Sharp)
    bool haveBackdrop, lumSeeded;
    float blurDone = -1;

    /// True once textures exist for this device generation and size.
    public bool Ready(GpuDevice d, int w, int h) { return dev == d && gen == GpuHost.Generation && W == w && H == h && Sharp != null; }

    /// (Re)makes the textures for w x h. Backdrop and ink must be supplied again afterwards.
    public void Size(GpuDevice d, int w, int h)
    {
        if (Ready(d, w, h)) return;
        Free();
        dev = d; gen = GpuHost.Generation; W = w; H = h;
        int hw = Math.Max(1, (w + 1) / 2), hh = Math.Max(1, (h + 1) / 2), qw = Math.Max(1, (hw + 1) / 2), qh = Math.Max(1, (hh + 1) / 2);
        Sharp = d.Target(w, h);
        half = d.Target(hw, hh); tmpH = d.Target(hw, hh); blurH = d.Target(hw, hh);
        quarter = d.Target(qw, qh); tmpQ = d.Target(qw, qh); blurQ = d.Target(qw, qh);
        lum = d.Target(Math.Max(1, (w + 15) / 16), Math.Max(1, (h + 15) / 16));
        d.Clear(Sharp, 0.11f, 0.11f, 0.12f, 1);       // until a backdrop arrives (solid glass still shows it through lenses)
        haveBackdrop = false; lumSeeded = false; blurDone = -1;
    }

    /// The device went away (its textures with it), or the surface is done.
    public void Forget() { dev = null; Sharp = half = quarter = tmpH = blurH = tmpQ = blurQ = lum = blurred = inkBase = inkLens = snap = offTarget = offStage = null; gen = -1; haveBackdrop = false; }

    public void Free()
    {
        if (dev != null && gen == GpuHost.Generation)
        {
            dev.Free(Sharp); dev.Free(half); dev.Free(quarter); dev.Free(tmpH); dev.Free(blurH); dev.Free(tmpQ); dev.Free(blurQ);
            dev.Free(lum); dev.Free(inkBase); dev.Free(inkLens); dev.Free(snap); dev.Free(offTarget); dev.Free(offStage);
        }
        Forget();
    }

    /// A copy of the snapshot as it was grabbed (made on first use): what live capture restores before
    /// it draws the window behind over it.
    public GpuTex SnapCopy()
    {
        if (snap == null) { snap = dev.Target(W, H); dev.Copy(snap, Sharp); }
        return snap;
    }

    /// Live capture stopped: back to the snapshot.
    public void RestoreSnapshot()
    {
        if (snap == null) return;
        dev.Copy(Sharp, snap);
        BackdropChanged(true);
    }

    /// Draws f into the offscreen target and waits for the GPU; milliseconds of GPU time (-1 unknown).
    public double MeasureFrame(GpuFrame f)
    {
        if (offTarget == null || offTarget.W != W || offTarget.H != H)
        {
            dev.Free(offTarget); dev.Free(offStage);
            offTarget = dev.Target(W, H); offStage = dev.Staging(W, H);
        }
        Render(f, offTarget, 0);
        dev.Flush();
        dev.TimeBegin();
        for (int i = 0; i < 8; i++) Render(f, offTarget, 0);
        double ms = dev.TimeEnd();
        dev.Unbind();
        return ms < 0 ? -1 : ms / 8;
    }

    /// What is behind the overlay: w x h BGRA pixels (a screen grab taken while the overlay was hidden).
    public void SetBackdrop(int[] px)
    {
        dev.Upload(Sharp, px);
        if (snap != null) dev.Copy(snap, Sharp);
        BackdropChanged(false);
    }

    /// Sharp was written by someone else (window capture): rebuild the chain on the next frame.
    /// live: the luminance eases to the new picture instead of jumping.
    public void BackdropChanged(bool live)
    {
        haveBackdrop = true;
        blurDone = -1;
        if (!live) lumSeeded = false;
    }

    public bool HasBackdrop { get { return haveBackdrop; } }

    /// The base ink layer: w x h premultiplied BGRA covering the scene from its top-left.
    public void SetInk(int[] px, int w, int h)
    {
        if (inkBase == null || inkW != w || inkH != h)
        {
            dev.Free(inkBase);
            inkBase = dev.Plain(w, h);
            inkW = w; inkH = h;
        }
        dev.Upload(inkBase, px);
    }

    /// The ink shown inside lenses (pre-magnified by the overlay): `at` = the part of the scene it covers.
    public void SetInkLens(int[] px, Rectangle at)
    {
        if (inkLens == null || inkLens.W != at.Width || inkLens.H != at.Height)
        {
            dev.Free(inkLens);
            inkLens = dev.Plain(at.Width, at.Height);
        }
        lensAt = at;
        dev.Upload(inkLens, px);
    }

    // blur + luminance for the current frost (only when the backdrop or the frost changed)
    void Chain(float k)
    {
        float sigma = GpuShapeScene.BlurPx(Glass.Frost, k);
        if (Math.Abs(sigma - blurDone) < 0.01f && blurred != null) return;
        bool first = blurDone < 0;
        if (first) { dev.Down(Sharp, half); dev.Down(half, quarter); }
        if (sigma < 7) { dev.Blur(half, tmpH, blurH, sigma / 2); blurred = blurH; }      // light frost keeps the half-size detail
        else { dev.Blur(quarter, tmpQ, blurQ, sigma / 4); blurred = blurQ; }
        dev.Lum(blurred, lum, W, H, lumSeeded ? 0.18f : 1f);
        lumSeeded = true;
        blurDone = sigma;
    }

    /// Draws the frame into target (the canvas's size).
    public void Render(GpuFrame f, GpuTex target, float time)
    {
        bool solid = Glass.Solid || !haveBackdrop || f.Solid;
        if (!solid) Chain(f.K);
        GpuShapeScene.Render(dev, f, target, W, H, Sharp, solid ? Sharp : blurred, solid ? Sharp : lum, inkBase, inkLens, inkW, inkH, lensAt, Glass.Level, solid, time);
    }

    // ---------------------------------------------------------------- offscreen (previews, selftests, --render)
    GpuTex offTarget, offStage;

    /// The frame as a picture (premultiplied ARGB), without a window: what the overlay would put on screen.
    public Bitmap RenderBitmap(GpuFrame f, float time)
    {
        if (offTarget == null || offTarget.W != W || offTarget.H != H)
        {
            dev.Free(offTarget); dev.Free(offStage);
            offTarget = dev.Target(W, H); offStage = dev.Staging(W, H);
        }
        Render(f, offTarget, time);
        dev.Unbind();
        dev.Copy(offStage, offTarget);
        var px = new int[W * H];
        dev.Read(offStage, px, W, H);
        var bmp = new Bitmap(W, H, PixelFormat.Format32bppPArgb);
        Glass.Store(bmp, px, PixelFormat.Format32bppPArgb);
        return bmp;
    }

    /// One-call offscreen render for previews and tests: backdrop (may be null = solid glass) + ink
    /// (may be null) + frame -> picture. Null when the GPU is not available.
    public static Bitmap Offscreen(int w, int h, int[] backdrop, int[] ink, int[] inkLens, GpuFrame f) { return Offscreen(w, h, backdrop, ink, inkLens, new Rectangle(0, 0, w, h), f); }

    public static Bitmap Offscreen(int w, int h, int[] backdrop, int[] ink, int[] inkLens, Rectangle lensRect, GpuFrame f)
    {
        lock (GpuHost.Sync)
        {
            var d = GpuHost.Ensure();
            if (d == null) return null;
            var cv = new GpuCanvas();
            try
            {
                cv.Size(d, w, h);
                if (backdrop != null) cv.SetBackdrop(backdrop);
                if (ink != null) cv.SetInk(ink, w, h);
                if (inkLens != null) cv.SetInkLens(inkLens, lensRect);
                return cv.RenderBitmap(f, 0);
            }
            catch (Exception ex) { GpuHost.Failed(ex, "offscreen render"); return null; }
            finally { cv.Free(); }
        }
    }
}
