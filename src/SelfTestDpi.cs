// Grip - scale-aware fixture coordinates, exercised without changing monitor/DPI settings.
using System;
using System.Drawing;
using System.Windows.Forms;

static partial class SelfTest
{
    // Fixture sizes are logical units, just like the design; never resize a scaled window to
    // 96-DPI physical pixels and then assert that its wide labels or narrow buttons fit.
    static Size SettingsFixtureSize(int logicalWidth, int logicalHeight, float scale)
    { return new Size((int)Math.Round(logicalWidth * scale), (int)Math.Round(logicalHeight * scale)); }

    // Probe the same interior point at every scale, including the drop window's extra top rows.
    static Point HudFixtureProbe(SizeF cap, float scale, int rows)
    {
        var rest = HudArt.DropCapsule(cap, scale, rows);
        return new Point((int)Math.Round(rest.X + rest.Width / 2), (int)Math.Round(rest.Y + 6 * scale));
    }

    static void ChecksDpiFixtures()
    {
        foreach(float k in new[] {1f,1.25f,1.5f,2f,2.5f})
        {
            using(var tb=new MacToolbar())
            {
                tb.Add("Mouse buttons",Theme.IcoMouse,Theme.Mac.Blue);
                tb.Add("Gamepad",Theme.IcoGamepad,Theme.Mac.Green);
                tb.Add("Pad buttons",Theme.IcoApps,Theme.Mac.Orange);
                tb.Add("General",Theme.IcoSettings,Theme.Mac.Gray);
                tb.Scale(new SizeF(k/tb.UiScale,k/tb.UiScale));
                foreach(int width in new[]{800,420,560,1000,560})
                {
                    tb.Size=SettingsFixtureSize(width,(int)MacToolbar.Hh,k);
                    tb.Arrange();
                    bool contained=tb.TrackRect.Left>(MacToolbar.LogoX+MacToolbar.Logo)*k && tb.TrackRect.Right<tb.LightsRect.Left;
                    for(int i=0;i<tb.Items.Count;i++)
                        contained &= tb.TrackRect.Contains(tb.Items[i].Bounds) && (i==0 || tb.Items[i].Left>=tb.Items[i-1].Right);
                    string id="dpi fixture: toolbar "+k+"x logical "+width;
                    Check(id+" has scaled client dimensions",tb.Width==(int)Math.Round(width*k) && tb.Height==(int)Math.Round(MacToolbar.Hh*k),tb.Size.ToString());
                    Check(id+" tabs fit track and avoid logo/buttons",contained,tb.TrackRect+" / "+tb.LightsRect);
                    if(width==800) Check(id+" labels fit at wide logical width",!tb.Compact,null);
                    if(width==420) Check(id+" compact at narrow logical width",tb.Compact,null);
                }
            }
            if(!GpuHost.Available) { Check("dpi fixture: GPU required for HUD pixels "+k,false,GpuHost.Status); continue; }
            var content=Osd.Content("DPI fixture","Synthetic pixels only",Color.Empty,null);
            var cap=HudArt.Measure(content,k,560*k);
            foreach(int rows in new[]{0,37,252})
            {
                var rest=HudArt.DropCapsule(cap,k,rows);
                var play=HudArt.DropFor(cap,k,rows,DropPlay.Appear,0);
                Point at=HudFixtureProbe(cap,k,rows);
                string id="dpi fixture: HUD "+k+"x rows "+rows;
                Check(id+" probe is six logical pixels inside capsule",Math.Abs(at.X-(rest.X+rest.Width/2))<=0.5f && Math.Abs(at.Y-(rest.Top+6*k))<=0.5f,at+" / "+rest);
                using(var bmp=HudArt.RenderDrop(content,cap,k,rows,null,DropPlay.Appear,play.Sec))
                {
                    Check(id+" actual GPU body opaque and corner clear",bmp!=null && bmp.GetPixel(at.X,at.Y).A>200 && bmp.GetPixel(1,1).A<8,bmp==null?"null":"a="+bmp.GetPixel(at.X,at.Y).A);
                }
            }
        }
    }
}
