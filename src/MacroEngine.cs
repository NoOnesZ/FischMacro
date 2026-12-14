using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FischMacro
{
    public enum MacroState
    {
        Stopped,
        Idle,
        Casting,
        Shaking,
        Fishing
    }

    public sealed class FishingStats
    {
        public int Caught { get; private set; }
        public int Failed { get; private set; }
        public int Unknown { get; private set; }
        public int TrackingLosses { get; internal set; }

        internal static bool IsFailure(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("fish got away", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("you lost the fish", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool IsCatch(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            return text.IndexOf("you just caught", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("just caught", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("you caught", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("perfect catch", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public void Finish(string banner)
        {
            if (banner == null) { Unknown++; return; }
            if (IsFailure(banner)) { Failed++; return; }
            if (!IsCatch(banner)) { Unknown++; return; }
            Caught++;
        }

        public bool ResolvePendingUnknown(string banner)
        {
            if (Unknown <= 0 || string.IsNullOrEmpty(banner)) return false;
            if (IsFailure(banner))
            {
                Unknown--;
                Failed++;
                return true;
            }
            if (!IsCatch(banner)) return false;
            Unknown--;
            Caught++;
            return true;
        }

        internal FishingStats Snapshot() { return (FishingStats)MemberwiseClone(); }
    }

    public sealed class MacroTelemetry
    {
        public MacroState State { get; set; }
        public string StatusDetail { get; set; }
        public bool IsHoldingMouse { get; set; }
        public double ActualFps { get; set; }
        public double CatchElapsedSec { get; set; }
        public int FishCaughtCount { get; set; }
        public FishingStats Stats { get; set; }
        public double ScanMs { get; set; }

        public TrackingFrameResult LastFrame { get; set; }
        public PdControlOutput LastControl { get; set; }
    }

    public sealed class MacroEngine : IDisposable
    {
        private readonly object _lock = new object();
        private MacroConfig _config;
        private List<RodProfile> _catalog;
        private RodProfile _activeRod;
        private readonly FishingTracker _tracker = new FishingTracker();
        private Func<IntPtr> _preferredRobloxHwnd;

        private Thread _workerThread;
        private volatile bool _running;
        private volatile bool _disposed;
        private volatile bool _isHoldingClick;
        private MacroState _state = MacroState.Stopped;
        private FishingStats _stats = new FishingStats();
        private double _scanMs;

        public event Action<MacroTelemetry> TelemetryUpdated;
        public event Action<string> LogMessage;
        public event Action<bool> RunningStateChanged;

        public bool IsRunning { get { return _running; } }
        public MacroState CurrentState { get { return _state; } }

        public MacroEngine(MacroConfig initialConfig, Func<IntPtr> preferredRobloxHwnd = null)
        {
            _preferredRobloxHwnd = preferredRobloxHwnd;
            _config = initialConfig != null ? initialConfig.Clone() : new MacroConfig();
            _catalog = RodCatalog.BuildMergedCatalog(_config.CustomRods);
            _activeRod = ResolveRod(_config.SelectedRodName);
        }

        public void SetRobloxWindowResolver(Func<IntPtr> resolver)
        {
            lock (_lock) _preferredRobloxHwnd = resolver;
        }

        public MacroConfig GetConfigSnapshot()
        {
            lock (_lock) return _config.Clone();
        }

        public IReadOnlyList<RodProfile> GetCatalog()
        {
            lock (_lock) return _catalog.Select(r => r.Clone()).ToList().AsReadOnly();
        }

        public RodProfile GetActiveRodSnapshot()
        {
            lock (_lock) return _activeRod != null ? _activeRod.Clone() : RodCatalogData.GetBuiltInProfiles()[0].Clone();
        }

        public void ApplyConfig(MacroConfig newConfig)
        {
            if (newConfig == null) return;
            lock (_lock)
            {
                _config = newConfig.Clone();
                _catalog = RodCatalog.BuildMergedCatalog(_config.CustomRods);
                _activeRod = ResolveRod(_config.SelectedRodName);
            }
        }

        private RodProfile ResolveRod(string rodName)
        {
            if (!string.IsNullOrWhiteSpace(rodName))
            {
                var found = _catalog.FirstOrDefault(r => string.Equals(r.Name, rodName, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            return _catalog.Count > 0 ? _catalog[0] : RodCatalog.CreateDefaultUiProfile();
        }

        public void Start()
        {
            lock (_lock)
            {
                if (_disposed || _running) return;
                _stats = new FishingStats();
                _scanMs = 0;
                _running = true;
                _state = MacroState.Idle;
                _tracker.ResetSession();
                _workerThread = new Thread(RunLoop)
                {
                    IsBackground = true,
                    Name = "FischMacroEngine",
                    Priority = ThreadPriority.AboveNormal
                };
                _workerThread.Start();
            }
            EmitLog("Macro started (" + GetActiveRodSnapshot().Name + ").");
            RaiseRunningChanged(true);
        }

        public void Stop()
        {
            Thread toJoin = null;
            bool wasRunning;
            lock (_lock)
            {
                wasRunning = _running;
                _running = false;
                toJoin = _workerThread;
                _workerThread = null;
            }
            if (toJoin != null && toJoin != Thread.CurrentThread)
            {
                try { toJoin.Join(1400); } catch { }
            }
            ReleaseMouseIfHeld();
            _state = MacroState.Stopped;
            if (wasRunning && !_disposed)
            {
                EmitLog("Macro stopped.");
                RaiseRunningChanged(false);
                PublishTelemetry("Stopped", null, null, 0);
            }
        }

        public void Dispose()
        {
            _disposed = true;
            Stop();
        }

        private void SetMouseHold(bool hold)
        {
            if (hold == _isHoldingClick) return;
            NativeMethods.SendLeftMouse(hold);
            _isHoldingClick = hold;
        }

        private void ReleaseMouseIfHeld()
        {
            if (_isHoldingClick)
            {
                NativeMethods.SendLeftMouse(false);
                _isHoldingClick = false;
            }
        }

        private void RunLoop()
        {
            var sw = Stopwatch.StartNew();
            double lastFrameSec = sw.Elapsed.TotalSeconds;
            double lastUiEmitSec = 0.0;
            double emaFps = 60.0;

            // Cast & Shake state timers (give 0.25s settle right after Start so clicking the UI button doesn't collide with Cast!)
            double nextCastActionSec = sw.Elapsed.TotalSeconds + 0.25;
            double castStartSec = 0.0;
            double castReleaseAtSec = 0.0;
            bool waitingForFocus = false;
            bool waitForClearBar = false;
            int clearBarFrames = 0;
            var castMeter = new CastMeter();
            double shakeStartSec = 0.0;
            double nextShakeActionSec = 0.0;
            bool navModeEntered = false;
            int lastShakeX = -1, lastShakeY = -1;
            double sameSpotStartSec = 0.0;
            double targetLostStartSec = 0.0;
            double barGoneStartSec = 0.0;
            int barGoneFrames = 0;
            double fishingStartSec = 0.0;
            double lastBannerScanSec = double.NegativeInfinity;
            double lastPostBannerScanSec = double.NegativeInfinity;
            Task<string> bannerScan = null;
            bool pendingFightUnknown = false;
            double pendingFightDeadlineSec = 0.0;
            bool lostThisGap = false;
            bool sampledProgress = false;
            bool progressWasFull = false;
            bool didStartupZoom = false;

            // Screen-Dimming & No-Bar Watchdog state
            double castBaselineLuma = -1.0;
            double lastLumaSampleSec = 0.0;
            double lastDimDropPct = 0.0;
            bool screenDimmedDetected = false;
            double dimBoostExtraUntilSec = 0.0;
            int consecutiveFailedCasts = 0;

            // Active Roblox HWND & Static-Scene Fishing Exit Watchdog
            IntPtr activeRobloxHwnd = IntPtr.Zero;
            string lastNavKey = "\\";
            var meterCapture = new NativeMethods.FastScreenCapture();
            int consecutiveDetectFrames = 0;
            bool unexpectedCrash = false;

            int screenW, screenH;
            NativeMethods.GetPrimaryScreenSize(out screenW, out screenH);
            bool timerBoosted = false;
            var fastFishCapture = new NativeMethods.FastScreenCapture();
            var fastLumaCapture = new NativeMethods.FastScreenCapture();
            try
            {
                if (NativeMethods.timeBeginPeriod(1) == 0) timerBoosted = true;
                while (_running && !_disposed)
                {
                    double nowSec = sw.Elapsed.TotalSeconds;
                    double dt = nowSec - lastFrameSec;
                    if (dt <= 0.0001) dt = 0.001;
                    lastFrameSec = nowSec;
                    emaFps = emaFps * 0.85 + (1.0 / dt) * 0.15;

                    MacroConfig cfg;
                    RodProfile rod;
                    lock (_lock)
                    {
                        cfg = _config;
                        rod = _activeRod;
                    }
                    lastNavKey = cfg.NavigationKey;

                    // Optional one-time Auto Zoom In on start (ONLY after verifying Roblox focus!)
                    if (cfg.AutoZoomIn && !didStartupZoom)
                    {
                        IntPtr zoomHwnd = EnsureRobloxFocusedForInput();
                        if (zoomHwnd != IntPtr.Zero)
                        {
                            activeRobloxHwnd = zoomHwnd;
                            didStartupZoom = true;
                            PerformAutoZoomIn();
                            nextCastActionSec = sw.Elapsed.TotalSeconds + 0.25;
                            continue;
                        }
                    }

                    if (activeRobloxHwnd != IntPtr.Zero && !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd))
                    {
                        ReleaseMouseIfHeld();
                        if (!waitingForFocus)
                        {
                            if (_state == MacroState.Fishing) _stats.Finish(null);
                            bannerScan = null;
                            pendingFightUnknown = false;
                            barGoneStartSec = 0.0;
                            barGoneFrames = 0;
                            _tracker.ResetSession();
                            navModeEntered = false;
                            consecutiveDetectFrames = 0;
                            _state = MacroState.Idle;
                            waitingForFocus = true;
                            EmitLog("Paused: Roblox lost focus. Return to the Roblox window to resume.");
                            PublishTelemetry("Paused — click Roblox window to resume", null, null, emaFps, 0);
                        }
                        Thread.Sleep(100);
                        continue;
                    }
                    if (waitingForFocus)
                    {
                        waitingForFocus = false;
                        nextCastActionSec = nowSec + 0.30;
                    }

                    // 1. Zero-allocation FastScreenCapture of Fish Area (~0.5-1.5ms vs ~12ms CopyFromScreen!)
                    bool allowFallback = (_state == MacroState.Fishing) || (_state == MacroState.Shaking && screenDimmedDetected);
                    TrackingFrameResult frame = null;
                    byte[] fishBuf;
                    int fishStride, fishBpp;
                    if (fastFishCapture.Capture(cfg.FishArea.X, cfg.FishArea.Y, cfg.FishArea.Width, cfg.FishArea.Height,
                        out fishBuf, out fishStride, out fishBpp))
                    {
                        frame = _tracker.AnalyzeFishBuffer(fishBuf, cfg.FishArea.Width, cfg.FishArea.Height,
                            fishStride, fishBpp, rod, _isHoldingClick, nowSec, allowFallback,
                            cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                    }

                    bool minigameDetected = FishingTracker.IsUsable(frame, cfg);
                    if (waitForClearBar)
                    {
                        clearBarFrames = minigameDetected ? 0 : clearBarFrames + 1;
                        if (clearBarFrames >= 3) waitForClearBar = false;
                    }

                    if (minigameDetected) consecutiveDetectFrames++;
                    else consecutiveDetectFrames = 0;

                    PdControlOutput pdOut = null;
                    string detail = "";

                    // 2. State Machine
                    // Require 2 consecutive frames (~22ms at 90 FPS) before entering FISHING so 1-frame popup flashes never false-trigger!
                    // Never interrupt an active Cast hold — let the rod cast finish releasing cleanly first!
                    if (!waitForClearBar && _state != MacroState.Fishing && _state != MacroState.Casting &&
                        consecutiveDetectFrames >= 2)
                    {
                        IntPtr fishHwnd = EnsureRobloxFocusedForInput();
                        if (fishHwnd != IntPtr.Zero)
                        {
                            activeRobloxHwnd = fishHwnd;
                            ReleaseMouseIfHeld();
                            if (navModeEntered)
                            {
                                // Close Roblox UI Navigation + 30ms settle so it cannot swallow mouse holds!
                                NativeMethods.TapKey(NativeMethods.CharToNavVk(cfg.NavigationKey), 15);
                                navModeEntered = false;
                                Thread.Sleep(30);
                            }
                            _state = MacroState.Fishing;
                            _tracker.ResetSession();
                            targetLostStartSec = 0.0;
                            barGoneStartSec = 0.0;
                            barGoneFrames = 0;
                            bannerScan = null;
                            pendingFightUnknown = false;
                            lostThisGap = false;
                            fishingStartSec = nowSec;
                            sampledProgress = false;
                            progressWasFull = false;
                            consecutiveFailedCasts = 0;
                            screenDimmedDetected = false;
                            EmitLog("Minigame detected -> starting Natural Center-Lock (" + frame.TrackingMode + ").");
                        }
                    }

                    if (_state == MacroState.Fishing)
                    {
                        double catchElapsedNow = nowSec - fishingStartSec;

                        bool timedOut = catchElapsedNow >= cfg.MaxCatchTimeoutSeconds;
                        if (minigameDetected && !timedOut)
                        {
                            targetLostStartSec = 0.0;
                            barGoneStartSec = 0.0;
                            barGoneFrames = 0;
                            lostThisGap = false;
                            bannerScan = null;
                            if (nowSec - lastBannerScanSec >= 0.20 && !progressWasFull)
                            {
                                lastBannerScanSec = nowSec;
                                double progress = ReadCatchProgress(meterCapture, cfg.FishArea, activeRobloxHwnd);
                                if (progress >= 0 && progress < 0.80) sampledProgress = true;
                                if (sampledProgress && progress >= 0.93) progressWasFull = true;
                            }
                            pdOut = _tracker.ComputePdControl(frame, rod, cfg, dt, _isHoldingClick, nowSec);
                            _scanMs = (sw.Elapsed.TotalSeconds - nowSec) * 1000;
                            if (NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd))
                                SetMouseHold(pdOut.ShouldHold);
                            else
                                ReleaseMouseIfHeld();
                            detail = string.Format("{0} | {1} ({2}ms) | Err={3:+0;-0}px | {4:0.0}s",
                                pdOut.ModeLabel, pdOut.ShouldHold ? "HOLD" : "REL",
                                pdOut.CurrentHoldDwellMs, pdOut.ErrorPx, catchElapsedNow);
                        }
                        else
                        {
                            if (targetLostStartSec <= 0.0) targetLostStartSec = nowSec;
                            double missingFor = nowSec - targetLostStartSec;
                            bool barStillOnScreen = !timedOut && FishingTracker.IsBarPresent(frame);
                            if (barStillOnScreen)
                            {
                                barGoneStartSec = 0.0;
                                barGoneFrames = 0;
                                if (!lostThisGap && missingFor >= 0.085)
                                {
                                    _stats.TrackingLosses++;
                                    lostThisGap = true;
                                }
                            }
                            else
                            {
                                if (barGoneStartSec <= 0.0) barGoneStartSec = nowSec;
                                barGoneFrames++;
                            }
                            // On a brief 1-3 frame slash/flash occlusion (<36ms) while the fishing bar is STILL visible,
                            // hold current LMB state steady instead of dropping the bar left and losing Perfect Catch!
                            // If the bar disappeared (catch finished) or timeout/occlusion >= 36ms, release immediately.
                            if (!barStillOnScreen || missingFor >= 0.036 || !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd))
                                ReleaseMouseIfHeld();
                            if (!barStillOnScreen || missingFor >= 0.085)
                                _tracker.ResetControlMotion();
                            string detectedBanner = null;
                            if (missingFor >= 0.16 && bannerScan != null && bannerScan.IsCompleted)
                            {
                                if (bannerScan.Status == TaskStatus.RanToCompletion)
                                    detectedBanner = bannerScan.Result;
                                bannerScan = null;
                            }
                            if (!timedOut && detectedBanner == null && bannerScan == null && missingFor >= 0.14 &&
                                nowSec - lastBannerScanSec >= 0.22)
                            {
                                lastBannerScanSec = nowSec;
                                Bitmap banner = CaptureCatchBanner(cfg.FishArea, activeRobloxHwnd);
                                if (banner != null)
                                    bannerScan = Task.Run(() => RodOcrDetector.ReadCatchBannerAsync(banner));
                            }
                            // Bar-disappearance drives fast recast: when live bar geometry is completely gone
                            // for >= 0.22s (>= 5 consecutive frames), leave Fishing immediately while keeping
                            // banner OCR running in Idle until the outcome is known.
                            double barGoneFor = barGoneStartSec > 0.0 ? (nowSec - barGoneStartSec) : 0.0;
                            bool barCleared = !barStillOnScreen && barGoneFrames >= 5 && barGoneFor >= 0.22;
                            bool bannerReady = detectedBanner != null;
                            bool clearAfterProgress = progressWasFull && !barStillOnScreen && barGoneFrames >= 3 && barGoneFor >= 0.14;
                            if (timedOut || bannerReady || clearAfterProgress || barCleared || missingFor >= cfg.TargetLostCooldownSeconds)
                            {
                                if (timedOut)
                                {
                                    _stats.Finish(null);
                                    pendingFightUnknown = false;
                                    bannerScan = null;
                                }
                                else if (detectedBanner != null)
                                {
                                    _stats.Finish(detectedBanner);
                                    pendingFightUnknown = false;
                                    bannerScan = null;
                                }
                                else
                                {
                                    // Fight exited cleanly on bar-clear before the toast finished fading in:
                                    // start in Unknown honestly and keep banner OCR alive into Idle/pre-cast!
                                    _stats.Finish(null);
                                    pendingFightUnknown = true;
                                    pendingFightDeadlineSec = targetLostStartSec + 2.2;
                                    lastPostBannerScanSec = lastBannerScanSec;
                                }
                                _state = MacroState.Idle;
                                _tracker.ResetSession();
                                consecutiveDetectFrames = 0;
                                if (timedOut)
                                {
                                    waitForClearBar = true;
                                    clearBarFrames = 0;
                                    nextCastActionSec = nowSec + cfg.PostCatchDelaySeconds;
                                    EmitLog("Max catch timeout. Waiting for the current minigame to close.");
                                }
                                else
                                {
                                    // Overlap post-catch recovery delay from the exact moment the bar vanished (~1s after catch on smooth ping).
                                    nextCastActionSec = Math.Max(nowSec, targetLostStartSec + cfg.PostCatchDelaySeconds);
                                    string finishReason = detectedBanner != null
                                        ? (FishingStats.IsFailure(detectedBanner) ? "Fish lost" : "Catch confirmed")
                                        : (barCleared || clearAfterProgress ? "Bar cleared" : "Unconfirmed result");
                                    EmitLog(string.Format("{0} after {1:0.0}s.", finishReason, targetLostStartSec - fishingStartSec));
                                }
                                targetLostStartSec = 0;
                                barGoneStartSec = 0;
                                barGoneFrames = 0;
                                detail = timedOut ? "Waiting for fishing UI to close" : "Bar cleared — preparing next cast";
                                lastUiEmitSec = nowSec;
                                PublishTelemetry(detail, frame, pdOut, emaFps, 0);
                            }
                            else
                            {
                                detail = barStillOnScreen
                                    ? string.Format("Tracking lost ({0:0.0}s / {1:0.0}s)...", missingFor, cfg.TargetLostCooldownSeconds)
                                    : string.Format("Bar clearing ({0:0.00}s)...", barGoneFor);
                            }
                        }
                    }
                    else if (_state == MacroState.Idle)
                    {
                        if (cfg.AutoCast && !waitForClearBar && !minigameDetected)
                        {
                            if (nowSec >= nextCastActionSec)
                            {
                                // Ensure Roblox is focused AND cursor is on an unobstructed Roblox viewport spot!
                                IntPtr robloxHwnd = EnsureRobloxFocusedForInput();
                                if (robloxHwnd == IntPtr.Zero)
                                {
                                    detail = "Focus Roblox & keep center clear of overlay windows to auto-cast.";
                                    nextCastActionSec = sw.Elapsed.TotalSeconds + 0.8;
                                }
                                else
                                {
                                    activeRobloxHwnd = robloxHwnd;


                                    // Self-healing: if RefreshRod is enabled OR 2+ consecutive casts failed without dimming/bite,
                                    // refresh rod in slot 1 (Key 2 -> Key 1, same as IRUS) so an unequipped/glitched rod recovers!
                                    if (cfg.RefreshRod || consecutiveFailedCasts >= 2)
                                    {
                                        PerformRodRefresh(cfg.RefreshRod ? cfg.RefreshRodDelaySeconds : 0.30);
                                        if (!_running || !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd)) continue;
                                    }

                                    // ONLY send LEFTUP beforehand if LMB is actually down (never send a bogus LEFTUP that can glitch Roblox!)
                                    if (_isHoldingClick || NativeMethods.IsLeftMouseDown())
                                    {
                                        NativeMethods.SendLeftMouse(false);
                                        _isHoldingClick = false;
                                        SleepInterruptible(60);
                                        if (!_running || !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd)) continue;
                                    }

                                    // Brief settle after focusing/moving cursor to GUI-free open-water viewport
                                    SleepInterruptible(45);
                                    if (!_running || !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd)) continue;

                                    castBaselineLuma = -1.0;
                                    screenDimmedDetected = false;
                                    lastDimDropPct = 0.0;
                                    dimBoostExtraUntilSec = 0.0;

                                    // Slightly boost cast hold (+0.15s) on retry so cast reliably charges the Fisch meter
                                    double holdSec = consecutiveFailedCasts >= 1
                                        ? Math.Min(1.45, cfg.CastHoldSeconds + 0.15)
                                        : cfg.CastHoldSeconds;

                                    castMeter.Reset();
                                    // Begin continuous cast hold (exact Win32 mouse_event LEFTDOWN path proven in IRUS!)
                                    NativeMethods.SendLeftMouse(true);
                                    _isHoldingClick = true;
                                    castStartSec = sw.Elapsed.TotalSeconds;
                                    castReleaseAtSec = castStartSec + holdSec;
                                    _state = MacroState.Casting;
                                    EmitLog(string.Format("Auto-Cast: HOLDING LMB for {0:0.00}s...", holdSec));
                                    detail = string.Format("Casting rod — HOLDING LMB (0.00s / {0:0.00}s)...", holdSec);
                                }
                            }
                            else
                            {
                                detail = string.Format("Waiting to cast ({0:0.0}s)...", Math.Max(0, nextCastActionSec - nowSec));
                            }
                        }
                        else
                        {
                            detail = cfg.AutoCast ? "Waiting for the current fishing UI to close" : "Auto-Cast disabled — waiting for fishing bar...";
                        }
                    }
                    else if (_state == MacroState.Casting)
                    {
                        bool meterReady = cfg.CastHoldSeconds >= 0.85 && nowSec - castStartSec >= 0.25 &&
                            nowSec < castReleaseAtSec && ReadCastMeter(meterCapture, castMeter, activeRobloxHwnd);
                        if (meterReady || nowSec >= castReleaseAtSec)
                        {
                            // Clean cast release!
                            NativeMethods.SendLeftMouse(false);
                            _isHoldingClick = false;
                            _state = MacroState.Shaking;
                            shakeStartSec = nowSec;
                            lastLumaSampleSec = nowSec;
                            // Sample baseline brightness RIGHT after cast release (catch banner is already gone!)
                            castBaselineLuma = SampleWatchdogLuma(fastLumaCapture, cfg.ShakeArea);

                            // Real Fisch bobber flight takes ~1.0-1.3s: wait before sending UI Navigation keys so we never hit HUD!
                            double bobberWait = Math.Max(1.05, Math.Min(1.6, cfg.CastWaitSeconds * 0.55));
                            nextShakeActionSec = nowSec + bobberWait;
                            nextCastActionSec = nowSec + cfg.CastWaitSeconds;
                            navModeEntered = false;
                            lastShakeX = -1;
                            lastShakeY = -1;
                            sameSpotStartSec = 0.0;
                            bool skipShakeNow = !cfg.AutoShake || cfg.ShakeMode == ShakeMode.NoShake || (rod != null && rod.SkipShake);
                            EmitLog(string.Format("Auto-Cast released after {0:0.00}s ({1}).",
                                nowSec - castStartSec, meterReady ? "charge meter" : "hold timer"));
                            detail = skipShakeNow ? "Rod cast -> watching for dim & fish bar..." : "Rod cast -> waiting for bobber to land...";
                        }
                        else
                        {
                            // Keep LMB continuously held for the full holdSec!
                            detail = string.Format("Casting rod — HOLDING LMB ({0:0.00}s / {1:0.00}s)...",
                                Math.Max(0.0, nowSec - castStartSec), Math.Max(0.1, castReleaseAtSec - castStartSec));
                        }
                    }
                    else if (_state == MacroState.Shaking)
                    {
                        double waitElapsed = nowSec - shakeStartSec;

                        // Screen-Dimming Watchdog: sample viewport brightness every ~0.22s (works even in dim night scenes >= 14 luma!)
                        if (cfg.EnableScreenDimWatchdog && castBaselineLuma > 14.0 && (nowSec - lastLumaSampleSec) >= 0.22)
                        {
                            lastLumaSampleSec = nowSec;
                            double curLuma = SampleWatchdogLuma(fastLumaCapture, cfg.ShakeArea);
                            if (curLuma >= 0.0)
                            {
                                double dropRatio = (castBaselineLuma - curLuma) / castBaselineLuma;
                                lastDimDropPct = dropRatio * 100.0;
                                if (!screenDimmedDetected && dropRatio >= 0.10)
                                {
                                    screenDimmedDetected = true;
                                    // Grant one brief 2.5s grace window so the dimmed bar finishes fading in & locks!
                                    dimBoostExtraUntilSec = Math.Max(shakeStartSec + cfg.NoBiteRecastTimeoutSeconds, nowSec + 2.5);
                                    EmitLog(string.Format("Screen dimmed (-{0:0}%) -> boosting fish bar detection!", lastDimDropPct));
                                }
                            }
                        }

                        // Effective watchdog deadline (default 7.5s; +2.5s brief grace once if screen just dimmed)
                        double watchdogLimit = cfg.NoBiteRecastTimeoutSeconds;
                        if (screenDimmedDetected && dimBoostExtraUntilSec > 0.0)
                            watchdogLimit = Math.Max(watchdogLimit, dimBoostExtraUntilSec - shakeStartSec);

                        bool skipShakeNow = !cfg.AutoShake || cfg.ShakeMode == ShakeMode.NoShake || (rod != null && rod.SkipShake);
                        if (skipShakeNow)
                        {
                            if (waitElapsed >= watchdogLimit)
                            {
                                consecutiveFailedCasts++;
                                EmitLog(string.Format("Watchdog ({0:0.0}s): {1} & no fish bar -> recasting (#{2}).",
                                    waitElapsed,
                                    screenDimmedDetected ? "screen dimmed" : "screen not dimmed",
                                    consecutiveFailedCasts));
                                _state = MacroState.Idle;
                                nextCastActionSec = nowSec + 0.30;
                            }
                            else
                            {
                                detail = string.Format("Auto-Reel watch ({0:0.0}s / {1:0.0}s) | {2}",
                                    waitElapsed,
                                    watchdogLimit,
                                    screenDimmedDetected
                                        ? string.Format("Dimmed -{0:0}% (boosted scan)", Math.Max(0, lastDimDropPct))
                                        : "waiting for dim / fish bar...");
                            }
                        }
                        else if (cfg.ShakeMode == ShakeMode.Navigation)
                        {
                            double navLimit = Math.Max(cfg.NavigationRecastTimeoutSeconds, watchdogLimit);
                            if (nowSec >= nextShakeActionSec)
                            {
                                if (!navModeEntered)
                                {
                                    ushort navVk = NativeMethods.CharToNavVk(cfg.NavigationKey);
                                    NativeMethods.TapKey(navVk, 25);
                                    SleepInterruptible(60);
                                    if (!_running || !NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd)) continue;
                                    NativeMethods.TapKey(0x28, 20); // Down arrow to focus Shake button
                                    navModeEntered = true;
                                    nextShakeActionSec = sw.Elapsed.TotalSeconds + cfg.EnterSpamDelaySeconds;
                                    detail = "Navigation Shake active (" + cfg.NavigationKey + " + Enter)...";
                                }
                                else
                                {
                                    NativeMethods.TapKey(0x0D, 20); // Enter
                                    nextShakeActionSec = sw.Elapsed.TotalSeconds + cfg.EnterSpamDelaySeconds;
                                    detail = string.Format("Navigation Shake ({0:0.0}s / {1:0.0}s)...", waitElapsed, navLimit);
                                }
                            }
                            else if (!navModeEntered)
                            {
                                detail = string.Format("Waiting for bobber ({0:0.0}s)...", waitElapsed);
                            }

                            if (waitElapsed >= navLimit)
                            {
                                if (navModeEntered)
                                {
                                    NativeMethods.TapKey(NativeMethods.CharToNavVk(cfg.NavigationKey), 25);
                                    navModeEntered = false;
                                }
                                consecutiveFailedCasts++;
                                EmitLog(string.Format("Watchdog / Shake timeout ({0:0.0}s) -> recasting (#{1}).", waitElapsed, consecutiveFailedCasts));
                                _state = MacroState.Idle;
                                nextCastActionSec = nowSec + 0.35;
                            }
                        }
                        else
                        {
                            // Click Mode: auto-scaled circle or white cluster detection (with WindowFromPoint safety guard!)
                            if (nowSec >= nextShakeActionSec)
                            {
                                using (var shakeBmp = NativeMethods.CaptureScreenRegion(cfg.ShakeArea.X, cfg.ShakeArea.Y, cfg.ShakeArea.Width, cfg.ShakeArea.Height))
                                {
                                    var target = FishingTracker.DetectShakeButton(shakeBmp, cfg.ShakeClickType, screenH);
                                    if (target.Found)
                                    {
                                        int sx = cfg.ShakeArea.X + target.LocalX;
                                        int sy = cfg.ShakeArea.Y + target.LocalY;

                                        bool sameSpot = lastShakeX >= 0 && Math.Abs(sx - lastShakeX) <= 14 && Math.Abs(sy - lastShakeY) <= 14;
                                        bool allowClick = true;
                                        if (sameSpot)
                                        {
                                            if (sameSpotStartSec <= 0.0) sameSpotStartSec = nowSec;
                                            if ((nowSec - sameSpotStartSec) * 1000.0 < cfg.ShakeDuplicateOverrideMs)
                                                allowClick = false;
                                            else
                                                sameSpotStartSec = nowSec;
                                        }
                                        else
                                        {
                                            sameSpotStartSec = 0.0;
                                        }

                                        if (allowClick)
                                        {
                                            if (NativeMethods.IsPointOnWindow(activeRobloxHwnd, sx, sy))
                                            {
                                                PerformShakeClick(sx, sy, cfg.ShakeClickCount);
                                                lastShakeX = sx;
                                                lastShakeY = sy;
                                                nextShakeActionSec = sw.Elapsed.TotalSeconds + (cfg.ShakeClickDelayMs / 1000.0);
                                                nextCastActionSec = Math.Max(nextCastActionSec, sw.Elapsed.TotalSeconds + Math.Max(2.5, cfg.CastWaitSeconds));
                                                detail = string.Format("Click Shake at ({0},{1}) r~{2}px", sx, sy, target.RadiusPx);
                                            }
                                            else
                                            {
                                                detail = "Shake button covered by overlay window — skipped click safely.";
                                            }
                                        }
                                        else
                                        {
                                            detail = "Waiting for Shake button to move...";
                                        }
                                    }
                                    else
                                    {
                                        detail = string.Format("Scanning Shake / Bar ({0:0.0}s / {1:0.0}s)...", waitElapsed, watchdogLimit);
                                    }
                                }
                            }

                            if (nowSec >= Math.Max(nextCastActionSec, shakeStartSec + watchdogLimit))
                            {
                                consecutiveFailedCasts++;
                                EmitLog(string.Format("Watchdog ({0:0.0}s): no Shake & no fish bar -> recasting (#{1}).", waitElapsed, consecutiveFailedCasts));
                                _state = MacroState.Idle;
                                nextCastActionSec = nowSec + 0.35;
                            }
                        }
                    }

                    // Resolve only outstanding fights, without delaying the next cast.
                    if (_state != MacroState.Fishing && pendingFightUnknown)
                    {
                        if (nowSec >= pendingFightDeadlineSec)
                        {
                            pendingFightUnknown = false;
                            bannerScan = null;
                        }
                        else if (bannerScan != null && bannerScan.IsCompleted)
                        {
                            string resBanner = bannerScan.Status == TaskStatus.RanToCompletion ? bannerScan.Result : null;
                            bannerScan = null;
                            if (_stats.ResolvePendingUnknown(resBanner))
                            {
                                pendingFightUnknown = false;
                                EmitLog(FishingStats.IsFailure(resBanner) ? "Fish lost (confirmed)." : "Catch confirmed.");
                                lastUiEmitSec = nowSec;
                                PublishTelemetry(detail, frame, pdOut, emaFps, 0);
                            }
                        }
                        else if (bannerScan == null && nowSec - lastPostBannerScanSec >= 0.24 && activeRobloxHwnd != IntPtr.Zero)
                        {
                            lastPostBannerScanSec = nowSec;
                            Bitmap postBanner = CaptureCatchBanner(cfg.FishArea, activeRobloxHwnd);
                            if (postBanner != null)
                                bannerScan = Task.Run(() => RodOcrDetector.ReadCatchBannerAsync(postBanner));
                        }
                    }

                    // 3. Throttled UI telemetry (~12 Hz max — NEVER floods WPF Dispatcher at 120 FPS!)
                    if (nowSec - lastUiEmitSec >= 0.08)
                    {
                        lastUiEmitSec = nowSec;
                        double catchElapsed = (_state == MacroState.Fishing && fishingStartSec > 0) ? (nowSec - fishingStartSec) : 0.0;
                        PublishTelemetry(detail, frame, pdOut, emaFps, catchElapsed);
                    }

                    // 4. Precise frame pacing (GlobalOverrideFps ensures ALL Custom UIs benefit from global TargetFps!)
                    int baseFps = Math.Max(15, Math.Min(144, cfg.TargetFps));
                    int rodFps = (rod != null && rod.DetectionFps >= 15 && rod.DetectionFps <= 144) ? rod.DetectionFps : baseFps;
                    int effectiveFps = cfg.GlobalOverrideFps ? Math.Max(baseFps, rodFps) : rodFps;
                    double targetFrameMs = 1000.0 / effectiveFps;
                    double elapsedMs = (sw.Elapsed.TotalSeconds - nowSec) * 1000.0;
                    int sleepMs = (int)Math.Floor(targetFrameMs - elapsedMs);
                    if (sleepMs > 1) Thread.Sleep(sleepMs);
                }
            }
            catch (Exception ex)
            {
                unexpectedCrash = true;
                EmitLog("Macro loop error: " + ex.Message);
            }
            finally
            {
                if (_state == MacroState.Fishing) _stats.Finish(null);
                fastFishCapture.Dispose();
                fastLumaCapture.Dispose();
                meterCapture.Dispose();
                if (navModeEntered && NativeMethods.IsWindowFocusedAndAlive(activeRobloxHwnd))
                {
                    try { NativeMethods.TapKey(NativeMethods.CharToNavVk(lastNavKey), 20); } catch { }
                }
                if (timerBoosted)
                {
                    try { NativeMethods.timeEndPeriod(1); } catch { }
                }
                ReleaseMouseIfHeld();
                _running = false;
                _state = MacroState.Stopped;
                if (unexpectedCrash && !_disposed)
                {
                    RaiseRunningChanged(false);
                    PublishTelemetry("Stopped (error)", null, null, 0);
                }
            }
        }

        private static Bitmap CaptureCatchBanner(ScreenRect fishArea, IntPtr hwnd)
        {
            if (fishArea == null || !fishArea.IsValid) return null;
            int minX = 0, minY = 0, maxX, maxY;
            NativeMethods.GetPrimaryScreenSize(out maxX, out maxY);
            NativeMethods.RECT bounds;
            if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out bounds) &&
                bounds.Right - bounds.Left >= 300 && bounds.Bottom - bounds.Top >= 200)
            {
                minX = bounds.Left;
                minY = bounds.Top;
                maxX = bounds.Right;
                maxY = bounds.Bottom;
            }
            int padX = Math.Max(80, fishArea.Width / 8);
            int bannerHeight = Math.Max(160, fishArea.Height * 5);
            int x1 = Math.Max(minX, fishArea.X - padX);
            int x2 = Math.Min(maxX, fishArea.X + fishArea.Width + padX);
            int y2 = Math.Min(maxY, fishArea.Y);
            int y1 = Math.Max(minY, y2 - bannerHeight);
            int w = x2 - x1;
            int h = y2 - y1;
            if (w < 80 || h < 24) return null;
            return NativeMethods.CaptureScreenRegion(x1, y1, w, h);
        }

        private static double ReadCatchProgress(NativeMethods.FastScreenCapture capture, ScreenRect fishArea, IntPtr hwnd)
        {
            NativeMethods.RECT bounds;
            if (!NativeMethods.GetWindowRect(hwnd, out bounds)) return -1;
            int width = fishArea.Width;
            int y = fishArea.Y + fishArea.Height * 3 / 2;
            int height = Math.Max(12, fishArea.Height);
            if (width < 100 || y + height > bounds.Bottom) return -1;
            byte[] buffer;
            int stride, bpp;
            if (!capture.Capture(fishArea.X, y, width, height, out buffer, out stride, out bpp)) return -1;
            return ReadCatchProgressFromBuffer(buffer, width, height, stride, bpp);
        }

        public static double ReadCatchProgressFromBuffer(byte[] buffer, int width, int height, int stride, int bpp)
        {
            if (buffer == null || width < 100 || height < 10 || bpp < 3 || stride < width * bpp) return -1;
            // The progress strip is centered under the fishing track, with a narrow bright top edge.
            // Works universally across ALL rods (Onirifalx cyan, Astraeus gold/white, Fabulous pink, Default white).
            int left = width * 23 / 100, right = width * 77 / 100;
            int points = (right - left + 2) / 3;
            for (int row = 2; row < height - 4; row++)
            {
                int border = 0, filled = 0;
                for (int x = left; x < right; x += 3)
                {
                    int center = row * stride + x * bpp;
                    int above = center - 2 * stride;
                    int below = center + 3 * stride;
                    int upperLight = Math.Min(buffer[above], Math.Min(buffer[above + 1], buffer[above + 2]));
                    int edgeLight = Math.Min(buffer[center], Math.Min(buffer[center + 1], buffer[center + 2]));
                    if (edgeLight > 145 && edgeLight - upperLight > 24) border++;
                    int red = buffer[below + 2], green = buffer[below + 1], blue = buffer[below];
                    int maxCh = Math.Max(red, Math.Max(green, blue));
                    bool isCyanFill = green >= 150 && blue >= 155 && green - red >= 9 && green >= blue - 36;
                    bool isBrightFill = maxCh >= 145 && (red + green + blue) >= 270;
                    if (isCyanFill || isBrightFill) filled++;
                }
                if (border >= points * 0.73) return (double)filled / points;
            }
            return -1;
        }

        private static bool ReadCastMeter(NativeMethods.FastScreenCapture capture, CastMeter meter, IntPtr hwnd)
        {
            NativeMethods.RECT bounds;
            if (!NativeMethods.GetWindowRect(hwnd, out bounds)) return false;
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            if (w < 300 || h < 240) return false;
            int width = w * 32 / 100, height = h * 36 / 100;
            byte[] buffer;
            int stride, bpp;
            if (!capture.Capture(bounds.Left + w * 34 / 100, bounds.Top + h * 31 / 100, width, height,
                out buffer, out stride, out bpp)) return false;
            return meter.IsReady(buffer, stride, bpp, width, height, h);
        }

        private static double SampleWatchdogLuma(NativeMethods.FastScreenCapture cap, ScreenRect shakeArea)
        {
            if (cap == null || shakeArea == null || !shakeArea.IsValid) return -1.0;
            // Sample a compact 240x120 band in the upper-middle of ShakeArea (captures vignette dimming in <0.15ms)
            int sw = Math.Min(240, Math.Max(40, shakeArea.Width / 3));
            int sh = Math.Min(120, Math.Max(30, shakeArea.Height / 3));
            int sx = shakeArea.X + (shakeArea.Width - sw) / 2;
            int sy = shakeArea.Y + Math.Max(0, (shakeArea.Height - sh) / 4);
            return cap.SampleMeanLuma(sx, sy, sw, sh);
        }

        private IntPtr EnsureRobloxFocusedForInput()
        {
            Func<IntPtr> resolver;
            lock (_lock) resolver = _preferredRobloxHwnd;
            IntPtr preferred = IntPtr.Zero;
            if (resolver != null)
            {
                try { preferred = resolver(); } catch { }
            }
            return NativeMethods.EnsureRobloxFocusedAndCursorInViewport(preferred);
        }

        public string PerformSingleTestCast()
        {
            if (_running) return "Stop macro first before running Test Cast.";
            MacroConfig cfg = GetConfigSnapshot();
            IntPtr hwnd = EnsureRobloxFocusedForInput();
            if (hwnd == IntPtr.Zero) return "Roblox window not found or could not be focused.";

            int holdMs = (int)Math.Round(cfg.CastHoldSeconds * 1000.0);
            bool heldConfirmed = false;
            try
            {
                if (NativeMethods.IsLeftMouseDown())
                {
                    NativeMethods.SendLeftMouse(false);
                    Thread.Sleep(50);
                }
                Thread.Sleep(45);
                NativeMethods.SendLeftMouse(true);
                Thread.Sleep(Math.Min(120, Math.Max(40, holdMs / 3)));
                heldConfirmed = NativeMethods.IsLeftMouseDown();
                int remaining = Math.Max(0, holdMs - Math.Min(120, Math.Max(40, holdMs / 3)));
                if (remaining > 0) Thread.Sleep(remaining);
            }
            finally
            {
                NativeMethods.SendLeftMouse(false);
            }
            return string.Format("Test Cast done ({0:0.00}s hold, LMB down verified={1}).",
                cfg.CastHoldSeconds, heldConfirmed ? "YES" : "NO");
        }

        private void PerformShakeClick(int screenX, int screenY, int clicks)
        {
            NativeMethods.SetCursorPos(screenX, screenY);
            Thread.Sleep(2);
            NativeMethods.SendRelativeMouse(0, 1);
            Thread.Sleep(2);
            int n = Math.Max(1, Math.Min(3, clicks));
            for (int i = 0; i < n && _running; i++)
            {
                if (i > 0) Thread.Sleep(10);
                try
                {
                    NativeMethods.SendLeftMouse(true);
                    _isHoldingClick = true;
                    Thread.Sleep(14);
                }
                finally
                {
                    NativeMethods.SendLeftMouse(false);
                    _isHoldingClick = false;
                }
            }
        }

        private void PerformRodRefresh(double delaySec)
        {
            int ms = (int)Math.Round(delaySec * 1000.0);
            NativeMethods.TapKey(0x32, 20); // Key '2'
            SleepInterruptible(ms);
            if (!_running) return;
            NativeMethods.TapKey(0x31, 20); // Key '1'
            SleepInterruptible(ms);
        }

        private void PerformAutoZoomIn()
        {
            for (int i = 0; i < 10 && _running; i++)
            {
                NativeMethods.SendMouseWheel(120);
                Thread.Sleep(18);
            }
            if (_running)
            {
                Thread.Sleep(30);
                NativeMethods.SendMouseWheel(-120);
            }
        }

        private void SleepInterruptible(int totalMs)
        {
            int remaining = totalMs;
            while (remaining > 0 && _running && !_disposed)
            {
                int chunk = Math.Min(25, remaining);
                Thread.Sleep(chunk);
                remaining -= chunk;
            }
        }

        private void PublishTelemetry(string detail, TrackingFrameResult frame, PdControlOutput pd, double fps, double catchElapsedSec = 0.0)
        {
            var handler = TelemetryUpdated;
            if (handler == null) return;
            handler(new MacroTelemetry
            {
                State = _state,
                StatusDetail = detail,
                IsHoldingMouse = _isHoldingClick,
                ActualFps = fps,
                CatchElapsedSec = catchElapsedSec,
                FishCaughtCount = _stats.Caught,
                Stats = _stats.Snapshot(),
                ScanMs = _state == MacroState.Fishing ? _scanMs : 0,
                LastFrame = frame,
                LastControl = pd
            });
        }

        private void EmitLog(string msg)
        {
            var handler = LogMessage;
            if (handler != null) handler(msg);
        }

        private void RaiseRunningChanged(bool running)
        {
            var handler = RunningStateChanged;
            if (handler != null) handler(running);
        }
    }
}
