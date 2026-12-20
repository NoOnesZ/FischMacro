# FischMacro Mobile (Android) — Design Specification

- **Date:** 2026-12-21
- **Target Version:** `v1.0.0` (Android companion inside `NoOnesZ/FischMacro`)
- **Target Location:** `D:\Roblox\FischMacro\android\` (single repo alongside Windows Desktop `v1.0.11`)
- **Application ID / Namespace:** `id.romulti.fisch`
- **Minimum / Compile / Target SDK:** `minSdk 26` (Android 8.0+) / `compileSdk 35` / `targetSdk 35`
- **Language & Build Stack:** Native Android **Java 17**, Gradle `8.11.1`, AGP `8.9.2`, pure Android SDK Views (zero Compose/Kotlin/ML Kit runtime bloat; target APK size ~1–2 MB)

---

## 1. Intent & Why

Bring the proven **FischMacro Desktop v1.0.11** fishing engine (kinetic-energy center-lock PD, CenterLab `NarrowRecovery`, dimming/slash/aura immunity, cast charge meter, bar-clear recast, and safe Nuke/stuck-cast Rod Safeguard) to **non-rooted Android phones and Android cloud phones**.

The user wants a lightweight, stable AFK fishing app for **Roblox Fisch Mobile** that:
- Works cleanly alongside Roblox without causing RAM pressure, thermal throttling, or requiring root/memory injection.
- Mirrors the simplicity and reliability of **FischMacro Desktop v1.0.11** (English UI, clean fresh install showing **`Default UI`** only with opt-in `+ Add Rods...` for 80+ Custom UI rods) and **Clover Event Detector Android** (floating calibration overlay with draggable pins over landscape Roblox).
- Uses **Auto-Reel only (no Shake mode needed on mobile)** because mobile players rely on instant/high-lure rods and lure potions — eliminating false shake taps and keeping CPU/battery overhead minimal.
- Respects Roblox Mobile's touch layout: cast and reeling can hold any open screen point **outside** the 4 protected HUD zones (**Joystick** bottom-left, **Hotbar** bottom-center, **Jump** bottom-right, and **Chatbox** top-left).

---

## 2. Goals, Non-Goals & Anti-Goals

### Goals (v1.0.0)
1. **Accurate 30–60 FPS Fishing Bar Tracking & Control:** 1-to-1 Java port of Desktop `v1.0.11` core algorithms (`FishingTracker`, `NarrowRecovery`, `FishingLivenessGuard`, `CastMeter`, `IsBarPresent`, `CatchProgressReader`) running on zero-allocation `MediaProjection` + `ImageReader` RGBA frame slices.
2. **Smooth Zero-Root Continuous Hold:** Chained `AccessibilityService` `StrokeDescription(willContinue = true)` touch engine so both **Auto-Cast** (with `CastMeter` early-release) and **Reeling** maintain unbroken finger pressure without tap-drop gaps.
3. **Pure Auto-Reel Flow (No Shake Overhead):** After casting, watches `FishArea` at full capture FPS + compact upper-middle `WatchdogLuma` dimming boost (`>=12%` drop) until the fishing bar locks (2 consecutive usable frames) or recasts on watchdog timeout.
4. **Single Source of Truth for 80+ Rods:** Automatically bundles `../../data/rod_catalog.json` into `app/src/main/assets/rod_catalog.json` during Gradle build. Fresh installs start clean with **`Default UI`** only; users add Custom UI rods via **`+ Add Rods...`** or edit/add manual hex color profiles (`[Mine]`).
5. **In-Game Floating Controls & Calibration Overlay:** Compact top-right floating pill (`Start/Stop`, `Align`, `Exit`) with Android 14/15-safe `STANDBY` reuse, plus a fullscreen-aligned calibration overlay over landscape Roblox with a draggable/resizable **Red Fish Box** and draggable **`HOLD`**, **`ROD`**, and optional **`MODAL`** (`Reconnect / OK`) pins.
6. **AFK Session Safeguards:**
   - **Rod Safeguard (Nuke / Stuck Cast Recovery):** Taps the calibrated **`ROD`** hotbar pin using Desktop `v1.0.11`'s anti-flip-flop cadence (`RodSafeguardCadence.shouldTrigger`) after `N` failed casts (default `2`, range `1–6`), or before every cast (`BeforeEveryCast`), or `Off`.
   - **Optional Disconnect / Error Popup Auto-Dismiss (Default `OFF`):** Visually verifies either a 2-button Roblox Disconnect modal (`Leave` left / bright white **`Reconnect`** right -> taps right button only + **25s rejoin cooldown**) or a 1-button Error modal (centered bright **`OK`** -> **10s cooldown**). Never blind-taps during normal fishing and never taps `Leave`.
   - **Foreground, Orientation & User-Touch Safety:** Automatically releases holds and pauses if Roblox leaves foreground, rotates to portrait, screen locks, or user physically interrupts a gesture.
7. **Live Settings Reload & Automated Verification:** Settings/rod edits in `MainActivity` apply live to a running session without re-prompting `MediaProjection`. Pure-Java core (`id.romulti.fisch.core`) is verified by a standalone JVM regression test suite (`checks/FischMobileChecks.java`) plus `:app:lintDebug` and `:app:assembleDebug`.

### Non-Goals (Explicitly Excluded from v1.0.0)
- **Shake / Tap-Shake mode** (explicitly removed by owner: mobile rods + potions are already Auto-Reel).
- **In-app Color Lab screenshot cropper / live burst calibration** (v1.0.0 supports manual hex editing & custom `[Mine]` rod creation; full mobile Color Lab is deferred to v1.1).
- **On-device OCR rod hotbar detection (ML Kit)** (omitted from v1.0.0 to keep APK ~1–2 MB and avoid native OCR RAM/thermal overhead alongside Roblox).
- **Automated 2-finger camera pinch zoom** (users zoom camera once manually on mobile; optional pinch zoom is deferred to v1.1 if needed).
- **iOS support** and **Discord webhook alerts**.

### Anti-Goals (Failure Conditions)
- **Tapping or holding inside Roblox HUD zones** (Joystick, Hotbar, Jump, Chatbox) during Cast or Reel — would walk the character off the dock, jump out of fishing, open chat, or accidentally equip a Nuke/Totem.
- **Tap-spamming instead of continuous hold** during Cast or Reeling — causes cast charge failure and constant left-bar drop.
- **Self-occlusion of `MediaProjection` capture** — letting the floating pill or Red Fish Box overlap `FishArea`, `CastMeter`, or `ModalDismiss` during active capture.
- **Re-prompting Android 14/15 screen-capture consent on every Stop/Start** — breaks usability during calibration or quick pauses.
- **Per-frame `Bitmap` allocations at 60 FPS** — causes Android GC stalls and dropped reeling frames.
- **Fighting user touch input** — failing to yield immediately when the user drags the screen or switches apps.

---

## 3. Approaches Considered

| Approach | Summary | Trade-offs | Decision |
| :--- | :--- | :--- | :--- |
| **1. Native Java 17 inside `FischMacro/android/` (Core-First)** | Pure Java 17 + Android SDK Views (`minSdk 26`, `targetSdk 35`), mirrors Clover Android architecture, auto-syncs `data/rod_catalog.json`, releases APK alongside Desktop in `NoOnesZ/FischMacro`. | Defers mobile Color Lab & ML Kit OCR to v1.1; delivers ~1–2 MB APK, minimal RAM/thermal load, 100% shared rod catalog, fast JVM regression tests. | **Selected (User confirmed)** |
| **2. Kotlin + Jetpack Compose + ML Kit OCR + Full Color Lab in v1.0.0** | Full feature parity with Desktop on day one with Compose UI. | ~15–25 MB APK, higher RAM/thermal load next to Roblox, much slower iteration before chained-hold physics are field-proven on phones. | Rejected |
| **3. Separate GitHub repo (`NoOnesZ/FischMacro-Android`) with Java 17** | Identical runtime to Approach 1, isolated Git history. | Manual synchronization required for `rod_catalog.json` and tracker physics bugfixes; risks drift across repos. | Rejected |

---

## 4. Technical Architecture & Module Design

### 4.1 Directory & Package Layout (`D:\Roblox\FischMacro\android\`)

```text
android/
├── settings.gradle
├── gradle.properties
├── build.ps1                          # JVM checks + Gradle assembleDebug + lintDebug + copy APK to ../build/
├── checks/
│   └── FischMobileChecks.java         # Standalone JVM test suite (zero Android framework dependency)
└── app/
    ├── build.gradle                   # syncRodCatalog task copies ../../data/rod_catalog.json -> assets/rod_catalog.json
    └── src/main/
        ├── AndroidManifest.xml
        ├── res/
        │   ├── drawable/ic_fisch_macro.xml
        │   ├── values/styles.xml
        │   ├── values/strings.xml
        │   └── xml/fisch_accessibility.xml
        └── java/id/romulti/fisch/
            ├── core/                  # 100% pure Java (compiled by both Android and JVM tests)
            │   ├── RodProfile.java
            │   ├── RodCatalogLoader.java
            │   ├── MacroConfig.java
            │   ├── TrackingModels.java        # NormRect, NormPoint, TrackingFrameResult, PdControlOutput
            │   ├── FishingTracker.java        # Full v1.0.11 port + NarrowRecovery + RGBA stride support
            │   ├── FishingLivenessGuard.java
            │   ├── CastMeter.java
            │   ├── CatchProgressReader.java
            │   ├── ModalDismissDetector.java  # 2-button Disconnect (Reconnect) + 1-button Error (OK) pixel verifier
            │   ├── RodSafeguardCadence.java   # Anti-flip-flop shouldTrigger(fails, threshold, lastRecoveredAt)
            │   ├── HudSafeZones.java          # Normalized Roblox Mobile HUD exclusion rects + pill drag clamping
            │   └── TouchChainPlanner.java     # Pure state machine for chained willContinue=true hold & release slices
            ├── FischPrefs.java                # SharedPreferences persistence + JSON serialization for CustomRods/VisibleRods
            ├── FischTouchService.java         # AccessibilityService: chained continuous hold, one-shot taps, foreground/landscape guard
            ├── FischCaptureService.java       # ForegroundService (mediaProjection): STANDBY + active ImageReader hot loop
            ├── OverlayController.java         # Floating mini-pill (clamped safe top band) + optional mini-tracker strip
            ├── CalibrationOverlay.java        # Draggable/resizable Red Fish Box + HOLD / ROD / optional MODAL pins
            └── MainActivity.java              # Clean dark-themed English setup, rod picker, quick settings & safeguards UI
