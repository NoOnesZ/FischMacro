package id.romulti.fisch;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.media.projection.MediaProjectionConfig;
import android.media.projection.MediaProjectionManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.text.Editable;
import android.text.InputType;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

import java.lang.ref.WeakReference;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

import id.romulti.fisch.core.MacroConfig;
import id.romulti.fisch.core.RodCatalogLoader;
import id.romulti.fisch.core.RodProfile;

/**
 * Clean dark-themed control panel for FischMacro Mobile (v1.0.0).
 * Fresh installs show Default UI only with "+ Add Rods..." for 80+ built-in Custom UIs,
 * live-syncs SharedPreferences & FischCaptureService state, launches non-blocking calibration chip,
 * and handles Android 15 forced Edge-to-Edge WindowInsets cleanly.
 */
public final class MainActivity extends Activity {
    private static final int REQ_MEDIA_PROJECTION = 4101;
    private static final int REQ_NOTIF_PERM = 4102;
    private static final String STATE_ADV_EXPANDED = "adv_expanded";

    private static CalibrationOverlay standaloneCalibration;

    private MacroConfig config;
    private boolean advancedExpanded = false;
    private boolean projectionRequestInFlight = false;
    private boolean serviceStartPending = false;
    private AlertDialog activeDialog;

    private TextView statusBadge;
    private TextView permAccessStatus;
    private TextView permOverlayStatus;
    private TextView permNotifStatus;
    private TextView activeRodTitle;
    private TextView activeRodMeta;
    private RodPreviewBarView rodPreviewBar;
    private TextView startStopButton;
    private LinearLayout advancedContent;
    private TextView advancedToggleHeader;

    private final List<TextView> castPowerBtns = new ArrayList<>();
    private final List<TextView> reelFeelBtns = new ArrayList<>();
    private final List<TextView> watchdogBtns = new ArrayList<>();
    private final List<TextView> safeguardBtns = new ArrayList<>();
    private final List<TextView> failsBtns = new ArrayList<>();
    private final List<TextView> settleBtns = new ArrayList<>();
    private final List<TextView> fpsBtns = new ArrayList<>();
    private final List<TextView> sliceBtns = new ArrayList<>();
    private final List<TextView> postCatchBtns = new ArrayList<>();
    private final List<TextView> tolBoostBtns = new ArrayList<>();

    private Switch autoCastSwitch;
    private Switch autoDismissSwitch;
    private Switch miniBarSwitch;
    private boolean bindingUi;
    private boolean savingOwnConfig;

    private final SharedPreferences.OnSharedPreferenceChangeListener prefsListener = (sp, key) -> {
        if (savingOwnConfig) return;
        // Keep in-memory config fresh if pill drag or calibration overlay saved geometry!
        runOnUiThread(() -> {
            if (!isFinishing() && !isDestroyed()) {
                config = FischPrefs.loadConfig(this);
                refreshUi();
            }
        });
    };

    private final FischCaptureService.StateListener serviceStateListener = () -> {
        serviceStartPending = false;
        if (!isFinishing() && !isDestroyed()) {
            refreshUi();
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        if (savedInstanceState != null) {
            advancedExpanded = savedInstanceState.getBoolean(STATE_ADV_EXPANDED, false);
        }
        config = FischPrefs.loadConfig(this);
        setContentView(buildRootView());
        refreshUi();
    }

    @Override
    protected void onSaveInstanceState(Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putBoolean(STATE_ADV_EXPANDED, advancedExpanded);
    }

    @Override
    protected void onStart() {
        super.onStart();
        FischPrefs.registerListener(this, prefsListener);
        FischCaptureService.setStateListener(serviceStateListener);
    }

    @Override
    protected void onStop() {
        FischPrefs.unregisterListener(this, prefsListener);
        FischCaptureService.setStateListener(null);
        super.onStop();
    }

    @Override
    protected void onResume() {
        super.onResume();
        FischTouchService.setHostActivityForeground(true);
        projectionRequestInFlight = false;
        if (FischCaptureService.isServiceRunning()) {
            serviceStartPending = false;
        }
        config = FischPrefs.loadConfig(this);
        refreshUi();
    }

    @Override
    protected void onPause() {
        FischTouchService.setHostActivityForeground(false);
        super.onPause();
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus) {
            config = FischPrefs.loadConfig(this);
            refreshUi();
        }
    }

    @Override
    protected void onDestroy() {
        if (activeDialog != null) {
            try {
                activeDialog.dismiss();
            } catch (Throwable ignored) {}
            activeDialog = null;
        }
        if (!isChangingConfigurations()) {
            dismissStandaloneCalibration();
        }
        super.onDestroy();
    }

