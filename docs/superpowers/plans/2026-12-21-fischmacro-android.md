# FischMacro Mobile (Android) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build and verify the native Android (`v1.0.0`) companion of **FischMacro** inside `D:\Roblox\FischMacro\android\` with 95%+ tracking & physics parity to Desktop `v1.0.11`, pure Auto-Reel flow, zero-root chained continuous-hold touch injection, floating pill + landscape calibration overlay, and shared `data/rod_catalog.json` sync.

**Architecture:** Split into a 100% pure-Java core (`id.romulti.fisch.core`, zero Android dependencies, verified by standalone JVM regression suite `checks/FischMobileChecks.java`) and a lightweight native Android shell (`id.romulti.fisch`, Java 17, `minSdk 26`, `targetSdk 35`, zero Compose/ML Kit bloat) using Entire-Screen `MediaProjection` (`ImageReader` RGBA zero-alloc crop), `AccessibilityService` chained `StrokeDescription(willContinue = true)` hold slices, `STANDBY` surface-detach lifecycle, and live `SharedPreferences` reload.

**Tech Stack:** Java 17, Android Gradle Plugin `8.9.2`, Gradle `8.11.1`, Android SDK 35 (`compileSdk 35`, `minSdk 26`, `targetSdk 35`), pure Android SDK Views, `org.json` / pure-Java JSON parser.

**Spec:** [docs/superpowers/specs/2026-12-21-fischmacro-android-design.md](../specs/2026-12-21-fischmacro-android-design.md)

## Global Constraints
- `applicationId` / `namespace`: `id.romulti.fisch`, `minSdk 26`, `compileSdk 35`, `targetSdk 35`, Java 17, zero external UI/OCR dependencies (~1–2 MB APK).
- Pure Auto-Reel flow only (NO Shake / Tap-Shake mode or `ShakeDetector`).
- Fresh installs start with **`Default UI`** only (`filterCustomUiRods = true`, `visibleCustomRodNames = []`) + opt-in **`+ Add Rods...`** synced from `../../data/rod_catalog.json` via Gradle `preBuild` copy to `app/src/main/assets/rod_catalog.json`.
- English UI copy across all Activities, dialogs, overlays, notifications, and logs.
- Never hardcode Slot 2; Rod Safeguard taps only the user-calibrated `ROD` pin with anti-flip-flop cadence.
- Preserve `D:\Roblox\FischMacro\build\FischMacro-Extension-1.0.9.zip` and `D:\Roblox\FischMacro\build\fischmacro-config.json` untouched.

