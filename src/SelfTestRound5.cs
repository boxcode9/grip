// Octo - round 5 checks (H9's 12-06 second list): the popups' and keyboards' face (Segoe UI
// Variable), pad symbols drawn inside a line (popups and Settings), and the short Title Case texts.
using System;
using System.Drawing;

static partial class SelfTest
{
    static void ChecksRound5()
    {
        // pad symbols in a line
        Check("pad run: plain text has no symbols", !Lg.HasPadGlyph("Pad Mouse On") && !Lg.HasPadGlyph(null), null);
        Check("pad run: the combo has both symbols", Lg.HasPadGlyph(Lg.PadCombo) && Lg.PadCombo.IndexOf(Lg.PadView) == 0 && Lg.PadCombo.IndexOf(Lg.PadStart) == 2, null);
        var f = HudArt.SubFont(1f);
        float plain = Lg.RunWidth("Pad Mouse Off", f, 1f), plainTw = Lg.TextWidth("Pad Mouse Off", f);
        Check("pad run: a plain line measures as before", Math.Abs(plain - plainTw) < 0.01f, plain + " vs " + plainTw);
        float withCombo = Lg.RunWidth("Pad Mouse Off  \u00B7  " + Lg.PadCombo, f, 1f), words = Lg.RunWidth("Pad Mouse Off  \u00B7  ", f, 1f);
        Check("pad run: the symbols take room", withCombo > words + 2 * f.Size, withCombo + " vs " + words);
        float ink = Lg.GlyphInk(Lg.PadViewS, 15f).Width;
        Check("pad run: the View symbol has ink", ink > 4 && ink < 20, ink.ToString("0.0"));
        var card = new HudArt.Card { Title = "Pad Mouse On", Sub = Lg.PadCombo + " to Turn Off" };
        SizeF cap = HudArt.Measure(card, 1f, 560f);
        Check("pad run: the popup is sized for the symbols", cap.Width >= HudArt.MinW && cap.Width < 400, cap.Width.ToString("0"));
        using (var bmp = HudArt.Render(card, cap, 1f, null, 0.35f))
        {
            // something is drawn where the symbols sit (right of the chip, on the second line)
            int lit = 0;
            float chip = cap.Height - 2 * HudArt.Inset;
            RectangleF ci = HudArt.CapsuleIn(cap, 1f);
            int x0 = (int)(ci.X + HudArt.Inset + chip + HudArt.Gap), y0 = (int)(ci.Y + cap.Height / 2);
            for (int y = y0; y < y0 + 16 && y < bmp.Height; y++)
                for (int x = x0; x < x0 + 40 && x < bmp.Width; x++)
                    if (bmp.GetPixel(x, y).GetBrightness() > 0.75f) lit++;
            Check("pad run: the symbols are drawn", lit > 10, lit.ToString());
        }
        var uf = MacUi.Font(13, 400, 1f);
        int settingsW = MacUi.RunWidth("Hold " + Lg.PadViewS, uf, 1f), wordW = MacUi.RunWidth("Hold ", uf, 1f);
        Check("pad run: Settings measures the symbol", settingsW > wordW + 8, settingsW + " vs " + wordW);
        Check("pad run: Settings keeps the space before it", MacUi.RunWidth("Hold ", uf, 1f) > MacUi.RunWidth("Hold", uf, 1f), null);

        // the Grip logo ships at every size and fills the window icon
        Check("logo: every size is in the exe", GripLogo.Loaded, null);
        using (var b = GripLogo.At(18)) Check("logo: an odd size is scaled from a bigger one", b.Width == 18 && b.GetPixel(9, 9).A > 200, b.GetPixel(9, 9).ToString());
        using (var ic = GripLogo.WindowIcon()) Check("logo: window icon builds", ic.Width > 0, null);
        string gt, gs;
        TrayTip.Split("Grip - Dictation (Claude) · Pad On", out gt, out gs);
        Check("tray card: the Grip tooltip splits", gt == "Dictation" && gs == "Claude  ·  Pad On", gt + " | " + gs);

        // the face
        string face = Fonts.Art(12.5f, 400, false).FontFamily.Name;
        Check("face: popup subtitle in Segoe UI", face.StartsWith("Segoe UI"), face);

        // popup symbols follow the new titles
        Check("popup: new error titles get the warning symbol", Osd.IconFor("Hex Not Running") == Theme.IcoWarning && Osd.IconFor("Mouse Hook Failed") == Theme.IcoWarning &&
              Osd.IconFor("Audio Not Restored") == Theme.IcoWarning && Osd.IconFor("No Mics Found") == Theme.IcoWarning, null);
        Check("popup: Keep Awake Off is the moon", Osd.IconFor("Keep Awake Off") == Theme.IcoMoon && Osd.IconFor("Keep Awake On") == Theme.IcoSun, null);
        Check("popup: Pad Mouse is the gamepad", Osd.IconFor("Pad Mouse Off Here") == Theme.IcoGamepad && Osd.IconFor("Gamepad Connected") == Theme.IcoGamepad, null);
        string t, s;
        HexPtt.UnavailableNotice(false, out t, out s);
        Check("popup: Hex texts are short", t.Length <= 16 && s.Length <= 16, t + " / " + s);
    }
}
