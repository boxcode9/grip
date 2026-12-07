// Octo - round 3 Settings regressions. Synthetic pixels only; no screen capture or visible HWND.
// (the alpha path is kept for a glass Settings later; nothing in the app takes it today)
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;

static partial class SelfTest
{
    sealed class Round3GlassForm : Form, IMacGlassWindow { public bool GlassLive { get { return true; } } }
    static void SettingsRound3Pixels()
    {
        bool armed = MacAlpha.Armed; MacAlpha.Armed = true;   // the alpha path is off in the app (no glass window)
        try {
        using(var form = new Round3GlassForm())
        using(var frost = new MacFrostPicker(-1,35))
        using(var b = new Bitmap(400,80,PixelFormat.Format32bppPArgb))
        using(var g = Graphics.FromImage(b))
        using(var e = new PaintEventArgs(g,new Rectangle(0,0,400,80)))
        {
            form.Controls.Add(frost);
            Check("settings r3: Frost container takes alpha presentation path", MacAlpha.Paint(frost,e), null);
            Check("settings r3: Auto chip takes alpha presentation path", MacAlpha.Paint(frost.Auto,e), null);
        }
        using(var b = new Bitmap(20,20,PixelFormat.Format32bppPArgb))
        using(var g = Graphics.FromImage(b))
        {
            bool old=MacUi.SolidOverride; MacUi.SolidOverride=true; MacAlpha.Force(true);
            try { MacAmbient.Paint(g,new Rectangle(0,0,20,20),0,0); Check("settings r3: solid wins over forced alpha",b.GetPixel(10,10).A==255,null); }
            finally { MacAlpha.Force(false); MacUi.SolidOverride=old; }
        }
        using(var ink = new Bitmap(180,40,PixelFormat.Format32bppPArgb))
        using(var g = Graphics.FromImage(ink))
        {
            MacGlassText.Draw(g,"Glass text",MacUi.Body(1),new Rectangle(0,0,180,40),Color.White,TextFormatFlags.SingleLine,Rectangle.Empty,false);
            bool neutral = true; int visible = 0;
            for(int y=0;y<40;y++) for(int x=0;x<180;x++) { Color p=ink.GetPixel(x,y); if(p.A>0) { visible++; neutral &= p.R==p.G && p.G==p.B; } }
            Check("settings r3: glass text uses neutral coverage, no colour fringe", visible>0 && neutral, null);
        }
        } finally { MacAlpha.Armed = armed; }
        using(var form = new Round3GlassForm())
        using(var frost = new MacFrostPicker(-1,35))
        using(var b = new Bitmap(400,80,PixelFormat.Format32bppPArgb))
        using(var g = Graphics.FromImage(b))
        using(var e = new PaintEventArgs(g,new Rectangle(0,0,400,80)))
        {
            form.Controls.Add(frost);
            Check("settings r3: with no glass window in the app, no control takes the alpha path", !MacAlpha.For(frost) && !MacAlpha.Paint(frost,e), null);
        }
        Check("settings r3: edge alpha endpoints", MacEdge.Alpha(0)==0 && MacEdge.Alpha(1)==1, null);
        Check("settings r3: edge radius endpoints", MacEdge.Radius(0)==1 && MacEdge.Radius(1)==0, null);
        bool monotone = true;
        for (int i=1; i<=100; i++) monotone &= MacEdge.Alpha(i/100f)>=MacEdge.Alpha((i-1)/100f) && MacEdge.Radius(i/100f)<=MacEdge.Radius((i-1)/100f);
        Check("settings r3: fade and blur monotonic", monotone, null);
        foreach (float scale in new[] {1f,1.5f,2f})
        {
            Check("settings r3: fade band fits short viewport " + scale, MacEdge.BandPx(scale,30)<=10 && MacEdge.BandPx(scale,0)==0, null);
            Check("settings r3: fade grows without jumping " + scale, MacEdge.Reach(0,scale)==0 && MacEdge.Reach(16*scale,scale)==0.5f && MacEdge.Reach(32*scale,scale)==1, null);
        }
        using(var page = new MacPage { Size = new Size(400,200) })
        using(var card = new MacCard("Synthetic card", "A deterministic edge-fade fixture") { Width=340 })
        {
            card.AddRow("One", "A long visible test row", new MacSwitch(true));
            card.AddRow("Two", "Second test row", new MacSwitch(false));
            card.AddRow("Three", "Third test row", new MacSwitch(true));
            card.SetOpen(true,false); page.AddCard(card); page.Arrange();
            page.ScrollTo(0,true);
            Check("settings r3: top fade absent at start", !page.Edges.Top.Active, null);
            Check("settings r3: bottom fade present when more content", page.MaxScroll>0 && page.Edges.Bottom.Active, null);
            page.ScrollTo(page.MaxScroll,true);
            Check("settings r3: bottom fade absent at end", !page.Edges.Bottom.Active && page.Edges.Top.Active, null);
            using(var b = new Bitmap(page.Width,page.Edges.Top.Height,PixelFormat.Format32bppPArgb))
            using(var g = Graphics.FromImage(b))
            {
                MacAlpha.Force(true);
                try
                {
                    page.Edges.Top.PaintForTest(g);
                    uint p=page.Edges.Top.PixelForTest(200,0);
                    Check("settings r3: edge keeps alpha instead of opaque stripe", (p>>24)<200, p.ToString("X8"));
                    int passes=MacEdgePixels.Passes;
                    page.Edges.Top.PaintForTest(g);
                    Check("settings r3: edge uses the blur passes", MacEdgePixels.Passes>passes, null);
                }
                finally { MacAlpha.Force(false); }
            }
            // a strip that goes away takes its pictures with it: while it is away nothing tells it what
            // changes under it (a kept content layer came back on the next scroll as rows long gone)
            page.ScrollTo(page.MaxScroll,true);
            using(var b = new Bitmap(page.Width,Math.Max(1,page.Edges.Top.Height),PixelFormat.Format32bppPArgb))
            using(var g = Graphics.FromImage(b)) page.Edges.Top.PaintForTest(g);
            bool hadLayer = page.Edges.Top.HasContentLayer;
            page.ScrollTo(0,true);
            Check("settings r3: a strip that goes away drops its content layer", hadLayer && !page.Edges.Top.Active && !page.Edges.Top.HasContentLayer, hadLayer + "/" + page.Edges.Top.HasContentLayer);
            for(int i=0;i<6;i++) { card.SetOpen(false,false); card.SetOpen(true,false); }
            Check("settings r3: repeated collapse/expand leaves correct stack", card.Bottom<=page.ContentHeight && page.Offset<=page.MaxScroll, null);
        }
    }

