# FischMacro

Purely external Roblox **Fisch** fishing macro for Windows x64 (WPF, `.NET Framework 4.8`). Works both as a **standalone app (`FischMacro.exe`)** and as a native **RoMulti Extension (`FischMacro-Extension-<version>.zip`)**.

> **External screen capture:** The app uses no DLL injection, Roblox memory access or D3D11 hooks. All detection uses fast screen pixel capture / Windows WinRT OCR and all input uses standard Win32 `SendInput`.

## Key Features

- **Kinetic-Energy Center-Lock Physics (`FishingTracker.cs`):**
  - Online asymmetric acceleration estimation (learns real rightward thrust and leftward gravity per rod and display resolution).
  - Pure box-inertia stopping curve + soft **Kinetic-Energy Speed Governor (`SpeedBrake`)** to keep the bar nimble on sudden Mythic/Exotic reversals without overshooting or slamming walls.
  - **Perfect-Catch Edge Shield (`EdgeSave`):** Projects 75ms ahead and drops artificial dwell to `0ms` when the fish threatens the bar edge, while maintaining calm human-like cadence when centered.
- **Dim-Proof, Aura-Proof & Slash-VFX-Proof Tracking:**
  - Filters vivid foreign-hue slash VFX (Rage/Peppermint **RED**, Piercing/Trident **DARK BLUE**, Spooky **GREEN**) and bridges slash gaps up to `42px`.
  - Self-calibrating per-column median contrast box tracks semi-transparent dimmed bars and 3-slash buff halos without `ArrowFallback` teleports.
  - Full support for **Hollow Dual-Edge** bars (e.g., `Astraeus Serenade` and single-color bordered bars) plus a dedicated gradient & slash-proof tracker for **`Onirifalx`**.
- **Auto-Cast Charge Meter, Catch Confirmation & Watchdog (`MacroEngine.cs`):**
  - Live cast charge meter reader (`CastMeter`), catch progress strip & banner OCR confirmation, brief-occlusion hold grace (`<36ms`), and no-bite recast watchdog.
- **Default UI + 80+ Built-In Custom UI Rods + Visibility Filter:**
  - Click **`Choose UIs...`** in **Quick Fish** to pick only the Custom UI rods you own/use (`Default UI` and `[Mine]` rods always remain visible; OCR/Color Lab automatically unhides matched rods).
  - Built-in Windows WinRT OCR (`Auto-Detect Rod (OCR)`) identifies your equipped rod from the Roblox hotbar.
- **Supercharged Color Lab (`F9`):**
  - Capture via **`Freeze & Crop (F9)`**, **`Snap Red Box`** (1-click capture of your `F8` Red Fish Box), **`Paste (Ctrl+V)`**, or **`Open PNG...`**.
  - Unquantized median RGB extraction, solid & hollow dual-edge detection, full-height + vertical-protrusion Fish Line detection, and an 11×11 magnifier screen eyedropper.
  - **Burst · Auto** samples the visible red box nine times. Five frames nominate colors and tolerances. Four separate frames check line position, bar geometry and movement. Keep the bar visible and moving. Use **Save New** for a separate copy or **Apply to Active** to replace active colors. An unverified burst cannot overwrite a profile.
  - Single images support manual editing and a dimmed preview. Only a moving burst can earn a green verification badge. Agreement measures visual consistency, not the probability of catching a fish.
- **Session statistics** reset at Start. English OCR confirms catches and supported loss messages. Each fight counts once. Timeouts, interruptions and unreadable results stay in Unknown. Rates include unknown fights in the denominator and can undercount successes. A gap is a tracking interruption of at least 85 ms while the bar appears present. Scan time measures work through the control decision, excluding display and game latency.
- **Clean Dark / Light WPF UI:** 3 focused tabs (**Quick Fish**, **Color Lab**, **Advanced**), toggleable **Live Monitor** and **Activity Log**, and full theme sync inside RoMulti.

## Usage

### Standalone
1. Download `FischMacro.exe` (or build from source with `build.ps1`).
2. Select your rod in **Quick Fish** (or use **Auto-Detect Rod (OCR)** / **Choose UIs...**).
3. Press **`F8`** to align the Red Fish Box over the Fisch fishing bar.
4. For custom colors, select **Color Lab → Burst · Auto** while the fish moves and the red box area remains unobstructed. Check the preview and save.
5. Focus Roblox and press **`F6`** to start/stop (`F12` emergency stop).

### As a RoMulti Extension
1. Open **RoMulti v1.5.0+** → **Extensions** tab → **+ Add**.
2. Paste `https://github.com/NoOnesZ/FischMacro` (or install `FischMacro-Extension-<version>.zip` locally via **Browse .zip...**).

## Build & Test from Source

Requires Windows with `.NET Framework 4.8` (`csc.exe` is built into Windows — no Visual Studio or SDK required):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Outputs generated in `build/`:
- `build\FischMacro.exe` — Standalone Windows x64 executable
- `build\FischMacro.dll` — RoMulti Extension assembly
- `build\FischMacro-Extension-<version>.zip` — Ready-to-install RoMulti Extension package
- Runs the automated tests and reports unavailable optional fixtures as skips (`FischMacroTests.exe`) with `/warn:4 /warnaserror`.

See [tests/VIDEO-REPLAY.md](tests/VIDEO-REPLAY.md) for optional 30fps video regression testing.
