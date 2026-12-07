// Octo - opaque Settings contract. Hidden HWNDs and synthetic paint targets only.
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

static partial class SelfTest
{
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
    static void ChecksSettingsOpaque()
    {
        bool render = SettingsWindow.RenderMode;
        bool enabled = GpuHost.Enabled, live = GpuHost.LiveBackdrop;
        int lv = (int)Math.Round(Glass.Level * 100), fr = Glass.FrostPct;
        try
        {
            // Deliberately use the production handle path, NOT RenderMode or Opacity=0.
            // Never Show: this exercises native styles without making a visible window.
            SettingsWindow.RenderMode = false;
            using (var w = new SettingsWindow(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opaque-missing-" + Guid.NewGuid().ToString("N") + ".ini")))
            using (var b = new Bitmap(80, 80, PixelFormat.Format32bppPArgb))
            using (var g = Graphics.FromImage(b))
            {
                // (the pour open/close is SelfTestLiquid's: this window is never shown)
                IntPtr handle = w.Handle;
                Check("settings opaque: production handle never enables native glass", !w.GlassLive && !w.LiveBackdrop, null);
                Check("settings opaque: root and descendants bypass full-frame alpha", !MacAlpha.For(w) && !MacAlpha.For(w.Page(0).Content), null);
                var cp = (CreateParams)typeof(SettingsWindow).GetProperty("CreateParams", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w,null);
                Check("settings opaque: no layered window style", (cp.ExStyle & 0x80000) == 0, null);
                int nativeBackdrop;
                int hr = DwmGetWindowAttribute(handle,38,out nativeBackdrop,4);
                Check("settings opaque: native DWM readback is NONE", hr==0 && nativeBackdrop==1, hr+"/"+nativeBackdrop);
                Color? reference = null;
                foreach (bool gpu in new[] { false, true })
                {
                    GpuHost.Configure(gpu);
                    foreach (int level in new[] { 0, 100, 0 })
                    foreach (int frost in new[] { 0, 100 })
                    {
                        Glass.Configure(level, false, frost);
                        foreach (int width in new[] { 560, 1000, 800 })
                        {
                            w.ClientSize = new Size(width, 560); w.PerformLayout(); w.RelayoutForRender();
                            bool stable = true, opaque = true, dark = true;
                            for (int p=0; p<w.PageCount; p++)
                            {
                                w.ShowPage(p); var page = w.Page(p);
                                foreach (float scroll in new[] { 0f, page.MaxScroll, 0f })
                                {
                                    page.ScrollTo(scroll,true);
                                    // Dirty target emulates an exposed/reused resize/scroll buffer.
                                    g.Clear(Color.Magenta);
                                    page.PaintBackdrop(g,Point.Empty);
                                    Color sample=b.GetPixel(20,20);
                                    if (!reference.HasValue) reference=sample;
                                    stable &= sample.ToArgb()==reference.Value.ToArgb();
                                    for(int y=0;y<80;y++) for(int x=0;x<80;x++)
                                    { var c=b.GetPixel(x,y); opaque &= c.A==255; dark &= c.R<70 && c.G<70 && c.B<70; }
                                }
                            }
                            string tag = " gpu="+gpu+" glass="+level+" frost="+frost+" width="+width;
                            Check("settings opaque: stable viewport backdrop"+tag,stable,null);
                            Check("settings opaque: resize paint replaces all dirty pixels"+tag,opaque && dark,null);
                        }
                    }
                }
                g.Clear(Color.Magenta);
                using(var e=new PaintEventArgs(g,new Rectangle(0,0,80,80))) ((IMacPaint)w).PaintNow(e);
                Check("settings opaque: exposed form matches child material", reference.HasValue && b.GetPixel(20,20).ToArgb()==reference.Value.ToArgb(),null);
                Check("settings opaque: config changes never attach capture", !w.GlassLive && !MacAlpha.For(w.Page(0).Content),null);
                w.ShowPage(3); w.DefaultGroups(); w.RelayoutForRender();
                var fade=w.Page(3).Edges.Bottom;
                int blurPasses=MacEdgePixels.Passes;
                using(var edgeImage=new Bitmap(fade.Width,fade.Height,PixelFormat.Format32bppPArgb))
                using(var edgeGraphics=Graphics.FromImage(edgeImage))
                {
                    fade.PaintForTest(edgeGraphics);
                    bool allOpaque=true;
                    for(int y=0;y<fade.Height;y++) for(int x=0;x<fade.Width;x++)
                        allOpaque &= (fade.PixelForTest(x,y)>>24)==255;
                    Check("settings opaque: internal fade never blurs text into smudges", MacEdgePixels.Passes==blurPasses,null);
                    Check("settings opaque: entire fade remains opaque", allOpaque,null);
                    Color end=edgeImage.GetPixel(fade.Width/2,fade.Height-1);
                    Check("settings opaque: fade ends on exact footer material",end.ToArgb()==MacAmbient.SettingsMaterial.ToArgb(),end.ToString());
                }
            }
        }
        finally
        {
            SettingsWindow.RenderMode=render;
            GpuHost.Configure(enabled); GpuHost.LiveBackdrop=live; Glass.Configure(lv,true,fr);
        }
    }
}
