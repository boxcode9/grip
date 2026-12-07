// LiquidTrial - live backdrops.
//  WindowCapture: Windows.Graphics.Capture of the top-level window under the keyboard (raw WinRT COM:
//    RoGetActivationFactory + vtable calls, no projections). A per-window capture never contains our
//    overlay, so there is no feedback loop and the keyboard stays visible to stream capture
//    (Rubylight). Outside that window's rect the open-time snapshot stands in.
//  DesktopDup: DXGI Desktop Duplication of the whole output, with our window excluded from capture
//    (WDA_EXCLUDEFROMCAPTURE): also live under everything, but the keyboard then disappears from
//    streams too. Third option only.
using System;
using System.Runtime.InteropServices;

sealed unsafe class WindowCapture : IDisposable
{
    IntPtr interop, statics, rtDevice, item, pool, session;
    public IntPtr Target;
    public string Error = "";
    int poolW, poolH;
    public int Frames, LastW, LastH;
    public W.RECT LastCopy;                // keyboard-local rect the last frame wrote
    public bool BorderOff;

    // vtable slots (windows.graphics.capture.h; IInspectable adds 3, 4, 5)
    const int Interop_CreateForWindow = 3, Item_get_Size = 7, Statics2_CreateFreeThreaded = 6, Pool_Recreate = 6, Pool_TryGetNextFrame = 7,
              Pool_CreateCaptureSession = 10, Session_StartCapture = 6, Session2_put_Cursor = 7, Session3_put_Border = 7,
              Frame_get_Surface = 6, Frame_get_ContentSize = 8, Access_GetInterface = 3, Closable_Close = 6;

    public static bool Supported(out string why)
    {
        why = "";
        IntPtr f;
        int hr = Com.Factory("Windows.Graphics.Capture.GraphicsCaptureItem", Com.IID_IGraphicsCaptureItemInterop, out f);
        if (hr < 0) { why = "no capture interop 0x" + hr.ToString("X8"); return false; }
        Com.Release(ref f);
        return true;
    }

