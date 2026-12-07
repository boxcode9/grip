# Petal keyboard — Apple-style redesign (2026-12-04, v2 after an Apple-HIG review)

Mockup: `keyboard-apple.png` (source `keyboard-apple.html`, fonts: Inter).
- Top row: desktop px at size 1.0.
- Bottom row: 1920×1080 phone-stream frames.

The earlier high-contrast draft is `keyboard-mockup.png`, which this replaces.

## Look
- **Glass.** One recipe for the disc, both side panels and the text field:
  - Real frosted glass: a blurred snapshot of the desktop taken when the keyboard opens (blur 20, saturation ×1.3).
  - Grey tint `rgba(28,28,30,a)`, where a = 0.5 + 0.3 × the brightness behind, so it is darker over white windows.
  - 1.5 px rim with a brighter top-left, a faint top sheen, and soft shadows (disc 10/24/0.22, panels 6/14/0.18).
- **Colours.** Apple dark palette:
  - labels `#fff`, then 60% / 30%
  - petals `rgba(120,120,128,.32)`
  - caret `#0091ff`
- **Type.** Inter (free licence, the closest match to Apple's SF Pro, which can't be used on Windows):
  - petal letters 31 px Medium
  - typed text 28 px Regular
  - action words 20 px Medium
- **Petals.**
  - Straight edges with a constant 8 px gap and rounded corners.
  - Letters in a diamond 29 px from the petal centre, matching the face-button layout (Y top, B right, A bottom, X left).

## Focus (tvOS style)
- **Picked petal.** Turns opaque white with black letters, scales 1.1 on a spring (0.30 s, damping 0.8), nudges 4 px toward the stick, and gets a soft lift shadow.
- **Stick centred.** The hub becomes the white target, with drawn glyphs:
  - shift: outline = off, filled = on, filled with a bar = caps lock
  - a down chevron = close
  - a space bar
  - backspace
- **Button map.** The face-button letters (Y/B/A/X) show in the hub on first use only, then the hub stays empty glass.

## Side panels
- Left-hand buttons sit on the left (LT close, LB delete, View 123) and right-hand buttons on the right (RT talk, RB space, Start enter).
- Buttons are drawn as controller shapes (trigger, bumper, View, Menu), not text chips.
- Panels are centred on the disc, 20 px from it, with continuous ("squircle") corners.

## Text field
- A glass capsule the width of the disc plus panels' inner edges, 20 px under the disc.
- Long text fades out at the left instead of showing "…".

## Listening (RT held)
- A soft Siri-style colour glow around the disc that follows the mic level, with no hard line.
- The hub shows a live waveform, the petals fade to 30%, and the in-progress words show at 60% white.

## Motion
- Open: scale 0.94 → 1 with a fade, spring 0.40 s, damping 0.85; the panels follow 40 ms later.
- Close: 0.18 s.
- All motion is interruptible.

## Size
- Phone stream: 1.5. Tablet: about 1.2. Desk: unchanged.
- Chosen automatically when the keyboard opens on Rubylight's virtual display, anchored bottom-centre.

## Build notes (GDI+)
- **Glass:** snapshot plus stack blur at ¼ resolution when the keyboard opens. It can't be live: live glass needs a Windows.UI.Composition rewrite, and hiding the window from capture would also hide it from the stream.
- **Fonts:** Inter static TTFs loaded with `PrivateFontCollection`. This needs a one-time download of Inter (free licence, about 1–2 MB) into the Octo folder, so ask first.
- **Text:** AntiAlias (never ClearType); squircle paths with 60% smoothing; reuse `Theme.Spring`; Stopwatch timing.
- **Effort:** about 1.5–2 days of work in a normal project.
