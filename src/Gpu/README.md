# Grip GPU glass (`src\Gpu`)

Liquid Glass drawn on the graphics card: Direct3D 11 + DirectComposition through raw COM vtable calls
(no new DLLs, no NuGet; HLSL is embedded in the exe and compiled at run time with the in-box
`d3dcompiler_47`, bytecode cached under `%LOCALAPPDATA%\Grip\shader-cache`).

There are two ways glass reaches the screen, and the engine has one path for each.

## 1. Static pieces (menus, Settings, tray card, everything that calls `Glass.Liquid`)

Nothing changes for callers. `LiquidEngine.Build` still makes the shape on the CPU (coverage mask, exact
distance transform, smoothed distance, all cached per shape) and still owns the piece cache; when the GPU
is usable it hands the per-pixel work to `GpuGlass.Build` (`piece.hlsl`) and gets a bitmap back. So a GPU
piece has **exactly** the software piece's outline and alpha; only the light is new: Snell bend with
dispersion, Fresnel rim, the specular band, and a per-pixel adaptive tint that swings around the alpha the
caller chose. Solid glass (no backdrop, or Windows transparency off) stays on the CPU.

Cost on an RTX 4070: a 300 x 400 menu body rebuilt over a new snapshot 5.3 ms -> 1.8 ms.

## 2. Live overlays (keyboards, HUD, quick menu, pointer ring, tray tip)

The overlay keeps its own window and logic. It describes each frame as a list of shapes and lets the
render thread draw it through a swap chain bound to that same window.

```csharp
// a LayeredOverlay: SetGpuWindow(true) while hidden (the window gets WS_EX_NOREDIRECTIONBITMAP and its
// GpuOverlay); `Gpu` is the link, OnGpuTick / OnGpuFailed the two messages below
var gpu = Gpu;
var frame = new GpuFrame();

// when it opens
gpu.SetBackdrop(pixelsBehindTheWindow);     // a grab taken while it was hidden (int[] BGRA, w * h)
gpu.Show(width, height, left, top, live);   // window pixels; live = follow the window behind (WGC)

// every tick
frame.Clear();
frame.K = k;
frame.Base(GpuShape.Squircled(card, 26 * k).Glass(14 * k, 10 * k));   // glass bodies
frame.Fill(GpuShape.Rounded(key, 12 * k).Glass(5 * k, 3 * k));        // glass on glass (key caps)
frame.Lens(GpuShape.Circle(x, y, r));                                 // clear selection lens
frame.Animating = stillMoving;
gpu.SetInk(bits, stride, width, height);    // text / icons drawn with GDI+ as before (only when they change)
gpu.SetInkLens(bits, stride, rect);         // optional: the ink a lens shows instead (already magnified)
gpu.Submit(frame);                          // copies; returns at once; the ink goes with this frame

// WndProc: GpuOverlay.WM_TICK   -> step springs, fill the frame, Submit (the display's rate, not a timer)
//          GpuOverlay.WM_FAILED -> this overlay goes back to its CPU drawing
gpu.Hide();                                 // closes: stops drawing, frees textures
```

| Type | Role |
|---|---|
| `GpuShape` | one shape: `Rounded`, `Squircled`, `Capsule`, `Circle`, `RingOf`, `SectorOf`; fields for bezel / refraction, `Merge` (fuses with shapes added before it), `Presence` (buds in), `Role` (0 resting light .. 1 active light), `Lift`, own tint, lens magnification, `ShowFills` (a lens that keeps the key caps under it) |
| `GpuFrame` | a frame: three layers (`Base`, `Fill`, `Lens`, 72 shapes in all), opacity, `Materialise` (0 = flat and clear .. 1 = full glass), scale about an anchor, the active light, a press bloom, ink switches. Reused every tick, no allocation |
| `GpuOverlay` | the window binding: swap chain + DirectComposition target, staged backdrop / ink / frame, `Snapshot()` for tests |
| `GpuCanvas` | the textures of one surface (sharp backdrop -> 1/2 -> 1/4 -> Gaussian blur -> smoothed luminance, ink) and `Offscreen(...)` rendering to a bitmap for previews and tests |
| `GpuShapeScene` | `shapes.hlsl` + its constants; `BlurPx(frost, k)` |
| `GpuGlass` | the static-piece path above |
| `GpuHost` | the one device, the lock, the render thread, device loss, fallback |
| `GpuDevice` | D3D11 device, shader cache, textures, the shared passes |
| `GpuCapture` | Windows.Graphics.Capture of the window under an overlay (live backdrop; `[general] glass_live = off` turns it off) |
| `KeyboardExt.cs` | the three keyboards as a frame + two ink layers (`PetalArt.GpuShapes`, `DrawInk`, `DrawInkLens`, `KbGpu`) |
| `GpuCom`, `GpuWin` | COM vtable interop and Win32 |

