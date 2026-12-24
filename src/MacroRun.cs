using System;

namespace FischMacro
{
    public sealed partial class MacroEngine
    {
        /// <summary>
        /// One run of the macro, from Start to Stop. Tick() is one look at the screen: find the bar, then do what the
        /// current state needs (Idle: cast, Casting: hold, Shaking: wait for a bite, Fishing: keep the bar on the fish).
        /// </summary>
        private sealed class FishingRun
        {
            private readonly MacroEngine _e;

            private double _lastFrameSec;
            private double _lastUiEmitSec;
            private double _emaFps = 60.0;

            // Cast & Shake state timers (give 0.25s settle right after Start so clicking the UI button doesn't collide with Cast!)
            private double _nextCastActionSec;
            private double _castStartSec;
            private double _castReleaseAtSec;
            private bool _waitingForFocus;
            private bool _waitForClearBar;
            private int _clearBarFrames;
            private readonly CastMeter _castMeter = new CastMeter();
            private double _shakeStartSec;
            private double _nextShakeActionSec;
            private bool _navModeEntered;
            private int _lastShakeX = -1;
            private int _lastShakeY = -1;
            private double _sameSpotStartSec;
            private double _targetLostStartSec;
            private double _barGoneStartSec;
            private int _barGoneFrames;
            private double _fishingStartSec;
            private double _lastProgressScanSec = double.NegativeInfinity;
            private bool _sampledProgress;
            private bool _progressWasFull;
            private bool _didStartupZoom;

            // Screen-Dimming & No-Bar Watchdog state
            private double _castBaselineLuma = -1.0;
            private double _lastLumaSampleSec;
            private double _lastDimDropPct;
            private bool _screenDimmedDetected;
            private int _consecutiveDimSamples;
            private double _dimBoostExtraUntilSec;
            private int _consecutiveFailedCasts;
            private readonly CustomBarCheck _customBarCheck = new CustomBarCheck();
            private bool _gaveUp;
            private bool _robloxClosed, _reopenedRoblox;
            private IntPtr _otherRoblox = IntPtr.Zero;
            private double _gameSinceSec = -1.0;
            private int _lastSafeguardRecoveredAtFailCount;

            // What the hotbar tells about casts and fights
            private readonly HotbarWatch _hotbar = new HotbarWatch();
            private readonly IScreenCapture _hotbarCapture;
            private bool _hotbarShownAtCast, _castTaken, _castChecked;
            private int _castsNotTaken;      // in a row, although the hotbar could be read
            private bool _quickCast;         // this cast is an Ultra Fast Catch one
            private double _fightEndedSec;   // above 0: the next cast may be a quick one
            private double _quickRetrySec;
            private int _quickCastsWithoutBite;
            private double _lastProgress;
            private bool _toldUnreadableFight;
            private double _unseenFightSec = -1.0; // since when the hotbar is gone without a bar on the screen
            private double _lastUnseenLookSec;

            // For the line in the log at the end of a fight
            private double _lastFishX, _startBarShare, _smallestBarShare, _hiddenSec;
            private readonly double[] _barShares = new double[5];
            private int _barSharesSeen;

            // Active Roblox HWND & Causal Static-Scene Fishing Exit Watchdog
            private IntPtr _activeRobloxHwnd;
            private string _lastNavKey = "\\";
            private readonly IScreenCapture _progressCapture;
            private readonly IScreenCapture _castMeterCapture;
            private readonly IScreenCapture _gimmickCapture;
            private readonly IScreenCapture _noteCapture;
            private readonly IScreenCapture _autoFindCapture;
            private readonly FishingTracker _autoFindTracker = new FishingTracker();
            private readonly FishingLivenessGuard _livenessGuard = new FishingLivenessGuard();
            private readonly HalibutHarpoonGimmick _halibutGimmick = new HalibutHarpoonGimmick();
            private readonly StellarwaveZodiacSolver _stellarZodiac = new StellarwaveZodiacSolver();
            private double _lastGimmickScanSec = double.NegativeInfinity;
            private string _lastGimmickStatus = "";
            private double _lastHalibutHarpoonX = double.NaN;
            private bool _didStartupWindowLock;
            private bool _pendingFishVisualSnap = true;
            private bool _pendingShakeVisualCheck = true;
            private double _lastFishAutoFindSec = double.NegativeInfinity;
            private double _lastShakeAutoFindSec = double.NegativeInfinity;
            private ScreenRect _lastFishAutoCandidate;
            private ScreenRect _readClient;
            private double _lastReadClientSec = double.NegativeInfinity;
            private double _suppressStaticUntilSec;
            private double _suppressedStaticBoxX;
            private double _suppressedStaticTargetX;
            private int _suppressedClearFrames;
            private int _consecutiveDetectFrames;
            private bool _unexpectedCrash;

            private int _ignoredScreenW;
            private int _screenH;
            private readonly IScreenCapture _fastFishCapture;
            private readonly IScreenCapture _fastLumaCapture;

            // What this tick works with
            private double _nowSec, _dt;
            private MacroConfig _cfg;
            private RodProfile _rod;
            private bool _allowFallback;
            private TrackingFrameResult _frame;
            private bool _minigameDetected;
            private PdControlOutput _pdOut;
            private string _detail = "";

            public FishingRun(MacroEngine engine)
            {
                _e = engine;
                _lastFrameSec = _e._io.Now;
                _nextCastActionSec = _e._io.Now + 0.25;
                _progressCapture = _e._io.NewCapture();
                _castMeterCapture = _e._io.NewCapture();
                _hotbarCapture = _e._io.NewCapture();
                _gimmickCapture = _e._io.NewCapture();
                _noteCapture = _e._io.NewCapture();
                _autoFindCapture = _e._io.NewCapture();
                _e._io.GetPrimaryScreenSize(out _ignoredScreenW, out _screenH);
                _fastFishCapture = _e._io.NewCapture();
                _fastLumaCapture = _e._io.NewCapture();
            }

            public void Loop()
            {
                try
                {
                    _e._io.BeginPreciseTimer();
                    while (_e._running && !_e._disposed) Tick();
                }
                catch (Exception ex)
                {
                    _unexpectedCrash = true;
                    _e.EmitLog("Macro loop error: " + ex.Message);
                }
                finally
                {
                    _fastFishCapture.Dispose();
                    _fastLumaCapture.Dispose();
                    _progressCapture.Dispose();
                    _castMeterCapture.Dispose();
                    _hotbarCapture.Dispose();
                    _gimmickCapture.Dispose();
                    _noteCapture.Dispose();
                    _autoFindCapture.Dispose();
                    if (_navModeEntered && _e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd))
                    {
                        try { _e._io.TapKey(NativeMethods.CharToNavVk(_lastNavKey), 20); } catch { }
                    }
                    _e._io.EndPreciseTimer();
                    _e.ReleaseMouseIfHeld();
                    _e._running = false;
                    _e._state = MacroState.Stopped;
                    if ((_unexpectedCrash || _gaveUp) && !_e._disposed)
                    {
                        _e.RaiseRunningChanged(false);
                        _e.PublishTelemetry(_gaveUp ? "Stopped — no fish bar for " + _consecutiveFailedCasts + " casts" : "Stopped (error)", null, null, 0);
                    }
                }
            }

            private void Tick()
            {
                BeginTick();
                LockBoxToWindow();
                if (ZoomInOnce() || WaitForRoblox()) return;
                ReadBar();
                JudgeDetection();
                SnapBoxToBar();
                _pdOut = null;
                _detail = "";
                StartFightWhenSeen();
                bool finished = true;
                switch (_e._state)
                {
                    case MacroState.Fishing: Fight(); break;
                    case MacroState.Idle: finished = PrepareCast(); break;
                    case MacroState.Casting: HoldCast(); break;
                    case MacroState.Shaking: finished = WaitForBite(); break;
                }
                if (!finished) return; // stopped or lost Roblox halfway
                ShowProgress();
                Pace();
            }

            private void BeginTick()
            {
                _nowSec = _e._io.Now;
                _dt = _nowSec - _lastFrameSec;
                if (_dt <= 0.0001) _dt = 0.001;
                _lastFrameSec = _nowSec;
                _emaFps = _emaFps * 0.85 + (1.0 / _dt) * 0.15;

                lock (_e._lock)
                {
                    _cfg = _e._config;
                    _rod = _e._activeRod;
                }
                _lastNavKey = _cfg.NavigationKey;
            }