## Review Focus
1. **Java Signed Byte Pitfall (`byte` is `-128..127` in Java vs `0..255` in C#):** Every pixel read from `byte[]` (`buf[idx] & 0xFF`) MUST mask `& 0xFF`, and RGBA (`R=0, G=1, B=2, A=3`) vs BGR (`B=0, G=1, R=2`) channel order must be explicit — tested via synthetic RGBA frames across dark, bright, and dimmed colors.
2. **Android `continueStroke` Coordinate Invariance & 50s Cap:** `TouchChainPlanner` must snapshot immutable `(x, y)` on `ACTION_DOWN`, chain `willContinue=true` slices (`40ms`), split cleanly before 50s, emit terminal `willContinue=false` on release, and engage `450ms` yield cooldown on `onCancelled` — tested via state-machine unit tests.
3. **Android 14/15 `MediaProjection` `STANDBY` Lifecycle & Orientation/Foreground Guards:** Pausing via floating pill `Stop` must detach `VirtualDisplay.setSurface(null)` without tearing down `MediaProjection`; rotating to portrait or leaving Roblox must immediately release holds and reset catch state.
4. **2-Button Disconnect vs 1-Button Error Modal Safety:** `ModalDismissDetector` must never tap the left `Leave` button, must reject bright ocean/snow/fish gameplay frames, and must return distinct cooldowns (`25s` Disconnect `Reconnect` vs `10s` Error `OK`) — tested on synthetic modals & noisy gameplay frames.
5. **Fresh-Install Catalog & Pure-Black `#000000` Colors:** `RodCatalogLoader` must load actual `../../data/rod_catalog.json` cleanly, preserve `#000000` (e.g., `Onirifalx`, `Blackout Crusher`) vs `"None"`, and default fresh `MacroConfig` to `Default UI` only.

---

### Task 1: Pure-Java Core Models, Config, Rod Catalog Loader, Safe Zones & Safeguards

**Files:**
- Create: `android/app/src/main/java/id/romulti/fisch/core/TrackingModels.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/RodProfile.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/RodCatalogLoader.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/MacroConfig.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/HudSafeZones.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/RodSafeguardCadence.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/TouchChainPlanner.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/FishingLivenessGuard.java`

**Interfaces:**
- Produces:
  - `RodProfile`: `DefaultUiName`, `splitRgb(int)`, `toHex(int, boolean)`, `parseHex(String, int)`, `colorDistance(int, int)`, `copy()`.
  - `RodCatalogLoader.loadFromJson(String json)` -> `List<RodProfile>` (pure-Java JSON parser, zero Android/org.json dependency so JVM `javac` works standalone!).
  - `MacroConfig`: `RodSafeguardMode`, normalized `fishArea`, `holdPin`, `rodPin`, `modalPin`, `filterCustomUiRods = true`, `visibleCustomRodNames`, `targetFps = 60`, `holdSliceMs = 40`, `autoDismissModal = false`, `sanitize()`, `isCustomUiRodVisible(RodProfile)`, `ensureCustomUiRodVisible(RodProfile)`.
  - `HudSafeZones`: `isInProtectedHudZone(float nx, float ny)`, `clampPillTopLeft(float nx, float ny, float pillW, float pillH)`.
  - `RodSafeguardCadence.shouldTrigger(int consecutiveFailedCasts, int threshold, int lastRecoveredAt)`.
  - `TouchChainPlanner`: pure state machine returning `Action` (`NONE`, `START_HOLD`, `CONTINUE_HOLD`, `END_HOLD`, `TAP`).
  - `FishingLivenessGuard`: `reset()`, `notifyProgress(double)`, `update(TrackingFrameResult, boolean, double, double)`.

- [ ] **Step 1:** Implement all 8 pure-Java core files above with exact Desktop `v1.0.11` constants & invariants.

---

### Task 2: 1-to-1 Java Port of `FishingTracker`, `CastMeter`, `CatchProgressReader` & `ModalDismissDetector`

**Files:**
- Create: `android/app/src/main/java/id/romulti/fisch/core/FishingTracker.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/CastMeter.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/CatchProgressReader.java`
- Create: `android/app/src/main/java/id/romulti/fisch/core/ModalDismissDetector.java`

**Interfaces:**
- Consumes: `TrackingModels`, `RodProfile`, `MacroConfig`.
- Produces:
  - `FishingTracker.analyzeFishBuffer(byte[] buf, int w, int h, int stride, int bpp, boolean isRgba, RodProfile rod, boolean isHoldingNow, double nowSec, boolean allowContrastFallback, int globalTolBoost, boolean enhancedTracking, boolean screenDimmed)` -> `TrackingFrameResult` (full 1-to-1 port including `AnalyzeAstraeus`, `AnalyzeOnirifalxGradient`, `ColorCluster`, `DualEdgeSpan`, `DualEdgeInferred`, `HollowDualEdge`, `ContrastFallback`, `HollowContrast`, `FindContrastTargetLine`, `TryCompensateBoxEdges`, `HasUniformOuterTrack`, `HasSmoothUiBoxInterior`, `AcceptTarget`).
  - `FishingTracker.computePdControl(TrackingFrameResult frame, RodProfile rod, MacroConfig cfg, double dt, boolean currentHolding, double nowSec)` -> `PdControlOutput` (full 1-to-1 port including `NarrowRecovery`, online asymmetric `_estAccelRight`/`_estAccelLeft`, `SpeedBrake`, `EdgeSave`, `WallBrake`, `BoundaryLeft`/`BoundaryRight`, duplicate-frame dwell execution).
  - `FishingTracker.isUsable(frame, cfg)` and `FishingTracker.isBarPresent(frame)`.
  - `CastMeter.isReady(byte[] buf, int stride, int bpp, boolean isRgba, int w, int h, int viewportH)`.
  - `CatchProgressReader.readProgress(byte[] buf, int w, int h, int stride, int bpp, boolean isRgba)` and `sampleMeanLuma(...)`.
  - `ModalDismissDetector.detect(byte[] buf, int w, int h, int stride, int bpp, boolean isRgba)` -> `ModalResult` (`found`, `isTwoButtonDisconnect`, `tapNormX`, `tapNormY`, `cooldownSec`).

- [ ] **Step 1:** Implement all 4 pixel-vision & physics classes with explicit `& 0xFF` unsigned channel reads and RGBA/BGR support.

---

### Task 3: Standalone JVM Regression Test Suite (`checks/FischMobileChecks.java`)

**Files:**
- Create: `android/checks/FischMobileChecks.java`

- [ ] **Step 1:** Write comprehensive JVM test suite mirroring Desktop's `FischMacroTests.cs` + mobile-specific checks:
  - `RodCatalogLoader` against live `../../data/rod_catalog.json` (`>= 80` Custom UIs, `Default UI`, `#000000` pure black).
  - Fresh `MacroConfig` defaults (`Default UI` only, safe clamping, `PdClamp >= DeadzonePx + 5`).
  - Default UI across widths/dimming + translucent track + snow/ocean/held-fish rejection (both RGBA and BGR buffers!).
  - Astraeus dimmed/hollow + rails; Onirifalx gradient + red/green slash + edge-clip; Fabulous red/blue slash + dimmed bar.
  - `EdgeSave` (C1), `NarrowRecovery` (C2, C4, C5, M1), `WallBrake`, online accel learning, duplicate-frame pending dwell flip, closed-loop 30/45/60 FPS Fisch physics simulation!
  - `FishingLivenessGuard` (static abort, wall-pinned safe, slow `+1.5%` progress creep safe, tight hover safe).
  - `CastMeter` (odd height, null/short buffer, rising meter trigger).
  - `CatchProgressReader` (Onirifalx cyan, Astraeus gold, Default white, empty ocean).
  - `ModalDismissDetector` (2-button Disconnect targets right `Reconnect` with `25s` cooldown; 1-button Error targets center `OK` with `10s` cooldown; rejects bright water/snow/gameplay).
  - `RodSafeguardCadence` & `HudSafeZones` & `TouchChainPlanner` (start -> chain -> 50s split -> release -> `onCancelled` 450ms cooldown).
- [ ] **Step 2:** Compile with JDK 21 `javac` and execute with `java`; verify 100% PASS!

---

### Task 4: Android Project Scaffolding, Services, Overlays & MainActivity UI

**Files:**
- Create: `android/settings.gradle`, `android/gradle.properties`, `android/app/build.gradle`, `android/build.ps1`
- Create: `android/app/src/main/AndroidManifest.xml`
- Create: `android/app/src/main/res/drawable/ic_fisch_macro.xml`, `res/values/strings.xml`, `res/values/styles.xml`, `res/xml/fisch_accessibility.xml`, `res/xml/no_backup.xml`
- Create: `android/app/src/main/java/id/romulti/fisch/FischPrefs.java`
- Create: `android/app/src/main/java/id/romulti/fisch/FischTouchService.java`
- Create: `android/app/src/main/java/id/romulti/fisch/OverlayController.java`
- Create: `android/app/src/main/java/id/romulti/fisch/CalibrationOverlay.java`
- Create: `android/app/src/main/java/id/romulti/fisch/FischCaptureService.java`
- Create: `android/app/src/main/java/id/romulti/fisch/MainActivity.java`

- [ ] **Step 1:** Build Gradle config with `syncRodCatalog` preBuild task copying `../../data/rod_catalog.json` into `app/src/main/assets/rod_catalog.json`.
- [ ] **Step 2:** Implement `FischPrefs` (SharedPreferences + JSON persistence + `OnSharedPreferenceChangeListener`), `FischTouchService` (chained `StrokeDescription(willContinue=true)` via `TouchChainPlanner`, foreground/landscape Roblox check, one-shot tap dispatch, `onCancelled` yield), `OverlayController` (top-strip clamped draggable pill + optional mini-bar), `CalibrationOverlay` (resizable Red Fish Box + `HOLD` with HUD zone warning + `ROD` + optional `MODAL` pin), `FischCaptureService` (`STANDBY` surface-detach lifecycle, Android 14/15 `MediaProjection.Callback`, zero-alloc `ImageReader` crop loop, Auto-Reel state machine, live prefs reload), and `MainActivity` (permissions card, clean `Default UI`-first rod picker + `+ Add Rods...` + `Edit Colors`, quick settings pills, collapsible Safeguards & Tuning).

---

### Task 5: Build APK, Run Android Lint, Deep Parity & Bug Audit Loop

- [ ] **Step 1:** Run `android/build.ps1` -> JVM checks + `gradle :app:assembleDebug :app:lintDebug` -> produce `build/FischMacro-Android-1.0.0.apk`.
- [ ] **Step 2:** Dispatch independent audit reviewer (`research` subagent) to perform a deep line-by-line audit of `android/` vs Desktop `v1.0.11` (checking signed-byte bugs, RGBA vs BGR, Android 14/15 MediaProjection & Accessibility lifecycle, memory/Image leaks, touch-chain race conditions, UI/overlay bugs, and PC tracking parity >= 95%).
- [ ] **Step 3:** Fix every real issue uncovered in the audit, re-run JVM checks + Gradle `assembleDebug` + `lintDebug`, and verify 0 failures / 0 errors.
