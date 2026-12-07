<p align="center">
  <img src="docs/banner.png" alt="Grip: the gamepad and mouse buttons run the PC" width="100%">
</p>

<p align="center">
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-1B1B21?style=for-the-badge">
  <img alt=".NET Framework 4.8" src="https://img.shields.io/badge/.NET%20Framework-4.8-8B5CF6?style=for-the-badge">
  <img alt="C# 5, in-box compiler" src="https://img.shields.io/badge/C%23%205-in--box%20csc-1B1B21?style=for-the-badge">
  <img alt="No dependencies" src="https://img.shields.io/badge/dependencies-none-14B8A6?style=for-the-badge">
  <img alt="MIT license" src="https://img.shields.io/badge/license-MIT-1B1B21?style=for-the-badge">
  <img alt="Self-test" src="https://img.shields.io/badge/self--test-1222%20passing-4ADE80?style=for-the-badge">
</p>

<p align="center">
  <a href="#the-problem"><b>Why</b></a> &nbsp;·&nbsp;
  <a href="#what-grip-does"><b>What it does</b></a> &nbsp;·&nbsp;
  <a href="#get-it"><b>Get it</b></a> &nbsp;·&nbsp;
  <a href="#mouse-side-buttons"><b>Mouse buttons</b></a> &nbsp;·&nbsp;
  <a href="#gamepad-mouse"><b>Gamepad</b></a> &nbsp;·&nbsp;
  <a href="#on-screen-keyboard"><b>Keyboard</b></a> &nbsp;·&nbsp;
  <a href="#couch-mode-and-the-quick-menu"><b>Quick menu</b></a> &nbsp;·&nbsp;
  <a href="#build-it-yourself"><b>Build</b></a>
</p>

<br>

<h3 align="center">Run the whole PC from a controller on the couch,<br>and from two mouse buttons at the desk.</h3>

<p align="center">
  <img src="docs/screens/round9-dark.png" alt="The quick menu: eight glass beads round a centre, over a dark screen" width="44%">
  &nbsp;
  <img src="docs/screens/round9-page.png" alt="The same quick menu over a white document: the beads smoke so the symbols still read" width="44%">
  <br>
  <sub>The quick menu, drawn live in glass on the GPU. On a light page the beads smoke so it still reads.</sub>
</p>

## The problem

I play my PC games **streamed to an Android phone or tablet**, with the phone clipped into a GameSir X5s controller. At home that means the couch; away from home it's the same PC over the internet. I stream with [Rubylight](https://github.com/RamazanKara/Rubylight) on the PC and [Nightjar](https://github.com/RamazanKara/nightjar) on the phone, both free and open source. Nightjar also passes the phone's **microphone** through to the PC, which most streaming apps don't, so I can talk to the PC from the couch too. Streaming gets the games to me fine. Everything *around* the games didn't come along:

