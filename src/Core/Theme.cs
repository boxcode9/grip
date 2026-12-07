// Octo - design tokens. EVERY surface (Settings, tray menu, popups, overlays) reads its colours,
// radii, spacing, type, icons and motion from here, so the app looks like one product.
// Sizes are logical (scale 1.0 = 100 % Windows scaling); multiply by the surface's scale k.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

static class Theme
{
    // ------------------------------------------------------------------ colour (dark, monochrome + one accent)
    public static readonly Color Bg = Color.FromArgb(17, 17, 21);          // window background
    public static readonly Color Sidebar = Color.FromArgb(13, 13, 16);     // nav rail
    public static readonly Color Surface = Color.FromArgb(27, 27, 33);     // cards, menus, popups
    public static readonly Color Surface2 = Color.FromArgb(37, 37, 45);    // fields, controls at rest
    public static readonly Color Surface3 = Color.FromArgb(48, 48, 58);    // hover
    public static readonly Color Stroke = Color.FromArgb(255, 255, 255, 255);   // use with Alpha(): hairlines
    public static readonly Color Text = Color.FromArgb(240, 240, 245);
    public static readonly Color TextDim = Color.FromArgb(160, 160, 172);
    public static readonly Color TextFaint = Color.FromArgb(110, 110, 122);
    public static readonly Color Accent = Color.FromArgb(139, 92, 246);    // Octo violet (= dictation tint)
    public static readonly Color AccentHot = Color.FromArgb(160, 120, 250);
    public static readonly Color AccentDeep = Color.FromArgb(88, 60, 170);
    public static readonly Color Amber = Color.FromArgb(245, 158, 11);     // scaling tint
    public static readonly Color Teal = Color.FromArgb(20, 184, 166);      // gamepad tint
    public static readonly Color Grey = Color.FromArgb(113, 113, 122);     // paused tint
    public static readonly Color Good = Color.FromArgb(74, 222, 128);
    public static readonly Color Bad = Color.FromArgb(248, 113, 113);

    // ------------------------------------------------------------------ Apple (macOS dark) tokens: Settings, menus, keyboards
    // Neutral greys + systemBlue, like macOS System Settings in dark mode. The violet stays the brand
    // colour (logo, tray icon, dictation tint); interactive accents are Apple blue.
    public static class Mac
    {
        public static readonly Color Window = Color.FromArgb(30, 30, 32);      // content background
        public static readonly Color Sidebar = Color.FromArgb(40, 40, 43);     // sidebar
        public static readonly Color Group = Color.FromArgb(44, 44, 47);       // grouped (inset) card
        public static readonly Color GroupHot = Color.FromArgb(52, 52, 56);    // card row hover
        public static readonly Color Separator = Color.FromArgb(60, 60, 64);   // hairlines inside cards
        public static readonly Color Control = Color.FromArgb(72, 72, 76);     // pop-up buttons, push buttons
        public static readonly Color ControlHot = Color.FromArgb(84, 84, 89);
        public static readonly Color Field = Color.FromArgb(34, 34, 36);       // text fields (inset, darker)
        public static readonly Color FieldEdge = Color.FromArgb(70, 70, 74);
        public static readonly Color Label = Color.FromArgb(235, 235, 240);    // labelColor (85 % white)
        public static readonly Color Label2 = Color.FromArgb(152, 152, 158);   // secondaryLabel
        /// Secondary text that is read (hints, descriptions, footers, captions) on the tinted glass:
        /// Label2 was 3.5 to 4.3 : 1 there (12-05 type review); this is 5 : 1 and more.
        public static readonly Color Label2Glass = Color.FromArgb(184, 184, 192);
        public static readonly Color Label3 = Color.FromArgb(100, 100, 106);   // tertiaryLabel
        public static readonly Color Blue = Color.FromArgb(10, 132, 255);      // systemBlue (dark)
        public static readonly Color BlueHot = Color.FromArgb(56, 152, 255);
        public static readonly Color BlueDeep = Color.FromArgb(0, 104, 214);
        public static readonly Color Green = Color.FromArgb(48, 209, 88);
        public static readonly Color Red = Color.FromArgb(255, 69, 58);
        public static readonly Color Orange = Color.FromArgb(255, 159, 10);
        public static readonly Color Purple = Color.FromArgb(191, 90, 242);
        public static readonly Color Gray = Color.FromArgb(142, 142, 147);
        public static readonly Color SwitchOff = Color.FromArgb(70, 70, 75);   // switch track when off
        public static readonly Color FocusRing = Color.FromArgb(140, 10, 132, 255);
        public static readonly Color MenuTint = Color.FromArgb(40, 40, 44);    // menu material tint (over the blur)
        public const int MenuTintAlpha = 200;                                  // 0..255 over the blurred backdrop
        public const float RadiusCard = 10, RadiusControl = 6, RadiusMenu = 8, RadiusMenuItem = 5;
    }

    public static Color Alpha(Color c, int a) { return Color.FromArgb(Math.Max(0, Math.Min(255, a)), c.R, c.G, c.B); }

    public static Color Mix(Color a, Color b, float t)
    {
        t = Math.Max(0, Math.Min(1, t));
        return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
    }

