package id.romulti.fisch;

import android.content.Context;
import android.content.SharedPreferences;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;

import id.romulti.fisch.core.MacroConfig;
import id.romulti.fisch.core.RodCatalogLoader;
import id.romulti.fisch.core.RodProfile;
import id.romulti.fisch.core.TrackingModels;

/**
 * SharedPreferences persistence + bundled assets/rod_catalog.json loader for FischMacro Mobile.
 * Supports atomic live config reload via SharedPreferences.OnSharedPreferenceChangeListener.
 */
public final class FischPrefs {
    public static final String PREFS_NAME = "fisch_macro_prefs";

    public static final String KEY_CONFIG_REV = "config_rev";
    private static final String KEY_FISH_X = "fish_x";
    private static final String KEY_FISH_Y = "fish_y";
    private static final String KEY_FISH_W = "fish_w";
    private static final String KEY_FISH_H = "fish_h";
    private static final String KEY_HOLD_X = "hold_x";
    private static final String KEY_HOLD_Y = "hold_y";
    private static final String KEY_ROD_X = "rod_x";
    private static final String KEY_ROD_Y = "rod_y";
    private static final String KEY_PILL_X = "pill_x";
    private static final String KEY_PILL_Y = "pill_y";

    private static final String KEY_SELECTED_ROD = "selected_rod";
    private static final String KEY_FILTER_CUSTOM_RODS = "filter_custom_rods";
    private static final String KEY_VISIBLE_CUSTOM_RODS = "visible_custom_rods";
    private static final String KEY_CUSTOM_RODS_JSON = "custom_rods_json";

    private static final String KEY_AUTO_CAST = "auto_cast";
    private static final String KEY_CAST_HOLD_SEC = "cast_hold_sec";
    private static final String KEY_POST_CATCH_SEC = "post_catch_sec";
    private static final String KEY_MAX_CATCH_SEC = "max_catch_sec";
    private static final String KEY_NO_BITE_SEC = "no_bite_sec";
    private static final String KEY_DIM_WATCHDOG = "dim_watchdog";

    private static final String KEY_ROD_SAFEGUARD = "rod_safeguard";
    private static final String KEY_ROD_SAFEGUARD_FAILS = "rod_safeguard_fails";
    private static final String KEY_ROD_SAFEGUARD_SETTLE = "rod_safeguard_settle";
    private static final String KEY_AUTO_DISMISS_MODAL = "auto_dismiss_modal";

    private static final String KEY_TARGET_FPS = "target_fps";
    private static final String KEY_HOLD_SLICE_MS = "hold_slice_ms";
    private static final String KEY_SHOW_MINI_TRACKER = "show_mini_tracker";

    private static final String KEY_GLOBAL_ENHANCED = "global_enhanced";
    private static final String KEY_GLOBAL_TOL_BOOST = "global_tol_boost";

    private static final String KEY_KP = "kp";
    private static final String KEY_KD = "kd";
    private static final String KEY_DERIV_SMOOTH = "deriv_smooth";
    private static final String KEY_DEADZONE_PX = "deadzone_px";
    private static final String KEY_MIN_SWITCH_MS = "min_switch_ms";
    private static final String KEY_PD_CLAMP = "pd_clamp";
    private static final String KEY_BOUNDARY_MARGIN = "boundary_margin";
    private static final String KEY_NOTIF_ASKED = "notif_asked";

    private static volatile List<RodProfile> cachedBuiltInRods;

    private FischPrefs() {}

