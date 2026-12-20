package id.romulti.fisch;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.GestureDescription;
import android.content.Context;
import android.graphics.Path;
import android.graphics.Rect;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.view.Display;
import android.view.WindowManager;
import android.view.accessibility.AccessibilityEvent;
import android.view.accessibility.AccessibilityNodeInfo;
import android.view.accessibility.AccessibilityWindowInfo;

import java.util.List;

import id.romulti.fisch.core.HudSafeZones;
import id.romulti.fisch.core.TouchChainPlanner;
import id.romulti.fisch.core.TrackingModels;

/**
 * AccessibilityService executing API 26+ chained continuous holds (StrokeDescription willContinue=true)
 * and mutually-exclusive one-shot taps, strictly serialized on the main Looper with generation-ID guards
 * and main-thread window-level Roblox foreground verification (rejects SystemUI shade, IME, split-screen, MainActivity).
 */
public final class FischTouchService extends AccessibilityService {

    public interface CancelListener {
        void onTouchChainCancelled();
    }

    private static volatile FischTouchService instance;
    private static volatile CancelListener cancelListener;
    private static volatile boolean hostActivityForeground;
    private static volatile boolean robloxForegroundActive;
    private static volatile String lastKnownPackage = "";

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final TouchChainPlanner planner = new TouchChainPlanner();

    private GestureDescription.StrokeDescription activeStroke;
    private long dispatchSeq;
    private float latestHoldNormX = 0.78f;
    private float latestHoldNormY = 0.36f;
    private long latestSliceMs = 30L;
    private boolean watchdogScheduled;
    private boolean fgPollScheduled;

    private final Runnable fgRefreshTask = new Runnable() {
        @Override
        public void run() {
            fgPollScheduled = false;
            if (instance != FischTouchService.this) return;
            refreshRobloxForegroundOnMain();
            if (FischCaptureService.isMacroActive()) {
                scheduleFgPoll();
            }
        }
    };

    private final Runnable watchdogTask = new Runnable() {
        @Override
        public void run() {
            watchdogScheduled = false;
            if (instance != FischTouchService.this) return;
            long nowMs = SystemClock.uptimeMillis();
            boolean wasInFlight = planner.isInFlight();
            float[] pt = toDisplayPx(latestHoldNormX, latestHoldNormY);
            TouchChainPlanner.DispatchCommand cmd = planner.onWatchdogTick(pt[0], pt[1], latestSliceMs, nowMs);
            if (wasInFlight && !planner.isInFlight()) {
                // Watchdog cleared a hung gesture: bump generation so late callbacks are ignored
                dispatchSeq++;
                activeStroke = null;
            }
            if (cmd.type != TouchChainPlanner.ActionType.NONE) {
                if (cmd.type == TouchChainPlanner.ActionType.START_HOLD || cmd.type == TouchChainPlanner.ActionType.TAP) {
                    activeStroke = null;
                }
                executeCommandOnMain(cmd);
            }
            if (planner.isInFlight() || planner.isChainOpen()) {
                scheduleWatchdog();
            }
        }
    };

    public static boolean isServiceConnected() {
        return instance != null;
    }

    public static FischTouchService getInstance() {
        return instance;
    }

    public static void setCancelListener(CancelListener listener) {
        cancelListener = listener;
    }

    public static void setHostActivityForeground(boolean inForeground) {
        hostActivityForeground = inForeground;
        if (inForeground) {
            robloxForegroundActive = false;
        } else {
            FischTouchService svc = instance;
            if (svc != null) svc.mainHandler.post(svc::refreshRobloxForegroundOnMain);
        }
    }

    /** Thread-safe lock-free read (updated strictly on main thread via Accessibility events + 250ms poll). */
    public static boolean isRobloxInForeground() {
        if (instance == null || hostActivityForeground) return false;
        return robloxForegroundActive;
    }

    public static void requestForegroundPoll() {
        FischTouchService svc = instance;
        if (svc != null) {
            svc.mainHandler.post(() -> {
                svc.refreshRobloxForegroundOnMain();
                svc.scheduleFgPoll();
            });
        }
    }