```

### 4.2 Coordinate Systems, Android 14/15 Capture Mode & Self-Occlusion Prevention

- **Entire-Screen Capture Mode (Engineer Call):**
  - On **API 34+ (Android 14/15)**, `MainActivity` launches `MediaProjectionManager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())` so Android captures the **entire physical display** rather than defaulting to Single-App window capture. (On API 26–33, plain `createScreenCaptureIntent()` captures the entire display by default.)
  - **Why:** Guarantees exact 1:1 normalized `[0.0, 1.0]` coordinate alignment between `CalibrationOverlay` (`FLAG_LAYOUT_NO_LIMITS`), `ImageReader` pixels, and `AccessibilityService.dispatchGesture()` across notched/punch-hole phones and cloud phones without fragile window-inset estimation.
- **Zero Self-Occlusion Guarantees:**
  1. `CalibrationOverlay` (`Red Fish Box` + pins) is **completely hidden** whenever the macro is active (`IDLE`/`CASTING`/`WATCHING`/`FISHING`).
  2. `OverlayController` (floating pill + optional mini-bar) is **drag-clamped to the top safe strip (`y <= 0.16f`)** (or bottom-most corner away from `FishArea`? Top safe strip `y <= 0.16f` is strictly above `CastMeter` (`y >= 0.31f`), `WatchdogLuma` (`y >= 0.20f`), `ModalDismiss` (`y >= 0.30f`), and `FishArea` (`y >= 0.65f`)!), so the pill can NEVER visually overlap any pixel-scanned region!
- **Default Mobile Normalized Layout (Landscape, `realWidth > realHeight`):**
  - **Red Fish Box (`NormRect`):** `left = 0.25f, top = 0.80f, width = 0.50f, height = 0.055f`.
  - **Watchdog Luma Band (`NormRect`, internal):** compact upper-middle open region (`left = 0.38f, top = 0.22f, width = 0.24f, height = 0.14f`, sampled strided for `<0.15ms` cost).
  - **`HOLD` Pin (`NormPoint`):** `x = 0.78f, y = 0.36f` (open right-upper viewport, clear of all 4 HUD zones and top pill).
  - **`ROD` Pin (`NormPoint`):** `x = 0.29f, y = 0.92f` (default Slot 1 hotbar position; user drags onto their rod slot in `Align`).
  - **`MODAL` Pin (`NormPoint`, optional):** `x = 0.58f, y = 0.61f` (default right-side `Reconnect` position on Roblox 2-button Disconnect modal; `ModalDismissDetector` dynamically targets the exact detected white button center, using the pin as fallback/hint).
- **Protected Roblox Mobile HUD Exclusion Zones (`HudSafeZones`):**
  - Joystick (bottom-left): `x <= 0.24f && y >= 0.56f`
  - Hotbar (bottom-center): `x >= 0.22f && x <= 0.78f && y >= 0.84f`
  - Jump / Action buttons (bottom-right): `x >= 0.76f && y >= 0.54f`
  - Chatbox & Top-Left Menu (top-left): `x <= 0.36f && y <= 0.42f`
  - Top Safe Pill Band (top-right): `x >= 0.70f && y <= 0.16f`
  - `CalibrationOverlay` highlights the `HOLD` pin in amber with a warning badge if dragged into any protected HUD zone (still allows intentional override; `Reset Defaults` restores safe coordinates).
- **Capture Scaling & Zero-Allocation Buffer:**
  - `VirtualDisplay` scales full physical landscape display proportionally so `max(capW, capH) <= 1600` (exact `1:1` on 720p cloud phones, crisp aspect-preserving scale on 1080p/1440p phones).
  - `ImageReader.newInstance(capW, capH, PixelFormat.RGBA_8888, 3)` on a dedicated `HandlerThread` (`THREAD_PRIORITY_URGENT_DISPLAY`).
  - Copies ONLY the `FishArea` rows from `Image.Plane[0]` into a single pre-allocated `byte[] fishRgbaBuf` (`FishingTracker` reads RGBA directly with `bpp = 4`, zero per-frame allocations).

### 4.3 Zero-Root Continuous Hold Engine (`FischTouchService` + `TouchChainPlanner`)

Replaces Win32 `SendInput(LEFTDOWN/LEFTUP)` on non-rooted Android 8.0+ (API 26+):

1. **Chained Hold Lifecycle:**
   - Pure state machine `TouchChainPlanner` drives `FischTouchService` (`AccessibilityService`):
   - **Start Hold (`desiredHold: false -> true`):**
     - Snapshots immutable `(activeHoldPxX, activeHoldPxY)` from normalized `HOLD` pin in raw physical display pixels.
     - Dispatches `StrokeDescription(pointPath(x, y), 0, holdSliceMs, true)` (default `holdSliceMs = 40ms`, tunable `30–60ms`).
   - **Continue Hold (in `GestureResultCallback.onCompleted`):**
     - If `desiredHold == true` and Roblox is still foreground landscape and `(now - chainStartMs) < 50_000L`: dispatches `activeStroke.continueStroke(pointPath(x, y), 0, holdSliceMs, true)` -> seamless unbroken touch!
     - If `desiredHold == true` and `(now - chainStartMs) >= 50_000L` (safety margin under Android's 60,000ms max gesture duration): emits terminal `continueStroke(..., 10, false)` and flags `restartHoldAfterLift = true` to immediately start a fresh chain.
     - If `desiredHold == false` (or pausing / focus lost): emits terminal `continueStroke(..., 10, false)` -> clean `ACTION_UP`, clears `activeStroke = null`.
   - **Cancellation & Watchdog:**
     - On `onCancelled` (user touched the screen, OS gesture/notification interrupted): clears `activeStroke = null`, `inFlight = false`, notifies `FischCaptureService`, and triggers a `450ms` yield cooldown so the macro never fights the user's finger.
     - If `inFlight` hangs `> 1500ms` without callback: resets state cleanly and logs recovery.
2. **One-Shot Actions (`ROD` Safeguard Tap & `MODAL` Reconnect/OK Tap):**
   - Only dispatched when `activeStroke == null && !inFlight` using a single `StrokeDescription(pointPath(x, y), 0, 40, false)`.

### 4.4 Macro State Machine, `STANDBY` Lifecycle & Live Config Reload (`FischCaptureService`)

- **Android 14/15-Safe `STANDBY` Lifecycle (Engineer Call):**
  - Tapping **`Start Floating Macro`** in `MainActivity` requests `MediaProjection` consent once, starts `FischCaptureService` (`foregroundServiceType="mediaProjection"`), shows the top-right floating pill, and enters **`STANDBY`** (paused; `VirtualDisplay.setSurface(null)` so zero CPU/battery is consumed until the user is ready).
  - User switches to Roblox landscape, walks to the fishing spot (or taps **`Align`** on the pill to adjust the Red Fish Box / pins), then taps **`▶ Start`** on the pill -> attaches `ImageReader` surface and enters `IDLE`.
  - Tapping **`■ Stop`** on the pill lifts any active hold, detaches the capture surface (`setSurface(null)`), and returns to **`STANDBY`** — keeping `MediaProjection` alive so tapping **`▶ Start`** again resumes instantly without leaving Roblox or re-prompting system consent!
  - Tapping **`×`** on the pill (or **Stop** in the persistent notification, or `MediaProjection.Callback.onStop()`) performs full teardown of `VirtualDisplay`, `ImageReader`, `MediaProjection`, floating pill, and stops `FischCaptureService`.
- **Live Config Reload (Engineer Call):**
  - `FischCaptureService` registers a `SharedPreferences.OnSharedPreferenceChangeListener` on `FischPrefs` and atomically swaps its `MacroConfig` + active `RodProfile` snapshot whenever the user edits rods, settings, or calibration pins — zero restart or re-consent needed.
- **Active States (Auto-Reel Only):**
  - `PAUSED` (automatic): whenever Roblox is not foreground, screen is portrait (`width <= height`), screen is locked, `CalibrationOverlay` is open, or user-touch yield cooldown is active -> lifts hold immediately, resets catch state & liveness guard, resumes cleanly when Roblox landscape returns.
  - `IDLE -> CASTING`:
    - Runs **Rod Safeguard** if due:
      - `BeforeEveryCast`: taps `ROD` pin twice (`settleDelayMs` apart).
      - `OnStuckOrNuke`: checks `RodSafeguardCadence.shouldTrigger(consecutiveFailedCasts, threshold, lastRecoveredAt)` -> taps `ROD` pin once (`settleDelayMs` pause), avoiding flip-flop on the next cast.
    - Starts continuous hold at `HOLD` pin for `castHoldSeconds` (`+0.15s` retry boost when `consecutiveFailedCasts >= 1`).
    - During `CASTING`, checks `CastMeter` (when `castHoldSeconds >= 0.85` and `elapsed >= 0.25s`) to release early at the charge-meter peak.
  - `CASTING -> WATCHING` (Auto-Reel Watch):
    - Releases `HOLD` cleanly, samples `castBaselineLuma`, and monitors `FishArea` at full capture FPS + `WatchdogLuma` every `0.22s` (2 consecutive `>=12%` drops arm dim-boost + `2.5s` grace).
    - If 2 consecutive usable fishing frames lock -> enters `FISHING`.
    - If watchdog expires (`noBiteRecastTimeoutSeconds`, default `7.5s`) -> increments `consecutiveFailedCasts++`, checks optional `ModalDismissDetector` (if enabled), and returns to `IDLE` to recast.
  - `FISHING -> IDLE`:
    - Runs `FishingTracker.analyzeFishBuffer(...)` + `computePdControl(...)` (full v1.0.11 kinetic-energy PD + CenterLab `NarrowRecovery` + online accel learning) -> updates `FischTouchService.setDesiredHold(pdOut.shouldHold)`.
    - Samples `CatchProgressReader` every `0.20s` (just below `FishArea`) -> updates `FishingLivenessGuard.notifyProgress(progress)` and `progressWasFull`.
    - Runs `FishingLivenessGuard.update(...)` -> exits static non-responsive scenery at `2.8s`, suppresses static spot for `4.5s`, increments `consecutiveFailedCasts++`, recasts.
    - Instant bar-clear recast (`!IsBarPresent` for `>= 5` frames / `0.22s`, or `>= 3` frames / `0.14s` after `progressWasFull`) -> resets `consecutiveFailedCasts = 0` & `lastRecoveredAt = 0` (after real fishing), overlaps `postCatchDelaySeconds` (`1.6s`) from bar-clear timestamp.
- **Optional Disconnect / Error Modal Auto-Dismiss (`ModalDismissDetector`, Default `OFF`):**
  - Only runs when enabled AND in `IDLE`/`WATCHING` after `>= 1` failed cast (never during active `FISHING` or `CASTING`).
  - Scans center screen (`x ∈ [0.22, 0.78], y ∈ [0.28, 0.72]`) for Roblox's dark uniform modal card (`#232527–#42454A` matte low-saturation interior) plus a bright white button band near the modal bottom:
    - **2-Button Disconnect Modal (`Leave | Reconnect`):** detects left dark/outlined button, dark center gap around `x ≈ 0.50`, and bright white right button (`x ∈ [0.52, 0.72]`) -> requires 2 consecutive matching scans -> taps the **right bright button center (`Reconnect`)**, resets `consecutiveFailedCasts = 0` & `lastRecoveredAt = 0`, and enters a **`25s` rejoin cooldown** (prevents casting into the Roblox loading screen).
    - **1-Button Error Modal (`OK`):** detects a single centered bright white button spanning `x ≈ 0.50` -> requires 2 consecutive matching scans -> taps centered `OK` with a **`10s` cooldown**.

