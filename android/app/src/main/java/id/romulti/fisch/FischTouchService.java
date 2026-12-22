package id.romulti.fisch;

import android.accessibilityservice.AccessibilityService;
import android.accessibilityservice.GestureDescription;
import android.content.Context;
import android.graphics.Path;
import android.graphics.Rect;
import android.hardware.display.DisplayManager;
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
 * and mutually-exclusive one-shot taps, strictly serialized on the main Looper with generation-ID guards,
 * cached display metrics, and OEM-safe Roblox foreground verification (works with Game Booster/Turbo,
 * Vulkan SurfaceView null roots, letterboxed foldables, while rejecting shade/IME/split-screen/PiP/MainActivity).
 */
public final class FischTouchService extends AccessibilityService {

    public interface CancelListener {
        void onTouchChainCancelled();
    }

    private static volatile FischTouchService instance;
    private static volatile CancelListener cancelListener;
    private static volatile boolean hostActivityForeground;
    private static volatile boolean robloxForegroundActive;

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final TouchChainPlanner planner = new TouchChainPlanner();

    private GestureDescription.StrokeDescription activeStroke;
    private long dispatchSeq;
    private float latestHoldNormX = 0.78f;
    private float latestHoldNormY = 0.36f;
    private long latestSliceMs = 30L;
    private boolean watchdogScheduled;
    private boolean fgPollScheduled;

    private Context overlayWindowCtx;
    private int cachedDispW = 1920;
    private int cachedDispH = 1080;