## Rules

- **One lock**: `GpuHost.Sync` guards the immediate context. The render thread takes it once per frame,
  the UI thread takes it to build a static piece. Never call WinForms or wait on another thread while
  holding it. `GpuOverlay`'s own small gate (staged state) is only ever taken inside it, never around it.
- **Never wait for the compiler**: `GpuHost.Ready` is false while shaders compile in the background
  (resident app); callers draw on the CPU until `Glass.Changed` says the GPU look is ready. Tools and
  tests wait instead (`GpuHost.Background` is false), so their output is deterministic.
- **Fallback is the same code as before**: `[general] gpu = off`, no hardware GPU (RDP's basic driver,
  WARP), three device losses within a minute, or a failed overlay all lead to the CPU engine.
- **A failed overlay link is not a lost show**: `WM_FAILED` -> `OnGpuFailed` shows the same thing again
  drawn by the CPU (keyboard, quick menu, status capsule; the 0.4 s ring just ends). That window then
  stays on the CPU for a minute (`LayeredOverlay.GpuRetryMs`), for good after three failures. "No
  device" (`gpu = off` at run time, a device still coming back) is no failure of the window
  (`GpuOverlay.NoDevice`) and is not counted.
- **The switch at run time**: `GpuHost.Configure` tears down or warms up, wakes the render thread (what
  is on screen goes to the CPU at once) and calls `Glass.Refresh` so every surface redraws with the
  other engine. `--settings` (the window alone) reads `gpu` / `glass_live` itself and follows a save.
- **Device loss**: any `GpuFailure.DeviceLost` (or a non-zero removed reason) tears everything down in
  `GpuHost.TearDown`; overlays keep their staged backdrop and ink and redraw on the new device; static
  pieces just rebuild. `GpuHost.LastTeardownRefs` must be 0 (self-test). If the new device cannot be
  made right away (driver update, GPU reset) it is tried again up to 5 times, 1.5 s x the try apart
  (`GpuHost.Rebuilding`), with the CPU engine meanwhile; only a failure with no loss before it is final.
- **A show never draws the show before it**: `GpuOverlay.Hide` blanks the swap chain and frees the
  textures; a `Show` right behind it draws nothing until its own first `Submit` (`awaitFrame`).
- **Shader cache**: a cache file is used only if it is a whole DXBC container (magic + its own stated
  length); it is written beside itself and renamed, so a crash or a second Grip never leaves half a file.
- **Idle = no drawing**: the render thread blocks on an event unless an overlay is animating; a frame
  that did not change is not drawn again. No timers. One exception: while a keyboard with live glass
  is up, the thread keeps ticking at the display's rate to poll the capture (no draw, no present,
  microseconds a tick, when nothing behind it changed).
- **No per-frame allocation** on the frame path (`GpuFrame` fill, `Submit`, `GpuCanvas.Render`); the
  self-test runs 300 frames and checks the GC did not move.
- **Stream-safe**: no `WDA_EXCLUDEFROMCAPTURE`, so Rubylight still captures the overlays.
- Frost: `Glass.Frost` (0..1; follows `Glass.Level` on Auto) drives the blur everywhere: the CPU
  snapshot blur (`Glass.BlurScale`) and the live chain (`GpuShapeScene.BlurPx`).

## The keyboard (`KeyboardExt.cs`, `KeyboardOverlay`)

`KeyboardOverlay` picks its drawing each time it opens: GPU when `GpuHost.Ready` and glass is not solid,
else the CPU keyboard exactly as before (`gpu = off`, Reduce Transparency, shaders still compiling, three
failed GPU links). State, springs, placement, move mode, hints and the echo are shared; only the last step
differs: `Frame` (GDI+ canvas + UpdateLayeredWindow) or `FrameGpu` (`KbGpu.Update` -> `Submit`).

