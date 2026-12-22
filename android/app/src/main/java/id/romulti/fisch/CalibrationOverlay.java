package id.romulti.fisch;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.DashPathEffect;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.RectF;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;

import id.romulti.fisch.core.HudSafeZones;
import id.romulti.fisch.core.MacroConfig;
import id.romulti.fisch.core.TrackingModels;

/**
 * Fullscreen physical-display-aligned visual calibration overlay for Roblox Mobile landscape:
 *  - Supports non-blocking Launcher Chip mode (showLauncherChip()) when launched from MainActivity
 *    so the user can freely switch to Roblox before expanding the fullscreen alignment editor.
 *  - Nearest-corner hit-testing ensures bottom-left / bottom-right corners remain grabbable at thin box heights.
 *  - WindowInsets-aware stacked top action bar (>=42dp buttons) fits cleanly in both Portrait & Landscape.
 *  - Draws all 5 protected HUD zones (Joystick, Hotbar, Jump, Chatbox, Floating Pill).
 */
public final class CalibrationOverlay {

    public interface Listener {
        void onCalibrationClosed(boolean saved);
    }

    private final Context ctx;
    private final WindowManager wm;
    private final Listener listener;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    private FrameLayout rootLayout;
    private CalibrationCanvasView canvasView;
    private TextView warningBanner;
    private LinearLayout launcherChipView;
    private MacroConfig workingConfig;
    private boolean resetTapped;
    private boolean showingFullscreen;
    private boolean showingChip;

    public CalibrationOverlay(Context baseCtx, Listener listener) {
        this.ctx = FischTouchService.createOverlayContext(baseCtx);
        this.wm = (WindowManager) this.ctx.getSystemService(Context.WINDOW_SERVICE);
        this.listener = listener;
    }