### 4.5 User Interface (`MainActivity`, `OverlayController`, `CalibrationOverlay`)

1. **`MainActivity` (Clean Dark Mode, English UI, Scrollable Cards):**
   - **Header:** `FischMacro Mobile` + `v1.0.0` badge + live status pill (`STOPPED` / `STANDBY` / `FISHING`).
   - **Permissions Card** (compact green checkmarks once granted):
     - `Accessibility Touch Service` (`Enable` + Android 13+ *"Allow restricted settings"* 1-line hint)
     - `Draw Over Other Apps` (`Allow`)
     - `Notifications` (`Allow`, Android 13+)
   - **Step 1 · Rod Profile Card:**
     - Fresh install starts clean with **`Default UI`** only (`filterCustomUiRods = true`, `visibleCustomRodNames = []`).
     - Live mini bar color preview + active rod selector + **`+ Add Rods...`** (searchable checklist dialog for all 80+ Custom UIs from `assets/rod_catalog.json`) + **`Edit Colors`** (hex for Track / Fish Line / Bar 1–3, tolerances, Contrast Fallback, `+ Save as [Mine]`, `Reset` disabled on `[Mine]`, `Delete` only for `[Mine]`).
   - **Step 2 · Quick Fishing Settings Card:**
     - `Auto-Cast` toggle (default ON)
     - `Cast Power` pills (`Fast 0.75s` / `Balanced 0.95s` / `Perfect 1.30s`)
     - `Reeling Feel` pills (`Calm` / `Balanced` / `Fast Fish`)
     - `Recast Watchdog` pills (`5s` / `7.5s` / `10s`)
   - **Step 3 · Safeguards & Tuning Card (Collapsible, default collapsed):**
     - `Rod Safeguard (Nuke / Stuck)`: `Off` / `Auto-Recover (Recommended)` / `Before Every Cast`, `Failed Casts` (`1–6`, default `2`), `Settle Delay` (`0.45s`).
     - `Disconnect / Error Popup Dismiss`: toggle (default **`OFF`**; supports 2-button `Reconnect` + 1-button `OK`).
     - `Capture FPS`: `30` / `45` / `60` (default `60`).
     - `Hold Slice (ms)`: `30` / `40` / `50` / `60` (default `40ms`).
     - `Post-Catch Delay (s)`: default `1.6s`.
     - `Global Color Tolerance Boost (+RGB)`: `0–18` (default `0`, useful for compressed cloud-phone streams).
     - `Show Live Mini-Bar on Pill`: toggle (default `OFF`).
   - **Primary Action Buttons:**
     - **`Calibrate Overlay (Roblox)`** (opens `CalibrationOverlay` immediately over Roblox landscape)
     - **`Start Floating Macro`** (requests Entire-Screen `MediaProjection` -> launches floating pill in `STANDBY`!).
