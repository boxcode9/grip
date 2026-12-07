// Grip - the popup: an Apple Liquid Glass status HUD (iOS 26 / macOS Tahoe 26, dark). A glass capsule at
// the top-centre of the screen the pointer is on, a white symbol in a small glass chip, a Segoe UI Variable title
// and a quiet grey subtitle; the state colour is only a small dot. Springs in and out, never takes
// focus, click-through, always on top. Also: TrayArt, the tray icon art.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

/// The glass status capsule shared by the popup (Osd) and the tray hover card (TrayTip).
static partial class HudArt
{
    public sealed class Card
    {
        public string Title = "", Sub = "", Glyph;
        public Color Accent = Color.Empty;      // state colour: a small dot on the chip (Empty = none)
        public Color GlyphColor = Color.White;
        public Bitmap Icon;                     // drawn instead of the glyph (the tray card's octopus); not owned
        public string Button;                   // a pill button at the right end ("Save", "Undo"); null = none
        public bool ButtonBlue;                 // the button in the accent colour (the action), else grey glass
    }

    // the button: a pill, BtnH tall, BtnPadX either side of its word, BtnGap from the text
    public const float BtnH = 28, BtnPadX = 13, BtnGap = 14;
    public static Font ButtonFont(float k) { return Fonts.Art(13f * k, 600, false); }

    static float ButtonW(Card c, float k)
    {
        return string.IsNullOrEmpty(c.Button) ? 0 : (float)Math.Ceiling(Lg.TextWidth(c.Button, ButtonFont(k)) + 2 * BtnPadX * k);
    }

    /// The button's rectangle for a capsule at cap (empty when the card has none). Pure.
    public static RectangleF ButtonRect(Card c, RectangleF cap, float k)
    {
        float bw = ButtonW(c, k);
        if (bw <= 0) return RectangleF.Empty;
        float h = BtnH * k, right = cap.Right - (cap.Height - h) / 2f;
        return new RectangleF(right - bw, cap.Y + (cap.Height - h) / 2f, bw, h);
    }

    // logical px. Concentric corners: the chip's radius = the capsule's radius - Inset.
    public const float HTwo = 58, HOne = 46, Inset = 9, Gap = 11, PadR = 24, MinW = 180;
    // window margins around the capsule: room for the shadow (it falls downwards, so less on top)
    public const float MX = 30, MTop = 12, MBottom = 42;

    // a touch darker than regular glass: it carries text, often over a bright page
    static readonly LiquidOptions Pill = new LiquidOptions { Bezel = 13, Refract = 10, TintScale = 1.12f };

    public static Font TitleFont(float k) { return Fonts.Art(15f * k, 600, false); }
    public static Font SubFont(float k) { return Fonts.Art(12.5f * k, 400, false); }

    /// Capsule size for this content: as wide as the text needs, at least MinW, at most maxW (px).
    public static SizeF Measure(Card c, float k, float maxW)
    {
        bool two = !string.IsNullOrEmpty(c.Sub);
        float h = (float)Math.Round((two ? HTwo : HOne) * k);
        float chip = h - 2 * Inset * k;
        float text = Math.Max(Lg.RunWidth(c.Title, TitleFont(k), k), two ? Lg.RunWidth(c.Sub, SubFont(k), k) : 0);
        float w = Inset * k + chip + Gap * k + text + PadR * k;
        float bw = ButtonW(c, k);
        if (bw > 0) w += BtnGap * k + bw - PadR * k + (h - BtnH * k) / 2f;     // the button sits in the end cap
        w = Math.Max(MinW * k, Math.Min(maxW, w));
        return new SizeF((float)Math.Ceiling(w), h);
    }

    public static Size WindowSize(SizeF cap, float k)
    {
        return new Size((int)Math.Ceiling(cap.Width + 2 * MX * k), (int)Math.Ceiling(cap.Height + (MTop + MBottom) * k));
    }

    /// Where the capsule sits inside its window.
    public static RectangleF CapsuleIn(SizeF cap, float k) { return new RectangleF((float)Math.Round(MX * k), (float)Math.Round(MTop * k), cap.Width, cap.Height); }

    /// The whole card (shadow, glass, content) as a window-sized bitmap. backdrop = the window-sized
    /// blurred screen behind it (null = solid glass); lum = its brightness behind the capsule.
    public static Bitmap Render(Card c, SizeF cap, float k, Bitmap backdrop, float lum)
    {
        var ws = WindowSize(cap, k);
        var bmp = new Bitmap(ws.Width, ws.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            Draw(g, c, CapsuleIn(cap, k), backdrop, lum, k);
        }
        return bmp;
    }

    /// The same over a snapshot: the window-sized backdrop is cut from src for window win (screen px),
    /// used once and released (its glass pieces leave the engine's cache with it). src = null: solid.
    public static Bitmap Render(Card c, SizeF cap, float k, GlassSource src, Rectangle win)
    {
        if (src == null) return Render(c, cap, k, null, 0.35f);
        RectangleF ci = CapsuleIn(cap, k);
        Bitmap back = src.Under(win);
        try { return Render(c, cap, k, back, src.Lum(new RectangleF(win.X + ci.X, win.Y + ci.Y, ci.Width, ci.Height))); }
        finally
        {
            LiquidEngine.Release(back);
            back.Dispose();
        }
    }

    /// Clear glass over a bright, busy screen: grey text needs a darker floor under it. Up to ~0.35
    /// extra dimming at Clear (level 0) over bright screens, fading out by level 30, so the default
    /// level (35) and anything more tinted, and any dark screen, are untouched (pure).
    public static float TextFloor(bool glass, float lum, float level)
    {
        if (!glass) return 0;
        float bright = Smooth(0.42f, 0.82f, lum), clear = 1 - Smooth(0.05f, 0.30f, level);
        return 0.35f * bright * clear;
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Math.Max(0, Math.Min(1, (x - a) / (b - a)));
        return t * t * (3 - 2 * t);
    }