- Glass = shapes: disc, side panels, field as `Base`; resting petals and the hub well as `Fill`; the
  picked petal (`PickSector`, the CPU keyboard's FocusMatrix as a sector) and the hub lens as `Lens`.
  (Spiral and QWERTY, with their lenses, key caps and lit Shift row, were retired 12-06, #15.)
- Text = ink, drawn by PetalArt's own GDI+ code into two bitmaps: base (letters at rest, panel rows, field,
  hints, listening glow) and lens (every petal's letters already magnified, hub glyphs). They are redrawn
  only when what they show changes (`KbGpu.Ink`): a popping petal costs no GDI+ at all.
- Motion: while anything moves the frame says `Animating`, the render thread posts `WM_TICK` after each
  present and `OnGpuTick` steps the springs: the display's rate. The 15 ms timer drops to 50 ms (caret
  blink, hesitation hint); the pad thread wakes the window when it changes the view (`Kick`).
- A typed key blooms where it was typed (`PressPoint`) and dips its lens; the light leans to the picked
  petal (`LightFor`), never from below.
- Move mode draws solid glass (`GpuFrame.Solid`); the drop takes a new snapshot.

## The short-lived overlays (`OverlayExt.cs`)

Same recipe as the keyboards, through `LayeredOverlay`'s GPU window mode (`SetGpuWindow(WantGpuWindow())`
while hidden, `GpuShow`, `GpuHide`, `Kick`, `OnGpuTick`, `OnGpuFailed`; `ForceCpu` / `TestHidden` for tests):

- **Quick menu** (`QuickMenuOverlay.FrameGpu`, `QuickGpu`): disc `Base`, centre well `Fill`, the lens a
  `Lens` circle at the spring's angle with a tail circle fused to it while it glides (`QuickMotion.Trail`):
  a drop of glass that stretches along the ring and rounds off when it lands. Ink: slots + centre (base),
  every slot magnified and white (lens). A glide redraws no ink and builds no CPU glass at all.
  A slot runs through `HideNow` (the menu must not be in a screenshot), so there is no bloom on release.
- **Status capsule** (`HudWindow.PresentGpu` / `FrameGpu`: the popup `Osd` and the tray hover card):
  capsule `Base` + chip `Fill`, content as ink (`HudArt.Draw(..., glass: false)`); the spring is the
  frame's scale about the same anchor, the fade its opacity + materialise.
- **Pointer ring** (`PointerRing.FrameGpu`): one `RingOf` annulus whose radius and band follow the same
  pulse curves; real refraction every frame instead of two cross-faded sprites.

All three take a plain snapshot of what is behind them when they show (they live under two seconds).

## What the real screen showed (`--gpulive`, 12-05)

`--gpulive <dir> [idle seconds] [still]` shows the GPU keyboard for about 2 s (petals, a key, another
petal; until 12-06 also QWERTY and spiral), only after that many seconds without input (120 unless told), gone at the first
input; it writes grabs and `gpulive.txt`. Seen on the RTX 4070, 1080x1920 second screen:

- The DirectComposition + layered + click-through window works: glass, lenses and text are on
  screen, the window in front keeps the focus, 0.3 ms a frame.
- The live backdrop (Windows.Graphics.Capture of the window behind) works: 150 frames in 4 s.
- **A GPU window is in a plain screen grab** (the layered CPU windows are not). So a snapshot taken
  while an overlay is up would hold the overlay's own glass. `LayeredOverlay.GpuBehind` /
  `GpuBackdrop` take the part of a new grab that the window covers from the backdrop it already has
  (`BackdropPatch`); callers grab BEFORE they move the window. The keyboard takes its whole work area
  when a move starts and cuts the drop's glass out of that. No hiding, no `WDA_EXCLUDEFROMCAPTURE`
  (the stream must keep the overlay). `src\SelfTestGpuBackdrop.cs` tests it with a pretend screen.
- **The live capture took about a second to start the first time and held up the first picture.**
  It now starts after the show's first picture, once the open animation is through (or 0.6 s in);
  the resident app loads the capture classes on the warm-up thread. `GpuOverlay.FirstFrameMs` /
  `LiveStartMs` report both. After the fix: first picture 33-49 ms after the show, capture start
  73-78 ms, and the still-snapshot run (`still`) shows no keyboard in its own glass after a style switch.