    // ------------------------------------------------------------------ shape + spacing (logical px)
    public const float RadiusSm = 6, RadiusMd = 10, RadiusLg = 14, RadiusXl = 20;
    public const float Space1 = 4, Space2 = 8, Space3 = 12, Space4 = 16, Space5 = 24, Space6 = 32;
    public const float Hairline = 1;

    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Max(0.5f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // ------------------------------------------------------------------ type (Windows 11's Segoe UI Variable, falls back)
    public static readonly string FontText = Has("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
    public static readonly string FontDisplay = Has("Segoe UI Variable Display") ? "Segoe UI Variable Display" : "Segoe UI Semibold";
    public static readonly string FontIcons = Has("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    // sizes in logical px
    public const float TypeCaption = 12, TypeBody = 14, TypeBodyStrong = 14, TypeSubtitle = 18, TypeTitle = 24, TypeDisplay = 30, TypeIcon = 16;

    /// A font at logical size px for scale k (pixel units, so it ignores the window's DPI).
    public static Font Font(float px, float k, bool strong)
    {
        return new Font(strong ? FontDisplay : FontText, Math.Max(6f, px * k), strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public static Font IconFont(float px, float k) { return new Font(FontIcons, Math.Max(6f, px * k), FontStyle.Regular, GraphicsUnit.Pixel); }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;   // works on per-pixel-alpha surfaces too
    }

    static bool Has(string family)
    {
        try { using (var f = new FontFamily(family)) return f.Name == family; }
        catch (Exception) { return false; }
    }

    // ------------------------------------------------------------------ icons (Segoe Fluent Icons / MDL2 glyphs)
    public const string IcoSettings = "", IcoMouse = "", IcoGamepad = "", IcoKeyboard = "", IcoMic = "",
                        IcoMicOff = "", IcoVolume = "", IcoMute = "", IcoPlay = "", IcoNext = "", IcoPrev = "",
                        IcoCheck = "", IcoClose = "", IcoInfo = "", IcoWarning = "", IcoPower = "",
                        IcoTv = "", IcoSun = "", IcoMoon = "", IcoCamera = "", IcoVideo = "", IcoDesktop = "",
                        IcoGlobe = "", IcoCloud = "", IcoRefresh = "", IcoSearch = "", IcoEdit = "", IcoAdd = "",
                        IcoDelete = "", IcoChevronRight = "", IcoChevronDown = "", IcoBack = "", IcoForward = "",
                        IcoPin = "", IcoLink = "", IcoShield = "", IcoClock = "", IcoHome = "", IcoApps = "",
                        IcoScale = "", IcoDrive = "", IcoPulse = "", IcoLog = "", IcoExit = "",
                        IcoMore = "", IcoPause = "";

    // ------------------------------------------------------------------ motion
    public const int DurFast = 120, DurNormal = 220, DurSlow = 360;   // ms

    /// Windows "Animation effects" (Settings > Accessibility > Visual effects). Off = no motion.
    public static bool AnimationsOn
    {
        get
        {
            bool on = true;
            try { SystemParametersInfo(0x1042 /*SPI_GETCLIENTAREAANIMATION*/, 0, ref on, 0); } catch (Exception fx) { Fault.Note("animations setting", fx); }
            return on;
        }
    }

    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

    static volatile bool animCached = true;
    static int animAt = Environment.TickCount - 10000;
    /// AnimationsOn, re-read at most every 2 s (cheap enough to call every frame).
    public static bool AnimationsOnCached
    {
        get
        {
            int now = Environment.TickCount;
            if (unchecked(now - animAt) > 2000) { animCached = AnimationsOn; animAt = now; }
            return animCached;
        }
    }

    public static float EaseOutCubic(float t) { t = Clamp01(t); float u = 1 - t; return 1 - u * u * u; }
    public static float EaseInOutCubic(float t) { t = Clamp01(t); return t < 0.5f ? 4 * t * t * t : 1 - (float)Math.Pow(-2 * t + 2, 3) / 2; }

    /// Ease-out with a little overshoot (an Apple-style "spring" settle). 0..1 -> 0..~1.06..1.
    public static float EaseOutBack(float t)
    {
        t = Clamp01(t);
        const float c1 = 1.20158f, c3 = c1 + 1;
        float u = t - 1;
        return 1 + c3 * u * u * u + c1 * u * u;
    }

    public static float Clamp01(float t) { return t < 0 ? 0 : t > 1 ? 1 : t; }
}

/// A critically-damped-ish spring for values that chase a moving target (highlights, cursors).
/// Frame-rate independent. Call Step(dt) each frame; Value glides to Target without overshoot jitter.
sealed class Spring
{
    public float Value, Velocity, Target;
    public float Stiffness = 380f, Damping = 34f;   // feels like UIKit's default spring (snappy, no wobble)

    public Spring(float v) { Value = Target = v; }

    /// Returns true while still moving.
    public bool Step(float dt)
    {
        if (!Theme.AnimationsOnCached) { Value = Target; Velocity = 0; return false; }
        dt = Math.Min(dt, 0.05f);
        float force = (Target - Value) * Stiffness - Velocity * Damping;
        Velocity += force * dt;
        Value += Velocity * dt;
        if (Math.Abs(Target - Value) < 0.001f && Math.Abs(Velocity) < 0.01f) { Value = Target; Velocity = 0; return false; }
        return true;
    }

    public void Snap(float v) { Value = Target = v; Velocity = 0; }
}