    public static void Draw(Graphics g, Card c, RectangleF cap, Bitmap backdrop, float lum, float k) { Draw(g, c, cap, backdrop, lum, k, true); }

    /// glass = false: only the content (symbol, dot, title, subtitle), for the GPU path, which draws
    /// the capsule, its shadow and the chip as shapes.
    public static void Draw(Graphics g, Card c, RectangleF cap, Bitmap backdrop, float lum, float k, bool glass)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        if (glass)
            using (var path = Glass.Capsule(cap))
            {
                using (var sh = Glass.Shadow(path, 13 * k)) sh.Draw(g, 0, 9 * k, 0.42f);       // deep and soft
                using (var sh = Glass.Shadow(path, 2.5f * k)) sh.Draw(g, 0, 1.2f * k, 0.20f);  // contact
                Glass.Liquid(g, path, backdrop, lum, k, Pill);
            }
        // a soft dimming floor inside the rim, only for clear glass over a bright screen (keeps the
        // grey line readable); feathered so it reads as denser glass, not a box
        float floor = glass ? TextFloor(backdrop != null && !Glass.Solid, lum, Glass.Level) : 0;
        if (floor > 0.01f)
            using (var inner = Glass.Capsule(RectangleF.Inflate(cap, -7 * k, -7 * k)))
            using (var sc = Glass.Shadow(inner, 4.5f * k))
                sc.Draw(g, 0, 0, floor);

        // the symbol, in a small lighter glass chip
        float chip = cap.Height - 2 * Inset * k;
        var cr = new RectangleF(cap.X + Inset * k, cap.Y + Inset * k, chip, chip);
        if (glass) Chip(g, cr, k);
        var mid = new PointF(cr.X + chip / 2, cr.Y + chip / 2);
        if (c.Icon != null)
        {
            float s = (float)Math.Round(chip * 0.62f);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(c.Icon, new RectangleF((float)Math.Round(mid.X - s / 2), (float)Math.Round(mid.Y - s / 2), s, s));
        }
        else Lg.Glyph(g, c.Glyph ?? Theme.IcoInfo, chip * 0.47f, mid, c.GlyphColor);
        if (c.Accent.A > 0)
        {
            // state colour: a small dot on the chip's lower-right rim, with a clear ring so it reads as a badge
            float d = 9 * k, ox = mid.X + chip * 0.36f, oy = mid.Y + chip * 0.36f;
            using (var ring = new SolidBrush(Color.FromArgb(140, 18, 18, 20))) g.FillEllipse(ring, ox - d / 2 - 1.6f * k, oy - d / 2 - 1.6f * k, d + 3.2f * k, d + 3.2f * k);
            using (var b = new SolidBrush(c.Accent)) g.FillEllipse(b, ox - d / 2, oy - d / 2, d, d);
            using (var hl = new Pen(Color.FromArgb(90, 255, 255, 255), 0.8f * k)) g.DrawArc(hl, ox - d / 2 + 0.6f * k, oy - d / 2 + 0.6f * k, d - 1.2f * k, d - 1.2f * k, 190, 80);
        }

        // title + quiet subtitle
        bool two = !string.IsNullOrEmpty(c.Sub);
        var tf = TitleFont(k);
        var sf = SubFont(k);
        float tx = cr.Right + Gap * k, tw = Math.Max(10, cap.Right - PadR * k - tx);
        RectangleF br = ButtonRect(c, cap, k);
        if (br.Width > 0)
        {
            tw = Math.Max(10, br.X - BtnGap * k - tx);
            using (var path = Glass.Capsule(br))
            {
                using (var fill = new SolidBrush(c.ButtonBlue ? Color.FromArgb(255, 10, 132, 255) : Color.FromArgb(38, 255, 255, 255))) g.FillPath(fill, path);
                if (!c.ButtonBlue) using (var rim = new Pen(Color.FromArgb(46, 255, 255, 255), 1f * k)) g.DrawPath(rim, path);
            }
            using (var cf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
                g.DrawString(c.Button, ButtonFont(k), Brushes.White, br, cf);
        }
        float th = tf.GetHeight(), shh = sf.GetHeight(), between = 1.5f * k;
        float y = cap.Y + (cap.Height - (th + (two ? between + shh : 0))) / 2f;
        Lg.DrawRun(g, c.Title ?? "", tf, Color.White, tx, y, tw, k);
        if (two) Lg.DrawRun(g, c.Sub, sf, Color.FromArgb(158, 255, 255, 255), tx, y + th + between, tw, k);   // secondary label: white at ~60 %, so it follows the glass
    }

    /// A small round platter of lighter glass: a white veil, a top sheen and a rim lit from the top-left.
    static void Chip(Graphics g, RectangleF r, float k)
    {
        using (var veil = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillEllipse(veil, r);
        using (var sheen = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), Color.FromArgb(26, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillEllipse(sheen, r.X, r.Y, r.Width, r.Height * 0.6f);
        using (var lb = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), Color.White, Color.White, 45f))
        {
            lb.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.FromArgb(110, 255, 255, 255), Color.FromArgb(18, 255, 255, 255), Color.FromArgb(46, 255, 255, 255) },
                Positions = new[] { 0f, 0.5f, 1f }
            };
            using (var pen = new Pen(lb, 0.9f * k)) g.DrawEllipse(pen, r.X + 0.45f * k, r.Y + 0.45f * k, r.Width - 0.9f * k, r.Height - 0.9f * k);
        }
    }
}

