package id.romulti.fisch;

import android.app.Activity;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.graphics.Color;
import android.graphics.PixelFormat;
import android.hardware.display.DisplayManager;
import android.hardware.display.VirtualDisplay;
import android.media.Image;
import android.media.ImageReader;
import android.media.projection.MediaProjection;
import android.media.projection.MediaProjectionManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.view.Display;

import java.nio.ByteBuffer;

import id.romulti.fisch.core.CastMeter;
import id.romulti.fisch.core.CatchProgressReader;
import id.romulti.fisch.core.FishingLivenessGuard;
import id.romulti.fisch.core.FishingTracker;
import id.romulti.fisch.core.MacroConfig;
import id.romulti.fisch.core.ModalDismissDetector;
import id.romulti.fisch.core.RodProfile;
import id.romulti.fisch.core.RodSafeguardCadence;
import id.romulti.fisch.core.TrackingModels;

/**
 * Foreground MediaProjection service implementing the full Desktop v1.0.11 Auto-Reel loop
 * on Android 8.0–15 (API 26–35) with STANDBY retention (no consent re-prompt on Start/Stop),
 * loop-generation isolation, bulk row-copy modal scanning, cached-frame static-screen resilience,
 * Rod Safeguard, and optional Modal Auto-Dismiss.
 */
public final class FischCaptureService extends Service {
    public static final String ACTION_START_STANDBY = "id.romulti.fisch.ACTION_START_STANDBY";
    public static final String ACTION_OPEN_CALIBRATION = "id.romulti.fisch.ACTION_OPEN_CALIBRATION";
    public static final String ACTION_STOP_SERVICE = "id.romulti.fisch.ACTION_STOP_SERVICE";
    public static final String EXTRA_RESULT_CODE = "result_code";
    public static final String EXTRA_RESULT_DATA = "result_data";
    public static final String EXTRA_USE_LAUNCHER_CHIP = "use_launcher_chip";

    private static final String CHANNEL_ID = "fisch_macro_channel";
    private static final int NOTIF_ID = 7101;

    public interface StateListener {
        void onServiceStateChanged();
    }

    private enum EngineState {
        IDLE,
        CASTING,
        WATCHING,
        FISHING
    }

    private static volatile boolean serviceRunning;
    private static volatile boolean macroActive;
    private static volatile StateListener stateListener;

    private final Handler mainHandler = new Handler(Looper.getMainLooper());
    private final Object captureLock = new Object();

    private Context displayCtx;
    private volatile MacroConfig liveConfig;
    private volatile RodProfile liveRod;
    private volatile boolean activeLoopRunning;
    private volatile long loopGeneration;
    private volatile boolean screenOff;
    private volatile boolean calibrationOpen;
    private volatile boolean cancelResetRequested;

    // Protected by captureLock (prevents torn width/height pairs across rotations)
    private boolean surfaceResizePending;
    private int pendingWidth;
    private int pendingHeight;

    private MediaProjection mediaProjection;
    private VirtualDisplay virtualDisplay;
    private ImageReader imageReader;
    private volatile int capWidth;
    private volatile int capHeight;
    private int capDensityDpi;

    private OverlayController overlayController;
    private CalibrationOverlay calibrationOverlay;
    private Thread workerThread;

    // Reusable zero-allocation RGBA crop buffers (worker thread only)
    private byte[] fishBuf;
    private byte[] progressBuf;
    private byte[] lumaBuf;
    private byte[] castMeterBuf;
    private byte[] modalBuf;
    private byte[] modalRowScratch;

    private final SharedPreferences.OnSharedPreferenceChangeListener prefsListener = (sp, key) -> {
        if (FischPrefs.KEY_CONFIG_REV.equals(key)) {
            reloadConfigLive();
        }
    };

    private final BroadcastReceiver screenReceiver = new BroadcastReceiver() {
        @Override
        public void onReceive(Context context, Intent intent) {
            if (intent == null) return;
            String action = intent.getAction();
            if (Intent.ACTION_SCREEN_OFF.equals(action)) {
                screenOff = true;
                forceTouchRelease();
            } else if (Intent.ACTION_USER_PRESENT.equals(action) || Intent.ACTION_SCREEN_ON.equals(action)) {
                PowerManager pm = (PowerManager) getSystemService(Context.POWER_SERVICE);
                screenOff = pm != null && !pm.isInteractive();
            }
        }
    };

    private final DisplayManager.DisplayListener displayListener = new DisplayManager.DisplayListener() {
        @Override public void onDisplayAdded(int displayId) {}
        @Override public void onDisplayRemoved(int displayId) {}

        @Override
        public void onDisplayChanged(int displayId) {
            if (displayId != Display.DEFAULT_DISPLAY) return;
            Context ctx = displayCtx != null ? displayCtx : FischCaptureService.this;
            int[] sz = FischTouchService.getRealDisplaySize(ctx);
            synchronized (captureLock) {
                capDensityDpi = readCurrentDensityDpi(ctx);
                if (sz[0] > 100 && sz[1] > 100 && (sz[0] != capWidth || sz[1] != capHeight)) {
                    pendingWidth = sz[0];
                    pendingHeight = sz[1];
                    surfaceResizePending = true;
                }
            }
            if (overlayController != null) overlayController.onDisplayChanged();
            if (calibrationOverlay != null) calibrationOverlay.onDisplayChanged();
        }
    };

    private final MediaProjection.Callback projectionCallback = new MediaProjection.Callback() {
        @Override
        public void onStop() {
            mainHandler.post(() -> teardownAndStopSelf());
        }

        @Override
        public void onCapturedContentResize(int width, int height) {
            synchronized (captureLock) {
                if (width > 100 && height > 100 && (width != capWidth || height != capHeight)) {
                    pendingWidth = width;
                    pendingHeight = height;
                    surfaceResizePending = true;
                }
            }
        }

        @Override
        public void onCapturedContentVisibilityChanged(boolean isVisible) {
            if (!isVisible) {
                forceTouchRelease();
            }
        }
    };

    public static boolean isServiceRunning() {
        return serviceRunning;
    }

    public static boolean isMacroActive() {
        return macroActive;
    }

    public static void setStateListener(StateListener listener) {
        stateListener = listener;
    }