    private final DisplayManager.DisplayListener displayListener = new DisplayManager.DisplayListener() {
        @Override public void onDisplayAdded(int displayId) {}
        @Override public void onDisplayRemoved(int displayId) {}

        @Override
        public void onDisplayChanged(int displayId) {
            if (displayId == Display.DEFAULT_DISPLAY) {
                refreshCachedDisplaySize();
            }
        }
    };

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
            float[] pt = toDisplayPx(latestHoldNormX, latestHoldNormY);
            TouchChainPlanner.DispatchCommand cmd = planner.onWatchdogTick(pt[0], pt[1], latestSliceMs, nowMs);
            if (planner.consumeHungReset()) {
                // Watchdog cleared a hung >=1500ms gesture: ALWAYS bump generation & drop old stroke!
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
                if (instance != svc) return;
                svc.refreshCachedDisplaySize();
                svc.refreshRobloxForegroundOnMain();
                svc.scheduleFgPoll();
            });
        }
    }

    @Override
    protected void onServiceConnected() {
        super.onServiceConnected();
        instance = this;
        overlayWindowCtx = createOverlayContext(this);
        refreshCachedDisplaySize();
        DisplayManager dm = (DisplayManager) getSystemService(Context.DISPLAY_SERVICE);
        if (dm != null) {
            dm.registerDisplayListener(displayListener, mainHandler);
        }
        mainHandler.post(() -> {
            if (instance != FischTouchService.this) return;
            dispatchSeq++;
            planner.resetAll();
            activeStroke = null;
            if (FischCaptureService.isMacroActive()) {
                refreshRobloxForegroundOnMain();
                scheduleFgPoll();
            }
        });
    }

    @Override
    public void onAccessibilityEvent(AccessibilityEvent event) {
        // Avoid 24/7 IPC overhead when FischMacro is stopped or in Standby!
        if (event == null || !FischCaptureService.isMacroActive()) return;
        refreshRobloxForegroundOnMain();
    }

    @Override
    public void onInterrupt() {
        mainHandler.post(() -> {
            if (instance != FischTouchService.this) return;
            dispatchSeq++;
            planner.onGestureCancelled(SystemClock.uptimeMillis());
            activeStroke = null;
            notifyCancelled();
        });
    }

    @Override
    public void onDestroy() {
        DisplayManager dm = (DisplayManager) getSystemService(Context.DISPLAY_SERVICE);
        if (dm != null) {
            try {
                dm.unregisterDisplayListener(displayListener);
            } catch (Throwable ignored) {}
        }
        mainHandler.removeCallbacksAndMessages(null);
        watchdogScheduled = false;
        fgPollScheduled = false;
        dispatchSeq++;
        planner.resetAll();
        activeStroke = null;
        robloxForegroundActive = false;
        if (instance == this) instance = null;
        super.onDestroy();
    }

    private void refreshCachedDisplaySize() {
        int[] sz = getRealDisplaySize(overlayWindowCtx != null ? overlayWindowCtx : this);
        if (sz[0] >= 100 && sz[1] >= 100) {
            cachedDispW = sz[0];
            cachedDispH = sz[1];
        }
    }

    private void scheduleFgPoll() {
        if (!fgPollScheduled && instance == this) {
            fgPollScheduled = true;
            mainHandler.postDelayed(fgRefreshTask, 250L);
        }
    }

    /**
     * Runs strictly on main thread: inspects interactive windows with OEM-safe filtering:
     *  - Rejects active IME keyboard, interactive SystemUI notification shade / dialogs ABOVE Roblox,
     *    split-screen (second app >= 20% area), floating PiP/chat above Roblox (>= 4% area), and MainActivity.
     *  - Tolerates passive OEM Game Booster / Game Turbo overlays, letterboxed foldables/21:9 (>= 55% area),
     *    and Vulkan SurfaceView transient null roots (falls through to getRootInActiveWindow()).
     */
    private void refreshRobloxForegroundOnMain() {
        if (hostActivityForeground) {
            robloxForegroundActive = false;
            return;
        }
        try {
            long dispArea = Math.max(1L, (long) cachedDispW * (long) cachedDispH);
            List<AccessibilityWindowInfo> windows = getWindows();
            boolean sawAnyAppPackage = false;

            if (windows != null && !windows.isEmpty()) {
                boolean hasActiveIme = false;
                boolean robloxFound = false;
                int robloxLayer = Integer.MIN_VALUE;
                long robloxArea = 0L;
                boolean robloxActive = false;

                boolean hasBlockingOtherApp = false;
                int maxOtherAppLayer = Integer.MIN_VALUE;
                long maxOtherAppArea = 0L;

                // Track suspicious large TYPE_SYSTEM windows so we only compare against robloxLayer afterward
                boolean hasLargeActiveSystemUi = false;
                int maxBlockingSysLayer = Integer.MIN_VALUE;

                Rect bounds = new Rect();
                for (AccessibilityWindowInfo w : windows) {
                    if (w == null) continue;
                    try {
                        int type = w.getType();
                        w.getBoundsInScreen(bounds);
                        long area = Math.max(0L, (long) bounds.width() * (long) bounds.height());
                        int layer = w.getLayer();
                        boolean winActive = w.isActive() || w.isFocused();

                        if (type == AccessibilityWindowInfo.TYPE_INPUT_METHOD && area > dispArea / 12) {
                            hasActiveIme = true;
                            continue;
                        }
                        if (type == AccessibilityWindowInfo.TYPE_SYSTEM) {
                            if (area * 100L >= dispArea * 30L) {
                                String sysPkg = extractPackageSafe(w);
                                boolean isSystemUiOrInteractive = winActive
                                        || "com.android.systemui".equals(sysPkg)
                                        || getPackageName().equals(sysPkg);
                                if (isSystemUiOrInteractive) {
                                    hasLargeActiveSystemUi = true;
                                    if (layer > maxBlockingSysLayer) maxBlockingSysLayer = layer;
                                }
                            }
                            continue;
                        }
                        if (type == AccessibilityWindowInfo.TYPE_APPLICATION) {
                            String pkg = extractPackageSafe(w);
                            if (!pkg.isEmpty()) sawAnyAppPackage = true;

                            if (HudSafeZones.isRobloxPackage(pkg)) {
                                if (!robloxFound || area > robloxArea) {
                                    robloxFound = true;
                                    robloxLayer = layer;
                                    robloxArea = area;
                                    robloxActive = winActive;
                                }
                            } else if (!pkg.isEmpty()) {
                                // Split-screen (>= 20% screen) or another foreground app
                                if (area * 100L >= dispArea * 20L || winActive) {
                                    hasBlockingOtherApp = true;
                                }
                                if (area * 100L >= dispArea * 4L && layer > maxOtherAppLayer) {
                                    maxOtherAppLayer = layer;
                                    maxOtherAppArea = area;
                                }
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

                if (hasActiveIme) {
                    robloxForegroundActive = false;
                    return;
                }
                if (robloxFound) {
                    boolean systemBlockingAbove = hasLargeActiveSystemUi && maxBlockingSysLayer > robloxLayer;
                    boolean pipOrFloatingAbove = maxOtherAppArea > 0L && maxOtherAppLayer > robloxLayer;
                    boolean areaOk = robloxArea * 100L >= dispArea * 55L;
                    robloxForegroundActive = areaOk && !hasBlockingOtherApp && !systemBlockingAbove && !pipOrFloatingAbove
                            && (robloxActive || !hasLargeActiveSystemUi);
                    return;
                }
                // If non-Roblox apps were explicitly identified, Roblox is NOT foreground
                if (sawAnyAppPackage) {
                    robloxForegroundActive = false;
                    return;
                }
                // Otherwise (e.g. Vulkan SurfaceView returned null roots for all TYPE_APPLICATION windows),
                // fall through to getRootInActiveWindow() instead of prematurely failing!
            }

            AccessibilityNodeInfo activeRoot = getRootInActiveWindow();
            if (activeRoot != null) {
                try {
                    CharSequence p = activeRoot.getPackageName();
                    String pkg = p != null ? p.toString() : "";
                    robloxForegroundActive = HudSafeZones.isRobloxPackage(pkg);
                    return;
                } finally {
                    recycleNodeCompat(activeRoot);
                }
            }
        } catch (Throwable ignored) {
            // Transient Accessibility IPC failure during window switches: fail closed safely
        }
        robloxForegroundActive = false;
    }

    private static String extractPackageSafe(AccessibilityWindowInfo w) {
        AccessibilityNodeInfo root = null;
        try {
            root = w.getRoot();
            if (root != null) {
                CharSequence p = root.getPackageName();
                return p != null ? p.toString() : "";
            }
        } catch (Throwable ignored) {
        } finally {
            recycleNodeCompat(root);
        }
        return "";
    }

    @SuppressWarnings("deprecation")
    private static void recycleNodeCompat(AccessibilityNodeInfo node) {
        if (node != null && Build.VERSION.SDK_INT < Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            try {
                node.recycle();
            } catch (Throwable ignored) {}
        }
    }

    public boolean isInCancelCooldown() {
        return planner.isInCancelCooldown(SystemClock.uptimeMillis());
    }

    public void setDesiredHold(boolean hold, float normX, float normY, long sliceMs) {
        final float clampedX = TrackingModels.clampF(normX, 0.02f, 0.98f);
        final float clampedY = TrackingModels.clampF(normY, 0.02f, 0.98f);
        final long clampedSlice = Math.max(25L, Math.min(80L, sliceMs));
        Runnable task = () -> {
            if (instance != FischTouchService.this) return;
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
            if (instance != FischTouchService.this) return;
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
            if (instance != FischTouchService.this) return;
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
        if (instance != this || cmd == null || cmd.type == TouchChainPlanner.ActionType.NONE) return;

        Path path = new Path();
        path.moveTo(cmd.x, cmd.y);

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
                if (instance != FischTouchService.this || seq != dispatchSeq) return;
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
                if (instance != FischTouchService.this || seq != dispatchSeq) return;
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
        if (!watchdogScheduled && instance == this) {
            watchdogScheduled = true;
            mainHandler.postDelayed(watchdogTask, 250L);
        }
    }

    private float[] toDisplayPx(float normX, float normY) {
        int w = Math.max(100, cachedDispW);
        int h = Math.max(100, cachedDispH);
        float px = TrackingModels.clampF(normX * w, 2f, w - 2f);
        float py = TrackingModels.clampF(normY * h, 2f, h - 2f);
        return new float[]{px, py};
    }

    /** Creates an API 30+ visual WindowContext for TYPE_APPLICATION_OVERLAY (avoids IncorrectContextUseViolation). */
    public static Context createOverlayContext(Context base) {
        Context app = base.getApplicationContext();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            DisplayManager dm = (DisplayManager) app.getSystemService(Context.DISPLAY_SERVICE);
            Display display = dm != null ? dm.getDisplay(Display.DEFAULT_DISPLAY) : null;
            if (display != null) {
                try {
                    return app.createDisplayContext(display)
                            .createWindowContext(WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY, null);
                } catch (Throwable ignored) {}
            }
        }
        return app;
    }

    @SuppressWarnings("deprecation")
    public static int[] getRealDisplaySize(Context ctx) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            WindowManager wm = (WindowManager) ctx.getSystemService(Context.WINDOW_SERVICE);
            if (wm != null) {
                try {
                    Rect bounds = wm.getMaximumWindowMetrics().getBounds();
                    if (bounds.width() > 0 && bounds.height() > 0) {
                        return new int[]{bounds.width(), bounds.height()};
                    }
                } catch (Throwable ignored) {}
            }
        }
        DisplayManager dm = (DisplayManager) ctx.getSystemService(Context.DISPLAY_SERVICE);
        Display display = dm != null ? dm.getDisplay(Display.DEFAULT_DISPLAY) : null;
        if (display != null) {
            DisplayMetrics metrics = new DisplayMetrics();
            display.getRealMetrics(metrics);
            if (metrics.widthPixels > 0 && metrics.heightPixels > 0) {
                return new int[]{metrics.widthPixels, metrics.heightPixels};
            }
        }
        return new int[]{1920, 1080};
    }
}