/// A layered window that shows one HudArt card and springs it in and out (the popup, the tray hover card).
abstract partial class HudWindow : LayeredOverlay
{
    readonly Timer anim = new Timer();       // ~60 fps while it moves
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Spring scale = Lg.Springy(1, 0.40f, 0.66f);
    Bitmap card;                             // shadow + glass + content, window-sized (built per Present)
    readonly Scaler scaler = new Scaler();   // the spring frames (GDI+'s scaled DrawImage is too slow)
    PointF anchor;                           // scale origin, window px (the capsule's edge nearest its source)
    float alpha = 1f, alphaWant = 1f, outScale = 0.9f;
    bool closing;
    double lastStep;
    /// GPU only: the capsule grows out of a circle (its symbol), into each new message from the one
    /// before, and back into the circle as it leaves (the popup; the tray card just springs).
    protected bool Morph;
    readonly Spring grow = Lg.Springy(1, 0.38f, 0.70f);    // 0 = the width it started from .. 1 = the message's own
    float widthFrom, widthNow;                             // capsule widths, px

    protected HudWindow()
    {
        anim.Interval = 15;
        anim.Tick += delegate { Step(); };
    }

    /// True while on screen and not on its way out.
    public bool Showing { get { return Visible && !closing; } }

    /// Builds the card for window win (screen px; the capsule sits at HudArt.CapsuleIn) with glass from
    /// what is behind it right now, and springs it in from `from` (a fraction of full size) about anchorIn.
    protected void Present(HudArt.Card c, SizeF cap, float k, Rectangle win, PointF anchorIn, float from)
    {
        bool up = Up;
        lastCard = c; lastCap = cap; lastK = k; lastWin = win; lastAnchor = anchorIn;
        if (!Visible)
        {
            SetGpuWindow(WantGpuWindow());           // hidden: the only time the window can change how it is drawn
            anim.Interval = GpuWindow ? 50 : 15;     // GPU: the compositor's ticks animate; the timer is only a safety net
        }
        // GPU, a popup that drops: its window starts at the monitor's top edge (Droplet); the capsule
        // rests where it always did
        // (no extra rows when it will not drop: animations off, or the drop off after trouble)
        bool drops = GpuWindow && Morph && Theme.AnimationsOnCached && !Droplet.Off && DropFromY != int.MinValue;
        gpuRows = drops && !DropUp ? Droplet.Rows(win.Y, DropFromY, k) : 0;
        Rectangle shown = new Rectangle(win.X, win.Y - gpuRows, win.Width, win.Height + gpuRows);
        // round 8: a card that rises out of a bottom taskbar - its window ends at the taskbar's top (the
        // glass that wells up must not be drawn over the taskbar); the capsule sits above that edge
        gpuEdge = -1;
        if (drops && DropUp)
        {
            var ci = HudArt.CapsuleIn(cap, k);
            int edge = DropFromY - win.Y;
            if (edge >= ci.Bottom + 1)
            {
                shown.Height = edge;
                gpuEdge = edge;
            }
        }
        if (GpuWindow) PresentGpu(c, cap, k, shown);
        else
        {
            // glass: the screen behind it, taken now (layered windows, this one included, never show in it);
            // the card keeps its own pixels, so the snapshot and its engine pieces go at once
            Bitmap next;
            if (Glass.Solid) next = HudArt.Render(c, cap, k, (GlassSource)null, win);
            else
                using (var src = GlassSource.FromScreen(Rectangle.Intersect(Screen.FromRectangle(win).Bounds, win), 18f * k))
                    next = HudArt.Render(c, cap, k, src, win);
            if (card != null) card.Dispose();
            card = next;
            scaler.Load(card);
        }
        anchor = anchorIn;
        outScale = Math.Max(from, 0.9f);

        bool animate = Theme.AnimationsOnCached;
        float dropT0 = 0;
        int how = GpuWindow ? DropHow(up, animate, from, out dropT0) : 0;
        bool fresh = !up || closing && alpha <= 0.02f;
        if (how == 1)
        {
            // it drops from the top edge (a frame program): everything the UI thread animates is at rest
            widthFrom = widthNow = cap.Width;
            grow.Snap(1);
            scale.Snap(1f);
            scale.Target = 1f;
            alpha = alphaWant = 1f;
            closing = false;
            SetBounds(shown.X, shown.Y, shown.Width, shown.Height);
            ShowOverlay();
            upHidden = true;
            KeepOnTop();
            hudShownW = cap.Width;                    // the shapes and the ink PresentGpu made are the whole capsule's
            lastStep = clock.Elapsed.TotalSeconds;
            DropIn(dropT0);
            return;
        }
        if (GpuWindow && Morph && animate && from < 1f)       // from = 1: the card that is up, shown again as it is
        {
            // from the symbol's circle, or from the capsule that is up (as far as the new window has room for)
            widthFrom = fresh || widthNow <= 0 ? cap.Height : Math.Max(cap.Height, Math.Min(widthNow, win.Width - 12 * k));
            grow.Snap(0);
            grow.Target = 1;
        }
        else { widthFrom = cap.Width; grow.Snap(1); }
        widthNow = widthFrom;
        hudShownW = -1;
        if (fresh)
        {
            scale.Snap(animate ? from : 1f);
            alpha = animate ? 0f : 1f;
            inkIn = 1;
        }
        else if (animate && (grow.Value >= 1f || Math.Abs(widthFrom - cap.Width) < 2f))
            scale.Value = Math.Min(scale.Value, 0.965f);     // new content while up, with nowhere to grow: a small bump
        scale.Target = 1f;
        alphaWant = 1f;
        closing = false;
        SetBounds(shown.X, shown.Y, shown.Width, shown.Height);
        ShowOverlay();
        upHidden = true;
        // re-assert the top of the topmost band: full-screen topmost windows created after us
        // (Lossless Scaling's output window, some games) would otherwise cover it
        KeepOnTop();
        lastStep = clock.Elapsed.TotalSeconds;
        hudMoving = animate;
        Frame();
        if (animate) anim.Start();
    }

