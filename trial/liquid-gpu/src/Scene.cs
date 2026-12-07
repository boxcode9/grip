// LiquidTrial - the petal keyboard's state and motion (UI thread), packed into the glass shader's
// constants each frame. Geometry is Octo's PetalArt (logical px x k). Springs are time-based
// (stiffness (2pi/response)^2, damping 4pi*zeta/response, sub-stepped at 480 Hz, so they feel the
// same at 60 or 179 Hz) and snap when Windows' animation effects are off.
using System;
using System.Reflection;
using System.Text;

static class Anim { public static bool On = true; }

sealed class Spring
{
    public float X, V, T;
    float k, c;
    readonly float eps;
    public Spring(float x, float response, float damping, float eps) { X = T = x; this.eps = eps; Set(response, damping); }
    public void Set(float response, float damping) { k = (float)Math.Pow(2 * Math.PI / response, 2); c = (float)(4 * Math.PI * damping / response); }
    public void Snap(float v) { X = T = v; V = 0; }
    public bool Step(float dt)
    {
        if (!Anim.On) { bool m = X != T || V != 0; X = T; V = 0; return m; }
        if (X == T && V == 0) return false;
        int n = Math.Max(1, (int)Math.Ceiling(dt * 480));
        float h = dt / n;
        for (int i = 0; i < n; i++) { V += (k * (T - X) - c * V) * h; X += V * h; }
        if (Math.Abs(T - X) < eps && Math.Abs(V) < eps * 10) { X = T; V = 0; }
        return true;
    }
}

/// The shader's constant slots (float4 each). The HLSL gets these as #defines (Scene.Header).
static class Slot
{
    public const int Canvas = 0, Misc = 1, Level = 2, Light = 3, Center = 4, DiscWarp = 5, Field = 6, FieldFx = 7, PanelL = 8, PanelR = 9,
        PanelFx = 10, Bezel = 11, Bezel2 = 12, PetalGeom = 13, PetalCorner = 14, PetalMisc = 15, FillA = 16, FillXf = 18, LensXf = 26,
        LetterXf = 34, Hub = 42, Bead = 43, BeadTail = 44, Bloom = 45, LensFx = 46, LensOpt = 47, Press = 48, Atlas = 49, FieldText = 50,
        Caret = 51, CapDot = 52, CapColor = 53, GroupB = 54, GroupR = 59, Glyph = 64, GlyphPos = 96, Inst = 128;
}

sealed class Scene
{
    public const int MaxInst = 112, NC = Slot.Inst + 2 * MaxInst;
    // instance ranges per group: 0 field text, 1 caption, 2 panel rows, 3 hub glyphs, 4 flyers
    static readonly int[] GStart = { 0, 48, 96, 104, 108 }, GMax = { 48, 48, 8, 4, 4 };

    // ---------------------------------------------------------------- Octo's geometry (logical px)
    public const int LW = 784, LH = 576;
    public const float CX = 392, CY = 252, R = 214, Ri = 74, Ro = 196, Off = 4, Rr = 12, HubR = 60, HubOnR = 66, LetterD = 29, Gap = 20;
    public const float PanelW = 140, Pad = 16, RowH = 40, RowGap = 8, FieldH = 60, PanelRadius = 28, Mid = (Ri + Ro) / 2;
    public static readonly string[] PetalsLower = { "abcd", "efgh", "ijkl", "mnop", "qrst", "uvwx", "yz.,", "?!'-" };
    public static readonly string[] PetalsNum = { "1234", "5678", "90@#", "$%&*", "()_+", "=;:/", "\"<>[", "]~^\\" };

