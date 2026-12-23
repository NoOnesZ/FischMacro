using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FischMacro
{
    public sealed class TrackingFrameResult
    {
        public int FrameWidth { get; set; }
        public int FrameHeight { get; set; }

        public bool TargetFound { get; set; }
        public double TargetLineX { get; set; }
        public int TargetPixelCount { get; set; }

        public bool BoxFound { get; set; }
        public double BoxLeftX { get; set; }
        public double BoxRightX { get; set; }
        public double BoxCenterX { get; set; }
        public double BoxLengthPx { get; set; }
        public int BoxPixelCount { get; set; }
        public double TrackCoverage { get; set; }
        public string TrackingMode { get; set; } // "ColorCluster", "DualEdgeSpan", "HollowContrast", "ContrastFallback", "OnirifalxGradient", "Astraeus", "None"
    }

    public sealed class PdControlOutput
    {
        public bool ShouldHold { get; set; }
        public double ErrorPx { get; set; }
        public double PTerm { get; set; }
        public int CurrentHoldDwellMs { get; set; }
        public string ModeLabel { get; set; } // "CenterLock", "CenterHover", "BoundaryLeft", "BoundaryRight"
    }

    public sealed class ShakeTargetResult
    {
        public bool Found { get; set; }
        public int LocalX { get; set; }
        public int LocalY { get; set; }
        public int RadiusPx { get; set; }
    }

    /// <summary>
    /// Fast zero-GC LockBits pixel tracker & noise-resistant PD controller.
    /// Fixes all IRUS V6.7.5 flaws:
    ///  1. Largest contiguous horizontal cluster filtering (immune to stray sky/snow/glare pixels)
    ///  2. Multi-color box matching (up to 3 RGB swatches) + Contrast-against-track fallback for animated/gradient Custom UIs
    ///  3. Exponential low-pass derivative filter (eliminates 1px jitter explosion)
    ///  4. Enforced PD Clamp > Deadzone invariant (eliminates permanent Dead Zone SPAM)
    ///  5. Resolution-scaled Shake button detector (works on 720p, 1080p, 1440p, 4K)
    /// </summary>
    public sealed class FishingTracker
    {
        private double _lastControlObservationSec;
        private double _lastError;
        private bool _hasLastError;
        private double _filteredErrorRate;

        private double _lastBoxCenterForVel;
        private bool _hasLastBoxCenterForVel;
        private double _filteredBoxVel;
        private bool _prevHoldForAccel;
        private double _sameHoldStartSec;
        private double _accelVel1;
        private double _accelTime1;
        private double _accelVel2;
        private double _accelTime2;
        private int _accelVelCount;
        private double _estAccelRight;
        private double _estAccelLeft;
        private int _learnedAccelWidth;
        private string _learnedAccelRodName;

        private bool _pendingDwellFlip;
        private bool _pendingDesiredHold;
        private double _pendingRequiredDwellMs;
        private string _pendingModeLabel;

        private double _lastTargetXForVel;
        private bool _hasLastTargetXForVel;
        private double _filteredTargetVel;

        // Reuse column buffers across frames in the 90+ Hz capture loop (zero per-frame GC churn).
        private int[] _astraRed, _astraGreen, _astraBlue;
        private int[] _colTarget, _colTargetTop, _colTargetBot, _colBox, _colBox1, _colBox2, _colTrack, _colVfx, _colStraight;
        private int[] _oniBody, _oniDimBody, _oniLight, _oniDimLight, _oniShade, _oniDimShade;
        private double _estimatedBoxLength;
        private double _lastKnownBoxCenterX;
        private bool _hasKnownBoxCenter;
        private double _lastBoxTimestampSec;

        private double _lastKnownTargetX;
        private bool _hasKnownTarget;
        private double _lastTargetTimestampSec;

        private double _lastSwitchTimestampSec;
        private bool _hasSwitchedOnce;

        // Short temporal anti-teleport glitch filters (immune to 1-3 frame slash bursts & flash artifacts!)
        private int _boxJumpConfirmCount;
        private double _pendingBoxJumpX;
        private int _targetJumpConfirmCount;
        private double _pendingTargetJumpX;
        // Sustained dynamic bar-width adaptation (handles Scylla/Megalodon/Leviathan boss bar shrinks & restores!)
        private double _pendingBoxLength;
        private int _pendingBoxLengthCount;

        private static int[] RentZeroedIntArray(ref int[] buf, int length)
        {
            if (buf == null || buf.Length != length) buf = new int[length];
            else Array.Clear(buf, 0, length);
            return buf;
        }

        public void ResetSession()
        {
            ResetCatchState();
            _estAccelRight = 0.0;
            _estAccelLeft = 0.0;
            _learnedAccelWidth = 0;
            _learnedAccelRodName = null;
        }

        /// <summary>
        /// Resets per-catch geometry, target continuity, and transient motion state while preserving
        /// online learned rod/resolution bar acceleration across catches for instant Frame-1 braking!
        /// </summary>
        public void ResetCatchState()
        {
            ResetControlMotion();
            _estimatedBoxLength = 0.0;
            _lastKnownBoxCenterX = 0.0;
            _hasKnownBoxCenter = false;
            _lastBoxTimestampSec = 0.0;
            _lastKnownTargetX = 0.0;
            _hasKnownTarget = false;
            _lastTargetTimestampSec = 0.0;
            _lastSwitchTimestampSec = 0.0;
            _hasSwitchedOnce = false;
            _boxJumpConfirmCount = 0;
            _pendingBoxJumpX = 0.0;
            _targetJumpConfirmCount = 0;
            _pendingTargetJumpX = 0.0;
            _pendingBoxLength = 0.0;
            _pendingBoxLengthCount = 0;
        }

        private void UpdateEstimatedBoxLength(double observedLen, double emaAlpha = 0.14)
        {
            if (observedLen <= 10.0) return;
            if (_estimatedBoxLength <= 1.0)
            {
                _estimatedBoxLength = observedLen;
                _pendingBoxLength = 0.0;
                _pendingBoxLengthCount = 0;
                return;
            }
            if (Math.Abs(observedLen - _estimatedBoxLength) <= _estimatedBoxLength * 0.35)
            {
                _estimatedBoxLength = _estimatedBoxLength * (1.0 - emaAlpha) + observedLen * emaAlpha;
                _pendingBoxLength = 0.0;
                _pendingBoxLengthCount = 0;
                return;
            }
            // Sustained dynamic boss bar shrink/restore (Scylla -20%, Leviathan -60%, Profane Leviathan -70%):
            // reject 1-2 frame glitches, then snap smoothly once 3 consecutive unclipped frames agree!
            if (_pendingBoxLengthCount > 0 && Math.Abs(observedLen - _pendingBoxLength) <= Math.Max(12.0, _pendingBoxLength * 0.14))
            {
                _pendingBoxLength = _pendingBoxLength * 0.5 + observedLen * 0.5;
                _pendingBoxLengthCount++;
                if (_pendingBoxLengthCount >= 3)
                {
                    _estimatedBoxLength = _pendingBoxLength;
                    _pendingBoxLength = 0.0;
                    _pendingBoxLengthCount = 0;
                }
            }
            else
            {
                _pendingBoxLength = observedLen;
                _pendingBoxLengthCount = 1;
            }
        }

        internal void ResetControlMotion()
        {
            _lastControlObservationSec = 0;
            _hasLastError = false;
            _hasLastBoxCenterForVel = false;
            _sameHoldStartSec = 0.0;
            _accelVelCount = 0;
            _pendingDwellFlip = false;
            _pendingModeLabel = null;
            _hasLastTargetXForVel = false;
            _filteredErrorRate = 0;
            _filteredBoxVel = 0;
            _filteredTargetVel = 0;
        }

        public static bool IsUsable(TrackingFrameResult frame, MacroConfig cfg)
        {
            return frame != null && frame.TargetFound && frame.BoxFound &&
                frame.BoxPixelCount >= cfg.MinBoxPixelsToStart &&
                (frame.TargetPixelCount >= cfg.MinTargetLinePixelsToStart ||
                 frame.TrackingMode == "BoxAnchoredContrast" || frame.TrackingMode == "TrackAnchoredContrast");
        }

        // True only when live bar geometry is actually visible on screen.
        // Immune to dark ocean/night water or held-fish/bait-text shadows matching TrackColor after the minigame closes!
        public static bool IsBarPresent(TrackingFrameResult frame)
        {
            if (frame == null) return false;
            if (frame.BoxFound) return true;
            if (frame.TargetFound && frame.TrackCoverage >= 0.35) return true;
            return false;
        }

        public static bool UsesOnirifalxPalette(RodProfile rod)
        {
            // A saved copy may have any name. Editing the line or gradient opts back into RGB tracking.
            return rod != null && rod.BoxColor1 == 0xB4DEF6 && rod.BoxColor2 == 0x6689B5 &&
                rod.BoxColor3 == 0 && rod.TargetLineColor == 0;
        }

        private bool AcceptTarget(double x, double now, int width, bool active)
        {
            double age = now - _lastTargetTimestampSec;
            if (active && _hasKnownTarget && age >= 0 && age < 0.07 &&
                Math.Abs(x - _lastKnownTargetX) > Math.Max(64, width * (0.13 + age * 1.4)))
            {
                if (_targetJumpConfirmCount == 0 || Math.Abs(x - _pendingTargetJumpX) > Math.Max(30, width * 0.06))
                {
                    _pendingTargetJumpX = x;
                    _targetJumpConfirmCount = 1;
                    return false;
                }
                // A real displacement should not be extrapolated as sustained velocity.
                _filteredTargetVel = 0;
                _hasLastTargetXForVel = _hasLastError = false;
                _filteredErrorRate = 0;
            }
            _targetJumpConfirmCount = 0;
            return true;
        }

        public TrackingFrameResult AnalyzeFishFrame(Bitmap bmp, RodProfile rod, bool isHoldingNow, double nowSec,
            bool allowContrastFallback = true, int globalTolBoost = 0, bool enhancedTracking = true, bool screenDimmed = false)
        {
            var res = new TrackingFrameResult { TrackingMode = "None" };
            if (bmp == null || rod == null) return res;

            int w = bmp.Width;
            int h = bmp.Height;
            res.FrameWidth = w;
            res.FrameHeight = h;
            if (w < 20 || h < 4) return res;

            byte[] buf;
            int stride;
            int bpp;
            if (!CopyBitmapBytes(bmp, out buf, out stride, out bpp)) return res;

            return AnalyzeFishBuffer(buf, w, h, stride, bpp, rod, isHoldingNow, nowSec, allowContrastFallback, globalTolBoost, enhancedTracking, screenDimmed);
        }

        /// <summary>
        /// Capture region around the Fish Box. Fisch shakes, tilts and slides the bar during a fight, so the
        /// thin box alone loses it. Stays inside the Roblox window when that is known.
        /// </summary>
        public static ScreenRect ComputeMovingBarRect(ScreenRect fishArea, ScreenRect clientRect)
        {
            int padX = Math.Max(8, fishArea.Width / 20);
            int padY = Math.Max(12, fishArea.Width / 11);
            int x0 = fishArea.X - padX, y0 = fishArea.Y - padY;
            int x1 = fishArea.X + fishArea.Width + padX, y1 = fishArea.Y + fishArea.Height + padY;
            if (clientRect != null && clientRect.IsValid)
            {
                x0 = Math.Min(fishArea.X, Math.Max(x0, clientRect.X));
                y0 = Math.Min(fishArea.Y, Math.Max(y0, clientRect.Y));
                x1 = Math.Max(fishArea.X + fishArea.Width, Math.Min(x1, clientRect.X + clientRect.Width));
                y1 = Math.Max(fishArea.Y + fishArea.Height, Math.Min(y1, clientRect.Y + clientRect.Height));
            }
            return new ScreenRect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>
        /// Reads the bar from a capture of ComputeMovingBarRect. Positions in the result are relative to fishArea.
        /// </summary>
        public TrackingFrameResult AnalyzeFishRegion(byte[] buf, ScreenRect region, ScreenRect fishArea, int stride, int bpp,
            RodProfile rod, bool isHoldingNow, double nowSec, bool allowContrastFallback,
            int globalTolBoost, bool enhancedTracking, bool screenDimmed)
        {
            int w = fishArea.Width, h = fishArea.Height, offX = fishArea.X - region.X, offY = fishArea.Y - region.Y;
            if (buf == null || offX < 0 || offY < 0 || offX + w > region.Width || offY + h > region.Height ||
                buf.Length < (region.Height - 1) * stride + region.Width * bpp)
                return new TrackingFrameResult { TrackingMode = "None", FrameWidth = w, FrameHeight = h };
            if (_stripBuffer == null || _stripBuffer.Length != w * h * bpp) _stripBuffer = new byte[w * h * bpp];
            for (int y = 0; y < h; y++)
                Buffer.BlockCopy(buf, (offY + y) * stride + offX * bpp, _stripBuffer, y * w * bpp, w * bpp);
            var res = AnalyzeFishBuffer(_stripBuffer, w, h, w * bpp, bpp, rod, isHoldingNow, nowSec, allowContrastFallback,
                globalTolBoost, enhancedTracking, screenDimmed);
            if (rod == null || rod.HasCustomUi || (res.BoxFound && res.TargetFound)) return res;

            BarPose pose;
            if (!BarLocator.TryLocate(buf, region.Width, region.Height, stride, bpp, BarLocator.ThicknessForTrack(w), out pose))
                return res;
            double left = pose.Left - offX, right = pose.Right - offX, center = (left + right) * 0.5;
            if (center < 0 || center > w - 1) return res;
            res.BoxFound = true;
            res.BoxLeftX = Math.Max(0, left);
            res.BoxRightX = Math.Min(w - 1, right);
            res.BoxLengthPx = pose.Right - pose.Left + 1;
            res.BoxCenterX = center;
            res.BoxPixelCount = pose.BrightPixels;
            res.TrackingMode = "MovingBar";
            if (!_hasKnownBoxCenter) UpdateEstimatedBoxLength(res.BoxLengthPx, 0.14);
            _lastKnownBoxCenterX = center;
            _hasKnownBoxCenter = true;
            _lastBoxTimestampSec = nowSec;
            _boxJumpConfirmCount = 0;

            double fish = pose.FishX - offX;
            if (pose.FishFound && fish >= 0 && fish <= w - 1 && AcceptTarget(fish, nowSec, w, allowContrastFallback))
            {
                res.TargetFound = true;
                res.TargetLineX = fish;
                res.TargetPixelCount = pose.FishPixels;
                _lastKnownTargetX = fish;
                _hasKnownTarget = true;
                _lastTargetTimestampSec = nowSec;
                _targetJumpConfirmCount = 0;
            }
            return res;
        }

        private byte[] _stripBuffer;

        public TrackingFrameResult AnalyzeFishBuffer(byte[] buf, int w, int h, int stride, int bpp,
            RodProfile rod, bool isHoldingNow, double nowSec, bool allowContrastFallback = true,
            int globalTolBoost = 0, bool enhancedTracking = true, bool screenDimmed = false)
        {
            var res = new TrackingFrameResult
            {
                FrameWidth = w,
                FrameHeight = h,
                TrackingMode = "None"
            };
            if (buf == null || rod == null || w < 20 || h < 4 || bpp < 3 || stride < w * bpp) return res;
            if (buf.Length < (h - 1) * stride + w * bpp) return res;

            if (UsesAstraeusPalette(rod) && h >= 12 && w >= 100)
            {
                if (AnalyzeAstraeus(buf, stride, bpp, nowSec, allowContrastFallback, res))
                {
                    // Active-fishing only: if Astraeus rails are overridden by a solid Boss/Apex bar mid-fight
                    // (even a 60-85% wide bar leaving only 12-40% track), recover with strict full-height check.
                    if (allowContrastFallback && !res.BoxFound &&
                        (res.TrackCoverage >= 0.12 || (_hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22)))
                    {
                        TryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, false, 0, res);
                    }
                    return res;
                }
            }

            // This palette forms one continuous gradient. Its dark half can match
            // the scenery under the translucent track in the generic color scan.
            if (UsesOnirifalxPalette(rod))
            {
                int blackLimit = Math.Max(12, Math.Min(42, 22 + rod.TargetLineTolerance + (allowContrastFallback ? globalTolBoost : 0)));
                bool rejectedWidthGlitch;
                AnalyzeOnirifalxGradient(buf, stride, bpp, nowSec, allowContrastFallback, res, blackLimit, out rejectedWidthGlitch);
                if (allowContrastFallback && !res.BoxFound && !rejectedWidthGlitch &&
                    (res.TrackCoverage >= 0.12 || (_hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22)))
                {
                    TryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, true, blackLimit, res);
                }
                return res;
            }

            // Dedicated dual-skin detector for Halibut Harpoon (base slate-purple on royal-indigo track
            // AND dark-forest-green/emerald mastery skin, with edge-groove-safe black barbed harpoon target line).
            if (UsesHalibutHarpoonProfile(rod) && h >= 8 && w >= 60)
            {
                if (AnalyzeHalibutHarpoon(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, res))
                    return res;
            }

            // Dedicated detector for Stellarwave Melody (pastel cyan->pink->lavender gradient bar with hollow
            // Zodiac glyph overlay + center piano keys excluded from fish target detection).
            if (UsesStellarwaveProfile(rod) && h >= 8 && w >= 60)
            {
                if (AnalyzeStellarwave(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, res))
                    return res;
            }

            byte tr, tg, tb; RodProfile.SplitRgb(rod.TargetLineColor, out tr, out tg, out tb);
            byte b1r, b1g, b1b; RodProfile.SplitRgb(rod.BoxColor1, out b1r, out b1g, out b1b);
            byte b2r, b2g, b2b; RodProfile.SplitRgb(rod.BoxColor2, out b2r, out b2g, out b2b);
            byte b3r, b3g, b3b; RodProfile.SplitRgb(rod.BoxColor3, out b3r, out b3g, out b3b);
            byte kr, kg, kb; RodProfile.SplitRgb(rod.TrackColor, out kr, out kg, out kb);

            int activeBoost = (allowContrastFallback && globalTolBoost > 0)
                ? Math.Min(18, globalTolBoost)
                : (!allowContrastFallback && screenDimmed && rod.HasCustomUi ? Math.Min(6, Math.Max(4, globalTolBoost / 2)) : 0);
            int tTol = Math.Min(45, Math.Max(0, rod.TargetLineTolerance) + activeBoost);
            int bTol = Math.Min(45, Math.Max(0, rod.BoxColorTolerance) + activeBoost);

            bool useB2 = rod.BoxColor2 > 0;
            bool useB3 = rod.BoxColor3 > 0;
            bool allowDim = rod.AdaptiveDimming;
            // On Default UI, only the slider bar dims off-target; the #434B5B fish line stays constant.
            // Disabling downward dim-scaling on Default UI's dark slate target stops dark fish/rock (38,57,64) from matching!
            bool allowTargetDim = allowDim && rod.HasCustomUi;
            bool hasTrackColor = rod.TrackColor > 0;
            int trackSum = hasTrackColor ? (kr + kg + kb) : 0;
            // Track exclusion guards: prevent dark track background from ever polluting Slider Box OR dark-slate Target Line!
            bool excludeTrackFromBox = hasTrackColor && RodProfile.ColorDistance(rod.TrackColor, rod.BoxColor1) > 34.0;
            bool excludeTrackFromTarget = hasTrackColor && RodProfile.ColorDistance(rod.TrackColor, rod.TargetLineColor) > 24.0;
            bool hasDistinctDualEdges = useB2 && RodProfile.ColorDistance(rod.BoxColor1, rod.BoxColor2) > 45.0;
            // Universal RGB-Segment Gradient Matching for ALL multi-color Custom UIs (Castbound, Masterline, Rainbow Cluster,
            // Chrysalis, Fabulous, Maelstrom, etc.) — guarded so dark hollow interiors (e.g. Astraeus Serenade) NEVER false-match!
            int g12dx = b2r - b1r, g12dy = b2g - b1g, g12dz = b2b - b1b;
            int g12LenSq = g12dx * g12dx + g12dy * g12dy + g12dz * g12dz;
            int g12MidRgb = (((b1r + b2r) / 2) << 16) | (((b1g + b2g) / 2) << 8) | ((b1b + b2b) / 2);
            bool useGrad12 = enhancedTracking && useB2 && g12LenSq >= 28 * 28
                && (!hasTrackColor || RodProfile.ColorDistance(g12MidRgb, rod.TrackColor) > 44.0);
            int g23dx = b3r - b2r, g23dy = b3g - b2g, g23dz = b3b - b2b;
            int g23LenSq = g23dx * g23dx + g23dy * g23dy + g23dz * g23dz;
            int g23MidRgb = (((b2r + b3r) / 2) << 16) | (((b2g + b3g) / 2) << 8) | ((b2b + b3b) / 2);
            bool useGrad23 = enhancedTracking && useB2 && useB3 && g23LenSq >= 28 * 28
                && (!hasTrackColor || RodProfile.ColorDistance(g23MidRgb, rod.TrackColor) > 44.0);

            // Bright solid/gradient bars match dimmed brightness safely down to 0.64x directly in ColorCluster
            // (deeper dimming handled cleanly by FindAdaptiveContrastSliderBox); hollow interiors stay far below trackSum + 52!
            bool b1Bright = excludeTrackFromBox && (b1r + b1g + b1b) >= 360 && (!hasTrackColor || RodProfile.ColorDistance(rod.BoxColor1, rod.TrackColor) > 60.0);
            bool b2Bright = useB2 && excludeTrackFromBox && (b2r + b2g + b2b) >= 360 && (!hasTrackColor || RodProfile.ColorDistance(rod.BoxColor2, rod.TrackColor) > 60.0);
            bool b3Bright = useB3 && excludeTrackFromBox && (b3r + b3g + b3b) >= 360 && (!hasTrackColor || RodProfile.ColorDistance(rod.BoxColor3, rod.TrackColor) > 60.0);
            // If TargetLine color is close to any BoxColor (e.g. Fabulous Rod pastel pink #E8C1D1 vs #FFE3F5),
            // disambiguate pixels so the control bar itself NEVER pollutes TargetLine hits!
            bool targetCloseToBox =
                RodProfile.ColorDistance(rod.TargetLineColor, rod.BoxColor1) < 95.0
                || (useB2 && RodProfile.ColorDistance(rod.TargetLineColor, rod.BoxColor2) < 95.0)
                || (useB3 && RodProfile.ColorDistance(rod.TargetLineColor, rod.BoxColor3) < 95.0);

            // Rod Palette Hue Envelope for universal Foreign-VFX Slash Rejection:
            // If a rod's palette is NOT vivid red/green/blue (e.g. Fabulous Rod or Default UI), vivid foreign-hue
            // slash overlays (Rage/Peppermint RED slashes, Trident/Piercing DARK BLUE slashes, Spooky GREEN slashes)
            // are cleanly masked out BEFORE box/target tracking so slashes NEVER hijack or split the control bar!
            bool rodHasRed, rodHasGreen, rodHasBlue;
            ComputeRodHueEnvelope(rod, out rodHasRed, out rodHasGreen, out rodHasBlue);

            var targetColHits = RentZeroedIntArray(ref _colTarget, w);
            var targetTopHits = RentZeroedIntArray(ref _colTargetTop, w);
            var targetBotHits = RentZeroedIntArray(ref _colTargetBot, w);
            var boxColHits = RentZeroedIntArray(ref _colBox, w);
            var box1ColHits = hasDistinctDualEdges ? RentZeroedIntArray(ref _colBox1, w) : null;
            var box2ColHits = hasDistinctDualEdges ? RentZeroedIntArray(ref _colBox2, w) : null;
            var trackColHits = RentZeroedIntArray(ref _colTrack, w);
            var vfxColHits = RentZeroedIntArray(ref _colVfx, w);
            bool targetNotPurple = (tb <= tr + 10);
            int topBandEnd = Math.Max(2, h / 3);
            int botBandStart = Math.Min(h - 2, (h * 2) / 3);

            int targetTotal = 0;
            int boxTotal = 0;

            for (int y = 0; y < h; y++)
            {
                int rowOff = y * stride;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOff + x * bpp;
                    byte pb = buf[idx];
                    byte pg = buf[idx + 1];
                    byte pr = buf[idx + 2];

                    if (enhancedTracking && IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue))
                    {
                        vfxColHits[x]++;
                        continue;
                    }

                    bool isTrackLike = hasTrackColor && MatchColorAdaptive(pr, pg, pb, kr, kg, kb, 16, allowDim, false, false, 0);
                    if (isTrackLike && !rod.HasCustomUi)
                    {
                        // Default UI track is cool neutral slate (#26282E): reject warm reddish/brownish held fish
                        // or saturated teal water from inflating TrackCoverage / fullTrackCoverage after catching!
                        int pMax = pr > pg ? (pr > pb ? pr : pb) : (pg > pb ? pg : pb);
                        int pMin = pr < pg ? (pr < pb ? pr : pb) : (pg < pb ? pg : pb);
                        if ((pMax - pMin) > 22 || pr > pb + 8) isTrackLike = false;
                    }
                    if (isTrackLike) trackColHits[x]++;

                    bool blockBoxByTrack = excludeTrackFromBox && isTrackLike;
                    bool hitB1 = !blockBoxByTrack && MatchColorAdaptive(pr, pg, pb, b1r, b1g, b1b, bTol, allowDim, true, b1Bright, trackSum);
                    bool hitB2 = useB2 && !blockBoxByTrack && MatchColorAdaptive(pr, pg, pb, b2r, b2g, b2b, bTol, allowDim, true, b2Bright, trackSum);
                    bool hitB3 = useB3 && !blockBoxByTrack && MatchColorAdaptive(pr, pg, pb, b3r, b3g, b3b, bTol, allowDim, true, b3Bright, trackSum);
                    bool hitGrad = false;
                    if (!blockBoxByTrack && !hitB1 && !hitB2 && !hitB3)
                    {
                        if (useGrad12 && MatchColorGradientSegment(pr, pg, pb, b1r, b1g, b1b, g12dx, g12dy, g12dz, g12LenSq, bTol, allowDim, trackSum))
                            hitGrad = true;
                        else if (useGrad23 && MatchColorGradientSegment(pr, pg, pb, b2r, b2g, b2b, g23dx, g23dy, g23dz, g23LenSq, bTol, allowDim, trackSum))
                            hitGrad = true;
                    }
                    bool hitAnyBox = hitB1 || hitB2 || hitB3 || hitGrad;

                    bool isTrackExactForTarget = excludeTrackFromTarget
                        && Math.Abs(pr - kr) <= 10 && Math.Abs(pg - kg) <= 10 && Math.Abs(pb - kb) <= 10;
                    bool isPurpleGlowArtifact = hasDistinctDualEdges && targetNotPurple && (pb > pr + 14);
                    bool hitTarget = !isTrackExactForTarget && !isPurpleGlowArtifact
                        && MatchColorAdaptive(pr, pg, pb, tr, tg, tb, tTol, allowTargetDim, false, false, 0);

                    // Exclusive Target-vs-Box competition when rod colors are close (e.g. pastel pink bar + rose line):
                    // assign ambiguous pixels strictly to whichever swatch is closer in dimmed chromaticity!
                    if (hitAnyBox && hitTarget && targetCloseToBox)
                    {
                        double dTarget = ChromaticityDistance(pr, pg, pb, tr, tg, tb);
                        double dBox = ChromaticityDistance(pr, pg, pb, b1r, b1g, b1b);
                        if (useB2)
                        {
                            double d2 = ChromaticityDistance(pr, pg, pb, b2r, b2g, b2b);
                            if (d2 < dBox) dBox = d2;
                        }
                        if (useB3)
                        {
                            double d3 = ChromaticityDistance(pr, pg, pb, b3r, b3g, b3b);
                            if (d3 < dBox) dBox = d3;
                        }
                        if (dTarget + 3.0 < dBox)
                            hitAnyBox = false;
                        else
                            hitTarget = false;
                    }

                    if (hitAnyBox)
                    {
                        boxColHits[x]++;
                        boxTotal++;
                        if (hasDistinctDualEdges)
                        {
                            if (hitB1) box1ColHits[x]++;
                            if (hitB2) box2ColHits[x]++;
                        }
                    }

                    if (hitTarget)
                    {
                        targetColHits[x]++;
                        targetTotal++;
                        if (y < topBandEnd) targetTopHits[x]++;
                        else if (y >= botBandStart) targetBotHits[x]++;
                    }
                }
            }

            res.TargetPixelCount = targetTotal;
            res.BoxPixelCount = boxTotal;

            // Forgiving vertical column threshold (capped at 5px so tall/padded FishArea boxes NEVER drop thin bars!)
            int minColHeight = Math.Max(2, Math.Min(5, h / 8));

            int trackCols = 0;
            int fullTrackCols = 0;
            int fullTrackMinH = Math.Max(minColHeight, h / 2);
            for (int x = 0; x < w; x++)
            {
                if (trackColHits[x] >= minColHeight) trackCols++;
                if (trackColHits[x] >= fullTrackMinH) fullTrackCols++;
            }
            res.TrackCoverage = w > 0 ? (double)trackCols / w : 0.0;
            double fullTrackCoverage = w > 0 ? (double)fullTrackCols / w : 0.0;

            // 1. SLIDER BOX:
            //    (a) Standard solid-fill ColorCluster (bridges both Target Line AND foreign-VFX slash crossings!)
            //    (b) Dual-Edge Span (works for hollow/dark-interior Custom UIs like Astraeus Serenade where
            //        BoxColor1 is the left border/< chevron and BoxColor2 is the right border/> chevron!)
            int centerGapBridge = Math.Max(18, w / 36);
            int vfxGapBridge = Math.Max(42, w / 16);
            int vfxColThreshold = Math.Max(2, h / 4);
            int runLeft = 0, runRight = 0, runPixels = 0;
            int runLen = 0;
            bool boxFromColor = false;
            bool isDualEdgeBar = false;

            int boxRunMinH = hasDistinctDualEdges ? minColHeight : Math.Max(minColHeight, h / 4);
            if (FindLargestHorizontalRun(boxColHits, boxRunMinH, centerGapBridge, vfxColHits, vfxColThreshold, vfxGapBridge, out runLeft, out runRight, out runPixels))
            {
                int candidateLen = runRight - runLeft + 1;
                // Require genuine bar density AND solid vertical fill (>=34% of strip height) so thin diagonal
                // same-color slashes ('\' / '/') on the track NEVER fake a solid control bar when the real bar is dimmed!
                int minRunPx = (hasTrackColor && res.TrackCoverage < 0.12)
                    ? Math.Max(120, minColHeight * 24)
                    : Math.Max(40, minColHeight * 10);
                int minRunLen = (hasTrackColor && res.TrackCoverage < 0.12) ? 40 : 14;
                double avgColFill = candidateLen > 0 ? (double)runPixels / candidateLen : 0.0;
                double minSolidFill = hasDistinctDualEdges ? (double)minColHeight : Math.Max(4.0, h * 0.34);
                // Default UI always renders inside its translucent dark gray track (#26282E on dark scenes,
                // ~#3A3A3A-#494949 over bright snow/water). Require either direct dark-track hits OR a smooth,
                // dark low-saturation outer UI track so plain white snow / sea foam can NEVER spoof a slider box!
                bool uniformOuter = !rod.HasCustomUi && HasUniformOuterTrack(buf, w, h, stride, bpp, runLeft, runRight, false);
                bool defaultTrackOk = rod.HasCustomUi || !hasTrackColor ||
                    uniformOuter || (candidateLen >= (int)(w * 0.82) && res.TrackCoverage >= 0.03) ||
                    fullTrackCoverage >= 0.20;
                // Solid-bar horizontal continuity guard: a real solid control bar split by the Fish Line has at most
                // 1-2 dark gaps (>=72% solid non-VFX columns), whereas white post-catch/bait text ("You just caught...",
                // "Luminous Larva") has 6-40 alternating letter gaps!
                bool solidContinuityOk = true;
                if (!hasDistinctDualEdges && candidateLen >= 40)
                {
                    int nonVfxCols = 0, nonVfxHitCols = 0, gapRuns = 0;
                    bool inGap = false;
                    for (int x = runLeft; x <= runRight; x++)
                    {
                        if (vfxColHits[x] >= vfxColThreshold) { inGap = false; continue; }
                        nonVfxCols++;
                        if (boxColHits[x] >= boxRunMinH)
                        {
                            nonVfxHitCols++;
                            inGap = false;
                        }
                        else if (!inGap)
                        {
                            gapRuns++;
                            inGap = true;
                        }
                    }
                    if (gapRuns > 3 || (nonVfxCols > 0 && (double)nonVfxHitCols / nonVfxCols < 0.72))
                        solidContinuityOk = false;
                }
                bool interiorOk = rod.HasCustomUi
                    ? (res.TrackCoverage >= 0.15 || hasDistinctDualEdges || HasSmoothUiBoxInterior(buf, w, h, stride, bpp, runLeft, runRight, 34.0))
                    : HasSmoothUiBoxInterior(buf, w, h, stride, bpp, runLeft, runRight, 18.0);
                if (candidateLen >= minRunLen && candidateLen <= (int)(w * 0.94) && runPixels >= minRunPx && avgColFill >= minSolidFill
                    && defaultTrackOk && solidContinuityOk && interiorOk)
                {
                    runLen = candidateLen;
                    res.BoxFound = true;
                    boxFromColor = true;
                    res.BoxLeftX = runLeft;
                    res.BoxRightX = runRight;
                    res.BoxLengthPx = runLen;
                    res.BoxCenterX = (runLeft + runRight) * 0.5;
                    res.BoxPixelCount = runPixels;
                    res.TrackingMode = "ColorCluster";
                }
            }

            if (hasDistinctDualEdges)
            {
                // Vertical border lines on hollow Custom UIs span almost full bar height (>= 45% of h, min 4px)
                int minEdgeH = Math.Max(4, (int)(h * 0.45));
                int b1Min = -1, b1Max = -1, b2Min = -1, b2Max = -1;
                int b1Px = 0, b2Px = 0;
                for (int x = 0; x < w; x++)
                {
                    if (box1ColHits[x] >= minEdgeH)
                    {
                        if (b1Min < 0) b1Min = x;
                        b1Max = x;
                        b1Px += box1ColHits[x];
                    }
                    if (box2ColHits[x] >= minEdgeH)
                    {
                        if (b2Min < 0) b2Min = x;
                        b2Max = x;
                        b2Px += box2ColHits[x];
                    }
                }

                // Fallback: if thin vertical border was slightly dimmed/anti-aliased, accept >= minColHeight
                // Gate each border color independently so a speck never clobbers an already-found opposite border.
                bool needB1 = b1Min < 0;
                bool needB2 = b2Min < 0;
                if (needB1 || needB2)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (needB1 && box1ColHits[x] >= minColHeight)
                        {
                            if (b1Min < 0) b1Min = x;
                            b1Max = x;
                            b1Px += box1ColHits[x];
                        }
                        if (needB2 && box2ColHits[x] >= minColHeight)
                        {
                            if (b2Min < 0) b2Min = x;
                            b2Max = x;
                            b2Px += box2ColHits[x];
                        }
                    }
                }

                if (b1Min >= 0 && b2Min >= 0)
                {
                    int dualLeft = Math.Min(b1Min, b2Min);
                    int dualRight = Math.Max(b1Max, b2Max);
                    int dualLen = dualRight - dualLeft + 1;
                    // Only treat as a hollow Dual-Edge bar when solid ColorCluster only caught a tiny chevron (<75px),
                    // preventing solid multi-color bars (e.g. 200px solid gold+violet) from stretching to stray specks!
                    if (runLen < 75 && dualLen >= 60 && dualLen <= (int)(w * 0.94) && dualLen > runLen * 1.45)
                    {
                        // Snap outward to thin 1-2px bright vertical outer borders if chevron was detected ~25px inside the border
                        dualLeft = SnapToOuterVerticalBorder(buf, w, h, stride, bpp, dualLeft, -1, 34);
                        dualRight = SnapToOuterVerticalBorder(buf, w, h, stride, bpp, dualRight, +1, 34);
                        dualLen = dualRight - dualLeft + 1;

                        res.BoxFound = true;
                        boxFromColor = true;
                        isDualEdgeBar = true;
                        res.BoxLeftX = dualLeft;
                        res.BoxRightX = dualRight;
                        res.BoxLengthPx = dualLen;
                        res.BoxCenterX = (dualLeft + dualRight) * 0.5;
                        res.BoxPixelCount = Math.Max(boxTotal, b1Px + b2Px);
                        res.TrackingMode = "DualEdgeSpan";
                    }
                }
                else if (runLen < 75 && res.TrackCoverage >= (allowContrastFallback ? 0.16 : 0.25) &&
                    _estimatedBoxLength >= 60.0 && (b1Min >= 0 || b2Min >= 0) && runLen < _estimatedBoxLength * 0.45)
                {
                    // Single visible border (other border clipped off-edge or occluded by slash/target line):
                    // infer full box span from learned width, guarded by continuity against stray specks!
                    int snappedLeft = b1Min >= 0 ? SnapToOuterVerticalBorder(buf, w, h, stride, bpp, b1Min, -1, 34) : -1;
                    int snappedRight = b2Max >= 0 ? SnapToOuterVerticalBorder(buf, w, h, stride, bpp, b2Max, +1, 34) : -1;
                    int left = snappedLeft >= 0 ? snappedLeft : Math.Max(0, (int)Math.Round(snappedRight - _estimatedBoxLength));
                    int right = snappedLeft >= 0 ? Math.Min(w - 1, (int)Math.Round(snappedLeft + _estimatedBoxLength)) : snappedRight;
                    double candCenter = (left + right) * 0.5;
                    bool continuous = !allowContrastFallback || !_hasKnownBoxCenter || (nowSec - _lastBoxTimestampSec) >= 0.35 ||
                        Math.Abs(candCenter - _lastKnownBoxCenterX) <= Math.Max(110.0, w * 0.18);
                    if (right - left >= 60 && continuous)
                    {
                        res.BoxFound = true;
                        boxFromColor = true;
                        isDualEdgeBar = true;
                        res.BoxLeftX = left;
                        res.BoxRightX = right;
                        res.BoxLengthPx = right - left + 1;
                        res.BoxCenterX = candCenter;
                        res.BoxPixelCount = Math.Max(boxTotal, b1Px + b2Px);
                        res.TrackingMode = "DualEdgeInferred";
                    }
                }
            }
            else if (!res.BoxFound && rod.UseContrastFallback && runLen < 45 && res.TrackCoverage >= 0.30)
            {
                // Same-Color Hollow Dual-Edge fallback: tracks hollow bordered bars whose left & right borders
                // share one color (BoxColor1) with a dark track-colored interior!
                int minEdgeH = Math.Max(4, (int)(h * 0.48));
                int edgeL = -1, edgeR = -1;
                int edgePx = 0;
                for (int x = 0; x < w; x++)
                {
                    if (boxColHits[x] >= minEdgeH)
                    {
                        if (edgeL < 0) edgeL = x;
                        edgeR = x;
                        edgePx += boxColHits[x];
                    }
                }
                if (edgeL >= 0 && edgeR > edgeL)
                {
                    int span = edgeR - edgeL + 1;
                    if (span >= 60 && span <= (int)(w * 0.94))
                    {
                        int innerStart = edgeL + 14;
                        int innerEnd = edgeR - 14;
                        int innerTrackCols = 0;
                        int innerTotal = Math.Max(1, innerEnd - innerStart + 1);
                        if (innerEnd > innerStart)
                        {
                            for (int x = innerStart; x <= innerEnd; x++)
                            {
                                if (trackColHits[x] >= minColHeight) innerTrackCols++;
                            }
                        }
                        if (innerEnd > innerStart && (double)innerTrackCols / innerTotal >= 0.45)
                        {
                            res.BoxFound = true;
                            boxFromColor = true;
                            isDualEdgeBar = true;
                            res.BoxLeftX = edgeL;
                            res.BoxRightX = edgeR;
                            res.BoxLengthPx = span;
                            res.BoxCenterX = (edgeL + edgeR) * 0.5;
                            res.BoxPixelCount = Math.Max(boxTotal, edgePx);
                            res.TrackingMode = "HollowDualEdge";
                        }
                    }
                }
            }

            if (res.BoxFound && boxFromColor)
            {
                // Universal Edge-Clipping + Slash-Occluded Outer-Edge Compensation + 1-Frame Anti-Teleport Guard
                double compLeft = res.BoxLeftX;
                double compRight = res.BoxRightX;
                bool clipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking, vfxColHits, vfxColThreshold, ref compLeft, ref compRight);
                if (clipped)
                {
                    res.BoxLeftX = compLeft;
                    res.BoxRightX = compRight;
                    res.BoxCenterX = (compLeft + compRight) * 0.5;
                    res.BoxLengthPx = compRight - compLeft + 1.0;
                }

                bool acceptColorBox = true;
                if (enhancedTracking && allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.12)
                {
                    double jumpPx = Math.Abs(res.BoxCenterX - _lastKnownBoxCenterX);
                    if (jumpPx > Math.Max(110.0, w * 0.18))
                    {
                        if (_boxJumpConfirmCount > 0 && Math.Abs(res.BoxCenterX - _pendingBoxJumpX) <= 40.0)
                            _boxJumpConfirmCount++;
                        else
                        {
                            _boxJumpConfirmCount = 1;
                            _pendingBoxJumpX = res.BoxCenterX;
                        }
                        if (_boxJumpConfirmCount < 2)
                        {
                            acceptColorBox = false;
                            res.BoxFound = false;
                            boxFromColor = false;
                        }
                    }
                    else
                    {
                        _boxJumpConfirmCount = 0;
                    }
                }

                if (acceptColorBox)
                {
                    if (!clipped)
                        UpdateEstimatedBoxLength(res.BoxLengthPx, 0.14);
                    _lastKnownBoxCenterX = res.BoxCenterX;
                    _hasKnownBoxCenter = true;
                    _lastBoxTimestampSec = nowSec;
                    _boxJumpConfirmCount = 0;
                }
            }

            // 1c. SELF-CALIBRATING MEDIAN CONTRAST BOX (runs BEFORE TargetLine!):
            //     Preserves exact v1.0.11 IDLE strictness (zero background / caught-fish false-locks before Auto-Cast!) while
            //     upgrading active FISHING for off-target dimming, wide high-Control rods, boss attacks/tints, and shrinks.
            bool hasRecentKnownBox = allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22;
            bool dimDefaultStart = !allowContrastFallback && !rod.HasCustomUi && hasTrackColor &&
                fullTrackCoverage >= 0.28 && targetTotal >= h / 2 && rod.AdaptiveDimming;
            bool dimCustomStart = !allowContrastFallback && screenDimmed && rod.HasCustomUi && hasTrackColor &&
                fullTrackCoverage >= 0.30 && rod.AdaptiveDimming;
            bool canRunContrastBox = !res.BoxFound && (
                (allowContrastFallback && (rod.UseContrastFallback || (hasTrackColor && res.TrackCoverage >= 0.20) || hasRecentKnownBox))
                || dimDefaultStart || dimCustomStart || (!allowContrastFallback && rod.UseContrastFallback && res.TrackCoverage >= 0.35));
            bool boxFromBossTint = false;
            if (canRunContrastBox)
            {
                bool requireTrackLikeBg = !allowContrastFallback || res.TrackCoverage < 0.30;
                int rodMaxBoxSat = ComputeMaxBoxSaturation(rod);
                int cl = 0, cr = 0;
                bool usedDarkBar = false;
                bool allowWideBarBg = allowContrastFallback &&
                    ((hasRecentKnownBox && _estimatedBoxLength >= w * 0.58) ||
                     (hasTrackColor && res.TrackCoverage >= 0.08 && res.TrackCoverage <= 0.34));
                int minBossSpan = hasRecentKnownBox
                    ? Math.Max(42, (int)Math.Round(_estimatedBoxLength * 0.26))
                    : 48;
                bool requireFullHeightPass1 = !allowContrastFallback || (!rod.HasCustomUi && res.TrackCoverage < 0.20);
                bool strictNeutralBg = !rod.HasCustomUi && res.TrackCoverage < 0.15;
                bool foundContrast = FindAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rod.TrackColor,
                    rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, requireTrackLikeBg, !allowContrastFallback,
                    false, hasRecentKnownBox, requireFullHeightPass1, 48, allowWideBarBg, strictNeutralBg, out cl, out cr, out usedDarkBar);
                // Pass 2 (Boss / Apex Hue-Override Recovery): active-fishing OR verified IDLE Apex cold-start
                // (where neutral #26282E track + target line exist AND the boss bar is cleanly framed inside BOTH outer track sides,
                // never touching the screen edge like caught-fish + cyan ocean water!).
                bool allowBossPass = enhancedTracking && (dimDefaultStart ||
                    (allowContrastFallback && (hasRecentKnownBox || (hasTrackColor && res.TrackCoverage >= 0.20))));
                if (!foundContrast && allowBossPass)
                {
                    if (FindAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rod.TrackColor,
                        rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                        true, hasRecentKnownBox, true, minBossSpan, allowWideBarBg, strictNeutralBg, out cl, out cr, out usedDarkBar))
                    {
                        foundContrast = true;
                        boxFromBossTint = true;
                    }
                }
                if (foundContrast)
                {
                    // A narrow fish just outside a dim bar can be bridged into its end.
                    // Trim only if separated by a real gap of background columns.
                    if (!rod.HasCustomUi && !usedDarkBar && cr - cl > 64)
                    {
                        int l = cl, r = cr;
                        while (l < cl + 16 && l < r && targetColHits[l] >= minColHeight) l++;
                        while (r > cr - 16 && r > l && targetColHits[r] >= minColHeight) r--;
                        if (l > cl && l < r && trackColHits[l] >= minColHeight)
                        {
                            while (l < cl + 32 && l < r && trackColHits[l] >= minColHeight) l++;
                            if (l < cl + 32 && l < r) cl = l;
                        }
                        if (r < cr && r > l && trackColHits[r] >= minColHeight)
                        {
                            while (r > cr - 32 && r > l && trackColHits[r] >= minColHeight) r--;
                            if (r > cr - 32 && r > l) cr = r;
                        }
                    }
                    int len = cr - cl + 1;
                    int minContrastLen = boxFromBossTint
                        ? minBossSpan
                        : (hasRecentKnownBox ? 16 : (allowContrastFallback ? 24 : 40));
                    bool requireBothOuterSides = !usedDarkBar && boxFromBossTint && (!allowContrastFallback || res.TrackCoverage < 0.15);
                    bool idleBossEdgeReject = !allowContrastFallback && boxFromBossTint && (cl <= 8 || cr >= w - 9);
                    bool allowColoredOuter = rod.HasCustomUi;
                    double customTrackMaxLuma = ComputeOuterTrackMaxLuma(rod, allowColoredOuter);
                    bool contrastTrackOk = !idleBossEdgeReject && ((!boxFromBossTint && res.TrackCoverage >= 0.20) ||
                        HasUniformOuterTrack(buf, w, h, stride, bpp, cl, cr, allowColoredOuter, requireBothOuterSides, customTrackMaxLuma));
                    // On Default UI with no direct #26282E track visible (translucent snow or post-catch water),
                    // also reject a dark-bar candidate that shrunk abruptly on non-track gray ground/dock!
                    bool darkBarOnNonTrackOk = !usedDarkBar || res.TrackCoverage >= 0.12 ||
                        (_estimatedBoxLength <= 1.0 || len >= _estimatedBoxLength * 0.65);
                    // Guard against sudden post-catch ocean-slab explosion on low-track frames
                    bool suddenOceanExplosion = boxFromBossTint && hasRecentKnownBox && _estimatedBoxLength > 20.0 &&
                        res.TrackCoverage < 0.12 && len > _estimatedBoxLength * 1.45 && (cl <= 8 || cr >= w - 9);
                    bool contrastInteriorOk = rod.HasCustomUi && !boxFromBossTint
                        ? (res.TrackCoverage >= 0.15 || HasSmoothUiBoxInterior(buf, w, h, stride, bpp, cl, cr, 30.0))
                        : HasSmoothUiBoxInterior(buf, w, h, stride, bpp, cl, cr, 18.0);
                    if (len >= minContrastLen && len <= (int)(w * 0.90) && contrastTrackOk && darkBarOnNonTrackOk && contrastInteriorOk && !suddenOceanExplosion)
                    {
                        double cLeft = cl;
                        double cRight = cr;
                        bool cClipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking,
                            boxFromBossTint ? null : vfxColHits, vfxColThreshold, ref cLeft, ref cRight);
                        double candCenter = (cLeft + cRight) * 0.5;
                        // Anti-teleport guard during active FISHING (after edge/slash compensation!): reject 1-2 frame jumps > 16% width!
                        bool acceptContrastBox = true;
                        if (allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.12)
                        {
                            double jumpPx = Math.Abs(candCenter - _lastKnownBoxCenterX);
                            double maxJump = Math.Max(95.0, w * 0.16);
                            if (jumpPx > maxJump)
                            {
                                if (_boxJumpConfirmCount > 0 && Math.Abs(candCenter - _pendingBoxJumpX) <= 35.0)
                                    _boxJumpConfirmCount++;
                                else
                                {
                                    _boxJumpConfirmCount = 1;
                                    _pendingBoxJumpX = candCenter;
                                }
                                if (_boxJumpConfirmCount < 3)
                                    acceptContrastBox = false;
                            }
                            else
                            {
                                _boxJumpConfirmCount = 0;
                            }
                        }

                        if (acceptContrastBox)
                        {
                            res.BoxFound = true;
                            res.BoxLeftX = cLeft;
                            res.BoxRightX = cRight;
                            res.BoxLengthPx = cRight - cLeft + 1.0;
                            res.BoxCenterX = candCenter;
                            res.BoxPixelCount = Math.Max(res.BoxPixelCount, len * Math.Max(2, h / 4));
                            res.TrackingMode = boxFromBossTint
                                ? "BossTintContrast"
                                : (allowContrastFallback ? "ContrastFallback" : "TrackAnchoredContrast");
                            if (!cClipped)
                                UpdateEstimatedBoxLength(res.BoxLengthPx, 0.30);
                            _lastKnownBoxCenterX = res.BoxCenterX;
                            _hasKnownBoxCenter = true;
                            _lastBoxTimestampSec = nowSec;
                            _boxJumpConfirmCount = 0;
                        }
                    }
                }
                if (!res.BoxFound) boxFromBossTint = false;
            }

            // 1d. DIMMED HOLLOW DUAL-EDGE CONTRAST FALLBACK:
            //     Tracks dimmed (28-63% brightness) hollow bordered bars — BOTH same-color borders AND
            //     two-tone borders (e.g. Astraeus Serenade gold left + violet right) framing a dark track interior!
            //     Only runs when UseContrastFallback is enabled (never on solid Default UI, preventing hotbar borders from faking a hollow bar).
            if (!res.BoxFound && allowContrastFallback && rod.UseContrastFallback && res.TrackCoverage >= 0.25 && hasTrackColor)
            {
                int hl, hr;
                if (FindContrastHollowDualEdge(buf, w, h, stride, bpp, rod.TrackColor, trackColHits, minColHeight,
                    rodHasRed, rodHasGreen, rodHasBlue, hasDistinctDualEdges, rod.BoxColor1, rod.BoxColor2, out hl, out hr))
                {
                    int hLen = hr - hl + 1;
                    res.BoxFound = true;
                    isDualEdgeBar = true;
                    res.BoxLeftX = hl;
                    res.BoxRightX = hr;
                    res.BoxLengthPx = hLen;
                    res.BoxCenterX = (hl + hr) * 0.5;
                    res.BoxPixelCount = Math.Max(res.BoxPixelCount, h * 12);
                    res.TrackingMode = "HollowContrast";
                    _estimatedBoxLength = _estimatedBoxLength <= 1.0 ? hLen : (_estimatedBoxLength * 0.7 + hLen * 0.3);
                    _lastKnownBoxCenterX = res.BoxCenterX;
                    _hasKnownBoxCenter = true;
                    _lastBoxTimestampSec = nowSec;
                    _boxJumpConfirmCount = 0;
                }
            }

            // 2. TARGET LINE:
            //    CRITICAL EMPTY-SCREEN GUARD: A real fish target line CANNOT exist floating on empty water/background
            //    with ZERO slider box AND ZERO track bar (<12% coverage). Suppressing it eliminates phantom target lines
            //    in Live Tracking Monitor and guarantees catch-end detection immediately exits FISHING to Auto-Cast!
            bool barContextExists = res.BoxFound || res.TrackCoverage >= 0.12;
            if (isDualEdgeBar)
            {
                int bl = (int)Math.Round(res.BoxLeftX);
                int br = (int)Math.Round(res.BoxRightX);
                int minEndCap = Math.Max(2, h / 12);
                for (int x = 0; x < w; x++)
                {
                    if (Math.Abs(x - bl) <= 7 || Math.Abs(x - br) <= 7)
                        targetColHits[x] = 0;
                    else if (box1ColHits != null && box2ColHits != null &&
                        ((x > bl && x < bl + 46 && box1ColHits[x] >= 2) || (x < br && x > br - 46 && box2ColHits[x] >= 2)))
                        targetColHits[x] = 0;
                    // Reject middle-only decorative stars/flares: real vertical fish target line spans BOTH top and bottom thirds!
                    else if (targetTopHits != null && targetBotHits != null &&
                        (targetTopHits[x] < minEndCap || targetBotHits[x] < minEndCap))
                        targetColHits[x] = 0;
                }
            }

            double bestTargetX = 0;
            int bestTargetMass = 0;
            // Universal Vertical Straightness + Slash-Split Recovery + Temporal Continuity (ALL Custom UIs!):
            //  Pass 1: Prefer full-height vertical columns hitting BOTH top & bottom thirds (rejects middle-only arrows/stars & diagonal slashes!)
            //  Pass 2: If a slash tilted/split the Fish Line across adjacent columns, sum top+bottom hits across the cluster width
            //  Pass 3: Standard column cluster fallback for thin/cropped bars
            // Real Fisch target lines span full bar height (36/36px on 1080p); text strokes & fish shadows
            // are only 4-8px tall. Require >=42% height when IDLE (and >=30% during active slash occlusion).
            int targetMinH = (!allowContrastFallback && h >= 16)
                ? Math.Max(minColHeight + 2, (int)(h * 0.42))
                : Math.Max(minColHeight, (int)(h * (isDualEdgeBar ? 0.35 : 0.30)));
            bool recentTgt = allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.18;
            double preferTgtX = recentTgt ? _lastKnownTargetX : -1.0;
            bool foundColorTarget = false;

            if (barContextExists)
            {
                if (enhancedTracking && h >= 12)
                {
                    int bandMin = Math.Max(1, h / 10);
                    var straightTarget = RentZeroedIntArray(ref _colStraight, w);
                    for (int x = 0; x < w; x++)
                    {
                        if (targetColHits[x] < targetMinH) continue;
                        bool sameLine = recentTgt && Math.Abs(x - _lastKnownTargetX) <= w * 0.055;
                        if ((targetTopHits[x] >= bandMin && targetBotHits[x] >= bandMin) ||
                            (sameLine && targetColHits[x] >= Math.Max(targetMinH, (int)(h * 0.45))))
                            straightTarget[x] = targetColHits[x];
                    }
                    foundColorTarget = FindBestColumnCluster(straightTarget, targetMinH, 14, out bestTargetX, out bestTargetMass, 26, preferTgtX);

                    // Pass 2: Slash-deformed/tilted Fish Line recovery across adjacent columns
                    if (!foundColorTarget)
                    {
                        int colFloor = Math.Max(2, targetMinH / 2);
                        int bandFloor = Math.Max(2, h / 6);
                        double bestSlashScore = 0;
                        int sx = 0;
                        while (sx < w)
                        {
                            if (targetColHits[sx] < colFloor) { sx++; continue; }
                            int first = sx, hits = 0, upper = 0, lower = 0;
                            double weighted = 0;
                            while (sx < w && targetColHits[sx] >= colFloor)
                            {
                                hits += targetColHits[sx];
                                upper += targetTopHits[sx];
                                lower += targetBotHits[sx];
                                weighted += sx * targetColHits[sx];
                                sx++;
                            }
                            int cw = sx - first;
                            if (cw < 2 || cw > 26 || hits < targetMinH * 2) continue;
                            double cx = weighted / hits;
                            bool closeToLast = recentTgt && Math.Abs(cx - _lastKnownTargetX) <= w * 0.055;
                            if ((upper < bandFloor || lower < bandFloor) && !(closeToLast && hits >= h * 2)) continue;
                            double sc = hits * (closeToLast ? 1.35 : 1.0);
                            if (sc > bestSlashScore)
                            {
                                bestSlashScore = sc;
                                bestTargetX = cx;
                                bestTargetMass = hits;
                                foundColorTarget = true;
                            }
                        }
                    }
                }

                if (!foundColorTarget && (allowContrastFallback || h < 16))
                {
                    foundColorTarget = FindBestColumnCluster(targetColHits, targetMinH, 14, out bestTargetX, out bestTargetMass, 26, preferTgtX);
                }
            }

            if (foundColorTarget && AcceptTarget(bestTargetX, nowSec, w, allowContrastFallback))
            {
                res.TargetFound = true;
                res.TargetLineX = bestTargetX;
                res.TargetPixelCount = bestTargetMass;
                _lastKnownTargetX = bestTargetX;
                _hasKnownTarget = true;
                _lastTargetTimestampSec = nowSec;
                _targetJumpConfirmCount = 0;
            }
            else if (!foundColorTarget && barContextExists)
            {
                // Smart Anchored Contrast Target Line (slash-proof: ignores foreign-VFX pixels & requires BOTH top+bottom half verticality!):
                // Require real track evidence on Default UI AND Custom UI (either >=10-12% TrackCoverage, wide >=78% bar,
                // or a smooth uniform dark/glowing outer track) so post-catch ocean/snow NEVER fabricates a target!
                bool outerTrackOk = res.BoxFound &&
                    HasUniformOuterTrack(buf, w, h, stride, bpp, (int)Math.Round(res.BoxLeftX), (int)Math.Round(res.BoxRightX),
                        rod.HasCustomUi || boxFromBossTint, false, ComputeOuterTrackMaxLuma(rod, rod.HasCustomUi || boxFromBossTint));
                bool customTrackOk = res.TrackCoverage >= 0.10 ||
                    (rod.HasCustomUi && (res.BoxLengthPx >= w * 0.78 || outerTrackOk));
                bool defaultContrastTrackOk = res.TrackCoverage >= 0.12 || outerTrackOk;
                bool boxAnchored = res.BoxFound && res.BoxPixelCount >= 30 &&
                    ((allowContrastFallback && (rod.HasCustomUi ? customTrackOk : defaultContrastTrackOk)) || res.TrackCoverage >= 0.20 || (!rod.HasCustomUi && outerTrackOk));
                bool trackAnchored = res.TrackCoverage >= 0.32 && rod.UseContrastFallback;
                if (boxAnchored || trackAnchored || (allowContrastFallback && rod.UseContrastFallback && customTrackOk))
                {
                    double contrastX;
                    double minContrast = (boxAnchored || trackAnchored) ? ((res.TrackCoverage >= 0.12 || outerTrackOk) ? 20.0 : 26.0) : 38.0;
                    int skipEdge1 = res.BoxFound ? (int)Math.Round(res.BoxLeftX) : -999;
                    int skipEdge2 = res.BoxFound ? (int)Math.Round(res.BoxRightX) : -999;
                    double preferX = (allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.30)
                        ? _lastKnownTargetX : -1.0;
                    // Disable VFX skip ONLY when boxFromBossTint proved the bar itself is vivid foreign-hue;
                    // keep VFX skip strictly enabled on normal/dimmed bars so slashes can NEVER steal TargetLineX!
                    if (FindContrastTargetLine(buf, w, h, stride, bpp, minContrast, skipEdge1, skipEdge2,
                        isDualEdgeBar, box1ColHits, box2ColHits, rodHasRed, rodHasGreen, rodHasBlue, preferX, !boxFromBossTint, out contrastX))
                    {
                        bool acceptTarget = AcceptTarget(contrastX, nowSec, w, allowContrastFallback);
                        if (acceptTarget)
                        {
                            res.TargetFound = true;
                            res.TargetLineX = contrastX;
                            res.TargetPixelCount = Math.Max(res.TargetPixelCount, Math.Max(8, h / 2));
                            if (!boxFromColor && trackAnchored && res.TrackingMode == "None")
                                res.TrackingMode = "TrackAnchoredContrast";
                            else if (boxFromColor && boxAnchored && !isDualEdgeBar)
                                res.TrackingMode = "BoxAnchoredContrast";
                            else if (!isDualEdgeBar && res.TrackingMode == "None")
                                res.TrackingMode = "ContrastFallback";
                            _lastKnownTargetX = contrastX;
                            _hasKnownTarget = true;
                            _lastTargetTimestampSec = nowSec;
                            _targetJumpConfirmCount = 0;
                        }
                    }
                }
            }

            return res;
        }

        internal static bool UsesHalibutHarpoonProfile(RodProfile rod)
        {
            return HalibutHarpoonGimmick.IsHalibutRod(rod);
        }

        internal static bool UsesStellarwaveProfile(RodProfile rod)
        {
            return StellarwaveZodiacSolver.IsStellarwaveRod(rod);
        }

        private bool AnalyzeHalibutHarpoon(byte[] buf, int w, int h, int stride, int bpp,
            RodProfile rod, double nowSec, bool allowContrastFallback, bool enhancedTracking, TrackingFrameResult res)
        {
            int y0 = Math.Max(0, h / 5);
            int y1 = Math.Min(h, Math.Max(y0 + 2, h - Math.Max(1, h / 5)));
            int rows = y1 - y0;
            if (rows < 2) return false;

            var medR = new int[w];
            var medG = new int[w];
            var medB = new int[w];
            var colLum = new double[w];
            var indigoCols = new bool[w];
            var greenBarCols = new bool[w];
            var tmpR = new int[rows];
            var tmpG = new int[rows];
            var tmpB = new int[rows];

            int indigoCount = 0;
            int greenCount = 0;
            var indigoRs = new int[w];
            var indigoGs = new int[w];

            for (int x = 0; x < w; x++)
            {
                double lumSum = 0.0;
                for (int y = 0; y < h; y++)
                {
                    int off = y * stride + x * bpp;
                    lumSum += 0.299 * buf[off + 2] + 0.587 * buf[off + 1] + 0.114 * buf[off];
                }
                colLum[x] = lumSum / h;

                for (int i = 0; i < rows; i++)
                {
                    int off = (y0 + i) * stride + x * bpp;
                    tmpB[i] = buf[off];
                    tmpG[i] = buf[off + 1];
                    tmpR[i] = buf[off + 2];
                }
                Array.Sort(tmpR);
                Array.Sort(tmpG);
                Array.Sort(tmpB);
                int mr = tmpR[rows / 2], mg = tmpG[rows / 2], mb = tmpB[rows / 2];
                medR[x] = mr; medG[x] = mg; medB[x] = mb;

                if (mb > mr + 16 && mb > mg + 8 && mb >= 50)
                {
                    indigoCols[x] = true;
                    indigoRs[indigoCount] = mr;
                    indigoGs[indigoCount] = mg;
                    indigoCount++;
                }
                if (mg >= mb + 3 && mg >= 28 && mr <= 55 && mg <= 125)
                {
                    greenBarCols[x] = true;
                    greenCount++;
                }
            }

            res.TrackCoverage = (double)indigoCount / w;
            bool isEmeraldSkin = greenCount >= Math.Max(22, (int)(w * 0.08)) && indigoCount >= Math.Max(14, (int)(w * 0.08));
            bool isBaseIndigo = !isEmeraldSkin && indigoCount >= Math.Max(30, (int)(w * 0.25));

            if (!isEmeraldSkin && !isBaseIndigo)
            {
                // During active fight with a boss bar override, allow BossTintContrast recovery; otherwise fall through
                if (allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22)
                {
                    TryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, false, 0, res);
                    return res.BoxFound;
                }
                return false;
            }

            var barMask = new bool[w];
            if (isEmeraldSkin)
            {
                for (int x = 0; x < w; x++) barMask[x] = greenBarCols[x];
            }
            else
            {
                Array.Sort(indigoRs, 0, indigoCount);
                Array.Sort(indigoGs, 0, indigoCount);
                int trR = indigoRs[(indigoCount * 22) / 100];
                int trG = indigoGs[(indigoCount * 22) / 100];
                int deltaThresh = allowContrastFallback ? 18 : 24;
                for (int x = 0; x < w; x++)
                {
                    if (indigoCols[x] && ((medR[x] - trR) + (medG[x] - trG)) >= deltaThresh)
                        barMask[x] = true;
                }
            }

            int bridge = Math.Max(16, w / 36);
            int bestL = 0, bestR = 0, bestLen = 0;
            int pos = 0;
            while (pos < w)
            {
                if (!barMask[pos]) { pos++; continue; }
                int s = pos, last = pos, gap = 0;
                while (pos < w)
                {
                    if (barMask[pos]) { last = pos; gap = 0; }
                    else
                    {
                        gap++;
                        if (gap > bridge) break;
                    }
                    pos++;
                }
                int ln = last - s + 1;
                if (ln > bestLen)
                {
                    bestLen = ln; bestL = s; bestR = last;
                }
            }

            if (bestLen >= Math.Max(20, (int)(w * 0.07)) && bestLen <= (int)(w * 0.94))
            {
                double cLeft = bestL, cRight = bestR;
                bool clipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking, null, 0, ref cLeft, ref cRight);
                res.BoxFound = true;
                res.BoxLeftX = cLeft;
                res.BoxRightX = cRight;
                res.BoxLengthPx = Math.Max(1.0, cRight - cLeft + 1.0);
                res.BoxCenterX = (cLeft + cRight) * 0.5;
                res.BoxPixelCount = bestLen * rows;
                res.TrackingMode = isEmeraldSkin ? "HalibutEmerald" : "HalibutIndigo";
                if (!clipped) UpdateEstimatedBoxLength(res.BoxLengthPx, 0.14);
                _lastKnownBoxCenterX = res.BoxCenterX;
                _hasKnownBoxCenter = true;
                _lastBoxTimestampSec = nowSec;
                _boxJumpConfirmCount = 0;
            }
            else if (allowContrastFallback && (res.TrackCoverage >= 0.12 || (_hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22)))
            {
                TryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, false, 0, res);
            }

            if (!res.BoxFound && res.TrackCoverage < 0.20)
                return false;

            // Jet-black barbed harpoon target line:
            // Must be flanked on BOTH sides (+/-7..12px) by genuine brighter track/bar columns (rejects outer black borders!),
            // AND strictly masks out the 2px dark inner vertical edge grooves at [boxLeft+-5] and [boxRight+-5]!
            int edgeMask = Math.Max(5, (int)Math.Round(w * 0.014));
            int flank = Math.Max(7, Math.Min(14, (int)Math.Round(w * 0.016)));
            double preferX = (allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.22) ? _lastKnownTargetX : -1.0;
            double bestScore = 0.0;
            int bestTx = -1;

            for (int x = flank; x < w - flank; x++)
            {
                if (res.BoxFound && (Math.Abs(x - res.BoxLeftX) <= edgeMask || Math.Abs(x - res.BoxRightX) <= edgeMask))
                    continue;
                if (colLum[x] > 38.0) continue;

                double leftLum = Math.Max(colLum[x - flank], colLum[Math.Max(0, x - flank - 2)]);
                double rightLum = Math.Max(colLum[x + flank], colLum[Math.Min(w - 1, x + flank + 2)]);
                double minFlank = Math.Min(leftLum, rightLum);
                double contrast = minFlank - colLum[x];
                if (minFlank < 26.0 || contrast < 16.0) continue;

                double sc = contrast + Math.Max(0.0, 28.0 - colLum[x]) * 0.8;
                if (preferX >= 0.0 && Math.Abs(x - preferX) <= Math.Max(36.0, w * 0.08))
                    sc *= 1.30;
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestTx = x;
                }
            }

            if (bestTx >= 0)
            {
                // Refine to weighted centroid of adjacent dark harpoon shaft columns
                double wx = 0.0, wsum = 0.0;
                int darkPx = 0;
                for (int x = Math.Max(0, bestTx - 4); x <= Math.Min(w - 1, bestTx + 4); x++)
                {
                    if (colLum[x] <= colLum[bestTx] + 18.0 && colLum[x] <= 42.0)
                    {
                        double wt = Math.Max(1.0, 45.0 - colLum[x]);
                        wx += x * wt;
                        wsum += wt;
                        darkPx += h;
                    }
                }
                double tx = wsum > 0.0 ? (wx / wsum) : bestTx;
                if (AcceptTarget(tx, nowSec, w, allowContrastFallback))
                {
                    res.TargetFound = true;
                    res.TargetLineX = tx;
                    res.TargetPixelCount = Math.Max(Math.Max(8, h), darkPx / 2);
                    _lastKnownTargetX = tx;
                    _hasKnownTarget = true;
                    _lastTargetTimestampSec = nowSec;
                    _targetJumpConfirmCount = 0;
                }
            }

            return res.BoxFound || res.TargetFound;
        }

        private bool AnalyzeStellarwave(byte[] buf, int w, int h, int stride, int bpp,
            RodProfile rod, double nowSec, bool allowContrastFallback, bool enhancedTracking, TrackingFrameResult res)
        {
            int y0 = Math.Max(1, h / 5);
            int y1 = Math.Min(h - 1, Math.Max(y0 + 2, h - Math.Max(1, h / 5)));
            int rows = y1 - y0;
            if (rows < 2) return false;

            var colP75 = new double[w];
            var colSat = new int[w];
            var colVals = new double[rows];
            int darkTrackCols = 0;
            int pastelBarCols = 0;

            for (int x = 0; x < w; x++)
            {
                int satSum = 0;
                for (int i = 0; i < rows; i++)
                {
                    int off = (y0 + i) * stride + x * bpp;
                    int pb = buf[off], pg = buf[off + 1], pr = buf[off + 2];
                    colVals[i] = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                    int mx = pr > pg ? (pr > pb ? pr : pb) : (pg > pb ? pg : pb);
                    int mn = pr < pg ? (pr < pb ? pr : pb) : (pg < pb ? pg : pb);
                    satSum += (mx - mn);
                }
                Array.Sort(colVals);
                double p75 = colVals[(rows * 75) / 100];
                colP75[x] = p75;
                colSat[x] = satSum / rows;

                // Night vignette plum-black track (#160918) or daylight dark plum (#30262E)
                if (p75 <= 68.0 && colSat[x] <= 38) darkTrackCols++;
                // Pastel cyan -> pink -> lavender bar (luma 84..235, blue/pink tinted)
                if (p75 >= 82.0 && p75 <= 242.0) pastelBarCols++;
            }

            res.TrackCoverage = (double)darkTrackCols / w;
            if (pastelBarCols < Math.Max(24, (int)(w * 0.12)) && res.TrackCoverage < 0.20)
                return false;

            // Longest contiguous bright pastel bar run bridging <= 4.5% width hollow Zodiac glyph & piano gaps
            int bridge = Math.Max(14, (int)Math.Round(w * 0.045));
            double barThresh = allowContrastFallback ? 76.0 : 82.0;
            int bestL = 0, bestR = 0, bestLen = 0;
            int pos = 0;
            while (pos < w)
            {
                if (colP75[pos] <= barThresh) { pos++; continue; }
                int s = pos, last = pos, gap = 0;
                while (pos < w)
                {
                    if (colP75[pos] > barThresh) { last = pos; gap = 0; }
                    else
                    {
                        gap++;
                        if (gap > bridge) break;
                    }
                    pos++;
                }
                int ln = last - s + 1;
                if (ln > bestLen)
                {
                    bestLen = ln; bestL = s; bestR = last;
                }
            }

            // Require dark track presence OR wide bar (>=55% width on +0.3 Zodiac buff) so post-catch bright scenery never false-locks!
            bool trackOrWideOk = res.TrackCoverage >= 0.12 ||
                (bestLen >= (int)(w * 0.55) && HasUniformOuterTrack(buf, w, h, stride, bpp, bestL, bestR, true, false, 130.0));
            if (bestLen >= Math.Max(30, (int)(w * 0.15)) && bestLen <= (int)(w * 0.96) && trackOrWideOk)
            {
                double cLeft = bestL, cRight = bestR;
                bool clipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking, null, 0, ref cLeft, ref cRight);
                res.BoxFound = true;
                res.BoxLeftX = cLeft;
                res.BoxRightX = cRight;
                res.BoxLengthPx = Math.Max(1.0, cRight - cLeft + 1.0);
                res.BoxCenterX = (cLeft + cRight) * 0.5;
                res.BoxPixelCount = bestLen * rows;
                res.TrackingMode = "StellarwaveBar";
                if (!clipped) UpdateEstimatedBoxLength(res.BoxLengthPx, 0.14);
                _lastKnownBoxCenterX = res.BoxCenterX;
                _hasKnownBoxCenter = true;
                _lastBoxTimestampSec = nowSec;
                _boxJumpConfirmCount = 0;
            }
            else if (allowContrastFallback && (res.TrackCoverage >= 0.12 || (_hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22)))
            {
                TryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback, enhancedTracking, false, 0, res);
            }

            if (!res.BoxFound) return false;

            // Strip-only fallback target detector (vertical lavender-white capsule bordered by 1px dark edges,
            // strictly excluding the bar's center piano keyboard [barCenter +- 3.2% width] and bar outer edges!).
            // Note: Live MacroEngine further upgrades TargetLineX with the ultra-clean floating white '♪' note above FishArea.
            int skipEdge = Math.Max(6, (int)Math.Round(w * 0.015));
            int pianoSkip = Math.Max(10, (int)Math.Round(w * 0.032));
            double preferX = (allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.22) ? _lastKnownTargetX : -1.0;
            double bestScore = 0.0;
            int bestTx = -1;
            int minCapH = Math.Max(4, (int)(h * 0.50));

            for (int x = 4; x < w - 4; x++)
            {
                if (Math.Abs(x - res.BoxLeftX) <= skipEdge || Math.Abs(x - res.BoxRightX) <= skipEdge) continue;
                if (Math.Abs(x - res.BoxCenterX) <= pianoSkip) continue;

                int whiteHits = 0;
                for (int y = 0; y < h; y++)
                {
                    int off = y * stride + x * bpp;
                    int pb = buf[off], pg = buf[off + 1], pr = buf[off + 2];
                    int mx = pr > pg ? (pr > pb ? pr : pb) : (pg > pb ? pg : pb);
                    int mn = pr < pg ? (pr < pb ? pr : pb) : (pg < pb ? pg : pb);
                    if (pr >= 158 && pg >= 148 && pb >= 175 && (mx - mn) <= 46)
                        whiteHits++;
                }
                if (whiteHits < minCapH) continue;

                // Require sharp 1px dark vertical border flanking the narrow capsule (~3-5px away)
                double localEdgeDrop = Math.Max(0.0, colP75[x] - Math.Min(colP75[Math.Max(0, x - 4)], colP75[Math.Min(w - 1, x + 4)]));
                double sc = whiteHits * 2.0 + localEdgeDrop;
                if (preferX >= 0.0 && Math.Abs(x - preferX) <= Math.Max(36.0, w * 0.08))
                    sc *= 1.35;
                if (sc > bestScore)
                {
                    bestScore = sc;
                    bestTx = x;
                }
            }

            if (bestTx >= 0 && AcceptTarget(bestTx, nowSec, w, allowContrastFallback))
            {
                res.TargetFound = true;
                res.TargetLineX = bestTx;
                res.TargetPixelCount = Math.Max(8, h);
                _lastKnownTargetX = bestTx;
                _hasKnownTarget = true;
                _lastTargetTimestampSec = nowSec;
                _targetJumpConfirmCount = 0;
            }
            return true;
        }

        /// <summary>
        /// Allows MacroEngine to apply Stellarwave Melody's ultra-clean floating white '♪' note target
        /// (captured just above FishArea) through the exact same AcceptTarget temporal continuity guard.
        /// </summary>
        public bool ApplyExternalTargetHint(TrackingFrameResult res, double localX, int massPx, double nowSec, bool allowJumpConfirm)
        {
            if (res == null || res.FrameWidth < 40 || localX < 0 || localX >= res.FrameWidth) return false;
            if (!AcceptTarget(localX, nowSec, res.FrameWidth, allowJumpConfirm)) return false;
            res.TargetFound = true;
            res.TargetLineX = localX;
            res.TargetPixelCount = Math.Max(Math.Max(8, res.FrameHeight), massPx);
            _lastKnownTargetX = localX;
            _hasKnownTarget = true;
            _lastTargetTimestampSec = nowSec;
            _targetJumpConfirmCount = 0;
            return true;
        }

        internal static bool UsesAstraeusPalette(RodProfile rod)
        {
            return rod != null && rod.BoxColor1 == 0xDAC55C && rod.BoxColor2 == 0xA059FF &&
                rod.TargetLineColor == 0x8C7A82 && rod.BoxColor3 == 0;
        }

        // Astraeus has two narrow rails and a dark fish marker outlined by two
        // highlights. The star follows the bar, not the fish. Either arrow may vanish.
        // Return false only for the solid/single-stripe variants handled by RGB tracking.
        private bool AnalyzeAstraeus(byte[] pixels, int stride, int bpp, double now, bool active, TrackingFrameResult f)
        {
            int w = f.FrameWidth, h = f.FrameHeight;
            if (_astraRed == null || _astraRed.Length < w)
            {
                _astraRed = new int[w];
                _astraGreen = new int[w];
                _astraBlue = new int[w];
            }
            int[] red = _astraRed, green = _astraGreen, blue = _astraBlue;
            int y0 = Math.Max(1, h / 9), rows = Math.Max(2, h / 6);
            int track = 0, solidGold = 0, solidViolet = 0, marker = 0;
            for (int x = 0; x < w; x++)
            {
                int rt = 0, gt = 0, bt = 0, rb = 0, gb = 0, bb = 0;
                for (int y = y0; y < y0 + rows; y++)
                {
                    int top = y * stride + x * bpp, bottom = (h - 1 - y) * stride + x * bpp;
                    rt += pixels[top+2]; gt += pixels[top+1]; bt += pixels[top];
                    rb += pixels[bottom+2]; gb += pixels[bottom+1]; bb += pixels[bottom];
                }
                int r = red[x] = Math.Min(rt, rb) / rows;
                int g = green[x] = Math.Min(gt, gb) / rows;
                int b = blue[x] = Math.Min(bt, bb) / rows;
                if (r < 80 && g < 70 && b < 105 && b > g + 6 && b > r) track++;
                if (r >= 80 && Math.Abs(g - r) < 35 && Math.Abs(b - r) < 55) marker++;
                if (r > 70 && g > 54 && g > b + 18 && r > b + 32) solidGold++;
                if (b > 85 && b > g + 42 && b > r + 20) solidViolet++;
            }
            f.TrackCoverage = (double)track / w;
            if (solidGold > w / 18) return false;
            if (f.TrackCoverage < 0.55) return true;

            int gap = Math.Max(4, (int)Math.Round(w * 0.0116));
            bool recentTarget = active && _hasKnownTarget && now - _lastTargetTimestampSec < 0.16;
            double nearBand = Math.Max(38.0, w * 0.06);
            int fishL = -1, fishR = -1, best = 30;
            for (int l = 1; l < w - gap + 1; l++)
            {
                if (red[l] < 75 || green[l] < 60) continue;
                for (int r = l + gap - 1; r <= l + gap + 1 && r < w; r++)
                {
                    if (red[r] < 75 || green[r] < 60) continue;
                    int mid = (l + r) / 2;
                    int contrast = Math.Min(red[l], red[r]) - (red[mid-1] + red[mid+1]) / 2;
                    int score = contrast - Math.Abs(r - l - gap) * 5;
                    if (recentTarget && Math.Abs((l + r) * 0.5 - _lastKnownTargetX) <= nearBand)
                        score += 18;
                    if (score > best) { best = score; fishL = l; fishR = r; }
                }
            }
            int left = -1, right = -1;
            int offset = Math.Max(3, gap / 2);
            for (int x = 0; x < w; x++)
            {
                if (fishL >= 0 && x >= fishL - offset && x <= fishR + offset) continue;
                int l = Math.Max(0, x - offset), r = Math.Min(w - 1, x + offset);
                // A chevron has a dark gap at its center. A true rail continues
                // through the middle and stands out on both sides of the column.
                int mid = h / 2 * stride + x * bpp;
                int warm = Math.Min(red[x], pixels[mid+2]) - Math.Max(red[l], red[r]);
                int cool = Math.Min(blue[x], pixels[mid]) - Math.Max(blue[l], blue[r]);
                if (left < 0 && red[x] > 80 && green[x] > 65 && red[x] >= blue[x] - 10 && warm > 24)
                    left = x;
                if (blue[x] > 95 && blue[x] > green[x] + 28 && blue[x] > red[x] + 15 && cool > 20 &&
                    (red[x] < 178 || blue[x] - green[x] > 75))
                    right = x;
            }
            bool recent = active && _hasKnownBoxCenter && now - _lastBoxTimestampSec < 0.30 && _estimatedBoxLength > 0;
            bool inferred = false;
            if (recent && (left < 0 || right < 0 || right - left < _estimatedBoxLength - Math.Max(9, w * 0.025)))
            {
                double half = (_estimatedBoxLength - 1) / 2;
                double dl = left < 0 ? w : Math.Abs(left + half - _lastKnownBoxCenterX);
                double dr = right < 0 ? w : Math.Abs(right - half - _lastKnownBoxCenterX);
                // If BOTH gold & violet rails are visible and pulled inward symmetrically around the same center
                // (e.g. Scylla / Leviathan boss bar shrink), keep the real shrunk width instead of inflating back!
                bool symmetricBossShrink = left >= 0 && right >= 0 && (right - left) >= w * 0.14 &&
                    Math.Abs((left + right) * 0.5 - _lastKnownBoxCenterX) + 8.0 < Math.Min(dl, dr);
                if (!symmetricBossShrink && Math.Min(dl, dr) <= w * 0.11)
                {
                    if (dl < dr) right = left + (int)Math.Round(2 * half);
                    else left = right - (int)Math.Round(2 * half);
                    inferred = true;
                }
            }
            if (fishL < 0)
            {
                // Allow the flat solid-marker variant only with independent evidence
                // of a real colored border, never a text row or thin power bar on dark background.
                return !(marker >= 2 && (solidGold >= 2 || solidViolet >= 2) &&
                    ((left >= 0 && right - left >= w * 0.18) || (recent && (left >= 0 || right >= 0))));
            }
            int maxClipPad = inferred ? Math.Max(offset * 2, (int)Math.Round(_estimatedBoxLength * 0.45)) : (offset * 2);
            if (left < -maxClipPad || right >= w + maxClipPad || right - left < w * 0.14 ||
                right - left > w * 0.94 || (!inferred && left < 0)) return true;
            f.BoxFound = true;
            f.BoxLeftX = left;
            f.BoxRightX = right;
            f.BoxLengthPx = right - left + 1;
            f.BoxCenterX = (right + left) * 0.5;
            f.BoxPixelCount = 2 * h;
            f.TrackingMode = inferred ? "AstraeusInferred" : "AstraeusRails";
            if (!inferred)
                UpdateEstimatedBoxLength(f.BoxLengthPx, 0.15);
            _hasKnownBoxCenter = true;
            _lastKnownBoxCenterX = f.BoxCenterX;
            _lastBoxTimestampSec = now;
            double target = (fishL + fishR) * 0.5;
            if (AcceptTarget(target, now, w, active))
            {
                f.TargetFound = true;
                f.TargetLineX = _lastKnownTargetX = target;
                f.TargetPixelCount = 4 * rows;
                _hasKnownTarget = true;
                _lastTargetTimestampSec = now;
            }
            return true;
        }

        private void AnalyzeOnirifalxGradient(byte[] buffer, int stride, int bpp, double nowSec, bool allowDimRecovery, TrackingFrameResult frame, int blackLimit, out bool rejectedWidthGlitch)
        {
            rejectedWidthGlitch = false;
            int width = frame.FrameWidth;
            int height = frame.FrameHeight;
            var body = RentZeroedIntArray(ref _oniBody, width);
            var dimBody = allowDimRecovery ? RentZeroedIntArray(ref _oniDimBody, width) : null;
            var light = RentZeroedIntArray(ref _oniLight, width);
            var dimLight = allowDimRecovery ? RentZeroedIntArray(ref _oniDimLight, width) : null;
            var shade = RentZeroedIntArray(ref _oniShade, width);
            var dimShade = allowDimRecovery ? RentZeroedIntArray(ref _oniDimShade, width) : null;
            var vfxCol = RentZeroedIntArray(ref _colVfx, width);
            var target = RentZeroedIntArray(ref _colTarget, width);
            var targetUpper = RentZeroedIntArray(ref _colTargetTop, width);
            var targetLower = RentZeroedIntArray(ref _colTargetBot, width);
            int columnMin = Math.Max(3, height * 35 / 100);
            int targetMin = Math.Max(4, height * 42 / 100);
            bool recentTarget = _hasKnownTarget && nowSec - _lastTargetTimestampSec < 0.14;
            bool recentBox = _hasKnownBoxCenter && nowSec - _lastBoxTimestampSec < 0.35;
            int trackCols = 0;
            for (int x = 0; x < width; x++)
            {
                int top = 0, bottom = 0, darkTrack = 0;
                for (int y = 0; y < height; y++)
                {
                    int offset = y * stride + x * bpp;
                    int b = buffer[offset], g = buffer[offset + 1], r = buffer[offset + 2];
                    if (r <= 36 && g <= 36 && b <= 40) darkTrack++;
                    // Foreign-hue slash VFX (Rage/Peppermint vivid RED, Spooky vivid GREEN) never belong to Onirifalx's blue bar
                    if ((r - Math.Max(g, b) >= 58 && r >= 115) || (g - Math.Max(r, b) >= 54 && g >= 110))
                    {
                        vfxCol[x]++;
                        continue;
                    }
                    int greenDelta = g - r, blueDelta = b - g;
                    // The gradient shifts from a bright blue plateau to a darker blue
                    // at the right edge. Require its color relationship through the strip.
                    if (r >= 83 && g >= 113 && b >= 159 &&
                        greenDelta >= 25 && greenDelta <= 49 && blueDelta >= 19 && blueDelta <= 61 &&
                        Math.Abs(greenDelta * 10 - (r + 200)) < 115 &&
                        Math.Abs(blueDelta * 10 - (820 - 3 * r)) < 95)
                    {
                        body[x]++;
                        if (r > 151 && g > 187 && b > 215) light[x]++;
                        if (r < 147 && g < 191) shade[x]++;
                    }
                    else if (allowDimRecovery && recentBox && r >= 38 && g >= 53 && b >= 68 &&
                        greenDelta >= 10 && greenDelta <= 48 && blueDelta >= 7 && blueDelta <= 58 && (b - r) >= 23)
                    {
                        dimBody[x]++;
                        if (b >= 100 && g >= 88 && 4 * r >= 5 * (b - r) && blueDelta < greenDelta + 2) dimLight[x]++;
                        if (b < 145 && blueDelta >= greenDelta && 3 * r < 5 * (b - r)) dimShade[x]++;
                    }
                    if (Math.Max(r, Math.Max(g, b)) < blackLimit)
                    {
                        if (y < height / 3) top++;
                        if (y >= height * 2 / 3) bottom++;
                        target[x]++;
                    }
                }
                targetUpper[x] = top;
                targetLower[x] = bottom;
                if (darkTrack >= columnMin) trackCols++;
            }
            frame.TrackCoverage = width > 0 ? (double)trackCols / width : 0.0;

            int vfxThresh = Math.Max(2, height / 4);
            int vfxBridge = Math.Max(42, width / 16);
            int normalBridge = Math.Max(12, width * 21 / 776);
            int left, right, pixels;
            bool usedDimPass = false;
            bool foundRun = FindLargestHorizontalRun(body, columnMin, normalBridge,
                vfxCol, vfxThresh, vfxBridge, out left, out right, out pixels);
            if ((!foundRun || right - left + 1 < Math.Max(20, width / 10)) && allowDimRecovery && recentBox)
            {
                foundRun = FindLargestHorizontalRun(dimBody, columnMin, normalBridge,
                    vfxCol, vfxThresh, vfxBridge, out left, out right, out pixels);
                usedDimPass = foundRun;
            }
            if (!foundRun) return;

            int span = right - left + 1;
            if (span < Math.Max(20, width / 10) || span > width * 0.86) return;
            var useLight = usedDimPass ? dimLight : light;
            var useShade = usedDimPass ? dimShade : shade;
            int lightCount = 0, shadeCount = 0;
            double lightSum = 0, shadeSum = 0;
            for (int x = left; x <= right; x++)
            {
                if (useLight[x] >= columnMin) { lightCount++; lightSum += x; }
                if (useShade[x] >= columnMin) { shadeCount++; shadeSum += x; }
            }

            int edgeMargin = Math.Max(3, width / 155);
            bool leftClipped = left <= edgeMargin;
            bool rightClipped = right >= width - 1 - edgeMargin;
            bool recentWidth = _estimatedBoxLength > 0 && nowSec - _lastBoxTimestampSec < 0.28;
            bool clipped = recentWidth && span < _estimatedBoxLength * 0.97 && span >= _estimatedBoxLength * 0.42 && (leftClipped || rightClipped);
            bool fullGradient = lightCount >= Math.Max(5, span * 0.20) && shadeCount >= Math.Max(4, span * 0.12)
                && shadeSum / shadeCount - lightSum / lightCount >= span * 0.28;
            if (!fullGradient && !(clipped && ((rightClipped && lightCount >= span * 0.28) || (leftClipped && shadeCount >= span * 0.20)))) return;
            if (!clipped && recentWidth && Math.Abs(span - _estimatedBoxLength) > _estimatedBoxLength * 0.24)
            {
                // Allow sustained dynamic boss bar shrink/restore (e.g. Leviathan -60%, Profane Leviathan -70%)
                // after 3 consecutive confirming frames while still blocking 1-2 frame glitches!
                if (_pendingBoxLengthCount > 0 && Math.Abs(span - _pendingBoxLength) <= Math.Max(12.0, _pendingBoxLength * 0.14))
                {
                    _pendingBoxLength = _pendingBoxLength * 0.5 + span * 0.5;
                    _pendingBoxLengthCount++;
                }
                else
                {
                    _pendingBoxLength = span;
                    _pendingBoxLengthCount = 1;
                }
                if (_pendingBoxLengthCount < 3)
                {
                    rejectedWidthGlitch = true;
                    return;
                }
                _estimatedBoxLength = _pendingBoxLength;
                _pendingBoxLength = 0.0;
                _pendingBoxLengthCount = 0;
            }
            else if (!clipped)
            {
                _pendingBoxLength = 0.0;
                _pendingBoxLengthCount = 0;
            }

            frame.BoxFound = true;
            frame.BoxLeftX = clipped && leftClipped ? right - _estimatedBoxLength + 1 : left;
            frame.BoxRightX = clipped && rightClipped ? left + _estimatedBoxLength - 1 : right;
            frame.BoxCenterX = (frame.BoxLeftX + frame.BoxRightX) * 0.5;
            frame.BoxLengthPx = frame.BoxRightX - frame.BoxLeftX + 1;
            frame.BoxPixelCount = pixels;
            frame.TrackingMode = usedDimPass ? "OnirifalxDimmed" : "OnirifalxGradient";
            if (!clipped)
                _estimatedBoxLength = recentWidth ? 0.92 * _estimatedBoxLength + 0.08 * span : span;
            _lastKnownBoxCenterX = frame.BoxCenterX;
            _hasKnownBoxCenter = true;
            _lastBoxTimestampSec = nowSec;

            double targetX;
            int mass;
            int narrow = Math.Max(14, width / 42);
            var straight = RentZeroedIntArray(ref _colStraight, width);
            for (int x = 0; x < width; x++)
            {
                int bandHits = Math.Max(2, height / 8);
                bool sameLine = recentTarget && Math.Abs(x - _lastKnownTargetX) <= width * 0.045;
                if ((targetUpper[x] >= bandHits && targetLower[x] >= bandHits) ||
                    (sameLine && target[x] >= height * 0.52))
                    straight[x] = target[x];
            }
            bool targetFound = FindBestColumnCluster(straight, targetMin, Math.Max(8, width / 45),
                out targetX, out mass, narrow);
            if (!targetFound)
            {
                // During a slash, the top and bottom of the line can fall in different columns.
                int columnFloor = Math.Max(3, targetMin / 2);
                int bandFloor = Math.Max(4, height / 4);
                int x0 = 0;
                while (x0 < width)
                {
                    if (target[x0] < columnFloor) { x0++; continue; }
                    int first = x0, hits = 0, upper = 0, lower = 0;
                    double weighted = 0;
                    while (x0 < width && target[x0] >= columnFloor)
                    {
                        hits += target[x0];
                        upper += targetUpper[x0];
                        lower += targetLower[x0];
                        weighted += x0 * target[x0];
                        x0++;
                    }
                    double center = weighted / hits;
                    bool closeToLast = recentTarget && Math.Abs(center - _lastKnownTargetX) <= width * 0.045;
                    if (x0 - first < 2 || x0 - first > narrow || hits <= mass) continue;
                    if ((upper < bandFloor || lower < bandFloor) && !(closeToLast && hits > height * 2)) continue;
                    targetFound = true;
                    targetX = center;
                    mass = hits;
                }
            }
            // During an effect the exposed black cap may cover only one end.
            // Require an aligned occluder and continuity with a recently measured line.
            if (!targetFound && recentTarget)
            {
                int strongest = 0;
                for (int x = 0; x < width; x++)
                {
                    if (Math.Abs(x - _lastKnownTargetX) > width * 0.035 ||
                        target[x] < Math.Max(4, height / 6) || vfxCol[x] < height / 3 ||
                        Math.Max(targetUpper[x], targetLower[x]) < height / 7 ||
                        target[x] + vfxCol[x] < height * 0.65 || target[x] <= strongest) continue;
                    strongest = target[x];
                    targetFound = true;
                    targetX = x;
                    mass = target[x] + vfxCol[x];
                }
            }
            if (targetFound && AcceptTarget(targetX, nowSec, width, allowDimRecovery))
            {
                frame.TargetFound = true;
                frame.TargetLineX = targetX;
                frame.TargetPixelCount = mass;
                _hasKnownTarget = true;
                _lastKnownTargetX = targetX;
                _lastTargetTimestampSec = nowSec;
            }
        }

        private void TryRecoverBossTintedBarForSpecialRod(byte[] buf, int w, int h, int stride, int bpp,
            RodProfile rod, double nowSec, bool allowContrastFallback, bool enhancedTracking,
            bool useBlackOnirifalxTarget, int blackLimit, TrackingFrameResult res)
        {
            bool rodHasRed, rodHasGreen, rodHasBlue;
            ComputeRodHueEnvelope(rod, out rodHasRed, out rodHasGreen, out rodHasBlue);
            int rodMaxBoxSat = ComputeMaxBoxSaturation(rod);
            bool hasRecentKnownBox = allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.22;
            int minBossSpan = hasRecentKnownBox ? Math.Max(42, (int)Math.Round(_estimatedBoxLength * 0.26)) : 48;
            int cl = 0, cr = 0;
            bool bossTint = false;
            bool usedDarkBar = false;
            // ALWAYS enforce requireFullHeight=true on BOTH Pass 1 and Pass 2 for special rods (Astraeus / Onirifalx)
            // so thin 20px purple Power bars on dark track-like backgrounds can NEVER cold-start FISHING!
            bool found = FindAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rod.TrackColor,
                rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                false, hasRecentKnownBox, true, 48, true, false, out cl, out cr, out usedDarkBar);
            if (!found && enhancedTracking)
            {
                found = FindAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rod.TrackColor,
                    rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                    true, hasRecentKnownBox, true, minBossSpan, true, false, out cl, out cr, out usedDarkBar);
                bossTint = found;
            }
            if (!found) return;

            int len = cr - cl + 1;
            int minLen = bossTint ? minBossSpan : (hasRecentKnownBox ? 16 : 48);
            if (len < minLen || len > (int)(w * 0.90)) return;
            bool requireBothSides = !usedDarkBar && res.TrackCoverage < 0.15;
            if (!HasUniformOuterTrack(buf, w, h, stride, bpp, cl, cr, true, requireBothSides)) return;
            if (!HasSmoothUiBoxInterior(buf, w, h, stride, bpp, cl, cr, 18.0)) return;
            if (bossTint && hasRecentKnownBox && _estimatedBoxLength > 20.0 && res.TrackCoverage < 0.12 &&
                len > _estimatedBoxLength * 1.45 && (cl <= 8 || cr >= w - 9)) return;

            double cLeft = cl, cRight = cr;
            bool clipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking, null, 0, ref cLeft, ref cRight);
            // Reject off-screen edge extrapolations (e.g. fading post-catch Astraeus left water smudge pushing cLeft=-238!)
            if (cLeft < -24.0 || cRight > w + 24.0) return;
            double candCenter = (cLeft + cRight) * 0.5;
            // A real mid-fight boss tint override stays continuous with the previous bar center — never confirm
            // a >16% teleport onto fading post-catch background after special-rod rails/gradient vanish!
            if (allowContrastFallback && _hasKnownBoxCenter && (nowSec - _lastBoxTimestampSec) < 0.25)
            {
                double jumpPx = Math.Abs(candCenter - _lastKnownBoxCenterX);
                double maxJump = Math.Max(95.0, w * 0.16);
                if (jumpPx > maxJump) return;
            }

            res.BoxFound = true;
            res.BoxLeftX = cLeft;
            res.BoxRightX = cRight;
            res.BoxCenterX = candCenter;
            res.BoxLengthPx = cRight - cLeft + 1.0;
            res.BoxPixelCount = Math.Max(res.BoxPixelCount, len * Math.Max(2, h / 4));
            res.TrackingMode = bossTint ? "BossTintContrast" : "ContrastFallback";
            if (!clipped) UpdateEstimatedBoxLength(res.BoxLengthPx, 0.25);
            _lastKnownBoxCenterX = res.BoxCenterX;
            _hasKnownBoxCenter = true;
            _lastBoxTimestampSec = nowSec;
            _boxJumpConfirmCount = 0;

            double preferX = (allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.30)
                ? _lastKnownTargetX : -1.0;
            double tx;
            int tMass;
            if (useBlackOnirifalxTarget)
            {
                // Recover black Onirifalx target line inside the bar (never let an empty #121214 wall track sliver steal TargetLineX!)
                var targetHits = RentZeroedIntArray(ref _colTarget, w);
                var targetTop = RentZeroedIntArray(ref _colTargetTop, w);
                var targetBot = RentZeroedIntArray(ref _colTargetBot, w);
                int topEnd = Math.Max(2, h / 3);
                int botStart = Math.Min(h - 2, (h * 2) / 3);
                int scanL = Math.Max(0, cl + 3);
                int scanR = Math.Min(w - 1, cr - 3);
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * stride;
                    for (int x = scanL; x <= scanR; x++)
                    {
                        int idx = rowOff + x * bpp;
                        if (Math.Max(buf[idx + 2], Math.Max(buf[idx + 1], buf[idx])) < blackLimit)
                        {
                            targetHits[x]++;
                            if (y < topEnd) targetTop[x]++;
                            else if (y >= botStart) targetBot[x]++;
                        }
                    }
                }
                int targetMin = Math.Max(4, h * 36 / 100);
                int bandMin = Math.Max(1, h / 10);
                var straight = RentZeroedIntArray(ref _colStraight, w);
                for (int x = scanL; x <= scanR; x++)
                {
                    if (targetHits[x] >= targetMin && targetTop[x] >= bandMin && targetBot[x] >= bandMin)
                        straight[x] = targetHits[x];
                }
                if (FindBestColumnCluster(straight, targetMin, Math.Max(8, w / 45), out tx, out tMass, Math.Max(14, w / 42), preferX)
                    && AcceptTarget(tx, nowSec, w, allowContrastFallback))
                {
                    res.TargetFound = true;
                    res.TargetLineX = tx;
                    res.TargetPixelCount = tMass;
                    _hasKnownTarget = true;
                    _lastKnownTargetX = tx;
                    _lastTargetTimestampSec = nowSec;
                    return;
                }
            }
            else if (rod.TargetLineColor > 0)
            {
                // Recover rod's calibrated target line color (e.g. Astraeus #8C7A82) first, skipping box outer edges
                byte tr, tg, tb;
                RodProfile.SplitRgb(rod.TargetLineColor, out tr, out tg, out tb);
                int tTol = Math.Min(42, Math.Max(14, rod.TargetLineTolerance));
                var targetHits = RentZeroedIntArray(ref _colTarget, w);
                var targetTop = RentZeroedIntArray(ref _colTargetTop, w);
                var targetBot = RentZeroedIntArray(ref _colTargetBot, w);
                int topEnd = Math.Max(2, h / 3);
                int botStart = Math.Min(h - 2, (h * 2) / 3);
                for (int y = 0; y < h; y++)
                {
                    int rowOff = y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        if (Math.Abs(x - cl) <= 5 || Math.Abs(x - cr) <= 5) continue;
                        int idx = rowOff + x * bpp;
                        if (MatchColorAdaptive(buf[idx + 2], buf[idx + 1], buf[idx], tr, tg, tb, tTol, rod.AdaptiveDimming, false, false, 0))
                        {
                            targetHits[x]++;
                            if (y < topEnd) targetTop[x]++;
                            else if (y >= botStart) targetBot[x]++;
                        }
                    }
                }
                int targetMin = Math.Max(4, h * 36 / 100);
                int bandMin = Math.Max(1, h / 10);
                var straight = RentZeroedIntArray(ref _colStraight, w);
                for (int x = 0; x < w; x++)
                {
                    if (targetHits[x] >= targetMin && targetTop[x] >= bandMin && targetBot[x] >= bandMin)
                        straight[x] = targetHits[x];
                }
                if (FindBestColumnCluster(straight, targetMin, 14, out tx, out tMass, 26, preferX)
                    && AcceptTarget(tx, nowSec, w, allowContrastFallback))
                {
                    res.TargetFound = true;
                    res.TargetLineX = tx;
                    res.TargetPixelCount = tMass;
                    _hasKnownTarget = true;
                    _lastKnownTargetX = tx;
                    _lastTargetTimestampSec = nowSec;
                    return;
                }
            }

            if (FindContrastTargetLine(buf, w, h, stride, bpp, 20.0, (int)Math.Round(cLeft), (int)Math.Round(cRight),
                false, null, null, rodHasRed, rodHasGreen, rodHasBlue, preferX, !bossTint, out tx)
                && AcceptTarget(tx, nowSec, w, allowContrastFallback))
            {
                res.TargetFound = true;
                res.TargetLineX = tx;
                res.TargetPixelCount = Math.Max(8, h / 2);
                _hasKnownTarget = true;
                _lastKnownTargetX = tx;
                _lastTargetTimestampSec = nowSec;
            }
        }

        /// <summary>
        /// Natural-Feel Center-Lock Predictive PD Controller:
        ///  - Keeps the fish line safely centered inside the control bar
        ///  - Uses smooth sustained hold/release when chasing, predictive braking before overshoot,
        ///    and human-like rhythmic cadence (MinSwitchIntervalMs) when hovering at center — NO robotic 90Hz click spam!
        /// </summary>
        public PdControlOutput ComputePdControl(TrackingFrameResult frame, RodProfile rod, MacroConfig cfg,
            double deltaTimeSec, bool currentHolding, double nowSec = 0.0)
        {
            var outp = new PdControlOutput { ShouldHold = currentHolding, ModeLabel = "Idle" };
            if (frame == null || !frame.TargetFound || !frame.BoxFound)
            {
                ResetControlMotion();
                outp.ShouldHold = false;
                return outp;
            }
            // Synthesize monotonic timestamp when caller omits nowSec (nowSec <= 0.0)
            if (nowSec <= 0.0)
                nowSec = _lastControlObservationSec > 0.0 ? _lastControlObservationSec + Math.Max(0.01, deltaTimeSec) : (1.0 + Math.Max(0.01, deltaTimeSec));

            if (_lastControlObservationSec > 0 && nowSec > 0)
            {
                double elapsedObs = nowSec - _lastControlObservationSec;
                if (elapsedObs > 0.085 || elapsedObs <= 0)
                {
                    deltaTimeSec = elapsedObs;
                    ResetControlMotion();
                    _lastControlObservationSec = nowSec;
                }
                // A fast scan (90 FPS) can see one rendered Roblox frame (60 FPS) twice.
                // Preserve velocity & timestamp so the next distinct frame isn't inflated, while immediately
                // executing a pending non-hover dwell flip once requiredDwellMs expires!
                else if (elapsedObs < 0.024 && _hasLastBoxCenterForVel && _hasLastTargetXForVel &&
                    frame.BoxCenterX == _lastBoxCenterForVel && frame.TargetLineX == _lastTargetXForVel)
                {
                    outp.ErrorPx = frame.TargetLineX - frame.BoxCenterX;
                    double dupSinceMs = Math.Max(0.0, (nowSec - _lastSwitchTimestampSec) * 1000.0);
                    if (_pendingDwellFlip && _pendingDesiredHold != currentHolding && dupSinceMs >= _pendingRequiredDwellMs)
                    {
                        _pendingDwellFlip = false;
                        _lastSwitchTimestampSec = nowSec;
                        outp.ShouldHold = _pendingDesiredHold;
                        outp.CurrentHoldDwellMs = 0;
                        outp.ModeLabel = _pendingModeLabel ?? "CenterLock";
                        return outp;
                    }
                    outp.CurrentHoldDwellMs = (int)Math.Round(dupSinceMs);
                    outp.ModeLabel = "Steady";
                    return outp;
                }
                else
                {
                    deltaTimeSec = elapsedObs;
                    _lastControlObservationSec = nowSec;
                }
            }
            else
            {
                _lastControlObservationSec = nowSec;
            }
            _pendingDwellFlip = false;

            if (!_hasSwitchedOnce)
            {
                _lastSwitchTimestampSec = nowSec - 1.0;
                _hasSwitchedOnce = true;
            }
            double sinceSwitchMs = Math.Max(0.0, (nowSec - _lastSwitchTimestampSec) * 1000.0);
            outp.CurrentHoldDwellMs = (int)Math.Round(sinceSwitchMs);

            double kp = cfg.Kp;
            double kd = cfg.Kd;
            double deadzone = Math.Max(0.4, cfg.DeadzonePx);
            double clamp = Math.Max(deadzone + 5.0, cfg.PdClamp);
            double alpha = Math.Max(0.15, Math.Min(1.0, cfg.DerivativeSmoothing));
            double baseMinSwitchMs = Math.Max(10.0, Math.Min(140.0, cfg.MinSwitchIntervalMs > 0 ? cfg.MinSwitchIntervalMs : 45.0));

            // Raw center error: > 0 means fish line is to the RIGHT of control bar center -> need HOLD
            double error = frame.TargetLineX - frame.BoxCenterX;
            outp.ErrorPx = error;

            // Update smoothed box & target velocities + consistent ~16-33ms sliding-window acceleration estimator
            double rawBoxVel = 0.0;
            double rawTgtVel = 0.0;
            double boxLen = frame.BoxLengthPx > 10.0 ? frame.BoxLengthPx : frame.FrameWidth * 0.25;
            double halfBox = boxLen * 0.5;
            double boxLeftEdge = frame.BoxCenterX - halfBox;
            double boxRightEdge = frame.BoxCenterX + halfBox;

            string rodKey = rod != null ? (rod.Name ?? "") : "";
            if (_estAccelRight <= 1.0 || _estAccelLeft <= 1.0 ||
                _learnedAccelWidth != frame.FrameWidth ||
                !string.Equals(_learnedAccelRodName, rodKey, StringComparison.OrdinalIgnoreCase))
            {
                _estAccelRight = Math.Max(550.0, frame.FrameWidth * 1.22);
                _estAccelLeft = Math.Max(550.0, frame.FrameWidth * 1.04);
                _learnedAccelWidth = frame.FrameWidth;
                _learnedAccelRodName = rodKey;
            }

            if (deltaTimeSec > 0.002 && deltaTimeSec < 0.35)
            {
                // Time-normalize high-FPS scans (>90Hz) down to 90Hz time constant so 120-144Hz never amplifies 1px jitter,
                // while capping at 1.0 so 30-60Hz scans keep full EMA smoothing!
                double dtNormSoft = Math.Max(0.45, Math.Min(1.0, deltaTimeSec * 90.0));
                if (_hasLastBoxCenterForVel)
                {
                    rawBoxVel = (frame.BoxCenterX - _lastBoxCenterForVel) / deltaTimeSec;
                    double baseBoxAlpha = Math.Max(0.68, alpha);
                    double boxVelAlpha = baseBoxAlpha >= 0.999 ? 1.0 : (1.0 - Math.Pow(1.0 - baseBoxAlpha, dtNormSoft));
                    _filteredBoxVel = boxVelAlpha * rawBoxVel + (1.0 - boxVelAlpha) * _filteredBoxVel;

                    // Learn real per-rod / per-resolution bar acceleration online away from walls:
                    // Wait >=42ms after any hold flip (clears ~40ms Roblox input lag) and use a consistent 2-step
                    // sliding velocity baseline (~22-33ms) so 90Hz/60Hz frame-beat quantization NEVER corrupts braking!
                    bool awayFromWalls = boxLeftEdge > 12.0 && boxRightEdge < frame.FrameWidth - 12.0;
                    if (!awayFromWalls || currentHolding != _prevHoldForAccel || _sameHoldStartSec <= 0.0)
                    {
                        _prevHoldForAccel = currentHolding;
                        _sameHoldStartSec = nowSec;
                        _accelVelCount = 0;
                    }
                    else if (nowSec - _sameHoldStartSec >= 0.042)
                    {
                        if (_accelVelCount >= 1)
                        {
                            bool useStep2 = _accelVelCount >= 2 && (nowSec - _accelTime2) <= 0.08;
                            double refVel = useStep2 ? _accelVel2 : _accelVel1;
                            double accDt = nowSec - (useStep2 ? _accelTime2 : _accelTime1);
                            if (accDt >= 0.014 && accDt <= 0.08)
                            {
                                double rawAcc = (rawBoxVel - refVel) / accDt;
                                if (currentHolding && rawAcc >= 420.0 && rawAcc <= 2600.0)
                                    _estAccelRight = Math.Max(550.0, Math.Min(2200.0, 0.90 * _estAccelRight + 0.10 * rawAcc));
                                else if (!currentHolding && rawAcc <= -420.0 && rawAcc >= -2600.0)
                                    _estAccelLeft = Math.Max(550.0, Math.Min(2200.0, 0.90 * _estAccelLeft + 0.10 * (-rawAcc)));
                            }
                        }
                        _accelVel2 = _accelVel1;
                        _accelTime2 = _accelTime1;
                        _accelVel1 = rawBoxVel;
                        _accelTime1 = nowSec;
                        if (_accelVelCount < 2) _accelVelCount++;
                    }
                }
                if (_hasLastTargetXForVel)
                {
                    rawTgtVel = (frame.TargetLineX - _lastTargetXForVel) / deltaTimeSec;
                    // Fast fish-dart tracking (0.62+ EMA) so sudden Mythic/Exotic reversals register immediately
                    double baseTgtAlpha = Math.Max(0.62, alpha);
                    double tgtAlpha = baseTgtAlpha >= 0.999 ? 1.0 : (1.0 - Math.Pow(1.0 - baseTgtAlpha, deltaTimeSec * 90.0));
                    if (rawTgtVel * _filteredTargetVel < 0 && Math.Abs(rawTgtVel) > 110)
                        tgtAlpha = Math.Max(0.85, tgtAlpha);
                    _filteredTargetVel = tgtAlpha * rawTgtVel + (1.0 - tgtAlpha) * _filteredTargetVel;
                }
            }
            else
            {
                _filteredBoxVel = 0.0;
                _filteredTargetVel = 0.0;
                _accelVelCount = 0;
                _sameHoldStartSec = 0.0;
            }
            _lastBoxCenterForVel = frame.BoxCenterX;
            _hasLastBoxCenterForVel = true;
            _lastTargetXForVel = frame.TargetLineX;
            _hasLastTargetXForVel = true;

            double clampedBoxVel = Math.Max(-1200.0, Math.Min(1200.0, _filteredBoxVel));
            double clampedTgtVel = Math.Max(-900.0, Math.Min(900.0, _filteredTargetVel));

            // Boundary override ONLY when fish is genuinely pinned in the extreme wall zone (~6-8.5% edge)
            // and the bar's actual edge isn't already resting against that wall — with wall-slam bounce cushioning
            // ONLY when hurtling very fast into the wall while the fish is already safely inside & not fleeing toward that wall!
            double wallZone = Math.Min(halfBox * Math.Min(0.75, cfg.BoundaryMarginFactor * 1.18), frame.FrameWidth * 0.085);
            double wallSafeInset = Math.Max(18.0, halfBox * 0.26);
            if (frame.TargetLineX < wallZone && boxLeftEdge > 6.0)
            {
                double leftStopDist = clampedBoxVel < 0.0 ? (clampedBoxVel * clampedBoxVel) / (2.0 * _estAccelRight * 0.85) : 0.0;
                bool cushionWall = clampedBoxVel < -260.0 && clampedTgtVel >= -30.0 &&
                    leftStopDist > boxLeftEdge + 12.0 && frame.TargetLineX >= boxLeftEdge + wallSafeInset;
                outp.ShouldHold = cushionWall;
                outp.ModeLabel = cushionWall ? "WallBrake" : "BoundaryLeft";
                if (outp.ShouldHold != currentHolding) _lastSwitchTimestampSec = nowSec;
                _filteredErrorRate *= 0.5;
                _lastError = error;
                _hasLastError = true;
                return outp;
            }
            if (frame.TargetLineX > frame.FrameWidth - wallZone && boxRightEdge < frame.FrameWidth - 6.0)
            {
                double rightStopDist = clampedBoxVel > 0.0 ? (clampedBoxVel * clampedBoxVel) / (2.0 * _estAccelLeft * 0.85) : 0.0;
                bool cushionWall = clampedBoxVel > 260.0 && clampedTgtVel <= 30.0 &&
                    rightStopDist > (frame.FrameWidth - boxRightEdge) + 12.0 && frame.TargetLineX <= boxRightEdge - wallSafeInset;
                outp.ShouldHold = !cushionWall;
                outp.ModeLabel = cushionWall ? "WallBrake" : "BoundaryRight";
                if (outp.ShouldHold != currentHolding) _lastSwitchTimestampSec = nowSec;
                _filteredErrorRate *= 0.5;
                _lastError = error;
                _hasLastError = true;
                return outp;
            }

            // Pure v1.0.9 Kinetic-Energy-Budgeted Switching Curve + Predictive PD Controller:
            //  - Uses the bar's TRUE physical stopping distance (v_box * |v_box| / (2 * 0.85 * learnedAccel))
            //    without squaring fish velocity (prevents both phantom 500px opposing-fish brakes AND reckless
            //    excess speed buildup before sudden Mythic/Exotic reversals!).
            //  - Applies a soft Kinetic-Energy Speed Governor when the fish is already safely inside the bar
            //    so the bar stays nimble and reverses in ~0.12s instead of slingshotting past the fish!
            //  - Learns asymmetric rightward thrust (_estAccelRight) and leftward gravity (_estAccelLeft) online!
            bool fishFleeing = (error * clampedTgtVel) > 0.0;

            double brakeAccel = (clampedBoxVel >= 0.0 ? _estAccelLeft : _estAccelRight) * 0.85;
            double brakingDist = (clampedBoxVel * Math.Abs(clampedBoxVel)) / (2.0 * brakeAccel);

            double leadSec = fishFleeing ? 0.066 : 0.044;
            double maxFishLead = Math.Min(78.0, halfBox * 0.60);
            double fishLead = Math.Max(-maxFishLead, Math.Min(maxFishLead, clampedTgtVel * leadSec));
            double predictedBoxStop = frame.BoxCenterX + brakingDist + clampedBoxVel * 0.044;
            double predictedTarget = frame.TargetLineX + fishLead;
            double stoppingError = predictedTarget - predictedBoxStop;

            double pTerm = kp * stoppingError;
            double dTerm = 0.0;
            if (_hasLastError && deltaTimeSec > 0.002 && deltaTimeSec < 0.35)
            {
                double dtNormErr = Math.Max(0.45, Math.Min(1.0, deltaTimeSec * 90.0));
                double errAlpha = alpha >= 0.999 ? 1.0 : (1.0 - Math.Pow(1.0 - alpha, dtNormErr));
                double rawRate = (error - _lastError) / deltaTimeSec;
                _filteredErrorRate = errAlpha * rawRate + (1.0 - errAlpha) * _filteredErrorRate;
                dTerm = kd * _filteredErrorRate * 0.22;
            }
            else
            {
                _filteredErrorRate = 0.0;
            }
            _lastError = error;
            _hasLastError = true;

            double signal = pTerm + dTerm;
            if (signal > clamp) signal = clamp;
            if (signal < -clamp) signal = -clamp;

            outp.PTerm = pTerm;

            // Adaptive hysteresis scales with bar width:
            double hystPx = Math.Max(deadzone, Math.Min(7.5, boxLen * 0.016));
            bool desiredHold;
            string modeLabel;
            if (signal > hystPx)
            {
                desiredHold = true;
                modeLabel = "CenterLock";
            }
            else if (signal < -hystPx)
            {
                desiredHold = false;
                modeLabel = "CenterLock";
            }
            else
            {
                if (Math.Abs(clampedBoxVel) > 28.0)
                    desiredHold = clampedBoxVel < 0.0;
                else
                    desiredHold = !currentHolding;
                modeLabel = "CenterHover";
            }

            // Kinetic-Energy Speed Governor (Perfect Catch Protector):
            // When the fish is already safely inside the bar and the bar is closing toward it, softly cap excess
            // bar momentum so a sudden fish reversal NEVER slingshots the bar off the fish!
            if (Math.Abs(error) < halfBox * 0.62 && (error * clampedBoxVel) > 0.0)
            {
                double tgtComp = fishFleeing ? Math.Abs(clampedTgtVel) * 0.95 : 0.0;
                double maxSafeVel = tgtComp + Math.Max(95.0, Math.Abs(error) * 1.9);
                if (Math.Abs(clampedBoxVel) > maxSafeVel)
                {
                    desiredHold = clampedBoxVel < 0.0;
                    modeLabel = "SpeedBrake";
                }
            }

            // Perfect-Catch Edge Shield (exact v1.0.9 behavior — preserves predictive braking while closing):
            // Project 75ms ahead — if the fish threatens to leave the control bar edge, override artificial dwell
            // immediately (0ms!) and never brake away from an actively escaping fish!
            double projErr75 = (frame.TargetLineX + clampedTgtVel * 0.075) - (frame.BoxCenterX + clampedBoxVel * 0.075);
            bool edgeDanger = Math.Abs(error) > halfBox * 0.48 || Math.Abs(projErr75) > halfBox * 0.64;
            if (Math.Abs(error) > halfBox * 0.72 && error * (clampedTgtVel - clampedBoxVel) > -60.0)
            {
                desiredHold = error > 0.0;
                modeLabel = "EdgeSave";
            }

            // Smart Commitment Dwell:
            //  - Edge danger -> 0ms (instant reaction to protect Perfect Catch!)
            //  - Braking reversal or sudden fish dart -> <= 10ms crisp response
            //  - Outside tight calm band -> <= 20ms
            //  - Truly calm & centered -> smooth natural dwell (baseMinSwitchMs, zero robotic 90Hz spam!)
            double calmCenterBand = Math.Max(9.0, boxLen * 0.10);
            bool suddenDart = Math.Abs(rawTgtVel) > 110.0 || Math.Abs(clampedTgtVel) > 95.0;
            bool isBrakingReversal = (currentHolding && !desiredHold && clampedBoxVel > 35.0)
                || (!currentHolding && desiredHold && clampedBoxVel < -35.0);
            bool urgentOrBraking = isBrakingReversal || suddenDart || Math.Abs(clampedBoxVel) > 100.0;
            bool outsideCalmCenter = Math.Abs(error) > calmCenterBand;

            double requiredDwellMs;
            if (edgeDanger)
            {
                requiredDwellMs = 0.0;
            }
            else if (urgentOrBraking)
            {
                requiredDwellMs = Math.Min(10.0, baseMinSwitchMs * 0.18);
            }
            else if (outsideCalmCenter)
            {
                requiredDwellMs = Math.Min(20.0, baseMinSwitchMs * 0.32);
            }
            else
            {
                double bias = Math.Max(-10.0, Math.Min(10.0, error * 0.35));
                requiredDwellMs = currentHolding
                    ? Math.Max(42.0, baseMinSwitchMs + bias)
                    : Math.Max(42.0, baseMinSwitchMs - bias);
            }

            if (desiredHold != currentHolding && sinceSwitchMs < requiredDwellMs)
            {
                if (modeLabel != "CenterHover")
                {
                    _pendingDwellFlip = true;
                    _pendingDesiredHold = desiredHold;
                    _pendingRequiredDwellMs = requiredDwellMs;
                    _pendingModeLabel = modeLabel;
                }
                outp.ShouldHold = currentHolding;
                outp.ModeLabel = modeLabel + "(Hold)";
            }
            else
            {
                outp.ShouldHold = desiredHold;
                outp.ModeLabel = modeLabel;
                if (desiredHold != currentHolding)
                {
                    _lastSwitchTimestampSec = nowSec;
                    outp.CurrentHoldDwellMs = 0;
                }
            }

            return outp;
        }

        /// <summary>
        /// Detects the Fisch "SHAKE" white button inside ShakeArea.
        /// Unlike IRUS (hardcoded 50..120px HoughCircles that fails on 1080p), this scales expected button radius
        /// automatically to screen height and requires a dense circular/oval bright white cluster!
        /// </summary>
        public static ShakeTargetResult DetectShakeButton(Bitmap bmp, ShakeClickType clickType, int screenHeight)
        {
            var res = new ShakeTargetResult();
            if (bmp == null || bmp.Width < 30 || bmp.Height < 30) return res;

            byte[] buf;
            int stride;
            int bpp;
            if (!CopyBitmapBytes(bmp, out buf, out stride, out bpp)) return res;

            int w = bmp.Width;
            int h = bmp.Height;

            // Downsample grid (step 4px) for ultra-fast <1ms scanning across large ShakeArea
            const int step = 4;
            int gw = (w + step - 1) / step;
            int gh = (h + step - 1) / step;
            var grid = new bool[gw * gh];
            int totalWhite = 0;

            for (int gy = 0; gy < gh; gy++)
            {
                int y = Math.Min(h - 1, gy * step);
                int rowOff = y * stride;
                for (int gx = 0; gx < gw; gx++)
                {
                    int x = Math.Min(w - 1, gx * step);
                    int idx = rowOff + x * bpp;
                    // Near-pure white Shake button ring/text (RGB >= 242)
                    if (buf[idx] >= 242 && buf[idx + 1] >= 242 && buf[idx + 2] >= 242)
                    {
                        grid[gy * gw + gx] = true;
                        totalWhite++;
                    }
                }
            }

            if (totalWhite < 6) return res;

            // Scale expected Shake circle diameter to monitor height (at 1080p radius ~32-75px; at 1440p ~44-100px)
            double scale = Math.Max(0.5, screenHeight / 1080.0);
            int minDiam = (int)Math.Round(44 * scale);
            int maxDiam = (int)Math.Round(185 * scale);

            // Connected component flood-fill on downsampled white grid (with 1-cell dilation bridge)
            var visited = new bool[gw * gh];
            var qx = new int[gw * gh];
            var qy = new int[gw * gh];

            double bestScore = -1.0;
            int bestCx = 0, bestCy = 0, bestRad = 0;

            for (int gy = 0; gy < gh; gy++)
            {
                for (int gx = 0; gx < gw; gx++)
                {
                    int startIdx = gy * gw + gx;
                    if (!grid[startIdx] || visited[startIdx]) continue;

                    int head = 0, tail = 0;
                    qx[tail] = gx; qy[tail] = gy; tail++;
                    visited[startIdx] = true;

                    int minX = gx, maxX = gx, minY = gy, maxY = gy;
                    long sumX = 0, sumY = 0;
                    int count = 0;

                    while (head < tail)
                    {
                        int cx = qx[head];
                        int cy = qy[head];
                        head++;
                        count++;
                        sumX += cx;
                        sumY += cy;
                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        // Check 5x5 neighborhood (bridges ring gaps on the Shake circle)
                        for (int dy = -2; dy <= 2; dy++)
                        {
                            int ny = cy + dy;
                            if (ny < 0 || ny >= gh) continue;
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int nx = cx + dx;
                                if (nx < 0 || nx >= gw) continue;
                                int ni = ny * gw + nx;
                                if (grid[ni] && !visited[ni])
                                {
                                    visited[ni] = true;
                                    qx[tail] = nx; qy[tail] = ny; tail++;
                                }
                            }
                        }
                    }

                    int bw = (maxX - minX + 1) * step;
                    int bh = (maxY - minY + 1) * step;
                    double aspect = bh > 0 ? (double)bw / bh : 0;

                    if (clickType == ShakeClickType.AutoScaledCircle)
                    {
                        // Shake button is roughly circular/oval (aspect 0.65..1.65) and within scaled diameter,
                        // with a hollow ring + text interior (reject solid snow/ice patches whose fill ratio > 0.78!)
                        if (bw < minDiam || bh < minDiam || bw > maxDiam || bh > maxDiam) continue;
                        if (aspect < 0.60 || aspect > 1.75) continue;
                        if (count < 12) continue;
                        double bboxCells = (double)(maxX - minX + 1) * (maxY - minY + 1);
                        if (bboxCells > 0 && (count / bboxCells) > 0.78) continue;

                        double roundness = 1.0 - Math.Abs(1.0 - aspect);
                        double score = count * (0.5 + roundness);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestCx = (minX + maxX) * step / 2;
                            bestCy = (minY + maxY) * step / 2;
                            bestRad = (bw + bh) / 4;
                        }
                    }
                    else
                    {
                        // WhiteCluster mode: any compact bright cluster >= 8 cells (avoids 1px glare & giant white sky)
                        if (count < 8 || bw > maxDiam * 1.4 || bh > maxDiam * 1.4) continue;
                        if (count > bestScore)
                        {
                            bestScore = count;
                            bestCx = (int)((sumX / count) * step);
                            bestCy = (int)((sumY / count) * step);
                            bestRad = Math.Max(bw, bh) / 2;
                        }
                    }
                }
            }

            if (bestScore > 0)
            {
                res.Found = true;
                res.LocalX = Math.Max(0, Math.Min(w - 1, bestCx));
                res.LocalY = Math.Max(0, Math.Min(h - 1, bestCy));
                res.RadiusPx = bestRad;
            }
            return res;
        }

        public static bool CopyBitmapBytes(Bitmap bmp, out byte[] bytes, out int stride, out int bpp)
        {
            bytes = null; stride = 0; bpp = 0;
            if (bmp == null) return false;
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            PixelFormat pf = bmp.PixelFormat == PixelFormat.Format32bppArgb || bmp.PixelFormat == PixelFormat.Format32bppRgb
                ? bmp.PixelFormat
                : PixelFormat.Format24bppRgb;
            bpp = (pf == PixelFormat.Format24bppRgb) ? 3 : 4;
            BitmapData data = null;
            try
            {
                data = bmp.LockBits(rect, ImageLockMode.ReadOnly, pf);
                stride = Math.Abs(data.Stride);
                bytes = new byte[stride * bmp.Height];
                Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (data != null) bmp.UnlockBits(data);
            }
        }

        /// <summary>
        /// Matches pixel RGB against target RGB with optional Screen-Dimming Compensation!
        /// When Roblox/Fisch dims the bar (e.g. off-target progress loss or reeling vignette, 30-75% brightness),
        /// every RGB channel scales down proportionally while chromaticity stays constant.
        /// Bright pastel/white Slider Boxes (isBrightBox=true) safely track dimming down to 0.30x
        /// (with an explicit brightness gap above dark track), while TargetLine stays strictly capped at maxScale=1.08
        /// so darker target lines NEVER scale upward to falsely match brighter pastel control bars!
        /// </summary>
        private static bool MatchColorAdaptive(byte r, byte g, byte b, byte tr, byte tg, byte tb, int tol, bool allowDimming,
            bool isBoxColor, bool isSolidBrightBox, int trackSum)
        {
            if (Math.Abs(r - tr) <= tol && Math.Abs(g - tg) <= tol && Math.Abs(b - tb) <= tol)
                return true;

            if (!allowDimming) return false;

            int tSum = tr + tg + tb;
            if (tSum < 50) return false; // Near-black colors already handled by direct tolerance

            int pSum = r + g + b;
            double minScale;
            double maxScale;
            if (isSolidBrightBox)
            {
                // Solid bright pastel/white box on dark track: keep strict 0.64x in ColorCluster
                // (avoids swallowing soft 0.30-0.60x buff glow halos AND y=0..2 snow borders above the track!).
                // Deeper dimming & semi-transparent background bleed are handled cleanly by
                // FindAdaptiveContrastSliderBox inside the interior vertical band (h/4..3h/4)!
                if (trackSum > 0 && trackSum < 210 && pSum < trackSum + 52) return false;
                minScale = 0.64;
                maxScale = 1.24;
            }
            else
            {
                int tMax = Math.Max(tr, Math.Max(tg, tb));
                int tMin = Math.Min(tr, Math.Min(tg, tb));
                int sat = tMax - tMin;
                minScale = sat >= 36 ? 0.46 : 0.65;
                // Keep bloom headroom (1.26x) for colored Box edges (e.g. Astraeus violet glow),
                // but cap TargetLine/Arrow upward scaling at 1.08x so darker target lines NEVER match brighter pastel boxes!
                maxScale = isBoxColor ? (sat >= 36 ? 1.26 : 1.20) : 1.08;
            }

            double scale = (double)pSum / tSum;
            if (scale < minScale || scale > maxScale) return false;

            double sr = tr * scale;
            double sg = tg * scale;
            double sb = tb * scale;
            double dimTol = Math.Max(9.0, tol * 0.92);
            return Math.Abs(r - sr) <= dimTol && Math.Abs(g - sg) <= dimTol && Math.Abs(b - sb) <= dimTol;
        }

        private static double ChromaticityDistance(byte r, byte g, byte b, byte tr, byte tg, byte tb)
        {
            int pSum = r + g + b;
            int tSum = tr + tg + tb;
            if (pSum < 30 || tSum < 30)
            {
                double dr0 = r - tr, dg0 = g - tg, db0 = b - tb;
                return Math.Sqrt(dr0 * dr0 + dg0 * dg0 + db0 * db0);
            }
            double scale = (double)pSum / tSum;
            // Combine dimmed chromaticity error with gentle brightness difference so bright pink box vs rose target separates cleanly
            double dr = r - tr * scale;
            double dg = g - tg * scale;
            double db = b - tb * scale;
            double chromaDist = Math.Sqrt(dr * dr + dg * dg + db * db);
            double directDr = r - tr, directDg = g - tg, directDb = b - tb;
            double directDist = Math.Sqrt(directDr * directDr + directDg * directDg + directDb * directDb);
            return chromaDist + directDist * 0.15;
        }

        /// <summary>
        /// Finds the single strongest contiguous column cluster (for Target Line or Arrow).
        /// Prevents stray background pixels on the opposite side of the bar from skewing the average,
        /// and when rejectRunWiderThan > 0, ignores wide slider-box floods so a wide bar NEVER fakes a thin Target Line!
        /// </summary>
        private static bool MatchColorGradientSegment(byte r, byte g, byte b,
            byte aR, byte aG, byte aB, int dx, int dy, int dz, int lenSq,
            int tol, bool allowDimming, int trackSum)
        {
            if (lenSq <= 0) return false;
            // Project pixel (r,g,b) onto RGB line segment A -> B (t clamped to [0,1])
            double t = ((r - aR) * dx + (g - aG) * dy + (b - aB) * dz) / (double)lenSq;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;

            double mr = aR + t * dx;
            double mg = aG + t * dy;
            double mb = aB + t * dz;

            if (Math.Abs(r - mr) <= tol && Math.Abs(g - mg) <= tol && Math.Abs(b - mb) <= tol)
                return true;

            if (!allowDimming) return false;
            double mSum = mr + mg + mb;
            if (mSum < 120.0) return false;
            int pSum = r + g + b;
            // Keep hollow dark interiors cleanly excluded (must stay above dark track baseline!)
            if (trackSum > 0 && trackSum < 210 && pSum < trackSum + 52) return false;
            double scale = pSum / mSum;
            if (scale < 0.64 || scale > 1.24) return false;

            double dimTol = Math.Max(9.0, tol * 0.90);
            return Math.Abs(r - mr * scale) <= dimTol && Math.Abs(g - mg * scale) <= dimTol && Math.Abs(b - mb * scale) <= dimTol;
        }

        private static bool FindBestColumnCluster(int[] colHits, int minColHits, int maxClusterWidth,
            out double centerX, out int totalMass, int rejectRunWiderThan = 0, double preferX = -1.0)
        {
            centerX = 0; totalMass = 0;
            int w = colHits.Length;
            int bestMass = 0;
            double bestScore = 0;
            double bestCenter = 0;

            int x = 0;
            while (x < w)
            {
                if (colHits[x] < minColHits) { x++; continue; }

                if (rejectRunWiderThan > 0)
                {
                    // Measure true contiguous run width first; skip wide box-sized floods!
                    int runStart = x;
                    int runLast = x;
                    int runGap = 0;
                    int scan = x;
                    while (scan < w)
                    {
                        if (colHits[scan] >= minColHits) { runLast = scan; runGap = 0; }
                        else
                        {
                            runGap++;
                            if (runGap > 2) break;
                        }
                        scan++;
                    }
                    int fullWidth = runLast - runStart + 1;
                    if (fullWidth > rejectRunWiderThan)
                    {
                        x = runLast + 1;
                        continue;
                    }
                }

                int start = x;
                int gap = 0;
                int mass = 0;
                double weighted = 0;
                while (x < w)
                {
                    if (colHits[x] >= minColHits)
                    {
                        mass += colHits[x];
                        weighted += x * colHits[x];
                        gap = 0;
                    }
                    else
                    {
                        gap++;
                        if (gap > 2) break;
                    }
                    if (x - start > maxClusterWidth) break;
                    x++;
                }

                if (mass > 0)
                {
                    double candCenter = weighted / mass;
                    double score = mass;
                    if (preferX >= 0.0)
                    {
                        double dist = Math.Abs(candCenter - preferX);
                        score *= (1.0 + 0.28 * Math.Exp(-dist / 50.0));
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestMass = mass;
                        bestCenter = candCenter;
                    }
                }
            }

            if (bestMass > 0)
            {
                centerX = bestCenter;
                totalMass = bestMass;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Computes which vivid primary hues (Red, Green, Blue) legitimately belong to this rod's palette.
        /// Any vivid primary hue NOT in the rod's palette is treated as foreign slash/enchantment VFX
        /// (e.g. Rage/Peppermint red slashes or Piercing/Trident dark-blue slashes on Fabulous/Default rods!).
        /// </summary>
        private static void ComputeRodHueEnvelope(RodProfile rod, out bool hasRed, out bool hasGreen, out bool hasBlue)
        {
            hasRed = false;
            hasGreen = false;
            hasBlue = false;
            int[] swatches = { rod.TrackColor, rod.TargetLineColor, rod.BoxColor1, rod.BoxColor2, rod.BoxColor3 };
            for (int i = 0; i < swatches.Length; i++)
            {
                int c = swatches[i];
                if (c <= 0) continue;
                byte r, g, b;
                RodProfile.SplitRgb(c, out r, out g, out b);
                if (r - Math.Max(g, b) >= 42) hasRed = true;
                if (g - Math.Max(r, b) >= 42) hasGreen = true;
                if (b - Math.Max(r, g) >= 42) hasBlue = true;
            }
        }

        private static bool IsForeignSlashVfx(byte r, byte g, byte b, bool rodHasRed, bool rodHasGreen, bool rodHasBlue)
        {
            if (!rodHasRed && (r - Math.Max(g, b)) >= 68) return true;
            if (!rodHasGreen && (g - Math.Max(r, b)) >= 68) return true;
            if (!rodHasBlue && (b - Math.Max(r, g)) >= 68) return true;
            return false;
        }

        /// <summary>
        /// Finds the largest contiguous horizontal run of box columns, bridging tiny gaps (target line crossing)
        /// AND bridging wider foreign-VFX slash occlusions (e.g. Rage/Peppermint red slash slicing through the bar!).
        /// </summary>
        private static bool FindLargestHorizontalRun(int[] colHits, int minColHits, int maxGapPx,
            int[] vfxColHits, int vfxColThreshold, int maxVfxGapPx,
            out int bestLeft, out int bestRight, out int bestPixels)
        {
            bestLeft = 0; bestRight = 0; bestPixels = 0;
            int w = colHits.Length;
            int bestSpan = 0;
            int normalGapLimit = Math.Max(maxGapPx, 10);

            int x = 0;
            while (x < w)
            {
                if (colHits[x] < minColHits) { x++; continue; }
                int start = x;
                int lastValid = x;
                int pixels = 0;
                int normalGap = 0;
                int vfxGap = 0;

                while (x < w)
                {
                    if (colHits[x] >= minColHits)
                    {
                        pixels += colHits[x];
                        lastValid = x;
                        normalGap = 0;
                        vfxGap = 0;
                    }
                    else if (vfxColHits != null && vfxColHits[x] >= vfxColThreshold)
                    {
                        vfxGap++;
                        if (vfxGap > maxVfxGapPx) break;
                    }
                    else
                    {
                        normalGap++;
                        if (normalGap > normalGapLimit) break;
                    }
                    x++;
                }

                int span = lastValid - start + 1;
                if (span > bestSpan || (span == bestSpan && pixels > bestPixels))
                {
                    bestSpan = span;
                    bestLeft = start;
                    bestRight = lastValid;
                    bestPixels = pixels;
                }
            }

            return bestSpan > 0;
        }

        /// <summary>
        /// Scans outward (dir = -1 left or +1 right) up to maxDist pixels from a detected chevron
        /// to snap onto a crisp thin vertical outer bar border line (uniform top-to-bottom bright vertical stroke).
        /// </summary>
        private static int SnapToOuterVerticalBorder(byte[] buf, int w, int h, int stride, int bpp, int startX, int dir, int maxDist)
        {
            int y0 = Math.Max(1, h / 8);
            int y1 = Math.Min(h - 1, Math.Max(y0 + 2, (h * 7) / 8));
            int rows = Math.Max(1, y1 - y0);
            int bestX = startX;
            double bestPeak = 0.0;

            for (int d = 4; d <= maxDist; d++)
            {
                int x = startX + dir * d;
                if (x < 1 || x >= w - 1) break;
                double sumL = 0.0, sumSq = 0.0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    double l = 0.299 * buf[idx + 2] + 0.587 * buf[idx + 1] + 0.114 * buf[idx];
                    sumL += l;
                    sumSq += l * l;
                }
                double meanL = sumL / rows;
                double stdL = Math.Sqrt(Math.Max(0.0, (sumSq / rows) - (meanL * meanL)));
                // Outer vertical bar border is bright (meanL >= 105) AND uniform top-to-bottom (stdL < 18)!
                if (meanL >= 105.0 && stdL < 18.0 && meanL > bestPeak)
                {
                    bestPeak = meanL;
                    bestX = x;
                }
            }
            return bestX;
        }

        private static bool FindContrastTargetLine(byte[] buf, int w, int h, int stride, int bpp,
            double minContrast, int skipEdgeLeft, int skipEdgeRight,
            bool isDualEdgeBar, int[] box1ColHits, int[] box2ColHits,
            bool rodHasRed, bool rodHasGreen, bool rodHasBlue, double preferTargetX, bool ignoreForeignVfx, out double bestX)
        {
            bestX = 0;
            if (w < 30 || h < 6) return false;

            var colR = new double[w];
            var colG = new double[w];
            var colB = new double[w];
            var colCnt = new int[w];
            var topR = new double[w];
            var topG = new double[w];
            var topB = new double[w];
            var topCnt = new int[w];
            var botR = new double[w];
            var botG = new double[w];
            var botB = new double[w];
            var botCnt = new int[w];
            var colLumaSum = new double[w];
            var colLumaSq = new double[w];
            int y0 = Math.Max(1, h / 8);
            int y1 = Math.Min(h - 1, Math.Max(y0 + 2, (h * 7) / 8));
            int yMid = (y0 + y1) / 2;
            int rows = Math.Max(1, y1 - y0);

            for (int y = y0; y < y1; y++)
            {
                int rowOff = y * stride;
                bool isTop = y < yMid;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowOff + x * bpp;
                    byte pb = buf[idx];
                    byte pg = buf[idx + 1];
                    byte pr = buf[idx + 2];
                    // Exclude vivid foreign-hue slash pixels (Rage red / Piercing blue / Spooky green) when not tracking a boss-tinted bar!
                    if (ignoreForeignVfx && IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue))
                        continue;

                    colB[x] += pb;
                    colG[x] += pg;
                    colR[x] += pr;
                    colCnt[x]++;
                    if (isTop) { topB[x] += pb; topG[x] += pg; topR[x] += pr; topCnt[x]++; }
                    else { botB[x] += pb; botG[x] += pg; botR[x] += pr; botCnt[x]++; }

                    double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                    colLumaSum[x] += lum;
                    colLumaSq[x] += lum * lum;
                }
            }
            for (int x = 0; x < w; x++)
            {
                if (colCnt[x] > 0) { colR[x] /= colCnt[x]; colG[x] /= colCnt[x]; colB[x] /= colCnt[x]; }
                if (topCnt[x] > 0) { topR[x] /= topCnt[x]; topG[x] /= topCnt[x]; topB[x] /= topCnt[x]; }
                if (botCnt[x] > 0) { botR[x] /= botCnt[x]; botG[x] /= botCnt[x]; botB[x] /= botCnt[x]; }
            }

            double maxScore = 0;
            double bestRawContrast = 0;
            int bestCol = -1;
            const int delta = 5;
            int minValidRows = Math.Max(2, rows / 2);
            int minHalfRows = Math.Max(1, rows / 4);

            for (int x = 7; x < w - 7; x++)
            {
                if (colCnt[x] < minValidRows || colCnt[x - delta] < minValidRows || colCnt[x + delta] < minValidRows)
                    continue;
                if ((skipEdgeLeft >= 0 && Math.Abs(x - skipEdgeLeft) <= 5)
                 || (skipEdgeRight >= 0 && Math.Abs(x - skipEdgeRight) <= 5))
                    continue;

                double meanL = colLumaSum[x] / colCnt[x];
                double varL = Math.Max(0.0, (colLumaSq[x] / colCnt[x]) - (meanL * meanL));
                double stdL = Math.Sqrt(varL);

                // On Dual-Edge bars, skip chevron columns & non-uniform diagonal/star shapes!
                if (isDualEdgeBar)
                {
                    if (skipEdgeLeft >= 0 && x > skipEdgeLeft && x < skipEdgeLeft + 44 && box1ColHits != null && box1ColHits[x] >= 2)
                        continue;
                    if (skipEdgeRight >= 0 && x < skipEdgeRight && x > skipEdgeRight - 44 && box2ColHits != null && box2ColHits[x] >= 2)
                        continue;

                    if (stdL > 30.0) continue; // Real fish line is straight top-to-bottom (low vertical std!)
                    if (colB[x] > colR[x] + 18.0 && meanL > 110.0) continue; // Ignore bright lavender center star flare
                }

                double dL = Math.Sqrt(
                    (colR[x] - colR[x - delta]) * (colR[x] - colR[x - delta]) +
                    (colG[x] - colG[x - delta]) * (colG[x] - colG[x - delta]) +
                    (colB[x] - colB[x - delta]) * (colB[x] - colB[x - delta]));
                double dR = Math.Sqrt(
                    (colR[x] - colR[x + delta]) * (colR[x] - colR[x + delta]) +
                    (colG[x] - colG[x + delta]) * (colG[x] - colG[x + delta]) +
                    (colB[x] - colB[x + delta]) * (colB[x] - colB[x + delta]));
                double d = Math.Min(dL, dR);

                // Diagonal Slash & Partial-Height Arrow Immunity:
                // Real fish target lines span BOTH top & bottom halves cleanly, whereas diagonal '\'/'/' slashes
                // only illuminate one half at any off-center column x!
                if (!isDualEdgeBar && topCnt[x] >= minHalfRows && botCnt[x] >= minHalfRows
                    && topCnt[x - delta] >= minHalfRows && topCnt[x + delta] >= minHalfRows
                    && botCnt[x - delta] >= minHalfRows && botCnt[x + delta] >= minHalfRows)
                {
                    double dtL = Math.Sqrt(
                        (topR[x] - topR[x - delta]) * (topR[x] - topR[x - delta]) +
                        (topG[x] - topG[x - delta]) * (topG[x] - topG[x - delta]) +
                        (topB[x] - topB[x - delta]) * (topB[x] - topB[x - delta]));
                    double dtR = Math.Sqrt(
                        (topR[x] - topR[x + delta]) * (topR[x] - topR[x + delta]) +
                        (topG[x] - topG[x + delta]) * (topG[x] - topG[x + delta]) +
                        (topB[x] - topB[x + delta]) * (topB[x] - topB[x + delta]));
                    double dbL = Math.Sqrt(
                        (botR[x] - botR[x - delta]) * (botR[x] - botR[x - delta]) +
                        (botG[x] - botG[x - delta]) * (botG[x] - botG[x - delta]) +
                        (botB[x] - botB[x - delta]) * (botB[x] - botB[x - delta]));
                    double dbR = Math.Sqrt(
                        (botR[x] - botR[x + delta]) * (botR[x] - botR[x + delta]) +
                        (botG[x] - botG[x + delta]) * (botG[x] - botG[x + delta]) +
                        (botB[x] - botB[x + delta]) * (botB[x] - botB[x + delta]));
                    double halfMin = Math.Min(Math.Min(dtL, dtR), Math.Min(dbL, dbR));
                    if (halfMin < minContrast * 0.45)
                        d *= 0.35; // Penalize diagonal slashes / partial icons that only hit top OR bottom half!
                }

                if (!isDualEdgeBar && stdL > 26.0)
                    d *= 0.45;

                double score = d;
                // Gentle temporal continuity preference during active fishing so stunned fish stay locked through flashes
                if (preferTargetX >= 0.0)
                {
                    double distPrev = Math.Abs(x - preferTargetX);
                    score *= (1.0 + 0.18 * Math.Exp(-distPrev / 45.0));
                }

                if (score > maxScore)
                {
                    maxScore = score;
                    bestRawContrast = d;
                    bestCol = x;
                }
            }

            if (bestCol >= 0 && bestRawContrast >= minContrast)
            {
                bestX = bestCol;
                return true;
            }
            return false;
        }

        private static bool FindContrastHollowDualEdge(byte[] buf, int w, int h, int stride, int bpp,
            int rodTrackRgb, int[] trackColHits, int minColHeight,
            bool rodHasRed, bool rodHasGreen, bool rodHasBlue,
            bool hasDistinctDualEdges, int boxColor1Rgb, int boxColor2Rgb, out int left, out int right)
        {
            left = 0; right = 0;
            if (w < 80 || h < 8) return false;

            byte kr, kg, kb;
            RodProfile.SplitRgb(rodTrackRgb, out kr, out kg, out kb);
            byte b1r, b1g, b1b, b2r, b2g, b2b;
            RodProfile.SplitRgb(boxColor1Rgb, out b1r, out b1g, out b1b);
            RodProfile.SplitRgb(boxColor2Rgb, out b2r, out b2g, out b2b);
            int y0 = Math.Max(1, h / 8);
            int y1 = Math.Min(h - 1, h - Math.Max(1, h / 8));
            int bandH = Math.Max(4, y1 - y0);
            int minHits = Math.Max(4, (int)(bandH * 0.55));
            int minEdgeDistSq = hasDistinctDualEdges ? (26 * 26) : (36 * 36);

            var isEdgeCol = new bool[w];
            var colR = new double[w];
            var colG = new double[w];
            var colB = new double[w];

            for (int x = 0; x < w; x++)
            {
                int hits = 0;
                double sr = 0, sg = 0, sb = 0, sl = 0, sl2 = 0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    byte pb = buf[idx], pg = buf[idx + 1], pr = buf[idx + 2];
                    if (IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue)) continue;
                    int dr = pr - kr, dg = pg - kg, db = pb - kb;
                    if (dr * dr + dg * dg + db * db >= minEdgeDistSq)
                    {
                        hits++;
                        sr += pr; sg += pg; sb += pb;
                        double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                        sl += lum; sl2 += lum * lum;
                    }
                }
                if (hits >= minHits)
                {
                    double meanL = sl / hits;
                    double stdL = Math.Sqrt(Math.Max(0.0, (sl2 / hits) - meanL * meanL));
                    if (stdL <= 28.0)
                    {
                        isEdgeCol[x] = true;
                        colR[x] = sr / hits;
                        colG[x] = sg / hits;
                        colB[x] = sb / hits;
                    }
                }
            }

            // Collect thin vertical border runs (2..26px wide)
            var runs = new System.Collections.Generic.List<Tuple<int, int>>();
            int rs = -1;
            for (int x = 0; x < w; x++)
            {
                if (isEdgeCol[x] && rs < 0) rs = x;
                else if (!isEdgeCol[x] && rs >= 0)
                {
                    int rw = x - rs;
                    if (rw >= 2 && rw <= 26) runs.Add(Tuple.Create(rs, x - 1));
                    rs = -1;
                }
            }
            if (rs >= 0)
            {
                int rw = w - rs;
                if (rw >= 2 && rw <= 26) runs.Add(Tuple.Create(rs, w - 1));
            }
            if (runs.Count < 2) return false;

            int bestSpan = -1;
            int bestL = -1, bestR = -1;
            for (int a = 0; a < runs.Count; a++)
            {
                int am = (runs[a].Item1 + runs[a].Item2) / 2;
                byte ar = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colR[am])));
                byte ag = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colG[am])));
                byte ab = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colB[am])));
                for (int b = a + 1; b < runs.Count; b++)
                {
                    int span = runs[b].Item2 - runs[a].Item1 + 1;
                    if (span < 60 || span > (int)(w * 0.92)) continue;
                    int bm = (runs[b].Item1 + runs[b].Item2) / 2;
                    double cd = Math.Sqrt(
                        (colR[am] - colR[bm]) * (colR[am] - colR[bm]) +
                        (colG[am] - colG[bm]) * (colG[am] - colG[bm]) +
                        (colB[am] - colB[bm]) * (colB[am] - colB[bm]));
                    bool pairMatches = cd <= 55.0;
                    if (!pairMatches && hasDistinctDualEdges)
                    {
                        byte br = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colR[bm])));
                        byte bg = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colG[bm])));
                        byte bb = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(colB[bm])));
                        bool match12 = ChromaticityDistance(ar, ag, ab, b1r, b1g, b1b) <= 58.0 &&
                                       ChromaticityDistance(br, bg, bb, b2r, b2g, b2b) <= 58.0;
                        bool match21 = ChromaticityDistance(ar, ag, ab, b2r, b2g, b2b) <= 58.0 &&
                                       ChromaticityDistance(br, bg, bb, b1r, b1g, b1b) <= 58.0;
                        pairMatches = match12 || match21;
                    }
                    if (!pairMatches) continue;

                    int inStart = runs[a].Item2 + 10;
                    int inEnd = runs[b].Item1 - 10;
                    if (inEnd <= inStart) continue;
                    int trkCols = 0;
                    int inTot = inEnd - inStart + 1;
                    for (int x = inStart; x <= inEnd; x++)
                    {
                        if (trackColHits[x] >= minColHeight) trkCols++;
                    }
                    if ((double)trkCols / inTot >= 0.45 && span > bestSpan)
                    {
                        bestSpan = span;
                        bestL = runs[a].Item1;
                        bestR = runs[b].Item2;
                    }
                }
            }

            if (bestL >= 0 && bestR > bestL)
            {
                left = bestL;
                right = bestR;
                return true;
            }
            return false;
        }

        private static byte MedianSmall(byte[] vals, int count)
        {
            // Ultra-fast zero-GC insertion sort for small column slices (~10-24 pixels)
            for (int i = 1; i < count; i++)
            {
                byte key = vals[i];
                int j = i - 1;
                while (j >= 0 && vals[j] > key)
                {
                    vals[j + 1] = vals[j];
                    j--;
                }
                vals[j + 1] = key;
            }
            return vals[count / 2];
        }

        /// <summary>
        /// Self-calibrating per-column median contrast box detector:
        ///  1. Excludes vivid foreign-hue slash VFX (Rage red, Piercing blue, Spooky green)
        ///  2. Computes per-column vertical MEDIAN RGB -> naturally erases diagonal '\'/'/' slashes!
        ///  3. Measures the live outer track background from the darkest 35% of valid columns ->
        ///     tracks BOTH semi-transparent dimmed bars (gray/brown/green-tinted!) AND glowing buff tracks (Fabulous 3-slash aura!)
        ///  4. Bridges foreign-VFX slash occlusions up to 42px so thick slashes NEVER split the control bar!
        /// </summary>
        private static bool HasAdjacentVfx(int[] vfxColHits, int edgeX, int dir, int vfxThreshold)
        {
            if (vfxColHits == null) return false;
            int w = vfxColHits.Length;
            int hits = 0;
            for (int d = 1; d <= 10; d++)
            {
                int x = edgeX + dir * d;
                if (x < 0 || x >= w) break;
                if (vfxColHits[x] >= vfxThreshold) hits++;
            }
            return hits >= 3;
        }

        private bool TryCompensateBoxEdges(int w, double nowSec, bool enhancedTracking,
            int[] vfxColHits, int vfxThreshold, ref double boxLeft, ref double boxRight)
        {
            if (!enhancedTracking || _estimatedBoxLength < 36.0 || (nowSec - _lastBoxTimestampSec) >= 0.35)
                return false;
            double len = boxRight - boxLeft + 1.0;
            if (len >= _estimatedBoxLength * 0.96 || len < _estimatedBoxLength * 0.42)
                return false;

            int edgeMargin = Math.Max(3, w / 155);
            bool leftViewport = boxLeft <= edgeMargin;
            bool rightViewport = boxRight >= w - 1 - edgeMargin;
            bool leftVfx = !leftViewport && HasAdjacentVfx(vfxColHits, (int)Math.Round(boxLeft), -1, vfxThreshold);
            bool rightVfx = !rightViewport && HasAdjacentVfx(vfxColHits, (int)Math.Round(boxRight), +1, vfxThreshold);
            bool leftLost = leftViewport || leftVfx;
            bool rightLost = rightViewport || rightVfx;
            if (!(leftLost ^ rightLost)) return false;

            if (leftLost)
            {
                double newLeft = boxRight - _estimatedBoxLength + 1.0;
                if (leftVfx && !leftViewport) newLeft = Math.Max(0.0, newLeft);
                boxLeft = newLeft;
            }
            else
            {
                double newRight = boxLeft + _estimatedBoxLength - 1.0;
                if (rightVfx && !rightViewport) newRight = Math.Min(w - 1.0, newRight);
                boxRight = newRight;
            }
            return true;
        }

        private static bool EvaluateOuterTrackSide(byte[] buf, int h, int stride, int bpp,
            int xStart, int xEnd, out double medLuma, out double medSat, out double medVStd, out double hSpread)
        {
            medLuma = 255.0; medSat = 255.0; medVStd = 255.0; hSpread = 255.0;
            int avail = xEnd - xStart + 1;
            if (avail < 20 || h < 8) return false;
            int y0 = Math.Max(2, h / 4);
            int y1 = Math.Min(h - 2, Math.Max(y0 + 4, (h * 3) / 4));
            int rows = y1 - y0;
            if (rows < 4) return false;

            int step = Math.Max(1, avail / 24);
            var stds = new double[28];
            var lumas = new double[28];
            var sats = new double[28];
            var rVals = new double[28];
            var gVals = new double[28];
            var bVals = new double[28];
            int count = 0;

            for (int x = xStart; x <= xEnd && count < 28; x += step)
            {
                double sumL = 0, sumSq = 0, sr = 0, sg = 0, sb = 0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    byte pb = buf[idx], pg = buf[idx + 1], pr = buf[idx + 2];
                    double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                    sumL += lum;
                    sumSq += lum * lum;
                    sr += pr; sg += pg; sb += pb;
                }
                double meanL = sumL / rows;
                double mr = sr / rows, mg = sg / rows, mb = sb / rows;
                lumas[count] = meanL;
                stds[count] = Math.Sqrt(Math.Max(0.0, (sumSq / rows) - meanL * meanL));
                sats[count] = Math.Max(mr, Math.Max(mg, mb)) - Math.Min(mr, Math.Min(mg, mb));
                rVals[count] = mr; gVals[count] = mg; bVals[count] = mb;
                count++;
            }
            if (count < 6) return false;

            Array.Sort(stds, 0, count);
            Array.Sort(lumas, 0, count);
            Array.Sort(sats, 0, count);
            Array.Sort(rVals, 0, count);
            Array.Sort(gVals, 0, count);
            Array.Sort(bVals, 0, count);

            medVStd = stds[count / 2];
            medLuma = lumas[count / 2];
            medSat = sats[count / 2];
            double medR = rVals[count / 2], medG = gVals[count / 2], medB = bVals[count / 2];
            double spread = 0.0;
            for (int i = 0; i < count; i++)
                spread += Math.Abs(rVals[i] - medR) + Math.Abs(gVals[i] - medG) + Math.Abs(bVals[i] - medB);
            hSpread = spread / (count * 3.0);
            return true;
        }

        private static double ComputeOuterTrackMaxLuma(RodProfile rod, bool allowColoredTrack)
        {
            if (!allowColoredTrack) return 108.0;
            if (rod != null && rod.HasCustomUi && rod.TrackColor > 0)
            {
                byte kr, kg, kb;
                RodProfile.SplitRgb(rod.TrackColor, out kr, out kg, out kb);
                double trLum = 0.299 * kr + 0.587 * kg + 0.114 * kb;
                if (trLum > 100.0)
                    return Math.Min(245.0, trLum + 38.0);
            }
            return 125.0;
        }

        /// <summary>
        /// Checks whether the strip outside the slider box forms a dark, vertically flat horizontal UI track:
        ///  - Handles translucent Default UI gray tracks (~#3A3A3A-#494949 over bright snow/water) & one-sided slash tints
        ///  - Handles glowing Custom UI buff tracks (e.g. Fabulous 3-slash lilac aura) and bright Custom UI tracks
        ///  - Rejects bright white snow, cyan ocean water, blue sea foam, and mixed dark-fish + snow scenery!
        /// </summary>
        private static bool HasUniformOuterTrack(byte[] buf, int w, int h, int stride, int bpp,
            int boxLeft, int boxRight, bool allowColoredTrack, bool requireBothSides = false, double maxLumaOverride = -1.0)
        {
            if (w < 60 || h < 8) return false;
            int leftEnd = Math.Max(-1, boxLeft - 8);
            int rightStart = Math.Min(w, boxRight + 8);
            double lL, lSat, lStd, lSpr, rL, rSat, rStd, rSpr;
            bool hasLeft = EvaluateOuterTrackSide(buf, h, stride, bpp, 0, leftEnd, out lL, out lSat, out lStd, out lSpr);
            bool hasRight = EvaluateOuterTrackSide(buf, h, stride, bpp, rightStart, w - 1, out rL, out rSat, out rStd, out rSpr);
            if (!hasLeft && !hasRight) return false;

            double maxLuma = maxLumaOverride > 0.0 ? maxLumaOverride : (allowColoredTrack ? 125.0 : 108.0);
            double maxSat = allowColoredTrack ? (maxLuma > 135.0 ? 150.0 : 90.0) : 28.0;

            bool leftClean = hasLeft && lL <= maxLuma && lSat <= maxSat && lStd <= 16.0 && lSpr <= 24.0;
            bool rightClean = hasRight && rL <= maxLuma && rSat <= maxSat && rStd <= 16.0 && rSpr <= 24.0;
            if (requireBothSides)
                return leftClean && rightClean;
            if (!leftClean && !rightClean) return false;

            // If BOTH sides have substantial visible track (>=36px outside the box), BOTH sides must stay dark
            // (allows a dark red slash tinting one side while cleanly rejecting dark-fish-left + bright-snow-right!).
            bool bigLeft = (leftEnd + 1) >= 36;
            bool bigRight = (w - rightStart) >= 36;
            if (bigLeft && bigRight)
            {
                bool leftDark = hasLeft && lL <= maxLuma && lStd <= 18.0;
                bool rightDark = hasRight && rL <= maxLuma && rStd <= 18.0;
                return leftDark && rightDark;
            }
            return true;
        }

        private static bool HasSmoothUiBoxInterior(byte[] buf, int w, int h, int stride, int bpp, int left, int right, double maxMedianVStd)
        {
            if (h < 10 || right - left < 16) return true;
            int y0 = Math.Max(2, h / 4);
            int y1 = Math.Min(h - 2, Math.Max(y0 + 4, (h * 3) / 4));
            int rows = y1 - y0;
            if (rows < 4) return true;
            int x0 = Math.Max(0, left + 4);
            int x1 = Math.Min(w - 1, right - 4);
            if (x1 <= x0) return true;
            int step = Math.Max(1, (x1 - x0) / 36);
            int cap = ((x1 - x0) / step) + 2;
            var stds = new double[cap];
            int count = 0;
            for (int x = x0; x <= x1; x += step)
            {
                double sum = 0.0, sumSq = 0.0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    double lum = 0.299 * buf[idx + 2] + 0.587 * buf[idx + 1] + 0.114 * buf[idx];
                    sum += lum;
                    sumSq += lum * lum;
                }
                double mean = sum / rows;
                stds[count++] = Math.Sqrt(Math.Max(0.0, (sumSq / rows) - mean * mean));
            }
            if (count == 0) return true;
            Array.Sort(stds, 0, count);
            return stds[count / 2] <= maxMedianVStd;
        }

        private static int ComputeMaxBoxSaturation(RodProfile rod)
        {
            int maxSat = 0;
            int[] boxes = { rod.BoxColor1, rod.BoxColor2, rod.BoxColor3 };
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] <= 0) continue;
                byte r, g, b;
                RodProfile.SplitRgb(boxes[i], out r, out g, out b);
                int sat = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
                if (sat > maxSat) maxSat = sat;
            }
            return maxSat;
        }

        private static bool HasFullVerticalUiBarHeight(byte[] buf, int w, int h, int stride, int bpp,
            int left, int right, byte bgR, byte bgG, byte bgB, double minDist, bool darkerThanBg, double bgLuma, double minHeightRatio)
        {
            if (h < 10 || right - left < 12) return true;
            // Measure actual vertical height of the dark outer track band (so vertically padded FishAreas like 48-50px
            // around a 28px bar compare bar height against the 28px track band, while thin 20px Power bars inside a
            // 36px dark background still score 20/36 = 55.6% < 64% and reject cleanly!).
            int effectiveBandH = h;
            var trackHeights = new int[16];
            int tCnt = 0;
            int outerLeftEnd = left - 6;
            int outerRightStart = right + 6;
            for (int side = 0; side < 2; side++)
            {
                int sx0 = side == 0 ? 2 : outerRightStart;
                int sx1 = side == 0 ? outerLeftEnd : (w - 3);
                if (sx1 - sx0 < 6) continue;
                int sStep = Math.Max(1, (sx1 - sx0) / 8);
                for (int x = sx0; x <= sx1 && tCnt < 16; x += sStep)
                {
                    int bgRows = 0;
                    for (int y = 0; y < h; y++)
                    {
                        int idx = y * stride + x * bpp;
                        int dr = buf[idx + 2] - bgR, dg = buf[idx + 1] - bgG, db = buf[idx] - bgB;
                        if (dr * dr + dg * dg + db * db <= 28 * 28) bgRows++;
                    }
                    if (bgRows >= h / 3) trackHeights[tCnt++] = bgRows;
                }
            }
            if (tCnt >= 3)
            {
                Array.Sort(trackHeights, 0, tCnt);
                effectiveBandH = Math.Max(Math.Max(10, h / 2), Math.Min(h, trackHeights[tCnt / 2]));
            }

            int x0 = Math.Max(0, left + 4);
            int x1 = Math.Min(w - 1, right - 4);
            if (x1 <= x0) return true;
            int step = Math.Max(1, (x1 - x0) / 24);
            var fills = new int[28];
            int count = 0;
            double minDistSq = minDist * minDist;
            for (int x = x0; x <= x1 && count < 28; x += step)
            {
                int hitRows = 0;
                for (int y = 0; y < h; y++)
                {
                    int idx = y * stride + x * bpp;
                    byte pb = buf[idx], pg = buf[idx + 1], pr = buf[idx + 2];
                    double dr = pr - bgR, dg = pg - bgG, db = pb - bgB;
                    if (dr * dr + dg * dg + db * db >= minDistSq)
                    {
                        if (!darkerThanBg || (0.299 * pr + 0.587 * pg + 0.114 * pb) < bgLuma - 10.0)
                            hitRows++;
                    }
                }
                fills[count++] = hitRows;
            }
            if (count == 0) return true;
            Array.Sort(fills, 0, count);
            return fills[count / 2] >= (int)Math.Ceiling(effectiveBandH * minHeightRatio);
        }

        private static bool TryComputeEdgeMedian(byte[] colR, byte[] colG, byte[] colB, bool[] vfxCol,
            int startX, int endX, out byte medR, out byte medG, out byte medB)
        {
            medR = medG = medB = 0;
            int span = endX - startX + 1;
            if (span < 4) return false;
            var rs = new byte[span];
            var gs = new byte[span];
            var bs = new byte[span];
            int n = 0;
            for (int x = startX; x <= endX; x++)
            {
                if (vfxCol[x]) continue;
                rs[n] = colR[x]; gs[n] = colG[x]; bs[n] = colB[x];
                n++;
            }
            if (n < 4) return false;
            Array.Sort(rs, 0, n);
            Array.Sort(gs, 0, n);
            Array.Sort(bs, 0, n);
            medR = rs[n / 2]; medG = gs[n / 2]; medB = bs[n / 2];
            return true;
        }

        private static bool FindAdaptiveContrastSliderBox(byte[] buf, int w, int h, int stride, int bpp,
            int rodTrackRgb, bool rodHasRed, bool rodHasGreen, bool rodHasBlue,
            int rodMaxBoxSat, bool requireTrackLikeBg, bool strictColdStart,
            bool allowBossHue, bool allowDeepDim, bool requireFullHeight, int minBossSpan, bool allowWideBarBg,
            bool strictNeutralBg, out int left, out int right, out bool usedDarkBar)
        {
            left = 0; right = 0; usedDarkBar = false;
            if (w < 40 || h < 6) return false;

            int y0 = h / 4;
            int y1 = Math.Max(y0 + 2, (h * 3) / 4);
            int bandH = y1 - y0;
            int minValidPerCol = Math.Max(2, (bandH * 2) / 5);

            var colR = new byte[w];
            var colG = new byte[w];
            var colB = new byte[w];
            var vfxCol = new bool[w];
            var validLumas = new double[w];
            var validIdx = new int[w];
            int validCount = 0;

            var tmpR = new byte[bandH];
            var tmpG = new byte[bandH];
            var tmpB = new byte[bandH];

            for (int x = 0; x < w; x++)
            {
                int n = 0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    byte pb = buf[idx];
                    byte pg = buf[idx + 1];
                    byte pr = buf[idx + 2];
                    if (!allowBossHue && IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue))
                        continue;
                    tmpR[n] = pr;
                    tmpG[n] = pg;
                    tmpB[n] = pb;
                    n++;
                }

                if (n < minValidPerCol)
                {
                    vfxCol[x] = true;
                }
                else
                {
                    byte mr = MedianSmall(tmpR, n);
                    byte mg = MedianSmall(tmpG, n);
                    byte mb = MedianSmall(tmpB, n);
                    colR[x] = mr;
                    colG[x] = mg;
                    colB[x] = mb;
                    validLumas[validCount] = 0.299 * mr + 0.587 * mg + 0.114 * mb;
                    validIdx[validCount] = x;
                    validCount++;
                }
            }

            if (validCount < (w * 35) / 100) return false;

            // Sort valid column indices by luma to find the live outer track baseline:
            // keep proven v1.0.11 35% baseline by default (immune to 50-120px dark avatar/rock shadows under the
            // semi-transparent Roblox track!), and use 15% ONLY when allowWideBarBg proves a wide high-Control bar!
            Array.Sort(validLumas, validIdx, 0, validCount);
            int bgPct = allowWideBarBg ? 15 : 35;
            int bgCount = Math.Max(10, (validCount * bgPct) / 100);
            if (bgCount > validCount) bgCount = validCount;

            var bgRs = new byte[bgCount];
            var bgGs = new byte[bgCount];
            var bgBs = new byte[bgCount];
            for (int i = 0; i < bgCount; i++)
            {
                int cx = validIdx[i];
                bgRs[i] = colR[cx];
                bgGs[i] = colG[cx];
                bgBs[i] = colB[cx];
            }
            Array.Sort(bgRs);
            Array.Sort(bgGs);
            Array.Sort(bgBs);
            byte bgR = bgRs[bgCount / 2];
            byte bgG = bgGs[bgCount / 2];
            byte bgB = bgBs[bgCount / 2];
            double bgLuma = 0.299 * bgR + 0.587 * bgG + 0.114 * bgB;

            // Darker-than-track boss control bar check (e.g. Dreadfin BLACK control bar inside a normal track):
            // STRICT wall-inversion safety: NEVER trigger on a single-edge dimmed white bar (luma ~70-105) over dark water!
            // Require EITHER both outer margins match hiBg (bar cleanly framed inside track) OR hiBg literally matches
            // rod.TrackColor within <=18 RGB (so a dimmed white bar like (92,92,92) at the left wall can NEVER invert!).
            bool useDarkBarOnTrack = false;
            if (bgLuma <= 22.0 && validCount >= (w * 60) / 100)
            {
                int hiStart = (validCount * 85) / 100;
                int hiEnd = Math.Min(validCount, (validCount * 97) / 100);
                int hiCount = hiEnd - hiStart;
                if (hiCount >= 10)
                {
                    var hiRs = new byte[hiCount];
                    var hiGs = new byte[hiCount];
                    var hiBs = new byte[hiCount];
                    for (int i = 0; i < hiCount; i++)
                    {
                        int cx = validIdx[hiStart + i];
                        hiRs[i] = colR[cx]; hiGs[i] = colG[cx]; hiBs[i] = colB[cx];
                    }
                    Array.Sort(hiRs); Array.Sort(hiGs); Array.Sort(hiBs);
                    byte hiR = hiRs[hiCount / 2], hiG = hiGs[hiCount / 2], hiB = hiBs[hiCount / 2];
                    double hiLuma = 0.299 * hiR + 0.587 * hiG + 0.114 * hiB;
                    int hiSat = Math.Max(hiR, Math.Max(hiG, hiB)) - Math.Min(hiR, Math.Min(hiG, hiB));
                    double darkToHiDist = Math.Sqrt((hiR - bgR) * (hiR - bgR) + (hiG - bgG) * (hiG - bgG) + (hiB - bgB) * (hiB - bgB));
                    double hiMaxLuma = strictNeutralBg ? 62.0 : 88.0;
                    int hiMaxSat = strictNeutralBg ? 22 : 38;
                    if (hiLuma >= 32.0 && hiLuma <= hiMaxLuma && hiSat <= hiMaxSat && darkToHiDist >= 18.0)
                    {
                        double hiSpreadSum = 0.0;
                        for (int i = 0; i < hiCount; i++)
                        {
                            int cx = validIdx[hiStart + i];
                            hiSpreadSum += Math.Abs(colR[cx] - hiR) + Math.Abs(colG[cx] - hiG) + Math.Abs(colB[cx] - hiB);
                        }
                        if ((hiSpreadSum / (hiCount * 3.0)) <= 12.0)
                        {
                            int edgeW = Math.Max(8, w / 16);
                            byte lR, lG, lB, rR, rG, rB;
                            bool hasL = TryComputeEdgeMedian(colR, colG, colB, vfxCol, 0, Math.Min(w - 1, edgeW - 1), out lR, out lG, out lB);
                            bool hasR = TryComputeEdgeMedian(colR, colG, colB, vfxCol, Math.Max(0, w - edgeW), w - 1, out rR, out rG, out rB);
                            double dL = hasL ? Math.Sqrt((lR - hiR) * (lR - hiR) + (lG - hiG) * (lG - hiG) + (lB - hiB) * (lB - hiB)) : 999.0;
                            double dR = hasR ? Math.Sqrt((rR - hiR) * (rR - hiR) + (rG - hiG) * (rG - hiG) + (rB - hiB) * (rB - hiB)) : 999.0;
                            bool bothEdgesMatchTrack = hasL && hasR && dL <= 16.0 && dR <= 16.0;
                            bool oneEdgeMatchesExactRodTrack = (dL <= 16.0 || dR <= 16.0) && rodTrackRgb > 0 &&
                                RodProfile.ColorDistance((hiR << 16) | (hiG << 8) | hiB, rodTrackRgb) <= 18.0 &&
                                RodProfile.ColorDistance((bgR << 16) | (bgG << 8) | bgB, rodTrackRgb) >= 30.0;
                            if (bothEdgesMatchTrack || oneEdgeMatchesExactRodTrack)
                            {
                                bgR = hiR; bgG = hiG; bgB = hiB;
                                bgLuma = hiLuma;
                                useDarkBarOnTrack = true;
                            }
                        }
                    }
                }
            }

            if (requireTrackLikeBg)
            {
                // Empty post-catch ocean/terrain safeguard:
                // Ensure the measured background actually looks like a smooth UI track (dark/low-sat or near rodTrackRgb),
                // NEVER bright blue ocean water, white snow, or noisy 3D terrain!
                int bgSat = Math.Max(bgR, Math.Max(bgG, bgB)) - Math.Min(bgR, Math.Min(bgG, bgB));
                double distToRodTrack = rodTrackRgb > 0
                    ? RodProfile.ColorDistance((bgR << 16) | (bgG << 8) | bgB, rodTrackRgb)
                    : 999.0;
                int maxBgSat = strictNeutralBg ? 26 : ((allowBossHue && !strictColdStart) ? 58 : 52);
                if (bgLuma > 115.0 && distToRodTrack > 75.0) return false;
                if (bgSat > maxBgSat && distToRodTrack > 65.0) return false;

                if (!useDarkBarOnTrack)
                {
                    double spreadSum = 0.0;
                    for (int i = 0; i < bgCount; i++)
                    {
                        int cx = validIdx[i];
                        spreadSum += Math.Abs(colR[cx] - bgR) + Math.Abs(colG[cx] - bgG) + Math.Abs(colB[cx] - bgB);
                    }
                    if ((spreadSum / (bgCount * 3.0)) > 24.0) return false;
                }
            }

            var distBg = new double[w];
            var validDists = new double[validCount];
            for (int i = 0; i < validCount; i++)
            {
                int cx = validIdx[i];
                double colLuma = 0.299 * colR[cx] + 0.587 * colG[cx] + 0.114 * colB[cx];
                double d = 0.0;
                if (!useDarkBarOnTrack || colLuma < bgLuma - 10.0)
                {
                    double dr = colR[cx] - bgR;
                    double dg = colG[cx] - bgG;
                    double db = colB[cx] - bgB;
                    d = Math.Sqrt(dr * dr + dg * dg + db * db);
                }
                distBg[cx] = d;
                validDists[i] = d;
            }

            Array.Sort(validDists);
            // During active fishing (allowDeepDim), sample the 97th percentile so -70% Leviathan shrunk bars
            // (down to ~3.5-7% width = 28-55px) still register while thin 6px fish lines (~0.8%) stay ignored!
            int peakIdx = allowDeepDim
                ? Math.Min(validCount - 1, (validCount * 97) / 100)
                : ((validCount * 92) / 100);
            double peakDist = validDists[peakIdx];
            double minPeakDist = allowDeepDim ? 16.5 : 26.0;
            if (peakDist < minPeakDist) return false;

            double threshFloor = allowDeepDim ? 15.5 : 25.0;
            double thresh = Math.Max(threshFloor, Math.Min(72.0, peakDist * 0.42));
            int bestSpan = 0;
            int bestL = 0, bestR = 0;
            int vfxBridge = Math.Max(42, w / 16);

            int pos = 0;
            while (pos < w)
            {
                if (vfxCol[pos] || distBg[pos] <= thresh) { pos++; continue; }
                int start = pos;
                int lastValid = pos;
                int normalGap = 0;
                int vfxGap = 0;
                while (pos < w)
                {
                    if (!vfxCol[pos] && distBg[pos] > thresh)
                    {
                        lastValid = pos;
                        normalGap = 0;
                        vfxGap = 0;
                    }
                    else if (vfxCol[pos])
                    {
                        vfxGap++;
                        if (vfxGap > vfxBridge) break;
                    }
                    else
                    {
                        normalGap++;
                        if (normalGap > 14) break;
                    }
                    pos++;
                }

                int span = lastValid - start + 1;
                if (span > bestSpan)
                {
                    bestSpan = span;
                    bestL = start;
                    bestR = lastValid;
                }
            }

            int minSpan = allowBossHue ? Math.Max(42, minBossSpan) : (allowDeepDim ? 16 : 24);
            int maxSpan = useDarkBarOnTrack ? (int)(w * 0.86) : (int)(w * 0.90);
            if (bestSpan >= minSpan && bestSpan <= maxSpan)
            {
                // Solid-bar horizontal continuity guard: a real solid control bar split by the Fish Line has at most
                // 1-2 dark gaps (>=72% solid non-VFX columns), whereas white caught-banner / bait text ("You just caught...",
                // "Luminous Larva") bridged across 3px letter spaces has 6-40 separate alternating gaps!
                if (bestSpan >= 40)
                {
                    int nonVfxSpanCols = 0, gapRuns = 0;
                    bool inGap = false;
                    for (int x = bestL; x <= bestR; x++)
                    {
                        if (vfxCol[x]) { inGap = false; continue; }
                        nonVfxSpanCols++;
                        if (distBg[x] > thresh) inGap = false;
                        else if (!inGap) { gapRuns++; inGap = true; }
                    }
                    if (gapRuns > 3) return false;
                    // Also count solid ratio against boxValid below
                    if (nonVfxSpanCols > 0)
                    {
                        int solidHits = 0;
                        for (int x = bestL; x <= bestR; x++)
                            if (!vfxCol[x] && distBg[x] > thresh) solidHits++;
                        if ((double)solidHits / nonVfxSpanCols < 0.72) return false;
                    }
                }
                // Reject non-UI 3D ocean water / neon ability power bars masquerading as a dimmed control bar:
                // measure the candidate bar's median RGB & interior horizontal flatness.
                int boxValid = 0;
                var bRs = new byte[bestSpan];
                var bGs = new byte[bestSpan];
                var bBs = new byte[bestSpan];
                for (int x = bestL; x <= bestR; x++)
                {
                    if (vfxCol[x] || distBg[x] <= thresh) continue;
                    bRs[boxValid] = colR[x];
                    bGs[boxValid] = colG[x];
                    bBs[boxValid] = colB[x];
                    boxValid++;
                }
                int minBoxValid = allowDeepDim ? 10 : 12;
                if (boxValid < minBoxValid) return false;
                Array.Sort(bRs, 0, boxValid);
                Array.Sort(bGs, 0, boxValid);
                Array.Sort(bBs, 0, boxValid);
                byte boxR = bRs[boxValid / 2], boxG = bGs[boxValid / 2], boxB = bBs[boxValid / 2];
                int boxSat = Math.Max(boxR, Math.Max(boxG, boxB)) - Math.Min(boxR, Math.Min(boxG, boxB));

                if (!allowBossHue)
                {
                    // Non-cyan/non-blue rods (Default UI, Fabulous, etc.) NEVER have vivid cyan/turquoise ocean water as their bar!
                    if (!rodHasBlue && !rodHasGreen && (boxB - boxR) >= 48 && (boxG - boxR) >= 36)
                        return false;
                    // Neutral/low-saturation rods (Default UI white/gray, even semi-transparently tinted) never have vivid neon/purple/cyan bars!
                    if (rodMaxBoxSat < 45 && boxSat > 60)
                        return false;
                }

                // Boss-tinted & dark-bar candidates MUST span full vertical bar height relative to the outer track band,
                // separating genuine Fisch control bars (~72-100%) from thin horizontal meters like the 55.2% Power bar!
                if (requireFullHeight || useDarkBarOnTrack)
                {
                    double minRatio = (strictColdStart || !allowDeepDim) ? 0.64 : 0.58;
                    if (!HasFullVerticalUiBarHeight(buf, w, h, stride, bpp, bestL, bestR, bgR, bgG, bgB,
                        Math.Max(14.0, thresh * 0.65), useDarkBarOnTrack, bgLuma, minRatio))
                        return false;
                }

                // Require clean UI-bar horizontal uniformity on cold start, boss-tint, or low-track frames
                // (rejects noisy 3D ocean waves + bait text + held fish belly + split snow-and-ocean scenery after catching).
                if (strictColdStart || requireTrackLikeBg || allowBossHue)
                {
                    if (allowBossHue)
                    {
                        // Evaluate paired (colR[x], colG[x], colB[x]) columns (NEVER the independently sorted bRs/bGs/bBs arrays!):
                        // trimmed 72% interior spread + <=34% outlier cap survives a 28px Rage/Piercing slash crossing
                        // a shrunk 100px boss bar (~28% columns) while still rejecting split white-snow + cyan-ocean (~47%)!
                        var colDevs = new double[boxValid];
                        int farChannelCols = 0;
                        int ci = 0;
                        for (int x = bestL; x <= bestR; x++)
                        {
                            if (vfxCol[x] || distBg[x] <= thresh) continue;
                            int dr = Math.Abs(colR[x] - boxR);
                            int dg = Math.Abs(colG[x] - boxG);
                            int db = Math.Abs(colB[x] - boxB);
                            colDevs[ci++] = (dr + dg + db) / 3.0;
                            if (Math.Max(dr, Math.Max(dg, db)) > 48) farChannelCols++;
                        }
                        if (farChannelCols > (boxValid * 34) / 100)
                            return false;
                        Array.Sort(colDevs, 0, ci);
                        int trimCount = Math.Max(1, (ci * 72) / 100);
                        double trimSum = 0.0;
                        for (int i = 0; i < trimCount; i++) trimSum += colDevs[i];
                        if ((trimSum / trimCount) > (strictColdStart ? 18.0 : 20.0))
                            return false;
                    }
                    else
                    {
                        double maxSpread = strictColdStart ? 22.0 : 28.0;
                        double boxSpread = 0.0;
                        for (int i = 0; i < boxValid; i++)
                            boxSpread += Math.Abs(bRs[i] - boxR) + Math.Abs(bGs[i] - boxG) + Math.Abs(bBs[i] - boxB);
                        if ((boxSpread / (boxValid * 3.0)) > maxSpread)
                            return false;
                    }
                }

                left = bestL;
                right = bestR;
                usedDarkBar = useDarkBarOnTrack;
                return true;
            }
            return false;
        }
    }
}