    /// Starts capturing hwnd with the device's D3D. False (and Error) if it can't.
    public bool Start(Gpu g, IntPtr hwnd)
    {
        Stop();
        Target = hwnd;
        try
        {
            if (interop == IntPtr.Zero)
            {
                Com.Check(Com.Factory("Windows.Graphics.Capture.GraphicsCaptureItem", Com.IID_IGraphicsCaptureItemInterop, out interop), "capture item factory");
                Com.Check(Com.Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", Com.IID_IDirect3D11CaptureFramePoolStatics2, out statics), "frame pool factory");
                Com.Check(Dx.CreateDirect3D11DeviceFromDXGIDevice(g.DxgiDevice, out rtDevice), "CreateDirect3D11DeviceFromDXGIDevice");
            }
            IntPtr it;
            Com.Check(Com.Fn<F3>(interop, Interop_CreateForWindow)(interop, hwnd, Com.IID_IGraphicsCaptureItem, (IntPtr)(&it)), "CreateForWindow");
            item = it;
            long size;
            Com.Check(Com.Fn<F1>(item, Item_get_Size)(item, (IntPtr)(&size)), "item size");
            poolW = (int)(size & 0xFFFFFFFF); poolH = (int)(size >> 32);
            if (poolW <= 0 || poolH <= 0) throw new Exception("empty window");
            IntPtr pl;
            Com.Check(Com.Fn<F5>(statics, Statics2_CreateFreeThreaded)(statics, rtDevice, Com.P(87), Com.P(2), Com.P(size), (IntPtr)(&pl)), "CreateFreeThreaded");
            pool = pl;
            IntPtr se;
            Com.Check(Com.Fn<F2>(pool, Pool_CreateCaptureSession)(pool, item, (IntPtr)(&se)), "CreateCaptureSession");
            session = se;
            IntPtr s2, s3;
            if (Com.QI(session, Com.IID_IGraphicsCaptureSession2, out s2) >= 0) { Com.Fn<F1>(s2, Session2_put_Cursor)(s2, IntPtr.Zero); Com.Release(ref s2); }
            BorderOff = false;
            if (Com.QI(session, Com.IID_IGraphicsCaptureSession3, out s3) >= 0) { BorderOff = Com.Fn<F1>(s3, Session3_put_Border)(s3, IntPtr.Zero) >= 0; Com.Release(ref s3); }
            Com.Check(Com.Fn<F0>(session, Session_StartCapture)(session), "StartCapture");
            Frames = 0;
            Error = "";
            return true;
        }
        catch (Exception ex) { Error = ex.Message; Stop(); return false; }
    }

    /// Takes the newest frame, if any, and copies the part of the window under the keyboard into
    /// sharp (after restoring the snapshot underneath). kb: the keyboard's screen rect.
    public bool Poll(Gpu g, Tex sharp, Tex snap, W.RECT kb, out bool lost)
    {
        lost = false;
        if (pool == IntPtr.Zero) return false;
        IntPtr frame;
        int hr = Com.Fn<F1>(pool, Pool_TryGetNextFrame)(pool, (IntPtr)(&frame));
        if (hr < 0) { lost = true; Error = "TryGetNextFrame 0x" + hr.ToString("X8"); return false; }
        if (frame == IntPtr.Zero) return false;
        IntPtr surface = IntPtr.Zero, access = IntPtr.Zero, tex = IntPtr.Zero;
        bool copied = false;
        try
        {
            long cs;
            Com.Fn<F1>(frame, Frame_get_ContentSize)(frame, (IntPtr)(&cs));
            int cw = (int)(cs & 0xFFFFFFFF), ch = (int)(cs >> 32);
            LastW = cw; LastH = ch;
            if (Com.Fn<F1>(frame, Frame_get_Surface)(frame, (IntPtr)(&surface)) < 0) return false;
            if (Com.QI(surface, Com.IID_IDirect3DDxgiInterfaceAccess, out access) < 0) return false;
            IntPtr t;
            if (Com.Fn<F2>(access, Access_GetInterface)(access, Com.IID_ID3D11Texture2D, (IntPtr)(&t)) < 0) return false;
            tex = t;
            W.RECT wr;
            if (W.DwmGetWindowAttribute(Target, 9 /*EXTENDED_FRAME_BOUNDS*/, out wr, 16) != 0) W.GetWindowRect(Target, out wr);
            int vw = Math.Min(cw, poolW), vh = Math.Min(ch, poolH);
            int x0 = Math.Max(kb.L, wr.L), y0 = Math.Max(kb.T, wr.T), x1 = Math.Min(kb.R, Math.Min(wr.R, wr.L + vw)), y1 = Math.Min(kb.B, Math.Min(wr.B, wr.T + vh));
            g.Copy(sharp, snap);
            if (x1 > x0 && y1 > y0) g.CopyRegion(sharp.T, x0 - kb.L, y0 - kb.T, tex, x0 - wr.L, y0 - wr.T, x1 - x0, y1 - y0);
            LastCopy = new W.RECT { L = Math.Max(0, x0 - kb.L), T = Math.Max(0, y0 - kb.T), R = Math.Max(0, x1 - kb.L), B = Math.Max(0, y1 - kb.T) };
            copied = true;
            Frames++;
            if (cw != poolW || ch != poolH)
            {
                poolW = cw; poolH = ch;
                long size = ((long)ch << 32) | (uint)cw;
                Com.Fn<F4>(pool, Pool_Recreate)(pool, rtDevice, Com.P(87), Com.P(2), Com.P(size));
            }
        }
        finally
        {
            Com.Release(ref tex);
            Com.Release(ref access);
            Com.Release(ref surface);
            IntPtr cl;
            if (Com.QI(frame, Com.IID_IClosable, out cl) >= 0) { Com.Fn<F0>(cl, Closable_Close)(cl); Com.Release(ref cl); }
            Com.Release(ref frame);
        }
        return copied;
    }

    public void Stop()
    {
        IntPtr cl;
        if (session != IntPtr.Zero && Com.QI(session, Com.IID_IClosable, out cl) >= 0) { Com.Fn<F0>(cl, Closable_Close)(cl); Com.Release(ref cl); }
        if (pool != IntPtr.Zero && Com.QI(pool, Com.IID_IClosable, out cl) >= 0) { Com.Fn<F0>(cl, Closable_Close)(cl); Com.Release(ref cl); }
        Com.Release(ref session);
        Com.Release(ref pool);
        Com.Release(ref item);
        Target = IntPtr.Zero;
    }

    public void Dispose()
    {
        Stop();
        Com.Release(ref rtDevice);
        Com.Release(ref statics);
        Com.Release(ref interop);
    }

    /// The top-level window under screen point (x, y), skipping ours and see-through overlays.
    /// IntPtr.Zero over the desktop (then the snapshot is the backdrop).
    public static IntPtr WindowUnder(int x, int y, IntPtr self)
    {
        IntPtr shell = W.GetShellWindow();
        for (IntPtr h = W.GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = W.GetWindow(h, W.GW_HWNDNEXT))
        {
            if (h == self || !W.IsWindowVisible(h) || W.IsIconic(h)) continue;
            int ex = W.GetWindowLong(h, W.GWL_EXSTYLE);
            if ((ex & W.WS_EX_TRANSPARENT) != 0 || (ex & W.WS_EX_TOOLWINDOW) != 0 || (ex & W.WS_EX_NOACTIVATE) != 0) continue;
            int cloaked;
            if (W.DwmGetWindowAttribute(h, 14 /*CLOAKED*/, out cloaked, 4) == 0 && cloaked != 0) continue;
            if ((ex & W.WS_EX_LAYERED) != 0)
            {
                uint key, flags; byte alpha;
                if (W.GetLayeredWindowAttributes(h, out key, out alpha, out flags) && (flags & 2) != 0 && alpha < 20) continue;
            }
            W.RECT r;
            if (W.DwmGetWindowAttribute(h, 9, out r, 16) != 0 && !W.GetWindowRect(h, out r)) continue;
            if (r.W < 80 || r.H < 80) continue;
            if (x < r.L || x >= r.R || y < r.T || y >= r.B) continue;
            if (h == shell) return IntPtr.Zero;
            string cls = W.ClassOf(h);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return IntPtr.Zero;
            return h;
        }
        return IntPtr.Zero;
    }
}

sealed unsafe class DesktopDup : IDisposable
{
    IntPtr output1, dupl;
    public string Error = "";
    public int Frames;
    readonly byte[] meta = new byte[16 * 1024];

