// Octo - opaque Settings offline visual proofs. Actual opaque paint, fixture defaults only.
// A fully transparent offscreen form supplies layout; no screen capture, input injection or live INI.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

static class PreviewSettingsRound3
{
    internal static int[] Backdrop(int w, int h)
    {
        var px = new int[w*h];
        for(int y=0;y<h;y++) for(int x=0;x<w;x++)
        {
            int r=24+x*70/w, g=30+y*80/h, b=75+x*85/w;
            if ((x/48+y/48)%2==0) { r+=45; g+=55; b+=40; }
            if(x>w/2 && x<w*3/4) { r=205;g=174;b=82; }
            px[y*w+x]=unchecked((int)0xFF000000)|r<<16|g<<8|b;
        }
        return px;
    }

    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        int level=(int)Math.Round(Glass.Level*100), frost=Glass.FrostPct;
        bool render=SettingsWindow.RenderMode, ignore=SettingsWindow.GlassIgnoresWindows;
        SettingsWindow.RenderMode=true; SettingsWindow.GlassIgnoresWindows=true;
        try
        {
            using(var s=new SettingsWindow(Path.Combine(Path.GetTempPath(), "octo-absent-"+Guid.NewGuid().ToString("N")+".ini")))
            {
                s.StartPosition=FormStartPosition.Manual; s.Location=new Point(-24000,-24000);
                s.ShowInTaskbar=false; s.Opacity=0; s.Show(); s.DefaultGroups();
                foreach(float k in new[]{1f,1.5f})
                {
                    s.Scale(new SizeF(k/s.Toolbar.UiScale,k/s.Toolbar.UiScale));
                    s.MinimumSize=Size.Empty; s.ClientSize=new Size((int)(800*k),(int)(700*k));
                    s.PerformLayout(); s.RelayoutForRender(); s.ShowPage(3);
                    foreach(int lv in new[]{10,75}) foreach(int fr in new[]{0,100})
                    {
                        s.GlassPicker.Slider.Value=lv; s.FrostPicker.Frost=fr; s.ApplyLiveGlass();
                        s.Page(3).ScrollTo(180*k,true);
                        Save(s,k,dir,"glass-"+lv+"-frost-"+fr+"-scroll");
                    }
                    s.GlassPicker.Slider.Value=35; s.FrostPicker.Frost=65; s.ApplyLiveGlass();
                    s.Page(3).ScrollTo(0,true);
                    s.OpenGroupForRender("Appearance",false); s.RelayoutForRender();
                    Save(s,k,dir,"collapsed");
                    s.OpenGroupForRender("Appearance",true); s.RelayoutForRender();
                    Save(s,k,dir,"expanded");
                    MacUi.SolidOverride=true;
                    try { Save(s,k,dir,"solid-fallback"); } finally { MacUi.SolidOverride=false; }
                    foreach(int page in new[]{0,1,2})
                    {
                        s.ShowPage(page); s.Page(page).ScrollTo(0,true);
                        Save(s,k,dir,"page-"+page);
                    }
                    s.ShowPage(3);
                    foreach(int width in new[]{560,1000})
                    {
                        s.ClientSize=new Size((int)(width*k),(int)(560*k));
                        s.PerformLayout(); s.RelayoutForRender(); s.Page(3).ScrollTo(200*k,true);
                        Save(s,k,dir,"resize-"+width);
                    }
                }
                s.CloseNoAsk();
            }
            File.WriteAllText(Path.Combine(dir,"README.txt"),"Opaque Settings: actual controls rendered with DrawToBitmap plus the real edge-strip painters reapplied in native sibling order (WM_PRINT reverses overlapping children). Fixed charcoal backing, rounded shaded cards and content-only alpha fades; no wallpaper or GPU frost composition. No desktop pixels or live INI. Invisible offscreen layout HWND only. Not evidence of live DWM corners, resize timing or monitor DPI transitions. 100% and 150%; global Glass 10/75 x Frost 0/100 (only swatches change), collapse/expand, reduced-transparency cards, all pages and 560/1000 logical-pixel resize fixtures.\r\n");
            return 0;
        }
        finally
        {
            SettingsWindow.RenderMode=render; SettingsWindow.GlassIgnoresWindows=ignore;
            Glass.Configure(level,true,frost); GpuHost.Shutdown(true);
        }
    }

    static void Save(SettingsWindow s,float k,string dir,string tag)
    {
        int w=s.ClientSize.Width,h=s.ClientSize.Height;
        // WM_PRINT paints our controls, not the desktop. RGB is the production opaque contract;
        // do not force MacAlpha or composite a synthetic foreign backdrop over the result.
        using(var result=new Bitmap(w,h,PixelFormat.Format32bppRgb))
        {
            s.DrawToBitmap(result,new Rectangle(0,0,w,h));
            // WinForms WM_PRINT paints overlapping children in reverse native z-order.
            // Reapply the real edge-strip painter last, matching its native sibling position.
            using (var g = Graphics.FromImage(result))
                for (int p=0; p<s.PageCount; p++)
                {
                    var page=s.Page(p);
                    if (!page.Visible) continue;
                    foreach (var edge in new[] { page.Edges.Top, page.Edges.Bottom })
                    {
                        if (!edge.Active) continue;
                        var state=g.Save();
                        Point at=MacGlassBar.InWindow(edge);
                        g.TranslateTransform(at.X,at.Y);
                        g.SetClip(new Rectangle(0,0,edge.Width,edge.Height));
                        edge.PaintForTest(g);
                        g.Restore(state);
                    }
                }
            result.Save(Path.Combine(dir,"settings-opaque-"+(int)(k*100)+"-"+tag+".png"),ImageFormat.Png);
        }
    }

    static void PaintTree(Control c,Graphics g)
    {
        if(!c.Visible || c.Width<=0 || c.Height<=0) return;
        var st=g.Save();
        try
        {
            g.TranslateTransform(c.Left,c.Top);
            g.SetClip(new Rectangle(0,0,c.Width,c.Height),CombineMode.Intersect);
            var p=c as IMacPaint;
            if(p!=null) { using(var e=new PaintEventArgs(g,new Rectangle(0,0,c.Width,c.Height))) p.PaintNow(e); }
            else if(c is MacChip) { using(var e=new PaintEventArgs(g,new Rectangle(0,0,c.Width,c.Height))) MacPaintInvoker.DrawControl(c,e); }
            else if(c is TextBoxBase)
            {
                using(var b=new SolidBrush(c.BackColor)) g.FillRectangle(b,0,0,c.Width,c.Height);
                MacGlassText.Draw(g,c.Text,c.Font,new Rectangle(0,0,c.Width,c.Height),c.ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine,Rectangle.Empty,false);
            }
            else MacUi.PaintBehind(c,g);
            for(int i=c.Controls.Count-1;i>=0;i--) PaintTree(c.Controls[i],g);
        }
        finally { g.Restore(st); }
    }
}