Limits of the live backdrop, by design:

- It copies ONE window: the top-level window under the keyboard's centre. A window floating above that
  one (picture-in-picture, another always-on-top tool) shows in the glass as it was at the open, not live.
- It never captures a window of Grip itself (Settings): the snapshot stands in
  (`GpuWindowCapture.Ours`; the two threads could wait on each other otherwise).
- It needs the capture border (the yellow frame) turned off. Where Windows cannot do that
  (`IGraphicsCaptureSession3` missing or refusing), live glass is off for good and the snapshot is used
  (`GpuWindowCapture.BorderStuck`); `gpulive.txt` says which.
- A window whose capture will not start is not tried again while it stays behind the keyboard.

## Menus and Settings (`MenuExt.cs`)

The tray menu, Settings pop-ups, the sidebar, cards and sheets are static pieces: they call
`Glass.Liquid`, which section 1 already routes to the GPU. Same outline and alpha as the software
piece, pixel for pixel (the menu's window region and its shadow's corner pixels are unchanged); the
light is per pixel, so a panel over a half-bright screen is a little darker over the bright half.
Open time (`--menutest`, RTX 4070, tray menu 307x294): 23-24 ms on the GPU, 26 ms with `cpu`.
Menus have no open motion: a ToolStrip repaints per item, and re-rendering its background while it
fades risks flicker for no gain at 24 ms.

Settings > General:
- **Frost** (`MacFrostPicker`): an `Auto` chip + a Sharp .. Frosted slider under Glass. Auto (default)
  follows the Glass level; moving the slider takes over; the chip gives it back. Saved as
  `[general] frost = auto | 0..100`, previewed live with Glass (`ApplyLiveGlass` passes all three values
  to `Glass.Configure`; `GlassPreviewActive` / `RestoreGlass` know about frost). Menus keep at least 8 px of
  blur behind their rows whatever Frost says (`TrayMenu.TextBlur`).
- **Advanced**: `GPU glass` (`[general] gpu`, "Off uses the software renderer") and `Live glass`
  (`[general] glass_live`). Both apply when saved (the app's ini hot-reload).

## Previews and checks

`Grip.new.exe --gpurender <dir>` writes `gpu-vs-cpu-*.png` (the same pieces from both engines),
`gpu-shapes-*.png` (every shape kind, resting vs active light, fills, a lens, a press bloom, at glass
0 / 35 / 100, frost 0 / 100, and half-open) and `gpu-timing.txt`. `--render` includes them.
`--selftest` covers availability, GPU vs CPU pieces, frost, device loss, leaks, allocations and a live
overlay on a window that is never shown (`src\SelfTestGpu.cs`), and the keyboards (`src\SelfTestGpuKb.cs`).
`gpu-kb-*.png`: the three keyboards drawn by the GPU, every state, 1x and 1.5x, glass 0 / 35 / 100;
`gpu-kb-frame-cost.txt` (also `--kbcost`): what a frame costs the UI thread and the GPU.
`--uirender <dir> [cpu]`: only the menu and Settings pictures of `--render` (25 s): `menu-*.png`,
`menu-tray-frost-*.png` (glass 0 / 35 / 100 x frost auto / 0 / 100), `settings-lg-*-frost-*.png`,
`settings-lg-*-advanced.png`; `cpu` = the same from the software renderer, to compare.
`--menutest <file> [cpu]`: menu open times, GPU or software (`src\SelfTestGpuMenus.cs` tests C4).
`gpu-quick-*.png`, `gpu-hud-*.png`, `gpu-ring-*.png`: the quick menu (empty, aimed, gliding, opening), the
status capsule and the pointer ring's pulse (`src\SelfTestGpuOverlays.cs` tests them).
`--gpulive <dir>`: ~4 s proof run of the GPU keyboard on the real screen, refused unless the PC has had
no keyboard / mouse input for 2 minutes (and hidden at once on input): is the DirectComposition window
on screen, is it left out of a plain screen grab, does the live backdrop run. Screenshots stay local.
`src\SelfTestGpuQa.cs`: what the C5 review found (a show right behind a hide, failed links, a device slow
to come back, a damaged cache file, ink for a new link, the switch at run time).