    public static String getLastKnownPackage() {
        return lastKnownPackage;
    }

    @Override
    protected void onServiceConnected() {
        super.onServiceConnected();
        instance = this;
        mainHandler.post(() -> {
            dispatchSeq++;
            planner.resetAll();
            activeStroke = null;
            refreshRobloxForegroundOnMain();
            if (FischCaptureService.isMacroActive()) {
                scheduleFgPoll();
            }
        });
    }

    @Override
    public void onAccessibilityEvent(AccessibilityEvent event) {
        if (event == null) return;
        CharSequence pkgCs = event.getPackageName();
        if (pkgCs != null && pkgCs.length() > 0) {
            lastKnownPackage = pkgCs.toString();
        }
        refreshRobloxForegroundOnMain();
    }

    @Override
    public void onInterrupt() {
        mainHandler.post(() -> {
            dispatchSeq++;
            planner.onGestureCancelled(SystemClock.uptimeMillis());
            activeStroke = null;
            notifyCancelled();
        });
    }

    @Override
    public void onDestroy() {
        mainHandler.removeCallbacksAndMessages(null);
        dispatchSeq++;
        planner.resetAll();
        activeStroke = null;
        robloxForegroundActive = false;
        if (instance == this) instance = null;
        super.onDestroy();
    }

    private void scheduleFgPoll() {
        if (!fgPollScheduled && instance == this) {
            fgPollScheduled = true;
            mainHandler.postDelayed(fgRefreshTask, 250L);
        }
    }

