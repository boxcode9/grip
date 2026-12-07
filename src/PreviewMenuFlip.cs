// Grip - --menutest: the tray's case of 12-05 (H9: "the last one pops up suddenly. No motion"): a root
// menu near the right edge, its Gamepad submenu open to the RIGHT, and that one's keyboard-style
// submenu with no room on the right, so it opens to the LEFT - on top of the root menu.
// Real menu windows at opacity 0 with hidden ghosts: nothing is shown, no focus is taken.
// - A hidden window keeps its place in the stack of windows and is moved in it like a shown one, so
//   the stack this reports is the stack a shown ghost would have. What a hidden ghost cannot show is
//   the picture on the screen (that needs a real-screen run, with H9's word).
// - A tray menu's windows are all owned by the window that was active when it opened. The harness
//   takes no focus, so it names that owner by hand (MenuProbe.OwnMenusBy); "owned by nobody" is what
//   the harness had before, and why it did not see the bug.
using System;
using System.Drawing;
using System.Text;
using System.Windows.Forms;

static partial class Preview
{
    static ToolStripMenuItem SubOf(ToolStripMenuItem mi)
    {
        foreach (ToolStripItem it in mi.DropDownItems)
        {
            var x = it as ToolStripMenuItem;
            if (x != null && x.HasDropDownItems) return x;
        }
        return null;
    }

    /// Where a tray-like menu has to open (its top left, screen px) so that its submenu (size sub)
    /// fits on the right and that one's own submenu (size third) does not, and so flips left over the
    /// root: near the right / bottom edge of `work`. Empty: no such place in this work area. Pure
    /// (self-tested).
    internal static Point FlipSpot(Rectangle work, Size root, Size sub, Size third)
    {
        int gap = Math.Max(6, Math.Min(third.Width / 2, 40));         // room right of the submenu: less than the third level needs
        int x = work.Right - gap - sub.Width - root.Width, y = work.Bottom - root.Height - 8;
        if (root.Width <= 0 || sub.Width <= 0 || x < work.Left || y < work.Top || third.Width <= gap || third.Width > root.Width + sub.Width) return Point.Empty;
        return new Point(x, y);
    }

    static void MenuFlip(StringBuilder sb, Form anchor)
    {
        bool keep = LiquidGhost.TestKeepHidden, inv = MenuMotion.PourInvisible;
        LiquidGhost.TestKeepHidden = true;
        MenuMotion.PourInvisible = true;
        try
        {
            if (!Liquid.On) { sb.AppendLine("liquid: off here (no GPU, or animations / transparency off): left-flipped third level not run"); return; }
            sb.AppendLine("---- third level flipped LEFT over the root. Hidden ghosts: a hidden window is stacked like a shown one, so this is the stack a shown ghost has; the picture itself needs a real-screen run.");
            // 1. as the harness had it (the menus owned by nobody); 2. owned the way a tray menu's are,
            // with ghosts that follow nothing (the build of 12-05): the bug; 3. the same, as it is now
            using (var tray = LatencyTray(false)) FlipRun(sb, tray, anchor, false, true, false);
            using (var tray = LatencyTray(false)) FlipRun(sb, tray, anchor, true, false, true);
            using (var tray = LatencyTray(false)) FlipRun(sb, tray, anchor, true, true, true);
        }
        catch (Exception ex) { sb.AppendLine("FAIL left-flipped third level: " + ex); }
        finally
        {
            MenuProbe.OwnMenusBy(IntPtr.Zero);
            LiquidGhost.TestNoFollow = false;
            LiquidGhost.TestKeepHidden = keep;
            MenuMotion.PourInvisible = inv;
        }
    }

