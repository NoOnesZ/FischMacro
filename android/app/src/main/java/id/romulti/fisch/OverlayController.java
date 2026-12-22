package id.romulti.fisch;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.PixelFormat;
import android.graphics.RectF;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.WindowManager;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import id.romulti.fisch.core.HudSafeZones;
import id.romulti.fisch.core.MacroConfig;
import id.romulti.fisch.core.TrackingModels;

/**
 * Compact dark floating pill clamped strictly within the top safe strip (bottom <= 0.21 * H),
 * deduplicating status updates so static screens keep zero SurfaceFlinger churn,
 * using an API 30+ visual WindowContext, comfortable touch targets, and double-tap confirmation on Exit (×).
 */
public final class OverlayController {

    public interface Callbacks {
        void onToggleStartStop();
        void onOpenCalibration();
        void onExitRequested();
    }

    private final Context ctx;
    private final WindowManager wm;
    private final Callbacks callbacks;
    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    private LinearLayout rootView;
    private View statusDot;
    private TextView statusLabel;
    private TextView toggleBtn;
    private TextView exitBtn;
    private MiniTrackerView miniTrackerView;
    private WindowManager.LayoutParams lp;
    private boolean attached;

    private float pillNormX = 0.74f;
    private float pillNormY = 0.02f;
    private volatile boolean showMiniTracker = false;
    private boolean userDragging = false;

    // Deduplicate identical status updates so static screens don't trigger fake MediaProjection frames!
    private boolean lastActiveFlag;
    private String lastRenderedText = "";
    private int lastDotColor = 0;

    // Double-tap exit confirmation to prevent accidental MediaProjection teardown
    private long exitArmedUntilMs = 0L;
    private final Runnable resetExitArm = () -> {
        exitArmedUntilMs = 0L;
        if (attached && exitBtn != null) {
            exitBtn.setText("×");
            GradientDrawable bg = (GradientDrawable) exitBtn.getBackground();
            if (bg != null) bg.setColor(Color.parseColor("#334155"));
        }
    };

    public OverlayController(Context baseCtx, Callbacks callbacks) {
        this.ctx = FischTouchService.createOverlayContext(baseCtx);
        this.wm = (WindowManager) this.ctx.getSystemService(Context.WINDOW_SERVICE);
        this.callbacks = callbacks;
    }

    public void show(MacroConfig cfg) {
        if (cfg != null) {
            pillNormX = cfg.pillTopLeft.x;
            pillNormY = cfg.pillTopLeft.y;
            showMiniTracker = cfg.showMiniTrackerOnPill;
        }
        mainHandler.post(this::attachOnMain);
    }

    public void updateConfig(MacroConfig cfg) {
        if (cfg == null) return;
        showMiniTracker = cfg.showMiniTrackerOnPill;
        final float targetX = cfg.pillTopLeft.x;
        final float targetY = cfg.pillTopLeft.y;
        mainHandler.post(() -> {
            if (!attached || rootView == null) return;
            if (miniTrackerView != null) {
                miniTrackerView.setVisibility(showMiniTracker ? View.VISIBLE : View.GONE);
            }
            if (!userDragging) {
                // Post after visibility change so getWidth()/getHeight() reflects the updated mini-bar height!
                rootView.post(() -> applyClampedPositionOnMain(targetX, targetY, false));
            }
        });
    }

    public void updateStatus(boolean active, String stateText, int dotColor) {
        final String safeText = stateText != null ? stateText : "";
        if (attached && active == lastActiveFlag && dotColor == lastDotColor && safeText.equals(lastRenderedText)) {
            return;
        }
        mainHandler.post(() -> {
            if (!attached || statusLabel == null || toggleBtn == null || statusDot == null) return;
            if (active == lastActiveFlag && dotColor == lastDotColor && safeText.equals(lastRenderedText)) {
                return;
            }
            lastActiveFlag = active;
            lastRenderedText = safeText;
            lastDotColor = dotColor;

            statusLabel.setText(safeText);
            GradientDrawable dotBg = (GradientDrawable) statusDot.getBackground();
            if (dotBg != null) dotBg.setColor(dotColor);

            toggleBtn.setText(active ? "Stop" : "Start");
            GradientDrawable btnBg = (GradientDrawable) toggleBtn.getBackground();
            if (btnBg != null) {
                btnBg.setColor(active ? Color.parseColor("#DC2626") : Color.parseColor("#16A34A"));
            }
        });
    }