    /**
     * Runs strictly on main thread: inspects interactive windows so touches NEVER fire into
     * SystemUI notification shade / Quick Settings, IME soft keyboard, MainActivity, or split-screen.
     */
    private void refreshRobloxForegroundOnMain() {
        if (hostActivityForeground) {
            robloxForegroundActive = false;
            return;
        }
        try {
            int[] disp = getRealDisplaySize(this);
            long dispArea = Math.max(1L, (long) disp[0] * (long) disp[1]);
            List<AccessibilityWindowInfo> windows = getWindows();
            if (windows != null && !windows.isEmpty()) {
                boolean hasActiveIme = false;
                boolean hasBlockingSystemUi = false;
                boolean robloxFoundFullscreen = false;
                boolean topAppWasActive = false;
                int topAppLayer = Integer.MIN_VALUE;
                String topAppPkg = "";
                long topAppArea = 0L;
                Rect bounds = new Rect();

                for (AccessibilityWindowInfo w : windows) {
                    if (w == null) continue;
                    try {
                        int type = w.getType();
                        w.getBoundsInScreen(bounds);
                        long area = Math.max(0L, (long) bounds.width() * (long) bounds.height());

                        if (type == AccessibilityWindowInfo.TYPE_INPUT_METHOD && area > dispArea / 12) {
                            hasActiveIme = true;
                            continue;
                        }
                        if (type == AccessibilityWindowInfo.TYPE_SYSTEM) {
                            // Notification shade, Quick Settings, or full/large system dialog covers >30% of screen
                            if (area * 100L >= dispArea * 30L) {
                                hasBlockingSystemUi = true;
                            }
                            continue;
                        }
                        if (type == AccessibilityWindowInfo.TYPE_APPLICATION) {
                            AccessibilityNodeInfo root = w.getRoot();
                            String pkg = "";
                            if (root != null) {
                                CharSequence p = root.getPackageName();
                                pkg = p != null ? p.toString() : "";
                                root.recycle();
                            }
                            boolean winActive = w.isActive() || w.isFocused();
                            int layer = w.getLayer();
                            if ((winActive && !topAppWasActive)
                                    || (winActive == topAppWasActive && layer > topAppLayer)) {
                                topAppWasActive = winActive;
                                topAppLayer = layer;
                                topAppPkg = pkg;
                                topAppArea = area;
                            }
                            if (HudSafeZones.isRobloxPackage(pkg) && area * 100L >= dispArea * 80L && winActive) {
                                robloxFoundFullscreen = true;
                            }
                        }
                    } finally {
                        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                            try {
                                w.recycle();
                            } catch (Throwable ignored) {}
                        }
                    }
                }

                if (!topAppPkg.isEmpty()) {
                    lastKnownPackage = topAppPkg;
                }
                if (hasActiveIme || hasBlockingSystemUi) {
                    robloxForegroundActive = false;
                    return;
                }
                if (robloxFoundFullscreen) {
                    robloxForegroundActive = true;
                    return;
                }
                // Fallback when OEM reports active flag on overlay: topmost fullscreen app window is Roblox
                robloxForegroundActive = HudSafeZones.isRobloxPackage(topAppPkg)
                        && topAppArea * 100L >= dispArea * 80L;
                return;
            }

            AccessibilityNodeInfo activeRoot = getRootInActiveWindow();
            if (activeRoot != null) {
                CharSequence p = activeRoot.getPackageName();
                String pkg = p != null ? p.toString() : "";
                activeRoot.recycle();
                if (!pkg.isEmpty()) {
                    lastKnownPackage = pkg;
                }
                robloxForegroundActive = HudSafeZones.isRobloxPackage(pkg);
                return;
            }
        } catch (Throwable ignored) {
            // Transient Accessibility IPC failure during window switches: fail closed safely
        }
        robloxForegroundActive = false;
    }

    public boolean isInCancelCooldown() {
        return planner.isInCancelCooldown(SystemClock.uptimeMillis());
    }

    public void setDesiredHold(boolean hold, float normX, float normY, long sliceMs) {
        final float clampedX = TrackingModels.clampF(normX, 0.02f, 0.98f);
        final float clampedY = TrackingModels.clampF(normY, 0.02f, 0.98f);
        final long clampedSlice = Math.max(25L, Math.min(80L, sliceMs));
        Runnable task = () -> {
            latestHoldNormX = clampedX;
            latestHoldNormY = clampedY;
            latestSliceMs = clampedSlice;
            float[] pt = toDisplayPx(clampedX, clampedY);
            TouchChainPlanner.DispatchCommand cmd = planner.setDesiredHold(
                    hold, pt[0], pt[1], clampedSlice, SystemClock.uptimeMillis());
            if (cmd.type != TouchChainPlanner.ActionType.NONE) {
                executeCommandOnMain(cmd);
            }
        };
        if (Looper.myLooper() == Looper.getMainLooper()) {
            task.run();
        } else {
            mainHandler.post(task);
        }
    }

    public void requestTap(float normX, float normY, long durationMs) {
        final float clampedX = TrackingModels.clampF(normX, 0.02f, 0.98f);
        final float clampedY = TrackingModels.clampF(normY, 0.02f, 0.98f);
        final long dur = Math.max(25L, Math.min(180L, durationMs));
        Runnable task = () -> {
            float[] pt = toDisplayPx(clampedX, clampedY);
            TouchChainPlanner.DispatchCommand cmd = planner.requestTap(
                    pt[0], pt[1], dur, SystemClock.uptimeMillis());
            if (cmd.type != TouchChainPlanner.ActionType.NONE) {
                executeCommandOnMain(cmd);
            }
        };
        if (Looper.myLooper() == Looper.getMainLooper()) {
            task.run();
        } else {
            mainHandler.post(task);
        }
    }

    public void forceRelease() {
        Runnable task = () -> {
            float[] pt = toDisplayPx(latestHoldNormX, latestHoldNormY);
            TouchChainPlanner.DispatchCommand cmd = planner.setDesiredHold(
                    false, pt[0], pt[1], latestSliceMs, SystemClock.uptimeMillis());
            if (cmd.type != TouchChainPlanner.ActionType.NONE) {
                executeCommandOnMain(cmd);
            }
        };
        if (Looper.myLooper() == Looper.getMainLooper()) {
            task.run();
        } else {
            mainHandler.post(task);
        }
    }

    private void executeCommandOnMain(TouchChainPlanner.DispatchCommand cmd) {
        if (cmd == null || cmd.type == TouchChainPlanner.ActionType.NONE) return;

        Path path = new Path();
        path.moveTo(cmd.x, cmd.y);
        path.lineTo(cmd.x, cmd.y);

        GestureDescription.StrokeDescription stroke;
        try {
            if (cmd.type == TouchChainPlanner.ActionType.START_HOLD) {
                stroke = new GestureDescription.StrokeDescription(path, 0L, cmd.durationMs, true);
                activeStroke = stroke;
            } else if (cmd.type == TouchChainPlanner.ActionType.CONTINUE_HOLD) {
                if (activeStroke != null) {
                    stroke = activeStroke.continueStroke(path, 0L, cmd.durationMs, true);
                } else {
                    stroke = new GestureDescription.StrokeDescription(path, 0L, cmd.durationMs, true);
                }
                activeStroke = stroke;
            } else if (cmd.type == TouchChainPlanner.ActionType.END_HOLD) {
                if (activeStroke != null) {
                    stroke = activeStroke.continueStroke(path, 0L, cmd.durationMs, false);
                } else {
                    stroke = new GestureDescription.StrokeDescription(path, 0L, cmd.durationMs, false);
                }
                activeStroke = null;
            } else { // TAP
                activeStroke = null;
                stroke = new GestureDescription.StrokeDescription(path, 0L, cmd.durationMs, false);
            }
        } catch (Throwable ex) {
            dispatchSeq++;
            activeStroke = null;
            planner.onGestureCancelled(SystemClock.uptimeMillis());
            notifyCancelled();
            return;
        }

        GestureDescription gesture = new GestureDescription.Builder()
                .addStroke(stroke)
                .build();

        final long seq = ++dispatchSeq;
        scheduleWatchdog();
        boolean accepted = dispatchGesture(gesture, new GestureResultCallback() {
            @Override
            public void onCompleted(GestureDescription gestureDescription) {
                if (seq != dispatchSeq) return;
                long nowMs = SystemClock.uptimeMillis();
                float[] pt = toDisplayPx(latestHoldNormX, latestHoldNormY);
                TouchChainPlanner.DispatchCommand next = planner.onGestureCompleted(
                        pt[0], pt[1], latestSliceMs, nowMs);
                if (next.type != TouchChainPlanner.ActionType.NONE) {
                    executeCommandOnMain(next);
                }
            }

            @Override
            public void onCancelled(GestureDescription gestureDescription) {
                if (seq != dispatchSeq) return;
                dispatchSeq++;
                activeStroke = null;
                planner.onGestureCancelled(SystemClock.uptimeMillis());
                notifyCancelled();
            }
        }, mainHandler);

        if (!accepted) {
            dispatchSeq++;
            activeStroke = null;
            planner.onGestureCancelled(SystemClock.uptimeMillis());
            notifyCancelled();
        }
    }

    private void notifyCancelled() {
        CancelListener l = cancelListener;
        if (l != null) l.onTouchChainCancelled();
    }

    private void scheduleWatchdog() {
        if (!watchdogScheduled) {
            watchdogScheduled = true;
            mainHandler.postDelayed(watchdogTask, 250L);
        }
    }

    private float[] toDisplayPx(float normX, float normY) {
        int[] sz = getRealDisplaySize(this);
        int w = Math.max(100, sz[0]);
        int h = Math.max(100, sz[1]);
        float px = TrackingModels.clampF(normX * w, 2f, w - 2f);
        float py = TrackingModels.clampF(normY * h, 2f, h - 2f);
        return new float[]{px, py};
    }

    @SuppressWarnings("deprecation")
    public static int[] getRealDisplaySize(Context ctx) {
        WindowManager wm = (WindowManager) ctx.getSystemService(Context.WINDOW_SERVICE);
        if (wm == null) return new int[]{1920, 1080};
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            Rect bounds = wm.getMaximumWindowMetrics().getBounds();
            return new int[]{bounds.width(), bounds.height()};
        }
        DisplayMetrics dm = new DisplayMetrics();
        Display display = wm.getDefaultDisplay();
        if (display != null) {
            display.getRealMetrics(dm);
            return new int[]{dm.widthPixels, dm.heightPixels};
        }
        return new int[]{1920, 1080};
    }
}