    public static string Header()
    {
        var sb = new StringBuilder();
        sb.Append("#define NC ").Append(NC).Append('\n');
        foreach (var f in typeof(Slot).GetFields(BindingFlags.Public | BindingFlags.Static))
            sb.Append("#define S_").Append(f.Name).Append(' ').Append((int)f.GetValue(null)).Append('\n');
        sb.Append("#define THICK 0.6\n");
        sb.Append("#define DBG ").Append(Environment.GetEnvironmentVariable("LT_DEBUG") ?? "0").Append('\n');
        sb.Append("#define BEND_MAX ").Append(BendMax().ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("#define SIN_PH ").Append(Math.Sin(Math.PI / 8).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("#define COS_PH ").Append(Math.Cos(Math.PI / 8).ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }

    /// Max of the Snell bend over the bezel (Octo's LiquidEngine.MakeBend, unnormalised).
    static double BendMax()
    {
        double max = 0;
        for (int i = 0; i <= 2048; i++)
        {
            double x = i / 2048.0, t = 1 - x, t4 = t * t * t * t, b = Math.Max(1 - t4, 1e-5);
            double h = Math.Pow(b, 0.25), dh = t * t * t * Math.Pow(b, -0.75), slope = 0.6 * dh;
            double th1 = Math.Atan(slope), th2 = Math.Asin(Math.Sin(th1) / 1.5);
            max = Math.Max(max, Math.Tan(th1 - th2) * (0.35 + 0.6 * h));
        }
        return max;
    }

    // ---------------------------------------------------------------- state
    public float K = 1;
    Atlas atlas;
    /// The glyph atlas for the current scale. Setting it (scale / DPI / display change) drops every
    /// cached glyph rect: rows, hub icons, caption and flyers point into the old atlas otherwise.
    public Atlas Atlas
    {
        get { return atlas; }
        set
        {
            atlas = value;
            rowClose = rowDelete = row123 = rowAbc = rowEnter = rowSpace = rowLive = rowStill = null;
            icShift = icLock = icDismiss = icSpace = icDelete = null;
            capMode = null; capLevel = -1; capK = -1;
            foreach (var f in fly) { f.On = false; f.G = null; }
        }
    }
    public int Petal = -1;                     // selected petal (0 = up, clockwise), -1 = stick centred (hub)
    public bool Caps, Numbers;
    public bool Aiming;                        // stick / pointer pointing out of the hub
    public float AimAngle = -(float)Math.PI / 2;   // screen angle (y down) of the stick / pointer
    public float LevelTarget = 0.35f;
    public string Mode = "live";               // caption
    public bool LiveDot = true;
    public bool Closed;
    public double Now;

    readonly Spring disc = new Spring(0, 0.55f, 0.60f, 1e-4f), wob = new Spring(0, 0.30f, 0.26f, 1e-4f), mat = new Spring(0, 0.42f, 1f, 1e-4f);
    readonly Spring[] bud = new Spring[8], pop = new Spring[8];
    readonly Spring fieldBud = new Spring(0, 0.50f, 0.68f, 1e-4f), panelBud = new Spring(0, 0.52f, 0.68f, 1e-4f);
    readonly Spring hub = new Spring(0, 0.32f, 0.78f, 1e-4f);
    readonly Spring beadA = new Spring(-(float)Math.PI / 2, 0.24f, 0.80f, 1e-4f), beadR = new Spring(0, 0.30f, 0.74f, 1e-3f), beadAmt = new Spring(0, 0.25f, 0.9f, 1e-4f);
    readonly Spring lightA = new Spring(-2.21f, 0.65f, 1f, 1e-4f), lightI = new Spring(1, 0.4f, 1f, 1e-4f);
    readonly Spring restA = new Spring(-2.21f, 1.05f, 1f, 1e-4f);
    readonly Spring squish = new Spring(0, 0.30f, 0.40f, 1e-4f);
    readonly Spring level = new Spring(0.35f, 0.22f, 1f, 1e-4f);
    readonly Spring caretX = new Spring(0, 0.16f, 1f, 1e-2f);
    double openAt = -1, closeAt = -1, lastInput, caretAt, pressAt = -10, bloomAt = -10;
    int pressGlyph = -1;
    float bloomX, bloomY;
    readonly char[] text = new char[256];
    int textLen;
    float lastCaretA = 1;

    // letters flying to the field
    sealed class Flyer { public bool On; public double At; public char Ch; public float X0, Y0, S0; public int Index; public Glyph G; }
    readonly Flyer[] fly = { new Flyer(), new Flyer(), new Flyer(), new Flyer() };
    const double FlyTime = 0.42;

    public Scene()
    {
        for (int i = 0; i < 8; i++) { bud[i] = new Spring(0, 0.46f, 0.64f, 1e-4f); pop[i] = new Spring(0, 0.30f, 0.62f, 1e-4f); }
    }

    public string Text { get { return new string(text, 0, textLen); } }
    public float LevelNow { get { return level.X; } }

    // ---------------------------------------------------------------- input
    public void OpenNow(double now)
    {
        openAt = now; closeAt = -1; Closed = false; lastInput = now; caretAt = now;
        disc.Snap(0.06f); mat.Snap(0); wob.Snap(0);
        for (int i = 0; i < 8; i++) { bud[i].Snap(0); pop[i].Snap(0); }
        fieldBud.Snap(0); panelBud.Snap(0); hub.Snap(0); beadR.Snap(0); beadAmt.Snap(0);
        wob.V = Anim.On ? 1.1f : 0;
        if (!Anim.On) { Step(now, 0); }
    }

    public void CloseNow(double now) { if (closeAt < 0) { closeAt = now; wob.V -= 0.6f; } }
    public bool Closing { get { return closeAt >= 0; } }
    public bool Open { get { return openAt >= 0 && closeAt < 0; } }

    public void Touch(double now) { lastInput = now; }

    /// Stick / pointer: aiming out of the hub at angle (screen, y down), or centred.
    public void Aim(bool aiming, float angle, double now)
    {
        if (aiming != Aiming || (aiming && Math.Abs(Wrap(angle - AimAngle)) > 1e-4f)) lastInput = now;
        Aiming = aiming;
        if (aiming) AimAngle = angle;
        int p = -1;
        if (aiming)
        {
            double deg = angle * 180 / Math.PI + 90;              // 0 = up, clockwise
            if (deg < 0) deg += 360;
            p = (int)Math.Floor((deg + 22.5) / 45) % 8;
        }
        Petal = p;
    }

    /// A / B / X / Y (0 = Y, 1 = B, 2 = A, 3 = X), as Octo: on a petal types its letter, on the hub
    /// A = space, X = delete, Y = caps, B = close.
    public void Face(int face, double now)
    {
        lastInput = now;
        if (Petal >= 0) { TypeFrom(Petal, face, now); return; }
        if (face == 2) Space(now);
        else if (face == 3) Delete(now);
        else if (face == 0) Caps = !Caps;
        else CloseNow(now);
    }

    public char CharOf(int petal, int face)
    {
        char c = (Numbers ? PetalsNum : PetalsLower)[petal][face];
        return Caps && !Numbers ? char.ToUpperInvariant(c) : c;
    }

    void TypeFrom(int petal, int face, double now)
    {
        char ch = CharOf(petal, face);
        int g = petal * 4 + face;
        float gx, gy;
        GlyphCentre(g, out gx, out gy);
        Append(ch, gx, gy, 1.08f, now);
        // press: squish + bloom at the letter + the letter pulses
        squish.V -= 5.2f;
        pressGlyph = g; pressAt = now;
        bloomX = gx; bloomY = gy; bloomAt = now;
    }

    void Append(char ch, float fromX, float fromY, float fromScale, double now)
    {
        if (textLen >= text.Length) Array.Copy(text, 1, text, 0, --textLen);
        text[textLen++] = ch;
        caretAt = now;
        if (!Anim.On) return;
        Flyer f = null;
        foreach (var x in fly) if (!x.On) { f = x; break; }
        if (f == null) { f = fly[0]; foreach (var x in fly) if (x.At < f.At) f = x; }
        Glyph pg;
        if (!Atlas.Petal.TryGetValue(ch, out pg)) Atlas.Petal.TryGetValue('?', out pg);
        f.On = true; f.At = now; f.Ch = ch; f.X0 = fromX; f.Y0 = fromY; f.S0 = fromScale; f.Index = textLen - 1; f.G = pg;
    }

    public void Space(double now) { lastInput = now; Append(' ', Cx(), Cy(), 1, now); KillFlyer(textLen - 1); }
    public void Enter(double now) { lastInput = now; textLen = 0; caretAt = now; foreach (var f in fly) f.On = false; }
    public void Delete(double now)
    {
        lastInput = now;
        if (textLen > 0) { KillFlyer(textLen - 1); textLen--; }
        caretAt = now;
    }
    public void ToggleNumbers(double now) { lastInput = now; Numbers = !Numbers; }
    void KillFlyer(int index) { foreach (var f in fly) if (f.On && f.Index == index) f.On = false; }

    /// A click at canvas point (x, y): a letter of the petal under it, a hub glyph, a panel row.
    public void Click(float x, float y, double now, Action<string> row)
    {
        lastInput = now;
        float dx = x - Cx(), dy = y - Cy(), r = (float)Math.Sqrt(dx * dx + dy * dy);
        if (r <= (Ro + 6) * K && r >= (Ri - 6) * K)
        {
            Aim(true, (float)Math.Atan2(dy, dx), now);
            int best = 0;
            float bd = float.MaxValue;
            for (int f = 0; f < 4; f++)
            {
                float gx, gy;
                GlyphCentre(Petal * 4 + f, out gx, out gy);
                float d = (gx - x) * (gx - x) + (gy - y) * (gy - y);
                if (d < bd) { bd = d; best = f; }
            }
            TypeFrom(Petal, best, now);
            return;
        }
        if (r < Ri * K)
        {
            // hub: Y (top) caps, B (right) close, A (bottom) space, X (left) delete
            int face = Math.Abs(dx) > Math.Abs(dy) ? (dx > 0 ? 1 : 3) : (dy > 0 ? 2 : 0);
            Petal = -1;
            Face(face, now);
            bloomX = x; bloomY = y; bloomAt = now;
            return;
        }
        for (int side = 0; side < 2; side++)
        {
            var pr = PanelRest(side == 1);
            if (x >= pr[0] && x <= pr[0] + pr[2] && y >= pr[1] && y <= pr[1] + pr[3])
            {
                int i = (int)((y - pr[1] - Pad * K) / ((RowH + RowGap) * K));
                if (i >= 0 && i < 3 && row != null) row((side == 0 ? "L" : "R") + i);
            }
        }
    }

    public float Cx() { return CX * K; }
    public float Cy() { return CY * K; }

    readonly float[] restL = new float[4], restR = new float[4];

    /// A side panel's resting rect (x, y, w, h canvas px); a cached array, filled in place.
    float[] PanelRest(bool right)
    {
        float ph = 2 * Pad + 3 * RowH + 2 * RowGap;
        float x = right ? CX + R + Gap : CX - R - Gap - PanelW;
        var r = right ? restR : restL;
        r[0] = x * K; r[1] = (CY - ph / 2) * K; r[2] = PanelW * K; r[3] = ph * K;
        return r;
    }

    // ---------------------------------------------------------------- per-frame step
    static float Sat(float v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    static float Lerp(float a, float b, float t) { return a + (b - a) * t; }
    static float Wrap(float a) { while (a > Math.PI) a -= (float)(2 * Math.PI); while (a < -Math.PI) a += (float)(2 * Math.PI); return a; }

    public float IdleFor(double now) { return (float)(now - lastInput); }

    /// Advances everything to `now`; true while anything moves (the caller renders only then).
    public bool Step(double now, float dt)
    {
        Now = now;
        bool moving = false;
        if (openAt < 0) return false;
        double t = now - openAt;
        bool closing = closeAt >= 0;
        double tc = closing ? now - closeAt : 0;

        // open: a droplet that grows with a bounce, petals budding from the hub one after another,
        // the field and side panels budding out of the disc; close: the reverse.
        disc.T = closing && tc >= 0.16 ? -0.06f : 1;
        mat.T = closing && tc >= 0.22 ? 0 : 1;
        for (int i = 0; i < 8; i++)
            bud[i].T = closing ? (tc >= 0.02 * (7 - i) ? 0 : 1) : (t >= 0.10 + 0.032 * i ? 1 : 0);
        fieldBud.T = closing ? (tc >= 0.03 ? 0 : 1) : (t >= 0.17 ? 1 : 0);
        panelBud.T = closing ? (tc >= 0.05 ? 0 : 1) : (t >= 0.23 ? 1 : 0);
        bool ready = !closing && t >= 0.30;

        // a petal fills with the bead's liquid once the bead slows down on it
        float settle = Sat(1.25f - Math.Abs(beadA.V) / 5f);
        for (int i = 0; i < 8; i++) pop[i].T = ready && i == Petal ? settle : 0;
        hub.T = ready && Petal < 0 ? 1 : 0;
        beadAmt.T = ready ? 1 : 0;
        if (Aiming && ready)
        {
            beadA.T = beadA.X + Wrap(AimAngle - beadA.X);
            beadR.T = Mid * K;
        }
        else beadR.T = 0;

        // The disc follows the stick, while the field and panels stay close to the idle drift.
        float idle = (float)(now - lastInput);
        float drift = Sat(1 - (idle - 5f) / 2.5f);
        float baseA = -2.21f + 0.30f * (float)Math.Sin(now * 0.55) * drift;
        if (Aiming) { lightA.T = lightA.X + Wrap(AimAngle - lightA.X); lightI.T = 1.2f; }
        else
        {
            lightA.T = lightA.X + Wrap(baseA - lightA.X);
            lightI.T = 1f;
        }
        float restTarget = Aiming ? baseA + 0.12f * Wrap(AimAngle - baseA) : baseA;
        restA.T = restA.X + Wrap(restTarget - restA.X);
        level.T = LevelTarget;

        moving |= disc.Step(dt) | wob.Step(dt) | mat.Step(dt) | fieldBud.Step(dt) | panelBud.Step(dt) | hub.Step(dt);
        for (int i = 0; i < 8; i++) moving |= bud[i].Step(dt) | pop[i].Step(dt);
        moving |= beadA.Step(dt) | beadR.Step(dt) | beadAmt.Step(dt) | lightA.Step(dt) | lightI.Step(dt) | restA.Step(dt)
               | squish.Step(dt) | level.Step(dt);
        if (!Aiming && drift > 0 && Anim.On) moving = true;

        // press feedback and flyers
        if (now - pressAt < 0.45 || now - bloomAt < 0.9) moving = true;
        foreach (var f in fly) if (f.On) { if (now - f.At >= FlyTime) f.On = false; moving = true; }

        // caret: glides to the end of the text; blinks (stops blinking after 8 s idle: idle = no frames)
        float ca = CaretAlpha(now);
        if (ca != lastCaretA) { lastCaretA = ca; moving = true; }
        moving |= caretX.Step(dt);

        if (closing && tc > 0.3 && disc.X < 0.01 && !moving) Closed = true;
        if (closing && tc > 1.2) Closed = true;
        return moving;
    }

    float CaretAlpha(double now)
    {
        double since = now - caretAt;
        if (now - lastInput > 8 || !Anim.On) return 1;
        if (since < 0.6) return 1;
        return (since - 0.6) % 1.06 < 0.53 ? 1 : 0;
    }

    // ---------------------------------------------------------------- geometry helpers
    static readonly float[] DX = { 0, 0.70710678f, 1, 0.70710678f, 0, -0.70710678f, -1, -0.70710678f };
    static readonly float[] DY = { -1, -0.70710678f, 0, 0.70710678f, 1, 0.70710678f, 0, -0.70710678f };
    static readonly float[] FX = { 0, 1, 0, -1 }, FY = { -1, 0, 1, 0 };   // Y top, B right, A bottom, X left

    /// Where glyph g's letter is now (canvas px): its rest spot moved with its petal.
    void GlyphCentre(int g, out float x, out float y)
    {
        int p = g / 4, f = g % 4;
        float sr, st, sh;
        LetterMove(p, out sr, out st, out sh);
        // rest point relative to the centre, in the petal frame
        float rx = DX[p] * Mid * K + FX[f] * LetterD * K, ry = DY[p] * Mid * K + FY[f] * LetterD * K;
        float lx = rx * DX[p] + ry * DY[p], ly = DX[p] * ry - DY[p] * rx;
        float m = Mid * K;
        lx = m + (lx - m) * sr + sh;
        ly *= st;
        x = Cx() + DX[p] * lx - DY[p] * ly;
        y = Cy() + DY[p] * lx + DX[p] * ly;
    }

    void FillMove(int i, out float sr, out float st, out float sh)
    {
        float b = Math.Max(0, bud[i].X);
        sr = st = Lerp(0.15f, 1f, b);
        sh = (Lerp(40, Mid, b) - Mid) * K;
    }

    void LensMove(int i, out float sr, out float st, out float sh) { LensCore(i, false, out sr, out st, out sh); }   // growth: in the shader, from the bead

    /// The selected petal bulges (+5.5 %, nudged outward); shape: its lens also swells from the
    /// petal's middle as it pops (a drop growing into the petal, no erosion), squishes on a press.
    void LensCore(int i, bool shape, out float sr, out float st, out float sh)
    {
        float s0, s1, h0;
        FillMove(i, out s0, out s1, out h0);
        float pp = Math.Max(0, pop[i].X);
        float s = 1 + 0.055f * pp;
        if (shape) s *= Lerp(0.30f, 1f, Sat(pp));
        sr = s0 * s; st = s1 * s; sh = h0 + 4 * K * pp;
        if (i == Petal || pp > 0.05f)
        {
            float q = squish.X * Sat(pp);                              // press: compress radially, spread sideways, rebound
            sr *= 1 + 0.55f * q;
            st *= 1 - 0.30f * q;
        }
    }

    void LetterMove(int i, out float sr, out float st, out float sh)
    {
        float a, b, c, d, e, f;
        FillMove(i, out a, out b, out c);
        LensCore(i, false, out d, out e, out f);
        float w = Sat(pop[i].X);
        sr = Lerp(a, d, w); st = Lerp(b, e, w); sh = Lerp(c, f, w);
    }

    // ---------------------------------------------------------------- constants
    static void Set(float[] c, int slot, float x, float y, float z, float w) { int o = slot * 4; c[o] = x; c[o + 1] = y; c[o + 2] = z; c[o + 3] = w; }

    public void Fill(float[] c, int cw, int ch)
    {
        float k = K, cx = Cx(), cy = Cy();
        float lev = level.X;
        Set(c, Slot.Canvas, cw, ch, 1f / cw, 1f / ch);
        float m = Sat(mat.X);
        bool lensOn = beadAmt.X > 0.002f || hub.X > 0.002f;
        for (int i = 0; i < 8; i++) lensOn |= pop[i].X > 0.002f;
        Set(c, Slot.Misc, k, 20 * k, (float)Now, lensOn ? 1 : 0);
        Set(c, Slot.Level, lev, Lerp(0.30f, 0.10f, lev), 1.38f, 0.06f);        // level, extra tint over bright backdrops, vibrancy, dispersion
        Set(c, Slot.Light, (float)Math.Cos(lightA.X), (float)Math.Sin(lightA.X), lightI.X, restA.X);
        Set(c, Slot.Center, cx, cy, Math.Max(-2, R * k * disc.X), 0);
        hitR = R * k * disc.X * (1 + Math.Abs(wob.X)); hitPanels = panelBud.X > 0.005f; hitFieldOn = fieldBud.X > 0.005f;
        Set(c, Slot.DiscWarp, 1 + wob.X, 1 - wob.X, m, 0);

        // field and panels bud out of the disc
        float fb = Math.Max(0, fieldBud.X);
        float fw0 = 2 * (R + Gap) * k, fh0 = FieldH * k;
        float fcx = cx, fcy = Lerp((CY + R * 0.70f) * k, (CY + R + Gap + FieldH / 2) * k, fb);
        float fw = fw0 * Lerp(0.22f, 1, fb), fh = fh0 * Lerp(0.55f, 1, fb);
        Set(c, Slot.Field, fcx - fw / 2, fcy - fh / 2, fw, fh);
        hitField[0] = fcx - fw / 2; hitField[1] = fcy - fh / 2; hitField[2] = fw; hitField[3] = fh;
        Set(c, Slot.FieldFx, 44 * k * (float)Math.Pow(1 - Sat(fb), 1.3), fieldBud.X < 0.005f ? 1e4f : 40 * k * (1 - Sat(fb / 0.3f)), 0, 0);   // erodes away as it drains
        float pb = Math.Max(0, panelBud.X);
        var pl = PanelRest(false);
        var pr = PanelRest(true);
        for (int s = 0; s < 2; s++)
        {
            var r = s == 0 ? pl : pr;
            float rcx = r[0] + r[2] / 2, rcy = r[1] + r[3] / 2;
            float scx = cx + (s == 0 ? -1 : 1) * R * 0.66f * k;
            float pcx = Lerp(scx, rcx, pb), pcy = Lerp(cy, rcy, pb);
            float pw = r[2] * Lerp(0.3f, 1, pb), ph = r[3] * Lerp(0.3f, 1, pb);
            Set(c, s == 0 ? Slot.PanelL : Slot.PanelR, pcx - pw / 2, pcy - ph / 2, pw, ph);
            var hp = s == 0 ? hitPanelL : hitPanelR;
            hp[0] = pcx - pw / 2; hp[1] = pcy - ph / 2; hp[2] = pw; hp[3] = ph;
        }
        float pg = 44 * k * (float)Math.Pow(1 - Sat(pb), 1.3);
        Set(c, Slot.PanelFx, PanelRadius * k, pg, pg, panelBud.X < 0.005f ? 1e4f : 40 * k * (1 - Sat(pb / 0.3f)));
        // lensing bands (width, max shift): ~16 % of the disc radius, proportionally for the rest
        Set(c, Slot.Bezel, 34 * k, 26 * k, 14 * k, 11 * k);              // disc, field
        Set(c, Slot.Bezel2, 18 * k, 14 * k, 12 * k, 6 * k);              // side panels, keys (glass on glass)

        // petals
        float r1 = (Ri + Rr) * k, r2 = (Ro - Rr) * k, o = (Off + Rr) * k;
        double ph8 = Math.PI / 8;
        float nx = (float)Math.Sin(ph8), ny = -(float)Math.Cos(ph8), ux = (float)Math.Cos(ph8), uy = (float)Math.Sin(ph8);
        float t1 = (float)Math.Sqrt(r1 * r1 - o * o), t2 = (float)Math.Sqrt(r2 * r2 - o * o);
        Set(c, Slot.PetalGeom, Ri * k, Ro * k, Off * k, Rr * k);
        Set(c, Slot.PetalCorner, o * nx + t1 * ux, o * ny + t1 * uy, o * nx + t2 * ux, o * ny + t2 * uy);
        Set(c, Slot.PetalMisc, Mid * k, 0, 0, 0);
        float discS = Math.Max(0, disc.X);
        for (int i = 0; i < 8; i++)
        {
            float sr, st, sh;
            float b = Math.Max(0, bud[i].X);
            FillMove(i, out sr, out st, out sh);
            float goo = 40 * k * (float)Math.Pow(1 - Sat(b), 1.3);
            Set(c, Slot.FillXf + i, Math.Max(0.02f, sr), Math.Max(0.02f, st), sh, goo);
            c[Slot.FillA * 4 + i] = Sat(b * 4);                       // the lens covers it as it grows
            LensMove(i, out sr, out st, out sh);
            Set(c, Slot.LensXf + i, Math.Max(0.02f, sr), Math.Max(0.02f, st), sh, Math.Max(0, pop[i].X) * Sat(b));
            LetterMove(i, out sr, out st, out sh);
            Set(c, Slot.LetterXf + i, Math.Max(0.02f, sr), Math.Max(0.02f, st), sh, Sat((b - 0.55f) / 0.35f));
        }
        float hubLensR = Lerp(HubR, HubOnR, Sat(hub.X)) * k;
        Set(c, Slot.Hub, HubR * k * discS, Math.Max(0, hub.X) * m, hubLensR, 1);

        // the bead: follows the stick round the ring, stretched along its motion like a drop
        float ba = beadA.X, brr = beadR.X;
        float bx = cx + (float)Math.Cos(ba) * brr, by = cy + (float)Math.Sin(ba) * brr;
        float vx = (float)Math.Cos(ba) * beadR.V - (float)Math.Sin(ba) * brr * beadA.V;
        float vy = (float)Math.Sin(ba) * beadR.V + (float)Math.Cos(ba) * brr * beadA.V;
        float lag = 0.05f, tx = vx * lag, ty = vy * lag, tl = (float)Math.Sqrt(tx * tx + ty * ty), tmax = 48 * k;
        if (tl > tmax) { tx *= tmax / tl; ty *= tmax / tl; tl = tmax; }
        float beadRad = 30 * k / (float)Math.Sqrt(1 + tl / (60 * k));        // a stretched drop gets thinner
        Set(c, Slot.Bead, bx, by, beadRad, Math.Max(0, beadAmt.X) * m);
        Set(c, Slot.BeadTail, bx - tx, by - ty, 0, 0);

        // press bloom
        double tb = Now - bloomAt;
        float bi = tb < 0 || tb > 0.9 ? 0 : (float)(tb < 0.05 ? tb / 0.05 : Math.Exp(-(tb - 0.05) / 0.26));
        float brad = (20 + 70 * (float)(1 - Math.Pow(1 - Math.Min(1, tb / 0.55), 3))) * k;
        Set(c, Slot.Bloom, bloomX, bloomY, brad, bi);
        float taLevel = Math.Min(0.94f, Lerp(0.22f, 0.80f, lev));
        Set(c, Slot.LensFx, 0.32f * taLevel, 0.30f, 30 * k, 0);
        Set(c, Slot.LensOpt, 16 * k, 14 * k, 1.10f, 1.08f);
        double tp = Now - pressAt;
        float pulse = tp < 0 || tp > 0.45 ? 1 : 1 + 0.22f * (float)(tp < 0.06 ? tp / 0.06 : Math.Exp(-(tp - 0.06) / 0.11));
        Set(c, Slot.Press, pressGlyph < 0 ? -1 : pressGlyph, pulse, 0, 0);

        // petal glyphs
        var a = Atlas;
        Set(c, Slot.Atlas, Atlas.Width, a.Height, 1f / Atlas.Width, 1f / a.Height);
        for (int g = 0; g < 32; g++)
        {
            int p = g / 4, f = g % 4;
            char chh = CharOf(p, f);
            Glyph gl;
            if (!a.Petal.TryGetValue(chh, out gl)) gl = a.Petal['?'];
            float tx0 = DX[p] * Mid * k + FX[f] * LetterD * k, ty0 = DY[p] * Mid * k + FY[f] * LetterD * k;
            // whole canvas pixels for the box corner, so resting letters sample texel centres (crisp)
            float gx = (float)Math.Round(cx + tx0 + gl.OffX) - cx, gy = (float)Math.Round(cy + ty0 + gl.OffY) - cy;
            Set(c, Slot.Glyph + g, gl.X, gl.Y, gl.Wd, gl.Ht);
            Set(c, Slot.GlyphPos + g, gx, gy, gx + gl.Wd * 0.5f, gy + gl.Ht * 0.5f);
        }

        // text instances
        var n = nInst;
        Array.Clear(n, 0, n.Length);
        FieldRun(c, n, fcx - fw / 2, fcy - fh / 2, fw, fh, fb);
        CaptionRun(c, n, cw, ch);
        PanelRun(c, n, Sat((pb - 0.55f) / 0.35f));
        HubRun(c, n, Sat(hub.X) * m);
        for (int g = 0; g < 5; g++)
        {
            Set(c, Slot.GroupR + g, GStart[g], n[g], 0, 0);
            if (n[g] == 0) { Set(c, Slot.GroupB + g, 1, 1, 0, 0); continue; }
            float x0 = 1e9f, y0 = 1e9f, x1 = -1e9f, y1 = -1e9f;
            for (int i = 0; i < n[g]; i++)
            {
                int s = (Slot.Inst + 2 * (GStart[g] + i)) * 4;
                float sc = c[s + 2];
                x0 = Math.Min(x0, c[s]); y0 = Math.Min(y0, c[s + 1]);
                x1 = Math.Max(x1, c[s] + c[s + 4 + 2] * sc); y1 = Math.Max(y1, c[s + 1] + c[s + 4 + 3] * sc);
            }
            Set(c, Slot.GroupB + g, x0, y0, x1, y1);
        }
    }

    /// Test hook (--still / --bench): every glyph rect the constants point at (petals, field, caption,
    /// panel rows, hub, flyers) must lie inside the current atlas and be one of its glyphs, and the
    /// atlas size constant must match the atlas. Returns the number of bad rects.
    public int GlyphCheck(float[] c, out string msg)
    {
        var a = Atlas;
        var known = new System.Collections.Generic.HashSet<string>();
        foreach (var d in new System.Collections.Generic.IEnumerable<Glyph>[] { a.Petal.Values, a.Field.Values, a.Caption.Values, a.Icon.Values })
            foreach (var g in d) known.Add(g.X + "," + g.Y + "," + g.Wd + "," + g.Ht);
        int bad = 0, checkedN = 0;
        string first = null;
        int sa = Slot.Atlas * 4;
        if (c[sa] != Atlas.Width || c[sa + 1] != a.Height || Math.Abs(c[sa + 3] - 1f / a.Height) > 1e-9f) { bad++; first = "atlas size constant " + c[sa] + "x" + c[sa + 1] + " vs atlas " + Atlas.Width + "x" + a.Height; }
        string[] names = { "field", "caption", "panel row", "hub", "flyer" };
        for (int g = 0; g < 5; g++)
        {
            int start = (int)c[(Slot.GroupR + g) * 4], count = (int)c[(Slot.GroupR + g) * 4 + 1];
            for (int i = 0; i < count; i++)
            {
                int s = (Slot.Inst + 2 * (start + i) + 1) * 4;
                float x = c[s], y = c[s + 1], w = c[s + 2], h = c[s + 3];
                checkedN++;
                bool inside = x >= 0 && y >= 0 && w > 0 && h > 0 && x + w <= Atlas.Width && y + h <= a.Height;
                if (!inside || !known.Contains((int)x + "," + (int)y + "," + (int)w + "," + (int)h))
                {
                    bad++;
                    if (first == null) first = names[g] + " glyph " + i + " rect " + x + "," + y + " " + w + "x" + h + (inside ? " is not a glyph of this atlas" : " lies outside the " + Atlas.Width + "x" + a.Height + " atlas");
                }
            }
        }
        for (int g = 0; g < 32; g++)
        {
            int s = (Slot.Glyph + g) * 4;
            if (c[s + 2] <= 0) continue;
            checkedN++;
            if (!known.Contains((int)c[s] + "," + (int)c[s + 1] + "," + (int)c[s + 2] + "," + (int)c[s + 3])) { bad++; if (first == null) first = "petal glyph " + g + " is not a glyph of this atlas"; }
        }
        int nRows = (int)c[(Slot.GroupR + 2) * 4 + 1], nCap = (int)c[(Slot.GroupR + 1) * 4 + 1];
        msg = bad == 0 ? "OK, " + checkedN + " glyph rects inside the " + Atlas.Width + "x" + a.Height + " atlas (" + nRows + " panel rows, " + nCap + " caption glyphs)" : bad + " bad: " + first;
        if (bad == 0 && (nRows != 6 || nCap < 10)) { bad++; msg = "panels / caption not drawn (" + nRows + " rows, " + nCap + " caption glyphs)"; }
        return bad;
    }

    readonly int[] nInst = new int[5];
    readonly float[] hitField = new float[4], hitPanelL = new float[4], hitPanelR = new float[4];
    float hitR;
    bool hitPanels, hitFieldOn;

    /// Is canvas point (x, y) on the glass (as last drawn), within pad px? For click-through elsewhere.
    public bool Hit(float x, float y, float pad)
    {
        float dx = x - Cx(), dy = y - Cy();
        if (hitR > 0 && dx * dx + dy * dy <= (hitR + pad) * (hitR + pad)) return true;
        if (hitFieldOn && InRound(x, y, hitField, Math.Min(hitField[2], hitField[3]) * 0.5f, pad)) return true;
        if (hitPanels && (InRound(x, y, hitPanelL, PanelRadius * K, pad) || InRound(x, y, hitPanelR, PanelRadius * K, pad))) return true;
        return false;
    }

    static bool InRound(float x, float y, float[] r, float rad, float pad)
    {
        rad = Math.Min(rad, Math.Min(r[2], r[3]) * 0.5f);
        float qx = Math.Abs(x - (r[0] + r[2] / 2)) - r[2] / 2 + rad, qy = Math.Abs(y - (r[1] + r[3] / 2)) - r[3] / 2 + rad;
        float ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
        float d = (float)Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0) - rad;
        return d <= pad;
    }

    void Inst(float[] c, int[] n, int g, float x, float y, float scale, float alpha, Glyph gl)
    {
        if (n[g] >= GMax[g] || gl == null) return;
        int i = GStart[g] + n[g]++;
        Set(c, Slot.Inst + 2 * i, x, y, scale, alpha);
        Set(c, Slot.Inst + 2 * i + 1, gl.X, gl.Y, gl.Wd, gl.Ht);
    }

    static readonly string Placeholder = "Type with the petals";

    void FieldRun(float[] c, int[] n, float fx, float fy, float fw, float fh, float fb)
    {
        var a = Atlas;
        float k = K;
        float alpha = Sat((fb - 0.6f) / 0.3f);
        float lineTop = (float)Math.Round(fy + (fh - a.FieldLineH) / 2);
        float x0 = fx + 28 * k;
        float caretXTarget;
        Set(c, Slot.FieldText, 0, 0, 0, 0);
        if (textLen == 0)
        {
            float px = x0;
            foreach (char ch in Placeholder)
            {
                Glyph gl = a.Field[ch];
                Inst(c, n, 0, (float)Math.Round(px) + gl.OffX, lineTop + gl.OffY, 1, 0.36f * alpha, gl);
                px += gl.Adv;
            }
            caretXTarget = x0 - 5 * k;
        }
        else
        {
            float total = 0;
            for (int i = 0; i < textLen; i++) total += Adv(text[i]);
            float room = fw - (28 + 44) * k;
            float start = total > room ? x0 + room - total : x0;
            if (total > room) Set(c, Slot.FieldText, fx + 14 * k, fx + 46 * k, 1, 0);
            // the visible tail only (from the end back to the field's left edge)
            float px = start + total;
            int first = textLen;
            while (first > 0 && px - Adv(text[first - 1]) > fx - 30 * k && textLen - first < GMax[0]) { first--; px -= Adv(text[first]); }
            for (int i = first; i < textLen; i++)
            {
                Glyph gl;
                if (!a.Field.TryGetValue(text[i], out gl)) gl = a.Field['?'];
                float ga = alpha * LandedAlpha(i);
                Inst(c, n, 0, (float)Math.Round(px) + gl.OffX, lineTop + gl.OffY, 1, ga, gl);
                // flyers aim at this glyph's spot
                foreach (var f in fly)
                    if (f.On && f.Index == i) FlyerInst(c, n, f, (float)Math.Round(px) + gl.Adv * 0.5f, lineTop + a.FieldLineH * 0.5f);
                px += gl.Adv;
            }
            caretXTarget = start + total + 1 * k;
        }
        caretX.T = caretXTarget;
        if (Math.Abs(caretX.X - caretXTarget) > 200 * k || !Anim.On) caretX.Snap(caretXTarget);
        Set(c, Slot.Caret, caretX.X + 1.25f * k, fy + fh / 2, 0, lastCaretA * alpha);
    }

    float Adv(char ch) { Glyph g; return Atlas.Field.TryGetValue(ch, out g) ? g.Adv : Atlas.Field['?'].Adv; }

    float LandedAlpha(int index)
    {
        foreach (var f in fly)
            if (f.On && f.Index == index)
            {
                double u = (Now - f.At) / FlyTime;
                return (float)Sat((float)((u - 0.85) / 0.15));
            }
        return 1;
    }

    /// The typed letter (its petal glyph) flying from the petal to its spot in the field: anchors are
    /// line-box centres (petal glyphs are centred that way), so it lands on the field glyph, which
    /// fades in as the flyer fades out.
    void FlyerInst(float[] c, int[] n, Flyer f, float ex, float ey)
    {
        if (f.G == null) return;
        double u = Math.Min(1, (Now - f.At) / FlyTime);
        float e = (float)(1 - Math.Pow(1 - u, 3));                                               // lifts off fast, lands gently
        float s = Lerp(f.S0, 28f / 31f, e);
        float mx = (f.X0 + ex) / 2 + (ex - f.X0) * 0.15f, my = Math.Min(f.Y0, ey) - 26 * K;     // a gentle arc
        float bx = (1 - e) * (1 - e) * f.X0 + 2 * (1 - e) * e * mx + e * e * ex;
        float by = (1 - e) * (1 - e) * f.Y0 + 2 * (1 - e) * e * my + e * e * ey;
        float a = Sat((float)(u / 0.10)) * (float)(u > 0.85 ? (1 - u) / 0.15 : 1);   // lifts off the petal, lands in the field
        Inst(c, n, 4, bx + f.G.OffX * s, by + f.G.OffY * s, s, a, f.G);
    }

    string capMode;
    int capLevel = -1;
    public int CaptionFps;
    int capFps;
    readonly float[] capX = new float[48];
    readonly Glyph[] capG = new Glyph[48];
    float capK = -1;
    int capN;
    float capW;

    void CaptionAppend(char ch)
    {
        Glyph gl;
        if (!Atlas.Caption.TryGetValue(ch, out gl)) return;
        if (ch != ' ' && capN < capG.Length) { capG[capN] = gl; capX[capN] = capW; capN++; }
        capW += gl.Adv;
    }

    void CaptionAppend(string s)
    {
        foreach (char ch in s) CaptionAppend(ch);
    }

    void CaptionNumber(int number)
    {
        int place = 1;
        while (number / place >= 10) place *= 10;
        for (; place > 0; place /= 10) CaptionAppend((char)('0' + number / place % 10));
    }

    void CaptionRun(float[] c, int[] n, int cw, int ch)
    {
        var a = Atlas;
        int lv = (int)Math.Round(LevelTarget * 100);
        if (!ReferenceEquals(Mode, capMode) || lv != capLevel || K != capK || CaptionFps != capFps)
        {
            capMode = Mode; capLevel = lv; capK = K; capFps = CaptionFps;
            // Lay out cached atlas glyphs directly so a changing FPS readout needs no strings.
            capN = 0; capW = 0;
            CaptionAppend(Mode);
            CaptionAppend("  ·  glass ");
            CaptionNumber(lv);
            CaptionAppend("  ·  ");
            int scale = (int)Math.Round(K * 100f, MidpointRounding.AwayFromZero);
            int fractional = scale % 100;
            CaptionNumber(scale / 100);
            if (fractional != 0)
            {
                CaptionAppend('.');
                CaptionNumber(fractional / 10);
                if (fractional % 10 != 0) CaptionNumber(fractional % 10);
            }
            CaptionAppend('x');
            if (capFps > 0)
            {
                CaptionAppend("  ·  ");
                CaptionNumber(capFps);
                CaptionAppend(" fps");
            }
        }
        float k = K;
        float dotR = 3.5f * k, gap = 7 * k;
        float x0 = (float)Math.Round(CX * k - (capW + 2 * dotR + gap) / 2) + 2 * dotR + gap;
        float y0 = (float)Math.Round((LH - 22) * k - a.CaptionLineH / 2);
        float al = Sat(mat.X);
        for (int i = 0; i < capN; i++) Inst(c, n, 1, (float)Math.Round(x0 + capX[i]) + capG[i].OffX, y0 + capG[i].OffY, 1, al, capG[i]);
        Set(c, Slot.CapDot, x0 - gap - dotR, y0 + a.CaptionLineH * 0.55f, dotR, al);
        if (LiveDot) Set(c, Slot.CapColor, 0.19f, 0.82f, 0.35f, 0); else Set(c, Slot.CapColor, 0.62f, 0.62f, 0.66f, 0);
    }

    Glyph rowClose, rowDelete, row123, rowAbc, rowEnter, rowSpace, rowLive, rowStill, icShift, icLock, icDismiss, icSpace, icDelete;
    static readonly float[] HubOX = { 0, 1, 0, -1 }, HubOY = { -1, 0, 1, 0 };

    void PanelRun(float[] c, int[] n, float alpha)
    {
        if (alpha <= 0.002f) return;
        var a = Atlas;
        if (rowClose == null)
        {
            rowClose = a.Icon["row:close"]; rowDelete = a.Icon["row:delete"]; row123 = a.Icon["row:123"]; rowAbc = a.Icon["row:abc"];
            rowEnter = a.Icon["row:enter"]; rowSpace = a.Icon["row:space"]; rowLive = a.Icon["row:live"]; rowStill = a.Icon["row:still"];
        }
        for (int s = 0; s < 2; s++)
        {
            var r = PanelRest(s == 1);
            for (int i = 0; i < 3; i++)
            {
                Glyph gl = s == 0 ? (i == 0 ? rowClose : i == 1 ? rowDelete : Numbers ? rowAbc : row123)
                                  : (i == 0 ? rowEnter : i == 1 ? rowSpace : LiveDot ? rowLive : rowStill);
                float y = r[1] + (Pad + i * (RowH + RowGap)) * K;
                Inst(c, n, 2, (float)Math.Round(r[0]) + gl.OffX, (float)Math.Round(y) + gl.OffY, 1, alpha, gl);
            }
        }
    }

    void HubRun(float[] c, int[] n, float alpha)
    {
        if (alpha <= 0.002f) return;
        var a = Atlas;
        float k = K, cx = Cx(), cy = Cy();
        float sc = Lerp(HubR, HubOnR, alpha) / HubOnR;
        float o = 32 * k * sc;
        if (icShift == null)
        {
            icShift = a.Icon["shift"]; icLock = a.Icon["shiftlock"]; icDismiss = a.Icon["dismiss"]; icSpace = a.Icon["space"]; icDelete = a.Icon["delete"];
        }
        for (int i = 0; i < 4; i++)
        {
            Glyph gl = i == 0 ? (Caps ? icLock : icShift) : i == 1 ? icDismiss : i == 2 ? icSpace : icDelete;
            Inst(c, n, 3, (float)Math.Round(cx + HubOX[i] * o + gl.OffX * sc), (float)Math.Round(cy + HubOY[i] * o + gl.OffY * sc), sc, alpha, gl);
        }
    }
}