    public void updateMiniTracker(TrackingModels.TrackingFrameResult frame, boolean holding) {
        if (!showMiniTracker) return;
        final boolean hasBox = frame != null && frame.boxFound && frame.frameWidth > 0;
        final float bl = hasBox ? (float) (frame.boxLeftX / frame.frameWidth) : 0f;
        final float br = hasBox ? (float) (frame.boxRightX / frame.frameWidth) : 0f;
        final boolean hasTgt = frame != null && frame.targetFound && frame.frameWidth > 0;
        final float tx = hasTgt ? (float) (frame.targetLineX / frame.frameWidth) : 0f;
        mainHandler.post(() -> {
            if (miniTrackerView != null && miniTrackerView.getVisibility() == View.VISIBLE) {
                miniTrackerView.update(hasBox, bl, br, hasTgt, tx, holding);
            }
        });
    }

    public void onDisplayChanged() {
        mainHandler.post(() -> {
            if (attached && rootView != null) {
                rootView.post(() -> applyClampedPositionOnMain(pillNormX, pillNormY, false));
            }
        });
    }

    public void dismiss() {
        mainHandler.post(() -> {
            mainHandler.removeCallbacks(resetExitArm);
            exitArmedUntilMs = 0L;
            if (attached && rootView != null && wm != null) {
                try {
                    wm.removeView(rootView);
                } catch (Throwable ignored) {}
            }
            attached = false;
            rootView = null;
            statusDot = null;
            statusLabel = null;
            toggleBtn = null;
            exitBtn = null;
            miniTrackerView = null;
            lastRenderedText = "";
            lastDotColor = 0;
        });
    }

    private void attachOnMain() {
        if (attached || wm == null) return;

        rootView = new LinearLayout(ctx);
        rootView.setOrientation(LinearLayout.VERTICAL);

        LinearLayout pillRow = new LinearLayout(ctx);
        pillRow.setOrientation(LinearLayout.HORIZONTAL);
        pillRow.setGravity(Gravity.CENTER_VERTICAL);
        pillRow.setPadding(dp(8), dp(4), dp(8), dp(4));

        GradientDrawable pillBg = new GradientDrawable();
        pillBg.setColor(Color.argb(235, 15, 23, 42));
        pillBg.setCornerRadius(dp(18));
        pillBg.setStroke(dp(1), Color.parseColor("#334155"));
        pillRow.setBackground(pillBg);

        LinearLayout dragHandle = new LinearLayout(ctx);
        dragHandle.setOrientation(LinearLayout.HORIZONTAL);
        dragHandle.setGravity(Gravity.CENTER_VERTICAL);
        dragHandle.setPadding(dp(3), dp(6), dp(7), dp(6));

        statusDot = new View(ctx);
        GradientDrawable dotBg = new GradientDrawable();
        dotBg.setShape(GradientDrawable.OVAL);
        dotBg.setColor(Color.parseColor("#94A3B8"));
        statusDot.setBackground(dotBg);
        LinearLayout.LayoutParams dotLp = new LinearLayout.LayoutParams(dp(9), dp(9));
        dotLp.rightMargin = dp(6);
        dragHandle.addView(statusDot, dotLp);

        statusLabel = new TextView(ctx);
        statusLabel.setText("Standby");
        statusLabel.setTextColor(Color.parseColor("#F8FAFC"));
        statusLabel.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        statusLabel.setSingleLine(true);
        dragHandle.addView(statusLabel);

        pillRow.addView(dragHandle);

        toggleBtn = makePillButton("Start", Color.parseColor("#16A34A"));
        toggleBtn.setOnClickListener(v -> {
            if (callbacks != null) callbacks.onToggleStartStop();
        });
        pillRow.addView(toggleBtn, buttonLp(dp(4)));

        TextView alignBtn = makePillButton("Align", Color.parseColor("#1D4ED8"));
        alignBtn.setOnClickListener(v -> {
            if (callbacks != null) callbacks.onOpenCalibration();
        });
        pillRow.addView(alignBtn, buttonLp(dp(4)));

        exitBtn = makePillButton("×", Color.parseColor("#334155"));
        exitBtn.setOnClickListener(v -> {
            long now = SystemClock.uptimeMillis();
            if (now <= exitArmedUntilMs) {
                mainHandler.removeCallbacks(resetExitArm);
                exitArmedUntilMs = 0L;
                if (callbacks != null) callbacks.onExitRequested();
            } else {
                exitArmedUntilMs = now + 2200L;
                exitBtn.setText("×?");
                GradientDrawable bg = (GradientDrawable) exitBtn.getBackground();
                if (bg != null) bg.setColor(Color.parseColor("#B45309"));
                mainHandler.removeCallbacks(resetExitArm);
                mainHandler.postDelayed(resetExitArm, 2200L);
            }
        });
        pillRow.addView(exitBtn, buttonLp(dp(4)));

        rootView.addView(pillRow);

        miniTrackerView = new MiniTrackerView(ctx);
        miniTrackerView.setVisibility(showMiniTracker ? View.VISIBLE : View.GONE);
        LinearLayout.LayoutParams mtLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, dp(16));
        mtLp.topMargin = dp(3);
        rootView.addView(miniTrackerView, mtLp);