    /// Springs out, then hides. Instant when Windows' animation effects are off.
    public void Dismiss()
    {
        if (!Visible) return;
        Withdraw();
    }

    void Withdraw()
    {
        if (!Theme.AnimationsOnCached) { HideNow(); return; }
        if (dropPhase == 2) return;                           // on its way out already
        if (dropPhase == 1) { dismissWaits = true; closing = true; return; }      // it lands first, then leaves (OnGpuPlayed)
        if (GpuWindow && DropOut()) return;                   // back up into the top edge (Droplet)
        closing = true;
        alphaWant = 0f;
        scale.Target = outScale;
        if (GpuWindow && Morph && lastCap.Width > lastCap.Height + 1)
        {
            // back towards the circle while it fades (from the width it has now)
            float full = lastCap.Width, h = lastCap.Height;
            grow.Value = Theme.Clamp01((widthNow - h) / (full - h));
            grow.Velocity = 0;
            widthFrom = h;
            grow.Target = 0;
        }
        lastStep = clock.Elapsed.TotalSeconds;
        anim.Start();
    }

    // what Present last showed (a failed GPU link shows it again on the CPU)
    HudArt.Card lastCard;
    SizeF lastCap;
    float lastK;
    Rectangle lastWin;
    PointF lastAnchor;

    /// Shows the card that is up again, as it is (no spring), with whichever engine the window gets now.
    protected void PresentAgain()
    {
        bool up = (Visible || TestHidden) && !closing && alphaWant > 0f && lastCard != null;
        HideNow();
        if (up) Present(lastCard, lastCap, lastK, lastWin, lastAnchor, 1f);
    }

    /// Self-test: a card is up, and it is the CPU's picture.
    internal bool UpForTest { get { return !closing && alphaWant > 0f; } }
    internal bool CpuCardForTest { get { return card != null; } }

    public void HideNow()
    {
        anim.Stop();
        closing = false;
        alpha = alphaWant = 0f;
        if (Visible) Hide();
        GpuHide();                                   // (a frame program that plays ends with it)
        dropPhase = 0;
        play = null;
        dismissWaits = false;
        upHidden = false;
        inkIn = 1;
        DropCard();
        DropHudInk();
    }

    void Step()
    {
        if (dropPhase != 0) { DropWatch(); return; }          // the render thread animates; this is only its watchdog
        double now = clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.05, Math.Max(0, now - lastStep));
        lastStep = now;
        bool moving = Lg.Run(scale, dt);
        if (Lg.Run(grow, dt)) moving = true;
        if (inkIn < 1f) { inkIn = Math.Min(1f, inkIn + dt / Droplet.InkBackSec); moving = true; }
        if (alpha != alphaWant)
        {
            alpha = alphaWant > alpha ? Math.Min(alphaWant, alpha + dt * 1000f / 120f) : Math.Max(alphaWant, alpha - dt * 1000f / 180f);
            moving = true;
        }
        if (closing && alpha <= 0f) { HideNow(); return; }
        hudMoving = moving;
        Frame();
        if (!moving) anim.Stop();
    }

    void Frame()
    {
        if (GpuWindow) { FrameGpu(); return; }
        if (card == null) return;
        var cv = Canvas(card.Width, card.Height);
        using (var g = Graphics.FromImage(cv))
        {
            g.Clear(Color.Transparent);
            if (Math.Abs(scale.Value - 1) < 0.0008f) g.DrawImageUnscaled(card, 0, 0);
        }
        if (Math.Abs(scale.Value - 1) >= 0.0008f) scaler.Draw(cv, scale.Value, anchor);
        float a = closing ? alpha : Theme.EaseOutCubic(alpha);
        PushAlpha = (byte)Math.Max(0, Math.Min(255, (int)(255 * a)));
        PushCanvas();
    }

    void DropCard()
    {
        if (card != null) { card.Dispose(); card = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { anim.Stop(); anim.Dispose(); DropCard(); DropHudInk(); }
        base.Dispose(disposing);
    }
}

/// The popup: a status HUD at the top-centre of the screen the pointer is on (iOS 26's system status
/// capsule: clear of the taskbar and of where you are working, glanceable from the couch).
sealed class Osd : HudWindow
{
    // the capsule's top sits this far below the top of the working area (logical px)
    public const float TopGap = 14;

    readonly Timer timer = new Timer();      // how long the card stays up

    public Osd()
    {
        Morph = true;
        timer.Tick += delegate { timer.Stop(); Dismiss(); };
    }

    public void Flash(string title, string sub, Color tint, int ms) { Flash(title, sub, tint, ms, null); }

    /// icon = a Theme.Ico* glyph, or null to pick one from the title.
    public void Flash(string title, string sub, Color tint, int ms, string glyph)
    {
        var c = Content(title, sub, tint, glyph);
        // the screen the pointer is on: its Windows scaling x overlay size (fits that screen)
        var cur = Cursor.Position;
        var scr = Screen.FromPoint(cur);
        var wa = scr.WorkingArea;
        DropFromY = scr.Bounds.Top;              // GPU: it drops from the very top of this monitor (Droplet)
        float k = UiScale.For(cur, 420, 70, 0.9f, 1f);
        SizeF cap = HudArt.Measure(c, k, Math.Min(wa.Width - 48 * k, 560 * k));
        Rectangle win = Place(wa, cap, k);
        RectangleF capIn = HudArt.CapsuleIn(cap, k);
        Present(c, cap, k, win, new PointF(capIn.X + capIn.Width / 2, capIn.Y), 0.84f);
        timer.Stop();
        timer.Interval = Math.Max(400, ms) + ReadableDelayMs();
        timer.Start();
    }

