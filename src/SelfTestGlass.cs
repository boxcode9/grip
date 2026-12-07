// Octo - self-test checks for the Liquid Glass material (Core/Glass.cs).
using System;

static partial class SelfTest
{
    static partial void ChecksGlass()
    {
        Glass.Configure(0, false);
        float c0 = Glass.TintAlpha(0), c1 = Glass.TintAlpha(1);
        Glass.Configure(100, false);
        float t0 = Glass.TintAlpha(0), t1 = Glass.TintAlpha(1);
        Check("glass: clear is lighter than tinted", c0 < t0 && c1 < t1, c0 + " " + c1 + " / " + t0 + " " + t1);
        Check("glass: darker tint over bright backdrops", c1 > c0 && t1 >= t0, null);
        Check("glass: tint stays readable and see-through", c0 >= 0.2f && t1 <= 0.95f, null);
        int v = Glass.Version;
        Glass.Configure(100, false);
        Check("glass: same settings don't bump Version", Glass.Version == v, null);
        Glass.Configure(Glass.DefaultLevel, false);
        Check("glass: change bumps Version", Glass.Version != v && Math.Abs(Glass.Level - Glass.DefaultLevel / 100f) < 1e-4, null);
    }
}