        lp = new WindowManager.LayoutParams(
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.WRAP_CONTENT,
                WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE
                        | WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN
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

        installDragTouchListener(dragHandle);

        int[] sz = FischTouchService.getRealDisplaySize(ctx);
        TrackingModels.NormPoint clamped = HudSafeZones.clampPillTopLeft(pillNormX, pillNormY, 0.30f, 0.08f);
        pillNormX = clamped.x;
        pillNormY = clamped.y;
        lp.x = Math.round(pillNormX * sz[0]);
        lp.y = Math.round(pillNormY * sz[1]);

        try {
            wm.addView(rootView, lp);
            attached = true;
            lastRenderedText = "Standby";
            lastActiveFlag = false;
            lastDotColor = Color.parseColor("#94A3B8");
            rootView.post(() -> applyClampedPositionOnMain(pillNormX, pillNormY, false));
        } catch (Throwable ex) {
            attached = false;
            Toast.makeText(ctx, "Overlay permission lost — stopping FischMacro.", Toast.LENGTH_SHORT).show();
            if (callbacks != null) callbacks.onExitRequested();
        }
    }

    private void installDragTouchListener(View dragHandle) {
        dragHandle.setOnTouchListener(new View.OnTouchListener() {
            private int startX, startY;
            private float downRawX, downRawY;
            private boolean dragged;

            @Override
            public boolean onTouch(View v, MotionEvent ev) {
                if (!attached || lp == null || rootView == null) return false;
                switch (ev.getActionMasked()) {
                    case MotionEvent.ACTION_DOWN:
                        startX = lp.x;
                        startY = lp.y;
                        downRawX = ev.getRawX();
                        downRawY = ev.getRawY();
                        dragged = false;
                        userDragging = true;
                        return true;
                    case MotionEvent.ACTION_MOVE:
                        float dx = ev.getRawX() - downRawX;
                        float dy = ev.getRawY() - downRawY;
                        if (Math.abs(dx) > 4 || Math.abs(dy) > 4) dragged = true;
                        int[] sz = FischTouchService.getRealDisplaySize(ctx);
                        float nx = (startX + dx) / Math.max(1f, (float) sz[0]);
                        float ny = (startY + dy) / Math.max(1f, (float) sz[1]);
                        applyClampedPositionOnMain(nx, ny, false);
                        return true;
                    case MotionEvent.ACTION_UP:
                    case MotionEvent.ACTION_CANCEL:
                        userDragging = false;
                        if (dragged) {
                            FischPrefs.savePillPosition(ctx, pillNormX, pillNormY);
                        } else {
                            v.performClick();
                        }
                        return true;
                    default:
                        return false;
                }
            }
        });
    }