    // follow false: ghosts as before the fix (only the one-level-at-a-time open is run, to show the bug)
    static void FlipRun(StringBuilder sb, ContextMenuStrip tray, Form anchor, bool owned, bool follow, bool verbose)
    {
        string tag = owned ? "owned like a tray menu" : "owned by nobody";
        var pad = PadOf(tray);
        var kb = pad != null ? SubOf(pad) : null;
        if (kb == null) { sb.AppendLine("FAIL left-flipped third level: no three-level menu"); return; }
        Func<bool> idle = delegate { return LiquidGhost.LiveForTest == 0; };
        var work = Screen.PrimaryScreen.WorkingArea;
        // WinForms forgets the owner whenever the tree has closed: named again before every open
        Action<Point> show = delegate(Point where)
        {
            MenuProbe.OwnMenusBy(owned ? anchor.Handle : IntPtr.Zero);
            tray.Show(anchor, where);
        };
        LiquidGhost.TestNoFollow = !follow;
        try
        {
            // a first open only to learn the three sizes as laid out
            show(anchor.PointToClient(new Point(work.Left + 40, work.Top + 40)));
            Application.DoEvents();
            pad.ShowDropDown();
            Application.DoEvents();
            kb.ShowDropDown();
            Application.DoEvents();
            Size z0 = tray.Size, z1 = pad.DropDown.Size, z2 = kb.DropDown.Size;
            bool took = MenuProbe.OwnerOf(tray.Handle) == anchor.Handle && MenuProbe.OwnerOf(kb.DropDown.Handle) == anchor.Handle;
            tray.Close();
            PumpUntil(idle, 2000);
            if (owned && !took) { sb.AppendLine("NOTE this Windows.Forms does not take the menus' owner the expected way: the runs with an owner are skipped"); return; }
            var spot = FlipSpot(work, z0, z1, z2);
            if (spot.IsEmpty) { sb.AppendLine("NOTE no place in the primary work area " + work + " for the flipped layout (" + z0 + ", " + z1 + ", " + z2 + "): not run"); return; }
            var at = anchor.PointToClient(spot);
            float s = TrayMenu.ScaleOf(tray);

            using (var probe = new MenuProbe(sb))
            {
                probe.Detail = true;
                probe.Verbose = verbose;
                probe.Add("root", tray);
                probe.Add("sub", pad.DropDown);
                probe.Add("third", kb.DropDown);
                int late0 = LiquidGhost.Late;

                // ---- A. one level at a time, each after the one before has landed
                sb.AppendLine("-- " + tag + (follow ? "" : ", ghosts that follow nothing (the build of 12-05)") + ": one level at a time");
                show(at);
                probe.Watch(idle, 2000);
                pad.ShowDropDown();
                probe.Watch(idle, 2000);
                int p0 = LiquidGhost.Poured, l0 = LiquidGhost.Landed;
                kb.ShowDropDown();
                probe.Sample();                          // assert the synchronous Opened stack, before any timer can repair it
                sb.AppendLine("  " + probe.Owners(anchor.Handle));
                bool landed = probe.Watch(delegate { return LiquidGhost.Landed > l0 && idle(); }, 2500);
                bool right2 = pad.DropDown.Left >= tray.Right - (int)(8 * s), left3 = kb.DropDown.Right <= pad.DropDown.Left + (int)(8 * s);
                bool over = kb.DropDown.Bounds.IntersectsWith(tray.Bounds);
                sb.AppendLine("  root " + tray.Bounds + ", sub " + pad.DropDown.Bounds + " (" + pad.DropDownDirection + "), third " + kb.DropDown.Bounds + " (" + kb.DropDownDirection + "), the third lies over the root " + over);
                string why;
                bool aimed = probe.Aimed("third", true, 12 * s, out why);
                bool poured = LiquidGhost.Poured == p0 + 1 && probe.Began("third") == "pour";
                sb.AppendLine("  third: " + (poured ? "poured by ghost slot " + probe.SlotOf("third") + ", landed " + landed + " after " + probe.PourMs("third").ToString("0") + " ms" : "NOT poured (" + probe.Began("third") + ")") +
                              ", laid out for the menu's place " + aimed + (why.Length > 0 ? " (" + why + ")" : "") + ", " + probe.Where("third"));
                bool laidOut = right2 && left3 && over && poured && landed && aimed && probe.Samples("third") > 0;
                if (!follow)
                {
                    // the bug, shown: the pour is begun, aimed and landed - and plays behind the root
                    sb.AppendLine(laidOut && probe.Under("third") > 0
                        ? "PASS negative control reproduced: with one owner and ghosts that follow nothing, the third level's pour plays UNDER the root menu it opens over"
                        : "FAIL negative control did not reproduce the occluded pour (third level laid out as in the tray " + laidOut + ")");
                    tray.Close();
                    probe.Watch(idle, 2500);
                    return;
                }
                bool okA = laidOut && probe.Under("third") == 0 && probe.Over("root") == 0 && probe.Over("sub") == 0;
                sb.AppendLine((okA ? "PASS" : "FAIL") + " a third-level menu flipped left over the root pours where it is, above the root and the submenu (" + tag + ")");

                // only the third level goes (as when the pointer moves to another row): it drains over the root
                probe.Forget("third");
                int d0 = LiquidGhost.Drained;
                kb.HideDropDown();
                probe.Sample();
                bool drains = LiquidGhost.Drained == d0 + 1 && LiquidGhost.Of(kb.DropDown) != null;
                probe.Watch(idle, 2000);
                sb.AppendLine((drains && probe.Under("third") == 0 ? "PASS" : "FAIL") + " the flipped third level drains away above the root (" + tag + "): drained " + drains + ", " + probe.Where("third"));

                // closed while it still pours in: the pour turns round, still above the root
                probe.Forget("third");
                int r0 = LiquidGhost.Reversed;
                kb.ShowDropDown();
                probe.Watch(null, 60);
                kb.HideDropDown();
                probe.Sample();
                bool turned = LiquidGhost.Reversed == r0 + 1;
                probe.Watch(idle, 2000);
                sb.AppendLine((turned && probe.Under("third") == 0 ? "PASS" : "FAIL") + " a quick close turns the flipped third level's pour round, above the root (" + tag + "): turned " + turned + ", " + probe.Where("third"));
                tray.Close();
                probe.Watch(idle, 2500);

                // ---- B. quickly through the levels: each opens while the one before still pours
                sb.AppendLine("-- " + tag + ": quickly through the levels (each opens while the one before still pours)");
                foreach (string n in new[] { "root", "sub", "third" }) probe.Forget(n);
                p0 = LiquidGhost.Poured; l0 = LiquidGhost.Landed;
                show(at);
                probe.Watch(null, 40);
                pad.ShowDropDown();
                probe.Watch(null, 40);
                int liveAt3 = LiquidGhost.LiveForTest;
                kb.ShowDropDown();
                bool all = probe.Watch(delegate { return LiquidGhost.Landed >= l0 + 3 && idle(); }, 3000);
                int a = probe.SlotOf("root"), b = probe.SlotOf("sub"), c = probe.SlotOf("third");
                bool three = LiquidGhost.Poured == p0 + 3 && a >= 0 && b >= 0 && c >= 0 && a != b && b != c && a != c;
                bool aimedQ = probe.Aimed("third", true, 12 * s, out why);
                sb.AppendLine("  ghosts still playing when the third opened: " + liveAt3 + "; slots root " + a + ", sub " + b + ", third " + c + "; pours " + probe.PourMs("root").ToString("0") + " / " + probe.PourMs("sub").ToString("0") + " / " +
                              probe.PourMs("third").ToString("0") + " ms; all landed and freed " + all + "; third laid out for its place " + aimedQ + (why.Length > 0 ? " (" + why + ")" : ""));
                sb.AppendLine("  root: " + probe.Where("root") + "; sub: " + probe.Where("sub") + "; third: " + probe.Where("third"));
                bool okB = three && all && aimedQ && liveAt3 >= 2 && probe.Under("sub") == 0 && probe.Under("third") == 0 && probe.Over("root") == 0 && probe.Over("sub") == 0;
                sb.AppendLine((okB ? "PASS" : "FAIL") + " three pours at once: each has its own ghost and lands; none plays behind a menu it hangs off, none covers a menu that hangs off it (" + tag + ")");

                // ---- C. everything closed while the third still pours: it turns round, the other two drain
                foreach (string n in new[] { "root", "sub", "third" }) probe.Forget(n);
                kb.HideDropDown();
                probe.Watch(idle, 2000);
                r0 = LiquidGhost.Reversed; d0 = LiquidGhost.Drained;
                kb.ShowDropDown();
                probe.Watch(null, 50);
                tray.Close();
                probe.Sample();
                bool turnedC = LiquidGhost.Reversed == r0 + 1, drainedC = LiquidGhost.Drained == d0 + 2;
                bool freed = probe.Watch(idle, 2500);
                bool okC = turnedC && drainedC && freed && LiquidGhost.Late == late0 && !Liquid.Broken;
                sb.AppendLine((okC ? "PASS" : "FAIL") + " the whole tree closed mid-pour: the third turns round, the root and the submenu drain, no ghost left (" + tag + "): turned " + turnedC +
                              ", drained " + (LiquidGhost.Drained - d0) + ", freed " + freed + ", late " + (LiquidGhost.Late - late0) + ", broken " + Liquid.Broken);
            }
        }
        finally { LiquidGhost.TestNoFollow = false; }
    }
}