            private void LockBoxToWindow()
            {
                // Stage 1 Auto-Find Box on Start: align once to the live Roblox client viewport (stays locked for this session)
                if (_cfg.AutoFindBoxOnStart && !_didStartupWindowLock)
                {
                    IntPtr afHwnd = _activeRobloxHwnd != IntPtr.Zero ? _activeRobloxHwnd : _e.ResolveRobloxHwndQuiet();
                    ScreenRect clientRect;
                    if (afHwnd != IntPtr.Zero && _e._io.GetClientScreenRect(afHwnd, out clientRect))
                    {
                        _didStartupWindowLock = true;
                        ScreenRect autoFish, autoShake;
                        BoxAutoFinder.ComputeClientDefaultAreas(clientRect, out autoFish, out autoShake);

                        bool keepExistingFish = BoxAutoFinder.IsRectInsideClient(_cfg.FishArea, clientRect) &&
                                                BoxAutoFinder.AreRectsClose(_cfg.FishArea, autoFish, 40, 80);
                        bool updateFish = !keepExistingFish && BoxAutoFinder.DiffersSignificantly(_cfg.FishArea, autoFish, 4);
                        bool keepExistingShake = _cfg.EnableShakeBox &&
                                                 BoxAutoFinder.IsRectInsideClient(_cfg.ShakeArea, clientRect) &&
                                                 BoxAutoFinder.AreRectsClose(_cfg.ShakeArea, autoShake, 60, 120);
                        bool updateShake = _cfg.EnableShakeBox && !keepExistingShake && BoxAutoFinder.DiffersSignificantly(_cfg.ShakeArea, autoShake, 4);

                        if (updateFish || updateShake)
                        {
                            _e.ApplyAndNotifyAutoFoundAreas(
                                updateFish ? autoFish : null,
                                updateShake ? autoShake : null,
                                updateShake,
                                out _cfg);
                        }
                        if (!_cfg.EnableShakeBox) _pendingShakeVisualCheck = false;
                        _e.EmitLog(_cfg.EnableShakeBox
                            ? string.Format("Auto-Find Box (Start): Roblox {0} -> Fish={1}, Shake={2}.", clientRect, _cfg.FishArea, _cfg.ShakeArea)
                            : string.Format("Auto-Find Box (Start): Roblox {0} -> Fish={1} (Shake Box closed).", clientRect, _cfg.FishArea));
                    }
                }
                else if (!_cfg.AutoFindBoxOnStart && !_didStartupWindowLock)
                {
                    _didStartupWindowLock = true;
                    _pendingFishVisualSnap = false;
                    _pendingShakeVisualCheck = false;
                }
            }

            private bool ZoomInOnce()
            {
                // Optional one-time Auto Zoom In on start (ONLY after verifying Roblox focus!)
                if (_cfg.AutoZoomIn && !_didStartupZoom)
                {
                    IntPtr zoomHwnd = _e.EnsureRobloxFocusedForInput();
                    if (zoomHwnd != IntPtr.Zero)
                    {
                        _activeRobloxHwnd = zoomHwnd;
                        _didStartupZoom = true;
                        _e.PerformAutoZoomIn(_cfg.AutoZoomOutSteps);
                        _e.EmitLog(string.Format("Auto Zoom-In applied (hold I -> tap O x{0}, {0} step before FPP).", _cfg.AutoZoomOutSteps));
                        _nextCastActionSec = _e._io.Now + 0.25;
                        return true;
                    }
                }
                return false;
            }

            private bool WaitForRoblox()
            {
                if (_activeRobloxHwnd != IntPtr.Zero && !_e._io.IsWindow(_activeRobloxHwnd)) LookForReopenedRoblox();
                if (_activeRobloxHwnd != IntPtr.Zero && !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd))
                {
                    _e.ReleaseMouseIfHeld();
                    if (!_waitingForFocus)
                    {
                        _barGoneStartSec = 0.0;
                        _barGoneFrames = 0;
                        _e._tracker.ResetCatchState();
                        _livenessGuard.Reset();
                        _halibutGimmick.Reset();
                        _stellarZodiac.Reset();
                        _lastGimmickStatus = "";
                        _lastHalibutHarpoonX = double.NaN;
                        _navModeEntered = false;
                        _consecutiveDetectFrames = 0;
                        _e._state = MacroState.Idle;
                        _waitingForFocus = true;
                        _e.EmitLog(_robloxClosed
                            ? "Paused: Roblox was closed. Open Fisch again and the macro goes on by itself."
                            : "Paused: Roblox lost focus. Return to the Roblox window to resume.");
                        _e.PublishTelemetry(_robloxClosed ? "Paused — Roblox was closed" : "Paused — click Roblox window to resume", null, null, _emaFps, 0);
                    }
                    _e._io.Sleep(100);
                    return true;
                }
                if (_reopenedRoblox && !ReopenedGameIsReady())
                {
                    _e._io.Sleep(250);
                    return true;
                }
                if (_waitingForFocus)
                {
                    _waitingForFocus = false;
                    _nextCastActionSec = _nowSec + 0.30;
                }
                return false;
            }

            private void LookForReopenedRoblox()
            {
                IntPtr found = _e.ResolveRobloxHwndQuiet();
                if (!_robloxClosed)
                {
                    _robloxClosed = true;
                    _otherRoblox = found; // was already open next to Fisch, so it is another account or game
                }
                if (found == IntPtr.Zero || found == _otherRoblox) return;
                _activeRobloxHwnd = found;
                _robloxClosed = false;
                _reopenedRoblox = true;
                _gameSinceSec = -1.0;
                _e.EmitLog("Roblox was opened again. Waiting until the game is on screen.");
            }

            // The Roblox home page and loading screens are mostly one flat colour (42% in lab pictures, a game at most 16%).
            // A cast there would click whatever is under the cursor, so wait for 10 seconds of real game picture.
            private bool ReopenedGameIsReady()
            {
                ScreenRect client;
                byte[] buf;
                int stride, bpp;
                bool inGame = _e._io.GetClientScreenRect(_activeRobloxHwnd, out client) &&
                    _autoFindCapture.Capture(client.X, client.Y, client.Width, client.Height, out buf, out stride, out bpp) &&
                    LargestColorShare(buf, client.Width, client.Height, stride, bpp) < 0.28;
                if (!inGame) { _gameSinceSec = -1.0; return false; }
                if (_gameSinceSec < 0.0) _gameSinceSec = _nowSec;
                if (_nowSec - _gameSinceSec < 10.0) return false;

                // A new window can have another place and size, and a new character another camera.
                _reopenedRoblox = false;
                _didStartupWindowLock = false;
                _didStartupZoom = false;
                _pendingFishVisualSnap = true;
                _pendingShakeVisualCheck = true;
                _lastFishAutoCandidate = null;
                _lastReadClientSec = double.NegativeInfinity;
                _castBaselineLuma = -1.0;
                _consecutiveFailedCasts = 0;
                _lastSafeguardRecoveredAtFailCount = 0;
                _hotbar.Forget();
                _castsNotTaken = 0;
                _fightEndedSec = 0.0;
                _e.EmitLog("The game is on screen again. Fishing goes on.");
                return true;
            }