    static void ChecksSettingsRound3()
    {
        ChecksSettingsOpaque();
        int lv = (int)Math.Round(Glass.Level * 100), fr = Glass.FrostPct;
        bool follow = true;
        SettingsRound3Pixels();
        try
        {
            Check("settings r3: edge fade renderer exists", typeof(SettingsWindow).Assembly.GetType("MacEdgeFade") != null, null);
            Glass.Configure(35, false, 35);
            Check("settings r3: keyboard-weight clear tint", MacAlpha.Tint.A < 100, MacAlpha.Tint.A.ToString());
            SettingsWindow.RenderMode = true;
            using (var w = new SettingsWindow(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "octo-round3-missing.ini")))
            {
                var cp = (CreateParams)typeof(SettingsWindow).GetProperty("CreateParams", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(w, null);
                // (snap, Win+arrows and the minimise animation need the caption style; WM_NCCALCSIZE
                // gives its pixels to the client)
                Check("settings r3: caption style kept for snap and minimise", (cp.Style & 0x00C00000) == 0x00C00000, cp.Style.ToString("X"));
                Check("settings r3: resize and system menu retained", (cp.Style & 0x000C0000) == 0x000C0000, cp.Style.ToString("X"));
                // the cards' pictures do not depend on where they are (one flat material): a card that
                // moves because one above it opens or closes is not drawn anew on every frame
                w.ClientSize = new Size(800, 560); w.PerformLayout(); w.RelayoutForRender();
                MacCard moved = null;
                for (int p = 0; p < w.PageCount && moved == null; p++) foreach (var c in w.Page(p).Cards) if (c.Height > 0 && c.Width > 0) { moved = c; break; }
                var backdrop = typeof(MacCard).GetMethod("Backdrop", BindingFlags.NonPublic | BindingFlags.Instance);
                if (moved != null && backdrop != null)
                {
                    backdrop.Invoke(moved, null);
                    int builds = MacCard.BackdropBuilds;
                    moved.Top += 37;
                    var again = backdrop.Invoke(moved, null);
                    moved.Top -= 37;
                    Check("settings r3: a card that only moved keeps its picture", again != null && MacCard.BackdropBuilds == builds, (MacCard.BackdropBuilds - builds).ToString());
                }
                else Check("settings r3: a card to move", false, null);
                // the seam: the top strip's first row is the toolbar's material, exactly
                var top = w.Page(3).Edges.Top;
                w.ShowPage(3); w.Page(3).ScrollTo(Math.Min(w.Page(3).MaxScroll, 200), true);
                if (top.Active && top.Height > 0)
                    using (var bmp = new Bitmap(top.Width, top.Height, PixelFormat.Format32bppPArgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        top.PaintForTest(g);
                        Color seam = bmp.GetPixel(top.Width / 2, 0);
                        Check("settings r3: the top strip meets the toolbar on its exact material", seam.ToArgb() == MacAmbient.SettingsMaterial.ToArgb(), seam.ToString());
                    }
                else Check("settings r3: the top strip is there when scrolled", false, top.Active + " " + top.Height);
                w.Page(3).ScrollTo(0, true);
            }
            using (var surface = new MacSurface { Ambient = true, Size = new Size(300, 200) })
            using (var card = new MacCard("Test", null) { Width = 260 })
            using (var a = new Bitmap(260, 44, PixelFormat.Format32bppPArgb))
            using (var b = new Bitmap(260, 44, PixelFormat.Format32bppPArgb))
            {
                surface.Controls.Add(card);
                card.SetOpen(false, false);
                MacAlpha.Force(true);
                try
                {
                    Glass.Configure(10, false, 30);
                    using (var g = Graphics.FromImage(a)) card.PaintBackdrop(g, Point.Empty);
                    Glass.Configure(90, false, 30);
                    using (var g = Graphics.FromImage(b)) card.PaintBackdrop(g, Point.Empty);
                    Check("settings r3: cached alpha tint follows Glass", a.GetPixel(100,20).A != b.GetPixel(100,20).A, a.GetPixel(100,20).A + "/" + b.GetPixel(100,20).A);
                }
                finally { MacAlpha.Force(false); }
            }
        }
        finally { SettingsWindow.RenderMode = false; Glass.Configure(lv, follow, fr); }
    }
}