    private void notifyStateChanged() {
        mainHandler.post(() -> {
            StateListener l = stateListener;
            if (l != null) l.onServiceStateChanged();
        });
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    @Override
    public void onCreate() {
        super.onCreate();
        displayCtx = FischTouchService.createOverlayContext(this);
        createNotificationChannel();
        reloadConfigLive();
        FischPrefs.registerListener(this, prefsListener);

        PowerManager pm = (PowerManager) getSystemService(Context.POWER_SERVICE);
        screenOff = pm != null && !pm.isInteractive();

        IntentFilter filter = new IntentFilter();
        filter.addAction(Intent.ACTION_SCREEN_OFF);
        filter.addAction(Intent.ACTION_SCREEN_ON);
        filter.addAction(Intent.ACTION_USER_PRESENT);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            registerReceiver(screenReceiver, filter, Context.RECEIVER_NOT_EXPORTED);
        } else {
            registerReceiver(screenReceiver, filter);
        }

        DisplayManager dm = (DisplayManager) getSystemService(Context.DISPLAY_SERVICE);
        if (dm != null) {
            dm.registerDisplayListener(displayListener, mainHandler);
        }

        FischTouchService.setCancelListener(() -> cancelResetRequested = true);

        calibrationOverlay = new CalibrationOverlay(this, saved -> {
            calibrationOpen = false;
            if (saved) reloadConfigLive();
            updatePillStatus(activeLoopRunning, activeLoopRunning ? "Resumed" : "Standby",
                    activeLoopRunning ? Color.parseColor("#38BDF8") : Color.parseColor("#94A3B8"));
        });

        overlayController = new OverlayController(this, new OverlayController.Callbacks() {
            @Override
            public void onToggleStartStop() {
                if (activeLoopRunning) {
                    enterStandby();
                } else {
                    startActiveLoop();
                }
            }

            @Override
            public void onOpenCalibration() {
                openCalibrationOverlay(false);
            }

            @Override
            public void onExitRequested() {
                teardownAndStopSelf();
            }
        });
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent == null) {
            if (!serviceRunning) stopSelf();
            return START_NOT_STICKY;
        }
        String action = intent.getAction();
        if (ACTION_STOP_SERVICE.equals(action)) {
            teardownAndStopSelf();
            return START_NOT_STICKY;
        }
        if (ACTION_OPEN_CALIBRATION.equals(action)) {
            if (serviceRunning) {
                boolean useChip = intent.getBooleanExtra(EXTRA_USE_LAUNCHER_CHIP, false);
                openCalibrationOverlay(useChip);
            } else {
                stopSelf();
            }
            return START_NOT_STICKY;
        }
        if (ACTION_START_STANDBY.equals(action)) {
            int resultCode = intent.getIntExtra(EXTRA_RESULT_CODE, Activity.RESULT_CANCELED);
            Intent resultData = getParcelableExtraCompat(intent, EXTRA_RESULT_DATA);

            if (resultCode != Activity.RESULT_OK || resultData == null) {
                stopSelf();
                return START_NOT_STICKY;
            }

            // Android 14/15: promote to foreground with MEDIA_PROJECTION before getMediaProjection, guarded safely
            Notification notif = buildNotification("Standby — tap Start on pill in Roblox");
            try {
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    startForeground(NOTIF_ID, notif, ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION);
                } else {
                    startForeground(NOTIF_ID, notif);
                }
            } catch (RuntimeException ex) {
                teardownAndStopSelf();
                return START_NOT_STICKY;
            }

            if (activeLoopRunning) {
                enterStandby();
            }

            if (!initMediaProjection(resultCode, resultData)) {
                teardownAndStopSelf();
                return START_NOT_STICKY;
            }