            private void ReadBar()
            {
                // 1. Zero-allocation FastScreenCapture of Fish Area (~0.5-1.5ms vs ~12ms CopyFromScreen!)
                // Keep full active-fishing fallback strictly reserved for MacroState.Fishing; during Shaking,
                // confirmed screen dimming only grants gentle dim-boost while preserving strict cold-start guards!
                // A fight that surely runs (hotbar gone) but was not recognised is also read like one: enemies can tint or darken the bar.
                _allowFallback = (_e._state == MacroState.Fishing) || UnseenFightIsOn();
                bool shakingDimmed = (_e._state == MacroState.Shaking && _screenDimmedDetected);
                _frame = null;
                byte[] fishBuf;
                int fishStride, fishBpp;
                // Default UI is read from a wider area, because Fisch tilts and shakes the bar out of the Fish Box.
                ScreenRect readRect = _cfg.FishArea;
                if (_rod != null && !_rod.HasCustomUi)
                {
                    if (_nowSec - _lastReadClientSec >= 0.5)
                    {
                        _lastReadClientSec = _nowSec;
                        if (_activeRobloxHwnd == IntPtr.Zero || !_e._io.GetClientScreenRect(_activeRobloxHwnd, out _readClient)) _readClient = null;
                    }
                    readRect = FishingTracker.ComputeMovingBarRect(_cfg.FishArea, _readClient);
                }
                if (_fastFishCapture.Capture(readRect.X, readRect.Y, readRect.Width, readRect.Height,
                    out fishBuf, out fishStride, out fishBpp))
                {
                    _frame = _e._tracker.AnalyzeFishRegion(fishBuf, readRect, _cfg.FishArea,
                        fishStride, fishBpp, _rod, _e._isHoldingClick, _nowSec, _allowFallback,
                        _cfg.GlobalToleranceBoost, _cfg.GlobalEnhancedTracking, shakingDimmed);

                    // Stellarwave Melody: refine TargetLineX using the clean floating white '♪' note head
                    // directly above FishArea (completely immune to center piano keys & Zodiac icons on the bar!).
                    if (_frame != null && _frame.BoxFound && StellarwaveZodiacSolver.IsStellarwaveRod(_rod))
                    {
                        var noteRect = StellarwaveZodiacSolver.ComputeNoteScanRect(_cfg.FishArea);
                        byte[] nBuf; int nStride, nBpp;
                        if (noteRect.IsValid && _noteCapture.Capture(noteRect.X, noteRect.Y, noteRect.Width, noteRect.Height,
                            out nBuf, out nStride, out nBpp))
                        {
                            double noteX; int notePx;
                            double pref = _frame.TargetFound ? _frame.TargetLineX : -1.0;
                            if (StellarwaveZodiacSolver.DetectWhiteNoteTargetX(nBuf, noteRect.Width, noteRect.Height,
                                nStride, nBpp, pref, out noteX, out notePx))
                            {
                                _e._tracker.ApplyExternalTargetHint(_frame, noteX, notePx, _nowSec, _allowFallback);
                            }
                        }
                    }
                }
            }

            private bool UnseenFightIsOn()
            {
                if (_e._state != MacroState.Shaking || !_castTaken || _nowSec - _shakeStartSec < 0.4)
                {
                    _unseenFightSec = -1.0;
                    return false;
                }
                if (_nowSec - _lastUnseenLookSec >= 0.1)
                {
                    _lastUnseenLookSec = _nowSec;
                    if (LookAtHotbar() != HotbarState.Gone) _unseenFightSec = -1.0;
                    else if (_unseenFightSec < 0.0) _unseenFightSec = _nowSec;
                }
                return _unseenFightSec >= 0.0 && _nowSec - _unseenFightSec >= 0.7; // normally the bar is there after 0.3 s
            }

            private void JudgeDetection()
            {
                _minigameDetected = FishingTracker.IsUsable(_frame, _cfg);
                if (_e._state == MacroState.Fishing || !_minigameDetected) _customBarCheck.Reset();
                else if (_rod != null && _rod.HasCustomUi && !IsRealCustomBar()) _minigameDetected = false;
                if (_suppressStaticUntilSec > 0.0)
                {
                    if (_nowSec >= _suppressStaticUntilSec)
                    {
                        _suppressStaticUntilSec = 0.0;
                        _suppressedClearFrames = 0;
                    }
                    else if (!_minigameDetected)
                    {
                        _suppressedClearFrames++;
                        if (_suppressedClearFrames >= 3)
                        {
                            _suppressStaticUntilSec = 0.0;
                            _suppressedClearFrames = 0;
                        }
                    }
                    else
                    {
                        _suppressedClearFrames = 0;
                        bool sameStaticSpot = Math.Abs(_frame.BoxCenterX - _suppressedStaticBoxX) <= 10.0 &&
                            Math.Abs(_frame.TargetLineX - _suppressedStaticTargetX) <= 10.0;
                        if (sameStaticSpot)
                            _minigameDetected = false;
                        else
                            _suppressStaticUntilSec = 0.0;
                    }
                }
                if (_waitForClearBar)
                {
                    _clearBarFrames = _minigameDetected ? 0 : _clearBarFrames + 1;
                    if (_clearBarFrames >= 3) _waitForClearBar = false;
                }

                if (_minigameDetected) _consecutiveDetectFrames++;
                else _consecutiveDetectFrames = 0;
            }

            private bool IsRealCustomBar()
            {
                var around = CustomBarCheck.ComputeAroundRect(_cfg.FishArea);
                byte[] buf;
                int stride, bpp;
                if (!_noteCapture.Capture(around.X, around.Y, around.Width, around.Height, out buf, out stride, out bpp)) return true;
                bool progressSeen = ReadProgressNow() >= 0.0;
                return _customBarCheck.IsRealBar(_frame, buf, stride, bpp, around, _cfg.FishArea, progressSeen);
            }

            private double ReadProgressNow()
            {
                IntPtr hwnd = _activeRobloxHwnd != IntPtr.Zero ? _activeRobloxHwnd : _e.ResolveRobloxHwndQuiet();
                return hwnd == IntPtr.Zero ? -1.0 : _e.ReadCatchProgress(_progressCapture, _cfg.FishArea, hwnd);
            }

            private void SnapBoxToBar()
            {
                // Stage 2 Auto-Find Box (Visual): save the box once the bar stands still at the same place in two scans.
                // It slides in and shakes at the start of a fight, so the first sight of it is not its place.
                // Custom UI rods are only scanned while the catch progress bar is visible, because their colours also match bait text.
                if (_cfg.AutoFindBoxOnStart && _pendingFishVisualSnap && _e._state != MacroState.Casting &&
                    ((_rod != null && !_rod.HasCustomUi) || (_e._state == MacroState.Fishing && _sampledProgress)) &&
                    (_nowSec - _lastFishAutoFindSec) >= 0.16)
                {
                    _lastFishAutoFindSec = _nowSec;
                    IntPtr afHwnd = _activeRobloxHwnd != IntPtr.Zero ? _activeRobloxHwnd : _e.ResolveRobloxHwndQuiet();
                    ScreenRect clientRect;
                    if (afHwnd != IntPtr.Zero && _e._io.GetClientScreenRect(afHwnd, out clientRect))
                    {
                        var searchRect = BoxAutoFinder.ComputeFishSearchRect(clientRect);
                        byte[] sBuf; int sStride, sBpp;
                        ScreenRect cand = null;
                        bool seen = searchRect.IsValid && _autoFindCapture.Capture(searchRect.X, searchRect.Y, searchRect.Width, searchRect.Height,
                                out sBuf, out sStride, out sBpp) &&
                            BoxAutoFinder.TryFindFishBarInBuffer(sBuf, searchRect.Width, searchRect.Height, sStride, sBpp,
                                searchRect, clientRect, _rod, _cfg, _autoFindTracker, out cand);
                        if (seen && _lastFishAutoCandidate != null && BoxAutoFinder.AreRectsClose(_lastFishAutoCandidate, cand, 2, 6))
                        {
                            _pendingFishVisualSnap = false;
                            _lastFishAutoCandidate = null;
                            if (BoxAutoFinder.DiffersSignificantly(_cfg.FishArea, cand, 4))
                            {
                                bool movedSideways = Math.Abs(_cfg.FishArea.X - cand.X) >= 4 || Math.Abs(_cfg.FishArea.Width - cand.Width) >= 8;
                                _e.ApplyAndNotifyAutoFoundAreas(cand, null, false, out _cfg);
                                if (movedSideways) _e._tracker.ResetCatchState();
                                _e.EmitLog("Auto-Find Box (Visual): detected & saved Fish Bar at " + cand + ".");
                            }
                            else
                            {
                                _e.EmitLog("Auto-Find Box (Visual): locked Fish Bar at " + _cfg.FishArea + ".");
                            }
                        }
                        else
                        {
                            _lastFishAutoCandidate = seen ? cand : null;
                        }
                    }
                }
            }