2. **`OverlayController` (Floating Pill):**
   - Draggable within top safe strip (`y <= 0.16f`): `[●] Start / Stop | Align | ×`.
   - Optional thin live tracking bar right underneath (only when `Show Live Mini-Bar on Pill` is ON).
3. **`CalibrationOverlay` (`Align`):**
   - Auto-pauses macro & lifts hold.
   - Draggable/resizable **Red Fish Box** + **`HOLD`** (green, warns amber inside HUD zones) + **`ROD`** (amber) + optional **`MODAL`** (blue, shown when Popup Dismiss is ON) + top action bar (`Save & Lock`, `Reset Defaults`, `Cancel`).

---

## 5. Build, Packaging & Verification Strategy

1. **Shared Catalog Sync:**
   - `android/app/build.gradle` `syncRodCatalog` task wired to `preBuild` copies `../../data/rod_catalog.json` to `app/src/main/assets/rod_catalog.json`.
2. **Automated JVM Regression Suite (`android/checks/FischMobileChecks.java`):**
   - Compiles `id.romulti.fisch.core.*` + `FischMobileChecks.java` with `javac` (JDK 17/21) and executes on PC:
     - `RodCatalogLoader` parses `../../data/rod_catalog.json` (`>= 80` Custom UIs + `Default UI` + `#000000` pure black).
     - `MacroConfig` defaults (`Default UI` only fresh install, safe clamping, normalized bounds).
     - `FishingTracker` + `NarrowRecovery` (Default UI across widths/dimming, Astraeus dimmed/hollow, Onirifalx slash/gradient, Fabulous red/blue slash, `EdgeSave` C1, `NarrowRecovery` C2/C4/C5/M1, `WallBrake`, outer-track snow/ocean rejection).
     - `FishingLivenessGuard` (static abort, wall-pinned safe, slow `+1.5%` progress creep safe, tight centered hover safe).
     - `CastMeter`, `CatchProgressReader`, `RodSafeguardCadence` (anti-flip-flop & focus-loss guard).
     - `ModalDismissDetector` (2-button Disconnect targets right `Reconnect` & never left `Leave`; 1-button Error targets center `OK`; rejects ocean/snow/fish gameplay).
     - `HudSafeZones` (4 Roblox HUD zones + top pill strip exclusion & pill clamping).
     - `TouchChainPlanner` (start hold -> chained `willContinue=true` slices -> clean release -> 50s split -> cancellation `450ms` cooldown).
