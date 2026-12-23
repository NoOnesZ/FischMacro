using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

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

    public sealed class MacroTelemetry
    {
        public MacroState State { get; set; }
        public string StatusDetail { get; set; }
        public bool IsHoldingMouse { get; set; }
        public double ActualFps { get; set; }
        public double CatchElapsedSec { get; set; }
        public double ScanMs { get; set; }

        public TrackingFrameResult LastFrame { get; set; }
        public PdControlOutput LastControl { get; set; }
    }

    /// <summary>
    /// Physics-based causal liveness watchdog: a real Fisch slider bar MUST move when HOLD/REL commands
    /// push into an open rail direction. Static scenery/snow/bait-text never responds to mouse input,
    /// allowing automatic exit to recast even on unseen future biomes or overlays!
    /// </summary>
    public sealed class FishingLivenessGuard
    {
        private bool _anchored;
        private double _anchorSec;
        private double _anchorBoxX;
        private double _anchorTargetX;
        private bool _anchorHold;
        private int _staticFrames;
        private double _lastProgress = -1.0;
        private bool _hasInitialPose;
        private double _initialBoxX;
        private double _initialTargetX;
        private bool _sawLiveMotion;

        public void Reset()
        {
            _anchored = false;
            _anchorSec = 0.0;
            _anchorBoxX = 0.0;
            _anchorTargetX = 0.0;
            _anchorHold = false;
            _staticFrames = 0;
            _lastProgress = -1.0;
            _hasInitialPose = false;
            _initialBoxX = 0.0;
            _initialTargetX = 0.0;
            _sawLiveMotion = false;
        }

        public void NotifyProgress(double progress)
        {
            if (progress < 0.0) return;
            if (_lastProgress < 0.0)
            {
                _lastProgress = progress;
                return;
            }
            // Only advance the anchored progress baseline once progress moves >= 4%
            // so slow Mythic/Exotic/Secret fish creeping 1-3% per 0.2s still trigger resets!
            if (Math.Abs(progress - _lastProgress) >= 0.04)
            {
                _anchored = false;
                _staticFrames = 0;
                _lastProgress = progress;
                _sawLiveMotion = true;
            }
        }

        public bool Update(TrackingFrameResult frame, bool commandingHold, double nowSec, double stallSeconds = 2.8)
        {
            if (frame == null || !frame.BoxFound || !frame.TargetFound || frame.FrameWidth < 40)
            {
                _anchored = false;
                _staticFrames = 0;
                return false;
            }

            if (!_hasInitialPose)
            {
                _hasInitialPose = true;
                _initialBoxX = frame.BoxCenterX;
                _initialTargetX = frame.TargetLineX;
            }
            else if (!_sawLiveMotion &&
                (Math.Abs(frame.BoxCenterX - _initialBoxX) >= 24.0 || Math.Abs(frame.TargetLineX - _initialTargetX) >= 24.0))
            {
                _sawLiveMotion = true;
            }

            double boxLeft = frame.BoxRightX > frame.BoxLeftX
                ? frame.BoxLeftX
                : (frame.BoxCenterX - frame.BoxLengthPx * 0.5);
            double boxRight = frame.BoxRightX > frame.BoxLeftX
                ? frame.BoxRightX
                : (frame.BoxCenterX + frame.BoxLengthPx * 0.5);

            double wallMargin = Math.Max(18.0, frame.FrameWidth * 0.035);
            bool hasOpenRunway = commandingHold
                ? (boxRight < frame.FrameWidth - wallMargin)
                : (boxLeft > wallMargin);

            if (!hasOpenRunway)
            {
                _anchored = false;
                _staticFrames = 0;
                return false;
            }

            // Active centered hover flips HOLD/REL while staying within +-8px of target (e.g. slow/frozen fish) —
            // require sustained unidirectional push or off-center stall so tight balanced hover never false-aborts!
            bool centeredHoverFlip = _anchored && commandingHold != _anchorHold &&
                Math.Abs(frame.TargetLineX - frame.BoxCenterX) <= 8.0;

            if (!_anchored || centeredHoverFlip ||
                Math.Abs(frame.BoxCenterX - _anchorBoxX) > 4.0 ||
                Math.Abs(frame.TargetLineX - _anchorTargetX) > 4.0)
            {
                _anchored = true;
                _anchorSec = nowSec;
                _anchorBoxX = frame.BoxCenterX;
                _anchorTargetX = frame.TargetLineX;
                _anchorHold = commandingHold;
                _staticFrames = 1;
                return false;
            }

            _staticFrames++;
            // Once live bar/target motion or catch progress has been observed in this fight, allow 5.5s stall grace
            // so Boss staggers (Elder Mossjaw 1.8s), freezes (Frostwyrm), and flings (Kraken) never abort a real boss fight,
            // while unproven static false-locks still exit cleanly at stallSeconds (2.8s)!
            double effectiveStallSec = _sawLiveMotion ? Math.Max(stallSeconds, 5.5) : stallSeconds;
            return _staticFrames >= 20 && (nowSec - _anchorSec) >= effectiveStallSec;
        }
    }

    public sealed partial class MacroEngine : IDisposable
    {
        private readonly object _lock = new object();
        private MacroConfig _config;
        private List<RodProfile> _catalog;
        private RodProfile _activeRod;
        private readonly FishingTracker _tracker = new FishingTracker();
        private Func<IntPtr> _preferredRobloxHwnd;
        private readonly IGameIo _io;

        private Thread _workerThread;
        private volatile bool _running;
        private volatile bool _disposed;
        private volatile bool _isHoldingClick;
        private MacroState _state = MacroState.Stopped;
        private double _scanMs;

        public event Action<MacroTelemetry> TelemetryUpdated;
        public event Action<string> LogMessage;
        public event Action<bool> RunningStateChanged;
        public event Action<ScreenRect, ScreenRect, bool> AreasAutoUpdated;

        /// <summary>Something the user should know from before the window opened, such as damaged settings.</summary>
        public string StartupNotice { get; set; }

        public bool IsRunning { get { return _running; } }

        public MacroEngine(MacroConfig initialConfig, Func<IntPtr> preferredRobloxHwnd = null, IGameIo io = null)
        {
            _io = io ?? new WindowsGameIo();
            _preferredRobloxHwnd = preferredRobloxHwnd;
            _config = initialConfig != null ? initialConfig.Clone() : new MacroConfig();
            _catalog = RodCatalog.BuildMergedCatalog(_config.CustomRods);
            _activeRod = ResolveRod(_config.SelectedRodName);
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
            lock (_lock) return _activeRod != null ? _activeRod.Clone() : RodCatalog.CreateDefaultUiProfile();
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
            _io.SendLeftMouse(hold);
            _isHoldingClick = hold;
        }

        private void ReleaseMouseIfHeld()
        {
            if (_isHoldingClick)
            {
                _io.SendLeftMouse(false);
                _isHoldingClick = false;
            }
        }

        private void RunLoop()
        {
            new FishingRun(this).Loop();
        }

        private double ReadCatchProgress(IScreenCapture capture, ScreenRect fishArea, IntPtr hwnd)
        {
            NativeMethods.RECT bounds;
            if (!_io.GetWindowRect(hwnd, out bounds)) return -1;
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

        private bool ReadCastMeter(IScreenCapture capture, CastMeter meter, IntPtr hwnd)
        {
            NativeMethods.RECT bounds;
            if (!_io.GetWindowRect(hwnd, out bounds)) return false;
            int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
            if (w < 300 || h < 240) return false;
            int width = w * 32 / 100, height = h * 36 / 100;
            byte[] buffer;
            int stride, bpp;
            if (!capture.Capture(bounds.Left + w * 34 / 100, bounds.Top + h * 31 / 100, width, height,
                out buffer, out stride, out bpp)) return false;
            return meter.IsReady(buffer, stride, bpp, width, height, h);
        }

        private double SampleWatchdogLuma(IScreenCapture cap, ScreenRect shakeArea)
        {
            if (cap == null || shakeArea == null || !shakeArea.IsValid) return -1.0;
            // Sample a compact 240x120 band in the upper-middle of ShakeArea (captures vignette dimming in <0.15ms)
            int sw = Math.Min(240, Math.Max(40, shakeArea.Width / 3));
            int sh = Math.Min(120, Math.Max(30, shakeArea.Height / 3));
            int sx = shakeArea.X + (shakeArea.Width - sw) / 2;
            int sy = shakeArea.Y + Math.Max(0, (shakeArea.Height - sh) / 4);
            byte[] buf;
            int stride, bpp;
            if (!cap.Capture(sx, sy, sw, sh, out buf, out stride, out bpp)) return -1.0;
            return NativeMethods.FastScreenCapture.ComputeMeanLuma(buf, sw, sh, stride, bpp);
        }

        private ScreenRect ResolveWatchdogRect(MacroConfig cfg, IntPtr hwnd)
        {
            if (cfg != null && cfg.EnableShakeBox && cfg.ShakeArea != null && cfg.ShakeArea.IsValid)
                return cfg.ShakeArea;
            ScreenRect clientRect;
            if (hwnd != IntPtr.Zero && _io.GetClientScreenRect(hwnd, out clientRect))
            {
                var safe = BoxAutoFinder.ComputeSafeWatchdogRect(clientRect);
                if (safe != null && safe.IsValid) return safe;
            }
            return cfg != null ? cfg.ShakeArea : null;
        }

        private IntPtr ResolveRobloxHwndQuiet()
        {
            Func<IntPtr> resolver;
            lock (_lock) resolver = _preferredRobloxHwnd;
            if (resolver != null)
            {
                try
                {
                    IntPtr pref = resolver();
                    if (pref != IntPtr.Zero && _io.IsWindow(pref)) return pref;
                }
                catch { }
            }
            return _io.FindRobloxWindow();
        }

        private void ApplyAndNotifyAutoFoundAreas(ScreenRect newFish, ScreenRect newShake, bool updateShake, out MacroConfig updatedCfg)
        {
            ScreenRect fishCopy = null;
            ScreenRect shakeCopy = null;
            lock (_lock)
            {
                if (newFish != null && newFish.IsValid)
                {
                    _config.FishArea = newFish.Clone();
                    fishCopy = _config.FishArea.Clone();
                }
                if (updateShake && newShake != null && newShake.IsValid)
                {
                    _config.ShakeArea = newShake.Clone();
                    shakeCopy = _config.ShakeArea.Clone();
                }
                _config.Sanitize();
                updatedCfg = _config;
            }
            var handler = AreasAutoUpdated;
            if (handler != null && (fishCopy != null || shakeCopy != null))
            {
                try { handler(fishCopy, shakeCopy, updateShake && shakeCopy != null); } catch { }
            }
        }

        /// <summary>
        /// On-demand Auto-Find triggered from the UI ("Find Box Now"): aligns to the live Roblox client viewport
        /// and visually snaps onto the active fishing bar if currently visible, then saves & notifies listeners.
        /// </summary>
        public bool RunAutoFindBoxesNow(out ScreenRect foundFish, out ScreenRect foundShake, out bool visuallyLocked, out string message)
        {
            foundFish = null;
            foundShake = null;
            visuallyLocked = false;
            message = "";

            IntPtr hwnd = ResolveRobloxHwndQuiet();
            ScreenRect clientRect;
            if (hwnd == IntPtr.Zero || !_io.GetClientScreenRect(hwnd, out clientRect))
            {
                message = "Roblox window not found or minimized — open Roblox first.";
                return false;
            }

            MacroConfig cfg = GetConfigSnapshot();
            RodProfile rod = GetActiveRodSnapshot();

            ScreenRect autoFish, autoShake;
            BoxAutoFinder.ComputeClientDefaultAreas(clientRect, out autoFish, out autoShake);
            foundFish = autoFish;
            foundShake = cfg.EnableShakeBox ? autoShake : null;

            var searchRect = BoxAutoFinder.ComputeFishSearchRect(clientRect);
            if (searchRect.IsValid)
            {
                using (var cap = _io.NewCapture())
                {
                    byte[] sBuf; int sStride, sBpp;
                    if (cap.Capture(searchRect.X, searchRect.Y, searchRect.Width, searchRect.Height, out sBuf, out sStride, out sBpp))
                    {
                        ScreenRect visualFish;
                        var scratch = new FishingTracker();
                        if (BoxAutoFinder.TryFindFishBarInBuffer(sBuf, searchRect.Width, searchRect.Height, sStride, sBpp,
                            searchRect, clientRect, rod, cfg, scratch, out visualFish))
                        {
                            foundFish = visualFish;
                            visuallyLocked = true;
                        }
                    }
                }
            }

            MacroConfig ignoredCfg;
            ApplyAndNotifyAutoFoundAreas(foundFish, foundShake, cfg.EnableShakeBox, out ignoredCfg);

            message = visuallyLocked
                ? string.Format("Visually locked & saved! Fish={0}{1}", foundFish, cfg.EnableShakeBox ? (", Shake=" + foundShake) : " (Shake Box closed)")
                : string.Format("Aligned to Roblox ({0}) & saved! Fish={1}{2}", clientRect, foundFish, cfg.EnableShakeBox ? (", Shake=" + foundShake) : " (Shake Box closed)");
            EmitLog("Find Box Now: " + message);
            return true;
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
            return _io.EnsureRobloxFocusedAndCursorInViewport(preferred);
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
                if (_io.IsLeftMouseDown())
                {
                    _io.SendLeftMouse(false);
                    _io.Sleep(50);
                }
                _io.Sleep(45);
                _io.SendLeftMouse(true);
                _io.Sleep(Math.Min(120, Math.Max(40, holdMs / 3)));
                heldConfirmed = _io.IsLeftMouseDown();
                int remaining = Math.Max(0, holdMs - Math.Min(120, Math.Max(40, holdMs / 3)));
                if (remaining > 0) _io.Sleep(remaining);
            }
            finally
            {
                _io.SendLeftMouse(false);
            }
            return string.Format("Test Cast done ({0:0.00}s hold, LMB down verified={1}).",
                cfg.CastHoldSeconds, heldConfirmed ? "YES" : "NO");
        }

        public string PerformManualZoomIn()
        {
            if (_running) return "Stop macro first before running Test Zoom.";
            MacroConfig cfg = GetConfigSnapshot();
            IntPtr hwnd = EnsureRobloxFocusedForInput();
            if (hwnd == IntPtr.Zero) return "Roblox window not found or could not be focused.";
            ExecuteRobloxZoomKeys(cfg.AutoZoomOutSteps, () => !_disposed && _io.IsWindowFocusedAndAlive(hwnd));
            return string.Format("Zoom applied (hold I -> tap O x{0}, {0} step before FPP).", cfg.AutoZoomOutSteps);
        }

        private static TrackingFrameResult CloneFrameWithTargetX(TrackingFrameResult src, double targetX)
        {
            return new TrackingFrameResult
            {
                FrameWidth = src.FrameWidth,
                FrameHeight = src.FrameHeight,
                TargetFound = src.TargetFound,
                TargetLineX = targetX,
                TargetPixelCount = src.TargetPixelCount,
                BoxFound = src.BoxFound,
                BoxLeftX = src.BoxLeftX,
                BoxRightX = src.BoxRightX,
                BoxCenterX = src.BoxCenterX,
                BoxLengthPx = src.BoxLengthPx,
                BoxPixelCount = src.BoxPixelCount,
                TrackCoverage = src.TrackCoverage,
                TrackingMode = src.TrackingMode
            };
        }

        private void PerformZodiacClick(IntPtr activeHwnd, int screenX, int screenY)
        {
            bool wasHolding = _isHoldingClick;
            // Release briefly if held so Roblox registers a fresh GuiButton click on the Zodiac icon
            if (wasHolding)
            {
                _io.SendLeftMouse(false);
                _isHoldingClick = false;
                _io.Sleep(6);
            }
            if (!_running || !_io.IsWindowFocusedAndAlive(activeHwnd)) return;

            _io.SetCursorPos(screenX, screenY);
            _io.Sleep(3);
            _io.SendRelativeMouse(0, 1);
            _io.Sleep(3);
            try
            {
                // Complete full press + release on the Zodiac GuiButton so MouseButton1Click / Activated fire reliably
                _io.SendLeftMouse(true);
                _isHoldingClick = true;
                _io.Sleep(20);
            }
            finally
            {
                _io.SendLeftMouse(false);
                _isHoldingClick = false;
            }

            if (wasHolding && _running && _io.IsWindowFocusedAndAlive(activeHwnd))
            {
                // Nudge cursor above the Zodiac band before resuming hold so a slow-hiding button can't double-trigger
                int safeY = screenY - 80;
                if (safeY >= 0 && _io.IsPointOnWindow(activeHwnd, screenX, safeY))
                {
                    _io.SetCursorPos(screenX, safeY);
                    _io.Sleep(2);
                }
                _io.Sleep(6);
                if (_running && _io.IsWindowFocusedAndAlive(activeHwnd))
                {
                    _io.SendLeftMouse(true);
                    _isHoldingClick = true;
                }
            }
        }

        private void PerformShakeClick(IntPtr activeHwnd, int screenX, int screenY, int clicks)
        {
            _io.SetCursorPos(screenX, screenY);
            _io.Sleep(2);
            _io.SendRelativeMouse(0, 1);
            _io.Sleep(2);
            int n = Math.Max(1, Math.Min(3, clicks));
            for (int i = 0; i < n && _running && _io.IsWindowFocusedAndAlive(activeHwnd); i++)
            {
                if (i > 0) _io.Sleep(10);
                try
                {
                    _io.SendLeftMouse(true);
                    _isHoldingClick = true;
                    _io.Sleep(14);
                }
                finally
                {
                    _io.SendLeftMouse(false);
                    _isHoldingClick = false;
                }
            }
        }

        /// <summary>
        /// Cadence guard for OnStuckOrNuke recovery: fires only once every <paramref name="threshold"/> failed casts
        /// since the previous recovery so a newly re-equipped rod gets a full retry window instead of flip-flopping.
        /// </summary>
        public static bool ShouldTriggerStuckRodRecovery(int consecutiveFailedCasts, int threshold, int lastRecoveredAtCount)
        {
            int req = Math.Max(1, Math.Min(6, threshold));
            if (consecutiveFailedCasts < req) return false;
            if (consecutiveFailedCasts <= lastRecoveredAtCount) return false;
            return (consecutiveFailedCasts - lastRecoveredAtCount) >= req;
        }

        private void PerformSafeRodRecovery(int rodSlot, double delaySec, bool doubleToggle)
        {
            int slot = Math.Max(1, Math.Min(9, rodSlot));
            ushort slotVk = (ushort)(0x30 + slot); // VK '1' (0x31) .. '9' (0x39)
            int ms = Math.Max(120, (int)Math.Round(delaySec * 1000.0));
            _io.TapKey(slotVk, 30);
            SleepInterruptible(ms);
            if (!doubleToggle || !_running) return;
            _io.TapKey(slotVk, 30);
            SleepInterruptible(ms);
        }

        private void PerformAutoZoomIn(int zoomOutSteps)
        {
            ExecuteRobloxZoomKeys(zoomOutSteps, () => _running && !_disposed);
        }

        /// <summary>
        /// Uses Roblox's built-in camera zoom keys (I = zoom in, O = zoom out via hardware scancodes)
        /// so any starting camera distance reaches FPP cleanly, then backs out N steps (default 1 = 1 step before FPP).
        /// </summary>
        private void ExecuteRobloxZoomKeys(int zoomOutSteps, Func<bool> keepRunning)
        {
            const ushort VK_I = 0x49;
            const ushort VK_O = 0x4F;
            int outSteps = Math.Max(1, Math.Min(5, zoomOutSteps));
            try
            {
                _io.SendKey(VK_I, true);
                int remaining = 700;
                while (remaining > 0 && keepRunning())
                {
                    int chunk = Math.Min(25, remaining);
                    _io.Sleep(chunk);
                    remaining -= chunk;
                }
            }
            finally
            {
                _io.SendKey(VK_I, false);
            }

            if (!keepRunning()) return;
            int settle = 120;
            while (settle > 0 && keepRunning())
            {
                int chunk = Math.Min(25, settle);
                _io.Sleep(chunk);
                settle -= chunk;
            }

            for (int i = 0; i < outSteps && keepRunning(); i++)
            {
                _io.TapKey(VK_O, 70);
                if (i + 1 < outSteps)
                {
                    int gap = 65;
                    while (gap > 0 && keepRunning())
                    {
                        int chunk = Math.Min(25, gap);
                        _io.Sleep(chunk);
                        gap -= chunk;
                    }
                }
            }
        }

        private void SleepInterruptible(int totalMs)
        {
            int remaining = totalMs;
            while (remaining > 0 && _running && !_disposed)
            {
                int chunk = Math.Min(25, remaining);
                _io.Sleep(chunk);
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