    /** Shows a small non-blocking launcher chip so the user can switch to Roblox first, then tap to align. */
    public void showLauncherChip() {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            showChipOnMain();
        } else {
            mainHandler.post(this::showChipOnMain);
        }
    }

    /** Shows the fullscreen alignment editor immediately (used when invoked from the floating pill inside Roblox). */
    public void show() {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            showFullscreenOnMain();
        } else {
            mainHandler.post(this::showFullscreenOnMain);
        }
    }

    public void dismiss(boolean saved) {
        if (Looper.myLooper() == Looper.getMainLooper()) {
            dismissOnMain(saved);
        } else {
            mainHandler.post(() -> dismissOnMain(saved));
        }
    }

    public void onDisplayChanged() {
        mainHandler.post(() -> {
            if (showingFullscreen && canvasView != null) {
                canvasView.invalidate();
            }
        });
    }

    private void showChipOnMain() {
        if (showingFullscreen || showingChip || wm == null) return;

        launcherChipView = new LinearLayout(ctx);
        launcherChipView.setOrientation(LinearLayout.HORIZONTAL);
        launcherChipView.setGravity(Gravity.CENTER_VERTICAL);
        launcherChipView.setPadding(dp(12), dp(8), dp(10), dp(8));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(Color.argb(240, 15, 23, 42));
        bg.setCornerRadius(dp(18));
        bg.setStroke(dp(2), Color.parseColor("#38BDF8"));
        launcherChipView.setBackground(bg);

        TextView openBtn = makeButton("Tap in Roblox to Align Box", Color.parseColor("#1D4ED8"));
        openBtn.setOnClickListener(v -> {
            removeChipOnMain();
            showFullscreenOnMain();
        });
        launcherChipView.addView(openBtn);

        TextView closeBtn = makeButton("×", Color.parseColor("#475569"));
        closeBtn.setOnClickListener(v -> dismissOnMain(false));
        launcherChipView.addView(closeBtn, btnLp(dp(6)));

        WindowManager.LayoutParams lp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                        | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN,
                PixelFormat.TRANSLUCENT
        );
        lp.gravity = Gravity.TOP | Gravity.CENTER_HORIZONTAL;
        lp.y = dp(48);

        try {
            wm.addView(launcherChipView, lp);
            showingChip = true;
        } catch (Throwable ignored) {
            showingChip = false;
            launcherChipView = null;
            if (listener != null) listener.onCalibrationClosed(false);
        }
    }

    private void removeChipOnMain() {
        if (showingChip && launcherChipView != null && wm != null) {
            try {
                wm.removeView(launcherChipView);
            } catch (Throwable ignored) {}
        }
        showingChip = false;
        launcherChipView = null;
    }

    @SuppressWarnings("deprecation")
    private void showFullscreenOnMain() {
        removeChipOnMain();
        if (showingFullscreen || wm == null) return;
        workingConfig = FischPrefs.loadConfig(ctx);
        resetTapped = false;

        rootLayout = new FrameLayout(ctx) {
            @Override
            public boolean dispatchKeyEvent(KeyEvent event) {
                if (event != null && event.getKeyCode() == KeyEvent.KEYCODE_BACK
                        && event.getAction() == KeyEvent.ACTION_UP) {
                    dismissOnMain(false);
                    return true;
                }
                return super.dispatchKeyEvent(event);
            }
        };
        rootLayout.setBackgroundColor(Color.argb(85, 2, 6, 23));
        rootLayout.setFocusableInTouchMode(true);

        canvasView = new CalibrationCanvasView(ctx, workingConfig, this::updateWarningBanner);
        rootLayout.addView(canvasView, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));

        // Inset-aware stacked top bar so controls fit comfortably in both 360dp Portrait & Landscape
        LinearLayout topWrap = new LinearLayout(ctx);
        topWrap.setOrientation(LinearLayout.VERTICAL);
        topWrap.setGravity(Gravity.CENTER_HORIZONTAL);
        topWrap.setPadding(dp(16), dp(28), dp(16), dp(6));
        topWrap.setOnApplyWindowInsetsListener((v, insets) -> {
            int padL = dp(16), padT = dp(12), padR = dp(16);
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
                Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                padL += bars.left;
                padT += bars.top;
                padR += bars.right;
            } else {
                padL += insets.getSystemWindowInsetLeft();
                padT += Math.max(dp(16), insets.getSystemWindowInsetTop());
                padR += insets.getSystemWindowInsetRight();
            }
            v.setPadding(padL, padT, padR, dp(6));
            return insets;
        });

        LinearLayout bar = new LinearLayout(ctx);
        bar.setOrientation(LinearLayout.VERTICAL);
        bar.setGravity(Gravity.CENTER_HORIZONTAL);
        bar.setPadding(dp(12), dp(8), dp(12), dp(8));
        GradientDrawable barBg = new GradientDrawable();
        barBg.setColor(Color.argb(240, 15, 23, 42));
        barBg.setCornerRadius(dp(14));
        barBg.setStroke(dp(1), Color.parseColor("#38BDF8"));
        bar.setBackground(barBg);

        TextView title = new TextView(ctx);
        title.setText("Align Red Box on Fishing Bar & Drag Pins");
        title.setTextColor(Color.parseColor("#F8FAFC"));
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        title.setGravity(Gravity.CENTER);
        title.setPadding(dp(4), 0, dp(4), dp(6));
        bar.addView(title);

        LinearLayout btnRow = new LinearLayout(ctx);
        btnRow.setOrientation(LinearLayout.HORIZONTAL);
        btnRow.setGravity(Gravity.CENTER);

        TextView saveBtn = makeButton("Save & Lock", Color.parseColor("#16A34A"));
        saveBtn.setOnClickListener(v -> {
            workingConfig.sanitize();
            FischPrefs.saveCalibrationGeometry(
                    ctx,
                    workingConfig.fishArea,
                    workingConfig.holdPin,
                    workingConfig.rodPin,
                    resetTapped ? workingConfig.pillTopLeft : null
            );
            dismissOnMain(true);
        });
        btnRow.addView(saveBtn);

        TextView resetBtn = makeButton("Reset", Color.parseColor("#D97706"));
        resetBtn.setOnClickListener(v -> {
            workingConfig.resetOverlayDefaults();
            resetTapped = true;
            canvasView.invalidate();
            updateWarningBanner();
        });
        btnRow.addView(resetBtn, btnLp(dp(8)));

        TextView cancelBtn = makeButton("Cancel", Color.parseColor("#475569"));
        cancelBtn.setOnClickListener(v -> dismissOnMain(false));
        btnRow.addView(cancelBtn, btnLp(dp(8)));

        bar.addView(btnRow);
        topWrap.addView(bar, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT));

        warningBanner = new TextView(ctx);
        warningBanner.setTextColor(Color.parseColor("#FEF3C7"));
        warningBanner.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
        warningBanner.setPadding(dp(10), dp(5), dp(10), dp(5));
        GradientDrawable warnBg = new GradientDrawable();
        warnBg.setColor(Color.argb(235, 180, 83, 9));
        warnBg.setCornerRadius(dp(10));
        warningBanner.setBackground(warnBg);
        warningBanner.setVisibility(View.GONE);
        LinearLayout.LayoutParams warnLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        warnLp.topMargin = dp(6);
        topWrap.addView(warningBanner, warnLp);

        FrameLayout.LayoutParams topLp = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.TOP);
        rootLayout.addView(topWrap, topLp);

        WindowManager.LayoutParams lp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.MATCH_PARENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
                        | WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
                PixelFormat.TRANSLUCENT
        );
        lp.gravity = Gravity.TOP | Gravity.LEFT;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS;
            lp.setFitInsetsTypes(0);
        } else if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
        }

        try {
            wm.addView(rootLayout, lp);
            showingFullscreen = true;
            rootLayout.requestFocus();
            updateWarningBanner();
        } catch (Throwable ignored) {
            showingFullscreen = false;
            rootLayout = null;
            canvasView = null;
            warningBanner = null;
            if (listener != null) listener.onCalibrationClosed(false);
        }
    }

    private void updateWarningBanner() {
        if (warningBanner == null || workingConfig == null) return;
        String zone = HudSafeZones.describeProtectedHudZone(
                workingConfig.holdPin.x, workingConfig.holdPin.y, workingConfig.pillTopLeft);
        if (zone != null) {
            warningBanner.setText("Warning: HOLD pin overlaps " + zone + " — move to open sky/water!");
            warningBanner.setVisibility(View.VISIBLE);
        } else {
            warningBanner.setVisibility(View.GONE);
        }
    }

    private void dismissOnMain(boolean saved) {
        boolean wasVisible = showingFullscreen || showingChip;
        removeChipOnMain();
        if (showingFullscreen && rootLayout != null && wm != null) {
            try {
                wm.removeView(rootLayout);
            } catch (Throwable ignored) {}
        }
        showingFullscreen = false;
        rootLayout = null;
        canvasView = null;
        warningBanner = null;
        if (wasVisible && listener != null) listener.onCalibrationClosed(saved);
    }

    private TextView makeButton(String text, int bgColor) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextColor(Color.WHITE);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
        tv.setGravity(Gravity.CENTER);
        tv.setMinHeight(dp(42));
        tv.setMinWidth(dp(44));
        tv.setPadding(dp(14), dp(8), dp(14), dp(8));
        GradientDrawable gd = new GradientDrawable();
        gd.setColor(bgColor);
        gd.setCornerRadius(dp(10));
        tv.setBackground(gd);
        return tv;
    }

    private LinearLayout.LayoutParams btnLp(int leftMargin) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        p.leftMargin = leftMargin;
        return p;
    }

    private int dp(int v) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, v, ctx.getResources().getDisplayMetrics()));
    }

    private static final class CalibrationCanvasView extends View {
        private static final int MODE_NONE = 0;
        private static final int MODE_BOX_MOVE = 1;
        private static final int MODE_BOX_TL = 2;
        private static final int MODE_BOX_TR = 3;
        private static final int MODE_BOX_BL = 4;
        private static final int MODE_BOX_BR = 5;
        private static final int MODE_HOLD_PIN = 6;
        private static final int MODE_ROD_PIN = 7;

        private final MacroConfig cfg;
        private final Runnable onChanged;
        private final float density;
        private final int[] screenLoc = new int[2];

        private final Paint safeZonePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint safeZoneStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint safeZoneText = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint boxFill = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint boxStroke = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint handlePaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint pinFill = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint pinRing = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint pinText = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint labelBg = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final RectF tmpRect = new RectF();

        private int dragMode = MODE_NONE;
        private float lastRawX, lastRawY;

        CalibrationCanvasView(Context context, MacroConfig cfg, Runnable onChanged) {
            super(context);
            this.cfg = cfg;
            this.onChanged = onChanged;
            this.density = context.getResources().getDisplayMetrics().density;

            safeZonePaint.setColor(Color.argb(38, 239, 68, 68));
            safeZoneStroke.setStyle(Paint.Style.STROKE);
            safeZoneStroke.setStrokeWidth(1.5f * density);
            safeZoneStroke.setColor(Color.argb(120, 248, 113, 113));
            safeZoneStroke.setPathEffect(new DashPathEffect(new float[]{10f * density, 6f * density}, 0f));
            safeZoneText.setColor(Color.argb(190, 252, 165, 165));
            safeZoneText.setTextSize(10f * density);
            safeZoneText.setTextAlign(Paint.Align.CENTER);

            boxFill.setColor(Color.argb(46, 239, 68, 68));
            boxStroke.setStyle(Paint.Style.STROKE);
            boxStroke.setStrokeWidth(2.5f * density);
            boxStroke.setColor(Color.parseColor("#EF4444"));

            handlePaint.setColor(Color.WHITE);

            pinRing.setStyle(Paint.Style.STROKE);
            pinRing.setStrokeWidth(2.5f * density);
            pinRing.setColor(Color.WHITE);

            pinText.setColor(Color.WHITE);
            pinText.setTextSize(11f * density);
            pinText.setFakeBoldText(true);
            pinText.setTextAlign(Paint.Align.CENTER);

            labelBg.setColor(Color.argb(210, 15, 23, 42));
        }

        private float toLocalX(float normX, int dispW) {
            return normX * dispW - screenLoc[0];
        }

        private float toLocalY(float normY, int dispH) {
            return normY * dispH - screenLoc[1];
        }

        @Override
        protected void onDraw(Canvas canvas) {
            if (getWidth() <= 0 || getHeight() <= 0) return;
            getLocationOnScreen(screenLoc);
            int[] disp = FischTouchService.getRealDisplaySize(getContext());
            int w = Math.max(200, disp[0]);
            int h = Math.max(200, disp[1]);

            // 1. All 5 protected HUD zones (including actual Floating Pill spot)
            drawSafeZoneHint(canvas, 0.0f, 0.56f, 0.24f, 1.0f, "Joystick", w, h);
            drawSafeZoneHint(canvas, 0.22f, 0.84f, 0.78f, 1.0f, "Hotbar", w, h);
            drawSafeZoneHint(canvas, 0.76f, 0.54f, 1.0f, 1.0f, "Jump", w, h);
            drawSafeZoneHint(canvas, 0.0f, 0.0f, 0.36f, 0.42f, "Chatbox", w, h);
            float px0 = Math.max(0.0f, cfg.pillTopLeft.x);
            float px1 = Math.min(1.0f, px0 + 0.26f);
            float py0 = Math.max(0.0f, cfg.pillTopLeft.y);
            float py1 = Math.min(HudSafeZones.PILL_MAX_BOTTOM_NORM, py0 + 0.12f);
            drawSafeZoneHint(canvas, px0, py0, px1, py1, "Pill", w, h);

            // 2. Red Fish Box + 4 corner handles
            float bx = toLocalX(cfg.fishArea.left, w);
            float by = toLocalY(cfg.fishArea.top, h);
            float bw = cfg.fishArea.width * w;
            float bh = cfg.fishArea.height * h;
            tmpRect.set(bx, by, bx + bw, by + bh);
            canvas.drawRect(tmpRect, boxFill);
            canvas.drawRect(tmpRect, boxStroke);

            float hr = 8f * density;
            canvas.drawCircle(bx, by, hr, handlePaint);
            canvas.drawCircle(bx + bw, by, hr, handlePaint);
            canvas.drawCircle(bx, by + bh, hr, handlePaint);
            canvas.drawCircle(bx + bw, by + bh, hr, handlePaint);

            String boxInfo = String.format(java.util.Locale.US, "FISH BAR (%.0f%% x %.1f%%)",
                    cfg.fishArea.width * 100f, cfg.fishArea.height * 100f);
            float textW = pinText.measureText(boxInfo) + 14f * density;
            float ly = Math.max(24f * density, by - 18f * density);
            tmpRect.set(bx + bw * 0.5f - textW * 0.5f, ly - 13f * density, bx + bw * 0.5f + textW * 0.5f, ly + 5f * density);
            canvas.drawRoundRect(tmpRect, 6f * density, 6f * density, labelBg);
            canvas.drawText(boxInfo, bx + bw * 0.5f, ly, pinText);

            // 3. HOLD Pin (green when safe, amber when inside any protected HUD zone)
            boolean holdUnsafe = HudSafeZones.isInProtectedHudZone(cfg.holdPin.x, cfg.holdPin.y, cfg.pillTopLeft);
            drawPin(canvas, toLocalX(cfg.holdPin.x, w), toLocalY(cfg.holdPin.y, h), "HOLD",
                    holdUnsafe ? Color.parseColor("#F59E0B") : Color.parseColor("#22C55E"));

            // 4. ROD Pin (amber — aligned over Hotbar Slot 1)
            drawPin(canvas, toLocalX(cfg.rodPin.x, w), toLocalY(cfg.rodPin.y, h), "ROD", Color.parseColor("#F59E0B"));
        }

        private void drawSafeZoneHint(Canvas canvas, float l, float t, float r, float b, String label, int w, int h) {
            tmpRect.set(toLocalX(l, w), toLocalY(t, h), toLocalX(r, w), toLocalY(b, h));
            canvas.drawRect(tmpRect, safeZonePaint);
            canvas.drawRect(tmpRect, safeZoneStroke);
            canvas.drawText(label, tmpRect.centerX(), tmpRect.centerY() + 4f * density, safeZoneText);
        }

        private void drawPin(Canvas canvas, float cx, float cy, String label, int color) {
            float radius = 22f * density;
            pinFill.setColor(Color.argb(215, Color.red(color), Color.green(color), Color.blue(color)));
            canvas.drawCircle(cx, cy, radius, pinFill);
            canvas.drawCircle(cx, cy, radius, pinRing);
            canvas.drawText(label, cx, cy + 4f * density, pinText);
        }

        @Override
        public boolean performClick() {
            return super.performClick();
        }

        @Override
        public boolean onTouchEvent(MotionEvent ev) {
            int[] disp = FischTouchService.getRealDisplaySize(getContext());
            int w = Math.max(200, disp[0]);
            int h = Math.max(200, disp[1]);
            float rawX = ev.getRawX();
            float rawY = ev.getRawY();

            switch (ev.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    dragMode = hitTestPhysical(rawX, rawY, w, h);
                    lastRawX = rawX;
                    lastRawY = rawY;
                    return dragMode != MODE_NONE;
                case MotionEvent.ACTION_MOVE:
                    if (dragMode == MODE_NONE) return false;
                    float dx = (rawX - lastRawX) / w;
                    float dy = (rawY - lastRawY) / h;
                    lastRawX = rawX;
                    lastRawY = rawY;
                    applyDrag(dx, dy);
                    invalidate();
                    if (onChanged != null) onChanged.run();
                    return true;
                case MotionEvent.ACTION_UP:
                    if (dragMode != MODE_NONE) performClick();
                    dragMode = MODE_NONE;
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    dragMode = MODE_NONE;
                    return true;
                default:
                    return false;
            }
        }

        private int hitTestPhysical(float rawX, float rawY, int w, int h) {
            float pinHitR = 34f * density;
            if (dist(rawX, rawY, cfg.holdPin.x * w, cfg.holdPin.y * h) <= pinHitR) return MODE_HOLD_PIN;
            if (dist(rawX, rawY, cfg.rodPin.x * w, cfg.rodPin.y * h) <= pinHitR) return MODE_ROD_PIN;

            float bx = cfg.fishArea.left * w;
            float by = cfg.fishArea.top * h;
            float br = bx + cfg.fishArea.width * w;
            float bb = by + cfg.fishArea.height * h;

            // Pick NEAREST corner within cornerHitR so BL/BR remain grabbable even when box height < cornerHitR!
            float cornerHitR = 28f * density;
            int bestCorner = MODE_NONE;
            float bestDist = cornerHitR;
            float dTL = dist(rawX, rawY, bx, by);
            if (dTL <= bestDist) { bestDist = dTL; bestCorner = MODE_BOX_TL; }
            float dTR = dist(rawX, rawY, br, by);
            if (dTR <= bestDist) { bestDist = dTR; bestCorner = MODE_BOX_TR; }
            float dBL = dist(rawX, rawY, bx, bb);
            if (dBL <= bestDist) { bestDist = dBL; bestCorner = MODE_BOX_BL; }
            float dBR = dist(rawX, rawY, br, bb);
            if (dBR <= bestDist) { bestCorner = MODE_BOX_BR; }
            if (bestCorner != MODE_NONE) return bestCorner;

            float pad = 12f * density;
            if (rawX >= bx - pad && rawX <= br + pad && rawY >= by - pad && rawY <= bb + pad) return MODE_BOX_MOVE;
            return MODE_NONE;
        }

        private void applyDrag(float dx, float dy) {
            TrackingModels.NormRect r = cfg.fishArea;
            float minW = 0.18f;
            float minH = 0.025f;
            switch (dragMode) {
                case MODE_HOLD_PIN:
                    cfg.holdPin.x = TrackingModels.clampF(cfg.holdPin.x + dx, 0.03f, 0.97f);
                    cfg.holdPin.y = TrackingModels.clampF(cfg.holdPin.y + dy, 0.03f, 0.97f);
                    break;
                case MODE_ROD_PIN:
                    cfg.rodPin.x = TrackingModels.clampF(cfg.rodPin.x + dx, 0.03f, 0.97f);
                    cfg.rodPin.y = TrackingModels.clampF(cfg.rodPin.y + dy, 0.03f, 0.97f);
                    break;
                case MODE_BOX_MOVE:
                    r.left = TrackingModels.clampF(r.left + dx, 0.01f, 0.99f - r.width);
                    r.top = TrackingModels.clampF(r.top + dy, 0.05f, 0.99f - r.height);
                    break;
                case MODE_BOX_TL: {
                    float right = r.left + r.width;
                    float bot = r.top + r.height;
                    r.left = TrackingModels.clampF(r.left + dx, 0.01f, right - minW);
                    r.top = TrackingModels.clampF(r.top + dy, 0.05f, bot - minH);
                    r.width = right - r.left;
                    r.height = bot - r.top;
                    break;
                }
                case MODE_BOX_TR: {
                    float bot = r.top + r.height;
                    r.width = TrackingModels.clampF(r.width + dx, minW, 0.99f - r.left);
                    r.top = TrackingModels.clampF(r.top + dy, 0.05f, bot - minH);
                    r.height = bot - r.top;
                    break;
                }
                case MODE_BOX_BL: {
                    float right = r.left + r.width;
                    r.left = TrackingModels.clampF(r.left + dx, 0.01f, right - minW);
                    r.width = right - r.left;
                    r.height = TrackingModels.clampF(r.height + dy, minH, 0.99f - r.top);
                    break;
                }
                case MODE_BOX_BR:
                    r.width = TrackingModels.clampF(r.width + dx, minW, 0.99f - r.left);
                    r.height = TrackingModels.clampF(r.height + dy, minH, 0.99f - r.top);
                    break;
                default:
                    break;
            }
            r.clamp(minW, minH);
        }

        private static float dist(float ax, float ay, float bx, float by) {
            return (float) Math.hypot(ax - bx, ay - by);
        }
    }
}