3. **Android Build & Lint:**
   - `gradle :app:assembleDebug :app:lintDebug` (JDK 17+, Gradle 8.11.1, Android SDK 35).
   - Output copied to `D:\Roblox\FischMacro\build\FischMacro-Android-1.0.0.apk`.
4. **Honest Device Verification Scope:**
   - Automated PC verification covers pure-Java core math/tracking, touch-chain transitions, modal geometry verification, catalog sync, APK build, and Android Lint.
   - Real-phone / cloud-phone field testing (actual `MediaProjection` FPS, OEM `AccessibilityService` `continueStroke` smoothness on Roblox Mobile, and real Fisch Nuke/Disconnect gameplay) must be confirmed on physical Android hardware by the user.

---

## 6. Builder Discretion (Explicitly Left to Implementation)

- Exact visual styling tokens (hex palette, dp spacing, corner radii) consistent with Desktop dark mode (`#0F172A` / `#1E293B` / `#38BDF8` / `#22C55E` / `#F59E0B`).
- Internal concurrency primitives (`AtomicReference`, `HandlerThread` vs locks) as long as the `ImageReader` thread never blocks the UI thread and never leaks `Image` objects.
- Exact `SharedPreferences` key naming inside `FischPrefs.java`.
- `android/build.ps1` auto-discovery of local JDK / Gradle / Android SDK paths (and cleanly reporting or bootstrapping Android cmdline-tools if not present on the build machine).
