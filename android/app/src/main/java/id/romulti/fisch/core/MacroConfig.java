package id.romulti.fisch.core;

import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

/**
 * Complete mobile configuration matching Desktop v1.0.11 defaults + Android touch/overlay settings.
 * Fresh installs default to Default UI only (filterCustomUiRods = true, visibleCustomRodNames = []).
 */
public final class MacroConfig {
    public static final String APP_VERSION = "1.0.0";

    public enum RodSafeguardMode {
        OFF,
        ON_STUCK_OR_NUKE,
        BEFORE_EVERY_CAST
    }

    // Normalized landscape [0..1] screen areas & pins
    public TrackingModels.NormRect fishArea = new TrackingModels.NormRect(0.25f, 0.80f, 0.50f, 0.055f);
    public TrackingModels.NormPoint holdPin = new TrackingModels.NormPoint(0.78f, 0.36f);
    public TrackingModels.NormPoint rodPin = new TrackingModels.NormPoint(0.29f, 0.92f);
    public TrackingModels.NormPoint pillTopLeft = new TrackingModels.NormPoint(0.74f, 0.02f);

    // Rod selection & fresh-install visibility filter
    public String selectedRodName = RodProfile.DEFAULT_UI_NAME;
    public boolean filterCustomUiRods = true;
    public List<String> visibleCustomRodNames = new ArrayList<>();
    public List<RodProfile> customRods = new ArrayList<>();

    // Cast & Auto-Reel watchdog (Mobile is pure Auto-Reel — no Shake mode)
    public boolean autoCast = true;
    public double castHoldSeconds = 0.95;
    public double postCatchDelaySeconds = 1.6;
    public double maxCatchTimeoutSeconds = 90.0;
    public double noBiteRecastTimeoutSeconds = 7.5;
    public boolean enableScreenDimWatchdog = true;

    // Safeguards
    public RodSafeguardMode rodSafeguard = RodSafeguardMode.ON_STUCK_OR_NUKE;
    public int rodSafeguardFailedCasts = 2;
    public double rodSafeguardSettleSeconds = 0.45;
    public boolean autoDismissModal = false;

    // Mobile capture & chained-hold tuning
    public int targetFps = 60;
    public int holdSliceMs = 30;
    public boolean showMiniTrackerOnPill = false;

    // Global Tracking & PD Controller (1-to-1 with Desktop v1.0.11)
    public boolean globalOverrideFps = true;
    public boolean globalEnhancedTracking = true;
    public int globalToleranceBoost = 0;

    public double kp = 1.45;
    public double kd = 0.28;
    public double derivativeSmoothing = 0.50;
    public double deadzonePx = 2.0;
    public int minSwitchIntervalMs = 65;
    public double pdClamp = 45.0;
    public double boundaryMarginFactor = 0.50;
    public int minTargetLinePixelsToStart = 6;
    public int minBoxPixelsToStart = 28;
    public double targetLostCooldownSeconds = 1.15;

    public void applyReelFeelPreset(int level) {
        if (level == 0) { // Calm
            kp = 1.15; kd = 0.24; derivativeSmoothing = 0.45; deadzonePx = 2.5; minSwitchIntervalMs = 95; pdClamp = 40.0;
        } else if (level == 2) { // Fast Fish
            kp = 1.90; kd = 0.34; derivativeSmoothing = 0.58; deadzonePx = 1.4; minSwitchIntervalMs = 45; pdClamp = 55.0;
        } else { // Balanced
            kp = 1.45; kd = 0.28; derivativeSmoothing = 0.50; deadzonePx = 2.0; minSwitchIntervalMs = 65; pdClamp = 45.0;
        }
        sanitize();
    }

    public int getReelFeelPreset() {
        if (kp <= 1.22) return 0;
        if (kp >= 1.75) return 2;
        return 1;
    }

    public void resetOverlayDefaults() {
        fishArea = new TrackingModels.NormRect(0.25f, 0.80f, 0.50f, 0.055f);
        holdPin = new TrackingModels.NormPoint(0.78f, 0.36f);
        rodPin = new TrackingModels.NormPoint(0.29f, 0.92f);
        pillTopLeft = new TrackingModels.NormPoint(0.74f, 0.02f);
    }

