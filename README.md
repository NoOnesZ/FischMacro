# FischMacro

Purely external Roblox **Fisch** fishing macro for Windows x64 (WPF, `.NET Framework 4.8`). Works both as a **standalone app (`FischMacro.exe`)** and as a native **RoMulti Extension (`FischMacro-Extension-<version>.zip`)**.

> **External screen capture:** The app uses no DLL injection, Roblox memory access or D3D11 hooks. All detection uses fast screen pixel capture / Windows WinRT OCR and all input uses standard Win32 `SendInput`.

## Key Features

- **Kinetic-Energy Center-Lock Physics (`FishingTracker.cs`):**
  - Online asymmetric acceleration estimation (learns real rightward thrust and leftward gravity per rod and display resolution).
  - Pure box-inertia stopping curve + soft **Kinetic-Energy Speed Governor (`SpeedBrake`)** to keep the bar nimble on sudden Mythic/Exotic reversals without overshooting or slamming walls.
  - **Pure `v1.0.9` PD & Perfect-Catch Edge Shield (`EdgeSave`):** Uses learned asymmetric acceleration and predictive braking without overriding your tuned `Kp`/`Kd` on narrow or boss-shrunk bars; drops artificial dwell to `0ms` when the fish moves away near the bar edge, and keeps a calm human-like cadence when centered.
- **Off-Target Dim-Proof, Boss-Gimmick-Proof & Slash-VFX-Proof Tracking:**
  - Keeps `Default UI` locked directly through off-target dimming down to `0.42x` brightness and bridges translucent water/biome track bleed without losing strict IDLE cold-start immunity.
  - Handles Apex/Boss bar color overrides (cyan, green, gold, tan, purple, ice blue, and Dreadfin black), dynamic boss bar shrinks up to `-70%`, and grants a `5.5s` stagger/freeze liveness grace (Elder Mossjaw / Frostwyrm / Kraken) once active fight motion is confirmed.
  - Filters vivid foreign-hue slash VFX (Rage/Peppermint **RED**, Piercing/Trident **DARK BLUE**, Spooky **GREEN**) and bridges slash gaps up to `42px`.
  - Self-calibrating per-column median contrast box tracks semi-transparent dimmed bars and 3-slash buff halos without `ArrowFallback` teleports.
  - Full support for **Hollow Dual-Edge** bars (e.g., `Astraeus Serenade` and single-color bordered bars) plus a dedicated gradient & slash-proof tracker for **`Onirifalx`**.
- **Auto-Cast Charge Meter, Bar-Clear Recast & Camera/Rod Safeguards (`MacroEngine.cs`):**
  - Live cast charge meter reader (`CastMeter`), instant bar-clear recast (`IsBarPresent`), color-agnostic catch progress strip, brief-occlusion hold grace (`<36ms`), causal static-scene liveness guard, and no-bite recast watchdog.
  - **Camera & Session Safeguards (Optional, Tab 3 `Advanced`):**
    - **Auto Zoom-In (1 Step Before FPP):** Optional startup & recovery zoom using Roblox's `I` / `O` keys (configurable `O` steps, default `1`, plus live `Test Zoom` button) so other players' avatars and environment VFX stay out of the bar.
    - **Safe Rod Re-Equip Safeguard (Nuke / Stuck Recovery):** Automatically re-equips your configured `RodHotbarSlot` (`1–9`, default `1`) after repeated failed casts (~18–25s, e.g. post-Nuke unequip) with anti-flip-flop cadence — never presses hardcoded Slot `2`.
- **Default UI + 80+ Built-In Custom UI Rods + Portable JSON Catalog:**
  - Starts clean on fresh installs with **`Default UI`** only so new players aren't overwhelmed; click **`+ Add Rods...`** in **Quick Fish** to pick any of the 80+ built-in Custom UI rods you own (`Default UI` and `[Mine]` rods always remain visible; OCR/Color Lab automatically unhides matched rods).
  - Built-in Windows WinRT OCR (`Auto-Detect Rod (OCR)`) identifies your equipped rod from the Roblox hotbar.
  - Shared catalog automatically exported to [`data/rod_catalog.json`](data/rod_catalog.json) on build for cross-platform/mobile sync.