    /// Pure (self-tested): the window for a capsule of size cap, centred at the top of working area wa.
    public static Rectangle Place(Rectangle wa, SizeF cap, float k)
    {
        Size ws = HudArt.WindowSize(cap, k);
        return new Rectangle(wa.Left + (wa.Width - ws.Width) / 2, wa.Top + (int)Math.Round((TopGap - HudArt.MTop) * k), ws.Width, ws.Height);
    }

    /// The card for a message: symbol from the title unless given, state colour only as a small dot
    /// (none for off / neutral states), Apple's warning orange symbol when something went wrong.
    public static HudArt.Card Content(string title, string sub, Color tint, string glyph)
    {
        var c = new HudArt.Card { Title = title ?? "", Sub = sub ?? "", Glyph = glyph ?? IconFor(title) };
        if (c.Glyph == Theme.IcoWarning) c.GlyphColor = Theme.Mac.Orange;
        else if (tint.A > 0 && tint.ToArgb() != TrayArt.Paused.ToArgb()) c.Accent = tint;
        return c;
    }

    /// A glyph that fits the message, so every existing popup gets an icon without call-site changes.
    public static string IconFor(string title)
    {
        string t = (title ?? "").ToLowerInvariant();
        if (t.Contains("couldn") || t.Contains("isn't") || t.Contains("not found") || t.Contains("problem") || t.Contains("can't") ||
            t.Contains("stopped") || t.Contains("taken") || t.Contains("bad ") || t.Contains("no microphones") || t.Contains("unavailable") ||
            t.Contains("not running") || t.Contains("failed") || t.Contains("no mics") || t.Contains("not restored")) return Theme.IcoWarning;
        if (t.Contains("mic")) return t.Contains("muted") ? Theme.IcoMicOff : Theme.IcoMic;
        if (t.Contains("couch")) return Theme.IcoTv;
        if (t.Contains("sleep") || t.Contains("awake off")) return Theme.IcoMoon;
        if (t.Contains("awake")) return Theme.IcoSun;
        if (t.Contains("lossless")) return Theme.IcoScale;
        if (t.Contains("keyboard")) return Theme.IcoKeyboard;
        if (t.Contains("display")) return Theme.IcoDesktop;
        if (t.Contains("pad") || t.Contains("pointer")) return Theme.IcoGamepad;
        if (t.Contains("hex")) return Theme.IcoMic;
        if (t.Contains("always") || t.Contains("saved") || t.Contains("running")) return Theme.IcoCheck;
        if (t.Contains("mode") || t.Contains("dictation") || t.Contains("scaling")) return Theme.IcoMouse;
        return Theme.IcoInfo;
    }

    /// Thread-safe: callable from any thread.
    public void Say(string title, string sub, Color tint, int ms) { Say(title, sub, tint, ms, null); }

    /// Thread-safe; icon = a Theme.Ico* glyph (null = picked from the title).
    public void Say(string title, string sub, Color tint, int ms, string glyph)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke((MethodInvoker)delegate { Flash(title, sub, tint, ms, glyph); }); }
        catch (InvalidOperationException) { }   // exiting: the popup handle went away between the check and the post
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Stop(); timer.Dispose(); }
        base.Dispose(disposing);
    }
}

/// Tray / window icon: the octopus art (Grip's logo before round 5), ported 1:1 from brand\make-logo.ps1 (Draw-Octo, Draw-Octo16),
/// plus the tray's Apple menu-bar "template" version of it.
/// Keep the two in step: brand\out\octo-<mode>-<size>.png are the reference renders of the classic art.
static class TrayArt
{
    public static readonly Color Dictation = Color.FromArgb(139, 92, 246);   // violet #8B5CF6
    public static readonly Color Scaling = Color.FromArgb(245, 158, 11);     // amber  #F59E0B
    public static readonly Color Other = Color.FromArgb(20, 184, 166);       // teal   #14B8A6 (any extra mode)
    public static readonly Color Paused = Color.FromArgb(113, 113, 122);     // grey   #71717A
    public static readonly Color Pad = Color.FromArgb(20, 184, 166);         // teal: gamepad
    public static readonly Color Error = Color.FromArgb(255, 69, 58);        // red #FF453A: errors repeating (Fault)
    static readonly Color Pupil = Color.FromArgb(30, 27, 46);                // #1E1B2E
    static readonly Color DotRing = Color.FromArgb(24, 24, 27);              // dark ring around the pad dot

    /// The tray icon's look. true = Apple menu-bar style: a monochrome octopus "template" (white; black
    /// on a light taskbar) with a small mode-colour dot. false = the classic coloured octopus.
    public const bool TemplateIcon = true;

    // Draw-Octo geometry, in a 100 x 100 box. Each arm: start inside the head, splay out, tip curls up.
    static readonly float[][] Arms =
    {
        new float[] { 31, 58, 22, 73, 10, 79, 7, 67 },    // outer left
        new float[] { 42, 64, 40, 79, 34, 90, 25, 89 },   // inner left
        new float[] { 58, 64, 60, 79, 66, 90, 75, 89 },   // inner right
        new float[] { 69, 58, 78, 73, 90, 79, 93, 67 }    // outer right
    };
    static readonly int[] EyeX = { 39, 61 };

    public static Color For(string mode)
    {
        if (mode == null) return Paused;
        string m = mode.ToLowerInvariant();
        if (m == "dictation") return Dictation;
        if (m == "scaling") return Scaling;
        return Other;
    }

    /// Old letter-icon API, kept for existing callers: now the octo, letter ignored. Caller owns the icon.
    public static Icon Make(string letter, Color bg) { return Logo(bg, bg == Paused, Color.Empty); }

    /// Same, plus the gamepad dot unless dot is Color.Empty.
    public static Icon Make(string letter, Color bg, Color dot) { return Logo(bg, bg == Paused, dot); }