    public void sanitize() {
        if (fishArea == null) fishArea = new TrackingModels.NormRect(0.25f, 0.80f, 0.50f, 0.055f);
        fishArea.clamp(0.18f, 0.025f);
        if (holdPin == null) holdPin = new TrackingModels.NormPoint(0.78f, 0.36f);
        holdPin.clamp();
        if (rodPin == null) rodPin = new TrackingModels.NormPoint(0.29f, 0.92f);
        rodPin.clamp();
        if (pillTopLeft == null) pillTopLeft = new TrackingModels.NormPoint(0.74f, 0.02f);
        pillTopLeft = HudSafeZones.clampPillTopLeft(pillTopLeft.x, pillTopLeft.y, 0.24f, 0.08f);

        if (selectedRodName == null || selectedRodName.trim().isEmpty()
                || "Default (Standard Bar)".equalsIgnoreCase(selectedRodName)) {
            selectedRodName = RodProfile.DEFAULT_UI_NAME;
        }

        castHoldSeconds = TrackingModels.clampD(castHoldSeconds, 0.15, 3.0);
        postCatchDelaySeconds = postCatchDelaySeconds <= 0.05 ? 1.6 : TrackingModels.clampD(postCatchDelaySeconds, 0.3, 6.0);
        maxCatchTimeoutSeconds = maxCatchTimeoutSeconds <= 1.0 ? 90.0 : TrackingModels.clampD(maxCatchTimeoutSeconds, 15.0, 300.0);
        noBiteRecastTimeoutSeconds = noBiteRecastTimeoutSeconds <= 0.1 ? 7.5 : TrackingModels.clampD(noBiteRecastTimeoutSeconds, 3.0, 25.0);

        if (rodSafeguard == null) rodSafeguard = RodSafeguardMode.ON_STUCK_OR_NUKE;
        rodSafeguardFailedCasts = TrackingModels.clampI(rodSafeguardFailedCasts, 1, 6);
        rodSafeguardSettleSeconds = TrackingModels.clampD(rodSafeguardSettleSeconds, 0.15, 3.0);

        targetFps = TrackingModels.clampI(targetFps, 20, 60);
        holdSliceMs = TrackingModels.clampI(holdSliceMs, 25, 80);
        globalToleranceBoost = TrackingModels.clampI(globalToleranceBoost, 0, 18);

        kp = TrackingModels.clampD(kp, 0.1, 20.0);
        kd = TrackingModels.clampD(kd, 0.0, 5.0);
        derivativeSmoothing = TrackingModels.clampD(derivativeSmoothing, 0.05, 1.0);
        deadzonePx = TrackingModels.clampD(deadzonePx, 0.4, 25.0);
        minSwitchIntervalMs = TrackingModels.clampI(minSwitchIntervalMs, 15, 220);
        pdClamp = TrackingModels.clampD(pdClamp, deadzonePx + 5.0, 200.0);
        boundaryMarginFactor = TrackingModels.clampD(boundaryMarginFactor, 0.15, 0.90);
        minTargetLinePixelsToStart = TrackingModels.clampI(minTargetLinePixelsToStart, 4, 200);
        minBoxPixelsToStart = TrackingModels.clampI(minBoxPixelsToStart, 15, 500);
        targetLostCooldownSeconds = TrackingModels.clampD(targetLostCooldownSeconds, 0.35, 5.0);

        if (customRods == null) customRods = new ArrayList<>();
        if (visibleCustomRodNames == null) {
            visibleCustomRodNames = new ArrayList<>();
        } else if (!visibleCustomRodNames.isEmpty()) {
            Set<String> seen = new LinkedHashSet<>();
            List<String> clean = new ArrayList<>();
            for (String raw : visibleCustomRodNames) {
                if (raw == null) continue;
                String trimmed = raw.trim();
                if (!trimmed.isEmpty() && seen.add(trimmed.toLowerCase(Locale.US))) {
                    clean.add(trimmed);
                }
            }
            visibleCustomRodNames = clean;
        }
    }

    public boolean isCustomUiRodVisible(RodProfile rod) {
        if (rod == null) return false;
        if (!filterCustomUiRods) return true;
        if (rod.isUserCreated || !rod.hasCustomUi || RodProfile.DEFAULT_UI_NAME.equalsIgnoreCase(rod.name)) {
            return true;
        }
        if (visibleCustomRodNames == null) return false;
        for (String name : visibleCustomRodNames) {
            if (rod.name.equalsIgnoreCase(name)) return true;
        }
        return false;
    }

    public void ensureCustomUiRodVisible(RodProfile rod) {
        if (!filterCustomUiRods || rod == null || rod.isUserCreated || !rod.hasCustomUi) return;
        if (RodProfile.DEFAULT_UI_NAME.equalsIgnoreCase(rod.name)) return;
        if (visibleCustomRodNames == null) visibleCustomRodNames = new ArrayList<>();
        for (String name : visibleCustomRodNames) {
            if (rod.name.equalsIgnoreCase(name)) return;
        }
        visibleCustomRodNames.add(rod.name);
    }

    public MacroConfig copy() {
        MacroConfig c = new MacroConfig();
        c.fishArea = fishArea.copy();
        c.holdPin = holdPin.copy();
        c.rodPin = rodPin.copy();
        c.pillTopLeft = pillTopLeft.copy();
        c.selectedRodName = selectedRodName;
        c.filterCustomUiRods = filterCustomUiRods;
        c.visibleCustomRodNames = new ArrayList<>(visibleCustomRodNames);
        c.customRods = new ArrayList<>();
        for (RodProfile r : customRods) {
            if (r != null) c.customRods.add(r.copy());
        }
        c.autoCast = autoCast;
        c.castHoldSeconds = castHoldSeconds;
        c.postCatchDelaySeconds = postCatchDelaySeconds;
        c.maxCatchTimeoutSeconds = maxCatchTimeoutSeconds;
        c.noBiteRecastTimeoutSeconds = noBiteRecastTimeoutSeconds;
        c.enableScreenDimWatchdog = enableScreenDimWatchdog;
        c.rodSafeguard = rodSafeguard;
        c.rodSafeguardFailedCasts = rodSafeguardFailedCasts;
        c.rodSafeguardSettleSeconds = rodSafeguardSettleSeconds;
        c.autoDismissModal = autoDismissModal;
        c.targetFps = targetFps;
        c.holdSliceMs = holdSliceMs;
        c.showMiniTrackerOnPill = showMiniTrackerOnPill;
        c.globalOverrideFps = globalOverrideFps;
        c.globalEnhancedTracking = globalEnhancedTracking;
        c.globalToleranceBoost = globalToleranceBoost;
        c.kp = kp;
        c.kd = kd;
        c.derivativeSmoothing = derivativeSmoothing;
        c.deadzonePx = deadzonePx;
        c.minSwitchIntervalMs = minSwitchIntervalMs;
        c.pdClamp = pdClamp;
        c.boundaryMarginFactor = boundaryMarginFactor;
        c.minTargetLinePixelsToStart = minTargetLinePixelsToStart;
        c.minBoxPixelsToStart = minBoxPixelsToStart;
        c.targetLostCooldownSeconds = targetLostCooldownSeconds;
        c.sanitize();
        return c;
    }
}