- **Supercharged Color Lab (`F7`):**
  - Capture via **`Freeze & Crop (F7)`**, **`Snap Red Box`** (1-click capture of your `F8` Red Fish Box), **`Paste (Ctrl+V)`**, or **`Open PNG...`**.
  - Unquantized median RGB extraction, solid & hollow dual-edge detection, full-height + vertical-protrusion Fish Line detection, and an 11×11 magnifier screen eyedropper.
  - **Burst · Auto** samples the visible red box nine times. Five frames nominate colors and tolerances. Four separate frames check line position, bar geometry and movement. Keep the bar visible and moving. Use **Save New** for a separate copy or **Apply to Active** to replace active colors. An unverified burst cannot overwrite a profile.
  - Single images support manual editing and a dimmed preview. Only a moving burst can earn a green verification badge. Agreement measures visual consistency, not the probability of catching a fish.
- **Clean Dark / Light WPF UI:** 3 focused tabs (**Quick Fish**, **Color Lab**, **Advanced**), toggleable **Live Monitor** and **Activity Log**, and full theme sync inside RoMulti.

## Usage

### Standalone
1. Download `FischMacro.exe` (or build from source with `build.ps1`).
2. Start right away with **`Default UI`** (or click **`+ Add Rods...`** / **`Auto-Detect Rod (OCR)`** to add your Custom UI rods).
3. Press **`F8`** to align the Red Fish Box over the Fisch fishing bar.
4. For custom colors, select **Color Lab → Burst · Auto** while the fish moves and the red box area remains unobstructed. Check the preview and save.
5. Focus Roblox and press **`F6`** to start/stop (`End` emergency stop, `F7` freeze & grab bar — chosen to avoid Roblox's built-in `F9` Dev Console and `F12` Video Record).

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
- `data\rod_catalog.json` — Exported shared catalog (`Default UI` + 80+ Custom UI rods + standard rod names)
- Runs the automated test suite (`FischMacroTests.exe`) with `/warn:4 /warnaserror`.

## Android Mobile (`FischMacro Mobile v1.0.2`)

Native **Android 8.0–15 (API 26–35)** port located in [`android/`](android/) — built with pure Java 17 + Android SDK Views (zero external dependencies, ~100 KB R8-optimized signed Release APK, no root, no DLL/memory access).

- **1-to-1 Auto-Reel Tracking & Physics Engine:** Complete pure-Java port of Desktop `v1.0.13` (pure `v1.0.9` PD & `EdgeSave` without `NarrowRecovery` override, off-target dimming & Apex/boss bar gimmick immunity, post-catch held-fish & banner-text rejection, `Astraeus`/`Onirifalx` trackers, `CastMeter`, `CatchProgressReader`, `FishingLivenessGuard` with `5.5s` boss-stagger grace, `RodSafeguardCadence`, Screen-Dimming Watchdog, multi-resolution 720p/1080p/1440p physics & vision scaling, and continuous mobile release-lag compensation) synced directly from [`data/rod_catalog.json`](data/rod_catalog.json).
- **Pure Auto-Reel Flow:** Skips desktop Shake mode; holds any unobstructed open screen spot (`HOLD` pin) outside the 4 Roblox Mobile HUD zones (**Joystick**, **Hotbar**, **Jump**, **Chatbox**) using Android API 26+ chained `AccessibilityService` strokes (`StrokeDescription` `willContinue = true`).
- **Standby MediaProjection & Floating Pill:** Top-strip floating pill (`Start / Stop`, `Align`, double-tap `×`) keeps `MediaProjection` in zero-drain `STANDBY` when stopped so toggling doesn't re-prompt Android 14/15 screen-capture consent.
- **Physical-Display Calibration Overlay:** Launches via a non-blocking chip so you can switch to Roblox freely, then opens a fullscreen punch-hole/cutout-aware editor (`Red Fish Box` with nearest-corner grabbing, `HOLD` pin with 5-zone HUD warning, `ROD` pin for Nuke/stuck re-equip).
- **Fresh-Install Cleanliness + Optional Modal Auto-Dismiss:** Starts with **`Default UI`** only + searchable **`+ Add Rods...`** catalog; optional (OFF by default) aspect-independent visual **Disconnect (`Reconnect`, never `Leave`) / Error (`OK`)** auto-dismiss for 16:9, 20:9, 21:9 phones and tablets.

### Build Android APK from Source

Requires JDK 17/21, Android SDK 35, and Gradle 8.11+:

```powershell
powershell -ExecutionPolicy Bypass -File .\android\build.ps1
```

Outputs a signed, R8-minified Release APK to `build\FischMacro-Android-1.0.2.apk` after running the standalone JVM regression suite (`FischMobileChecks`, 15 suites) and Gradle `:app:assembleRelease :app:lintDebug`.

See [tests/VIDEO-REPLAY.md](tests/VIDEO-REPLAY.md) for optional 30fps video regression testing.