    public static SharedPreferences prefs(Context ctx) {
        return ctx.getApplicationContext().getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE);
    }

    public static List<RodProfile> loadBuiltInRods(Context ctx) {
        List<RodProfile> cached = cachedBuiltInRods;
        if (cached != null) return cached;
        synchronized (FischPrefs.class) {
            if (cachedBuiltInRods != null) return cachedBuiltInRods;
            String json = readAssetText(ctx.getApplicationContext(), "rod_catalog.json");
            cachedBuiltInRods = RodCatalogLoader.loadBuiltInFromJson(json);
            return cachedBuiltInRods;
        }
    }

    public static List<RodProfile> buildFullCatalog(Context ctx, MacroConfig cfg) {
        List<RodProfile> builtIn = loadBuiltInRods(ctx);
        return RodCatalogLoader.mergeCatalog(builtIn, cfg != null ? cfg.customRods : null);
    }

    public static RodProfile resolveActiveRod(Context ctx, MacroConfig cfg) {
        List<RodProfile> all = buildFullCatalog(ctx, cfg);
        return RodCatalogLoader.resolveByName(all, cfg != null ? cfg.selectedRodName : RodProfile.DEFAULT_UI_NAME);
    }

    public static MacroConfig loadConfig(Context ctx) {
        SharedPreferences p = prefs(ctx);
        MacroConfig c = new MacroConfig();

        c.fishArea = new TrackingModels.NormRect(
                p.getFloat(KEY_FISH_X, c.fishArea.left),
                p.getFloat(KEY_FISH_Y, c.fishArea.top),
                p.getFloat(KEY_FISH_W, c.fishArea.width),
                p.getFloat(KEY_FISH_H, c.fishArea.height)
        );
        c.holdPin = new TrackingModels.NormPoint(
                p.getFloat(KEY_HOLD_X, c.holdPin.x),
                p.getFloat(KEY_HOLD_Y, c.holdPin.y)
        );
        c.rodPin = new TrackingModels.NormPoint(
                p.getFloat(KEY_ROD_X, c.rodPin.x),
                p.getFloat(KEY_ROD_Y, c.rodPin.y)
        );
        c.pillTopLeft = new TrackingModels.NormPoint(
                p.getFloat(KEY_PILL_X, c.pillTopLeft.x),
                p.getFloat(KEY_PILL_Y, c.pillTopLeft.y)
        );

        c.selectedRodName = p.getString(KEY_SELECTED_ROD, RodProfile.DEFAULT_UI_NAME);
        c.filterCustomUiRods = p.getBoolean(KEY_FILTER_CUSTOM_RODS, true);

        String visiblePacked = p.getString(KEY_VISIBLE_CUSTOM_RODS, "");
        c.visibleCustomRodNames = unpackLineList(visiblePacked);

        String customJson = p.getString(KEY_CUSTOM_RODS_JSON, "");
        c.customRods = RodCatalogLoader.deserializeUserRodsJson(customJson);

        c.autoCast = p.getBoolean(KEY_AUTO_CAST, c.autoCast);
        c.castHoldSeconds = p.getFloat(KEY_CAST_HOLD_SEC, (float) c.castHoldSeconds);
        c.postCatchDelaySeconds = p.getFloat(KEY_POST_CATCH_SEC, (float) c.postCatchDelaySeconds);
        c.maxCatchTimeoutSeconds = p.getFloat(KEY_MAX_CATCH_SEC, (float) c.maxCatchTimeoutSeconds);
        c.noBiteRecastTimeoutSeconds = p.getFloat(KEY_NO_BITE_SEC, (float) c.noBiteRecastTimeoutSeconds);
        c.enableScreenDimWatchdog = p.getBoolean(KEY_DIM_WATCHDOG, c.enableScreenDimWatchdog);

        String safeguardRaw = p.getString(KEY_ROD_SAFEGUARD, c.rodSafeguard.name());
        try {
            c.rodSafeguard = safeguardRaw != null
                    ? MacroConfig.RodSafeguardMode.valueOf(safeguardRaw)
                    : MacroConfig.RodSafeguardMode.ON_STUCK_OR_NUKE;
        } catch (Exception ignored) {
            c.rodSafeguard = MacroConfig.RodSafeguardMode.ON_STUCK_OR_NUKE;
        }
        c.rodSafeguardFailedCasts = p.getInt(KEY_ROD_SAFEGUARD_FAILS, c.rodSafeguardFailedCasts);
        c.rodSafeguardSettleSeconds = p.getFloat(KEY_ROD_SAFEGUARD_SETTLE, (float) c.rodSafeguardSettleSeconds);
        c.autoDismissModal = p.getBoolean(KEY_AUTO_DISMISS_MODAL, c.autoDismissModal);

        c.targetFps = p.getInt(KEY_TARGET_FPS, c.targetFps);
        c.holdSliceMs = p.getInt(KEY_HOLD_SLICE_MS, c.holdSliceMs);
        c.showMiniTrackerOnPill = p.getBoolean(KEY_SHOW_MINI_TRACKER, c.showMiniTrackerOnPill);

        c.globalEnhancedTracking = p.getBoolean(KEY_GLOBAL_ENHANCED, c.globalEnhancedTracking);
        c.globalToleranceBoost = p.getInt(KEY_GLOBAL_TOL_BOOST, c.globalToleranceBoost);

        c.kp = p.getFloat(KEY_KP, (float) c.kp);
        c.kd = p.getFloat(KEY_KD, (float) c.kd);
        c.derivativeSmoothing = p.getFloat(KEY_DERIV_SMOOTH, (float) c.derivativeSmoothing);
        c.deadzonePx = p.getFloat(KEY_DEADZONE_PX, (float) c.deadzonePx);
        c.minSwitchIntervalMs = p.getInt(KEY_MIN_SWITCH_MS, c.minSwitchIntervalMs);
        c.pdClamp = p.getFloat(KEY_PD_CLAMP, (float) c.pdClamp);
        c.boundaryMarginFactor = p.getFloat(KEY_BOUNDARY_MARGIN, (float) c.boundaryMarginFactor);

        c.sanitize();
        return c;
    }

    public static void saveConfig(Context ctx, MacroConfig cfg) {
        if (cfg == null) return;
        cfg.sanitize();
        SharedPreferences p = prefs(ctx);
        int nextRev = p.getInt(KEY_CONFIG_REV, 0) + 1;
        SharedPreferences.Editor e = p.edit();

        e.putFloat(KEY_FISH_X, cfg.fishArea.left);
        e.putFloat(KEY_FISH_Y, cfg.fishArea.top);
        e.putFloat(KEY_FISH_W, cfg.fishArea.width);
        e.putFloat(KEY_FISH_H, cfg.fishArea.height);
        e.putFloat(KEY_HOLD_X, cfg.holdPin.x);
        e.putFloat(KEY_HOLD_Y, cfg.holdPin.y);
        e.putFloat(KEY_ROD_X, cfg.rodPin.x);
        e.putFloat(KEY_ROD_Y, cfg.rodPin.y);
        e.putFloat(KEY_PILL_X, cfg.pillTopLeft.x);
        e.putFloat(KEY_PILL_Y, cfg.pillTopLeft.y);

        e.putString(KEY_SELECTED_ROD, cfg.selectedRodName);
        e.putBoolean(KEY_FILTER_CUSTOM_RODS, cfg.filterCustomUiRods);
        e.putString(KEY_VISIBLE_CUSTOM_RODS, packLineList(cfg.visibleCustomRodNames));
        e.putString(KEY_CUSTOM_RODS_JSON, RodCatalogLoader.serializeUserRodsJson(cfg.customRods));

        e.putBoolean(KEY_AUTO_CAST, cfg.autoCast);
        e.putFloat(KEY_CAST_HOLD_SEC, (float) cfg.castHoldSeconds);
        e.putFloat(KEY_POST_CATCH_SEC, (float) cfg.postCatchDelaySeconds);
        e.putFloat(KEY_MAX_CATCH_SEC, (float) cfg.maxCatchTimeoutSeconds);
        e.putFloat(KEY_NO_BITE_SEC, (float) cfg.noBiteRecastTimeoutSeconds);
        e.putBoolean(KEY_DIM_WATCHDOG, cfg.enableScreenDimWatchdog);

        e.putString(KEY_ROD_SAFEGUARD, cfg.rodSafeguard.name());
        e.putInt(KEY_ROD_SAFEGUARD_FAILS, cfg.rodSafeguardFailedCasts);
        e.putFloat(KEY_ROD_SAFEGUARD_SETTLE, (float) cfg.rodSafeguardSettleSeconds);
        e.putBoolean(KEY_AUTO_DISMISS_MODAL, cfg.autoDismissModal);

        e.putInt(KEY_TARGET_FPS, cfg.targetFps);
        e.putInt(KEY_HOLD_SLICE_MS, cfg.holdSliceMs);
        e.putBoolean(KEY_SHOW_MINI_TRACKER, cfg.showMiniTrackerOnPill);

        e.putBoolean(KEY_GLOBAL_ENHANCED, cfg.globalEnhancedTracking);
        e.putInt(KEY_GLOBAL_TOL_BOOST, cfg.globalToleranceBoost);

        e.putFloat(KEY_KP, (float) cfg.kp);
        e.putFloat(KEY_KD, (float) cfg.kd);
        e.putFloat(KEY_DERIV_SMOOTH, (float) cfg.derivativeSmoothing);
        e.putFloat(KEY_DEADZONE_PX, (float) cfg.deadzonePx);
        e.putInt(KEY_MIN_SWITCH_MS, cfg.minSwitchIntervalMs);
        e.putFloat(KEY_PD_CLAMP, (float) cfg.pdClamp);
        e.putFloat(KEY_BOUNDARY_MARGIN, (float) cfg.boundaryMarginFactor);

        // Write sentinel rev last so listener fires cleanly on any config save
        e.putInt(KEY_CONFIG_REV, nextRev);
        e.apply();
    }

    public static void saveCalibrationGeometry(Context ctx, TrackingModels.NormRect fishArea,
            TrackingModels.NormPoint holdPin, TrackingModels.NormPoint rodPin,
            TrackingModels.NormPoint resetPillOrNull) {
        MacroConfig fresh = loadConfig(ctx);
        if (fishArea != null) fresh.fishArea = fishArea.copy();
        if (holdPin != null) fresh.holdPin = holdPin.copy();
        if (rodPin != null) fresh.rodPin = rodPin.copy();
        if (resetPillOrNull != null) fresh.pillTopLeft = resetPillOrNull.copy();
        saveConfig(ctx, fresh);
    }

    public static void savePillPosition(Context ctx, float normX, float normY) {
        // Save pill coordinates without bumping KEY_CONFIG_REV so dragging never forces an 80+ rod catalog reload
        prefs(ctx).edit()
                .putFloat(KEY_PILL_X, normX)
                .putFloat(KEY_PILL_Y, normY)
                .apply();
    }

    public static boolean wasNotifPermissionAsked(Context ctx) {
        return prefs(ctx).getBoolean(KEY_NOTIF_ASKED, false);
    }

    public static void markNotifPermissionAsked(Context ctx) {
        prefs(ctx).edit().putBoolean(KEY_NOTIF_ASKED, true).apply();
    }

    public static void registerListener(Context ctx, SharedPreferences.OnSharedPreferenceChangeListener listener) {
        prefs(ctx).registerOnSharedPreferenceChangeListener(listener);
    }

    public static void unregisterListener(Context ctx, SharedPreferences.OnSharedPreferenceChangeListener listener) {
        prefs(ctx).unregisterOnSharedPreferenceChangeListener(listener);
    }

    private static String packLineList(List<String> items) {
        if (items == null || items.isEmpty()) return "";
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < items.size(); i++) {
            String v = items.get(i);
            if (v == null || v.trim().isEmpty()) continue;
            if (sb.length() > 0) sb.append('\n');
            sb.append(v.replace('\n', ' ').trim());
        }
        return sb.toString();
    }

    private static List<String> unpackLineList(String packed) {
        List<String> out = new ArrayList<>();
        if (packed == null || packed.isEmpty()) return out;
        String[] parts = packed.split("\n");
        for (String part : parts) {
            String trimmed = part.trim();
            if (!trimmed.isEmpty()) out.add(trimmed);
        }
        return out;
    }

    private static String readAssetText(Context ctx, String assetName) {
        try (InputStream in = ctx.getAssets().open(assetName)) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buf = new byte[4096];
            int n;
            while ((n = in.read(buf)) > 0) {
                out.write(buf, 0, n);
            }
            return new String(out.toByteArray(), StandardCharsets.UTF_8);
        } catch (IOException ex) {
            return "";
        }
    }
}