    /// Grip at the small-icon size (16 px at 100 %, 20 at 125 %, ...). sleep = closed eyes (paused).
    /// dot != Color.Empty adds the gamepad dot, bottom-right, below the eyes. Caller owns the icon.
    public static Icon Logo(Color tint, bool sleep, Color dot)
    {
        int s = Math.Max(16, SystemInformation.SmallIconSize.Width);
        using (var bmp = TrayBitmap(s, tint, sleep, dot))
        {
            IntPtr h = bmp.GetHicon();
            var icon = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            return icon;
        }
    }

    /// What the tray shows (TrayFade): the Grip logo (round 5: the octopus retired) with tint = the mode
    /// dot (Paused when paused), sleep = the logo at half strength, dot = the gamepad dot (Color.Empty =
    /// none). Caller owns it.
    public static Bitmap TrayBitmap(int size, Color tint, bool sleep, Color dot)
    {
        return GripLogo.Tray(size, tint, sleep, dot);
    }

    /// Windows' taskbar is light ("Choose your default Windows mode" = Light): template icons go black
    /// there, as macOS draws menu-bar templates on a light menu bar.
    public static bool LightTaskbar()
    {
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = key == null ? null : key.GetValue("SystemUsesLightTheme");
                return v is int && (int)v == 1;
            }
        }
        catch (Exception) { return false; }
    }

    /// The template octopus: one ink (white, or black on a light taskbar), the eyes cut out (closed slits
    /// when paused, and the whole icon dimmed), a round mode dot bottom-right and the gamepad badge
    /// top-right, each a quarter of the icon (4 px at 16). The template art is drawn so its arms leave
    /// the bottom-right corner free (the right arms are tucked: the outer one curls up, the inner one
    /// curls in), so the mode dot never cuts an arm. Each dot keeps a thin clear ring (1 px at 16 / 20,
    /// 1.5 above), which only ever bites the head's shoulder for the gamepad badge. Caller owns it.
    public static Bitmap Template(int size, Color mode, bool sleep, Color pad, bool light)
    {
        int s = size;
        bool grid = s == 16 || s == 20;
        float d = DotSize(s), gap = grid ? 1f : 1.5f;
        bool hasMode = mode.A > 0, hasPad = pad.A > 0;
        PointF mc = ModeDotCentre(s), pc = new PointF(s - d / 2f, d / 2f);
        float[] body = grid ? PixelBody(s) : Cover(s, delegate(Graphics g) { TemplateBody(g, s); });
        float[] eyes = grid ? PixelEyes(s, sleep) : Cover(s, delegate(Graphics g) { TemplateEyes(g, s, sleep); });
        float[] md = hasMode ? Disc(s, mc, d) : null;
        float[] pd = hasPad ? Disc(s, pc, d) : null;
        float[] gm = hasMode ? Disc(s, mc, d + 2 * gap) : null;
        float[] gp = hasPad ? Disc(s, pc, d + 2 * gap) : null;

        float inkA = (light ? 0.88f : 1f) * (sleep ? 0.5f : 1f);
        int ink = light ? 0 : 255;
        var px = new int[s * s];
        for (int i = 0; i < px.Length; i++)
        {
            float cut = Math.Max(gm == null ? 0 : gm[i], gp == null ? 0 : gp[i]);
            float a = body[i] * (1 - eyes[i]) * (1 - cut) * inkA;
            float r = ink * a, gg = ink * a, b = ink * a;                  // premultiplied
            if (md != null && md[i] > 0) Over(ref r, ref gg, ref b, ref a, mode, md[i]);
            if (pd != null && pd[i] > 0) Over(ref r, ref gg, ref b, ref a, pad, pd[i]);
            if (a <= 0.002f) continue;
            int A8 = Math.Min(255, (int)(a * 255 + 0.5f));
            px[i] = (A8 << 24) | (Ch(r / a) << 16) | (Ch(gg / a) << 8) | Ch(b / a);
        }
        var bmp = new Bitmap(s, s, PixelFormat.Format32bppArgb);
        Glass.Store(bmp, px, PixelFormat.Format32bppArgb);
        return bmp;
    }

    /// Diameter of the mode dot and the gamepad badge (whole pixels): 4 at 16 px, 5 at 20, 6 at 24, 8 at 32.
    public static int DotSize(int s) { return Math.Max(4, (int)Math.Round(s / 4f)); }

    /// Centre of the mode dot (pixel units; the dot's box is flush with the bottom-right corner).
    public static PointF ModeDotCentre(int s) { float d = DotSize(s); return new PointF(s - d / 2f, s - d / 2f); }

    /// The bare template octopus coverage (no eyes cut, no dots), 0..1 per pixel (tests).
    public static float[] TemplateInk(int s) { return s == 16 || s == 20 ? PixelBody(s) : Cover(s, delegate(Graphics g) { TemplateBody(g, s); }); }

    /// Coverage 0..1 of a disc (8 x 8 supersampled: exact, symmetric, no GDI+ half-pixel bias).
    public static float[] Disc(int s, PointF c, float diameter)
    {
        var a = new float[s * s];
        float r2 = diameter * diameter / 4f;
        int x0 = Math.Max(0, (int)Math.Floor(c.X - diameter / 2 - 1)), x1 = Math.Min(s - 1, (int)Math.Ceiling(c.X + diameter / 2 + 1));
        int y0 = Math.Max(0, (int)Math.Floor(c.Y - diameter / 2 - 1)), y1 = Math.Min(s - 1, (int)Math.Ceiling(c.Y + diameter / 2 + 1));
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int n = 0;
                for (int j = 0; j < 8; j++)
                    for (int i = 0; i < 8; i++)
                    {
                        float dx = x + (i + 0.5f) / 8f - c.X, dy = y + (j + 0.5f) / 8f - c.Y;
                        if (dx * dx + dy * dy <= r2) n++;
                    }
                a[y * s + x] = n / 64f;
            }
        return a;
    }

    static int Ch(float v) { int x = (int)(v + 0.5f); return x < 0 ? 0 : x > 255 ? 255 : x; }

    /// colour c at coverage cov over a premultiplied (0..255 colour, 0..1 alpha) pixel
    static void Over(ref float r, ref float g, ref float b, ref float a, Color c, float cov)
    {
        r = c.R * cov + r * (1 - cov);
        g = c.G * cov + g * (1 - cov);
        b = c.B * cov + b * (1 - cov);
        a = cov + a * (1 - cov);
    }

    /// Coverage 0..1 of whatever draw paints in white, per pixel.
    static float[] Cover(int s, Action<Graphics> draw)
    {
        using (var bmp = new Bitmap(s, s, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                draw(g);
            }
            int[] px = Glass.Pixels(bmp, PixelFormat.Format32bppPArgb);
            var a = new float[px.Length];
            for (int i = 0; i < px.Length; i++) a[i] = ((px[i] >> 24) & 255) / 255f;
            return a;
        }
    }

    // The template's own arms (100 x 100 box, lifted by TemplateLift): the left pair as Draw-Octo, the
    // right pair tucked so the mode dot's corner stays free (outer: out and up; inner: down, curling in).
    static readonly float[][] TemplateArms =
    {
        new float[] { 31, 58, 22, 73, 10, 79, 7, 67 },    // outer left
        new float[] { 42, 64, 40, 79, 34, 90, 25, 89 },   // inner left
        new float[] { 58, 64, 60, 78, 63, 88, 55, 91 },   // inner right, curls in
        new float[] { 69, 57, 78, 66, 90, 68, 93, 56 }    // outer right, raised
    };
    const float TemplateLift = -5;

    // the template silhouette from 21 px up (anti-aliased vector art; 16 / 20 px use the pixel art)
    static void TemplateBody(Graphics g, int s)
    {
        GraphicsState state = g.Save();
        float k = (float)(s / 100.0);
        g.ScaleTransform(k, k);
        g.TranslateTransform(0, TemplateLift);
        using (var pen = new Pen(Color.White, s <= 24 ? 13 : 12))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            foreach (float[] a in TemplateArms) g.DrawBezier(pen, a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7]);
        }
        g.FillEllipse(Brushes.White, 19, 8, 62, 60);
        g.Restore(state);
    }

    // eyes as holes from 21 px up: tall ovals (round holes read as a skull's sockets), closed = soft lids
    static void TemplateEyes(Graphics g, int s, bool sleep)
    {
        GraphicsState state = g.Save();
        float k = (float)(s / 100.0);
        g.ScaleTransform(k, k);
        g.TranslateTransform(0, TemplateLift);
        if (sleep)
        {
            using (var lid = new Pen(Color.White, s <= 24 ? 7f : 5.5f))
            {
                lid.StartCap = LineCap.Round;
                lid.EndCap = LineCap.Round;
                foreach (int ex in EyeX) g.DrawArc(lid, ex - 6, 39, 12, 9, 15, 150);
            }
        }
        else
        {
            float rx = s <= 24 ? 4.6f : 4.2f, ry = s <= 24 ? 7.5f : 7f;
            foreach (int ex in EyeX) g.FillEllipse(Brushes.White, ex - rx, 44 - ry, 2 * rx, 2 * ry);
        }
        g.Restore(state);
    }

    // Hand-set art for the tray's own sizes (100 % = 16 px, 125 % = 20 px), after the brand's round
    // head and curling arms (a tall head over thin strands read as a ghost or a jellyfish). Lifted a
    // pixel, right arms tucked, so the mode dot sits clear in the corner. '#' = ink, '1'..'8' = n/9
    // (hand-set anti-aliasing), '.' = none. The eyes are cut separately (EyePixels).
    static readonly string[] Octo16 =
    {
        ".....135531.....",
        "...16######61...",
        "...7########7...",
        "..4##########4..",
        "..8##########8..",
        "..############..",
        "..8##########8..",
        "..5##########5..",
        "...##########3.5",
        "376##########8##",
        "5###37#88##2###5",
        ".884.##2.##2....",
        "...18##..##.....",
        "...6##2.5#8.....",
        "...12...63......",
        "................",
    };
    static readonly string[] Octo20 =
    {
        "........1331........",
        "......4######4......",
        ".....5########5.....",
        "....2##########2....",
        "....7##########7....",
        "...1############1...",
        "...2############2...",
        "...1############1...",
        "....8##########8....",
        "....4##########4.3#7",
        "....3##########85###",
        "373.###############4",
        "6#####5###7##.5###6.",
        "3####52##53##3......",
        ".5773.6##22##3......",
        "....36##7.2##3......",
        "....####2.###2......",
        "....###3..##6.......",
        "..........22........",
        "....................",
    };

    static float[] PixelBody(int s)
    {
        string[] rows = s == 16 ? Octo16 : Octo20;
        var a = new float[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                char c = rows[y][x];
                a[y * s + x] = c == '#' ? 1f : c >= '1' && c <= '8' ? (c - '0') / 9f : 0f;
            }
        return a;
    }

    /// Eye holes on the pixel grid (16 / 20 px): open = 1 x 2 (round 2 x 2 holes read as a skull's
    /// sockets), closed (paused) = a 2 x 1 lid on the lower row.
    public static Point[] EyePixels(int s, bool sleep)
    {
        if (s == 16)
            return sleep ? new[] { new Point(5, 6), new Point(6, 6), new Point(9, 6), new Point(10, 6) }
                         : new[] { new Point(6, 5), new Point(6, 6), new Point(9, 5), new Point(9, 6) };
        return sleep ? new[] { new Point(6, 8), new Point(7, 8), new Point(12, 8), new Point(13, 8) }
                     : new[] { new Point(7, 7), new Point(7, 8), new Point(12, 7), new Point(12, 8) };
    }

    static float[] PixelEyes(int s, bool sleep)
    {
        var a = new float[s * s];
        foreach (var p in EyePixels(s, sleep)) a[p.Y * s + p.X] = 1;
        return a;
    }

    /// The same art as a 32bpp ARGB bitmap (for --render and tests). Caller owns the bitmap.
    public static Bitmap OctoBitmap(int size, Color tint, bool sleep, Color dot)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                if (size == 16) DrawOcto16(g, 0, 0, tint, sleep);
                else DrawOcto(g, 0, 0, size, tint, sleep);
                if (dot != Color.Empty) DrawDot(g, size, dot);
            }
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    // Port of Draw-Octo. Literals keep the script's int/double split so GDI+ gets identical floats.
    static void DrawOcto(Graphics g, float x, float y, float size, Color c, bool sleep)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        GraphicsState state = g.Save();
        g.TranslateTransform(x, y);
        float k = (float)(size / 100.0);
        g.ScaleTransform(k, k);
        g.TranslateTransform(0, -2);                        // centre the art vertically (head top 8, arm tips ~96)

        using (var brush = new SolidBrush(c))
        using (var pen = new Pen(c, size <= 24 ? 14 : 12))  // a little thicker when tiny, so arms survive
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            foreach (float[] a in Arms) g.DrawBezier(pen, a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7]);

            g.FillEllipse(brush, 19, 8, 62, 60);            // head (mantle)

            // eyes: 20 px gets pixel squares below, after the transform is undone
            if (size != 20)
            {
                if (sleep)
                {
                    using (var lid = new Pen(Color.White, size <= 24 ? 7f : size <= 32 ? 5f : 3.5f))
                    {
                        lid.StartCap = LineCap.Round;
                        lid.EndCap = LineCap.Round;
                        foreach (int ex in EyeX) g.DrawArc(lid, ex - 6, 39, 12, 9, 15, 150);   // closed eye, a soft "u"
                    }
                }
                else
                {
                    double eyeR = size <= 24 ? 8.5 : 7;
                    foreach (int ex in EyeX)
                        g.FillEllipse(Brushes.White, (float)(ex - eyeR), (float)(44 - eyeR), (float)(2 * eyeR), (float)(2 * eyeR));
                    if (size >= 32)
                    {
                        using (var pb = new SolidBrush(Pupil))
                        {
                            foreach (int ex in EyeX) g.FillEllipse(pb, (float)(ex - 3.2), (float)(46 - 3.2), (float)6.4, (float)6.4);
                        }
                    }
                }
            }
            g.Restore(state);
            if (size == 20)
            {
                // 125 %: the anti-aliased eyes smear unevenly at this scale, so snap them to the pixel grid
                g.SmoothingMode = SmoothingMode.None;
                g.PixelOffsetMode = PixelOffsetMode.None;
                int ey = sleep ? 8 : 7, eh = sleep ? 1 : 2;
                int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
                g.FillRectangle(Brushes.White, ix + 7, iy + ey, 2, eh);
                g.FillRectangle(Brushes.White, ix + 11, iy + ey, 2, eh);
            }
        }
    }

    // Port of Draw-Octo16: 16 px (100 % tray) pixel-grid geometry, units are real pixels.
    // Eyes are exact 2x2 squares at (5,6) and (9,6); closed eyes are the bottom row only (y 7).
    static void DrawOcto16(Graphics g, float x, float y, Color c, bool sleep)
    {
        GraphicsState state = g.Save();
        g.TranslateTransform(x, y);
        using (var brush = new SolidBrush(c))
        using (var pen = new Pen(c, 2.0f))
        {
            pen.StartCap = LineCap.Round;
            pen.EndCap = LineCap.Round;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawBezier(pen, (float)4.5, (float)9.0, (float)3.5, (float)11.5, (float)1.8, (float)12.6, (float)1.2, (float)11.0);     // outer left
            g.DrawBezier(pen, (float)6.6, (float)10.0, (float)6.6, (float)12.2, (float)5.8, (float)13.8, (float)4.2, (float)14.2);   // inner left
            g.DrawBezier(pen, (float)9.4, (float)10.0, (float)9.4, (float)12.2, (float)10.2, (float)13.8, (float)11.8, (float)14.2); // inner right
            g.DrawBezier(pen, (float)11.5, (float)9.0, (float)12.5, (float)11.5, (float)14.2, (float)12.6, (float)14.8, (float)11.0); // outer right
            g.FillEllipse(brush, (float)2.0, (float)1.2, (float)12.0, (float)10.4);                                                  // head
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            if (sleep)
            {
                g.FillRectangle(Brushes.White, 5, 7, 2, 1);
                g.FillRectangle(Brushes.White, 9, 7, 2, 1);
            }
            else
            {
                g.FillRectangle(Brushes.White, 5, 6, 2, 2);
                g.FillRectangle(Brushes.White, 9, 6, 2, 2);
            }
        }
        g.Restore(state);
    }

    // Gamepad dot: same size and look as the old letter icon's dot, bottom-right corner.
    // At every size it starts below the eye row, so it only covers the right arms, never the eyes.
    static void DrawDot(Graphics g, int s, Color dot)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Default;
        float d = s * 0.46f;
        using (var ring = new SolidBrush(DotRing)) g.FillEllipse(ring, s - d - 0.5f, s - d - 0.5f, d + 0.5f, d + 0.5f);
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, s - d + s * 0.06f, s - d + s * 0.06f, d - s * 0.12f, d - s * 0.12f);
    }
}