    @Override
    @SuppressWarnings("deprecation")
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode == REQ_MEDIA_PROJECTION) {
            projectionRequestInFlight = false;
            if (resultCode == Activity.RESULT_OK && data != null) {
                dismissStandaloneCalibration();
                Intent svc = new Intent(this, FischCaptureService.class);
                svc.setAction(FischCaptureService.ACTION_START_STANDBY);
                svc.putExtra(FischCaptureService.EXTRA_RESULT_CODE, resultCode);
                svc.putExtra(FischCaptureService.EXTRA_RESULT_DATA, data);
                try {
                    serviceStartPending = true;
                    startForegroundService(svc);
                    Toast.makeText(this, "Floating pill ready! Switch to Roblox (landscape) and tap Start.",
                            Toast.LENGTH_LONG).show();
                    getWindow().getDecorView().postDelayed(() -> {
                        serviceStartPending = false;
                        if (!isFinishing() && !isDestroyed()) refreshUi();
                    }, 1200L);
                } catch (RuntimeException ex) {
                    serviceStartPending = false;
                    Toast.makeText(this, "Unable to start capture service right now. Please try again.",
                            Toast.LENGTH_LONG).show();
                }
            } else {
                Toast.makeText(this, "Screen capture permission was cancelled.", Toast.LENGTH_SHORT).show();
            }
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode == REQ_NOTIF_PERM) {
            refreshUi();
        }
    }

    @SuppressWarnings("deprecation")
    private View buildRootView() {
        LinearLayout outer = new LinearLayout(this);
        outer.setOrientation(LinearLayout.VERTICAL);
        outer.setBackgroundColor(Color.parseColor("#0F172A"));

        outer.setOnApplyWindowInsetsListener((v, insets) -> {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(bars.left, bars.top, bars.right, bars.bottom);
            } else {
                v.setPadding(
                        insets.getSystemWindowInsetLeft(),
                        insets.getSystemWindowInsetTop(),
                        insets.getSystemWindowInsetRight(),
                        insets.getSystemWindowInsetBottom()
                );
            }
            return insets;
        });

        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        LinearLayout content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        content.setPadding(dp(16), dp(14), dp(16), dp(18));

        content.addView(buildHeader());
        content.addView(spacer(12));
        content.addView(buildPermissionsCard());
        content.addView(spacer(12));
        content.addView(buildRodCard());
        content.addView(spacer(12));
        content.addView(buildQuickSettingsCard());
        content.addView(spacer(12));
        content.addView(buildAdvancedCard());
        content.addView(spacer(12));

        TextView tip = new TextView(this);
        tip.setText("Tip: Mobile runs Auto-Reel directly (no Shake needed). Keep Roblox in Landscape and align the red box once over the Fisch bar.");
        tip.setTextColor(Color.parseColor("#94A3B8"));
        tip.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        tip.setPadding(dp(4), 0, dp(4), dp(6));
        content.addView(tip);

        scroll.addView(content);
        outer.addView(scroll, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        outer.addView(buildFooterBar());
        return outer;
    }

    private View buildHeader() {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);

        LinearLayout left = new LinearLayout(this);
        left.setOrientation(LinearLayout.VERTICAL);
        TextView title = new TextView(this);
        title.setText("FischMacro Mobile");
        title.setTextColor(Color.parseColor("#F8FAFC"));
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 20f);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        left.addView(title);

        TextView sub = new TextView(this);
        sub.setText("v" + MacroConfig.APP_VERSION + " · Auto-Reel PD Engine (PC v1.0.13 Parity)");
        sub.setTextColor(Color.parseColor("#38BDF8"));
        sub.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        left.addView(sub);

        row.addView(left, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        statusBadge = new TextView(this);
        statusBadge.setText("Stopped");
        statusBadge.setTextColor(Color.WHITE);
        statusBadge.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        statusBadge.setTypeface(Typeface.DEFAULT_BOLD);
        statusBadge.setPadding(dp(10), dp(5), dp(10), dp(5));
        statusBadge.setBackground(roundedBg("#334155", 14));
        row.addView(statusBadge);
        return row;
    }

    private View buildPermissionsCard() {
        LinearLayout card = makeCard("PERMISSIONS");

        LinearLayout row1 = makePermRow("Accessibility Touch Service", "Required for continuous Cast & Reel hold",
                v -> openAccessibilitySettings());
        permAccessStatus = (TextView) row1.getTag();
        card.addView(row1);

        TextView hint = new TextView(this);
        hint.setText("Android 13+: If grayed out, open App Info -> ⋮ -> Allow restricted settings.");
        hint.setTextColor(Color.parseColor("#94A3B8"));
        hint.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11f);
        hint.setPadding(0, dp(2), 0, dp(8));
        card.addView(hint);

        LinearLayout row2 = makePermRow("Display Over Other Apps", "Floating pill & red box calibration",
                v -> openOverlaySettings());
        permOverlayStatus = (TextView) row2.getTag();
        card.addView(row2);
        card.addView(spacer(6));

        LinearLayout row3 = makePermRow("Notifications (Android 13+)", "Keeps foreground screen capture alive",
                v -> requestNotificationPermission());
        permNotifStatus = (TextView) row3.getTag();
        card.addView(row3);

        return card;
    }

    private View buildRodCard() {
        LinearLayout card = makeCard("STEP 1 · ROD PROFILE");

        LinearLayout selectorRow = new LinearLayout(this);
        selectorRow.setOrientation(LinearLayout.HORIZONTAL);
        selectorRow.setGravity(Gravity.CENTER_VERTICAL);
        selectorRow.setPadding(dp(12), dp(10), dp(12), dp(10));
        selectorRow.setBackground(roundedStrokeBg("#0F172A", "#334155", 10));
        selectorRow.setOnClickListener(v -> showActiveRodPickerDialog());

        LinearLayout info = new LinearLayout(this);
        info.setOrientation(LinearLayout.VERTICAL);
        activeRodTitle = new TextView(this);
        activeRodTitle.setTextColor(Color.parseColor("#F8FAFC"));
        activeRodTitle.setTextSize(TypedValue.COMPLEX_UNIT_SP, 15f);
        activeRodTitle.setTypeface(Typeface.DEFAULT_BOLD);
        info.addView(activeRodTitle);

        activeRodMeta = new TextView(this);
        activeRodMeta.setTextColor(Color.parseColor("#94A3B8"));
        activeRodMeta.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        info.addView(activeRodMeta);

        selectorRow.addView(info, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView chevron = new TextView(this);
        chevron.setText("Switch ▾");
        chevron.setTextColor(Color.parseColor("#38BDF8"));
        chevron.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        chevron.setTypeface(Typeface.DEFAULT_BOLD);
        selectorRow.addView(chevron);

        card.addView(selectorRow);
        card.addView(spacer(10));

        rodPreviewBar = new RodPreviewBarView(this);
        card.addView(rodPreviewBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(26)));
        card.addView(spacer(10));

        LinearLayout btnRow = new LinearLayout(this);
        btnRow.setOrientation(LinearLayout.HORIZONTAL);

        TextView addRodsBtn = makeActionButton("+ Add Rods...", "#0284C7");
        addRodsBtn.setOnClickListener(v -> showAddCustomRodsDialog());
        btnRow.addView(addRodsBtn, new LinearLayout.LayoutParams(0, dp(44), 1f));

        View gap = new View(this);
        btnRow.addView(gap, new LinearLayout.LayoutParams(dp(8), dp(1)));

        TextView editColorsBtn = makeActionButton("Edit Colors", "#334155");
        editColorsBtn.setOnClickListener(v -> showEditColorsDialog());
        btnRow.addView(editColorsBtn, new LinearLayout.LayoutParams(0, dp(44), 1f));

        card.addView(btnRow);
        return card;
    }

    private View buildQuickSettingsCard() {
        LinearLayout card = makeCard("STEP 2 · AUTO-REEL SETTINGS");

        autoCastSwitch = addSwitchRow(card, "Auto-Cast", "Holds HOLD pin automatically & watches CastMeter",
                checked -> {
                    config.autoCast = checked;
                    saveConfig();
                });

        card.addView(makeFieldLabel("Cast Power (Hold Time)"));
        card.addView(makeSegmentRow(new String[]{"Light 0.75s", "Normal 0.95s", "Far 1.30s"}, castPowerBtns, idx -> {
            config.castHoldSeconds = idx == 0 ? 0.75 : (idx == 2 ? 1.30 : 0.95);
            saveConfig();
            refreshUi();
        }));

        card.addView(makeFieldLabel("Reeling Feel (PD Response)"));
        card.addView(makeSegmentRow(new String[]{"Calm", "Balanced", "Fast Fish"}, reelFeelBtns, idx -> {
            config.applyReelFeelPreset(idx);
            saveConfig();
            refreshUi();
        }));

        card.addView(makeFieldLabel("Recast Watchdog (No Bite Timeout)"));
        card.addView(makeSegmentRow(new String[]{"5.0s", "7.5s", "10.0s"}, watchdogBtns, idx -> {
            config.noBiteRecastTimeoutSeconds = idx == 0 ? 5.0 : (idx == 2 ? 10.0 : 7.5);
            saveConfig();
            refreshUi();
        }));

        return card;
    }

    private View buildAdvancedCard() {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setPadding(dp(14), dp(12), dp(14), dp(12));
        card.setBackground(roundedStrokeBg("#1E293B", "#334155", 14));

        advancedToggleHeader = new TextView(this);
        advancedToggleHeader.setText("STEP 3 · SAFEGUARDS & TUNING  ▸");
        advancedToggleHeader.setTextColor(Color.parseColor("#38BDF8"));
        advancedToggleHeader.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        advancedToggleHeader.setTypeface(Typeface.DEFAULT_BOLD);
        advancedToggleHeader.setPadding(0, dp(4), 0, dp(4));
        advancedToggleHeader.setOnClickListener(v -> {
            advancedExpanded = !advancedExpanded;
            refreshUi();
        });
        card.addView(advancedToggleHeader);

        advancedContent = new LinearLayout(this);
        advancedContent.setOrientation(LinearLayout.VERTICAL);
        advancedContent.setVisibility(View.GONE);

        advancedContent.addView(makeFieldLabel("Rod Safeguard (Nuke / Stuck Unequip Recovery)"));
        advancedContent.addView(makeSegmentRow(new String[]{"Off", "On Stuck/Nuke", "Every Cast"}, safeguardBtns, idx -> {
            config.rodSafeguard = idx == 0 ? MacroConfig.RodSafeguardMode.OFF
                    : (idx == 2 ? MacroConfig.RodSafeguardMode.BEFORE_EVERY_CAST : MacroConfig.RodSafeguardMode.ON_STUCK_OR_NUKE);
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(makeFieldLabel("Failed Casts Before Rod Recovery"));
        advancedContent.addView(makeSegmentRow(new String[]{"1", "2", "3", "4", "6"}, failsBtns, idx -> {
            int[] vals = {1, 2, 3, 4, 6};
            config.rodSafeguardFailedCasts = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(makeFieldLabel("Rod Equip Settle Delay"));
        advancedContent.addView(makeSegmentRow(new String[]{"0.30s", "0.45s", "0.75s"}, settleBtns, idx -> {
            double[] vals = {0.30, 0.45, 0.75};
            config.rodSafeguardSettleSeconds = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(spacer(6));
        autoDismissSwitch = addSwitchRow(advancedContent, "Auto-Dismiss Disconnect / Error Popup",
                "Optional (OFF by default). Auto-locates Reconnect or OK visually, never taps Leave.",
                checked -> {
                    config.autoDismissModal = checked;
                    saveConfig();
                });

        advancedContent.addView(makeFieldLabel("Capture FPS (Battery vs Smoothness)"));
        advancedContent.addView(makeSegmentRow(new String[]{"30 FPS", "45 FPS", "60 FPS"}, fpsBtns, idx -> {
            int[] vals = {30, 45, 60};
            config.targetFps = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(makeFieldLabel("Touch Hold Slice (Lower = Snappier Release)"));
        advancedContent.addView(makeSegmentRow(new String[]{"30ms", "40ms", "50ms", "60ms"}, sliceBtns, idx -> {
            int[] vals = {30, 40, 50, 60};
            config.holdSliceMs = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(makeFieldLabel("Post-Catch Delay Before Next Cast"));
        advancedContent.addView(makeSegmentRow(new String[]{"1.0s", "1.6s", "2.2s"}, postCatchBtns, idx -> {
            double[] vals = {1.0, 1.6, 2.2};
            config.postCatchDelaySeconds = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(makeFieldLabel("Global Color Tolerance Boost"));
        advancedContent.addView(makeSegmentRow(new String[]{"0", "+6", "+12", "+18"}, tolBoostBtns, idx -> {
            int[] vals = {0, 6, 12, 18};
            config.globalToleranceBoost = vals[idx];
            saveConfig();
            refreshUi();
        }));

        advancedContent.addView(spacer(6));
        miniBarSwitch = addSwitchRow(advancedContent, "Show Live Mini-Bar on Pill",
                "Optional compact bar under floating pill (OFF by default)",
                checked -> {
                    config.showMiniTrackerOnPill = checked;
                    saveConfig();
                });

        card.addView(advancedContent);
        return card;
    }

    private View buildFooterBar() {
        LinearLayout bar = new LinearLayout(this);
        bar.setOrientation(LinearLayout.HORIZONTAL);
        bar.setPadding(dp(16), dp(10), dp(16), dp(14));
        bar.setBackgroundColor(Color.parseColor("#0B1220"));

        TextView calBtn = makeActionButton("Calibrate Overlay", "#1D4ED8");
        calBtn.setOnClickListener(v -> onCalibrateClicked());
        bar.addView(calBtn, new LinearLayout.LayoutParams(0, dp(48), 1f));

        View gap = new View(this);
        bar.addView(gap, new LinearLayout.LayoutParams(dp(10), dp(1)));

        startStopButton = makeActionButton("Start Floating Macro", "#16A34A");
        startStopButton.setOnClickListener(v -> onStartStopClicked());
        bar.addView(startStopButton, new LinearLayout.LayoutParams(0, dp(48), 1.3f));

        return bar;
    }

    private void refreshUi() {
        bindingUi = true;
        try {
            boolean running = FischCaptureService.isServiceRunning();
            boolean active = FischCaptureService.isMacroActive();
            if (active) {
                statusBadge.setText("Running");
                statusBadge.setBackground(roundedBg("#16A34A", 14));
            } else if (running) {
                statusBadge.setText("Standby");
                statusBadge.setBackground(roundedBg("#0284C7", 14));
            } else {
                statusBadge.setText("Stopped");
                statusBadge.setBackground(roundedBg("#334155", 14));
            }

            boolean accessOk = FischTouchService.isServiceConnected();
            updatePermBadge(permAccessStatus, accessOk, "Enabled", "Enable");

            boolean overlayOk = Settings.canDrawOverlays(this);
            updatePermBadge(permOverlayStatus, overlayOk, "Enabled", "Enable");

            boolean notifOk = Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU
                    || checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED;
            updatePermBadge(permNotifStatus, notifOk, "Enabled", "Allow");

            List<RodProfile> full = FischPrefs.buildFullCatalog(this, config);
            RodProfile activeRod = RodCatalogLoader.resolveByName(full, config.selectedRodName);
            int visibleCount = 0;
            for (RodProfile r : full) {
                if (config.isCustomUiRodVisible(r)) visibleCount++;
            }
            activeRodTitle.setText(activeRod.name + (activeRod.isUserCreated ? " [Mine]" : ""));
            activeRodMeta.setText((activeRod.hasCustomUi ? "Custom UI" : "Standard Default UI")
                    + " · " + visibleCount + " rod" + (visibleCount == 1 ? "" : "s") + " in list");
            rodPreviewBar.setRod(activeRod);

            autoCastSwitch.setChecked(config.autoCast);
            autoDismissSwitch.setChecked(config.autoDismissModal);
            miniBarSwitch.setChecked(config.showMiniTrackerOnPill);

            int castIdx = config.castHoldSeconds <= 0.82 ? 0 : (config.castHoldSeconds >= 1.15 ? 2 : 1);
            highlightSegment(castPowerBtns, castIdx);
            highlightSegment(reelFeelBtns, config.getReelFeelPreset());
            int wdIdx = config.noBiteRecastTimeoutSeconds <= 6.0 ? 0 : (config.noBiteRecastTimeoutSeconds >= 9.0 ? 2 : 1);
            highlightSegment(watchdogBtns, wdIdx);

            int sgIdx = config.rodSafeguard == MacroConfig.RodSafeguardMode.OFF ? 0
                    : (config.rodSafeguard == MacroConfig.RodSafeguardMode.BEFORE_EVERY_CAST ? 2 : 1);
            highlightSegment(safeguardBtns, sgIdx);

            int fIdx = config.rodSafeguardFailedCasts <= 1 ? 0
                    : (config.rodSafeguardFailedCasts == 2 ? 1
                    : (config.rodSafeguardFailedCasts == 3 ? 2
                    : (config.rodSafeguardFailedCasts == 4 ? 3 : 4)));
            highlightSegment(failsBtns, fIdx);

            int stIdx = config.rodSafeguardSettleSeconds <= 0.36 ? 0
                    : (config.rodSafeguardSettleSeconds >= 0.60 ? 2 : 1);
            highlightSegment(settleBtns, stIdx);

            int fpsIdx = config.targetFps <= 35 ? 0 : (config.targetFps <= 50 ? 1 : 2);
            highlightSegment(fpsBtns, fpsIdx);

            int slIdx = config.holdSliceMs <= 34 ? 0 : (config.holdSliceMs <= 44 ? 1 : (config.holdSliceMs <= 54 ? 2 : 3));
            highlightSegment(sliceBtns, slIdx);

            int pcIdx = config.postCatchDelaySeconds <= 1.25 ? 0 : (config.postCatchDelaySeconds >= 1.95 ? 2 : 1);
            highlightSegment(postCatchBtns, pcIdx);

            int tbIdx = config.globalToleranceBoost <= 2 ? 0 : (config.globalToleranceBoost <= 8 ? 1 : (config.globalToleranceBoost <= 14 ? 2 : 3));
            highlightSegment(tolBoostBtns, tbIdx);

            advancedContent.setVisibility(advancedExpanded ? View.VISIBLE : View.GONE);
            advancedToggleHeader.setText(advancedExpanded
                    ? "STEP 3 · SAFEGUARDS & TUNING  ▾"
                    : "STEP 3 · SAFEGUARDS & TUNING  ▸");

            if (running) {
                startStopButton.setText("Stop Floating Macro");
                startStopButton.setBackground(roundedBg("#DC2626", 12));
            } else {
                startStopButton.setText("Start Floating Macro");
                startStopButton.setBackground(roundedBg("#16A34A", 12));
            }
        } finally {
            bindingUi = false;
        }
    }

    private void onCalibrateClicked() {
        if (!Settings.canDrawOverlays(this)) {
            Toast.makeText(this, "Enable 'Display Over Other Apps' first to calibrate overlay.", Toast.LENGTH_SHORT).show();
            openOverlaySettings();
            return;
        }
        // Use non-blocking launcher chip + minimize MainActivity so user can switch to Roblox freely!
        if (FischCaptureService.isServiceRunning()) {
            Intent i = new Intent(this, FischCaptureService.class);
            i.setAction(FischCaptureService.ACTION_OPEN_CALIBRATION);
            i.putExtra(FischCaptureService.EXTRA_USE_LAUNCHER_CHIP, true);
            startService(i);
            Toast.makeText(this, "Open Roblox (landscape), then tap the blue chip to align the red box.", Toast.LENGTH_LONG).show();
            moveTaskToBack(true);
            return;
        }
        dismissStandaloneCalibration();
        WeakReference<MainActivity> actRef = new WeakReference<>(this);
        final CalibrationOverlay[] created = new CalibrationOverlay[1];
        created[0] = new CalibrationOverlay(getApplicationContext(), saved -> {
            if (standaloneCalibration == created[0]) {
                standaloneCalibration = null;
            }
            MainActivity act = actRef.get();
            if (act != null && !act.isFinishing() && !act.isDestroyed()) {
                act.runOnUiThread(() -> {
                    act.config = FischPrefs.loadConfig(act);
                    act.refreshUi();
                });
            }
        });
        standaloneCalibration = created[0];
        created[0].showLauncherChip();
        Toast.makeText(this, "Open Roblox (landscape), then tap the blue chip to align the red box.", Toast.LENGTH_LONG).show();
        moveTaskToBack(true);
    }

    private static void dismissStandaloneCalibration() {
        CalibrationOverlay ov = standaloneCalibration;
        standaloneCalibration = null;
        if (ov != null) ov.dismiss(false);
    }

    @SuppressWarnings("deprecation")
    private void onStartStopClicked() {
        if (FischCaptureService.isServiceRunning()) {
            Intent stop = new Intent(this, FischCaptureService.class);
            stop.setAction(FischCaptureService.ACTION_STOP_SERVICE);
            startService(stop);
            return;
        }
        if (projectionRequestInFlight || serviceStartPending) return;
        if (!FischTouchService.isServiceConnected()) {
            Toast.makeText(this, "Enable Accessibility Touch Service first.", Toast.LENGTH_SHORT).show();
            openAccessibilitySettings();
            return;
        }
        if (!Settings.canDrawOverlays(this)) {
            Toast.makeText(this, "Enable Display Over Other Apps first.", Toast.LENGTH_SHORT).show();
            openOverlaySettings();
            return;
        }
        MediaProjectionManager mpm = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
        if (mpm == null) {
            Toast.makeText(this, "Screen capture unavailable on this device.", Toast.LENGTH_SHORT).show();
            return;
        }
        projectionRequestInFlight = true;
        Intent captureIntent;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            captureIntent = mpm.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay());
        } else {
            captureIntent = mpm.createScreenCaptureIntent();
        }
        try {
            startActivityForResult(captureIntent, REQ_MEDIA_PROJECTION);
        } catch (RuntimeException ex) {
            projectionRequestInFlight = false;
            Toast.makeText(this, "Screen capture request failed on this device.", Toast.LENGTH_LONG).show();
        }
    }

    private AlertDialog.Builder darkDialogBuilder() {
        return new AlertDialog.Builder(this, android.R.style.Theme_Material_Dialog_Alert);
    }

    private void showTrackedDialog(AlertDialog dialog) {
        if (activeDialog != null) {
            try {
                activeDialog.dismiss();
            } catch (Throwable ignored) {}
        }
        activeDialog = dialog;
        dialog.show();
    }

    private void showActiveRodPickerDialog() {
        List<RodProfile> full = FischPrefs.buildFullCatalog(this, config);
        List<RodProfile> visible = new ArrayList<>();
        for (RodProfile r : full) {
            if (config.isCustomUiRodVisible(r)) visible.add(r);
        }
        String[] labels = new String[visible.size()];
        int checked = 0;
        for (int i = 0; i < visible.size(); i++) {
            RodProfile r = visible.get(i);
            labels[i] = r.name + (r.isUserCreated ? " [Mine]" : (r.hasCustomUi ? "" : " (Standard)"));
            if (r.name.equalsIgnoreCase(config.selectedRodName)) checked = i;
        }

        AlertDialog dlg = darkDialogBuilder()
                .setTitle("Select Active Rod (" + visible.size() + " visible)")
                .setSingleChoiceItems(labels, checked, (dialog, which) -> {
                    config.selectedRodName = visible.get(which).name;
                    saveConfig();
                    refreshUi();
                    dialog.dismiss();
                })
                .setNeutralButton("+ Add Rods...", (d, w) -> showAddCustomRodsDialog())
                .setNegativeButton("Close", null)
                .create();
        showTrackedDialog(dlg);
    }

    private void showAddCustomRodsDialog() {
        List<RodProfile> builtIn = FischPrefs.loadBuiltInRods(this);
        List<RodProfile> customUiRods = new ArrayList<>();
        Set<String> validKeys = new LinkedHashSet<>();
        for (RodProfile r : builtIn) {
            if (r.hasCustomUi && !RodProfile.DEFAULT_UI_NAME.equalsIgnoreCase(r.name)) {
                customUiRods.add(r);
                validKeys.add(r.name.toLowerCase(Locale.US));
            }
        }
        Set<String> selected = new LinkedHashSet<>();
        if (!config.filterCustomUiRods) {
            selected.addAll(validKeys);
        } else {
            for (String s : config.visibleCustomRodNames) {
                String k = s.toLowerCase(Locale.US);
                if (validKeys.contains(k)) selected.add(k);
            }
        }

        LinearLayout container = new LinearLayout(this);
        container.setOrientation(LinearLayout.VERTICAL);
        container.setPadding(dp(16), dp(10), dp(16), dp(6));

        EditText search = new EditText(this);
        search.setHint("Search " + customUiRods.size() + " Custom UI rods...");
        search.setTextColor(Color.parseColor("#F8FAFC"));
        search.setHintTextColor(Color.parseColor("#94A3B8"));
        search.setSingleLine(true);
        container.addView(search);

        LinearLayout quickBtns = new LinearLayout(this);
        quickBtns.setOrientation(LinearLayout.HORIZONTAL);
        quickBtns.setPadding(0, dp(6), 0, dp(6));

        TextView noneBtn = makeActionButton("Default Only", "#475569");
        TextView allBtn = makeActionButton("Show All (" + customUiRods.size() + ")", "#0284C7");
        quickBtns.addView(noneBtn, new LinearLayout.LayoutParams(0, dp(38), 1f));
        quickBtns.addView(new View(this), new LinearLayout.LayoutParams(dp(8), dp(1)));
        quickBtns.addView(allBtn, new LinearLayout.LayoutParams(0, dp(38), 1f));
        container.addView(quickBtns);

        // Dynamic scroll height adapts cleanly to landscape & IME keyboard without clipping Apply/Cancel!
        int dispH = getResources().getDisplayMetrics().heightPixels;
        int scrollH = Math.max(dp(140), Math.min(dp(280), Math.round(dispH * 0.36f)));

        ScrollView listScroll = new ScrollView(this);
        LinearLayout listBox = new LinearLayout(this);
        listBox.setOrientation(LinearLayout.VERTICAL);

        // Pre-build CheckBoxes once and filter via View.VISIBLE/GONE (zero churn per keystroke!)
        final List<CheckBox> boxes = new ArrayList<>(customUiRods.size());
        final List<String> lowerNames = new ArrayList<>(customUiRods.size());
        final boolean[] syncingChecks = new boolean[]{false};

        for (RodProfile rod : customUiRods) {
            String key = rod.name.toLowerCase(Locale.US);
            CheckBox cb = new CheckBox(this);
            cb.setText(rod.name);
            cb.setTextColor(Color.parseColor("#F8FAFC"));
            cb.setChecked(selected.contains(key));
            cb.setOnCheckedChangeListener((btn, isChecked) -> {
                if (syncingChecks[0]) return;
                if (isChecked) selected.add(key);
                else selected.remove(key);
            });
            listBox.addView(cb);
            boxes.add(cb);
            lowerNames.add(key);
        }

        listScroll.addView(listBox);
        container.addView(listScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, scrollH));

        Runnable applyFilter = () -> {
            String q = search.getText().toString().trim().toLowerCase(Locale.US);
            for (int i = 0; i < boxes.size(); i++) {
                boolean match = q.isEmpty() || lowerNames.get(i).contains(q);
                boxes.get(i).setVisibility(match ? View.VISIBLE : View.GONE);
            }
        };

        noneBtn.setOnClickListener(v -> {
            selected.clear();
            syncingChecks[0] = true;
            for (CheckBox cb : boxes) cb.setChecked(false);
            syncingChecks[0] = false;
        });
        allBtn.setOnClickListener(v -> {
            selected.addAll(validKeys);
            syncingChecks[0] = true;
            for (CheckBox cb : boxes) cb.setChecked(true);
            syncingChecks[0] = false;
        });
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) { applyFilter.run(); }
            @Override public void afterTextChanged(Editable s) {}
        });

        AlertDialog dlg = darkDialogBuilder()
                .setTitle("Choose Custom UI Rods")
                .setView(container)
                .setPositiveButton("Apply", (d, w) -> {
                    if (selected.size() >= customUiRods.size()) {
                        config.filterCustomUiRods = false;
                        config.visibleCustomRodNames.clear();
                    } else {
                        config.filterCustomUiRods = true;
                        config.visibleCustomRodNames.clear();
                        for (RodProfile r : customUiRods) {
                            if (selected.contains(r.name.toLowerCase(Locale.US))) {
                                config.visibleCustomRodNames.add(r.name);
                            }
                        }
                    }
                    List<RodProfile> full = FischPrefs.buildFullCatalog(this, config);
                    RodProfile active = RodCatalogLoader.resolveByName(full, config.selectedRodName);
                    if (!config.isCustomUiRodVisible(active)) {
                        config.selectedRodName = RodProfile.DEFAULT_UI_NAME;
                    }
                    saveConfig();
                    refreshUi();
                })
                .setNegativeButton("Cancel", null)
                .create();
        showTrackedDialog(dlg);
    }

    private void showEditColorsDialog() {
        List<RodProfile> full = FischPrefs.buildFullCatalog(this, config);
        RodProfile active = RodCatalogLoader.resolveByName(full, config.selectedRodName).copy();

        ScrollView scroll = new ScrollView(this);
        LinearLayout form = new LinearLayout(this);
        form.setOrientation(LinearLayout.VERTICAL);
        form.setPadding(dp(18), dp(12), dp(18), dp(8));

        EditText nameEt = addFormEdit(form, "Profile Name", active.name, InputType.TYPE_CLASS_TEXT);
        EditText tgtEt = addFormEdit(form, "Fish Line Color (#RRGGBB)", RodProfile.toHex(active.targetLineColor, false), InputType.TYPE_CLASS_TEXT);
        EditText b1Et = addFormEdit(form, "Control Bar Color 1 (#RRGGBB)", RodProfile.toHex(active.boxColor1, false), InputType.TYPE_CLASS_TEXT);
        EditText b2Et = addFormEdit(form, "Control Bar Color 2 (#RRGGBB or None)", RodProfile.toHex(active.boxColor2, true), InputType.TYPE_CLASS_TEXT);
        EditText b3Et = addFormEdit(form, "Control Bar Color 3 (#RRGGBB or None)", RodProfile.toHex(active.boxColor3, true), InputType.TYPE_CLASS_TEXT);
        EditText trkEt = addFormEdit(form, "Track Color (#RRGGBB or None)", RodProfile.toHex(active.trackColor, true), InputType.TYPE_CLASS_TEXT);
        EditText tTolEt = addFormEdit(form, "Fish Line Tolerance (0–45)", String.valueOf(active.targetLineTolerance), InputType.TYPE_CLASS_NUMBER);
        EditText bTolEt = addFormEdit(form, "Control Bar Tolerance (0–45)", String.valueOf(active.boxColorTolerance), InputType.TYPE_CLASS_NUMBER);

        CheckBox dimCb = new CheckBox(this);
        dimCb.setText("Adaptive Dimming");
        dimCb.setTextColor(Color.parseColor("#F8FAFC"));
        dimCb.setChecked(active.adaptiveDimming);
        form.addView(dimCb);

        CheckBox contrastCb = new CheckBox(this);
        contrastCb.setText("Contrast Fallback");
        contrastCb.setTextColor(Color.parseColor("#F8FAFC"));
        contrastCb.setChecked(active.useContrastFallback);
        form.addView(contrastCb);

        scroll.addView(form);

        AlertDialog.Builder b = darkDialogBuilder()
                .setTitle("Edit Rod Colors: " + active.name)
                .setView(scroll)
                .setPositiveButton("Save", (d, w) -> {
                    String newName = nameEt.getText().toString().trim();
                    if (newName.isEmpty()) newName = active.name;

                    String tgtRaw = tgtEt.getText().toString();
                    String b1Raw = b1Et.getText().toString();
                    String b2Raw = b2Et.getText().toString();
                    String b3Raw = b3Et.getText().toString();
                    String trkRaw = trkEt.getText().toString();

                    boolean hadInvalidHex = !RodProfile.isValidHex(tgtRaw, false)
                            || !RodProfile.isValidHex(b1Raw, false)
                            || !RodProfile.isValidHex(b2Raw, true)
                            || !RodProfile.isValidHex(b3Raw, true)
                            || !RodProfile.isValidHex(trkRaw, true);

                    RodProfile edited = active.copy();
                    edited.name = newName;
                    edited.targetLineColor = RodProfile.parseHex(tgtRaw, active.targetLineColor);
                    edited.boxColor1 = RodProfile.parseHex(b1Raw, active.boxColor1);
                    edited.boxColor2 = RodProfile.parseOptionalHex(b2Raw, active.boxColor2);
                    edited.boxColor3 = RodProfile.parseOptionalHex(b3Raw, active.boxColor3);
                    edited.trackColor = RodProfile.parseOptionalHex(trkRaw, active.trackColor);
                    edited.targetLineTolerance = parseIntClamped(tTolEt.getText().toString(), active.targetLineTolerance, 0, 45);
                    edited.boxColorTolerance = parseIntClamped(bTolEt.getText().toString(), active.boxColorTolerance, 0, 45);
                    edited.adaptiveDimming = dimCb.isChecked();
                    edited.useContrastFallback = contrastCb.isChecked();
                    edited.isUserCreated = !isBuiltInName(newName);
                    edited.hasCustomUi = !RodProfile.DEFAULT_UI_NAME.equalsIgnoreCase(newName);

                    // If renaming an existing user-created [Mine] rod, remove the old name instead of duplicating!
                    if (active.isUserCreated && !isBuiltInName(active.name)
                            && !newName.equalsIgnoreCase(active.name)) {
                        removeCustomRodByName(active.name);
                    }
                    upsertCustomRod(edited);
                    config.selectedRodName = edited.name;
                    config.ensureCustomUiRodVisible(edited);
                    saveConfig();
                    refreshUi();
                    if (hadInvalidHex) {
                        Toast.makeText(this, "Invalid hex color skipped — kept previous value.", Toast.LENGTH_LONG).show();
                    }
                })
                .setNegativeButton("Cancel", null);

        if (active.isUserCreated && !isBuiltInName(active.name)) {
            b.setNeutralButton("Delete [Mine]", (d, w) -> {
                removeCustomRodByName(active.name);
                config.selectedRodName = RodProfile.DEFAULT_UI_NAME;
                saveConfig();
                refreshUi();
            });
        } else if (hasCustomOverrideFor(active.name)) {
            b.setNeutralButton("Reset to Built-In", (d, w) -> {
                removeCustomRodByName(active.name);
                saveConfig();
                refreshUi();
            });
        }

        showTrackedDialog(b.create());
    }

    private boolean isBuiltInName(String name) {
        for (RodProfile r : FischPrefs.loadBuiltInRods(this)) {
            if (r.name.equalsIgnoreCase(name)) return true;
        }
        return false;
    }

    private boolean hasCustomOverrideFor(String name) {
        for (RodProfile r : config.customRods) {
            if (r.name.equalsIgnoreCase(name)) return true;
        }
        return false;
    }

    private void upsertCustomRod(RodProfile edited) {
        for (int i = 0; i < config.customRods.size(); i++) {
            if (config.customRods.get(i).name.equalsIgnoreCase(edited.name)) {
                config.customRods.set(i, edited);
                return;
            }
        }
        config.customRods.add(edited);
    }

    private void removeCustomRodByName(String name) {
        for (int i = config.customRods.size() - 1; i >= 0; i--) {
            if (config.customRods.get(i).name.equalsIgnoreCase(name)) {
                config.customRods.remove(i);
            }
        }
    }

    private void saveConfig() {
        // Merge latest saved overlay geometry before writing so pill drags/calibration are NEVER clobbered!
        MacroConfig latest = FischPrefs.loadConfig(this);
        config.fishArea = latest.fishArea;
        config.holdPin = latest.holdPin;
        config.rodPin = latest.rodPin;
        config.pillTopLeft = latest.pillTopLeft;

        savingOwnConfig = true;
        try {
            FischPrefs.saveConfig(this, config);
        } finally {
            savingOwnConfig = false;
        }
    }

    private void openAccessibilitySettings() {
        try {
            startActivity(new Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS));
        } catch (Throwable ex) {
            Toast.makeText(this, "Open Android Settings -> Accessibility -> FischMacro Mobile.", Toast.LENGTH_LONG).show();
        }
    }

    private void openOverlaySettings() {
        try {
            startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION, Uri.parse("package:" + getPackageName())));
        } catch (Throwable ex) {
            try {
                startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION));
            } catch (Throwable ex2) {
                Toast.makeText(this, "Open Android Settings -> Apps -> Special access -> Display over other apps.", Toast.LENGTH_LONG).show();
            }
        }
    }

    private void requestNotificationPermission() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED) {
                Toast.makeText(this, "Notifications already allowed.", Toast.LENGTH_SHORT).show();
                return;
            }
            if (FischPrefs.wasNotifPermissionAsked(this)
                    && !shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS)) {
                try {
                    Intent i = new Intent(Settings.ACTION_APP_NOTIFICATION_SETTINGS);
                    i.putExtra(Settings.EXTRA_APP_PACKAGE, getPackageName());
                    startActivity(i);
                    return;
                } catch (Throwable ignored) {}
            }
            FischPrefs.markNotifPermissionAsked(this);
            requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, REQ_NOTIF_PERM);
        }
    }

    private LinearLayout makeCard(String headerTitle) {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.VERTICAL);
        card.setPadding(dp(14), dp(12), dp(14), dp(14));
        card.setBackground(roundedStrokeBg("#1E293B", "#334155", 14));

        TextView hdr = new TextView(this);
        hdr.setText(headerTitle);
        hdr.setTextColor(Color.parseColor("#38BDF8"));
        hdr.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        hdr.setTypeface(Typeface.DEFAULT_BOLD);
        hdr.setPadding(0, 0, 0, dp(8));
        card.addView(hdr);
        return card;
    }

    private LinearLayout makePermRow(String title, String sub, View.OnClickListener onClick) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, dp(4), 0, dp(4));

        LinearLayout textCol = new LinearLayout(this);
        textCol.setOrientation(LinearLayout.VERTICAL);
        TextView t = new TextView(this);
        t.setText(title);
        t.setTextColor(Color.parseColor("#F8FAFC"));
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        t.setTypeface(Typeface.DEFAULT_BOLD);
        textCol.addView(t);

        TextView s = new TextView(this);
        s.setText(sub);
        s.setTextColor(Color.parseColor("#94A3B8"));
        s.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        textCol.addView(s);

        row.addView(textCol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        TextView btn = new TextView(this);
        btn.setTextColor(Color.WHITE);
        btn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        btn.setTypeface(Typeface.DEFAULT_BOLD);
        btn.setGravity(Gravity.CENTER);
        btn.setPadding(dp(12), dp(7), dp(12), dp(7));
        btn.setOnClickListener(onClick);
        row.addView(btn);
        row.setTag(btn);
        return row;
    }

    private void updatePermBadge(TextView btn, boolean ok, String okText, String actionText) {
        btn.setText(ok ? okText : actionText);
        btn.setBackground(roundedBg(ok ? "#166534" : "#1D4ED8", 10));
    }

    private interface BooleanConsumer {
        void accept(boolean value);
    }

    private interface IntConsumer {
        void accept(int index);
    }

    private Switch addSwitchRow(LinearLayout parent, String title, String sub, BooleanConsumer onChanged) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(0, dp(4), 0, dp(6));

        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        TextView t = new TextView(this);
        t.setText(title);
        t.setTextColor(Color.parseColor("#F8FAFC"));
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14f);
        t.setTypeface(Typeface.DEFAULT_BOLD);
        col.addView(t);

        TextView s = new TextView(this);
        s.setText(sub);
        s.setTextColor(Color.parseColor("#94A3B8"));
        s.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        col.addView(s);

        row.addView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));

        Switch sw = new Switch(this);
        sw.setOnCheckedChangeListener((buttonView, isChecked) -> {
            if (!bindingUi) onChanged.accept(isChecked);
        });
        row.addView(sw);
        parent.addView(row);
        return sw;
    }

    private TextView makeFieldLabel(String text) {
        TextView tv = new TextView(this);
        tv.setText(text);
        tv.setTextColor(Color.parseColor("#CBD5E1"));
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        tv.setPadding(0, dp(8), 0, dp(5));
        return tv;
    }

    private View makeSegmentRow(String[] labels, List<TextView> bucket, IntConsumer onPick) {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        bucket.clear();
        for (int i = 0; i < labels.length; i++) {
            final int idx = i;
            TextView tv = new TextView(this);
            tv.setText(labels[i]);
            tv.setTextColor(Color.parseColor("#E2E8F0"));
            tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
            tv.setGravity(Gravity.CENTER);
            tv.setSingleLine(true);
            tv.setPadding(dp(6), dp(10), dp(6), dp(10));
            tv.setBackground(roundedStrokeBg("#0F172A", "#334155", 9));
            tv.setOnClickListener(v -> onPick.accept(idx));
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
            if (i > 0) lp.leftMargin = dp(6);
            row.addView(tv, lp);
            bucket.add(tv);
        }
        return row;
    }

    private void highlightSegment(List<TextView> btns, int selectedIdx) {
        for (int i = 0; i < btns.size(); i++) {
            TextView tv = btns.get(i);
            boolean sel = (i == selectedIdx);
            tv.setBackground(sel ? roundedBg("#0284C7", 9) : roundedStrokeBg("#0F172A", "#334155", 9));
            tv.setTextColor(sel ? Color.WHITE : Color.parseColor("#CBD5E1"));
            tv.setTypeface(sel ? Typeface.DEFAULT_BOLD : Typeface.DEFAULT);
        }
    }

    private EditText addFormEdit(LinearLayout form, String label, String val, int inputType) {
        TextView tv = new TextView(this);
        tv.setText(label);
        tv.setTextColor(Color.parseColor("#CBD5E1"));
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        tv.setPadding(0, dp(6), 0, dp(2));
        form.addView(tv);

        EditText et = new EditText(this);
        et.setText(val);
        et.setTextColor(Color.parseColor("#F8FAFC"));
        et.setHintTextColor(Color.parseColor("#94A3B8"));
        et.setInputType(inputType);
        et.setSingleLine(true);
        form.addView(et);
        return et;
    }

    private static int parseIntClamped(String s, int fallback, int min, int max) {
        try {
            int v = Integer.parseInt(s.trim());
            return Math.max(min, Math.min(max, v));
        } catch (Exception ex) {
            return fallback;
        }
    }

    private TextView makeActionButton(String text, String hexBg) {
        TextView tv = new TextView(this);
        tv.setText(text);
        tv.setTextColor(Color.WHITE);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13.5f);
        tv.setTypeface(Typeface.DEFAULT_BOLD);
        tv.setGravity(Gravity.CENTER);
        tv.setBackground(roundedBg(hexBg, 12));
        return tv;
    }

    private GradientDrawable roundedBg(String hex, int radiusDp) {
        GradientDrawable gd = new GradientDrawable();
        gd.setColor(Color.parseColor(hex));
        gd.setCornerRadius(dp(radiusDp));
        return gd;
    }

    private GradientDrawable roundedStrokeBg(String fillHex, String strokeHex, int radiusDp) {
        GradientDrawable gd = new GradientDrawable();
        gd.setColor(Color.parseColor(fillHex));
        gd.setStroke(dp(1), Color.parseColor(strokeHex));
        gd.setCornerRadius(dp(radiusDp));
        return gd;
    }

    private View spacer(int heightDp) {
        View v = new View(this);
        v.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(heightDp)));
        return v;
    }

    private int dp(int v) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, v, getResources().getDisplayMetrics()));
    }

    private static final class RodPreviewBarView extends View {
        private final Paint trackPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint boxPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint tgtPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint borderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final RectF rect = new RectF();
        private final int[] gradColors = new int[3];
        private final float[] gradStops = new float[]{0f, 0.5f, 1f};

        private RodProfile rod = RodProfile.createDefaultUi();
        private int cachedShaderWidth = -1;
        private boolean shaderDirty = true;

        RodPreviewBarView(Context c) {
            super(c);
            borderPaint.setStyle(Paint.Style.STROKE);
            borderPaint.setStrokeWidth(2f);
            borderPaint.setColor(Color.parseColor("#475569"));
        }

        void setRod(RodProfile rod) {
            this.rod = rod != null ? rod : RodProfile.createDefaultUi();
            shaderDirty = true;
            rebuildShaderIfNeeded(getWidth());
            invalidate();
        }

        @Override
        protected void onSizeChanged(int w, int h, int oldw, int oldh) {
            super.onSizeChanged(w, h, oldw, oldh);
            shaderDirty = true;
            rebuildShaderIfNeeded(w);
        }

        private void rebuildShaderIfNeeded(int w) {
            if (w <= 8 || (!shaderDirty && w == cachedShaderWidth)) return;
            cachedShaderWidth = w;
            shaderDirty = false;
            float bx0 = w * 0.30f;
            float bx1 = w * 0.70f;
            int c1 = 0xFF000000 | rod.boxColor1;
            int c2 = rod.boxColor2 > 0 ? (0xFF000000 | rod.boxColor2) : c1;
            int c3 = rod.boxColor3 > 0 ? (0xFF000000 | rod.boxColor3) : c2;
            gradColors[0] = c1;
            gradColors[1] = c2;
            gradColors[2] = c3;
            boxPaint.setShader(new LinearGradient(bx0, 0f, bx1, 0f,
                    gradColors, gradStops, Shader.TileMode.CLAMP));
        }

        @Override
        protected void onDraw(Canvas canvas) {
            int w = getWidth();
            int h = getHeight();
            if (w <= 8 || h <= 6) return;

            int trk = rod.trackColor > 0 ? (0xFF000000 | rod.trackColor) : Color.parseColor("#26282E");
            trackPaint.setColor(trk);
            rect.set(2, 2, w - 2, h - 2);
            canvas.drawRoundRect(rect, 10f, 10f, trackPaint);

            float bx0 = w * 0.30f;
            float bx1 = w * 0.70f;
            rect.set(bx0, 4f, bx1, h - 4f);
            canvas.drawRoundRect(rect, 6f, 6f, boxPaint);

            tgtPaint.setColor(0xFF000000 | rod.targetLineColor);
            float tx = w * 0.50f;
            canvas.drawRect(tx - 3f, 2f, tx + 3f, h - 2f, tgtPaint);

            rect.set(2, 2, w - 2, h - 2);
            canvas.drawRoundRect(rect, 10f, 10f, borderPaint);
        }
    }
}