    public bool Start(Gpu g)
    {
        Stop();
        try
        {
            if (g.Output == IntPtr.Zero) throw new Exception("no output");
            if (output1 == IntPtr.Zero) Com.Check(Com.QI(g.Output, Com.IID_IDXGIOutput1, out output1), "QI IDXGIOutput1");
            IntPtr d;
            Com.Check(Com.Fn<F2>(output1, 22)(output1, g.Device, (IntPtr)(&d)), "DuplicateOutput");
            dupl = d;
            Error = "";
            return true;
        }
        catch (Exception ex) { Error = ex.Message; return false; }
    }

    /// Copies a new desktop frame's keyboard rect into dst when something changed there.
    /// lost: access lost (mode change, secure desktop...): restart or fall back.
    public bool Poll(Gpu g, Tex dst, W.RECT kb, W.RECT outRect, out bool lost)
    {
        lost = false;
        if (dupl == IntPtr.Zero) return false;
        OUTDUPL_FRAME_INFO fi;
        IntPtr res;
        int hr = Com.Fn<F3>(dupl, 8)(dupl, IntPtr.Zero, (IntPtr)(&fi), (IntPtr)(&res));   // AcquireNextFrame(0 ms)
        if (hr == Dx.DXGI_ERROR_WAIT_TIMEOUT) return false;
        if (hr < 0) { lost = true; Error = "AcquireNextFrame 0x" + hr.ToString("X8"); return false; }
        bool copied = false;
        IntPtr tex = IntPtr.Zero;
        try
        {
            if (fi.LastPresentTime == 0) return false;                     // only the pointer moved
            bool touches = true;
            uint need;
            fixed (byte* m = meta)
            {
                if (Com.Fn<F3>(dupl, 9)(dupl, Com.P(meta.Length), (IntPtr)m, (IntPtr)(&need)) >= 0)   // GetFrameDirtyRects
                {
                    touches = false;
                    var r = (W.RECT*)m;
                    for (int i = 0; i < need / 16; i++)
                        if (r[i].L + outRect.L < kb.R && r[i].R + outRect.L > kb.L && r[i].T + outRect.T < kb.B && r[i].B + outRect.T > kb.T) { touches = true; break; }
                    if (Com.Fn<F3>(dupl, 10)(dupl, Com.P(meta.Length), (IntPtr)m, (IntPtr)(&need)) >= 0 && need > 0) touches = true;   // moves
                }
            }
            if (!touches) return false;
            if (Com.QI(res, Com.IID_ID3D11Texture2D, out tex) < 0) return false;
            int sx = kb.L - outRect.L, sy = kb.T - outRect.T;
            int w = Math.Min(dst.W, outRect.W - sx), h = Math.Min(dst.H, outRect.H - sy);
            int dx = 0, dy = 0;
            if (sx < 0) { dx = -sx; w += sx; sx = 0; }
            if (sy < 0) { dy = -sy; h += sy; sy = 0; }
            g.CopyRegion(dst.T, dx, dy, tex, sx, sy, w, h);
            copied = true;
            Frames++;
        }
        finally
        {
            Com.Release(ref tex);
            Com.Release(ref res);
            Com.Fn<F0>(dupl, 14)(dupl);                                    // ReleaseFrame
        }
        return copied;
    }

    public void Stop() { Com.Release(ref dupl); }
    public void Dispose() { Stop(); Com.Release(ref output1); }
}