            serviceRunning = true;
            macroActive = false;
            reloadConfigLive();
            overlayController.show(liveConfig);
            updatePillStatus(false, "Standby", Color.parseColor("#94A3B8"));
            notifyStateChanged();
        }
        return START_NOT_STICKY;
    }

    @SuppressWarnings("deprecation")
    private static Intent getParcelableExtraCompat(Intent intent, String key) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            return intent.getParcelableExtra(key, Intent.class);
        }
        return intent.getParcelableExtra(key);
    }

    private static int readCurrentDensityDpi(Context ctx) {
        DisplayMetrics dm = ctx.getResources().getDisplayMetrics();
        return Math.max(120, dm != null ? dm.densityDpi : 320);
    }

    private boolean initMediaProjection(int resultCode, Intent resultData) {
        releaseProjectionResources();
        MediaProjectionManager mpm = (MediaProjectionManager) getSystemService(Context.MEDIA_PROJECTION_SERVICE);
        if (mpm == null) return false;
        try {
            mediaProjection = mpm.getMediaProjection(resultCode, resultData);
            if (mediaProjection == null) return false;

            // Android 14/15 requirement: register Callback BEFORE createVirtualDisplay!
            mediaProjection.registerCallback(projectionCallback, mainHandler);

            Context ctx = displayCtx != null ? displayCtx : this;
            int[] sz = FischTouchService.getRealDisplaySize(ctx);
            synchronized (captureLock) {
                capWidth = Math.max(320, sz[0]);
                capHeight = Math.max(240, sz[1]);
                capDensityDpi = readCurrentDensityDpi(ctx);
                surfaceResizePending = false;

                // Start in STANDBY with surface = null (zero frame drain until Start is tapped)
                virtualDisplay = mediaProjection.createVirtualDisplay(
                        "FischMacroCapture",
                        capWidth,
                        capHeight,
                        capDensityDpi,
                        DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                        null,
                        null,
                        mainHandler
                );
                return virtualDisplay != null;
            }
        } catch (Throwable ex) {
            releaseProjectionResources();
            return false;
        }
    }

    private void startActiveLoop() {
        if (activeLoopRunning || mediaProjection == null || virtualDisplay == null) return;
        if (calibrationOverlay != null) {
            calibrationOverlay.dismiss(false);
        }
        calibrationOpen = false;
        reloadConfigLive();

        boolean readerOk;
        synchronized (captureLock) {
            surfaceResizePending = false;
            Context ctx = displayCtx != null ? displayCtx : this;
            int[] sz = FischTouchService.getRealDisplaySize(ctx);
            capDensityDpi = readCurrentDensityDpi(ctx);
            if (sz[0] > 100 && sz[1] > 100) {
                capWidth = sz[0];
                capHeight = sz[1];
            }
            readerOk = recreateImageReaderLocked(capWidth, capHeight);
        }
        if (!readerOk) {
            updatePillStatus(false, "Capture Err", Color.parseColor("#EF4444"));
            return;
        }

        final long myGen = ++loopGeneration;
        activeLoopRunning = true;
        macroActive = true;
        FischTouchService.requestForegroundPoll();
        updateNotification("Running Auto-Reel (" + (liveRod != null ? liveRod.name : RodProfile.DEFAULT_UI_NAME) + ")");
        updatePillStatus(true, "Watching", Color.parseColor("#38BDF8"));
        notifyStateChanged();

        workerThread = new Thread(() -> runAutoReelLoop(myGen), "FischMobileEngine");
        workerThread.setPriority(Thread.NORM_PRIORITY + 1);
        workerThread.start();
    }

    private void enterStandby() {
        loopGeneration++;
        activeLoopRunning = false;
        macroActive = false;
        if (calibrationOverlay != null) {
            calibrationOverlay.dismiss(false);
        }
        calibrationOpen = false;
        stopWorkerThread();
        forceTouchRelease();

        // Keep MediaProjection + VirtualDisplay alive with surface = null so Start never re-prompts
        synchronized (captureLock) {
            if (virtualDisplay != null) {
                try {
                    virtualDisplay.setSurface(null);
                } catch (Throwable ignored) {}
            }
            closeImageReaderLocked();
        }
        if (serviceRunning) {
            updateNotification("Standby — tap Start on pill in Roblox");
            updatePillStatus(false, "Standby", Color.parseColor("#94A3B8"));
        }
        notifyStateChanged();
    }

    private void stopWorkerThread() {
        Thread t = workerThread;
        workerThread = null;
        if (t != null && t != Thread.currentThread()) {
            t.interrupt();
            try {
                t.join(350L);
            } catch (InterruptedException ignored) {
                Thread.currentThread().interrupt();
            }
        }
    }

    private void openCalibrationOverlay(boolean useLauncherChip) {
        calibrationOpen = true;
        forceTouchRelease();
        if (activeLoopRunning) {
            updatePillStatus(true, "Aligning", Color.parseColor("#F59E0B"));
        }
        if (calibrationOverlay != null) {
            if (useLauncherChip) {
                calibrationOverlay.showLauncherChip();
            } else {
                calibrationOverlay.show();
            }
        }
    }

    private void reloadConfigLive() {
        MacroConfig cfg = FischPrefs.loadConfig(this);
        RodProfile rod = FischPrefs.resolveActiveRod(this, cfg);
        liveConfig = cfg;
        liveRod = rod;
        if (overlayController != null) {
            overlayController.updateConfig(cfg);
        }
    }

    private boolean recreateImageReaderLocked(int w, int h) {
        // Detach VirtualDisplay surface BEFORE closing old ImageReader to prevent SurfaceFlinger freeze
        if (virtualDisplay != null) {
            try {
                virtualDisplay.setSurface(null);
            } catch (Throwable ignored) {}
        }
        closeImageReaderLocked();
        if (virtualDisplay == null || w < 100 || h < 100) return false;
        capWidth = w;
        capHeight = h;
        try {
            imageReader = ImageReader.newInstance(capWidth, capHeight, PixelFormat.RGBA_8888, 2);
            virtualDisplay.resize(capWidth, capHeight, capDensityDpi);
            virtualDisplay.setSurface(imageReader.getSurface());
            return true;
        } catch (Throwable ignored) {
            closeImageReaderLocked();
            return false;
        }
    }

    private void closeImageReaderLocked() {
        if (imageReader != null) {
            try {
                imageReader.close();
            } catch (Throwable ignored) {}
            imageReader = null;
        }
    }

    private boolean isLoopCurrent(long myGen) {
        return activeLoopRunning && loopGeneration == myGen;
    }

    private void runAutoReelLoop(long myGen) {
        boolean unexpectedFailure = false;
        try {
            runAutoReelLoopInner(myGen);
        } catch (Throwable ex) {
            unexpectedFailure = true;
        } finally {
            forceTouchRelease();
            if (unexpectedFailure && isLoopCurrent(myGen)) {
                activeLoopRunning = false;
                macroActive = false;
                mainHandler.post(() -> {
                    synchronized (captureLock) {
                        if (virtualDisplay != null) {
                            try {
                                virtualDisplay.setSurface(null);
                            } catch (Throwable ignored) {}
                        }
                        closeImageReaderLocked();
                    }
                    updateNotification("Paused after capture error — tap Start to resume");
                    updatePillStatus(false, "Error", Color.parseColor("#EF4444"));
                    notifyStateChanged();
                });
            }
        }
    }

    private void runAutoReelLoopInner(long myGen) {
        FishingTracker tracker = new FishingTracker();
        FishingLivenessGuard livenessGuard = new FishingLivenessGuard();
        CastMeter castMeter = new CastMeter();

        EngineState state = EngineState.IDLE;
        boolean isHoldingNow = false;
        boolean lastPdIntendedHold = false;
        boolean waitForClearBar = false;
        int clearBarFrames = 0;

        double lastFrameSec = nowSec();
        double nextCastActionSec = lastFrameSec + 0.25;
        double castStartSec = 0.0;
        double castReleaseAtSec = 0.0;
        double watchStartSec = 0.0;
        double fishingStartSec = 0.0;
        double targetLostStartSec = 0.0;
        double barGoneStartSec = 0.0;
        int barGoneFrames = 0;

        double lastProgressScanSec = -10.0;
        boolean sampledProgress = false;
        boolean progressWasFull = false;

        double castBaselineLuma = -1.0;
        double lastLumaSampleSec = 0.0;
        boolean screenDimmedDetected = false;
        int consecutiveDimSamples = 0;
        double dimBoostExtraUntilSec = 0.0;

        int consecutiveFailedCasts = 0;
        int lastSafeguardRecoveredAtFailCount = 0;
        int consecutiveDetectFrames = 0;

        double suppressStaticUntilSec = 0.0;
        double suppressedStaticBoxX = 0.0;
        double suppressedStaticTargetX = 0.0;
        int suppressedClearFrames = 0;

        double lastModalScanSec = -10.0;
        double lastModalCopySec = -10.0;
        int consecutiveModalHits = 0;
        double modalCooldownUntilSec = 0.0;

        // Cached last valid landscape frame so static screens (frozen Disconnect modal or cast hold)
        // NEVER stall timers, cast release, watchdogs, or ModalDismissDetector!
        boolean hasCachedFrame = false;
        double lastFreshFrameSec = 0.0;
        int cachedImgH = 0;
        int cachedFishW = 0, cachedFishH = 0;
        int cachedLumaW = 0, cachedLumaH = 0;
        int cachedModalW = 0, cachedModalH = 0;
        TrackingModels.TrackingFrameResult cachedFrame = null;
        boolean cachedAllowContrast = false;
        boolean cachedDimmed = false;

        double lastPillUpdateSec = 0.0;
        String activeRodName = "";

        while (isLoopCurrent(myGen)) {
            long loopStartMs = SystemClock.uptimeMillis();
            double now = nowSec();
            double dt = now - lastFrameSec;
            if (dt <= 0.0005) dt = 0.001;
            if (dt > 0.12) dt = 0.12;
            lastFrameSec = now;

            MacroConfig cfg = liveConfig;
            RodProfile rod = liveRod;
            if (cfg == null || rod == null) {
                sleepQuiet(100L);
                continue;
            }
            if (!rod.name.equals(activeRodName)) {
                activeRodName = rod.name;
                tracker.resetSession();
                livenessGuard.reset();
                consecutiveDetectFrames = 0;
            }

            // Handle pending orientation/content resize atomically under captureLock (release hold & reset state!)
            int resizeW = 0, resizeH = 0;
            boolean doResize = false;
            synchronized (captureLock) {
                if (surfaceResizePending) {
                    surfaceResizePending = false;
                    resizeW = pendingWidth;
                    resizeH = pendingHeight;
                    doResize = true;
                }
            }
            if (doResize) {
                if (isHoldingNow) {
                    forceTouchRelease();
                    isHoldingNow = false;
                }
                state = EngineState.IDLE;
                tracker.resetCatchState();
                livenessGuard.reset();
                waitForClearBar = false;
                clearBarFrames = 0;
                consecutiveDetectFrames = 0;
                barGoneStartSec = 0.0;
                barGoneFrames = 0;
                suppressStaticUntilSec = 0.0;
                screenDimmedDetected = false;
                consecutiveDimSamples = 0;
                dimBoostExtraUntilSec = 0.0;
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedFishH = 0;
                cachedLumaW = 0;
                cachedLumaH = 0;
                cachedModalW = 0;
                cachedModalH = 0;
                cachedFrame = null;
                boolean ok;
                synchronized (captureLock) {
                    ok = resizeW <= 100 || resizeH <= 100 || recreateImageReaderLocked(resizeW, resizeH);
                }
                if (!ok) {
                    activeLoopRunning = false;
                    macroActive = false;
                    updateNotification("Capture resize failed — tap Start to resume");
                    updatePillStatus(false, "Capture Err", Color.parseColor("#EF4444"));
                    notifyStateChanged();
                    return;
                }
                sleepQuiet(80L);
                continue;
            }

            // Pre-frame safety gates
            FischTouchService touch = FischTouchService.getInstance();
            if (touch == null) {
                isHoldingNow = false;
                state = EngineState.IDLE;
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedLumaW = 0;
                cachedModalW = 0;
                cachedFrame = null;
                if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Enable Touch", Color.parseColor("#EF4444"));
                }
                sleepQuiet(250L);
                continue;
            }

            if (cancelResetRequested) {
                cancelResetRequested = false;
                isHoldingNow = false;
                touch.forceRelease();
                tracker.resetControlMotion();
                if (state == EngineState.CASTING) {
                    state = EngineState.IDLE;
                    nextCastActionSec = now + 0.50;
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Cast Interrupted", Color.parseColor("#F59E0B"));
                }
            }

            if (screenOff || calibrationOpen) {
                if (isHoldingNow) {
                    touch.forceRelease();
                    isHoldingNow = false;
                }
                state = EngineState.IDLE;
                tracker.resetCatchState();
                livenessGuard.reset();
                waitForClearBar = false;
                clearBarFrames = 0;
                consecutiveDetectFrames = 0;
                barGoneStartSec = 0.0;
                barGoneFrames = 0;
                suppressStaticUntilSec = 0.0;
                screenDimmedDetected = false;
                consecutiveDimSamples = 0;
                dimBoostExtraUntilSec = 0.0;
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedLumaW = 0;
                cachedModalW = 0;
                cachedFrame = null;
                if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, calibrationOpen ? "Aligning" : "Paused", Color.parseColor("#F59E0B"));
                }
                sleepQuiet(200L);
                continue;
            }

            if (!FischTouchService.isRobloxInForeground()) {
                if (isHoldingNow) {
                    touch.forceRelease();
                    isHoldingNow = false;
                }
                if (state != EngineState.IDLE) {
                    state = EngineState.IDLE;
                    tracker.resetCatchState();
                    livenessGuard.reset();
                    waitForClearBar = false;
                    clearBarFrames = 0;
                    consecutiveDetectFrames = 0;
                    barGoneStartSec = 0.0;
                    barGoneFrames = 0;
                    suppressStaticUntilSec = 0.0;
                    screenDimmedDetected = false;
                    consecutiveDimSamples = 0;
                    dimBoostExtraUntilSec = 0.0;
                }
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedLumaW = 0;
                cachedModalW = 0;
                cachedFrame = null;
                consecutiveModalHits = 0;
                nextCastActionSec = Math.max(nextCastActionSec, now + 0.5);
                if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Wait Roblox", Color.parseColor("#F59E0B"));
                }
                sleepQuiet(250L);
                continue;
            }

            // Portrait orientation guard (also resets state/tracker so no stale timers survive rotation)
            if (capWidth > 0 && capWidth <= capHeight) {
                if (isHoldingNow) {
                    touch.forceRelease();
                    isHoldingNow = false;
                }
                state = EngineState.IDLE;
                tracker.resetCatchState();
                livenessGuard.reset();
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedLumaW = 0;
                cachedModalW = 0;
                cachedFrame = null;
                if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Landscape!", Color.parseColor("#EF4444"));
                }
                sleepQuiet(200L);
                continue;
            }

            // Decide which auxiliary ROIs we need on this tick
            boolean wantProgress = (state == EngineState.FISHING) && !progressWasFull
                    && (now - lastProgressScanSec >= 0.20);
            boolean wantCastMeter = (state == EngineState.CASTING) && cfg.castHoldSeconds >= 0.85
                    && (now - castStartSec >= 0.25) && now < castReleaseAtSec;
            boolean wantLuma = ((state == EngineState.WATCHING) && cfg.enableScreenDimWatchdog
                    && (castBaselineLuma <= 14.0 || (now - lastLumaSampleSec >= 0.22)))
                    || (state == EngineState.CASTING && (wantCastMeter || now >= castReleaseAtSec - 0.08));
            double modalCopyInterval = (state == EngineState.FISHING) ? 1.0 : 0.35;
            boolean wantModalCopy = cfg.autoDismissModal
                    && (cachedModalW == 0 || (now - lastModalCopySec >= modalCopyInterval));

            int progW = 0, progH = 0;
            int castW = 0, castH = 0;
            boolean isFreshFrame = false;
            boolean sawPortraitImage = false;

            synchronized (captureLock) {
                Image img = null;
                if (imageReader != null) {
                    try {
                        img = imageReader.acquireLatestImage();
                    } catch (Throwable ignored) {
                        img = null;
                    }
                }
                if (img != null) {
                    try {
                        int imgW = img.getWidth();
                        int imgH = img.getHeight();
                        if (imgW <= imgH) {
                            sawPortraitImage = true;
                        } else if (imgW >= 320 && imgH >= 200) {
                            Image.Plane plane = img.getPlanes()[0];
                            ByteBuffer bb = plane.getBuffer();
                            int rowStride = plane.getRowStride();
                            int pixelStride = plane.getPixelStride();

                            // 1. FishArea ROI
                            int fx = clampPx(Math.round(cfg.fishArea.left * imgW), 0, imgW - 24);
                            int fy = clampPx(Math.round(cfg.fishArea.top * imgH), 0, imgH - 8);
                            int fw = clampPx(Math.round(cfg.fishArea.width * imgW), 24, imgW - fx);
                            int fh = clampPx(Math.round(cfg.fishArea.height * imgH), 8, imgH - fy);
                            fishBuf = ensureBuf(fishBuf, fw * fh * 4);
                            if (copyCropRgba(bb, rowStride, pixelStride, fx, fy, fw, fh, fishBuf)) {
                                cachedImgH = imgH;
                                cachedFishW = fw;
                                cachedFishH = fh;
                                hasCachedFrame = true;
                                isFreshFrame = true;
                                lastFreshFrameSec = now;
                            }

                            // 2. Progress strip below FishArea: fixed viewport gap (~1.2% H) skips bar bottom border
                            //    without jumping past the progress bar into the Roblox Mobile Hotbar!
                            if (isFreshFrame && wantProgress) {
                                int gapPx = Math.max(4, Math.min(fh / 2, Math.round(imgH * 0.012f)));
                                int py = clampPx(fy + fh + gapPx, 0, imgH - 12);
                                int pw = fw;
                                int ph = clampPx(Math.max(16, Math.round(imgH * 0.050f)), 10, imgH - py);
                                if (pw >= 100 && ph >= 10) {
                                    progressBuf = ensureBuf(progressBuf, pw * ph * 4);
                                    if (copyCropRgba(bb, rowStride, pixelStride, fx, py, pw, ph, progressBuf)) {
                                        progW = pw;
                                        progH = ph;
                                    }
                                }
                            }

                            // 3. Watchdog dimming luma strip
                            if (isFreshFrame && wantLuma) {
                                int lx = imgW * 35 / 100;
                                int ly = imgH * 20 / 100;
                                int lw = Math.min(240, Math.max(40, imgW * 30 / 100));
                                int lh = Math.min(120, Math.max(30, imgH * 25 / 100));
                                lumaBuf = ensureBuf(lumaBuf, lw * lh * 4);
                                if (copyCropRgba(bb, rowStride, pixelStride, lx, ly, lw, lh, lumaBuf)) {
                                    cachedLumaW = lw;
                                    cachedLumaH = lh;
                                }
                            }

                            // 4. CastMeter ROI (aspect-aware horizontal width centered on character: ~0.57 * imgH)
                            if (isFreshFrame && wantCastMeter) {
                                int cw = Math.min(imgW, Math.max(80, Math.round(imgH * 0.57f)));
                                int cx = Math.max(0, (imgW - cw) / 2);
                                int cy = imgH * 31 / 100;
                                int ch = Math.min(imgH - cy, imgH * 36 / 100);
                                if (cw >= 24 && ch >= 24) {
                                    castMeterBuf = ensureBuf(castMeterBuf, cw * ch * 4);
                                    if (copyCropRgba(bb, rowStride, pixelStride, cx, cy, cw, ch, castMeterBuf)) {
                                        castW = cw;
                                        castH = ch;
                                    }
                                }
                            }

                            // 5. Fast bulk-row copy of modal band (y: 0.28..0.76) for ModalDismissDetector
                            if (isFreshFrame && wantModalCopy) {
                                int ds = imgW > 1280 ? 2 : 1;
                                int mw = imgW / ds;
                                int mh = imgH / ds;
                                modalBuf = ensureBuf(modalBuf, mw * mh * 4);
                                modalRowScratch = ensureBuf(modalRowScratch, rowStride);
                                if (copyModalBandDownsampledRgba(bb, rowStride, pixelStride, imgW, imgH, ds, modalRowScratch, modalBuf)) {
                                    cachedModalW = mw;
                                    cachedModalH = mh;
                                    lastModalCopySec = now;
                                }
                            }
                        }
                    } catch (Throwable ignored) {
                        // Never allow transient ByteBuffer / stride issues to kill the capture worker
                    } finally {
                        img.close();
                    }
                }
            }

            if (sawPortraitImage) {
                if (isHoldingNow) {
                    touch.forceRelease();
                    isHoldingNow = false;
                }
                state = EngineState.IDLE;
                tracker.resetCatchState();
                livenessGuard.reset();
                hasCachedFrame = false;
                cachedFishW = 0;
                cachedLumaW = 0;
                cachedModalW = 0;
                cachedFrame = null;
                if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Landscape!", Color.parseColor("#EF4444"));
                }
                sleepQuiet(200L);
                continue;
            }

            if (!hasCachedFrame || cachedFishW < 24 || cachedFishH < 8) {
                if (state == EngineState.CASTING && now >= castReleaseAtSec) {
                    touch.setDesiredHold(false, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                    isHoldingNow = false;
                    state = EngineState.WATCHING;
                    watchStartSec = now;
                    lastLumaSampleSec = now;
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Watching", Color.parseColor("#38BDF8"));
                }
                sleepFrameBudget(loopStartMs, cfg.targetFps);
                continue;
            }

            // Optional Modal Auto-Dismiss check (runs even on frozen Disconnect modal screens!)
            if (cfg.autoDismissModal
                    && (state == EngineState.IDLE || state == EngineState.WATCHING)
                    && now >= modalCooldownUntilSec
                    && (now - lastModalScanSec >= 1.2)
                    && cachedModalW >= 240 && cachedModalH >= 160 && modalBuf != null) {
                lastModalScanSec = now;
                TrackingModels.ModalResult mr = ModalDismissDetector.detectInFullFrame(
                        modalBuf, cachedModalW, cachedModalH, cachedModalW * 4, 4, true);
                if (mr.found) {
                    consecutiveModalHits++;
                    if (consecutiveModalHits >= 2) {
                        consecutiveModalHits = 0;
                        if (isHoldingNow) {
                            touch.forceRelease();
                            isHoldingNow = false;
                        }
                        waitCancelCooldown(touch, myGen);
                        if (!isLoopCurrent(myGen) || !FischTouchService.isRobloxInForeground() || screenOff || calibrationOpen) continue;
                        touch.requestTap(mr.tapNormX, mr.tapNormY, 70L);
                        cachedModalW = 0;
                        cachedModalH = 0;
                        modalCooldownUntilSec = now + mr.cooldownSeconds;
                        nextCastActionSec = Math.max(nextCastActionSec, modalCooldownUntilSec);
                        state = EngineState.IDLE;
                        tracker.resetCatchState();
                        livenessGuard.reset();
                        lastPillUpdateSec = now;
                        updatePillStatus(true, mr.twoButtonDisconnect ? "Rejoining" : "Modal OK", Color.parseColor("#38BDF8"));
                        sleepQuiet(300L);
                        continue;
                    }
                } else {
                    consecutiveModalHits = 0;
                }
            }

            // Analyze FishArea ONLY on fresh frames or tracking mode transitions
            boolean allowContrast = (state == EngineState.FISHING);
            TrackingModels.TrackingFrameResult frame;
            if (isFreshFrame || cachedFrame == null
                    || allowContrast != cachedAllowContrast || screenDimmedDetected != cachedDimmed) {
                frame = tracker.analyzeFishBuffer(
                        fishBuf, cachedFishW, cachedFishH, cachedFishW * 4, 4, true,
                        rod, now, allowContrast,
                        cfg.globalToleranceBoost, cfg.globalEnhancedTracking, screenDimmedDetected);
                cachedFrame = frame;
                cachedAllowContrast = allowContrast;
                cachedDimmed = screenDimmedDetected;
            } else {
                frame = cachedFrame;
            }

            if (isFreshFrame && cfg.showMiniTrackerOnPill) {
                overlayController.updateMiniTracker(frame, isHoldingNow);
            }

            boolean usableNow = FishingTracker.isUsable(frame, cfg);
            boolean barPresentNow = FishingTracker.isBarPresent(frame);

            if (waitForClearBar) {
                if (!barPresentNow) {
                    if (isFreshFrame) clearBarFrames++;
                    if (clearBarFrames >= 3) {
                        waitForClearBar = false;
                        clearBarFrames = 0;
                    }
                } else {
                    clearBarFrames = 0;
                }
            }

            boolean suppressedStatic = false;
            if (now < suppressStaticUntilSec && usableNow) {
                boolean sameSpot = Math.abs(frame.boxCenterX - suppressedStaticBoxX) <= 10.0
                        && Math.abs(frame.targetLineX - suppressedStaticTargetX) <= 10.0;
                if (sameSpot) {
                    suppressedStatic = true;
                    suppressedClearFrames = 0;
                } else {
                    suppressStaticUntilSec = 0.0;
                }
            } else if (!usableNow && now < suppressStaticUntilSec) {
                if (isFreshFrame) suppressedClearFrames++;
                if (suppressedClearFrames >= 3) {
                    suppressStaticUntilSec = 0.0;
                }
            }

            // Entry into FISHING from IDLE / WATCHING ONLY (never abort CASTING mid-swing!)
            if (isFreshFrame && state != EngineState.FISHING && state != EngineState.CASTING
                    && !waitForClearBar && usableNow && !suppressedStatic) {
                consecutiveDetectFrames++;
                if (consecutiveDetectFrames >= 2) {
                    consecutiveDetectFrames = 0;
                    state = EngineState.FISHING;
                    tracker.resetCatchState();
                    livenessGuard.reset();
                    lastPdIntendedHold = false;
                    screenDimmedDetected = false;
                    consecutiveDimSamples = 0;
                    dimBoostExtraUntilSec = 0.0;
                    fishingStartSec = now;
                    targetLostStartSec = 0.0;
                    barGoneStartSec = 0.0;
                    barGoneFrames = 0;
                    sampledProgress = false;
                    progressWasFull = false;
                    lastProgressScanSec = -10.0;
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Reeling", Color.parseColor("#22C55E"));
                }
            } else if (state != EngineState.FISHING && isFreshFrame) {
                consecutiveDetectFrames = 0;
            }

            // === STATE MACHINE ===
            if (state == EngineState.FISHING) {
                double catchElapsed = now - fishingStartSec;
                boolean timedOut = catchElapsed >= cfg.maxCatchTimeoutSeconds;

                if (wantProgress && progW >= 100 && progH >= 10) {
                    lastProgressScanSec = now;
                    double prog = CatchProgressReader.readProgress(progressBuf, progW, progH, progW * 4, 4, true);
                    if (prog >= 0.0) {
                        livenessGuard.notifyProgress(prog);
                        if (prog < 0.80) sampledProgress = true;
                        if (sampledProgress && prog >= 0.93) progressWasFull = true;
                    }
                }
                if (sampledProgress || catchElapsed >= 2.0) {
                    consecutiveFailedCasts = 0;
                    lastSafeguardRecoveredAtFailCount = 0;
                }

                // If display froze (no fresh frames for >= 85ms) during FISHING, lift physical hold safely
                boolean staleFreeze = !isFreshFrame && (now - lastFreshFrameSec) >= 0.085;
                if (staleFreeze) {
                    if (isHoldingNow) {
                        touch.setDesiredHold(false, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                        isHoldingNow = false;
                    }
                    tracker.resetControlMotion();
                }

                if (usableNow && !timedOut) {
                    targetLostStartSec = 0.0;
                    barGoneStartSec = 0.0;
                    barGoneFrames = 0;

                    if (isFreshFrame) {
                        if (touch.isInCancelCooldown()) {
                            tracker.resetControlMotion();
                        } else {
                            TrackingModels.PdControlOutput pd = tracker.computePdControl(
                                    frame, rod, cfg, dt, isHoldingNow, now);
                            lastPdIntendedHold = pd.shouldHold;
                            if (pd.shouldHold != isHoldingNow) {
                                isHoldingNow = pd.shouldHold;
                                touch.setDesiredHold(isHoldingNow, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                            }
                        }
                    }

                    // Pass PD-intended hold during staleFreeze so a static false lock at left edge still trips in 2.8s!
                    boolean livenessHold = staleFreeze ? lastPdIntendedHold : isHoldingNow;
                    if (livenessGuard.update(frame, livenessHold, now, 2.8)) {
                        if (isHoldingNow) {
                            touch.forceRelease();
                            isHoldingNow = false;
                        }
                        state = EngineState.IDLE;
                        tracker.resetCatchState();
                        livenessGuard.reset();
                        screenDimmedDetected = false;
                        consecutiveDimSamples = 0;
                        dimBoostExtraUntilSec = 0.0;
                        consecutiveDetectFrames = 0;
                        consecutiveFailedCasts++;
                        suppressedStaticBoxX = frame.boxCenterX;
                        suppressedStaticTargetX = frame.targetLineX;
                        suppressStaticUntilSec = now + 4.5;
                        suppressedClearFrames = 0;
                        nextCastActionSec = now + 0.35;
                        lastPillUpdateSec = now;
                        updatePillStatus(true, "Recasting", Color.parseColor("#F59E0B"));
                    } else if (now - lastPillUpdateSec >= 0.25) {
                        lastPillUpdateSec = now;
                        updatePillStatus(true, isHoldingNow ? "Reel HOLD" : "Reel REL",
                                Color.parseColor("#22C55E"));
                    }
                } else {
                    if (targetLostStartSec <= 0.0) targetLostStartSec = now;
                    double missingFor = now - targetLostStartSec;
                    boolean barStillOnScreen = !timedOut && barPresentNow;
                    if (barStillOnScreen) {
                        barGoneStartSec = 0.0;
                        barGoneFrames = 0;
                    } else {
                        if (barGoneStartSec <= 0.0) barGoneStartSec = now;
                        if (isFreshFrame) barGoneFrames++;
                    }

                    if (!barStillOnScreen || missingFor >= 0.036) {
                        if (isHoldingNow) {
                            touch.setDesiredHold(false, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                            isHoldingNow = false;
                        }
                    }
                    if (!barStillOnScreen || missingFor >= 0.085) {
                        tracker.resetControlMotion();
                    }

                    double barGoneFor = barGoneStartSec > 0.0 ? (now - barGoneStartSec) : 0.0;
                    boolean barCleared = !barStillOnScreen && barGoneFrames >= 4 && barGoneFor >= 0.22;
                    boolean clearAfterProgress = progressWasFull && !barStillOnScreen && barGoneFrames >= 3 && barGoneFor >= 0.14;

                    if (timedOut || clearAfterProgress || barCleared || missingFor >= cfg.targetLostCooldownSeconds) {
                        if (isHoldingNow) {
                            touch.forceRelease();
                            isHoldingNow = false;
                        }
                        state = EngineState.IDLE;
                        tracker.resetCatchState();
                        livenessGuard.reset();
                        screenDimmedDetected = false;
                        consecutiveDimSamples = 0;
                        dimBoostExtraUntilSec = 0.0;
                        consecutiveDetectFrames = 0;
                        if (timedOut) {
                            waitForClearBar = true;
                            clearBarFrames = 0;
                            nextCastActionSec = now + cfg.postCatchDelaySeconds;
                        } else {
                            if (sampledProgress || (targetLostStartSec - fishingStartSec) >= 1.5) {
                                consecutiveFailedCasts = 0;
                                lastSafeguardRecoveredAtFailCount = 0;
                            }
                            nextCastActionSec = Math.max(now, targetLostStartSec + cfg.postCatchDelaySeconds);
                        }
                        targetLostStartSec = 0.0;
                        barGoneStartSec = 0.0;
                        barGoneFrames = 0;
                        lastPillUpdateSec = now;
                        updatePillStatus(true, "Next Cast", Color.parseColor("#38BDF8"));
                    }
                }
            } else if (state == EngineState.IDLE) {
                if (cfg.autoCast && !waitForClearBar && !usableNow
                        && now >= nextCastActionSec && now >= modalCooldownUntilSec
                        && !touch.isInCancelCooldown()) {
                    if (cfg.rodSafeguard == MacroConfig.RodSafeguardMode.BEFORE_EVERY_CAST) {
                        performRodSafeguardTaps(touch, cfg, true, myGen);
                        if (!canContinueAfterPause(myGen)) continue;
                    } else if (cfg.rodSafeguard == MacroConfig.RodSafeguardMode.ON_STUCK_OR_NUKE
                            && RodSafeguardCadence.shouldTrigger(consecutiveFailedCasts,
                            cfg.rodSafeguardFailedCasts, lastSafeguardRecoveredAtFailCount)) {
                        waitCancelCooldown(touch, myGen);
                        if (!canContinueAfterPause(myGen)) continue;
                        lastSafeguardRecoveredAtFailCount = consecutiveFailedCasts;
                        updatePillStatus(true, "Equip Rod", Color.parseColor("#F59E0B"));
                        performRodSafeguardTaps(touch, cfg, false, myGen);
                        if (!canContinueAfterPause(myGen)) continue;
                    }

                    castBaselineLuma = -1.0;
                    cachedLumaW = 0;
                    cachedLumaH = 0;
                    screenDimmedDetected = false;
                    consecutiveDimSamples = 0;
                    dimBoostExtraUntilSec = 0.0;
                    castMeter.reset();

                    double holdSec = consecutiveFailedCasts >= 1
                            ? Math.min(1.45, cfg.castHoldSeconds + 0.15)
                            : cfg.castHoldSeconds;
                    if (!touch.isInCancelCooldown()) {
                        touch.setDesiredHold(true, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                        isHoldingNow = true;
                        castStartSec = nowSec();
                        castReleaseAtSec = castStartSec + holdSec;
                        state = EngineState.CASTING;
                        lastPillUpdateSec = castStartSec;
                        updatePillStatus(true, "Casting", Color.parseColor("#F59E0B"));
                    }
                } else if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, cfg.autoCast ? "Waiting" : "Watch Bar", Color.parseColor("#38BDF8"));
                }
            } else if (state == EngineState.CASTING) {
                boolean meterReady = isFreshFrame && wantCastMeter && castW >= 24 && castH >= 24
                        && castMeter.isReady(castMeterBuf, castW * 4, 4, true, castW, castH, cachedImgH);
                if (meterReady || now >= castReleaseAtSec) {
                    touch.setDesiredHold(false, cfg.holdPin.x, cfg.holdPin.y, cfg.holdSliceMs);
                    isHoldingNow = false;
                    state = EngineState.WATCHING;
                    watchStartSec = now;
                    lastLumaSampleSec = now;
                    suppressStaticUntilSec = 0.0;
                    suppressedClearFrames = 0;
                    if (cachedLumaW >= 40 && cachedLumaH >= 30 && lumaBuf != null) {
                        castBaselineLuma = CatchProgressReader.sampleMeanLuma(
                                lumaBuf, cachedLumaW, cachedLumaH, cachedLumaW * 4, 4, true);
                    }
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Watching", Color.parseColor("#38BDF8"));
                }
            } else if (state == EngineState.WATCHING) {
                if (cfg.enableScreenDimWatchdog && cachedLumaW >= 40 && cachedLumaH >= 30 && lumaBuf != null) {
                    if (castBaselineLuma <= 14.0 && isFreshFrame) {
                        castBaselineLuma = CatchProgressReader.sampleMeanLuma(
                                lumaBuf, cachedLumaW, cachedLumaH, cachedLumaW * 4, 4, true);
                        lastLumaSampleSec = now;
                    } else if (castBaselineLuma > 14.0 && (now - lastLumaSampleSec) >= 0.22) {
                        lastLumaSampleSec = now;
                        double curLuma = CatchProgressReader.sampleMeanLuma(
                                lumaBuf, cachedLumaW, cachedLumaH, cachedLumaW * 4, 4, true);
                        if (curLuma >= 0.0) {
                            double dropRatio = (castBaselineLuma - curLuma) / castBaselineLuma;
                            if (dropRatio >= 0.12) {
                                consecutiveDimSamples++;
                                if (!screenDimmedDetected && consecutiveDimSamples >= 2) {
                                    screenDimmedDetected = true;
                                    dimBoostExtraUntilSec = Math.max(
                                            watchStartSec + cfg.noBiteRecastTimeoutSeconds, now + 2.5);
                                }
                            } else if (dropRatio < 0.06) {
                                consecutiveDimSamples = 0;
                                screenDimmedDetected = false;
                                dimBoostExtraUntilSec = 0.0;
                            }
                        }
                    }
                }

                double deadline = (screenDimmedDetected && dimBoostExtraUntilSec > 0.0)
                        ? Math.max(watchStartSec + cfg.noBiteRecastTimeoutSeconds, dimBoostExtraUntilSec)
                        : (watchStartSec + cfg.noBiteRecastTimeoutSeconds);
                if (cfg.autoCast && now >= deadline) {
                    consecutiveFailedCasts++;
                    state = EngineState.IDLE;
                    nextCastActionSec = now + 0.25;
                    lastPillUpdateSec = now;
                    updatePillStatus(true, "Recast #" + consecutiveFailedCasts, Color.parseColor("#F59E0B"));
                } else if (now - lastPillUpdateSec >= 0.4) {
                    lastPillUpdateSec = now;
                    updatePillStatus(true, screenDimmedDetected ? "Bite Dim" : "Watching", Color.parseColor("#38BDF8"));
                }
            }

            sleepFrameBudget(loopStartMs, cfg.targetFps);
        }
    }

    private boolean canContinueAfterPause(long myGen) {
        boolean pendingResize;
        synchronized (captureLock) {
            pendingResize = surfaceResizePending;
        }
        return isLoopCurrent(myGen)
                && !screenOff
                && !calibrationOpen
                && !pendingResize
                && FischTouchService.isRobloxInForeground();
    }

    private void waitCancelCooldown(FischTouchService touch, long myGen) {
        long deadline = SystemClock.uptimeMillis() + 500L;
        while (isLoopCurrent(myGen) && touch.isInCancelCooldown() && SystemClock.uptimeMillis() < deadline) {
            sleepQuiet(25L);
        }
    }

    private void performRodSafeguardTaps(FischTouchService touch, MacroConfig cfg, boolean doubleTap, long myGen) {
        long settleMs = Math.max(150L, Math.min(3000L, Math.round(cfg.rodSafeguardSettleSeconds * 1000.0)));
        touch.forceRelease();
        sleepInterruptible(70L, myGen);
        waitCancelCooldown(touch, myGen);
        if (!canContinueAfterPause(myGen)) return;
        touch.requestTap(cfg.rodPin.x, cfg.rodPin.y, 60L);
        sleepInterruptible(settleMs, myGen);
        if (doubleTap && canContinueAfterPause(myGen)) {
            waitCancelCooldown(touch, myGen);
            if (!canContinueAfterPause(myGen)) return;
            touch.requestTap(cfg.rodPin.x, cfg.rodPin.y, 60L);
            sleepInterruptible(settleMs, myGen);
        }
    }

    private void sleepInterruptible(long totalMs, long myGen) {
        long deadline = SystemClock.uptimeMillis() + totalMs;
        while (isLoopCurrent(myGen) && !screenOff && !calibrationOpen && SystemClock.uptimeMillis() < deadline) {
            long rem = deadline - SystemClock.uptimeMillis();
            sleepQuiet(Math.min(50L, Math.max(1L, rem)));
        }
    }

    private void sleepFrameBudget(long loopStartMs, int targetFps) {
        int fps = Math.max(20, Math.min(60, targetFps));
        long budgetMs = Math.max(8L, 1000L / fps);
        long elapsed = SystemClock.uptimeMillis() - loopStartMs;
        long remain = budgetMs - elapsed;
        if (remain > 0L) {
            sleepQuiet(remain);
        }
    }

    private static void sleepQuiet(long ms) {
        try {
            Thread.sleep(ms);
        } catch (InterruptedException ignored) {
            Thread.currentThread().interrupt();
        }
    }

    private static double nowSec() {
        return SystemClock.elapsedRealtimeNanos() * 1e-9;
    }

    private static int clampPx(int v, int min, int max) {
        if (max < min) return min;
        return Math.max(min, Math.min(max, v));
    }

    private static byte[] ensureBuf(byte[] cur, int needed) {
        if (cur != null && cur.length >= needed) return cur;
        return new byte[needed];
    }

    private static boolean copyCropRgba(ByteBuffer src, int rowStride, int pixelStride,
            int cropX, int cropY, int cropW, int cropH, byte[] dst) {
        if (src == null || dst == null || cropW <= 0 || cropH <= 0 || pixelStride < 3 || rowStride <= 0) {
            return false;
        }
        int dstRowStride = cropW * 4;
        if (dst.length < cropH * dstRowStride) return false;
        long lastNeeded = (long) (cropY + cropH - 1) * rowStride + (long) (cropX + cropW) * pixelStride;
        if (cropX < 0 || cropY < 0 || lastNeeded > src.limit()) return false;

        if (pixelStride == 4) {
            for (int y = 0; y < cropH; y++) {
                src.position((cropY + y) * rowStride + cropX * 4);
                src.get(dst, y * dstRowStride, dstRowStride);
            }
        } else {
            int out = 0;
            for (int y = 0; y < cropH; y++) {
                int rowBase = (cropY + y) * rowStride;
                for (int x = 0; x < cropW; x++) {
                    int pos = rowBase + (cropX + x) * pixelStride;
                    dst[out++] = src.get(pos);
                    dst[out++] = src.get(pos + 1);
                    dst[out++] = src.get(pos + 2);
                    dst[out++] = (byte) 255;
                }
            }
        }
        return true;
    }

    /**
     * Bulk row-copies ONLY the vertical modal band (y: 0.28..0.76) via a heap row scratch buffer,
     * eliminating ~2-3M per-pixel DirectByteBuffer JNI calls per second!
     */
    private static boolean copyModalBandDownsampledRgba(ByteBuffer src, int rowStride, int pixelStride,
            int srcW, int srcH, int step, byte[] rowScratch, byte[] dst) {
        if (src == null || dst == null || rowScratch == null || step < 1 || pixelStride < 3 || rowStride <= 0) {
            return false;
        }
        int dstW = srcW / step;
        int dstH = srcH / step;
        if (dstW <= 0 || dstH <= 0 || dst.length < dstW * dstH * 4) return false;
        int copyRowBytes = Math.min(rowStride, srcW * pixelStride);
        if (rowScratch.length < copyRowBytes) return false;

        int dyStart = Math.max(0, (dstH * 28) / 100);
        int dyEnd = Math.min(dstH, (dstH * 77) / 100);
        if (dyEnd <= dyStart) return false;

        long lastNeeded = (long) ((dyEnd - 1) * step) * rowStride + copyRowBytes;
        if (lastNeeded > src.limit()) return false;

        int dstRowStride = dstW * 4;
        if (step == 1 && pixelStride == 4) {
            for (int dy = dyStart; dy < dyEnd; dy++) {
                src.position(dy * rowStride);
                src.get(dst, dy * dstRowStride, dstRowStride);
            }
            return true;
        }

        int srcStepBytes = step * pixelStride;
        for (int dy = dyStart; dy < dyEnd; dy++) {
            src.position((dy * step) * rowStride);
            src.get(rowScratch, 0, copyRowBytes);
            int out = dy * dstRowStride;
            int inPos = 0;
            for (int dx = 0; dx < dstW; dx++) {
                dst[out++] = rowScratch[inPos];
                dst[out++] = rowScratch[inPos + 1];
                dst[out++] = rowScratch[inPos + 2];
                dst[out++] = (byte) 255;
                inPos += srcStepBytes;
            }
        }
        return true;
    }

    private void forceTouchRelease() {
        FischTouchService touch = FischTouchService.getInstance();
        if (touch != null) {
            touch.forceRelease();
        }
    }

    private void updatePillStatus(boolean active, String text, int dotColor) {
        if (overlayController != null) {
            overlayController.updateStatus(active, text, dotColor);
        }
    }

    private void teardownAndStopSelf() {
        enterStandby();
        serviceRunning = false;
        macroActive = false;

        if (calibrationOverlay != null) calibrationOverlay.dismiss(false);
        if (overlayController != null) overlayController.dismiss();

        releaseProjectionResources();
        stopForeground(STOP_FOREGROUND_REMOVE);
        notifyStateChanged();
        stopSelf();
    }

    private void releaseProjectionResources() {
        synchronized (captureLock) {
            if (virtualDisplay != null) {
                try {
                    virtualDisplay.setSurface(null);
                } catch (Throwable ignored) {}
            }
            closeImageReaderLocked();
            if (virtualDisplay != null) {
                try {
                    virtualDisplay.release();
                } catch (Throwable ignored) {}
                virtualDisplay = null;
            }
            if (mediaProjection != null) {
                try {
                    mediaProjection.unregisterCallback(projectionCallback);
                } catch (Throwable ignored) {}
                try {
                    mediaProjection.stop();
                } catch (Throwable ignored) {}
                mediaProjection = null;
            }
        }
    }

    @Override
    public void onDestroy() {
        loopGeneration++;
        activeLoopRunning = false;
        serviceRunning = false;
        macroActive = false;
        stopWorkerThread();
        forceTouchRelease();
        mainHandler.removeCallbacksAndMessages(null);
        FischTouchService.setCancelListener(null);
        FischPrefs.unregisterListener(this, prefsListener);
        try {
            unregisterReceiver(screenReceiver);
        } catch (Throwable ignored) {}
        DisplayManager dm = (DisplayManager) getSystemService(Context.DISPLAY_SERVICE);
        if (dm != null) {
            try {
                dm.unregisterDisplayListener(displayListener);
            } catch (Throwable ignored) {}
        }
        if (calibrationOverlay != null) calibrationOverlay.dismiss(false);
        if (overlayController != null) overlayController.dismiss();
        releaseProjectionResources();
        notifyStateChanged();
        super.onDestroy();
    }

    private void createNotificationChannel() {
        NotificationManager nm = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return;
        NotificationChannel ch = new NotificationChannel(
                CHANNEL_ID,
                getString(R.string.notif_channel_name),
                NotificationManager.IMPORTANCE_LOW
        );
        ch.setDescription(getString(R.string.notif_channel_desc));
        nm.createNotificationChannel(ch);
    }

    private Notification buildNotification(String text) {
        Intent openIntent = new Intent(this, MainActivity.class);
        openIntent.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent openPi = PendingIntent.getActivity(
                this, 0, openIntent, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        Intent stopIntent = new Intent(this, FischCaptureService.class);
        stopIntent.setAction(ACTION_STOP_SERVICE);
        PendingIntent stopPi = PendingIntent.getService(
                this, 1, stopIntent, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        return new Notification.Builder(this, CHANNEL_ID)
                .setSmallIcon(R.drawable.ic_fisch_notif)
                .setContentTitle("FischMacro Mobile")
                .setContentText(text)
                .setOngoing(true)
                .setContentIntent(openPi)
                .addAction(new Notification.Action.Builder(null, "Stop", stopPi).build())
                .build();
    }

    private void updateNotification(String text) {
        NotificationManager nm = (NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm != null && serviceRunning) {
            try {
                nm.notify(NOTIF_ID, buildNotification(text));
            } catch (Throwable ignored) {}
        }
    }
}
