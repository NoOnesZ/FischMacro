using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FischMacro
{
    public enum TrackingConfidence { Missing, Predicted, Partial, Confirmed }

    public sealed class TrackingFrameResult
    {
        public bool InferredEdge { get; internal set; }
        public bool Predicted { get; internal set; }
        internal bool UncertainMotion { get; set; }
        public TrackingConfidence Confidence
        {
            get
            {
                if (!BoxFound || !TargetFound) return TrackingConfidence.Missing;
                if (Predicted) return TrackingConfidence.Predicted;
                if (InferredEdge || UncertainMotion || TrackingMode == "DualEdgeInferred" || TrackingMode == "ContrastFallback" ||
                    TrackingMode == "HollowContrast" || TrackingMode == "BoxAnchoredContrast" ||
                    TrackingMode == "TrackAnchoredContrast" || TrackingMode == "OnirifalxDimmed")
                    return TrackingConfidence.Partial;
                return TrackingConfidence.Confirmed;
            }
        }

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
        private readonly double[] _railWidths = new double[5];
        private readonly double[] _sortedWidths = new double[5];
        private int _widthCount, _widthIndex, _newWidthCount;
        private double _lastPairedSec, _newWidth;
        private double _lastVisibleRailSec;
        private double _confidenceTime, _confidenceBox, _confidenceTarget, _confidenceWidth;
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

        // Per-tracker working storage. Contrast passes run sequentially, so they
        // can share the column means, channel samples and sorting buffers.
        private double[] _contrastColR, _contrastColG, _contrastColB;
        private double[] _contrastTopR, _contrastTopG, _contrastTopB;
        private double[] _contrastBotR, _contrastBotG, _contrastBotB;
        private double[] _contrastColLumaSum, _contrastColLumaSq, _contrastStds;
        private double[] _contrastLumas, _contrastSats, _contrastRVals;
        private double[] _contrastGVals, _contrastBVals, _contrastValues;
        private double[] _contrastDistBg;
        private int[] _contrastColCnt, _contrastTopCnt, _contrastBotCnt;
        private int[] _contrastValidIdx;
        private bool[] _contrastIsEdgeCol, _contrastVfxCol;
        private byte[] _contrastSliderR, _contrastSliderG, _contrastSliderB;
        private byte[] _contrastTmpR, _contrastTmpG, _contrastTmpB;
        private byte[] _contrastSampleR, _contrastSampleG, _contrastSampleB;

        private static T[] Scratch<T>(ref T[] buffer, int count)
        {
            if (buffer == null || buffer.Length < count) buffer = new T[count];
            else Array.Clear(buffer, 0, count);
            return buffer;
        }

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
            _dynamics.Clear();
            _activeDynamics = null;
            ResetDelay();
        }

        /// <summary>
        /// Resets per-catch geometry, target continuity, and transient motion state while preserving
        /// online learned rod/resolution bar acceleration across catches for instant Frame-1 braking!
        /// </summary>
        public void ResetCatchState()
        {
            ResetControlMotion();
            _widthIndex = _widthCount = _newWidthCount = 0;
            _lastPairedSec = _lastVisibleRailSec = _confidenceTime = 0;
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
        }

        internal void BeginCatch(TrackingFrameResult frame, double now)
        {
            ResetCatchState();
            if (frame.TrackingMode != "AstraeusRails") return;
            RecordRailWidth(frame.BoxLengthPx, now);
            _lastBoxTimestampSec = _lastTargetTimestampSec = now;
            _lastKnownBoxCenterX = frame.BoxCenterX;
            _lastKnownTargetX = frame.TargetLineX;
            _hasKnownBoxCenter = _hasKnownTarget = true;
        }

        private void RecordRailWidth(double width, double now)
        {
            _railWidths[_widthIndex] = width;
            _widthIndex = (_widthIndex + 1) % _railWidths.Length;
            _widthCount = Math.Min(_widthCount + 1, _railWidths.Length);
            Array.Copy(_railWidths, _sortedWidths, _widthCount);
            Array.Sort(_sortedWidths, 0, _widthCount);
            _estimatedBoxLength = _sortedWidths[_widthCount / 2];
            _lastPairedSec = _lastVisibleRailSec = now;
            _newWidthCount = 0;
        }

        internal void ResetControlMotion()
        {
            _motionCount = 0;
            _lastControlObservationSec = 0;
            _lastThrustSample = 0;
            _hasLastError = false;
            _hasLastBoxCenterForVel = false;
            _sameHoldStartSec = 0.0;
            _accelVelCount = 0;
            _pendingDwellFlip = false;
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
            if (frame.BoxFound && !frame.Predicted) return true;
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

            var observation = AnalyzePixels(buf, w, h, stride, bpp, rod, nowSec, allowContrastFallback,
                globalTolBoost, enhancedTracking, screenDimmed, res);
            if (!observation.BoxFound || !observation.TargetFound) return observation;

            // Sudden changes can still steer a recovery but must not teach the
            // motion model a new acceleration or latency from a single frame.
            double age = nowSec - _confidenceTime;
            if (allowContrastFallback && _confidenceTime > 0 && age > 0 && age < 0.085)
            {
                observation.UncertainMotion |= Math.Abs(observation.BoxLengthPx - _confidenceWidth) > Math.Max(8, _confidenceWidth * 0.10)
                    || Math.Abs(observation.BoxCenterX - _confidenceBox) > w * (0.025 + 1.6 * age)
                    || Math.Abs(observation.TargetLineX - _confidenceTarget) > w * (0.045 + 1.8 * age);
            }
            if (!observation.Predicted)
            {
                _confidenceTime = nowSec;
                _confidenceWidth = observation.BoxLengthPx;
                _confidenceBox = observation.BoxCenterX;
                _confidenceTarget = observation.TargetLineX;
            }
            return observation;
        }

        private TrackingFrameResult AnalyzePixels(byte[] buf, int w, int h, int stride, int bpp, RodProfile rod,
            double nowSec, bool allowContrastFallback, int globalTolBoost, bool enhancedTracking,
            bool screenDimmed, TrackingFrameResult res)
        {
            if (UsesAstraeusPalette(rod) && h >= 12 && w >= 100 &&
                AnalyzeAstraeus(buf, stride, bpp, nowSec, allowContrastFallback, res)) return res;

            // This palette forms one continuous gradient. Its dark half can match
            // the scenery under the translucent track in the generic color scan.
            if (UsesOnirifalxPalette(rod))
            {
                AnalyzeOnirifalxGradient(buf, stride, bpp, nowSec, allowContrastFallback, res,
                    Math.Max(12, Math.Min(42, 22 + rod.TargetLineTolerance + (allowContrastFallback ? globalTolBoost : 0))));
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

            if (FindLargestHorizontalRun(boxColHits, minColHeight, centerGapBridge, vfxColHits, vfxColThreshold, vfxGapBridge, out runLeft, out runRight, out runPixels))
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
                bool defaultTrackOk = rod.HasCustomUi || !hasTrackColor ||
                    fullTrackCoverage >= 0.08 || (candidateLen >= (int)(w * 0.82) && res.TrackCoverage >= 0.03) ||
                    HasUniformOuterTrack(buf, w, h, stride, bpp, runLeft, runRight, false);
                bool interiorOk = rod.HasCustomUi
                    ? (res.TrackCoverage >= 0.15 || hasDistinctDualEdges || HasSmoothUiBoxInterior(buf, w, h, stride, bpp, runLeft, runRight, 34.0))
                    : HasSmoothUiBoxInterior(buf, w, h, stride, bpp, runLeft, runRight, 18.0);
                if (candidateLen >= minRunLen && candidateLen <= (int)(w * 0.94) && runPixels >= minRunPx && avgColFill >= minSolidFill
                    && defaultTrackOk && interiorOk)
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
                if (b1Min < 0 || b2Min < 0)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (b1Min < 0 && box1ColHits[x] >= minColHeight) { b1Min = x; b1Max = x; b1Px += box1ColHits[x]; }
                        else if (box1ColHits[x] >= minColHeight && b1Px < 60) { b1Max = x; b1Px += box1ColHits[x]; }
                        if (box2ColHits[x] >= minColHeight)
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
                res.InferredEdge = clipped;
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
                    {
                        if (_estimatedBoxLength <= 1.0)
                            _estimatedBoxLength = res.BoxLengthPx;
                        else if (Math.Abs(res.BoxLengthPx - _estimatedBoxLength) <= _estimatedBoxLength * 0.35)
                            _estimatedBoxLength = _estimatedBoxLength * 0.86 + res.BoxLengthPx * 0.14;
                    }
                    _lastKnownBoxCenterX = res.BoxCenterX;
                    _hasKnownBoxCenter = true;
                    _lastBoxTimestampSec = nowSec;
                    _boxJumpConfirmCount = 0;
                }
            }

            // 1c. SELF-CALIBRATING MEDIAN CONTRAST BOX (runs BEFORE TargetLine & BEFORE ArrowFallback!):
            //     Uses per-column median RGB (naturally erases diagonal slashes!) + foreign-VFX pixel masking +
            //     live darkest-35% track baseline so it tracks:
            //      - Semi-transparent dimmed bars that absorb background tint (Fabulous #4F4D47, Ruinous brown, Trident green)
            //      - Glowing buff tracks (Fabulous 3-slash lilac aura where track glows #4F4B5A!)
            //      - Thick red/blue/green Rage/Peppermint/Piercing slashes cutting straight across the bar or track!
            // Cold-start only with a real full-height track (>=28% full-height columns) and a real line.
            // Prevents 4px bait-text outlines + held fish shadows + white snow from triggering contrast search while IDLE.
            bool dimDefaultStart = !allowContrastFallback && !rod.HasCustomUi && hasTrackColor &&
                fullTrackCoverage >= 0.28 && targetTotal >= h / 2 && rod.AdaptiveDimming;
            bool dimCustomStart = !allowContrastFallback && screenDimmed && rod.HasCustomUi && hasTrackColor &&
                fullTrackCoverage >= 0.30 && rod.AdaptiveDimming;
            bool canRunContrastBox = !res.BoxFound && (
                (allowContrastFallback && (rod.UseContrastFallback || (hasTrackColor && res.TrackCoverage >= 0.20)))
                || dimDefaultStart || dimCustomStart || (!allowContrastFallback && rod.UseContrastFallback && res.TrackCoverage >= 0.35));
            if (canRunContrastBox)
            {
                bool requireTrackLikeBg = !allowContrastFallback || res.TrackCoverage < 0.30;
                int rodMaxBoxSat = ComputeMaxBoxSaturation(rod);
                int cl, cr;
                if (FindAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rod.TrackColor,
                    rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, requireTrackLikeBg, !allowContrastFallback, out cl, out cr))
                {
                    // A narrow fish just outside a dim bar can be bridged into its end.
                    // Trim only if separated by a real gap of background columns.
                    if (!rod.HasCustomUi && cr - cl > 50)
                    {
                        int l = cl, r = cr;
                        while (l < cl + 16 && targetColHits[l] >= minColHeight) l++;
                        while (r > cr - 16 && targetColHits[r] >= minColHeight) r--;
                        if (l > cl && trackColHits[l] >= minColHeight)
                        {
                            while (l < cl + 32 && trackColHits[l] >= minColHeight) l++;
                            if (l < cl + 32) cl = l;
                        }
                        if (r < cr && trackColHits[r] >= minColHeight)
                        {
                            while (r > cr - 32 && trackColHits[r] >= minColHeight) r--;
                            if (r > cr - 32) cr = r;
                        }
                    }
                    int len = cr - cl + 1;
                    int minContrastLen = allowContrastFallback ? 24 : 40;
                    bool contrastInteriorOk = rod.HasCustomUi
                        ? (res.TrackCoverage >= 0.15 || HasSmoothUiBoxInterior(buf, w, h, stride, bpp, cl, cr, 30.0))
                        : HasSmoothUiBoxInterior(buf, w, h, stride, bpp, cl, cr, 18.0);
                    if (len >= minContrastLen && len <= (int)(w * 0.90) && contrastInteriorOk)
                    {
                        double candCenter = (cl + cr) * 0.5;
                        // Anti-teleport guard during active FISHING: reject 1-2 frame slash/flash jumps > 16% width!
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
                            double cLeft = cl;
                            double cRight = cr;
                            bool cClipped = TryCompensateBoxEdges(w, nowSec, enhancedTracking, vfxColHits, vfxColThreshold, ref cLeft, ref cRight);
                            res.BoxFound = true;
                            res.InferredEdge = cClipped;
                            res.BoxLeftX = cLeft;
                            res.BoxRightX = cRight;
                            res.BoxLengthPx = cRight - cLeft + 1.0;
                            res.BoxCenterX = (cLeft + cRight) * 0.5;
                            res.BoxPixelCount = Math.Max(res.BoxPixelCount, len * Math.Max(2, h / 4));
                            res.TrackingMode = allowContrastFallback ? "ContrastFallback" : "TrackAnchoredContrast";
                            if (!cClipped)
                            {
                                if (_estimatedBoxLength <= 1.0)
                                    _estimatedBoxLength = res.BoxLengthPx;
                                else if (Math.Abs(res.BoxLengthPx - _estimatedBoxLength) <= _estimatedBoxLength * 0.35)
                                    _estimatedBoxLength = _estimatedBoxLength * 0.7 + res.BoxLengthPx * 0.3;
                            }
                            _lastKnownBoxCenterX = res.BoxCenterX;
                            _hasKnownBoxCenter = true;
                            _lastBoxTimestampSec = nowSec;
                            _boxJumpConfirmCount = 0;
                        }
                    }
                }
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
                    HasUniformOuterTrack(buf, w, h, stride, bpp, (int)Math.Round(res.BoxLeftX), (int)Math.Round(res.BoxRightX), rod.HasCustomUi);
                bool customTrackOk = res.TrackCoverage >= 0.10 ||
                    (rod.HasCustomUi && (res.BoxLengthPx >= w * 0.78 || outerTrackOk));
                bool defaultContrastTrackOk = res.TrackCoverage >= 0.12 || outerTrackOk;
                bool boxAnchored = res.BoxFound && res.BoxPixelCount >= 30 &&
                    ((allowContrastFallback && (rod.HasCustomUi ? customTrackOk : defaultContrastTrackOk)) || res.TrackCoverage >= 0.20 || (!rod.HasCustomUi && outerTrackOk));
                bool trackAnchored = res.TrackCoverage >= 0.32 && rod.UseContrastFallback;
                if (boxAnchored || trackAnchored || (allowContrastFallback && rod.UseContrastFallback && customTrackOk))
                {
                    double contrastX;
                    double minContrast = (boxAnchored || trackAnchored) ? (res.TrackCoverage >= 0.12 ? 20.0 : 26.0) : 38.0;
                    int skipEdge1 = res.BoxFound ? (int)Math.Round(res.BoxLeftX) : -999;
                    int skipEdge2 = res.BoxFound ? (int)Math.Round(res.BoxRightX) : -999;
                    double preferX = (allowContrastFallback && _hasKnownTarget && (nowSec - _lastTargetTimestampSec) < 0.30)
                        ? _lastKnownTargetX : -1.0;
                    if (FindContrastTargetLine(buf, w, h, stride, bpp, minContrast, skipEdge1, skipEdge2,
                        isDualEdgeBar, box1ColHits, box2ColHits, rodHasRed, rodHasGreen, rodHasBlue, preferX, out contrastX))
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
            if (f.TrackCoverage < 0.55) return true;
            if (solidGold > w / 18) return false;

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
            // Retain the validated width until catch reset, including after a long
            // occlusion. Only a visible pair can replace it.
            bool recent = active && _hasKnownBoxCenter && now >= _lastBoxTimestampSec && _widthCount > 0;
            double half = (_estimatedBoxLength - 1) / 2;
            double advance = Math.Min(0.035, Math.Max(0, now - _lastBoxTimestampSec));
            double expectedCenter = _lastKnownBoxCenterX + Math.Max(-w, Math.Min(w, _filteredBoxVel)) * advance;
            double expectedLeft = expectedCenter - half;
            double expectedRight = expectedCenter + half;
            for (int x = 0; x < w; x++)
            {
                if (fishL >= 0 && x >= fishL - offset && x <= fishR + offset) continue;
                int l = Math.Max(0, x - offset), r = Math.Min(w - 1, x + offset);
                // A chevron has a dark gap at its center. A true rail continues
                // through the middle and stands out on both sides of the column.
                int mid = h / 2 * stride + x * bpp;
                int warm = Math.Min(red[x], pixels[mid+2]) - Math.Max(red[l], red[r]);
                int cool = Math.Min(blue[x], pixels[mid]) - Math.Max(blue[l], blue[r]);
                if ((left < 0 || (recent && Math.Abs(x - expectedLeft) < Math.Abs(left - expectedLeft))) &&
                    red[x] > 80 && green[x] > 65 && red[x] >= blue[x] - 10 && warm > 24)
                    left = x;
                if ((!recent || right < 0 || Math.Abs(x - expectedRight) < Math.Abs(right - expectedRight)) &&
                    blue[x] > 95 && blue[x] > green[x] + 28 && blue[x] > red[x] + 15 && cool > 20 &&
                    (red[x] < 178 || blue[x] - green[x] > 75))
                    right = x;
            }
            bool inferred = false;
            bool predicted = false;
            double widthError = Math.Abs(right - left + 1 - _estimatedBoxLength);
            if (recent && fishL >= 0 && (left < 0 || right < 0 || widthError > Math.Max(9, w * 0.025)))
            {
                // A genuine resize must persist across observations. A center star
                // is often mistaken for the hidden rail, so check the midpoint too.
                bool consistentPair = left >= 0 && right - left >= w * 0.18 && right - left <= w * 0.94 &&
                    Math.Abs((left + right) * 0.5 - _lastKnownBoxCenterX) < w * 0.06;
                int span = right - left + 1;
                if (!consistentPair || Math.Abs(span - _newWidth) > 6) _newWidthCount = 0;
                if (consistentPair) _newWidthCount++;
                _newWidth = span;
                if (_newWidthCount >= 3)
                {
                    _widthCount = _widthIndex = 0;
                }
                else
                {
                    double dl = left < 0 ? w : Math.Abs(left - expectedLeft);
                    double dr = right < 0 ? w : Math.Abs(right - expectedRight);
                    if (Math.Min(dl, dr) > w * 0.11)
                    {
                        // A visible nearby fish and intact track can bridge a brief
                        // flash. Never synthesize both a fish and a bar.
                        if (now - _lastVisibleRailSec > 0.035 || now - _lastPairedSec > 0.30 ||
                            !recentTarget || Math.Abs((fishL + fishR) * 0.5 - _lastKnownTargetX) > nearBand)
                            return true;
                        left = (int)Math.Round(expectedLeft);
                        right = (int)Math.Round(expectedRight);
                        predicted = true;
                    }
                    else if (dl < dr) right = left + (int)Math.Round(2 * half);
                    else left = right - (int)Math.Round(2 * half);
                    // The screen edge independently constrains a clipped rail. In
                    // open water an inferred edge cannot renew its own timestamp.
                    bool atWall = dl < dr ? right >= w - offset : left <= offset;
                    double age = now - _lastPairedSec;
                    if (!atWall && age >= 0.30) return true;
                    inferred = true;
                    if (!predicted) _lastVisibleRailSec = now;
                }
            }
            else _newWidthCount = 0;
            if (fishL < 0)
            {
                // Allow the flat solid-marker variant only with independent evidence
                // of a real colored border, never a text row on open water.
                return !(marker >= 2 && (solidGold >= 2 || solidViolet >= 2) &&
                    ((left >= 0 && right - left >= w * 0.18) || (recent && (left >= 0 || right >= 0))));
            }
            if (left < -offset * 2 || right >= w + offset * 2 || right - left < w * 0.18 ||
                right - left > w * 0.94 || (!inferred && left < 0)) return true;
            f.BoxFound = true;
            f.BoxLeftX = left;
            f.BoxRightX = right;
            f.BoxLengthPx = right - left + 1;
            f.BoxCenterX = (right + left) * 0.5;
            f.BoxPixelCount = 2 * h;
            f.TrackingMode = inferred ? "AstraeusInferred" : "AstraeusRails";
            f.InferredEdge = inferred;
            f.Predicted = predicted;
            // A weak marker rescued solely by the continuity bonus may guide an
            // existing lock but must not train the motion estimator.
            f.UncertainMotion = recentTarget && Math.Abs((fishL + fishR) * 0.5 - _lastKnownTargetX) <= nearBand &&
                best - 18 <= 30;
            if (!inferred)
            {
                if (!active) _widthCount = _widthIndex = 0;
                RecordRailWidth(f.BoxLengthPx, now);
            }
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

        private void AnalyzeOnirifalxGradient(byte[] buffer, int stride, int bpp, double nowSec, bool allowDimRecovery, TrackingFrameResult frame, int blackLimit)
        {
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
            bool clipped = recentWidth && span < _estimatedBoxLength * 0.97 && (leftClipped || rightClipped);
            bool fullGradient = lightCount >= Math.Max(5, span * 0.20) && shadeCount >= Math.Max(4, span * 0.12)
                && shadeSum / shadeCount - lightSum / lightCount >= span * 0.28;
            if (!fullGradient && !(clipped && lightCount >= span * 0.28 && rightClipped)) return;
            if (!clipped && recentWidth && Math.Abs(span - _estimatedBoxLength) > _estimatedBoxLength * 0.24)
                return;

            frame.BoxFound = true;
            frame.InferredEdge = clipped;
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

        // Positions are rounded to pixels. Two ~100 ms spans give usable curvature
        // even on repeated renders. Keep a rolling median per direction so a bad
        // frame or an input that arrived late cannot dominate future catches.
        private sealed class Thrust
        {
            private readonly double[] _samples = new double[21];
            private readonly double[] _sorted = new double[21];
            private int _next, _count;
            public double Estimate { get; private set; }
            public void Add(double value)
            {
                if (value < 450 || value > 2700) return;
                _samples[_next] = value;
                _next = (_next + 1) % _samples.Length;
                _count = Math.Min(_count + 1, _samples.Length);
                if (_count < 5) return;
                Array.Copy(_samples, _sorted, _count);
                Array.Sort(_sorted, 0, _count);
                double median = _sorted[_count / 2];
                if (_sorted[3 * _count / 4] - _sorted[_count / 4] > median * 0.42) return;
                Estimate = Estimate == 0 ? median : 0.8 * Estimate + 0.2 * median;
            }
        }

        private sealed class RodDynamics
        {
            public readonly Thrust Right = new Thrust();
            public readonly Thrust Left = new Thrust();
        }

        private readonly Dictionary<string, RodDynamics> _dynamics =
            new Dictionary<string, RodDynamics>(StringComparer.OrdinalIgnoreCase);
        private RodDynamics _activeDynamics;
        private double _lastThrustSample;
        // In reference pixels/s² at track width 776. Zero means still calibrating.
        public double LearnedRightAccel { get { return _activeDynamics == null ? 0 : _activeDynamics.Right.Estimate; } }
        public double LearnedLeftAccel { get { return _activeDynamics == null ? 0 : _activeDynamics.Left.Estimate; } }

        private void LearnThrust(TrackingFrameResult frame, double now)
        {
            if (_activeDynamics == null || _delayObservations < 12 || _motionCount < 6 ||
                now - _lastThrustSample < 0.030) return;
            _lastThrustSample = now;
            var mid = SampleAt(now - 0.098);
            var start = SampleAt(mid.Time - 0.098);
            double dt1 = mid.Time - start.Time, dt2 = now - mid.Time;
            if (dt1 < 0.096 || dt1 > 0.133 || dt2 < 0.096 || dt2 > 0.133) return;

            // Match the middle of the observed turn to the command that caused
            // it, ignoring mixed commands, wall rebounds and missing history.
            double center = mid.Time - _responseDelay;
            bool hold = SampleAt(center).Hold;
            double margin = frame.BoxLengthPx * 0.5 + 10;
            int index = _motionHead;
            for (int i = 0; i < _motionCount; i++)
            {
                index = (index + _motion.Length - 1) % _motion.Length;
                var sample = _motion[index];
                if (sample.Time >= start.Time && (sample.Position <= margin ||
                    sample.Position >= frame.FrameWidth - margin)) return;
                if (sample.Time <= center + 0.065 && sample.Hold != hold) return;
                if (sample.Time > center - 0.065) continue;
                double v1 = (mid.Position - start.Position) / dt1;
                double v2 = (frame.BoxCenterX - mid.Position) / dt2;
                double thrust = 2 * (v2 - v1) / (dt1 + dt2) + 0.9 * (v1 + v2) * 0.5;
                thrust *= 776.0 / frame.FrameWidth;
                if (hold) _activeDynamics.Right.Add(thrust);
                else _activeDynamics.Left.Add(-thrust);
                return;
            }
        }

        private struct MotionSample
        {
            public double Time, Position, Target;
            public bool Hold;
        }

        // ~325 ms of motion and queued inputs, including at 240 scans/s.
        private readonly MotionSample[] _motion = new MotionSample[80];
        private readonly double[] _delayScores = new double[15];
        private int _motionHead, _motionCount, _delayObservations;
        private double _responseDelay = 0.044;
        public double EstimatedDelayMs { get { return _responseDelay * 1000; } }

        private void ResetDelay()
        {
            _motionCount = _delayObservations = 0;
            _responseDelay = 0.044;
            Array.Clear(_delayScores, 0, _delayScores.Length);
        }

        private MotionSample SampleAt(double time)
        {
            int index = _motionHead;
            for (int i = 0; i < _motionCount; i++)
            {
                index = (index + _motion.Length - 1) % _motion.Length;
                if (_motion[index].Time <= time + 0.000001) break;
            }
            return _motion[index];
        }

        private void ObserveResponse(double now, double position, bool small)
        {
            var middle = SampleAt(now - 0.050);
            var start = SampleAt(middle.Time - 0.050);
            double maxDelay = small ? 0.16 : 0.10;
            if (SampleAt(middle.Time - maxDelay - 0.01).Time > middle.Time - maxDelay ||
                start.Time >= middle.Time || now - start.Time > 0.20) return;
            double recentSpeed = (position - middle.Position) / (now - middle.Time);
            double earlierSpeed = (middle.Position - start.Position) / (middle.Time - start.Time);
            double acceleration = 2 * (recentSpeed - earlierSpeed) / (now - start.Time);
            if (Math.Abs(acceleration) < 280 || Math.Abs(acceleration) > 4000) return;

            int best = 0;
            bool changed = false;
            bool first = SampleAt(middle.Time - 0.020).Hold;
            int bins = small ? _delayScores.Length : 9; // 20-160 ms for narrow bars, 20-100 ms otherwise.
            for (int i = 0; i < bins; i++)
            {
                bool hold = SampleAt(middle.Time - (0.020 + 0.010 * i)).Hold;
                if (hold != first) changed = true;
                double agreement = hold == (acceleration > 0) ? 1 : -1;
                _delayScores[i] = _delayScores[i] * 0.976 + agreement;
                if (_delayScores[i] > _delayScores[best]) best = i;
            }
            if (!changed) return;
            _delayObservations++;
            if (_delayObservations < 12 || _delayScores[best] < 3) return;
            double estimate = 0.020 + best * 0.010;
            _responseDelay += 0.10 * (estimate - _responseDelay);
        }

        // Project the box up to the time a new input can first affect it. Integrate
        // the holds already in flight starting at the midpoint of the velocity sample.
        private void ProjectBox(double now, double center, ref double velocity, out double projected)
        {
            projected = center + velocity * _responseDelay;
            if (_motionCount < 2) return;
            var prior = SampleAt(now - 0.041);
            double span = now - prior.Time;
            if (span < 0.018 || span > 0.090) return;
            velocity = (center - prior.Position) / span;
            projected = center;
            IntegrateCommands(now, span * 0.5, _responseDelay, _estAccelRight, _estAccelLeft,
                double.NegativeInfinity, double.PositiveInfinity, ref velocity, ref projected);
        }

        private void IntegrateCommands(double now, double halfSpan, double delay,
            double rightAccel, double leftAccel, double leftLimit, double rightLimit,
            ref double velocity, ref double position)
        {
            double time = -halfSpan;
            const double step = 0.012;
            while (time < delay)
            {
                double end = Math.Min(time + step, time < 0 ? 0 : delay);
                double dt = end - time;
                bool hold = SampleAt(now + (time + end) * 0.5 - delay).Hold;
                double accel = (hold ? rightAccel : -leftAccel) - 0.9 * velocity;
                if (time >= 0) position += (velocity + 0.5 * accel * dt) * dt;
                velocity += accel * dt;
                if (position < leftLimit)
                {
                    position = leftLimit;
                    velocity = Math.Abs(velocity) * 0.25;
                }
                else if (position > rightLimit)
                {
                    position = rightLimit;
                    velocity = -Math.Abs(velocity) * 0.25;
                }
                time = end;
            }
        }

        private static bool IsSmallBar(TrackingFrameResult frame)
        {
            return frame.BoxLengthPx > 10 && frame.BoxLengthPx <= frame.FrameWidth * 0.25;
        }

        // Learn the local jitter range from earlier frames. Leave the latest
        // 35 ms out so the first movement outside the range can steer immediately.
        private bool IsStationaryTarget(double target, double now, double tolerance)
        {
            double low = double.MaxValue, high = double.MinValue;
            int index = _motionHead;
            for (int i = 0; i < _motionCount; i++)
            {
                index = (index + _motion.Length - 1) % _motion.Length;
                var sample = _motion[index];
                if (now - sample.Time > 0.24) break;
                if (now - sample.Time < 0.035) continue;
                low = Math.Min(low, sample.Target);
                high = Math.Max(high, sample.Target);
                if (high - low > tolerance) return false;
            }
            return target >= low - 0.5 && target <= high + 0.5;
        }

        // Compare a recent ~33 ms velocity with a longer preceding sample. This
        // averages repeated renders without waiting for the entire bar to move.
        private bool TryPursuit(TrackingFrameResult frame, double now, MacroConfig cfg,
            bool holding, double dwellMs, PdControlOutput output)
        {
            if (_motionCount < 4 || now <= 0) return false;
            var middle = SampleAt(now - 0.032);
            var first = SampleAt(middle.Time - 0.032);
            double recentDt = now - middle.Time;
            double priorDt = middle.Time - first.Time;
            if (priorDt < 0.030 || recentDt > 0.068 || priorDt > 0.068) return false;

            var earlier = SampleAt(first.Time - 0.032);
            double scale = frame.FrameWidth / 776.0;
            double fishVelocity = (frame.TargetLineX - middle.Target) / recentDt;
            double previousVelocity = (middle.Target - earlier.Target) / (middle.Time - earlier.Time);
            double acceleration = 2 * (fishVelocity - previousVelocity) / (now - earlier.Time);

            // Subtract expected drag. Limit a sudden change of direction to
            // less than one bar width, even when the marker jumps.
            double turn = acceleration + 4 * fishVelocity;
            double excess = Math.Max(0, Math.Abs(turn) - 200 * scale);
            double maxTurn = frame.BoxLengthPx * 0.8;
            double turnLead = Math.Sign(turn) * Math.Min(maxTurn, 0.056 * excess);
            double target = frame.TargetLineX;
            if (!IsStationaryTarget(target, now, 6 * scale))
                target += 0.14 * fishVelocity + turnLead;

            // Use a conservative delay until the estimator has enough changes of
            // direction. Include one scan for the next visible response.
            double delay = _delayObservations < 12 ? 0.068 : Math.Min(0.160, _responseDelay + 0.010);
            double speed = (frame.BoxCenterX - first.Position) / (now - first.Time);
            double box = frame.BoxCenterX;
            double rightAccel = 0.75 * 1250 * scale + 0.25 * _estAccelRight;
            double leftAccel = 0.75 * 1150 * scale + 0.25 * _estAccelLeft;
            if (LearnedRightAccel > 0) rightAccel = LearnedRightAccel * scale;
            if (LearnedLeftAccel > 0) leftAccel = LearnedLeftAccel * scale;
            // Sustained thrust overstates the displacement of short queued pulses
            // on fast rods. Limit their common gain while retaining the learned
            // right/left ratio. An asymmetric rod keeps its full stronger side.
            double gain = Math.Min(LearnedRightAccel, LearnedLeftAccel) / 1250;
            if (gain > 1)
            {
                rightAccel /= gain;
                leftAccel /= gain;
            }
            double half = frame.BoxLengthPx * 0.5;
            IntegrateCommands(now, (now - first.Time) * 0.5, delay, rightAccel, leftAccel,
                half, frame.FrameWidth - half, ref speed, ref box);

            // Reserve a braking margin for a delayed reversal.
            double braking = Math.Min(1150 * scale, speed >= 0 ? leftAccel : rightAccel);
            double stop = box + speed * Math.Abs(speed) / (2 * braking);
            double signal = cfg.Kp * (target - stop) - cfg.Kd * 0.45 * speed;
            bool next = signal > 0;
            bool settling = dwellMs < Math.Min(50, cfg.MinSwitchIntervalMs) && Math.Abs(signal) < cfg.Kp * half * 0.52;
            if (Math.Abs(signal) < cfg.DeadzonePx || settling) next = holding;

            output.PTerm = cfg.Kp * (target - stop);
            output.ModeLabel = "Pursuit";
            output.ShouldHold = next;
            if (next != holding)
            {
                _lastSwitchTimestampSec = now;
                output.CurrentHoldDwellMs = 0;
            }
            _lastError = output.ErrorPx;
            _hasLastError = true;
            _filteredErrorRate = 0;
            return true;
        }

        public PdControlOutput ComputePdControl(TrackingFrameResult frame, RodProfile rod, MacroConfig cfg,
            double deltaTimeSec, bool currentHolding, double nowSec = 0.0)
        {
            var result = ComputeControl(frame, rod, cfg, deltaTimeSec, currentHolding, nowSec);
            bool measured = nowSec > 0 && frame != null && frame.Confidence == TrackingConfidence.Confirmed;
            bool clearOfWall = measured && frame.BoxCenterX - frame.BoxLengthPx * 0.5 > 10 &&
                frame.BoxCenterX + frame.BoxLengthPx * 0.5 < frame.FrameWidth - 10;
            if (clearOfWall || (measured && IsSmallBar(frame)))
            {
                if (_motionCount >= 4 && clearOfWall) ObserveResponse(nowSec, frame.BoxCenterX, IsSmallBar(frame));
                if (clearOfWall && IsSmallBar(frame)) LearnThrust(frame, nowSec);
                _motion[_motionHead] = new MotionSample
                {
                    Time = nowSec, Position = frame.BoxCenterX,
                    Target = frame.TargetLineX, Hold = result.ShouldHold
                };
                _motionHead = (_motionHead + 1) % _motion.Length;
                _motionCount = Math.Min(_motionCount + 1, _motion.Length);
            }
            else _motionCount = 0;
            return result;
        }

        private PdControlOutput ComputeControl(TrackingFrameResult frame, RodProfile rod, MacroConfig cfg,
            double deltaTimeSec, bool currentHolding, double nowSec = 0.0)
        {
            var outp = new PdControlOutput { ShouldHold = currentHolding, ModeLabel = "Idle" };
            if (frame == null || !frame.TargetFound || !frame.BoxFound)
            {
                ResetControlMotion();
                outp.ShouldHold = false;
                return outp;
            }
            string rodKey = rod != null ? (rod.Name ?? "") : "";
            // A repeated render may be the first frame of a different profile.
            // Invalidate motion before the duplicate-frame fast path can return.
            if (_learnedAccelWidth != frame.FrameWidth ||
                !string.Equals(_learnedAccelRodName, rodKey, StringComparison.OrdinalIgnoreCase))
                ResetControlMotion();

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

            if (nowSec <= 0.0)
                nowSec = _hasSwitchedOnce ? _lastSwitchTimestampSec + Math.Max(0.01, deltaTimeSec) : Math.Max(0.01, deltaTimeSec);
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

            if (_estAccelRight <= 1.0 || _estAccelLeft <= 1.0 ||
                _learnedAccelWidth != frame.FrameWidth ||
                !string.Equals(_learnedAccelRodName, rodKey, StringComparison.OrdinalIgnoreCase))
            {
                _estAccelRight = Math.Max(550.0, frame.FrameWidth * 1.22);
                _estAccelLeft = Math.Max(550.0, frame.FrameWidth * 1.04);
                ResetDelay();
                _learnedAccelWidth = frame.FrameWidth;
                _learnedAccelRodName = rodKey;
                _activeDynamics = null;
                _lastThrustSample = 0;
            }
            else if (frame.BoxLengthPx > frame.FrameWidth * 0.25 && _responseDelay > 0.10 &&
                     frame.Confidence == TrackingConfidence.Confirmed)
            {
                // Don't carry extended narrow-bar lag into a wider catch on the same profile.
                ResetDelay();
            }

            if (IsSmallBar(frame) && _activeDynamics == null && frame.Confidence == TrackingConfidence.Confirmed)
            {
                if (!_dynamics.TryGetValue(rodKey, out _activeDynamics))
                    _dynamics[rodKey] = _activeDynamics = new RodDynamics();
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
                    bool awayFromWalls = frame.Confidence == TrackingConfidence.Confirmed && boxLeftEdge > 12.0 && boxRightEdge < frame.FrameWidth - 12.0;
                    if (!awayFromWalls || currentHolding != _prevHoldForAccel || _sameHoldStartSec <= 0.0)
                    {
                        _prevHoldForAccel = currentHolding;
                        _sameHoldStartSec = nowSec;
                        _accelVelCount = 0;
                    }
                    else if (nowSec - _sameHoldStartSec >= Math.Max(0.042, _responseDelay))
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

            if (IsSmallBar(frame) && frame.Confidence == TrackingConfidence.Confirmed &&
                TryPursuit(frame, nowSec, cfg, currentHolding, sinceSwitchMs, outp))
                return outp;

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

            // Kinetic-Energy-Budgeted Switching Curve + Predictive PD Controller:
            //  - Uses the bar's TRUE physical stopping distance (v_box * |v_box| / (2 * 0.85 * learnedAccel))
            //    without squaring fish velocity (prevents both phantom 500px opposing-fish brakes AND reckless
            //    excess speed buildup before sudden Mythic/Exotic reversals!).
            //  - Applies a soft Kinetic-Energy Speed Governor when the fish is already safely inside the bar
            //    so the bar stays nimble and reverses in ~0.12s instead of slingshotting past the fish!
            //  - Learns asymmetric rightward thrust (_estAccelRight) and leftward gravity (_estAccelLeft) online!
            bool fishFleeing = (error * clampedTgtVel) > 0.0;

            double brakeAccel = (clampedBoxVel >= 0.0 ? _estAccelLeft : _estAccelRight) * 0.85;
            double brakingDist = (clampedBoxVel * Math.Abs(clampedBoxVel)) / (2.0 * brakeAccel);

            // Scale by the fraction of the track covered. Full correction below
            // 25%, tapering to the wide-bar controller at 41%.
            double narrow = Math.Max(0, Math.Min(1, (0.41 - boxLen / frame.FrameWidth) / 0.16));
            double leadSec = Math.Max(0.044, _responseDelay) + (fishFleeing ? 0.022 : 0);
            double maxFishLead = Math.Min(78.0, halfBox * 0.60);
            double fishLead = Math.Max(-maxFishLead, Math.Min(maxFishLead, clampedTgtVel * leadSec));
            double predictedBoxStop = frame.BoxCenterX + brakingDist + clampedBoxVel * Math.Max(0.044, _responseDelay);
            double predictedTarget = frame.TargetLineX + fishLead;
            double stoppingError = predictedTarget - predictedBoxStop;

            // Below the nominal 44 ms response the original stopping model is
            // sufficient. Blend in queued inputs over roughly one 90 Hz scan.
            if (narrow > 0 && _responseDelay > 0.044 && _motionCount >= 2 &&
                SampleAt(nowSec - 0.04).Time <= nowSec - 0.04 &&
                frame.Confidence == TrackingConfidence.Confirmed)
            {
                double velocity = clampedBoxVel, projected;
                ProjectBox(nowSec, frame.BoxCenterX, ref velocity, out projected);
                double relativeSpeed = clampedTgtVel - velocity;
                double projectedError = frame.TargetLineX + clampedTgtVel * _responseDelay - projected;
                double correction = projectedError + 0.080 * relativeSpeed -
                    0.75 * velocity * Math.Abs(velocity) / (2 * brakeAccel);
                double weight = Math.Min(1, (_responseDelay - 0.044) / 0.012);
                stoppingError += narrow * weight * (correction - stoppingError);
            }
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

            // Perfect-Catch Edge Shield:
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

            // Suppress rapid counter-pulses during smooth pursuit. Let an escaping
            // target override the minimum immediately, even on a narrow rod.
            if (_motionCount >= 4 && narrow > 0 && !edgeDanger && _responseDelay > 0.044)
                requiredDwellMs = Math.Max(requiredDwellMs, narrow * Math.Min(52, baseMinSwitchMs));

            // Wide bars can coast while well centered. Do not defer braking or an edge rescue.
            if (boxLen >= frame.FrameWidth * 0.48 && !urgentOrBraking && !edgeDanger && !outsideCalmCenter)
                requiredDwellMs = Math.Max(requiredDwellMs, Math.Min(80, baseMinSwitchMs * 1.25));
            if (frame.Predicted && !edgeDanger)
            {
                outp.ModeLabel = "Occlusion";
                return outp;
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
                // Solid bright pastel/white box on dark track: match down to 0.64x directly in ColorCluster
                // (avoids swallowing soft 0.30-0.60x buff glow halos around the bar on rods like Fabulous Rod!).
                // Deeper dimming (0.20-0.63x) & semi-transparent background bleed are handled cleanly by
                // FindAdaptiveContrastSliderBox against the live outer track baseline!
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

        private bool FindContrastTargetLine(byte[] buf, int w, int h, int stride, int bpp,
            double minContrast, int skipEdgeLeft, int skipEdgeRight,
            bool isDualEdgeBar, int[] box1ColHits, int[] box2ColHits,
            bool rodHasRed, bool rodHasGreen, bool rodHasBlue, double preferTargetX, out double bestX)
        {
            bestX = 0;
            if (w < 30 || h < 6) return false;

            var colR = Scratch(ref _contrastColR, w);
            var colG = Scratch(ref _contrastColG, w);
            var colB = Scratch(ref _contrastColB, w);
            var colCnt = Scratch(ref _contrastColCnt, w);
            var topR = Scratch(ref _contrastTopR, w);
            var topG = Scratch(ref _contrastTopG, w);
            var topB = Scratch(ref _contrastTopB, w);
            var topCnt = Scratch(ref _contrastTopCnt, w);
            var botR = Scratch(ref _contrastBotR, w);
            var botG = Scratch(ref _contrastBotG, w);
            var botB = Scratch(ref _contrastBotB, w);
            var botCnt = Scratch(ref _contrastBotCnt, w);
            var colLumaSum = Scratch(ref _contrastColLumaSum, w);
            var colLumaSq = Scratch(ref _contrastColLumaSq, w);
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
                    // Exclude vivid foreign-hue slash pixels (Rage red / Piercing blue / Spooky green) from contrast columns!
                    if (IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue))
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

        private bool FindContrastHollowDualEdge(byte[] buf, int w, int h, int stride, int bpp,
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

            var isEdgeCol = Scratch(ref _contrastIsEdgeCol, w);
            var colR = Scratch(ref _contrastColR, w);
            var colG = Scratch(ref _contrastColG, w);
            var colB = Scratch(ref _contrastColB, w);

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

        private bool EvaluateOuterTrackSide(byte[] buf, int h, int stride, int bpp,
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
            var stds = Scratch(ref _contrastStds, 28);
            var lumas = Scratch(ref _contrastLumas, 28);
            var sats = Scratch(ref _contrastSats, 28);
            var rVals = Scratch(ref _contrastRVals, 28);
            var gVals = Scratch(ref _contrastGVals, 28);
            var bVals = Scratch(ref _contrastBVals, 28);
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

        /// <summary>
        /// Checks whether the strip outside the slider box forms a dark, vertically flat horizontal UI track:
        ///  - Handles translucent Default UI gray tracks (~#3A3A3A-#494949 over bright snow/water) & one-sided slash tints
        ///  - Handles glowing Custom UI buff tracks (e.g. Fabulous 3-slash lilac aura)
        ///  - Rejects bright white snow, cyan ocean water, blue sea foam, and mixed dark-fish + snow scenery!
        /// </summary>
        private bool HasUniformOuterTrack(byte[] buf, int w, int h, int stride, int bpp,
            int boxLeft, int boxRight, bool allowColoredTrack)
        {
            if (w < 60 || h < 8) return false;
            int leftEnd = Math.Max(-1, boxLeft - 8);
            int rightStart = Math.Min(w, boxRight + 8);
            double lL, lSat, lStd, lSpr, rL, rSat, rStd, rSpr;
            bool hasLeft = EvaluateOuterTrackSide(buf, h, stride, bpp, 0, leftEnd, out lL, out lSat, out lStd, out lSpr);
            bool hasRight = EvaluateOuterTrackSide(buf, h, stride, bpp, rightStart, w - 1, out rL, out rSat, out rStd, out rSpr);
            if (!hasLeft && !hasRight) return false;

            double maxLuma = allowColoredTrack ? 125.0 : 108.0;
            double maxSat = allowColoredTrack ? 90.0 : 48.0;

            bool leftClean = hasLeft && lL <= maxLuma && lSat <= maxSat && lStd <= 16.0 && lSpr <= 24.0;
            bool rightClean = hasRight && rL <= maxLuma && rSat <= maxSat && rStd <= 16.0 && rSpr <= 24.0;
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

        private bool HasSmoothUiBoxInterior(byte[] buf, int w, int h, int stride, int bpp, int left, int right, double maxMedianVStd)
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
            var stds = Scratch(ref _contrastStds, cap);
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

        private bool FindAdaptiveContrastSliderBox(byte[] buf, int w, int h, int stride, int bpp,
            int rodTrackRgb, bool rodHasRed, bool rodHasGreen, bool rodHasBlue,
            int rodMaxBoxSat, bool requireTrackLikeBg, bool strictColdStart, out int left, out int right)
        {
            left = 0; right = 0;
            if (w < 40 || h < 6) return false;

            int y0 = h / 4;
            int y1 = Math.Max(y0 + 2, (h * 3) / 4);
            int bandH = y1 - y0;
            int minValidPerCol = Math.Max(2, (bandH * 2) / 5);

            var colR = Scratch(ref _contrastSliderR, w);
            var colG = Scratch(ref _contrastSliderG, w);
            var colB = Scratch(ref _contrastSliderB, w);
            var vfxCol = Scratch(ref _contrastVfxCol, w);
            var validLumas = Scratch(ref _contrastValues, w);
            var validIdx = Scratch(ref _contrastValidIdx, w);
            int validCount = 0;

            var tmpR = Scratch(ref _contrastTmpR, bandH);
            var tmpG = Scratch(ref _contrastTmpG, bandH);
            var tmpB = Scratch(ref _contrastTmpB, bandH);

            for (int x = 0; x < w; x++)
            {
                int n = 0;
                for (int y = y0; y < y1; y++)
                {
                    int idx = y * stride + x * bpp;
                    byte pb = buf[idx];
                    byte pg = buf[idx + 1];
                    byte pr = buf[idx + 2];
                    if (IsForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue))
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

            // Sort valid column indices by luma to find the darkest 35% (live outer track baseline)
            Array.Sort(validLumas, validIdx, 0, validCount);
            int bgCount = Math.Max(10, (validCount * 35) / 100);

            var bgRs = Scratch(ref _contrastSampleR, bgCount);
            var bgGs = Scratch(ref _contrastSampleG, bgCount);
            var bgBs = Scratch(ref _contrastSampleB, bgCount);
            for (int i = 0; i < bgCount; i++)
            {
                int cx = validIdx[i];
                bgRs[i] = colR[cx];
                bgGs[i] = colG[cx];
                bgBs[i] = colB[cx];
            }
            Array.Sort(bgRs, 0, bgCount);
            Array.Sort(bgGs, 0, bgCount);
            Array.Sort(bgBs, 0, bgCount);
            byte bgR = bgRs[bgCount / 2];
            byte bgG = bgGs[bgCount / 2];
            byte bgB = bgBs[bgCount / 2];

            if (requireTrackLikeBg)
            {
                // Empty post-catch ocean/terrain safeguard:
                // When rod.TrackColor didn't directly match (<15% coverage, e.g. Fabulous 3-slash glowing track),
                // ensure the measured background actually looks like a smooth UI track (dark/low-sat or near rodTrackRgb),
                // NEVER bright blue ocean water or noisy 3D terrain!
                double bgLuma = 0.299 * bgR + 0.587 * bgG + 0.114 * bgB;
                int bgSat = Math.Max(bgR, Math.Max(bgG, bgB)) - Math.Min(bgR, Math.Min(bgG, bgB));
                double distToRodTrack = rodTrackRgb > 0
                    ? RodProfile.ColorDistance((bgR << 16) | (bgG << 8) | bgB, rodTrackRgb)
                    : 999.0;
                if (bgLuma > 115.0 && distToRodTrack > 75.0) return false;
                if (bgSat > 52 && distToRodTrack > 65.0) return false;

                double spreadSum = 0.0;
                for (int i = 0; i < bgCount; i++)
                {
                    int cx = validIdx[i];
                    spreadSum += Math.Abs(colR[cx] - bgR) + Math.Abs(colG[cx] - bgG) + Math.Abs(colB[cx] - bgB);
                }
                if ((spreadSum / (bgCount * 3.0)) > 24.0) return false;
            }

            var distBg = Scratch(ref _contrastDistBg, w);
            var validDists = Scratch(ref _contrastValues, validCount);
            for (int i = 0; i < validCount; i++)
            {
                int cx = validIdx[i];
                double dr = colR[cx] - bgR;
                double dg = colG[cx] - bgG;
                double db = colB[cx] - bgB;
                double d = Math.Sqrt(dr * dr + dg * dg + db * db);
                distBg[cx] = d;
                validDists[i] = d;
            }

            Array.Sort(validDists, 0, validCount);
            double p92 = validDists[(validCount * 92) / 100];
            if (p92 < 26.0) return false;

            double thresh = Math.Max(25.0, Math.Min(72.0, p92 * 0.42));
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

            if (bestSpan >= 24 && bestSpan <= (int)(w * 0.90))
            {
                // Reject non-UI 3D ocean water / neon ability power bars masquerading as a dimmed control bar:
                // measure the candidate bar's median RGB & interior horizontal flatness.
                int boxValid = 0;
                var bRs = Scratch(ref _contrastSampleR, bestSpan);
                var bGs = Scratch(ref _contrastSampleG, bestSpan);
                var bBs = Scratch(ref _contrastSampleB, bestSpan);
                for (int x = bestL; x <= bestR; x++)
                {
                    if (vfxCol[x] || distBg[x] <= thresh) continue;
                    bRs[boxValid] = colR[x];
                    bGs[boxValid] = colG[x];
                    bBs[boxValid] = colB[x];
                    boxValid++;
                }
                if (boxValid < 12) return false;
                Array.Sort(bRs, 0, boxValid);
                Array.Sort(bGs, 0, boxValid);
                Array.Sort(bBs, 0, boxValid);
                byte boxR = bRs[boxValid / 2], boxG = bGs[boxValid / 2], boxB = bBs[boxValid / 2];
                int boxSat = Math.Max(boxR, Math.Max(boxG, boxB)) - Math.Min(boxR, Math.Min(boxG, boxB));

                // Non-cyan/non-blue rods (Default UI, Fabulous, etc.) NEVER have vivid cyan/turquoise ocean water as their bar!
                if (!rodHasBlue && !rodHasGreen && (boxB - boxR) >= 48 && (boxG - boxR) >= 36)
                    return false;
                // Neutral/low-saturation rods (Default UI white/gray, even semi-transparently tinted) never have vivid neon/purple/cyan bars!
                if (rodMaxBoxSat < 45 && boxSat > 60)
                    return false;

                // Require clean UI-bar horizontal uniformity on cold start OR low-track frames
                // (rejects noisy 3D ocean waves + bait text + held fish belly after catching).
                if (strictColdStart || requireTrackLikeBg)
                {
                    double maxSpread = strictColdStart ? 22.0 : 28.0;
                    double boxSpread = 0.0;
                    for (int i = 0; i < boxValid; i++)
                        boxSpread += Math.Abs(bRs[i] - boxR) + Math.Abs(bGs[i] - boxG) + Math.Abs(bBs[i] - boxB);
                    if ((boxSpread / (boxValid * 3.0)) > maxSpread)
                        return false;
                }

                left = bestL;
                right = bestR;
                return true;
            }
            return false;
        }
    }
}
