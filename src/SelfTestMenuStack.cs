// Octo - menu ghost stacking policy and flipped-layout regression checks. No window is shown.
// The native ownership/order regression (including a failing negative control) is --menutest.
using System;
using System.Drawing;
using System.Windows.Forms;

static partial class SelfTest
{
    static void MenuStackChecks()
    {
        IntPtr self = new IntPtr(101), above = new IntPtr(102), top = new IntPtr(-1);
        Check("menu stack: a ghost already directly above its menu stays there",
              LiquidGhost.PlaceFor(self, self, true) == IntPtr.Zero, null);
        Check("menu stack: a displaced ghost goes below its menu's predecessor, not above the entire tree",
              LiquidGhost.PlaceFor(self, above, true) == above, null);
        Check("menu stack: the top menu's ghost goes to the topmost band",
              LiquidGhost.PlaceFor(self, IntPtr.Zero, true) == top, null);
        Check("menu stack: a vanished or non-topmost followed window falls back to topmost",
              LiquidGhost.PlaceFor(self, above, false) == top, null);

        using (var root = new ContextMenuStrip())
        {
            var sub = new ToolStripMenuItem("sub");
            var third = new ToolStripMenuItem("third");
            third.DropDownItems.Add("leaf");
            sub.DropDownItems.Add(third);
            root.Items.Add(sub);
            Check("menu stack: ancestry follows OwnerItem through all three levels",
                  MenuMotion.ParentOf(root) == null && MenuMotion.ParentOf(null) == null &&
                  ReferenceEquals(MenuMotion.ParentOf(sub.DropDown), root) &&
                  ReferenceEquals(MenuMotion.ParentOf(third.DropDown), sub.DropDown), null);
        }

        bool fits = true;
        foreach (float k in new[] { 1f, 1.5f, 2f })
        {
            var work = new Rectangle(-2400, -200, 2400, 1400);
            var root = new Size((int)(230 * k), (int)(400 * k));
            var sub = new Size((int)(350 * k), (int)(150 * k));
            var third = new Size((int)(160 * k), (int)(100 * k));
            Point at = Preview.FlipSpot(work, root, sub, third);
            int right = at.X + root.Width + sub.Width;
            fits &= !at.IsEmpty && work.Contains(new Rectangle(at, root)) && right <= work.Right &&
                    right + third.Width > work.Right &&
                    new Rectangle(at, root).IntersectsWith(new Rectangle(at.X + root.Width - third.Width, at.Y, third.Width, third.Height));
        }
        Check("menu stack: flipped test layout fits level two but not level three at 100/150/200 percent on a negative-origin monitor", fits, null);
        Check("menu stack: an impossible flipped test layout is rejected",
              Preview.FlipSpot(new Rectangle(0, 0, 100, 100), new Size(200, 200), new Size(200, 100), new Size(100, 100)).IsEmpty, null);
    }
}