| On the couch, with only a controller | What Grip does about it |
|---|---|
| 🖱️ **No mouse.** The moment I leave a game, I'm stuck on a Windows desktop I can't point at. | The **left stick is the mouse**, the right stick scrolls, A and X click. It steps aside on its own in fullscreen games and video. |
| ⌨️ **No keyboard.** The Windows on-screen keyboard wants a mouse and a lot of patience. | **LT** opens a see-through keyboard made for sticks: point at a petal, press a face button for the letter. It never steals focus, so the text lands where you were typing. |
| 🎙️ **Typing is slow anyway.** I write mostly by voice, with the dictation app [Hex](https://github.com/anomalyco/hex). | **Hold RT and talk**: Hex types what you say into whatever is in front, keyboard open or not. |
| 🎤 **The PC's mic changes during a stream.** Nightjar brings the phone's mic in as the PC's microphone, and afterwards the PC is left on the wrong one. | Grip watches for the stream to end and **puts your real mic back** as the default. |
| 🧭 **Everyday things are buried in menus.** Screenshot, clip, mute, close a window, show the desktop… | **Hold View and flick the right stick**: a ring of eight actions, run when you let go. |
| 🛋️ **Getting into "couch mode" takes steps.** Open Playnite's TV mode, stop the PC from sleeping mid-stream. | **Double-tap the Xbox button**: Playnite Fullscreen comes up and the PC stays awake until you're done. |

And at the desk, the same habit of talking instead of typing ran into the mouse:

| At the desk, with a Keychron M6 mouse | What Grip does about it |
|---|---|
| 🗣️ I wanted **one side button to hold for dictation** and the other to **press Enter**, so I can talk to an AI (or anything) and send, hand on the mouse. | In **dictation mode**, Forward is hold-to-talk for Hex and Back is Enter (it waits for Hex to finish pasting). |
| 🎮 **Games need that same button for something else**: Lossless Scaling's on/off hotkey. Mouse profiles had to be swapped by hand, and the wrong one in the wrong app did damage. | Grip **switches by the app in front**: games get **scaling mode**, everything else dictation. Insert flips it; Ctrl+Shift+Insert saves it for that app. |

> [!TIP]
> **New to Hex?** [Hex](https://github.com/anomalyco/hex) is a free, open-source voice dictation app for Windows, macOS and Linux that runs on your own PC: hold a key, talk, and it types what you said into the app in front. Grip drives it from the mouse and the gamepad. Everything else in Grip works without it.

All of this used to be several small tools fighting over the tray, the mouse hook and the startup list. **Grip is one tray app, one exe, one settings file and one log**, with no installer and no dependencies.

## What Grip does

<table>
  <tr>
    <td width="33%" valign="top">
      <b>🖱️ Per-app side buttons</b><br>
      <sub>Forward holds to dictate with Hex in your apps and toggles Lossless Scaling in games. Rules per exe, flipped with Insert, saved with Ctrl+Shift+Insert.</sub>
    </td>
    <td width="33%" valign="top">
      <b>🎮 Gamepad mouse</b><br>
      <sub>Left stick points, right stick scrolls, A/X click, D-pad arrows. It steps aside in fullscreen games and video, and ignores pads that are being streamed in.</sub>
    </td>
    <td width="33%" valign="top">
      <b>⌨️ On-screen keyboard</b><br>
      <sub>Petals: see-through, never takes focus, and RT dictates straight into it.</sub>
    </td>
  </tr>
  <tr>
    <td valign="top">
      <b>🫧 Quick menu</b><br>
      <sub>Hold View, flick the right stick: screenshot, clip, Lossless Scaling, mute, close, desktop, switch window, couch mode.</sub>
    </td>
    <td valign="top">
      <b>🛋️ Couch mode</b><br>
      <sub>Double-tap the Xbox button: Playnite Fullscreen comes up and the PC stays awake until you're done.</sub>
    </td>
    <td valign="top">
      <b>🧰 Small tools</b><br>
      <sub>Keep the PC awake, mute every mic, a Lossless Scaling indicator, a ring that finds the pointer, the real mic put back after a stream.</sub>
    </td>
  </tr>
</table>

Menus, the keyboard and every overlay are drawn as **Liquid Glass on the GPU** (Direct3D 11: real refraction of what's behind, frost, a soft drop shadow), with a CPU fallback. Everything is adjustable in Settings, from how tinted the glass is to every button on the pad.

<p align="center">
  <img src="docs/screens/tray-menu-hero.png" alt="The tray menu: the mode for the app in front, Save, the everyday switches, More open" width="46%">
  &nbsp;
  <img src="docs/screens/keyboard-petals.png" alt="The Petals on-screen keyboard over a window" width="50%">
</p>

## Get it

1. Download **`Grip-<date>.zip`** from [Releases](../../releases/latest) and unzip it to a folder you'll keep, for example `C:\Tools\Grip`.
2. Run **`Grip.exe`**. Windows SmartScreen may warn because the exe isn't signed: *More info → Run anyway*, or [build it yourself](#build-it-yourself) from this source.
3. To start Grip with Windows, run `install.ps1` in that folder (no admin needed):

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1
   ```

   `install.ps1 -Remove` undoes it.

**Needs:** Windows 10 or 11, 64-bit. .NET Framework 4.8 is already part of Windows.

**Works with, if you have them** (none are required): [Hex](https://github.com/anomalyco/hex) for dictation, [Lossless Scaling](https://store.steampowered.com/app/993090/Lossless_Scaling/), [Playnite](https://playnite.link) for couch mode, and [Rubylight](https://github.com/RamazanKara/Rubylight) + [Nightjar](https://github.com/RamazanKara/nightjar) for streaming (any Moonlight-style host works too). Grip is tuned to my setup, so the tray's top line will point out the companions it can't find; Settings › General › *Apps Grip Uses* lists them. Every button and action can be changed in Settings to suit yours.

## Mouse side buttons

<p align="center">
  <img src="docs/modes.svg" alt="Dictation mode: Forward holds to talk to Hex, Back is Enter. Scaling mode: Forward is Ctrl+Alt+S, Back is Back. Insert or Left+Right click flips the mode; Ctrl+Shift+Insert keeps it for the app." width="100%">
</p>

| Input | Does |
|---|---|
| **Forward**, dictation mode | Hold to talk to **Hex**, release to paste. A tap shorter than 0.25 s cancels. **Double-tap** = hands-free: Hex keeps listening until the next press |
| **Back**, dictation mode | **Enter**. It waits until Hex has finished pasting first |
| **Forward**, scaling mode | **Ctrl+Alt+S** (Lossless Scaling on/off) |
| **Back**, scaling mode | Normal browser Back |
| **Insert** or **Left+Right click** | Switch the mode for the app in front. An app without a preset gets it back next time (**Auto**: also after a restart, in `kept-modes.txt`); in an app with a preset it's **For Now**: switching to another app and back brings the preset back |
| **Ctrl+Shift+Insert** | **Save**: this app always gets the mode showing (a preset in `grip.ini`). Press it again within 5 s, or click *Undo Save*, to put back what it had |
| Tray icon | The Grip logo with a mode dot: violet = dictation, amber = scaling, grey and dimmed = paused. A red dot means an error keeps repeating (see the tray menu's top line and `log.txt`). Left-click shows a card with the mode, the app and a **Save** button; right-click opens the menu. Hover for a one-line summary |

Default rules: `claude.exe` gets dictation; anything run from a game library folder gets scaling (`steamapps\common`, Epic Games but not its launcher, GOG Galaxy\Games, EA Games, Ubisoft games, `XboxGames`); everything else gets dictation.

> [!NOTE]
> The mouse itself stays on **Profile 3** in the Keychron app, with every button at its default. Profiles 1 and 2 are kept but unused: on Profile 1 the Forward button sends Ctrl+Win from the firmware and skips Grip's per-app rules.

## Gamepad mouse

<p align="center">
  <img src="docs/gamepad.svg" alt="Gamepad map: left stick pointer, right stick scroll, A left click, X right click, B Esc, Y play/pause, LT on-screen keyboard, RT talk to Hex, LB/RB browser back/forward, D-pad arrow keys, View+Start pad mouse on/off, Guide layer for volume, tracks and couch mode" width="100%">
</p>

- **View + Start** together turn the pad mouse on and off, also in games. The popups show the two buttons as symbols. **Ctrl+Alt+G** does the same from the keyboard.
- **Auto-pause:** the pad mouse steps aside in fullscreen apps (games, video) and in Playnite Fullscreen, and the tray's pad dot turns grey. View + Start overrides that for the app in front, for now (until you switch apps).
- **Ignored pads:** by default `045E:028E` (Xbox 360 type, which is what streamed and virtual pads usually show up as), so a pad streamed from a phone doesn't move the PC mouse. Clear *Ignore these pads* in Settings → Gamepad → *When to pause* to use them.
- **Turn off once:** Windows *Settings → Gaming → Xbox Game Bar → "Open Xbox Game Bar using this button on a controller"*, or the Guide button opens Game Bar. The tray menu shows a ⚠ line while it's still on.

<details>
<summary><b>Full map, including the Guide layer</b></summary>

| Pad | Does (default; change any of it in Settings) |
|---|---|
| **View + Start** together | Pad mouse **on/off**. In a fullscreen app it overrides the auto-pause for that app, for now (until you switch apps) |
| Left stick | Pointer. Accelerates; holding it at the edge speeds up further. The real mouse keeps working at the same time |
| Right stick | Scroll, both directions |
| A / X | Left click (hold to drag) / right click |
| B | Esc |
| Y | Play / pause |
| LB / RB | Browser back / forward |
| **LT** | **On-screen keyboard**. LT again closes it |
| **RT** (hold) | **Talk to Hex**, which types what you say. Works with the keyboard open too |
| D-pad | Arrow keys (hold to repeat) |
| L3 / R3 | Nothing. Left free because stick clicks wear out |
| View / Start alone | Task View / Start menu, on release. **Hold View** = quick menu |
| Double-tap Guide | Couch mode on/off |
| Guide + D-pad ↑ / ↓ | Volume up / down (hold to repeat) |
| Guide + D-pad ← / → | Previous / next track |
| Guide + LB / RB | Move the window to the other screen |
| Guide + Start | Settings window |
| Guide + X / Y / A / B | Free. Precision, maximize, display mode and pad-off can be picked in Settings |

</details>

## On-screen keyboard

<table>
  <tr>
    <td align="center" width="50%"><img src="docs/screens/keyboard-petals.png" alt="Petals keyboard" width="100%"><br><b>Petals</b><br><sub>Point the stick at a petal, press the face button for the letter</sub></td>
  </tr>
</table>

- **LT** opens and closes it (B closes it too). It never takes focus, so the text lands in the app in front, and it's see-through.
- **RT held = talk to Hex**, which types what you say straight into that app.
- **View** = Shift (capitals and symbols), **Start** = Enter. Both act on release, so View + Start still turns the pad mouse off safely.
- The size follows the screen's own scaling, times *Overlay size* in Settings. (The Spiral and QWERTY styles were retired; an `grip.ini` that still names one opens Petals.)

## Couch mode and the quick menu

<table>
  <tr>
    <td align="center" width="55%"><img src="docs/screens/round9-page-pick.png" alt="Quick menu with Mute mic picked: its bead swells and the centre names it" width="100%"><br><sub>Hold View, point the right stick, let go to run</sub></td>
    <td align="center" width="45%"><img src="docs/screens/pointer-ring.png" alt="Find-my-pointer ring" width="70%"><br><sub>Find my pointer: a ring shrinks onto it when the pad wakes</sub></td>
  </tr>
</table>

| What | How |
|---|---|
| **Quick menu** | **Hold View** (about 0.35 s), point the **right stick** at a slot, let go of View to run it. A quick View press is still Task View. Default slots, clockwise from the top: Screenshot, Record clip, Lossless Scaling, Mute mics, Close window, Show desktop, Switch window, Couch mode |
| **Couch mode** | **Double-tap Guide**, the quick menu, or the tray. It starts or focuses Playnite Fullscreen and keeps the PC awake; doing it again closes Playnite Fullscreen. Quit Playnite yourself and couch mode turns off on its own |
| **Keep the PC awake** | A tray switch, saved as `[general] keep_awake`. Replaces PowerToys Awake. It stops Windows sleeping; for your own scripts (an idle auto-shutdown, say) Grip also publishes it as `HKCU\Software\Grip` `KeepAwake` = 1 while it holds (couch mode too) and 0 otherwise. Check that `Grip.exe` is running as well |
| **Mute all mics** | Tray, quick menu, or the optional hotkey `[general] mute_key`. Mutes every active microphone, or unmutes them all if they're already muted |
| **Lossless Scaling indicator** | The tray header and tooltip show "LS on", with a short popup when it changes |

Task Manager isn't a quick-menu slot: it runs as admin, so Windows blocks the pad's keys and clicks in it. *Show desktop* asks Explorer directly instead of pressing Win+D, so it works with an admin window in front too.

## Tray menu

Short labels, no hints: the modes for the app in front, then the everyday switches. Every shortcut is listed in Settings › General › Shortcuts.

<table>
  <tr>
    <td align="center"><img src="docs/screens/tray-menu.png" alt="Tray menu" width="100%"></td>
    <td align="center"><img src="docs/screens/tray-menu-warn.png" alt="Tray menu with a warning line" width="100%"></td>
  </tr>
</table>

- **Dictation** / **Scaling**: the mode for the app in front (Auto for an app without a preset), then **Save** (always this mode here) or, for 5 s after saving, **Undo Save**
- **Pad Mouse**, **Couch Mode**, **Keep Awake**, **Mute Mics**
- **One red line on top**, only when something is wrong: *Errors Repeating* (opens the log, clears the dot), else an app Grip needs is missing (Hex, Playnite Fullscreen, Rubylight's stream files, the after-stream mic, Lossless Scaling), else one of your own `[status]` checks is down. **Game Bar Takes Guide** and **Buttons Paused** show only while they are true. Settings › General › *Apps Grip Uses* lists every check
- **Settings**, **More ›** (Edit Config, Open Log), **Exit**

## Settings

<table>
  <tr>
    <td align="center" width="50%"><img src="docs/screens/settings-mouse.png" alt="Settings, Mouse buttons page" width="100%"></td>
    <td align="center" width="50%"><img src="docs/screens/settings-general.png" alt="Settings, General page with the Glass and Frost sliders" width="100%"></td>
  </tr>
</table>

**Tray → Settings…**, Guide + Start on the pad, or `Grip.exe --settings`. Four pages as tabs in the top bar (*Mouse Buttons*, *Gamepad*, *Pad Buttons*, *General*), each a stack of groups you can fold away; Grip remembers which are open. **Mouse Buttons** has the presets, the *Auto* list (save one as a preset, or forget it) and *Pause Side Buttons*; **General** starts with every shortcut and the apps Grip uses. **General › Appearance** sets the Liquid Glass look of the menus, keyboards and overlays: **Glass** (clear to tinted), **Frost** (sharp to frosted, or Auto) and whether to follow Windows' transparency setting. Every mapping is a dropdown: pick a preset or type your own, such as `tap Ctrl+Shift+T`. **Save** writes only what changed, keeps the file's comments, and applies within a second. A bad value takes you straight to its row.

<details>
<summary><b>grip.ini by hand</b></summary>

`grip.ini` sits next to the exe and hot-reloads. An inline comment needs a space before the `;`.

- **`[modes]`**: the action for each side button in each mode: `hex-hold`, `tap <keys>`, `hold <keys>`, `native` (the normal button), `none`.
- **`[apps]`**: `exe name = mode`. `@games` covers the game folders and `*` everything else.
- **`[games]`**: the folders that count as games, separated with `|`.
- **`[gamepad]`**: speed, acceleration, deadzone, scroll, auto-pause lists, ignored pads, rumble, hotkey.
- **`[gamepad.map]`**: what each pad control does: `left-click`, `right-click`, `middle-click`, `tap <keys>`, `hold <keys>`, `repeat <keys>`, `keyboard`, `precision`, `hex-hold`, `flip-mode`, `save-mode`, `settings`, `maximize`, `display-cycle`, `pad-off`, `toggle`, `none`. `guide+<control>` keys make the Guide layer; `guide+double` is a double-tap of Guide.
- **`[quickmenu]`**: eight slots, each `label | action`.
- **`[general]`**: hotkeys, the click chord, the Hex cancel threshold, keep awake, overlay size, the mute hotkey. `debug = on` logs every side-button press and app switch: the first thing to turn on when a button "does nothing".
- **`[status]`**: optional extra tray status lines (empty by default).

</details>

## How it works

```mermaid
flowchart LR
  subgraph IN[Input]
    M[Keychron side buttons<br/>low-level mouse hook]
    P[Gamepad<br/>XInput]
    F[App in front<br/>WinEvent hook]
  end
  F --> R{Per-app rules<br/>apps and games}
  M --> R
  R -- dictation --> D[Hex hold-to-talk<br/>Enter]
  R -- scaling --> S[Ctrl+Alt+S<br/>Back]
  P --> PM[Pad mouse<br/>pointer, scroll, clicks]
  P --> KB[On-screen keyboard]
  P --> QG[Guide layer<br/>quick menu, couch mode]
  D & S & PM & KB & QG --> OUT[SendInput]
  INI[(grip.ini)] -. hot reload .-> R
  INI -. hot reload .-> PM
```

- `src\Core\` holds the shared services: hooks, input injection, XInput, Core Audio for the mics, the Hex CLI, the ini reader/writer, the theme.
- `src\Modules\` holds the features: side buttons and rules, the gamepad and its overlays, couch mode, status checks, the Settings window and the tray menu.
- Every window, menu, overlay and tray icon is drawn by Grip itself from one set of design tokens (`src\Core\Theme.cs`).

## Build it yourself

No SDK, no NuGet, nothing to install. From the repo folder:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

It uses the in-box .NET Framework 4.8 `csc.exe`, so C# 5 syntax only. `build.ps1 -Out Grip.new.exe` builds a new copy under another name. `Grip.new.exe --swap-in <the live folder>` swaps it in: it files the live `Grip.exe` + `Grip.exe.config` under `builds\`, quits Grip, copies itself in and starts the **Grip** task. `Grip.exe --rollback` goes back to the build before it. `builds\` keeps the last 3 builds that were swapped out.

| Command | What |
|---|---|
| `Grip.exe` | The app. `--quiet` starts without the hello popup |
| `Grip.exe --quit` / `--restart` | Stop or restart the running copy |
| `Grip.new.exe --swap-in <folder>` | Make this build the live one (the old pair goes to `builds\`) |
| `Grip.exe --rollback` | Quit, put the previous build back (exe + config together), start the task again. The build it replaces is kept as `builds\…-rolledback` |
| `Grip.exe --settings` | The Settings window on its own |
| `Grip.exe --selftest` | Offline checks of rules, keys, ini editing and the pad maps, written to `selftest.txt`. `build.ps1 -Badge` runs it and puts the pass count in the badge at the top of this page |
| `Grip.exe --integrations [file]` | Writes the tray's integration lines for this PC to a text file. No window |
| `Grip.exe --render <folder>` | Draws the Settings pages, tray menu, keyboards, quick menu and tray icons to PNGs. `python docs\make-screens.py` turns them into the screenshots on this page |

**How it starts:** the Task Scheduler task **Grip** runs it at logon (+15 s), on every unlock, and every 5 minutes if it isn't running; `install.ps1` creates it, plus a Start menu shortcut. Only one copy runs.

<details>
<summary><b>Files</b></summary>

| File | What |
|---|---|
| `Grip.exe` | The app (built, not in git) |
| `grip.ini` | Settings, created with defaults on first run (not in git: it's per machine) |
| `log.txt` | Starts, mode changes, Hex calls, errors. Rotates at 1 MB into `log.old.txt` |
| `builds\` | The last 3 builds that were swapped out, for `--rollback` (not in git) |
| `src\` | Source |
| `brand\` | The logo; `build.ps1` needs `brand\grip.ico` |
| `docs\` | The graphics and screenshots on this page |
| `install.ps1` | Registers the **Grip** scheduled task and a Start menu shortcut for this folder (`-Remove` undoes it) |
| `design\` | The HTML mockups each round was built from |

</details>

## Limits

- Injected keys can't reach an **admin window** in front, such as Task Manager (Windows UIPI). The side buttons and the pad do nothing there.
- If Grip isn't running, the side buttons are plain Back/Forward.
- If Hex isn't running, Forward starts it ("Starting Hex") and that press is lost: hold it again once Hex is up. Grip finds Hex through its Start menu shortcut or install folder. If it can't, the popup says "Hex Not Running" and the tray's Status line for Hex turns red. If Hex refuses the CLI call, Grip holds Ctrl+Win (Hex's own hotkey) instead.
- A mode named `off` in `grip.ini` shows as **Pass-through**: Grip still applies it, and with both buttons `native` they do what the mouse sends.

## Formerly Octo

Grip was called **Octo** until December 2026. On its first start Grip.exe moves an Octo install over by itself: `octo.ini` becomes `grip.ini`, the **Octo** scheduled task and Start menu shortcut become **Grip**, and the settings under `HKCU\Software\Octo` are copied to `HKCU\Software\Grip`. Unzip the new release over the old folder, run `Grip.exe`, and delete the old `Octo.exe` if it's still there.

## License

[MIT](LICENSE). Use it, change it, share it.