            private void StartFightWhenSeen()
            {
                // Require 2 consecutive frames (~22ms at 90 FPS) before entering FISHING so 1-frame popup flashes never false-trigger!
                // Never interrupt an active Cast hold — let the rod cast finish releasing cleanly first!
                if (!_waitForClearBar && _e._state != MacroState.Fishing && _e._state != MacroState.Casting &&
                    _consecutiveDetectFrames >= 2)
                {
                    if (LookAtHotbar() == HotbarState.Shown) return; // no fight: the old bar is sliding away, or it is something else
                    IntPtr fishHwnd = _e.EnsureRobloxFocusedForInput();
                    if (fishHwnd != IntPtr.Zero)
                    {
                        _activeRobloxHwnd = fishHwnd;
                        _e.ReleaseMouseIfHeld();
                        if (_navModeEntered)
                        {
                            // Close Roblox UI Navigation + 30ms settle so it cannot swallow mouse holds!
                            _e._io.TapKey(NativeMethods.CharToNavVk(_cfg.NavigationKey), 15);
                            _navModeEntered = false;
                            _e._io.Sleep(30);
                        }
                        _e._state = MacroState.Fishing;
                        _e._tracker.ResetCatchState();
                        _livenessGuard.Reset();
                        _halibutGimmick.Reset();
                        _stellarZodiac.Reset();
                        _lastGimmickScanSec = double.NegativeInfinity;
                        _lastGimmickStatus = "";
                        _lastHalibutHarpoonX = double.NaN;
                        _targetLostStartSec = 0.0;
                        _barGoneStartSec = 0.0;
                        _barGoneFrames = 0;
                        _fishingStartSec = _nowSec;
                        _sampledProgress = false;
                        _progressWasFull = false;
                        _lastProgress = -1.0;
                        _lastFishX = _startBarShare = -1.0;
                        _smallestBarShare = 1.0;
                        _hiddenSec = 0.0;
                        _barSharesSeen = 0;
                        _castsNotTaken = 0;
                        _fightEndedSec = 0.0;
                        if (_quickCast) _quickCastsWithoutBite = 0;
                        _screenDimmedDetected = false;
                        _consecutiveDimSamples = 0;
                        _e.EmitLog("Minigame detected -> starting Natural Center-Lock (" + _frame.TrackingMode + ").");
                    }
                }
            }

            private void Fight()
            {
                double catchElapsedNow = _nowSec - _fishingStartSec;

                // Slowed fish (Scylla, Ancient Kraken) take minutes. While the hotbar is gone the fight is real, so do not give up.
                bool timedOut = catchElapsedNow >= _cfg.MaxCatchTimeoutSeconds &&
                    (catchElapsedNow >= Math.Max(600.0, _cfg.MaxCatchTimeoutSeconds) || LookAtHotbar() != HotbarState.Gone);
                if (_minigameDetected && !timedOut) FollowFish(catchElapsedNow);
                else BarNotReadable(timedOut);
            }