    private void applyClampedPositionOnMain(float nx, float ny, boolean save) {
        if (!attached || lp == null || rootView == null || wm == null) return;
        int[] sz = FischTouchService.getRealDisplaySize(ctx);
        int dw = Math.max(200, sz[0]);
        int dh = Math.max(200, sz[1]);
        float pillW = rootView.getWidth() > 0 ? (rootView.getWidth() / (float) dw) : 0.30f;
        float pillH = rootView.getHeight() > 0 ? (rootView.getHeight() / (float) dh) : 0.08f;
        TrackingModels.NormPoint clamped = HudSafeZones.clampPillTopLeft(nx, ny, pillW, pillH);
        pillNormX = clamped.x;
        pillNormY = clamped.y;
        lp.x = Math.round(pillNormX * dw);
        lp.y = Math.round(pillNormY * dh);
        try {
            wm.updateViewLayout(rootView, lp);
        } catch (Throwable ignored) {}
        if (save) {
            FischPrefs.savePillPosition(ctx, pillNormX, pillNormY);
        }
    }

    private TextView makePillButton(String text, int bgColor) {
        TextView tv = new TextView(ctx);
        tv.setText(text);
        tv.setTextColor(Color.WHITE);
        tv.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12f);
        tv.setGravity(Gravity.CENTER);
        tv.setMinHeight(dp(34));
        tv.setMinWidth(dp(34));
        tv.setPadding(dp(10), dp(6), dp(10), dp(6));
        GradientDrawable gd = new GradientDrawable();
        gd.setColor(bgColor);
        gd.setCornerRadius(dp(12));
        tv.setBackground(gd);
        return tv;
    }

    private LinearLayout.LayoutParams buttonLp(int leftMargin) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        p.leftMargin = leftMargin;
        return p;
    }

    private int dp(int v) {
        return Math.round(TypedValue.applyDimension(
                TypedValue.COMPLEX_UNIT_DIP, v, ctx.getResources().getDisplayMetrics()));
    }

    private static final class MiniTrackerView extends View {
        private final Paint bgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint boxPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint tgtPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint borderPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final RectF rect = new RectF();

        private boolean hasBox;
        private float boxL;
        private float boxR;
        private boolean hasTgt;
        private float tgtX;
        private boolean holding;

        MiniTrackerView(Context c) {
            super(c);
            bgPaint.setColor(Color.argb(220, 15, 23, 42));
            boxPaint.setColor(Color.parseColor("#38BDF8"));
            tgtPaint.setColor(Color.parseColor("#FACC15"));
            borderPaint.setStyle(Paint.Style.STROKE);
            borderPaint.setStrokeWidth(2f);
            borderPaint.setColor(Color.parseColor("#475569"));
        }

        void update(boolean hasBox, float boxL, float boxR, boolean hasTgt, float tgtX, boolean holding) {
            this.hasBox = hasBox;
            this.boxL = boxL;
            this.boxR = boxR;
            this.hasTgt = hasTgt;
            this.tgtX = tgtX;
            this.holding = holding;
            invalidate();
        }

        @Override
        protected void onDraw(Canvas canvas) {
            int w = getWidth();
            int h = getHeight();
            if (w <= 4 || h <= 4) return;
            rect.set(1, 1, w - 1, h - 1);
            canvas.drawRoundRect(rect, 8f, 8f, bgPaint);

            if (hasBox) {
                boxPaint.setColor(holding ? Color.parseColor("#22C55E") : Color.parseColor("#38BDF8"));
                float x0 = Math.max(3f, Math.min(w - 3f, boxL * w));
                float x1 = Math.max(x0 + 4f, Math.min(w - 3f, boxR * w));
                rect.set(x0, 3f, x1, h - 3f);
                canvas.drawRoundRect(rect, 4f, 4f, boxPaint);
            }
            if (hasTgt) {
                float tx = Math.max(3f, Math.min(w - 3f, tgtX * w));
                canvas.drawRect(tx - 2f, 2f, tx + 2f, h - 2f, tgtPaint);
            }
            rect.set(1, 1, w - 1, h - 1);
            canvas.drawRoundRect(rect, 8f, 8f, borderPaint);
        }
    }
}