            private void FollowFish(double catchElapsedNow)
            {
                _targetLostStartSec = 0.0;
                _barGoneStartSec = 0.0;
                _barGoneFrames = 0;
                _lastFishX = _frame.TargetLineX;
                NoteBarLength(catchElapsedNow);
                if (_nowSec - _lastProgressScanSec >= 0.20)
                {
                    _lastProgressScanSec = _nowSec;
                    double progress = _e.ReadCatchProgress(_progressCapture, _cfg.FishArea, _activeRobloxHwnd);
                    _livenessGuard.NotifyProgress(progress);
                    if (progress >= 0) _lastProgress = progress;
                    if (progress >= 0 && progress < 0.80) _sampledProgress = true;
                    if (_sampledProgress && progress >= 0.93) _progressWasFull = true;
                    else if (progress >= 0 && progress < 0.80) _progressWasFull = false; // an attack can take it down again
                }
                if (_consecutiveFailedCasts > 0 && (_sampledProgress || catchElapsedNow >= 2.0))
                {
                    _consecutiveFailedCasts = 0;
                    _lastSafeguardRecoveredAtFailCount = 0;
                }
                // Rod-specific gimmicks (Halibut Harpoon '!' landing zone & Stellarwave Melody Zodiac Wheel)
                TrackingFrameResult pdFrame = _frame;
                if (_cfg.EnableRodGimmicks)
                {
                    if (HalibutHarpoonGimmick.IsHalibutRod(_rod)) pdFrame = AimHalibutHarpoon();
                    else if (StellarwaveZodiacSolver.IsStellarwaveRod(_rod)) PlayStellarwaveZodiac();
                }

                _pdOut = _e._tracker.ComputePdControl(pdFrame, _rod, _cfg, _dt, _e._isHoldingClick, _nowSec);
                _e._scanMs = (_e._io.Now - _nowSec) * 1000;
                bool robloxLive = _e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd);
                if (robloxLive)
                    _e.SetMouseHold(_pdOut.ShouldHold);
                else
                    _e.ReleaseMouseIfHeld();
                if (robloxLive && _livenessGuard.Update(_frame, _e._isHoldingClick, _nowSec))
                {
                    _e.ReleaseMouseIfHeld();
                    _e._state = MacroState.Idle;
                    _e._tracker.ResetCatchState();
                    _livenessGuard.Reset();
                    _halibutGimmick.Reset();
                    _stellarZodiac.Reset();
                    _lastGimmickStatus = "";
                    _lastHalibutHarpoonX = double.NaN;
                    _consecutiveDetectFrames = 0;
                    _consecutiveFailedCasts++;
                    _targetLostStartSec = 0.0;
                    _barGoneStartSec = 0.0;
                    _barGoneFrames = 0;
                    _suppressedStaticBoxX = _frame.BoxCenterX;
                    _suppressedStaticTargetX = _frame.TargetLineX;
                    _suppressStaticUntilSec = _nowSec + 4.5;
                    _suppressedClearFrames = 0;
                    _nextCastActionSec = _nowSec + DelayAfterFailedCast(0.35);
                    _detail = "Static non-responsive scene -> recasting";
                    _e.EmitLog(string.Format("Static non-responsive scene detected (bar did not move with input) -> exiting Fishing to recast (#{0}).", _consecutiveFailedCasts));
                    _lastUiEmitSec = _nowSec;
                    _e.PublishTelemetry(_detail, _frame, _pdOut, _emaFps, 0);
                }
                else
                {
                    _detail = string.Format("{0} | {1} ({2}ms) | Err={3:+0;-0}px | {4:0.0}s{5}",
                        _pdOut.ModeLabel, _pdOut.ShouldHold ? "HOLD" : "REL",
                        _pdOut.CurrentHoldDwellMs, _pdOut.ErrorPx, catchElapsedNow, _lastGimmickStatus);
                }
            }

            private void NoteBarLength(double catchElapsedNow)
            {
                if (_frame.FrameWidth <= 0) return;
                _barShares[_barSharesSeen++ % _barShares.Length] = _frame.BoxLengthPx / _frame.FrameWidth;
                if (_barSharesSeen < _barShares.Length) return;
                double steady = 0.0; // the longest of the last few looks, so one bad look does not count
                foreach (double share in _barShares) steady = Math.Max(steady, share);
                if (_startBarShare < 0.0 && catchElapsedNow >= 0.8) _startBarShare = steady;
                if (_startBarShare >= 0.0) _smallestBarShare = Math.Min(_smallestBarShare, steady);
            }

            private string FightResult()
            {
                string text = _progressWasFull ? "caught"
                    : _lastProgress >= 0.80 ? "probably caught"
                    : _lastProgress >= 0.0 && _lastProgress <= 0.20 ? "lost"
                    : _lastProgress >= 0.0 ? string.Format("progress was {0:0}% when last read", _lastProgress * 100.0) : "result not read";
                if (_startBarShare > 0.0) text += string.Format(", bar {0:0}% of the track", _startBarShare * 100.0);
                if (_startBarShare > 0.0 && _smallestBarShare < _startBarShare * 0.85) text += string.Format(", smallest {0:0}%", _smallestBarShare * 100.0);
                if (_hiddenSec >= 0.2) text += string.Format(", hidden for {0:0.0}s", _hiddenSec);
                return text;
            }

            private TrackingFrameResult AimHalibutHarpoon()
            {
                TrackingFrameResult pdFrame = _frame;
                if (_nowSec - _lastGimmickScanSec >= 0.035)
                {
                    _lastGimmickScanSec = _nowSec;
                    double expCy;
                    var badgeRect = HalibutHarpoonGimmick.ComputeBadgeScanRect(_cfg.FishArea, out expCy);
                    byte[] gBuf; int gStride, gBpp;
                    if (badgeRect.IsValid && _gimmickCapture.Capture(badgeRect.X, badgeRect.Y, badgeRect.Width, badgeRect.Height,
                        out gBuf, out gStride, out gBpp))
                    {
                        var hRes = _halibutGimmick.Update(gBuf, badgeRect.Width, badgeRect.Height, gStride, gBpp,
                            _cfg.FishArea.Width, expCy, _frame.TargetLineX, _frame.BoxLengthPx, _nowSec);
                        if (_halibutGimmick.HasLock)
                        {
                            _lastHalibutHarpoonX = hRes.HarpoonLocalX;
                            _lastGimmickStatus = hRes.ActiveOffset
                                ? string.Format(" | !Harpoon {0:+0;-0}px", hRes.ShiftPx)
                                : " | !Harpoon LOCK";
                        }
                        else
                        {
                            _lastHalibutHarpoonX = double.NaN;
                            _lastGimmickStatus = "";
                        }
                    }
                }
                if (!double.IsNaN(_lastHalibutHarpoonX))
                {
                    // Re-clamp against live fishX + true stationary harpoonX every frame so fish retention is ALWAYS guaranteed!
                    double liveTarget = HalibutHarpoonGimmick.ComputeDualCoverTargetX(
                        _frame.TargetLineX, _frame.BoxLengthPx, _lastHalibutHarpoonX, _frame.FrameWidth);
                    if (Math.Abs(liveTarget - _frame.TargetLineX) >= 2.0)
                        pdFrame = CloneFrameWithTargetX(_frame, liveTarget);
                }
                return pdFrame;
            }

            private void PlayStellarwaveZodiac()
            {
                if (_nowSec - _lastGimmickScanSec >= 0.095)
                {
                    _lastGimmickScanSec = _nowSec;
                    int vW = Math.Max(_ignoredScreenW, _cfg.FishArea.X + _cfg.FishArea.Width * 2);
                    int vH = Math.Max(_screenH, _cfg.FishArea.Y + _cfg.FishArea.Height * 4);
                    var zRect = StellarwaveZodiacSolver.ComputeZodiacCaptureRect(_cfg.FishArea, vW, vH);
                    byte[] zBuf; int zStride, zBpp;
                    if (zRect.IsValid && _gimmickCapture.Capture(zRect.X, zRect.Y, zRect.Width, zRect.Height,
                        out zBuf, out zStride, out zBpp))
                    {
                        var zRes = _stellarZodiac.AnalyzeAndDecide(zBuf, zRect.Width, zRect.Height, zStride, zBpp,
                            zRect, _cfg.FishArea, _frame.BoxLeftX, _frame.BoxRightX, _frame.TargetLineX, _nowSec);
                        _lastGimmickStatus = zRes.HasZodiacUi ? (" | " + zRes.StatusNote) : "";

                        bool fishSafeInsideBar = Math.Abs(_frame.TargetLineX - _frame.BoxCenterX) <= Math.Max(24.0, _frame.BoxLengthPx * 0.36);
                        if (zRes.ShouldClick && fishSafeInsideBar &&
                            _e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd) &&
                            _e._io.IsPointOnWindow(_activeRobloxHwnd, zRes.ClickScreenX, zRes.ClickScreenY))
                        {
                            _e.PerformZodiacClick(_activeRobloxHwnd, zRes.ClickScreenX, zRes.ClickScreenY);
                            _stellarZodiac.NotifyClickSent(zRes.NextSignIndex, zRes.ClickSlotIndex, _e._io.Now);
                            _e.EmitLog(string.Format("Stellarwave Zodiac {0}/12 -> Clicked {1} (slot {2}, conf={3:0.00}).",
                                zRes.LitStars, zRes.NextSignName, zRes.ClickSlotIndex + 1, zRes.Confidence));
                        }
                    }
                }
            }

            private void BarNotReadable(bool timedOut)
            {
                if (_targetLostStartSec <= 0.0) _targetLostStartSec = _nowSec;
                double missingFor = _nowSec - _targetLostStartSec;
                bool barStillOnScreen = !timedOut && FishingTracker.IsBarPresent(_frame);
                if (barStillOnScreen)
                {
                    _barGoneStartSec = 0.0;
                    _barGoneFrames = 0;
                }
                else
                {
                    if (_barGoneStartSec <= 0.0) _barGoneStartSec = _nowSec;
                    _barGoneFrames++;
                }
                // On a brief 1-3 frame slash/flash occlusion (<36ms) while the fishing bar is STILL visible,
                // hold current LMB state steady instead of dropping the bar left and losing Perfect Catch!
                // If the bar disappeared (catch finished) or timeout/occlusion >= 36ms, release immediately.
                // The hotbar only comes back when the fight is over. Until then an effect is hiding the bar: keep it about
                // where it is with short holds, and above all do not cast into the running fight.
                HotbarState hotbar = timedOut ? HotbarState.Unknown : LookAtHotbar();
                bool fightGoesOn = hotbar == HotbarState.Gone && missingFor < LongestUnreadable;
                if (fightGoesOn && _e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd) && _frame != null && _frame.BoxFound && !_frame.TargetFound && _lastFishX >= 0.0)
                {
                    // Only the fish marker is hidden: stay where the fish was.
                    var guess = CloneFrameWithTargetX(_frame, _lastFishX);
                    guess.TargetFound = true;
                    _pdOut = _e._tracker.ComputePdControl(guess, _rod, _cfg, _dt, _e._isHoldingClick, _nowSec);
                    _e.SetMouseHold(_pdOut.ShouldHold);
                }
                else if (fightGoesOn && missingFor >= 0.036 && _e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd))
                    _e.SetMouseHold((long)(_nowSec / 0.055) % 2 == 0);
                else if (!barStillOnScreen || missingFor >= 0.036 || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd))
                    _e.ReleaseMouseIfHeld();
                if (fightGoesOn) _hiddenSec += _dt;
                if (_pdOut == null && (!barStillOnScreen || missingFor >= 0.085))
                    _e._tracker.ResetControlMotion();
                // Bar-disappearance drives fast recast: when live bar geometry is completely gone
                // for >= 0.22s (>= 5 consecutive frames), leave Fishing immediately and prepare the next cast!
                double barGoneFor = _barGoneStartSec > 0.0 ? (_nowSec - _barGoneStartSec) : 0.0;
                bool barCleared = !barStillOnScreen && _barGoneFrames >= 5 && barGoneFor >= 0.22;
                bool clearAfterProgress = _progressWasFull && !barStillOnScreen && _barGoneFrames >= 3 && barGoneFor >= 0.14;
                bool hotbarIsBack = hotbar == HotbarState.Shown && _barGoneFrames >= 2;
                if (!fightGoesOn && (timedOut || hotbarIsBack || clearAfterProgress || barCleared || missingFor >= _cfg.TargetLostCooldownSeconds))
                {
                    _e._state = MacroState.Idle;
                    _e._tracker.ResetCatchState();
                    _livenessGuard.Reset();
                    _halibutGimmick.Reset();
                    _stellarZodiac.Reset();
                    _lastGimmickStatus = "";
                    _lastHalibutHarpoonX = double.NaN;
                    _consecutiveDetectFrames = 0;
                    if (timedOut)
                    {
                        _waitForClearBar = true;
                        _clearBarFrames = 0;
                        _nextCastActionSec = _nowSec + _cfg.PostCatchDelaySeconds;
                        _e.EmitLog("Max catch timeout. Waiting for the current minigame to close.");
                    }
                    else
                    {
                        if (_sampledProgress || (_targetLostStartSec - _fishingStartSec) >= 1.5)
                        {
                            _consecutiveFailedCasts = 0;
                            _lastSafeguardRecoveredAtFailCount = 0;
                        }
                        // Overlap post-catch recovery delay from the exact moment the bar vanished (~1s after catch on smooth ping).
                        _nextCastActionSec = Math.Max(_nowSec, _targetLostStartSec + _cfg.PostCatchDelaySeconds);
                        _fightEndedSec = _nowSec;
                        _quickRetrySec = 0.0;
                        _e.EmitLog(string.Format("Bar cleared after {0:0.0}s ({1}) -> preparing next cast.", _targetLostStartSec - _fishingStartSec, FightResult()));
                    }
                    _targetLostStartSec = 0;
                    _barGoneStartSec = 0;
                    _barGoneFrames = 0;
                    _detail = timedOut ? "Waiting for fishing UI to close" : "Bar cleared — preparing next cast";
                    _lastUiEmitSec = _nowSec;
                    _e.PublishTelemetry(_detail, _frame, _pdOut, _emaFps, 0);
                }
                else
                {
                    _detail = fightGoesOn
                        ? string.Format("Bar hidden by an effect ({0:0.0}s), the fight goes on...", missingFor)
                        : barStillOnScreen
                        ? string.Format("Tracking lost ({0:0.0}s / {1:0.0}s)...", missingFor, _cfg.TargetLostCooldownSeconds)
                        : string.Format("Bar clearing ({0:0.00}s)...", barGoneFor);
                }
            }

            // Without a single fish bar, more casts will not help (rod gone, disconnected, wrong place):
            // the first 6 follow at once, then the wait grows to a minute, and after 30 (about 25 minutes) the macro stops.
            private const int MaxFailedCasts = 30;

            // An effect can hide the bar for a while. After this long the hotbar picture is more likely to be out of date.
            private const double LongestUnreadable = 6.0;

            private byte[] ReadHotbarStrip()
            {
                ScreenRect client;
                byte[] buf;
                int stride, bpp;
                if (_activeRobloxHwnd == IntPtr.Zero || !_e._io.GetClientScreenRect(_activeRobloxHwnd, out client)) return null;
                var rect = HotbarWatch.ComputeRect(client);
                if (rect == null || !_hotbarCapture.Capture(rect.X, rect.Y, rect.Width, rect.Height, out buf, out stride, out bpp)) return null;
                return HotbarWatch.Sample(buf, rect.Width, rect.Height, stride, bpp);
            }

            private HotbarState LookAtHotbar()
            {
                return _hotbar.Learned ? _hotbar.Look(ReadHotbarStrip()) : HotbarState.Unknown;
            }

            private bool SkipsShake()
            {
                return _cfg.UltraFastCatch || !_cfg.AutoShake || _cfg.ShakeMode == ShakeMode.NoShake || (_rod != null && _rod.SkipShake);
            }

            // Ultra Fast Catch right after a fight: the game may still be busy, so a cast that it does not take is tried again at once.
            private bool RightAfterFight()
            {
                return _quickCast && _fightEndedSec > 0.0 && _nowSec - _fightEndedSec < 2.0;
            }

            private bool QuickCastIsReady()
            {
                return _cfg.UltraFastCatch && _fightEndedSec > 0.0 && _quickCastsWithoutBite < 3 &&
                    _nowSec >= _quickRetrySec && LookAtHotbar() == HotbarState.Shown;
            }

            // The click was held, but the hotbar never went away: the game did not take the cast.
            private void CastNotTaken()
            {
                _e._io.SendLeftMouse(false);
                _e._isHoldingClick = false;
                _e._state = MacroState.Idle;
                if (RightAfterFight())
                {
                    _quickRetrySec = _nowSec + 0.08; // the character is still busy with the last fish
                    _detail = "Waiting until the rod is ready again...";
                    return;
                }
                _fightEndedSec = 0.0;
                _nextCastActionSec = _nowSec + DelayAfterFailedCast(0.35);
                _detail = "The game did not take the cast -> trying again";
                if (++_castsNotTaken < 2) return; // the first click may only have taken the old line in
                _consecutiveFailedCasts++;
                _e.EmitLog(string.Format("The game did not take the cast (#{0}). Is the rod in the hand, and is no menu open?", _consecutiveFailedCasts));
            }

            private bool PressRodSlot(string why)
            {
                _e.EmitLog(string.Format("Rod Safeguard: pressing Slot {0} {1}", _cfg.RodHotbarSlot, why));
                _e.PerformSafeRodRecovery(_cfg.RodHotbarSlot, _cfg.RefreshRodDelaySeconds, false);
                if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;
                if (_cfg.AutoZoomIn)
                {
                    _e.PerformAutoZoomIn(_cfg.AutoZoomOutSteps);
                    _e.EmitLog(string.Format("Auto Zoom-In re-applied after Rod Safeguard (hold I -> tap O x{0}).", _cfg.AutoZoomOutSteps));
                    if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;
                }
                return true;
            }

            private void NoBite()
            {
                _consecutiveFailedCasts++;
                if (_quickCast && ++_quickCastsWithoutBite == 3)
                    _e.EmitLog("Ultra Fast Catch is off until the next Start: 3 short casts in a row got no bite here. Using the normal cast hold.");
            }

            private double DelayAfterFailedCast(double normal)
            {
                return _consecutiveFailedCasts < 6 ? normal : Math.Min(60.0, 5.0 * Math.Pow(2, Math.Min(10, _consecutiveFailedCasts - 6)));
            }

            private bool PrepareCast()
            {
                if (_consecutiveFailedCasts >= MaxFailedCasts)
                {
                    _e.EmitLog(string.Format("Macro stopped: no fish bar for {0} casts in a row. Check the rod, the connection and the Fish Box, then start again.", _consecutiveFailedCasts));
                    _gaveUp = true;
                    _e._running = false;
                    return false;
                }
                if (_cfg.AutoCast && !_waitForClearBar && !_minigameDetected)
                {
                    bool quick = QuickCastIsReady();
                    if (quick || _nowSec >= _nextCastActionSec)
                    {
                        // Ensure Roblox is focused AND cursor is on an unobstructed Roblox viewport spot!
                        IntPtr robloxHwnd = _e.EnsureRobloxFocusedForInput();
                        if (robloxHwnd == IntPtr.Zero)
                        {
                            _detail = "Focus Roblox & keep center clear of overlay windows to auto-cast.";
                            _nextCastActionSec = _e._io.Now + 0.8;
                        }
                        else
                        {
                            _activeRobloxHwnd = robloxHwnd;

                            // Rod Safeguard (never touches Slot 2). The slot key also puts the rod away, so:
                            //  - hotbar readable: press it only after two casts in a row that the game did not take;
                            //  - hotbar not readable: press it once per RodSafeguardFailedCasts casts without a bite.
                            if (_castsNotTaken >= 2 && _cfg.RodSafeguard != RodSafeguardMode.Off)
                            {
                                _castsNotTaken = 0;
                                if (!PressRodSlot("because the game does not take the casts: the rod is probably not in the hand.")) return false;
                            }
                            else if (_cfg.RodSafeguard == RodSafeguardMode.BeforeEveryCast && !quick)
                            {
                                _e.EmitLog(string.Format("Rod Safeguard: refreshing Slot {0} before cast.", _cfg.RodHotbarSlot));
                                _e.PerformSafeRodRecovery(_cfg.RodHotbarSlot, _cfg.RefreshRodDelaySeconds, true);
                                if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;
                            }
                            else if (_cfg.RodSafeguard == RodSafeguardMode.OnStuckOrNuke && !_castTaken && !_hotbarShownAtCast &&
                                ShouldTriggerStuckRodRecovery(_consecutiveFailedCasts, _cfg.RodSafeguardFailedCasts, _lastSafeguardRecoveredAtFailCount))
                            {
                                _lastSafeguardRecoveredAtFailCount = _consecutiveFailedCasts;
                                if (!PressRodSlot(string.Format("(failed cast #{0}) to recover from Nuke/unequip or stuck cast.", _consecutiveFailedCasts))) return false;
                            }

                            // ONLY send LEFTUP beforehand if LMB is actually down (never send a bogus LEFTUP that can glitch Roblox!)
                            if (_e._isHoldingClick || _e._io.IsLeftMouseDown())
                            {
                                _e._io.SendLeftMouse(false);
                                _e._isHoldingClick = false;
                                _e.SleepInterruptible(60);
                                if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;
                            }

                            // Brief settle after focusing/moving cursor to GUI-free open-water viewport
                            _e.SleepInterruptible(quick ? 5 : 45);
                            if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;

                            _castBaselineLuma = -1.0;
                            _screenDimmedDetected = false;
                            _consecutiveDimSamples = 0;
                            _lastDimDropPct = 0.0;
                            _dimBoostExtraUntilSec = 0.0;

                            // Slightly boost cast hold (+0.15s) on retry so cast reliably charges the Fisch meter
                            // Ultra Fast Catch lets go 0.1 s after the game took the cast; this hold is only its limit.
                            _quickCast = _cfg.UltraFastCatch && _quickCastsWithoutBite < 3;
                            double holdSec = _quickCast ? 0.60 : _consecutiveFailedCasts >= 1
                                ? Math.Min(1.45, _cfg.CastHoldSeconds + 0.15)
                                : _cfg.CastHoldSeconds;

                            byte[] strip = ReadHotbarStrip();
                            _hotbarShownAtCast = _hotbar.Learned && _hotbar.Look(strip) == HotbarState.Shown;
                            _hotbar.CastStarts(strip);
                            _castTaken = _castChecked = _toldUnreadableFight = false;
                            if (!quick || !_hotbarShownAtCast) _fightEndedSec = 0.0;

                            _castMeter.Reset();
                            // Begin continuous cast hold (exact Win32 mouse_event LEFTDOWN path proven in IRUS!)
                            _e._io.SendLeftMouse(true);
                            _e._isHoldingClick = true;
                            _castStartSec = _e._io.Now;
                            _castReleaseAtSec = _castStartSec + holdSec;
                            _e._state = MacroState.Casting;
                            if (!_quickCast) _e.EmitLog(string.Format("Auto-Cast: HOLDING LMB for {0:0.00}s...", holdSec));
                            _detail = string.Format("Casting rod — HOLDING LMB (0.00s / {0:0.00}s)...", holdSec);
                        }
                    }
                    else
                    {
                        _detail = string.Format("Waiting to cast ({0:0.0}s)...", Math.Max(0, _nextCastActionSec - _nowSec));
                    }
                }
                else
                {
                    _detail = _cfg.AutoCast ? "Waiting for the current fishing UI to close" : "Auto-Cast disabled — waiting for fishing bar...";
                }
                return true;
            }

            private void HoldCast()
            {
                if (!_castTaken && _hotbar.ChangedInCast(ReadHotbarStrip()))
                {
                    _castTaken = true;
                    if (_quickCast) _castReleaseAtSec = _nowSec + 0.10;
                }
                if (!_castTaken && _hotbarShownAtCast && _nowSec - _castStartSec >= (RightAfterFight() ? 0.25 : 0.45))
                {
                    CastNotTaken();
                    return;
                }
                bool meterReady = !_quickCast && _cfg.CastHoldSeconds >= 0.85 && _nowSec - _castStartSec >= 0.25 &&
                    _nowSec < _castReleaseAtSec && _e.ReadCastMeter(_castMeterCapture, _castMeter, _activeRobloxHwnd);
                if (meterReady || _nowSec >= _castReleaseAtSec)
                {
                    // Clean cast release!
                    _e._io.SendLeftMouse(false);
                    _e._isHoldingClick = false;
                    _e._state = MacroState.Shaking;
                    _suppressStaticUntilSec = 0.0;
                    _suppressedClearFrames = 0;
                    _shakeStartSec = _nowSec;
                    _lastLumaSampleSec = _nowSec;
                    // Sample baseline brightness RIGHT after cast release (catch banner is already gone!)
                    _castBaselineLuma = _e.SampleWatchdogLuma(_fastLumaCapture, _e.ResolveWatchdogRect(_cfg, _activeRobloxHwnd));

                    // Real Fisch bobber flight takes ~1.0-1.3s: wait before sending UI Navigation keys so we never hit HUD!
                    double bobberWait = Math.Max(1.05, Math.Min(1.6, _cfg.CastWaitSeconds * 0.55));
                    _nextShakeActionSec = _nowSec + bobberWait;
                    _nextCastActionSec = _nowSec + _cfg.CastWaitSeconds;
                    _navModeEntered = false;
                    _lastShakeX = -1;
                    _lastShakeY = -1;
                    _sameSpotStartSec = 0.0;
                    bool skipShakeNow = SkipsShake();
                    _e.EmitLog(string.Format("Auto-Cast released after {0:0.00}s ({1}).",
                        _nowSec - _castStartSec, _quickCast ? "ultra fast" : meterReady ? "charge meter" : "hold timer"));
                    _detail = skipShakeNow ? "Rod cast -> watching for dim & fish bar..." : "Rod cast -> waiting for bobber to land...";
                }
                else
                {
                    // Keep LMB continuously held for the full holdSec!
                    _detail = string.Format("Casting rod — HOLDING LMB ({0:0.00}s / {1:0.00}s)...",
                        Math.Max(0.0, _nowSec - _castStartSec), Math.Max(0.1, _castReleaseAtSec - _castStartSec));
                }
            }

            private bool WaitForBite()
            {
                double waitElapsed = _nowSec - _shakeStartSec;
                if (!_castChecked && waitElapsed >= 0.30)
                {
                    _castChecked = true;
                    if (_castTaken) _castsNotTaken = 0;
                    _hotbar.CastIsOut(ReadHotbarStrip());
                }

                // Screen-Dimming Watchdog: require 2 consecutive >=12% drops (~0.44s) so passing clouds/snow
                // don't false-arm dimming, and disarm cleanly if brightness recovers back above -6%.
                if (_cfg.EnableScreenDimWatchdog && _castBaselineLuma > 14.0 && (_nowSec - _lastLumaSampleSec) >= 0.22)
                {
                    _lastLumaSampleSec = _nowSec;
                    double curLuma = _e.SampleWatchdogLuma(_fastLumaCapture, _e.ResolveWatchdogRect(_cfg, _activeRobloxHwnd));
                    if (curLuma >= 0.0)
                    {
                        double dropRatio = (_castBaselineLuma - curLuma) / _castBaselineLuma;
                        _lastDimDropPct = dropRatio * 100.0;
                        if (dropRatio >= 0.12)
                        {
                            _consecutiveDimSamples++;
                            if (!_screenDimmedDetected && _consecutiveDimSamples >= 2)
                            {
                                _screenDimmedDetected = true;
                                // Grant one brief 2.5s grace window so the dimmed bar finishes fading in & locks!
                                _dimBoostExtraUntilSec = Math.Max(_shakeStartSec + _cfg.NoBiteRecastTimeoutSeconds, _nowSec + 2.5);
                                _e.EmitLog(string.Format("Screen dimmed (-{0:0}%) -> boosting fish bar detection!", _lastDimDropPct));
                            }
                        }
                        else if (dropRatio < 0.06)
                        {
                            _consecutiveDimSamples = 0;
                            _screenDimmedDetected = false;
                        }
                    }
                }

                // Effective watchdog deadline (default 7.5s; +2.5s brief grace once if screen just dimmed)
                double watchdogLimit = _cfg.NoBiteRecastTimeoutSeconds;
                if (_screenDimmedDetected && _dimBoostExtraUntilSec > 0.0)
                    watchdogLimit = Math.Max(watchdogLimit, _dimBoostExtraUntilSec - _shakeStartSec);

                // No hotbar means that a fight is on although the bar was not recognised. Casting now would lose that fish.
                if (waitElapsed >= watchdogLimit && waitElapsed < watchdogLimit + LongestUnreadable && LookAtHotbar() == HotbarState.Gone)
                {
                    watchdogLimit += LongestUnreadable;
                    if (!_toldUnreadableFight)
                    {
                        _toldUnreadableFight = true;
                        _e.EmitLog("A fight seems to be on, but the bar cannot be read. Waiting before the next cast. Check the Fish Box and the rod's UI setting.");
                    }
                }

                if (SkipsShake()) WaitWithoutShake(waitElapsed, watchdogLimit);
                else if (_cfg.ShakeMode == ShakeMode.Navigation) return ShakeWithKeys(waitElapsed, watchdogLimit);
                else ShakeWithClicks(waitElapsed, watchdogLimit);
                return true;
            }

            private void WaitWithoutShake(double waitElapsed, double watchdogLimit)
            {
                if (waitElapsed >= watchdogLimit)
                {
                    NoBite();
                    _e.EmitLog(string.Format("Watchdog ({0:0.0}s): {1} & no fish bar -> recasting (#{2}).",
                        waitElapsed,
                        _screenDimmedDetected ? "screen dimmed" : "screen not dimmed",
                        _consecutiveFailedCasts));
                    _e._state = MacroState.Idle;
                    _nextCastActionSec = _nowSec + DelayAfterFailedCast(0.30);
                }
                else
                {
                    _detail = string.Format("Auto-Reel watch ({0:0.0}s / {1:0.0}s) | {2}",
                        waitElapsed,
                        watchdogLimit,
                        _screenDimmedDetected
                            ? string.Format("Dimmed -{0:0}% (boosted scan)", Math.Max(0, _lastDimDropPct))
                            : "waiting for dim / fish bar...");
                }
            }

            private bool ShakeWithKeys(double waitElapsed, double watchdogLimit)
            {
                double navLimit = Math.Max(_cfg.NavigationRecastTimeoutSeconds, watchdogLimit);
                if (_nowSec >= _nextShakeActionSec)
                {
                    if (!_navModeEntered)
                    {
                        ushort navVk = NativeMethods.CharToNavVk(_cfg.NavigationKey);
                        _e._io.TapKey(navVk, 25);
                        _e.SleepInterruptible(60);
                        if (!_e._running || !_e._io.IsWindowFocusedAndAlive(_activeRobloxHwnd)) return false;
                        _e._io.TapKey(0x28, 20); // Down arrow to focus Shake button
                        _navModeEntered = true;
                        _nextShakeActionSec = _e._io.Now + _cfg.EnterSpamDelaySeconds;
                        _detail = "Navigation Shake active (" + _cfg.NavigationKey + " + Enter)...";
                    }
                    else
                    {
                        _e._io.TapKey(0x0D, 20); // Enter
                        _nextShakeActionSec = _e._io.Now + _cfg.EnterSpamDelaySeconds;
                        _detail = string.Format("Navigation Shake ({0:0.0}s / {1:0.0}s)...", waitElapsed, navLimit);
                    }
                }
                else if (!_navModeEntered)
                {
                    _detail = string.Format("Waiting for bobber ({0:0.0}s)...", waitElapsed);
                }

                if (waitElapsed >= navLimit)
                {
                    if (_navModeEntered)
                    {
                        _e._io.TapKey(NativeMethods.CharToNavVk(_cfg.NavigationKey), 25);
                        _navModeEntered = false;
                    }
                    NoBite();
                    _e.EmitLog(string.Format("Watchdog / Shake timeout ({0:0.0}s) -> recasting (#{1}).", waitElapsed, _consecutiveFailedCasts));
                    _e._state = MacroState.Idle;
                    _nextCastActionSec = _nowSec + DelayAfterFailedCast(0.35);
                }
                return true;
            }

            private void ShakeWithClicks(double waitElapsed, double watchdogLimit)
            {
                // Click Mode: auto-scaled circle or white cluster detection (with WindowFromPoint safety guard!)
                if (_nowSec >= _nextShakeActionSec)
                {
                    using (var shakeBmp = _e._io.CaptureRegion(_cfg.ShakeArea.X, _cfg.ShakeArea.Y, _cfg.ShakeArea.Width, _cfg.ShakeArea.Height))
                    {
                        var target = FishingTracker.DetectShakeButton(shakeBmp, _cfg.ShakeClickType, _screenH);
                        if (target.Found)
                        {
                            _pendingShakeVisualCheck = false;
                            int sx = _cfg.ShakeArea.X + target.LocalX;
                            int sy = _cfg.ShakeArea.Y + target.LocalY;

                            bool sameSpot = _lastShakeX >= 0 && Math.Abs(sx - _lastShakeX) <= 14 && Math.Abs(sy - _lastShakeY) <= 14;
                            bool allowClick = true;
                            if (sameSpot)
                            {
                                if (_sameSpotStartSec <= 0.0) _sameSpotStartSec = _nowSec;
                                if ((_nowSec - _sameSpotStartSec) * 1000.0 < _cfg.ShakeDuplicateOverrideMs)
                                    allowClick = false;
                                else
                                    _sameSpotStartSec = _nowSec;
                            }
                            else
                            {
                                _sameSpotStartSec = 0.0;
                            }

                            if (allowClick)
                            {
                                if (_e._io.IsPointOnWindow(_activeRobloxHwnd, sx, sy))
                                {
                                    _e.PerformShakeClick(_activeRobloxHwnd, sx, sy, _cfg.ShakeClickCount);
                                    _lastShakeX = sx;
                                    _lastShakeY = sy;
                                    _nextShakeActionSec = _e._io.Now + (_cfg.ShakeClickDelayMs / 1000.0);
                                    _nextCastActionSec = Math.Max(_nextCastActionSec, _e._io.Now + Math.Max(2.5, _cfg.CastWaitSeconds));
                                    _detail = string.Format("Click Shake at ({0},{1}) r~{2}px", sx, sy, target.RadiusPx);
                                }
                                else
                                {
                                    _nextShakeActionSec = _e._io.Now + 0.05;
                                    _detail = "Shake button covered by overlay window — skipped click safely.";
                                }
                            }
                            else
                            {
                                _nextShakeActionSec = _e._io.Now + 0.04;
                                _detail = "Waiting for Shake button to move...";
                            }
                        }
                        else
                        {
                            // Stage 2c Auto-Find Shake Box: if Shake button spawns outside current ShakeArea on first run,
                            // expand & save ShakeArea cleanly inside Roblox's safe zone (only when EnableShakeBox is ON).
                            if (_cfg.AutoFindBoxOnStart && _cfg.EnableShakeBox && _pendingShakeVisualCheck &&
                                (_nowSec - _lastShakeAutoFindSec) >= 0.25)
                            {
                                _lastShakeAutoFindSec = _nowSec;
                                ScreenRect clientRect;
                                if (_e._io.GetClientScreenRect(_activeRobloxHwnd, out clientRect))
                                {
                                    var safeShake = BoxAutoFinder.ComputeShakeSafeSearchRect(clientRect);
                                    if (safeShake.IsValid)
                                    {
                                        using (var safeBmp = _e._io.CaptureRegion(safeShake.X, safeShake.Y, safeShake.Width, safeShake.Height))
                                        {
                                            var safeHit = FishingTracker.DetectShakeButton(safeBmp, _cfg.ShakeClickType, _screenH);
                                            if (safeHit.Found)
                                            {
                                                int hsx = safeShake.X + safeHit.LocalX;
                                                int hsy = safeShake.Y + safeHit.LocalY;
                                                var expanded = BoxAutoFinder.ExpandShakeAreaForHit(_cfg.ShakeArea, clientRect, hsx, hsy);
                                                _pendingShakeVisualCheck = false;
                                                if (BoxAutoFinder.DiffersSignificantly(_cfg.ShakeArea, expanded, 6))
                                                {
                                                    _e.ApplyAndNotifyAutoFoundAreas(null, expanded, true, out _cfg);
                                                    _e.EmitLog("Auto-Find Shake Box: expanded & saved Shake Area to " + expanded + ".");
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                            // Throttle Click-Shake screen scan to 20 Hz when no button is visible (eliminates 90 FPS GDI Bitmap churn!)
                            _nextShakeActionSec = _e._io.Now + 0.05;
                            _detail = string.Format("Scanning Shake / Bar ({0:0.0}s / {1:0.0}s)...", waitElapsed, watchdogLimit);
                        }
                    }
                }

                if (_nowSec >= Math.Max(_nextCastActionSec, _shakeStartSec + watchdogLimit))
                {
                    NoBite();
                    _e.EmitLog(string.Format("Watchdog ({0:0.0}s): no Shake & no fish bar -> recasting (#{1}).", waitElapsed, _consecutiveFailedCasts));
                    _e._state = MacroState.Idle;
                    _nextCastActionSec = _nowSec + DelayAfterFailedCast(0.35);
                }
            }

            private void ShowProgress()
            {
                // 3. Throttled UI telemetry (~12 Hz max — NEVER floods WPF Dispatcher at 120 FPS!)
                if (_nowSec - _lastUiEmitSec >= 0.08)
                {
                    _lastUiEmitSec = _nowSec;
                    double catchElapsed = (_e._state == MacroState.Fishing && _fishingStartSec > 0) ? (_nowSec - _fishingStartSec) : 0.0;
                    _e.PublishTelemetry(_detail, _frame, _pdOut, _emaFps, catchElapsed);
                }
            }

            internal static double LargestColorShare(byte[] buf, int width, int height, int stride, int bpp)
            {
                var counts = new int[32768];
                int total = 0, most = 0;
                for (int y = 8; y < height; y += 16)
                {
                    for (int x = 8; x < width; x += 16)
                    {
                        int i = y * stride + x * bpp;
                        int n = ++counts[(buf[i] >> 3) << 10 | (buf[i + 1] >> 3) << 5 | buf[i + 2] >> 3];
                        if (n > most) most = n;
                        total++;
                    }
                }
                return total == 0 ? 1.0 : (double)most / total;
            }

            private void Pace()
            {
                // 4. Precise frame pacing (GlobalOverrideFps ensures ALL Custom UIs benefit from global TargetFps!)
                int baseFps = Math.Max(15, Math.Min(144, _cfg.TargetFps));
                int rodFps = (_rod != null && _rod.DetectionFps >= 15 && _rod.DetectionFps <= 144) ? _rod.DetectionFps : baseFps;
                int effectiveFps = _cfg.GlobalOverrideFps ? Math.Max(baseFps, rodFps) : rodFps;
                double targetFrameMs = 1000.0 / effectiveFps;
                double elapsedMs = (_e._io.Now - _nowSec) * 1000.0;
                int sleepMs = (int)Math.Floor(targetFrameMs - elapsedMs);
                if (sleepMs > 1) _e._io.Sleep(sleepMs);
            }
        }
    }
}
