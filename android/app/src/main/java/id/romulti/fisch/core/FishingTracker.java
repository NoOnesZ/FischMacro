package id.romulti.fisch.core;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/**
 * 1-to-1 pure-Java port of FischMacro Desktop v1.0.13 FishingTracker:
 * - Pure v1.0.9 PD Controller & EdgeSave (no NarrowRecovery override on narrow/boss-shrunk bars)
 * - Exact v1.0.9 IDLE strictness + post-catch held-fish / caught-banner / snow-border immunity
 * - Active-fight off-target dimming, Apex/Boss bar color overrides (incl. Dreadfin black), and -70% shrink adaptation
 * Supports both RGBA_8888 (Android ImageReader) and BGR (Desktop/test) buffers with zero per-frame
 * column-array GC allocations and full unsigned-byte (& 0xFF) channel fidelity.
 */
public final class FishingTracker {

    private double lastControlObservationSec;
    private double lastError;
    private boolean hasLastError;
    private double filteredErrorRate;

    private double lastBoxCenterForVel;
    private boolean hasLastBoxCenterForVel;
    private double filteredBoxVel;
    private boolean prevHoldForAccel;
    private double sameHoldStartSec;
    private double accelVel1, accelTime1, accelVel2, accelTime2;
    private int accelVelCount;
    private double estAccelRight;
    private double estAccelLeft;
    private int learnedAccelWidth;
    private String learnedAccelRodName;

    private boolean pendingDwellFlip;
    private boolean pendingDesiredHold;
    private double pendingRequiredDwellMs;
    private String pendingModeLabel;

    private double lastTargetXForVel;
    private boolean hasLastTargetXForVel;
    private double filteredTargetVel;

    // Reusable zero-GC column buffers
    private int[] astraRed, astraGreen, astraBlue;
    private int[] colTarget, colTargetTop, colTargetBot, colBox, colBox1, colBox2, colTrack, colVfx, colStraight;
    private int[] oniBody, oniDimBody, oniLight, oniDimLight, oniShade, oniDimShade;

    // Reusable tiny scratch arrays (avoids boxing for out-params)
    private final int[] runOut = new int[3];
    private final double[] clusterCenterOut = new double[1];
    private final int[] clusterMassOut = new int[1];
    private final double[] compEdges = new double[2];
    private final int[] contrastBounds = new int[3]; // [0]=left, [1]=right, [2]=usedDarkBar (0/1)
    private final double[] contrastTargetXOut = new double[1];
    private final boolean[] oniGlitchOut = new boolean[1];
    private final int[] edgeMedOut = new int[3];
    private final int[] fvTrackHeights = new int[16];
    private final int[] fvFills = new int[28];

    private double estimatedBoxLength;
    private double pendingBoxLength;
    private int pendingBoxLengthCount;
    private double lastKnownBoxCenterX;
    private boolean hasKnownBoxCenter;
    private double lastBoxTimestampSec;

    private double lastKnownTargetX;
    private boolean hasKnownTarget;
    private double lastTargetTimestampSec;

    private double lastSwitchTimestampSec;
    private boolean hasSwitchedOnce;
    private boolean prevHoldForReleaseDecay;
    private double lastReleaseStartSec;

    private int boxJumpConfirmCount;
    private double pendingBoxJumpX;
    private int targetJumpConfirmCount;
    private double pendingTargetJumpX;

    // Reusable scratch arrays for contrast-fallback helpers (zero per-frame GC churn at 60 FPS)
    private double[] ctColR, ctColG, ctColB, ctTopR, ctTopG, ctTopB, ctBotR, ctBotG, ctBotB, ctLumaSum, ctLumaSq;
    private int[] ctColCnt, ctTopCnt, ctBotCnt;
    private int[] acColR, acColG, acColB, acTmpR, acTmpG, acTmpB, acBgR, acBgG, acBgB, acHiR, acHiG, acHiB, acBoxR, acBoxG, acBoxB;
    private int[] acEdgeR, acEdgeG, acEdgeB;
    private boolean[] acVfxCol;
    private long[] acPackedLuma;
    private double[] acDistBg, acValidDists, acColDevs;

    private static int[] rentZeroed(int[] buf, int length) {
        if (buf == null || buf.length != length) return new int[length];
        Arrays.fill(buf, 0);
        return buf;
    }

    private static int[] rentInt(int[] buf, int length) {
        return (buf == null || buf.length < length) ? new int[length] : buf;
    }

    private static double[] rentZeroedDouble(double[] buf, int length) {
        if (buf == null || buf.length < length) return new double[length];
        Arrays.fill(buf, 0, length, 0.0);
        return buf;
    }

    private static double[] rentDouble(double[] buf, int length) {
        return (buf == null || buf.length < length) ? new double[length] : buf;
    }

    private static boolean[] rentZeroedBool(boolean[] buf, int length) {
        if (buf == null || buf.length < length) return new boolean[length];
        Arrays.fill(buf, 0, length, false);
        return buf;
    }

    private static long[] rentLong(long[] buf, int length) {
        return (buf == null || buf.length < length) ? new long[length] : buf;
    }

    public void resetSession() {
        resetCatchState();
        estAccelRight = 0.0;
        estAccelLeft = 0.0;
        learnedAccelWidth = 0;
        learnedAccelRodName = null;
    }

    public void resetCatchState() {
        resetControlMotion();
        estimatedBoxLength = 0.0;
        pendingBoxLength = 0.0;
        pendingBoxLengthCount = 0;
        lastKnownBoxCenterX = 0.0;
        hasKnownBoxCenter = false;
        lastBoxTimestampSec = 0.0;
        lastKnownTargetX = 0.0;
        hasKnownTarget = false;
        lastTargetTimestampSec = 0.0;
        lastSwitchTimestampSec = 0.0;
        hasSwitchedOnce = false;
        boxJumpConfirmCount = 0;
        pendingBoxJumpX = 0.0;
        targetJumpConfirmCount = 0;
        pendingTargetJumpX = 0.0;
    }

    private void updateEstimatedBoxLength(double observedLen, double emaAlpha) {
        if (observedLen <= 10.0) return;
        if (estimatedBoxLength <= 1.0) {
            estimatedBoxLength = observedLen;
            pendingBoxLength = 0.0;
            pendingBoxLengthCount = 0;
            return;
        }
        if (Math.abs(observedLen - estimatedBoxLength) <= estimatedBoxLength * 0.35) {
            estimatedBoxLength = estimatedBoxLength * (1.0 - emaAlpha) + observedLen * emaAlpha;
            pendingBoxLength = 0.0;
            pendingBoxLengthCount = 0;
            return;
        }
        if (pendingBoxLengthCount > 0 && Math.abs(observedLen - pendingBoxLength) <= Math.max(12.0, pendingBoxLength * 0.14)) {
            pendingBoxLength = pendingBoxLength * 0.5 + observedLen * 0.5;
            pendingBoxLengthCount++;
            if (pendingBoxLengthCount >= 3) {
                estimatedBoxLength = pendingBoxLength;
                pendingBoxLength = 0.0;
                pendingBoxLengthCount = 0;
            }
        } else {
            pendingBoxLength = observedLen;
            pendingBoxLengthCount = 1;
        }
    }

    public void resetControlMotion() {
        lastControlObservationSec = 0.0;
        hasLastError = false;
        hasLastBoxCenterForVel = false;
        sameHoldStartSec = 0.0;
        accelVelCount = 0;
        pendingDwellFlip = false;
        pendingModeLabel = null;
        hasLastTargetXForVel = false;
        filteredErrorRate = 0.0;
        filteredBoxVel = 0.0;
        filteredTargetVel = 0.0;
        prevHoldForReleaseDecay = false;
        lastReleaseStartSec = -10.0;
    }

    public static boolean isUsable(TrackingModels.TrackingFrameResult frame, MacroConfig cfg) {
        return frame != null && frame.targetFound && frame.boxFound
                && frame.boxPixelCount >= cfg.minBoxPixelsToStart
                && (frame.targetPixelCount >= cfg.minTargetLinePixelsToStart
                || "BoxAnchoredContrast".equals(frame.trackingMode)
                || "TrackAnchoredContrast".equals(frame.trackingMode));
    }

    public static boolean isBarPresent(TrackingModels.TrackingFrameResult frame) {
        if (frame == null) return false;
        if (frame.boxFound) return true;
        return frame.targetFound && frame.trackCoverage >= 0.35;
    }

    public static boolean usesOnirifalxPalette(RodProfile rod) {
        return rod != null && rod.boxColor1 == 0xB4DEF6 && rod.boxColor2 == 0x6689B5
                && rod.boxColor3 == 0 && rod.targetLineColor == 0;
    }

    public static boolean usesAstraeusPalette(RodProfile rod) {
        return rod != null && rod.boxColor1 == 0xDAC55C && rod.boxColor2 == 0xA059FF
                && rod.targetLineColor == 0x8C7A82 && rod.boxColor3 == 0;
    }

    private boolean acceptTarget(double x, double now, int width, boolean active) {
        double age = now - lastTargetTimestampSec;
        if (active && hasKnownTarget && age >= 0.0 && age < 0.07
                && Math.abs(x - lastKnownTargetX) > Math.max(64.0, width * (0.13 + age * 1.4))) {
            if (targetJumpConfirmCount == 0 || Math.abs(x - pendingTargetJumpX) > Math.max(30.0, width * 0.06)) {
                pendingTargetJumpX = x;
                targetJumpConfirmCount = 1;
                return false;
            }
            filteredTargetVel = 0.0;
            hasLastTargetXForVel = false;
            hasLastError = false;
            filteredErrorRate = 0.0;
        }
        targetJumpConfirmCount = 0;
        return true;
    }

    public TrackingModels.TrackingFrameResult analyzeFishBuffer(byte[] buf, int w, int h, int stride, int bpp,
            boolean isRgba, RodProfile rod, double nowSec,
            boolean allowContrastFallback, int globalTolBoost, boolean enhancedTracking, boolean screenDimmed) {
        TrackingModels.TrackingFrameResult res = new TrackingModels.TrackingFrameResult();
        res.frameWidth = w;
        res.frameHeight = h;
        res.trackingMode = "None";

        if (buf == null || rod == null || w < 20 || h < 4 || bpp < 3 || stride < w * bpp) return res;
        if (buf.length < (h - 1) * stride + w * bpp) return res;

        final int rOff = isRgba ? 0 : 2;
        final int bOff = isRgba ? 2 : 0;

        if (usesAstraeusPalette(rod) && h >= 12 && w >= 100) {
            if (analyzeAstraeus(buf, stride, bpp, rOff, bOff, nowSec, allowContrastFallback, res)) {
                if (allowContrastFallback && !res.boxFound
                        && (res.trackCoverage >= 0.12 || (hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.22))) {
                    tryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rOff, bOff, rod, nowSec,
                            allowContrastFallback, enhancedTracking, false, 0, res);
                }
                return res;
            }
        }

        if (usesOnirifalxPalette(rod)) {
            int blackLimit = Math.max(12, Math.min(42, 22 + rod.targetLineTolerance + (allowContrastFallback ? globalTolBoost : 0)));
            oniGlitchOut[0] = false;
            analyzeOnirifalxGradient(buf, stride, bpp, rOff, bOff, nowSec, allowContrastFallback, res, blackLimit, oniGlitchOut);
            if (allowContrastFallback && !res.boxFound && !oniGlitchOut[0]
                    && (res.trackCoverage >= 0.12 || (hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.22))) {
                tryRecoverBossTintedBarForSpecialRod(buf, w, h, stride, bpp, rOff, bOff, rod, nowSec,
                        allowContrastFallback, enhancedTracking, true, blackLimit, res);
            }
            return res;
        }

        int tr = RodProfile.r(rod.targetLineColor), tg = RodProfile.g(rod.targetLineColor), tb = RodProfile.b(rod.targetLineColor);
        int b1r = RodProfile.r(rod.boxColor1), b1g = RodProfile.g(rod.boxColor1), b1b = RodProfile.b(rod.boxColor1);
        int b2r = RodProfile.r(rod.boxColor2), b2g = RodProfile.g(rod.boxColor2), b2b = RodProfile.b(rod.boxColor2);
        int b3r = RodProfile.r(rod.boxColor3), b3g = RodProfile.g(rod.boxColor3), b3b = RodProfile.b(rod.boxColor3);
        int kr = RodProfile.r(rod.trackColor), kg = RodProfile.g(rod.trackColor), kb = RodProfile.b(rod.trackColor);

        int activeBoost = (allowContrastFallback && globalTolBoost > 0)
                ? Math.min(18, globalTolBoost)
                : (!allowContrastFallback && screenDimmed && rod.hasCustomUi ? Math.min(6, Math.max(4, globalTolBoost / 2)) : 0);
        int tTol = Math.min(45, Math.max(0, rod.targetLineTolerance) + activeBoost);
        int bTol = Math.min(45, Math.max(0, rod.boxColorTolerance) + activeBoost);

        boolean useB2 = rod.boxColor2 > 0;
        boolean useB3 = rod.boxColor3 > 0;
        boolean allowDim = rod.adaptiveDimming;
        boolean allowTargetDim = allowDim && rod.hasCustomUi;
        boolean hasTrackColor = rod.trackColor > 0;
        int trackSum = hasTrackColor ? (kr + kg + kb) : 0;
        boolean excludeTrackFromBox = hasTrackColor && RodProfile.colorDistance(rod.trackColor, rod.boxColor1) > 34.0;
        boolean excludeTrackFromTarget = hasTrackColor && RodProfile.colorDistance(rod.trackColor, rod.targetLineColor) > 24.0;
        boolean hasDistinctDualEdges = useB2 && RodProfile.colorDistance(rod.boxColor1, rod.boxColor2) > 45.0;

        int g12dx = b2r - b1r, g12dy = b2g - b1g, g12dz = b2b - b1b;
        int g12LenSq = g12dx * g12dx + g12dy * g12dy + g12dz * g12dz;
        int g12MidRgb = (((b1r + b2r) / 2) << 16) | (((b1g + b2g) / 2) << 8) | ((b1b + b2b) / 2);
        boolean useGrad12 = enhancedTracking && useB2 && g12LenSq >= 28 * 28
                && (!hasTrackColor || RodProfile.colorDistance(g12MidRgb, rod.trackColor) > 44.0);
        int g23dx = b3r - b2r, g23dy = b3g - b2g, g23dz = b3b - b2b;
        int g23LenSq = g23dx * g23dx + g23dy * g23dy + g23dz * g23dz;
        int g23MidRgb = (((b2r + b3r) / 2) << 16) | (((b2g + b3g) / 2) << 8) | ((b2b + b3b) / 2);
        boolean useGrad23 = enhancedTracking && useB2 && useB3 && g23LenSq >= 28 * 28
                && (!hasTrackColor || RodProfile.colorDistance(g23MidRgb, rod.trackColor) > 44.0);

        boolean b1Bright = excludeTrackFromBox && (b1r + b1g + b1b) >= 360 && (!hasTrackColor || RodProfile.colorDistance(rod.boxColor1, rod.trackColor) > 60.0);
        boolean b2Bright = useB2 && excludeTrackFromBox && (b2r + b2g + b2b) >= 360 && (!hasTrackColor || RodProfile.colorDistance(rod.boxColor2, rod.trackColor) > 60.0);
        boolean b3Bright = useB3 && excludeTrackFromBox && (b3r + b3g + b3b) >= 360 && (!hasTrackColor || RodProfile.colorDistance(rod.boxColor3, rod.trackColor) > 60.0);

        boolean targetCloseToBox = RodProfile.colorDistance(rod.targetLineColor, rod.boxColor1) < 95.0
                || (useB2 && RodProfile.colorDistance(rod.targetLineColor, rod.boxColor2) < 95.0)
                || (useB3 && RodProfile.colorDistance(rod.targetLineColor, rod.boxColor3) < 95.0);

        int hueMask = computeRodHueEnvelopeMask(rod);
        boolean rodHasRed = (hueMask & 1) != 0;
        boolean rodHasGreen = (hueMask & 2) != 0;
        boolean rodHasBlue = (hueMask & 4) != 0;

        colTarget = rentZeroed(colTarget, w);
        colTargetTop = rentZeroed(colTargetTop, w);
        colTargetBot = rentZeroed(colTargetBot, w);
        colBox = rentZeroed(colBox, w);
        int[] box1ColHits = hasDistinctDualEdges ? (colBox1 = rentZeroed(colBox1, w)) : null;
        int[] box2ColHits = hasDistinctDualEdges ? (colBox2 = rentZeroed(colBox2, w)) : null;
        colTrack = rentZeroed(colTrack, w);
        colVfx = rentZeroed(colVfx, w);

        int[] targetColHits = colTarget;
        int[] targetTopHits = colTargetTop;
        int[] targetBotHits = colTargetBot;
        int[] boxColHits = colBox;
        int[] trackColHits = colTrack;
        int[] vfxColHits = colVfx;

        boolean targetNotPurple = (tb <= tr + 10);
        int topBandEnd = Math.max(2, h / 3);
        int botBandStart = Math.min(h - 2, (h * 2) / 3);

        int targetTotal = 0;
        int boxTotal = 0;

        for (int y = 0; y < h; y++) {
            int rowOff = y * stride;
            for (int x = 0; x < w; x++) {
                int idx = rowOff + x * bpp;
                int pr = buf[idx + rOff] & 0xFF;
                int pg = buf[idx + 1] & 0xFF;
                int pb = buf[idx + bOff] & 0xFF;

                if (enhancedTracking && isForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue)) {
                    vfxColHits[x]++;
                    continue;
                }

                boolean isTrackLike = hasTrackColor && matchColorAdaptive(pr, pg, pb, kr, kg, kb, 16, allowDim, false, false, 0);
                if (isTrackLike && !rod.hasCustomUi) {
                    int pMax = Math.max(pr, Math.max(pg, pb));
                    int pMin = Math.min(pr, Math.min(pg, pb));
                    if ((pMax - pMin) > 22 || pr > pb + 8) isTrackLike = false;
                }
                if (isTrackLike) trackColHits[x]++;

                boolean blockBoxByTrack = excludeTrackFromBox && isTrackLike;
                boolean hitB1 = !blockBoxByTrack && matchColorAdaptive(pr, pg, pb, b1r, b1g, b1b, bTol, allowDim, true, b1Bright, trackSum);
                boolean hitB2 = useB2 && !blockBoxByTrack && matchColorAdaptive(pr, pg, pb, b2r, b2g, b2b, bTol, allowDim, true, b2Bright, trackSum);
                boolean hitB3 = useB3 && !blockBoxByTrack && matchColorAdaptive(pr, pg, pb, b3r, b3g, b3b, bTol, allowDim, true, b3Bright, trackSum);
                boolean hitGrad = false;
                if (!blockBoxByTrack && !hitB1 && !hitB2 && !hitB3) {
                    if (useGrad12 && matchColorGradientSegment(pr, pg, pb, b1r, b1g, b1b, g12dx, g12dy, g12dz, g12LenSq, bTol, allowDim, trackSum)) {
                        hitGrad = true;
                    } else if (useGrad23 && matchColorGradientSegment(pr, pg, pb, b2r, b2g, b2b, g23dx, g23dy, g23dz, g23LenSq, bTol, allowDim, trackSum)) {
                        hitGrad = true;
                    }
                }
                boolean hitAnyBox = hitB1 || hitB2 || hitB3 || hitGrad;

                boolean isTrackExactForTarget = excludeTrackFromTarget
                        && Math.abs(pr - kr) <= 10 && Math.abs(pg - kg) <= 10 && Math.abs(pb - kb) <= 10;
                boolean isPurpleGlowArtifact = hasDistinctDualEdges && targetNotPurple && (pb > pr + 14);
                boolean hitTarget = !isTrackExactForTarget && !isPurpleGlowArtifact
                        && matchColorAdaptive(pr, pg, pb, tr, tg, tb, tTol, allowTargetDim, false, false, 0);

                if (hitAnyBox && hitTarget && targetCloseToBox) {
                    double dTarget = chromaticityDistance(pr, pg, pb, tr, tg, tb);
                    double dBox = chromaticityDistance(pr, pg, pb, b1r, b1g, b1b);
                    if (useB2) {
                        double d2 = chromaticityDistance(pr, pg, pb, b2r, b2g, b2b);
                        if (d2 < dBox) dBox = d2;
                    }
                    if (useB3) {
                        double d3 = chromaticityDistance(pr, pg, pb, b3r, b3g, b3b);
                        if (d3 < dBox) dBox = d3;
                    }
                    if (dTarget + 3.0 < dBox) hitAnyBox = false;
                    else hitTarget = false;
                }

                if (hitAnyBox) {
                    boxColHits[x]++;
                    boxTotal++;
                    if (hasDistinctDualEdges) {
                        if (hitB1) box1ColHits[x]++;
                        if (hitB2) box2ColHits[x]++;
                    }
                }

                if (hitTarget) {
                    targetColHits[x]++;
                    targetTotal++;
                    if (y < topBandEnd) targetTopHits[x]++;
                    else if (y >= botBandStart) targetBotHits[x]++;
                }
            }
        }

        res.targetPixelCount = targetTotal;
        res.boxPixelCount = boxTotal;

        int minColHeight = Math.max(2, Math.min(5, h / 8));
        int trackCols = 0;
        int fullTrackCols = 0;
        int fullTrackMinH = Math.max(minColHeight, h / 2);
        for (int x = 0; x < w; x++) {
            if (trackColHits[x] >= minColHeight) trackCols++;
            if (trackColHits[x] >= fullTrackMinH) fullTrackCols++;
        }
        res.trackCoverage = w > 0 ? (double) trackCols / w : 0.0;
        double fullTrackCoverage = w > 0 ? (double) fullTrackCols / w : 0.0;

        int centerGapBridge = Math.max(18, w / 36);
        int vfxGapBridge = Math.max(42, w / 16);
        int vfxColThreshold = Math.max(2, h / 4);
        int runLen = 0;
        boolean boxFromColor = false;
        boolean isDualEdgeBar = false;

        final double wScale = Math.max(0.55, Math.min(2.2, w / 776.0));
        final int minSpanScaled = Math.max(34, (int) Math.round(60.0 * wScale));
        final int maxRunForDualScaled = Math.max(44, (int) Math.round(75.0 * wScale));
        final int snapDistScaled = Math.max(22, (int) Math.round(34.0 * wScale));

        int boxRunMinH = hasDistinctDualEdges ? minColHeight : Math.max(minColHeight, h / 4);
        if (findLargestHorizontalRun(boxColHits, boxRunMinH, centerGapBridge, vfxColHits, vfxColThreshold, vfxGapBridge, runOut)) {
            int runLeft = runOut[0], runRight = runOut[1], runPixels = runOut[2];
            int candidateLen = runRight - runLeft + 1;
            int minRunPx = (hasTrackColor && res.trackCoverage < 0.12)
                    ? Math.max(120, minColHeight * 24)
                    : Math.max(40, minColHeight * 10);
            int minRunLen = (hasTrackColor && res.trackCoverage < 0.12) ? 40 : 14;
            double avgColFill = candidateLen > 0 ? (double) runPixels / candidateLen : 0.0;
            double minSolidFill = hasDistinctDualEdges ? (double) minColHeight : Math.max(4.0, h * 0.34);
            boolean uniformOuter = !rod.hasCustomUi && hasUniformOuterTrack(buf, w, h, stride, bpp, rOff, bOff, runLeft, runRight, false, false);
            boolean defaultTrackOk = rod.hasCustomUi || !hasTrackColor
                    || uniformOuter || (candidateLen >= (int) (w * 0.82) && res.trackCoverage >= 0.03)
                    || fullTrackCoverage >= 0.20;
            boolean solidContinuityOk = true;
            if (!hasDistinctDualEdges && candidateLen >= Math.max(24, (int) Math.round(40.0 * wScale))) {
                int nonVfxCols = 0, nonVfxHitCols = 0, gapRuns = 0;
                boolean inGap = false;
                for (int x = runLeft; x <= runRight; x++) {
                    if (vfxColHits[x] >= vfxColThreshold) { inGap = false; continue; }
                    nonVfxCols++;
                    if (boxColHits[x] >= boxRunMinH) {
                        nonVfxHitCols++;
                        inGap = false;
                    } else if (!inGap) {
                        gapRuns++;
                        inGap = true;
                    }
                }
                if (gapRuns > 3 || (nonVfxCols > 0 && (double) nonVfxHitCols / nonVfxCols < 0.72)) {
                    solidContinuityOk = false;
                }
            }
            boolean interiorOk = rod.hasCustomUi
                    ? (res.trackCoverage >= 0.15 || hasDistinctDualEdges || hasSmoothUiBoxInterior(buf, w, h, stride, bpp, rOff, bOff, runLeft, runRight, 34.0))
                    : hasSmoothUiBoxInterior(buf, w, h, stride, bpp, rOff, bOff, runLeft, runRight, 18.0);

            if (candidateLen >= minRunLen && candidateLen <= (int) (w * 0.94) && runPixels >= minRunPx
                    && avgColFill >= minSolidFill && defaultTrackOk && solidContinuityOk && interiorOk) {
                runLen = candidateLen;
                res.boxFound = true;
                boxFromColor = true;
                res.boxLeftX = runLeft;
                res.boxRightX = runRight;
                res.boxLengthPx = runLen;
                res.boxCenterX = (runLeft + runRight) * 0.5;
                res.boxPixelCount = runPixels;
                res.trackingMode = "ColorCluster";
            }
        }

        if (hasDistinctDualEdges) {
            int minEdgeH = Math.max(4, (int) (h * 0.45));
            int b1Min = -1, b1Max = -1, b2Min = -1, b2Max = -1;
            int b1Px = 0, b2Px = 0;
            for (int x = 0; x < w; x++) {
                if (box1ColHits[x] >= minEdgeH) {
                    if (b1Min < 0) b1Min = x;
                    b1Max = x;
                    b1Px += box1ColHits[x];
                }
                if (box2ColHits[x] >= minEdgeH) {
                    if (b2Min < 0) b2Min = x;
                    b2Max = x;
                    b2Px += box2ColHits[x];
                }
            }
            boolean needB1 = b1Min < 0;
            boolean needB2 = b2Min < 0;
            if (needB1 || needB2) {
                for (int x = 0; x < w; x++) {
                    if (needB1 && box1ColHits[x] >= minColHeight) {
                        if (b1Min < 0) b1Min = x;
                        b1Max = x;
                        b1Px += box1ColHits[x];
                    }
                    if (needB2 && box2ColHits[x] >= minColHeight) {
                        if (b2Min < 0) b2Min = x;
                        b2Max = x;
                        b2Px += box2ColHits[x];
                    }
                }
            }

            if (b1Min >= 0 && b2Min >= 0) {
                int dualLeft = Math.min(b1Min, b2Min);
                int dualRight = Math.max(b1Max, b2Max);
                int dualLen = dualRight - dualLeft + 1;
                if (runLen < maxRunForDualScaled && dualLen >= minSpanScaled && dualLen <= (int) (w * 0.94) && dualLen > runLen * 1.45) {
                    dualLeft = snapToOuterVerticalBorder(buf, w, h, stride, bpp, rOff, bOff, dualLeft, -1, snapDistScaled);
                    dualRight = snapToOuterVerticalBorder(buf, w, h, stride, bpp, rOff, bOff, dualRight, +1, snapDistScaled);
                    dualLen = dualRight - dualLeft + 1;

                    res.boxFound = true;
                    boxFromColor = true;
                    isDualEdgeBar = true;
                    res.boxLeftX = dualLeft;
                    res.boxRightX = dualRight;
                    res.boxLengthPx = dualLen;
                    res.boxCenterX = (dualLeft + dualRight) * 0.5;
                    res.boxPixelCount = Math.max(boxTotal, b1Px + b2Px);
                    res.trackingMode = "DualEdgeSpan";
                }
            } else if (runLen < maxRunForDualScaled && res.trackCoverage >= (allowContrastFallback ? 0.16 : 0.25)
                    && estimatedBoxLength >= minSpanScaled && (b1Min >= 0 || b2Min >= 0) && runLen < estimatedBoxLength * 0.45) {
                int snappedLeft = b1Min >= 0 ? snapToOuterVerticalBorder(buf, w, h, stride, bpp, rOff, bOff, b1Min, -1, snapDistScaled) : -1;
                int snappedRight = b2Max >= 0 ? snapToOuterVerticalBorder(buf, w, h, stride, bpp, rOff, bOff, b2Max, +1, snapDistScaled) : -1;
                int left = snappedLeft >= 0 ? snappedLeft : Math.max(0, (int) Math.round(snappedRight - estimatedBoxLength));
                int right = snappedLeft >= 0 ? Math.min(w - 1, (int) Math.round(snappedLeft + estimatedBoxLength)) : snappedRight;
                double candCenter = (left + right) * 0.5;
                boolean continuous = !allowContrastFallback || !hasKnownBoxCenter || (nowSec - lastBoxTimestampSec) >= 0.35
                        || Math.abs(candCenter - lastKnownBoxCenterX) <= Math.max(110.0 * wScale, w * 0.18);
                if (right - left >= minSpanScaled && continuous) {
                    res.boxFound = true;
                    boxFromColor = true;
                    isDualEdgeBar = true;
                    res.boxLeftX = left;
                    res.boxRightX = right;
                    res.boxLengthPx = right - left + 1;
                    res.boxCenterX = candCenter;
                    res.boxPixelCount = Math.max(boxTotal, b1Px + b2Px);
                    res.trackingMode = "DualEdgeInferred";
                }
            }
        } else if (!res.boxFound && rod.useContrastFallback && runLen < Math.max(28, (int) Math.round(45.0 * wScale)) && res.trackCoverage >= 0.30) {
            int minEdgeH = Math.max(4, (int) (h * 0.48));
            int edgeL = -1, edgeR = -1, edgePx = 0;
            for (int x = 0; x < w; x++) {
                if (boxColHits[x] >= minEdgeH) {
                    if (edgeL < 0) edgeL = x;
                    edgeR = x;
                    edgePx += boxColHits[x];
                }
            }
            if (edgeL >= 0 && edgeR > edgeL) {
                int span = edgeR - edgeL + 1;
                if (span >= minSpanScaled && span <= (int) (w * 0.94)) {
                    int innerStart = edgeL + 14;
                    int innerEnd = edgeR - 14;
                    int innerTrackCols = 0;
                    int innerTotal = Math.max(1, innerEnd - innerStart + 1);
                    if (innerEnd > innerStart) {
                        for (int x = innerStart; x <= innerEnd; x++) {
                            if (trackColHits[x] >= minColHeight) innerTrackCols++;
                        }
                    }
                    if (innerEnd > innerStart && (double) innerTrackCols / innerTotal >= 0.45) {
                        res.boxFound = true;
                        boxFromColor = true;
                        isDualEdgeBar = true;
                        res.boxLeftX = edgeL;
                        res.boxRightX = edgeR;
                        res.boxLengthPx = span;
                        res.boxCenterX = (edgeL + edgeR) * 0.5;
                        res.boxPixelCount = Math.max(boxTotal, edgePx);
                        res.trackingMode = "HollowDualEdge";
                    }
                }
            }
        }

        if (res.boxFound && boxFromColor) {
            compEdges[0] = res.boxLeftX;
            compEdges[1] = res.boxRightX;
            boolean clipped = tryCompensateBoxEdges(w, nowSec, enhancedTracking, vfxColHits, vfxColThreshold, compEdges);
            if (clipped) {
                res.boxLeftX = compEdges[0];
                res.boxRightX = compEdges[1];
                res.boxCenterX = (compEdges[0] + compEdges[1]) * 0.5;
                res.boxLengthPx = compEdges[1] - compEdges[0] + 1.0;
            }

            boolean acceptColorBox = true;
            if (enhancedTracking && allowContrastFallback && hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.12) {
                double jumpPx = Math.abs(res.boxCenterX - lastKnownBoxCenterX);
                if (jumpPx > Math.max(110.0, w * 0.18)) {
                    if (boxJumpConfirmCount > 0 && Math.abs(res.boxCenterX - pendingBoxJumpX) <= 40.0) {
                        boxJumpConfirmCount++;
                    } else {
                        boxJumpConfirmCount = 1;
                        pendingBoxJumpX = res.boxCenterX;
                    }
                    if (boxJumpConfirmCount < 2) {
                        acceptColorBox = false;
                        res.boxFound = false;
                        boxFromColor = false;
                    }
                } else {
                    boxJumpConfirmCount = 0;
                }
            }

            if (acceptColorBox) {
                if (!clipped) {
                    updateEstimatedBoxLength(res.boxLengthPx, 0.14);
                }
                lastKnownBoxCenterX = res.boxCenterX;
                hasKnownBoxCenter = true;
                lastBoxTimestampSec = nowSec;
                boxJumpConfirmCount = 0;
            }
        }

        // 1c. Self-calibrating median contrast box (strict IDLE + active off-target dimming & BossTintContrast)
        boolean hasRecentKnownBox = allowContrastFallback && hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.22;
        boolean dimDefaultStart = !allowContrastFallback && !rod.hasCustomUi && hasTrackColor
                && fullTrackCoverage >= 0.28 && targetTotal >= h / 2 && rod.adaptiveDimming;
        boolean dimCustomStart = !allowContrastFallback && screenDimmed && rod.hasCustomUi && hasTrackColor
                && fullTrackCoverage >= 0.30 && rod.adaptiveDimming;
        boolean canRunContrastBox = !res.boxFound && (
                (allowContrastFallback && (rod.useContrastFallback || (hasTrackColor && res.trackCoverage >= 0.20) || hasRecentKnownBox))
                || dimDefaultStart || dimCustomStart || (!allowContrastFallback && rod.useContrastFallback && res.trackCoverage >= 0.35));
        boolean boxFromBossTint = false;

        if (canRunContrastBox) {
            boolean requireTrackLikeBg = !allowContrastFallback || res.trackCoverage < 0.30;
            int rodMaxBoxSat = computeMaxBoxSaturation(rod);
            boolean allowWideBarBg = allowContrastFallback
                    && ((hasRecentKnownBox && estimatedBoxLength >= w * 0.58)
                    || (hasTrackColor && res.trackCoverage >= 0.08 && res.trackCoverage <= 0.34));
            int minBossFloor = Math.max(26, (int) Math.round(42.0 * wScale));
            int minBossDefault = Math.max(30, (int) Math.round(48.0 * wScale));
            int minBossSpan = hasRecentKnownBox
                    ? Math.max(minBossFloor, (int) Math.round(estimatedBoxLength * 0.26))
                    : minBossDefault;
            boolean requireFullHeightPass1 = !allowContrastFallback || (!rod.hasCustomUi && res.trackCoverage < 0.20);
            boolean strictNeutralBg = !rod.hasCustomUi && res.trackCoverage < 0.15;
            boolean foundContrast = findAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rOff, bOff, rod.trackColor,
                    rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, requireTrackLikeBg, !allowContrastFallback,
                    false, hasRecentKnownBox, requireFullHeightPass1, minBossDefault, allowWideBarBg, strictNeutralBg, contrastBounds);
            boolean allowBossPass = enhancedTracking && (dimDefaultStart
                    || (allowContrastFallback && (hasRecentKnownBox || (hasTrackColor && res.trackCoverage >= 0.20))));
            if (!foundContrast && allowBossPass) {
                if (findAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rOff, bOff, rod.trackColor,
                        rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                        true, hasRecentKnownBox, true, minBossSpan, allowWideBarBg, strictNeutralBg, contrastBounds)) {
                    foundContrast = true;
                    boxFromBossTint = true;
                }
            }
            if (foundContrast) {
                int cl = contrastBounds[0];
                int cr = contrastBounds[1];
                boolean usedDarkBar = contrastBounds[2] != 0;
                if (!rod.hasCustomUi && !usedDarkBar && cr - cl > Math.max(40, (int) Math.round(64.0 * wScale))) {
                    int l = cl, r = cr;
                    while (l < cl + 16 && l < r && targetColHits[l] >= minColHeight) l++;
                    while (r > cr - 16 && r > l && targetColHits[r] >= minColHeight) r--;
                    if (l > cl && l < r && trackColHits[l] >= minColHeight) {
                        while (l < cl + 32 && l < r && trackColHits[l] >= minColHeight) l++;
                        if (l < cl + 32 && l < r) cl = l;
                    }
                    if (r < cr && r > l && trackColHits[r] >= minColHeight) {
                        while (r > cr - 32 && r > l && trackColHits[r] >= minColHeight) r--;
                        if (r > cr - 32 && r > l) cr = r;
                    }
                }
                int len = cr - cl + 1;
                int minActiveDimLen = Math.max(12, (int) Math.round(16.0 * wScale));
                int minActiveNormLen = Math.max(16, (int) Math.round(24.0 * wScale));
                int minIdleLen = Math.max(24, (int) Math.round(40.0 * wScale));
                int minContrastLen = boxFromBossTint
                        ? minBossSpan
                        : (hasRecentKnownBox ? minActiveDimLen : (allowContrastFallback ? minActiveNormLen : minIdleLen));
                int edgeGuard = Math.max(5, (int) Math.round(8.0 * wScale));
                boolean requireBothOuterSides = !usedDarkBar && boxFromBossTint && (!allowContrastFallback || res.trackCoverage < 0.15);
                boolean idleBossEdgeReject = !allowContrastFallback && boxFromBossTint && (cl <= edgeGuard || cr >= w - 1 - edgeGuard);
                boolean allowColoredOuter = rod.hasCustomUi;
                boolean contrastTrackOk = !idleBossEdgeReject && ((!boxFromBossTint && res.trackCoverage >= 0.20)
                        || hasUniformOuterTrack(buf, w, h, stride, bpp, rOff, bOff, cl, cr, allowColoredOuter, requireBothOuterSides));
                boolean darkBarOnNonTrackOk = !usedDarkBar || res.trackCoverage >= 0.12
                        || (estimatedBoxLength <= 1.0 || len >= estimatedBoxLength * 0.65);
                boolean suddenOceanExplosion = boxFromBossTint && hasRecentKnownBox && estimatedBoxLength > 20.0
                        && res.trackCoverage < 0.12 && len > estimatedBoxLength * 1.45 && (cl <= edgeGuard || cr >= w - 1 - edgeGuard);
                boolean contrastInteriorOk = (rod.hasCustomUi && !boxFromBossTint)
                        ? (res.trackCoverage >= 0.15 || hasSmoothUiBoxInterior(buf, w, h, stride, bpp, rOff, bOff, cl, cr, 30.0))
                        : hasSmoothUiBoxInterior(buf, w, h, stride, bpp, rOff, bOff, cl, cr, 18.0);
                if (len >= minContrastLen && len <= (int) (w * 0.90) && contrastTrackOk && darkBarOnNonTrackOk
                        && contrastInteriorOk && !suddenOceanExplosion) {
                    compEdges[0] = cl;
                    compEdges[1] = cr;
                    boolean cClipped = tryCompensateBoxEdges(w, nowSec, enhancedTracking,
                            boxFromBossTint ? null : vfxColHits, vfxColThreshold, compEdges);
                    double cLeft = compEdges[0];
                    double cRight = compEdges[1];
                    double candCenter = (cLeft + cRight) * 0.5;

                    boolean acceptContrastBox = true;
                    if (allowContrastFallback && hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.12) {
                        double jumpPx = Math.abs(candCenter - lastKnownBoxCenterX);
                        double maxJump = Math.max(95.0 * wScale, w * 0.16);
                        if (jumpPx > maxJump) {
                            if (boxJumpConfirmCount > 0 && Math.abs(candCenter - pendingBoxJumpX) <= 35.0 * wScale) {
                                boxJumpConfirmCount++;
                            } else {
                                boxJumpConfirmCount = 1;
                                pendingBoxJumpX = candCenter;
                            }
                            if (boxJumpConfirmCount < 3) acceptContrastBox = false;
                        } else {
                            boxJumpConfirmCount = 0;
                        }
                    }

                    if (acceptContrastBox) {
                        res.boxFound = true;
                        res.boxLeftX = cLeft;
                        res.boxRightX = cRight;
                        res.boxLengthPx = cRight - cLeft + 1.0;
                        res.boxCenterX = candCenter;
                        res.boxPixelCount = Math.max(res.boxPixelCount, len * Math.max(2, h / 4));
                        res.trackingMode = boxFromBossTint
                                ? "BossTintContrast"
                                : (allowContrastFallback ? "ContrastFallback" : "TrackAnchoredContrast");
                        if (!cClipped) {
                            updateEstimatedBoxLength(res.boxLengthPx, 0.30);
                        }
                        lastKnownBoxCenterX = res.boxCenterX;
                        hasKnownBoxCenter = true;
                        lastBoxTimestampSec = nowSec;
                        boxJumpConfirmCount = 0;
                    }
                }
            }
            if (!res.boxFound) boxFromBossTint = false;
        }

        // 1d. Dimmed hollow dual-edge contrast fallback
        if (!res.boxFound && allowContrastFallback && rod.useContrastFallback && res.trackCoverage >= 0.25 && hasTrackColor) {
            if (findContrastHollowDualEdge(buf, w, h, stride, bpp, rOff, bOff, rod.trackColor, trackColHits, minColHeight,
                    rodHasRed, rodHasGreen, rodHasBlue, hasDistinctDualEdges, rod.boxColor1, rod.boxColor2, contrastBounds)) {
                int hl = contrastBounds[0], hr = contrastBounds[1];
                int hLen = hr - hl + 1;
                res.boxFound = true;
                isDualEdgeBar = true;
                res.boxLeftX = hl;
                res.boxRightX = hr;
                res.boxLengthPx = hLen;
                res.boxCenterX = (hl + hr) * 0.5;
                res.boxPixelCount = Math.max(res.boxPixelCount, h * 12);
                res.trackingMode = "HollowContrast";
                estimatedBoxLength = estimatedBoxLength <= 1.0 ? hLen : (estimatedBoxLength * 0.7 + hLen * 0.3);
                lastKnownBoxCenterX = res.boxCenterX;
                hasKnownBoxCenter = true;
                lastBoxTimestampSec = nowSec;
                boxJumpConfirmCount = 0;
            }
        }

        // 2. TARGET LINE
        final int chevSkipScaled = Math.max(26, (int) Math.round(46.0 * wScale));
        final int edgeMaskScaled = Math.max(5, (int) Math.round(7.0 * wScale));
        final int maxTgtClusterW = Math.max(10, (int) Math.round(14.0 * wScale));
        final int maxTgtSpanW = Math.max(18, (int) Math.round(26.0 * wScale));
        boolean barContextExists = res.boxFound || res.trackCoverage >= 0.12;
        if (isDualEdgeBar) {
            int bl = (int) Math.round(res.boxLeftX);
            int br = (int) Math.round(res.boxRightX);
            int minEndCap = Math.max(2, h / 12);
            for (int x = 0; x < w; x++) {
                if (Math.abs(x - bl) <= edgeMaskScaled || Math.abs(x - br) <= edgeMaskScaled) {
                    targetColHits[x] = 0;
                } else if (box1ColHits != null && box2ColHits != null
                        && ((x > bl && x < bl + chevSkipScaled && box1ColHits[x] >= 2)
                        || (x < br && x > br - chevSkipScaled && box2ColHits[x] >= 2))) {
                    targetColHits[x] = 0;
                } else if (targetTopHits[x] < minEndCap || targetBotHits[x] < minEndCap) {
                    targetColHits[x] = 0;
                }
            }
        }

        double bestTargetX = 0.0;
        int bestTargetMass = 0;
        int targetMinH = (!allowContrastFallback && h >= 16)
                ? Math.max(minColHeight + 2, (int) (h * 0.42))
                : Math.max(minColHeight, (int) (h * (isDualEdgeBar ? 0.35 : 0.30)));
        boolean recentTgt = allowContrastFallback && hasKnownTarget && (nowSec - lastTargetTimestampSec) < 0.18;
        double preferTgtX = recentTgt ? lastKnownTargetX : -1.0;
        boolean foundColorTarget = false;

        if (barContextExists) {
            if (enhancedTracking && h >= 12) {
                int bandMin = Math.max(1, h / 10);
                colStraight = rentZeroed(colStraight, w);
                for (int x = 0; x < w; x++) {
                    if (targetColHits[x] < targetMinH) continue;
                    boolean sameLine = recentTgt && Math.abs(x - lastKnownTargetX) <= w * 0.055;
                    if ((targetTopHits[x] >= bandMin && targetBotHits[x] >= bandMin)
                            || (sameLine && targetColHits[x] >= Math.max(targetMinH, (int) (h * 0.45)))) {
                        colStraight[x] = targetColHits[x];
                    }
                }
                if (findBestColumnCluster(colStraight, targetMinH, maxTgtClusterW, clusterCenterOut, clusterMassOut, maxTgtSpanW, preferTgtX)) {
                    foundColorTarget = true;
                    bestTargetX = clusterCenterOut[0];
                    bestTargetMass = clusterMassOut[0];
                }

                if (!foundColorTarget) {
                    int colFloor = Math.max(2, targetMinH / 2);
                    int bandFloor = Math.max(2, h / 6);
                    double bestSlashScore = 0.0;
                    int sx = 0;
                    while (sx < w) {
                        if (targetColHits[sx] < colFloor) { sx++; continue; }
                        int first = sx, hits = 0, upper = 0, lower = 0;
                        double weighted = 0.0;
                        while (sx < w && targetColHits[sx] >= colFloor) {
                            hits += targetColHits[sx];
                            upper += targetTopHits[sx];
                            lower += targetBotHits[sx];
                            weighted += sx * targetColHits[sx];
                            sx++;
                        }
                        int cw = sx - first;
                        if (cw < 2 || cw > maxTgtSpanW || hits < targetMinH * 2) continue;
                        double cx = weighted / hits;
                        boolean closeToLast = recentTgt && Math.abs(cx - lastKnownTargetX) <= w * 0.055;
                        if ((upper < bandFloor || lower < bandFloor) && !(closeToLast && hits >= h * 2)) continue;
                        double sc = hits * (closeToLast ? 1.35 : 1.0);
                        if (sc > bestSlashScore) {
                            bestSlashScore = sc;
                            bestTargetX = cx;
                            bestTargetMass = hits;
                            foundColorTarget = true;
                        }
                    }
                }
            }

            if (!foundColorTarget && (allowContrastFallback || h < 16)) {
                if (findBestColumnCluster(targetColHits, targetMinH, maxTgtClusterW, clusterCenterOut, clusterMassOut, maxTgtSpanW, preferTgtX)) {
                    foundColorTarget = true;
                    bestTargetX = clusterCenterOut[0];
                    bestTargetMass = clusterMassOut[0];
                }
            }
        }

        if (foundColorTarget && acceptTarget(bestTargetX, nowSec, w, allowContrastFallback)) {
            res.targetFound = true;
            res.targetLineX = bestTargetX;
            res.targetPixelCount = bestTargetMass;
            lastKnownTargetX = bestTargetX;
            hasKnownTarget = true;
            lastTargetTimestampSec = nowSec;
            targetJumpConfirmCount = 0;
        } else if (!foundColorTarget && barContextExists) {
            boolean outerTrackOk = res.boxFound
                    && hasUniformOuterTrack(buf, w, h, stride, bpp, rOff, bOff,
                    (int) Math.round(res.boxLeftX), (int) Math.round(res.boxRightX), rod.hasCustomUi || boxFromBossTint, false);
            boolean customTrackOk = res.trackCoverage >= 0.10
                    || (rod.hasCustomUi && (res.boxLengthPx >= w * 0.78 || outerTrackOk));
            boolean defaultContrastTrackOk = res.trackCoverage >= 0.12 || outerTrackOk;
            boolean boxAnchored = res.boxFound && res.boxPixelCount >= 30
                    && ((allowContrastFallback && (rod.hasCustomUi ? customTrackOk : defaultContrastTrackOk))
                    || res.trackCoverage >= 0.20 || (!rod.hasCustomUi && outerTrackOk));
            boolean trackAnchored = res.trackCoverage >= 0.32 && rod.useContrastFallback;
            if (boxAnchored || trackAnchored || (allowContrastFallback && rod.useContrastFallback && customTrackOk)) {
                double minContrast = (boxAnchored || trackAnchored) ? ((res.trackCoverage >= 0.12 || outerTrackOk) ? 20.0 : 26.0) : 38.0;
                int skipEdge1 = res.boxFound ? (int) Math.round(res.boxLeftX) : -999;
                int skipEdge2 = res.boxFound ? (int) Math.round(res.boxRightX) : -999;
                double preferX = (allowContrastFallback && hasKnownTarget && (nowSec - lastTargetTimestampSec) < 0.30)
                        ? lastKnownTargetX : -1.0;
                if (findContrastTargetLine(buf, w, h, stride, bpp, rOff, bOff, minContrast, skipEdge1, skipEdge2,
                        isDualEdgeBar, box1ColHits, box2ColHits, rodHasRed, rodHasGreen, rodHasBlue, preferX, !boxFromBossTint, contrastTargetXOut)) {
                    double contrastX = contrastTargetXOut[0];
                    if (acceptTarget(contrastX, nowSec, w, allowContrastFallback)) {
                        res.targetFound = true;
                        res.targetLineX = contrastX;
                        res.targetPixelCount = Math.max(res.targetPixelCount, Math.max(8, h / 2));
                        if (!boxFromColor && trackAnchored && "None".equals(res.trackingMode)) {
                            res.trackingMode = "TrackAnchoredContrast";
                        } else if (boxFromColor && boxAnchored && !isDualEdgeBar) {
                            res.trackingMode = "BoxAnchoredContrast";
                        } else if (!isDualEdgeBar && "None".equals(res.trackingMode)) {
                            res.trackingMode = "ContrastFallback";
                        }
                        lastKnownTargetX = contrastX;
                        hasKnownTarget = true;
                        lastTargetTimestampSec = nowSec;
                        targetJumpConfirmCount = 0;
                    }
                }
            }
        }

        return res;
    }

    private boolean analyzeAstraeus(byte[] pixels, int stride, int bpp, int rOff, int bOff,
            double now, boolean active, TrackingModels.TrackingFrameResult f) {
        int w = f.frameWidth, h = f.frameHeight;
        if (astraRed == null || astraRed.length < w) {
            astraRed = new int[w];
            astraGreen = new int[w];
            astraBlue = new int[w];
        }
        int[] red = astraRed, green = astraGreen, blue = astraBlue;
        int y0 = Math.max(1, h / 9), rows = Math.max(2, h / 6);
        int track = 0, solidGold = 0, solidViolet = 0, marker = 0;
        for (int x = 0; x < w; x++) {
            int rt = 0, gt = 0, bt = 0, rb = 0, gb = 0, bb = 0;
            for (int y = y0; y < y0 + rows; y++) {
                int top = y * stride + x * bpp;
                int bottom = (h - 1 - y) * stride + x * bpp;
                rt += pixels[top + rOff] & 0xFF; gt += pixels[top + 1] & 0xFF; bt += pixels[top + bOff] & 0xFF;
                rb += pixels[bottom + rOff] & 0xFF; gb += pixels[bottom + 1] & 0xFF; bb += pixels[bottom + bOff] & 0xFF;
            }
            int r = red[x] = Math.min(rt, rb) / rows;
            int g = green[x] = Math.min(gt, gb) / rows;
            int b = blue[x] = Math.min(bt, bb) / rows;
            if (r < 80 && g < 70 && b < 105 && b > g + 6 && b > r) track++;
            if (r >= 80 && Math.abs(g - r) < 35 && Math.abs(b - r) < 55) marker++;
            if (r > 70 && g > 54 && g > b + 18 && r > b + 32) solidGold++;
            if (b > 85 && b > g + 42 && b > r + 20) solidViolet++;
        }
        f.trackCoverage = (double) track / w;
        if (solidGold > w / 18) return false;
        if (f.trackCoverage < 0.55) return true;

        int gap = Math.max(4, (int) Math.round(w * 0.0116));
        boolean recentTarget = active && hasKnownTarget && now - lastTargetTimestampSec < 0.16;
        double nearBand = Math.max(38.0, w * 0.06);
        int fishL = -1, fishR = -1, best = 30;
        for (int l = 1; l < w - gap + 1; l++) {
            if (red[l] < 75 || green[l] < 60) continue;
            for (int r = l + gap - 1; r <= l + gap + 1 && r < w; r++) {
                if (red[r] < 75 || green[r] < 60) continue;
                int mid = (l + r) / 2;
                int interiorRed = (r - l < 4) ? red[mid] : ((red[mid - 1] + red[mid + 1]) / 2);
                int contrast = Math.min(red[l], red[r]) - interiorRed;
                int score = contrast - Math.abs(r - l - gap) * 5;
                if (recentTarget && Math.abs((l + r) * 0.5 - lastKnownTargetX) <= nearBand) score += 18;
                if (score > best) { best = score; fishL = l; fishR = r; }
            }
        }
        int left = -1, right = -1;
        int offset = Math.max(3, gap / 2);
        for (int x = 0; x < w; x++) {
            if (fishL >= 0 && x >= fishL - offset && x <= fishR + offset) continue;
            int l = Math.max(0, x - offset), r = Math.min(w - 1, x + offset);
            int mid = (h / 2) * stride + x * bpp;
            int midR = pixels[mid + rOff] & 0xFF;
            int midB = pixels[mid + bOff] & 0xFF;
            int warm = Math.min(red[x], midR) - Math.max(red[l], red[r]);
            int cool = Math.min(blue[x], midB) - Math.max(blue[l], blue[r]);
            if (left < 0 && red[x] > 80 && green[x] > 65 && red[x] >= blue[x] - 10 && warm > 24) left = x;
            if (blue[x] > 95 && blue[x] > green[x] + 28 && blue[x] > red[x] + 15 && cool > 20
                    && (red[x] < 178 || blue[x] - green[x] > 75)) {
                right = x;
            }
        }
        boolean recent = active && hasKnownBoxCenter && now - lastBoxTimestampSec < 0.30 && estimatedBoxLength > 0.0;
        boolean inferred = false;
        if (recent && (left < 0 || right < 0 || right - left < estimatedBoxLength - Math.max(9.0, w * 0.025))) {
            double half = (estimatedBoxLength - 1.0) / 2.0;
            double dl = left < 0 ? w : Math.abs(left + half - lastKnownBoxCenterX);
            double dr = right < 0 ? w : Math.abs(right - half - lastKnownBoxCenterX);
            double astraScale = Math.max(0.55, Math.min(2.2, w / 776.0));
            boolean symmetricBossShrink = left >= 0 && right >= 0 && (right - left) >= w * 0.14
                    && Math.abs((left + right) * 0.5 - lastKnownBoxCenterX) + 8.0 * astraScale < Math.min(dl, dr);
            if (!symmetricBossShrink && Math.min(dl, dr) <= w * 0.11) {
                if (dl < dr) right = left + (int) Math.round(2.0 * half);
                else left = right - (int) Math.round(2.0 * half);
                inferred = true;
            }
        }
        if (fishL < 0) {
            return !(marker >= 2 && (solidGold >= 2 || solidViolet >= 2)
                    && ((left >= 0 && right - left >= w * 0.18) || (recent && (left >= 0 || right >= 0))));
        }
        int maxClipPad = inferred ? Math.max(offset * 2, (int) Math.round(estimatedBoxLength * 0.45)) : (offset * 2);
        if (left < -maxClipPad || right >= w + maxClipPad || right - left < w * 0.14
                || right - left > w * 0.94 || (!inferred && left < 0)) {
            return true;
        }
        f.boxFound = true;
        f.boxLeftX = left;
        f.boxRightX = right;
        f.boxLengthPx = right - left + 1;
        f.boxCenterX = (right + left) * 0.5;
        f.boxPixelCount = 2 * h;
        f.trackingMode = inferred ? "AstraeusInferred" : "AstraeusRails";
        if (!inferred) {
            updateEstimatedBoxLength(f.boxLengthPx, 0.15);
        }
        hasKnownBoxCenter = true;
        lastKnownBoxCenterX = f.boxCenterX;
        lastBoxTimestampSec = now;
        double target = (fishL + fishR) * 0.5;
        if (acceptTarget(target, now, w, active)) {
            f.targetFound = true;
            f.targetLineX = lastKnownTargetX = target;
            f.targetPixelCount = 4 * rows;
            hasKnownTarget = true;
            lastTargetTimestampSec = now;
        }
        return true;
    }

    private void analyzeOnirifalxGradient(byte[] buffer, int stride, int bpp, int rOff, int bOff,
            double nowSec, boolean allowDimRecovery, TrackingModels.TrackingFrameResult frame, int blackLimit,
            boolean[] rejectedWidthGlitchOut) {
        rejectedWidthGlitchOut[0] = false;
        int width = frame.frameWidth;
        int height = frame.frameHeight;
        oniBody = rentZeroed(oniBody, width);
        int[] dimBody = allowDimRecovery ? (oniDimBody = rentZeroed(oniDimBody, width)) : null;
        oniLight = rentZeroed(oniLight, width);
        int[] dimLight = allowDimRecovery ? (oniDimLight = rentZeroed(oniDimLight, width)) : null;
        oniShade = rentZeroed(oniShade, width);
        int[] dimShade = allowDimRecovery ? (oniDimShade = rentZeroed(oniDimShade, width)) : null;
        colVfx = rentZeroed(colVfx, width);
        colTarget = rentZeroed(colTarget, width);
        colTargetTop = rentZeroed(colTargetTop, width);
        colTargetBot = rentZeroed(colTargetBot, width);

        int[] body = oniBody, light = oniLight, shade = oniShade;
        int[] vfxCol = colVfx, target = colTarget, targetUpper = colTargetTop, targetLower = colTargetBot;

        int columnMin = Math.max(3, height * 35 / 100);
        int targetMin = Math.max(4, height * 42 / 100);
        boolean recentTarget = hasKnownTarget && nowSec - lastTargetTimestampSec < 0.14;
        boolean recentBox = hasKnownBoxCenter && nowSec - lastBoxTimestampSec < 0.35;
        int trackCols = 0;

        for (int x = 0; x < width; x++) {
            int top = 0, bottom = 0, darkTrack = 0;
            for (int y = 0; y < height; y++) {
                int offset = y * stride + x * bpp;
                int r = buffer[offset + rOff] & 0xFF;
                int g = buffer[offset + 1] & 0xFF;
                int b = buffer[offset + bOff] & 0xFF;
                if (r <= 36 && g <= 36 && b <= 40) darkTrack++;
                if ((r - Math.max(g, b) >= 58 && r >= 115) || (g - Math.max(r, b) >= 54 && g >= 110)) {
                    vfxCol[x]++;
                    continue;
                }
                int greenDelta = g - r, blueDelta = b - g;
                if (r >= 83 && g >= 113 && b >= 159
                        && greenDelta >= 25 && greenDelta <= 49 && blueDelta >= 19 && blueDelta <= 61
                        && Math.abs(greenDelta * 10 - (r + 200)) < 115
                        && Math.abs(blueDelta * 10 - (820 - 3 * r)) < 95) {
                    body[x]++;
                    if (r > 151 && g > 187 && b > 215) light[x]++;
                    if (r < 147 && g < 191) shade[x]++;
                } else if (allowDimRecovery && recentBox && r >= 38 && g >= 53 && b >= 68
                        && greenDelta >= 10 && greenDelta <= 48 && blueDelta >= 7 && blueDelta <= 58 && (b - r) >= 23) {
                    dimBody[x]++;
                    if (b >= 100 && g >= 88 && 4 * r >= 5 * (b - r) && blueDelta < greenDelta + 2) dimLight[x]++;
                    if (b < 145 && blueDelta >= greenDelta && 3 * r < 5 * (b - r)) dimShade[x]++;
                }
                if (Math.max(r, Math.max(g, b)) < blackLimit) {
                    if (y < height / 3) top++;
                    if (y >= height * 2 / 3) bottom++;
                    target[x]++;
                }
            }
            targetUpper[x] = top;
            targetLower[x] = bottom;
            if (darkTrack >= columnMin) trackCols++;
        }
        frame.trackCoverage = width > 0 ? (double) trackCols / width : 0.0;

        int vfxThresh = Math.max(2, height / 4);
        int vfxBridge = Math.max(42, width / 16);
        int normalBridge = Math.max(12, width * 21 / 776);
        boolean usedDimPass = false;
        boolean foundRun = findLargestHorizontalRun(body, columnMin, normalBridge, vfxCol, vfxThresh, vfxBridge, runOut);
        if ((!foundRun || runOut[1] - runOut[0] + 1 < Math.max(20, width / 10)) && allowDimRecovery && recentBox) {
            foundRun = findLargestHorizontalRun(dimBody, columnMin, normalBridge, vfxCol, vfxThresh, vfxBridge, runOut);
            usedDimPass = foundRun;
        }
        if (!foundRun) return;

        int left = runOut[0], right = runOut[1], pixels = runOut[2];
        int span = right - left + 1;
        if (span < Math.max(20, width / 10) || span > width * 0.86) return;
        int[] useLight = usedDimPass ? dimLight : light;
        int[] useShade = usedDimPass ? dimShade : shade;
        int lightCount = 0, shadeCount = 0;
        double lightSum = 0.0, shadeSum = 0.0;
        for (int x = left; x <= right; x++) {
            if (useLight[x] >= columnMin) { lightCount++; lightSum += x; }
            if (useShade[x] >= columnMin) { shadeCount++; shadeSum += x; }
        }

        int edgeMargin = Math.max(3, width / 155);
        boolean leftClipped = left <= edgeMargin;
        boolean rightClipped = right >= width - 1 - edgeMargin;
        boolean recentWidth = estimatedBoxLength > 0.0 && nowSec - lastBoxTimestampSec < 0.28;
        boolean clipped = recentWidth && span < estimatedBoxLength * 0.97 && span >= estimatedBoxLength * 0.42 && (leftClipped || rightClipped);
        boolean fullGradient = lightCount >= Math.max(5, span * 0.20) && shadeCount >= Math.max(4, span * 0.12)
                && (shadeSum / shadeCount) - (lightSum / lightCount) >= span * 0.28;
        if (!fullGradient && !(clipped && ((rightClipped && lightCount >= span * 0.28) || (leftClipped && shadeCount >= span * 0.20)))) {
            return;
        }
        if (!clipped && recentWidth && Math.abs(span - estimatedBoxLength) > estimatedBoxLength * 0.24) {
            if (pendingBoxLengthCount > 0 && Math.abs(span - pendingBoxLength) <= Math.max(12.0, pendingBoxLength * 0.14)) {
                pendingBoxLength = pendingBoxLength * 0.5 + span * 0.5;
                pendingBoxLengthCount++;
            } else {
                pendingBoxLength = span;
                pendingBoxLengthCount = 1;
            }
            if (pendingBoxLengthCount < 3) {
                rejectedWidthGlitchOut[0] = true;
                return;
            }
            estimatedBoxLength = pendingBoxLength;
            pendingBoxLength = 0.0;
            pendingBoxLengthCount = 0;
        } else if (!clipped) {
            pendingBoxLength = 0.0;
            pendingBoxLengthCount = 0;
        }

        frame.boxFound = true;
        frame.boxLeftX = clipped && leftClipped ? right - estimatedBoxLength + 1 : left;
        frame.boxRightX = clipped && rightClipped ? left + estimatedBoxLength - 1 : right;
        frame.boxCenterX = (frame.boxLeftX + frame.boxRightX) * 0.5;
        frame.boxLengthPx = frame.boxRightX - frame.boxLeftX + 1.0;
        frame.boxPixelCount = pixels;
        frame.trackingMode = usedDimPass ? "OnirifalxDimmed" : "OnirifalxGradient";
        if (!clipped) {
            estimatedBoxLength = recentWidth ? 0.92 * estimatedBoxLength + 0.08 * span : span;
        }
        lastKnownBoxCenterX = frame.boxCenterX;
        hasKnownBoxCenter = true;
        lastBoxTimestampSec = nowSec;

        int narrow = Math.max(14, width / 42);
        colStraight = rentZeroed(colStraight, width);
        for (int x = 0; x < width; x++) {
            int bandHits = Math.max(2, height / 8);
            boolean sameLine = recentTarget && Math.abs(x - lastKnownTargetX) <= width * 0.045;
            if ((targetUpper[x] >= bandHits && targetLower[x] >= bandHits)
                    || (sameLine && target[x] >= height * 0.52)) {
                colStraight[x] = target[x];
            }
        }
        double targetX = 0.0;
        int mass = 0;
        boolean targetFound = findBestColumnCluster(colStraight, targetMin, Math.max(8, width / 45),
                clusterCenterOut, clusterMassOut, narrow, -1.0);
        if (targetFound) {
            targetX = clusterCenterOut[0];
            mass = clusterMassOut[0];
        }
        if (!targetFound) {
            int columnFloor = Math.max(3, targetMin / 2);
            int bandFloor = Math.max(4, height / 4);
            int x0 = 0;
            while (x0 < width) {
                if (target[x0] < columnFloor) { x0++; continue; }
                int first = x0, hits = 0, upper = 0, lower = 0;
                double weighted = 0.0;
                while (x0 < width && target[x0] >= columnFloor) {
                    hits += target[x0];
                    upper += targetUpper[x0];
                    lower += targetLower[x0];
                    weighted += x0 * target[x0];
                    x0++;
                }
                double center = weighted / hits;
                boolean closeToLast = recentTarget && Math.abs(center - lastKnownTargetX) <= width * 0.045;
                if (x0 - first < 2 || x0 - first > narrow || hits <= mass) continue;
                if ((upper < bandFloor || lower < bandFloor) && !(closeToLast && hits > height * 2)) continue;
                targetFound = true;
                targetX = center;
                mass = hits;
            }
        }
        if (!targetFound && recentTarget) {
            int strongest = 0;
            for (int x = 0; x < width; x++) {
                if (Math.abs(x - lastKnownTargetX) > width * 0.035
                        || target[x] < Math.max(4, height / 6) || vfxCol[x] < height / 3
                        || Math.max(targetUpper[x], targetLower[x]) < height / 7
                        || target[x] + vfxCol[x] < height * 0.65 || target[x] <= strongest) continue;
                strongest = target[x];
                targetFound = true;
                targetX = x;
                mass = target[x] + vfxCol[x];
            }
        }
        if (targetFound && acceptTarget(targetX, nowSec, width, allowDimRecovery)) {
            frame.targetFound = true;
            frame.targetLineX = targetX;
            frame.targetPixelCount = mass;
            hasKnownTarget = true;
            lastKnownTargetX = targetX;
            lastTargetTimestampSec = nowSec;
        }
    }

    private void tryRecoverBossTintedBarForSpecialRod(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            RodProfile rod, double nowSec, boolean allowContrastFallback, boolean enhancedTracking,
            boolean useBlackOnirifalxTarget, int blackLimit, TrackingModels.TrackingFrameResult res) {
        int hueMask = computeRodHueEnvelopeMask(rod);
        boolean rodHasRed = (hueMask & 1) != 0;
        boolean rodHasGreen = (hueMask & 2) != 0;
        boolean rodHasBlue = (hueMask & 4) != 0;
        int rodMaxBoxSat = computeMaxBoxSaturation(rod);
        double wScale = Math.max(0.55, Math.min(2.2, w / 776.0));
        boolean hasRecentKnownBox = allowContrastFallback && hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.22;
        int minBossFloor = Math.max(26, (int) Math.round(42.0 * wScale));
        int minBossDefault = Math.max(30, (int) Math.round(48.0 * wScale));
        int minBossSpan = hasRecentKnownBox ? Math.max(minBossFloor, (int) Math.round(estimatedBoxLength * 0.26)) : minBossDefault;
        boolean bossTint = false;
        boolean found = findAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rOff, bOff, rod.trackColor,
                rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                false, hasRecentKnownBox, true, minBossDefault, true, false, contrastBounds);
        if (!found && enhancedTracking) {
            found = findAdaptiveContrastSliderBox(buf, w, h, stride, bpp, rOff, bOff, rod.trackColor,
                    rodHasRed, rodHasGreen, rodHasBlue, rodMaxBoxSat, true, !allowContrastFallback,
                    true, hasRecentKnownBox, true, minBossSpan, true, false, contrastBounds);
            bossTint = found;
        }
        if (!found) return;

        int cl = contrastBounds[0];
        int cr = contrastBounds[1];
        boolean usedDarkBar = contrastBounds[2] != 0;
        int len = cr - cl + 1;
        int minLen = bossTint ? minBossSpan : (hasRecentKnownBox ? Math.max(12, (int) Math.round(16.0 * wScale)) : minBossDefault);
        if (len < minLen || len > (int) (w * 0.90)) return;
        boolean requireBothSides = !usedDarkBar && res.trackCoverage < 0.15;
        if (!hasUniformOuterTrack(buf, w, h, stride, bpp, rOff, bOff, cl, cr, true, requireBothSides)) return;
        if (!hasSmoothUiBoxInterior(buf, w, h, stride, bpp, rOff, bOff, cl, cr, 18.0)) return;
        int edgeGuard = Math.max(5, (int) Math.round(8.0 * wScale));
        if (bossTint && hasRecentKnownBox && estimatedBoxLength > 20.0 && res.trackCoverage < 0.12
                && len > estimatedBoxLength * 1.45 && (cl <= edgeGuard || cr >= w - 1 - edgeGuard)) return;

        compEdges[0] = cl;
        compEdges[1] = cr;
        boolean clipped = tryCompensateBoxEdges(w, nowSec, enhancedTracking, null, 0, compEdges);
        double cLeft = compEdges[0];
        double cRight = compEdges[1];
        if (cLeft < -24.0 * wScale || cRight > w + 24.0 * wScale) return;
        double candCenter = (cLeft + cRight) * 0.5;
        if (allowContrastFallback && hasKnownBoxCenter && (nowSec - lastBoxTimestampSec) < 0.25) {
            double jumpPx = Math.abs(candCenter - lastKnownBoxCenterX);
            double maxJump = Math.max(95.0 * wScale, w * 0.16);
            if (jumpPx > maxJump) return;
        }

        res.boxFound = true;
        res.boxLeftX = cLeft;
        res.boxRightX = cRight;
        res.boxCenterX = candCenter;
        res.boxLengthPx = cRight - cLeft + 1.0;
        res.boxPixelCount = Math.max(res.boxPixelCount, len * Math.max(2, h / 4));
        res.trackingMode = bossTint ? "BossTintContrast" : "ContrastFallback";
        if (!clipped) updateEstimatedBoxLength(res.boxLengthPx, 0.25);
        lastKnownBoxCenterX = res.boxCenterX;
        hasKnownBoxCenter = true;
        lastBoxTimestampSec = nowSec;
        boxJumpConfirmCount = 0;

        double preferX = (allowContrastFallback && hasKnownTarget && (nowSec - lastTargetTimestampSec) < 0.30)
                ? lastKnownTargetX : -1.0;
        if (useBlackOnirifalxTarget) {
            int[] targetHits = colTarget = rentZeroed(colTarget, w);
            int[] targetTop = colTargetTop = rentZeroed(colTargetTop, w);
            int[] targetBot = colTargetBot = rentZeroed(colTargetBot, w);
            int topEnd = Math.max(2, h / 3);
            int botStart = Math.min(h - 2, (h * 2) / 3);
            int scanL = Math.max(0, cl + 3);
            int scanR = Math.min(w - 1, cr - 3);
            for (int y = 0; y < h; y++) {
                int rowOff = y * stride;
                for (int x = scanL; x <= scanR; x++) {
                    int idx = rowOff + x * bpp;
                    int pr = buf[idx + rOff] & 0xFF;
                    int pg = buf[idx + 1] & 0xFF;
                    int pb = buf[idx + bOff] & 0xFF;
                    if (Math.max(pr, Math.max(pg, pb)) < blackLimit) {
                        targetHits[x]++;
                        if (y < topEnd) targetTop[x]++;
                        else if (y >= botStart) targetBot[x]++;
                    }
                }
            }
            int targetMin = Math.max(4, h * 36 / 100);
            int bandMin = Math.max(1, h / 10);
            int[] straight = colStraight = rentZeroed(colStraight, w);
            for (int x = scanL; x <= scanR; x++) {
                if (targetHits[x] >= targetMin && targetTop[x] >= bandMin && targetBot[x] >= bandMin) {
                    straight[x] = targetHits[x];
                }
            }
            if (findBestColumnCluster(straight, targetMin, Math.max(8, w / 45), clusterCenterOut, clusterMassOut, Math.max(14, w / 42), preferX)
                    && acceptTarget(clusterCenterOut[0], nowSec, w, allowContrastFallback)) {
                res.targetFound = true;
                res.targetLineX = clusterCenterOut[0];
                res.targetPixelCount = clusterMassOut[0];
                hasKnownTarget = true;
                lastKnownTargetX = res.targetLineX;
                lastTargetTimestampSec = nowSec;
                return;
            }
        } else if (rod.targetLineColor > 0) {
            int tr = RodProfile.r(rod.targetLineColor), tg = RodProfile.g(rod.targetLineColor), tb = RodProfile.b(rod.targetLineColor);
            int tTol = Math.min(42, Math.max(14, rod.targetLineTolerance));
            int[] targetHits = colTarget = rentZeroed(colTarget, w);
            int[] targetTop = colTargetTop = rentZeroed(colTargetTop, w);
            int[] targetBot = colTargetBot = rentZeroed(colTargetBot, w);
            int topEnd = Math.max(2, h / 3);
            int botStart = Math.min(h - 2, (h * 2) / 3);
            int skipEdge = Math.max(4, (int) Math.round(5.0 * wScale));
            for (int y = 0; y < h; y++) {
                int rowOff = y * stride;
                for (int x = 0; x < w; x++) {
                    if (Math.abs(x - cl) <= skipEdge || Math.abs(x - cr) <= skipEdge) continue;
                    int idx = rowOff + x * bpp;
                    int pr = buf[idx + rOff] & 0xFF;
                    int pg = buf[idx + 1] & 0xFF;
                    int pb = buf[idx + bOff] & 0xFF;
                    if (matchColorAdaptive(pr, pg, pb, tr, tg, tb, tTol, rod.adaptiveDimming, false, false, 0)) {
                        targetHits[x]++;
                        if (y < topEnd) targetTop[x]++;
                        else if (y >= botStart) targetBot[x]++;
                    }
                }
            }
            int targetMin = Math.max(4, h * 36 / 100);
            int bandMin = Math.max(1, h / 10);
            int[] straight = colStraight = rentZeroed(colStraight, w);
            for (int x = 0; x < w; x++) {
                if (targetHits[x] >= targetMin && targetTop[x] >= bandMin && targetBot[x] >= bandMin) {
                    straight[x] = targetHits[x];
                }
            }
            if (findBestColumnCluster(straight, targetMin, Math.max(10, (int) Math.round(14.0 * wScale)),
                    clusterCenterOut, clusterMassOut, Math.max(18, (int) Math.round(26.0 * wScale)), preferX)
                    && acceptTarget(clusterCenterOut[0], nowSec, w, allowContrastFallback)) {
                res.targetFound = true;
                res.targetLineX = clusterCenterOut[0];
                res.targetPixelCount = clusterMassOut[0];
                hasKnownTarget = true;
                lastKnownTargetX = res.targetLineX;
                lastTargetTimestampSec = nowSec;
                return;
            }
        }

        if (findContrastTargetLine(buf, w, h, stride, bpp, rOff, bOff, 20.0, (int) Math.round(cLeft), (int) Math.round(cRight),
                false, null, null, rodHasRed, rodHasGreen, rodHasBlue, preferX, !bossTint, contrastTargetXOut)
                && acceptTarget(contrastTargetXOut[0], nowSec, w, allowContrastFallback)) {
            res.targetFound = true;
            res.targetLineX = contrastTargetXOut[0];
            res.targetPixelCount = Math.max(8, h / 2);
            hasKnownTarget = true;
            lastKnownTargetX = res.targetLineX;
            lastTargetTimestampSec = nowSec;
        }
    }

    public TrackingModels.PdControlOutput computePdControl(TrackingModels.TrackingFrameResult frame,
            RodProfile rod, MacroConfig cfg, double deltaTimeSec, boolean currentHolding, double nowSec) {
        TrackingModels.PdControlOutput outp = new TrackingModels.PdControlOutput();
        outp.shouldHold = currentHolding;
        outp.modeLabel = "Idle";
        if (frame == null || !frame.targetFound || !frame.boxFound) {
            resetControlMotion();
            outp.shouldHold = false;
            return outp;
        }

        if (nowSec <= 0.0) {
            nowSec = lastControlObservationSec > 0.0
                    ? lastControlObservationSec + Math.max(0.01, deltaTimeSec)
                    : (1.0 + Math.max(0.01, deltaTimeSec));
        }

        String rodKey = rod != null && rod.name != null ? rod.name : "";
        if (lastControlObservationSec > 0.0 && nowSec > 0.0) {
            double elapsedObs = nowSec - lastControlObservationSec;
            if (elapsedObs > 0.085 || elapsedObs <= 0.0) {
                deltaTimeSec = elapsedObs;
                resetControlMotion();
                lastControlObservationSec = nowSec;
            } else if (elapsedObs < 0.024 && hasLastBoxCenterForVel && hasLastTargetXForVel
                    && frame.boxCenterX == lastBoxCenterForVel && frame.targetLineX == lastTargetXForVel) {
                outp.errorPx = frame.targetLineX - frame.boxCenterX;
                double dupSinceMs = Math.max(0.0, (nowSec - lastSwitchTimestampSec) * 1000.0);
                if (pendingDwellFlip && pendingDesiredHold != currentHolding && dupSinceMs >= pendingRequiredDwellMs) {
                    pendingDwellFlip = false;
                    lastSwitchTimestampSec = nowSec;
                    outp.shouldHold = pendingDesiredHold;
                    outp.modeLabel = pendingModeLabel != null ? pendingModeLabel : "CenterLock";
                    return outp;
                }
                outp.modeLabel = "Steady";
                return outp;
            } else {
                deltaTimeSec = elapsedObs;
                lastControlObservationSec = nowSec;
            }
        } else {
            lastControlObservationSec = nowSec;
        }
        pendingDwellFlip = false;

        if (!hasSwitchedOnce) {
            lastSwitchTimestampSec = nowSec - 1.0;
            hasSwitchedOnce = true;
        }
        double sinceSwitchMs = Math.max(0.0, (nowSec - lastSwitchTimestampSec) * 1000.0);

        // Resolution-normalized physics scale (720p ~0.58x, 1080p ~1.0x, 1440p ~1.6x)
        final double scale = Math.max(0.50, Math.min(2.20, frame.frameWidth / 776.0));
        final double accelFloor = 550.0 * scale;
        final double accelCap = 2200.0 * scale;
        final double rawAccMin = 420.0 * scale;
        final double rawAccMax = 2600.0 * scale;

        double kp = cfg.kp;
        double kd = cfg.kd;
        double deadzone = Math.max(0.4, cfg.deadzonePx);
        double clamp = Math.max(deadzone + 5.0, cfg.pdClamp * Math.max(1.0, scale));
        double alpha = Math.max(0.15, Math.min(1.0, cfg.derivativeSmoothing));
        double baseMinSwitchMs = Math.max(10.0, Math.min(140.0, cfg.minSwitchIntervalMs > 0 ? cfg.minSwitchIntervalMs : 45.0));

        double error = frame.targetLineX - frame.boxCenterX;
        outp.errorPx = error;

        double rawBoxVel = 0.0;
        double rawTgtVel = 0.0;
        double boxLen = frame.boxLengthPx > 10.0 ? frame.boxLengthPx : frame.frameWidth * 0.25;
        double halfBox = boxLen * 0.5;
        double boxLeftEdge = frame.boxCenterX - halfBox;
        double boxRightEdge = frame.boxCenterX + halfBox;

        if (estAccelRight <= 1.0 || estAccelLeft <= 1.0
                || learnedAccelWidth != frame.frameWidth
                || learnedAccelRodName == null || !learnedAccelRodName.equalsIgnoreCase(rodKey)) {
            estAccelRight = Math.max(accelFloor, frame.frameWidth * 1.22);
            estAccelLeft = Math.max(accelFloor, frame.frameWidth * 1.04);
            learnedAccelWidth = frame.frameWidth;
            learnedAccelRodName = rodKey;
        }

        // Track physical HOLD -> RELEASE slice decay so release-lag compensation is continuous (zero chatter!)
        if (prevHoldForReleaseDecay && !currentHolding) {
            lastReleaseStartSec = nowSec;
        }
        prevHoldForReleaseDecay = currentHolding;

        // Mobile chained-hold release lag (~half holdSliceMs + RELEASE_TAIL_MS)
        double releaseLagSec = cfg.holdSliceMs > 0
                ? ((cfg.holdSliceMs * 0.5 + TouchChainPlanner.RELEASE_TAIL_MS) / 1000.0)
                : 0.0;
        double accelSettleSec = currentHolding ? 0.042 : (0.042 + releaseLagSec);

        if (deltaTimeSec > 0.002 && deltaTimeSec < 0.35) {
            double dtNormSoft = Math.max(0.45, Math.min(1.0, deltaTimeSec * 90.0));
            if (hasLastBoxCenterForVel) {
                rawBoxVel = (frame.boxCenterX - lastBoxCenterForVel) / deltaTimeSec;
                double baseBoxAlpha = Math.max(0.68, alpha);
                double boxVelAlpha = baseBoxAlpha >= 0.999 ? 1.0 : (1.0 - Math.pow(1.0 - baseBoxAlpha, dtNormSoft));
                filteredBoxVel = boxVelAlpha * rawBoxVel + (1.0 - boxVelAlpha) * filteredBoxVel;

                double wallPad = 12.0 * scale;
                boolean awayFromWalls = boxLeftEdge > wallPad && boxRightEdge < frame.frameWidth - wallPad;
                if (!awayFromWalls || currentHolding != prevHoldForAccel || sameHoldStartSec <= 0.0) {
                    prevHoldForAccel = currentHolding;
                    sameHoldStartSec = nowSec;
                    accelVelCount = 0;
                } else if (nowSec - sameHoldStartSec >= accelSettleSec) {
                    if (accelVelCount >= 1) {
                        boolean useStep2 = accelVelCount >= 2 && (nowSec - accelTime2) <= 0.08;
                        double refVel = useStep2 ? accelVel2 : accelVel1;
                        double accDt = nowSec - (useStep2 ? accelTime2 : accelTime1);
                        if (accDt >= 0.014 && accDt <= 0.08) {
                            double rawAcc = (rawBoxVel - refVel) / accDt;
                            if (currentHolding && rawAcc >= rawAccMin && rawAcc <= rawAccMax) {
                                estAccelRight = Math.max(accelFloor, Math.min(accelCap, 0.90 * estAccelRight + 0.10 * rawAcc));
                            } else if (!currentHolding && rawAcc <= -rawAccMin && rawAcc >= -rawAccMax) {
                                estAccelLeft = Math.max(accelFloor, Math.min(accelCap, 0.90 * estAccelLeft + 0.10 * (-rawAcc)));
                            }
                        }
                    }
                    accelVel2 = accelVel1;
                    accelTime2 = accelTime1;
                    accelVel1 = rawBoxVel;
                    accelTime1 = nowSec;
                    if (accelVelCount < 2) accelVelCount++;
                }
            }
            if (hasLastTargetXForVel) {
                rawTgtVel = (frame.targetLineX - lastTargetXForVel) / deltaTimeSec;
                double baseTgtAlpha = Math.max(0.62, alpha);
                double tgtAlpha = baseTgtAlpha >= 0.999 ? 1.0 : (1.0 - Math.pow(1.0 - baseTgtAlpha, deltaTimeSec * 90.0));
                if (rawTgtVel * filteredTargetVel < 0.0 && Math.abs(rawTgtVel) > 110.0 * scale) {
                    tgtAlpha = Math.max(0.85, tgtAlpha);
                }
                filteredTargetVel = tgtAlpha * rawTgtVel + (1.0 - tgtAlpha) * filteredTargetVel;
            }
        } else {
            filteredBoxVel = 0.0;
            filteredTargetVel = 0.0;
            accelVelCount = 0;
            sameHoldStartSec = 0.0;
        }
        lastBoxCenterForVel = frame.boxCenterX;
        hasLastBoxCenterForVel = true;
        lastTargetXForVel = frame.targetLineX;
        hasLastTargetXForVel = true;

        double clampedBoxVel = Math.max(-1200.0 * scale, Math.min(1200.0 * scale, filteredBoxVel));
        double clampedTgtVel = Math.max(-900.0 * scale, Math.min(900.0 * scale, filteredTargetVel));

        double wallZone = Math.min(halfBox * Math.min(0.75, cfg.boundaryMarginFactor * 1.18), frame.frameWidth * 0.085);
        double wallSafeInset = Math.max(18.0 * scale, halfBox * 0.26);
        double edgeEps = 6.0 * scale;
        if (frame.targetLineX < wallZone && boxLeftEdge > edgeEps) {
            double leftStopDist = clampedBoxVel < 0.0 ? (clampedBoxVel * clampedBoxVel) / (2.0 * estAccelRight * 0.85) : 0.0;
            boolean cushionWall = clampedBoxVel < -260.0 * scale && clampedTgtVel >= -30.0 * scale
                    && leftStopDist > boxLeftEdge + 12.0 * scale && frame.targetLineX >= boxLeftEdge + wallSafeInset;
            outp.shouldHold = cushionWall;
            outp.modeLabel = cushionWall ? "WallBrake" : "BoundaryLeft";
            if (outp.shouldHold != currentHolding) lastSwitchTimestampSec = nowSec;
            filteredErrorRate *= 0.5;
            lastError = error;
            hasLastError = true;
            return outp;
        }
        if (frame.targetLineX > frame.frameWidth - wallZone && boxRightEdge < frame.frameWidth - edgeEps) {
            double rightStopDist = clampedBoxVel > 0.0
                    ? ((clampedBoxVel * clampedBoxVel) / (2.0 * estAccelLeft * 0.85) + clampedBoxVel * releaseLagSec * 0.5)
                    : 0.0;
            boolean cushionWall = clampedBoxVel > 260.0 * scale && clampedTgtVel <= 30.0 * scale
                    && rightStopDist > (frame.frameWidth - boxRightEdge) + 12.0 * scale && frame.targetLineX <= boxRightEdge - wallSafeInset;
            outp.shouldHold = !cushionWall;
            outp.modeLabel = cushionWall ? "WallBrake" : "BoundaryRight";
            if (outp.shouldHold != currentHolding) lastSwitchTimestampSec = nowSec;
            filteredErrorRate *= 0.5;
            lastError = error;
            hasLastError = true;
            return outp;
        }

        boolean fishFleeing = (error * clampedTgtVel) > 0.0;
        double brakeAccel = (clampedBoxVel >= 0.0 ? estAccelLeft : estAccelRight) * 0.85;
        double brakingDist = (clampedBoxVel * Math.abs(clampedBoxVel)) / (2.0 * brakeAccel);

        double leadSec = fishFleeing ? 0.066 : 0.044;
        double maxFishLead = Math.min(78.0 * scale, halfBox * 0.60);
        double fishLead = Math.max(-maxFishLead, Math.min(maxFishLead, clampedTgtVel * leadSec));

        // Continuous physical release-lag decay: stays active while slice finishes lifting so RELEASE->HOLD never chatters!
        double activeReleaseLag = 0.0;
        if (releaseLagSec > 0.0 && clampedBoxVel > 0.0) {
            if (currentHolding) {
                activeReleaseLag = releaseLagSec;
            } else {
                double sinceRel = nowSec - lastReleaseStartSec;
                if (sinceRel >= 0.0 && sinceRel < releaseLagSec) {
                    activeReleaseLag = releaseLagSec - sinceRel;
                }
            }
        }
        double extraReleaseDrift = clampedBoxVel * activeReleaseLag * 0.65;
        double predictedBoxStop = frame.boxCenterX + brakingDist + clampedBoxVel * 0.044 + extraReleaseDrift;
        double predictedTarget = frame.targetLineX + fishLead;
        double stoppingError = predictedTarget - predictedBoxStop;

        double pTerm = kp * stoppingError;
        double dTerm = 0.0;
        if (hasLastError && deltaTimeSec > 0.002 && deltaTimeSec < 0.35) {
            double dtNormErr = Math.max(0.45, Math.min(1.0, deltaTimeSec * 90.0));
            double errAlpha = alpha >= 0.999 ? 1.0 : (1.0 - Math.pow(1.0 - alpha, dtNormErr));
            double rawRate = (error - lastError) / deltaTimeSec;
            filteredErrorRate = errAlpha * rawRate + (1.0 - errAlpha) * filteredErrorRate;
            dTerm = kd * filteredErrorRate * 0.22;
        } else {
            filteredErrorRate = 0.0;
        }
        lastError = error;
        hasLastError = true;

        double signal = pTerm + dTerm;
        if (signal > clamp) signal = clamp;
        if (signal < -clamp) signal = -clamp;

        double hystPx = Math.max(deadzone * Math.max(1.0, scale), Math.min(7.5 * scale, boxLen * 0.016));
        boolean desiredHold;
        String modeLabel;
        if (signal > hystPx) {
            desiredHold = true;
            modeLabel = "CenterLock";
        } else if (signal < -hystPx) {
            desiredHold = false;
            modeLabel = "CenterLock";
        } else {
            if (Math.abs(clampedBoxVel) > 28.0 * scale) desiredHold = clampedBoxVel < 0.0;
            else desiredHold = !currentHolding;
            modeLabel = "CenterHover";
        }

        if (Math.abs(error) < halfBox * 0.62 && (error * clampedBoxVel) > 0.0) {
            double tgtComp = fishFleeing ? Math.abs(clampedTgtVel) * 0.95 : 0.0;
            double maxSafeVel = tgtComp + Math.max(95.0 * scale, Math.abs(error) * 1.9);
            if (Math.abs(clampedBoxVel) > maxSafeVel) {
                desiredHold = clampedBoxVel < 0.0;
                modeLabel = "SpeedBrake";
            }
        }

        double projErr75 = (frame.targetLineX + clampedTgtVel * 0.075) - (frame.boxCenterX + clampedBoxVel * 0.075);
        boolean edgeDanger = Math.abs(error) > halfBox * 0.48 || Math.abs(projErr75) > halfBox * 0.64;
        if (Math.abs(error) > halfBox * 0.72 && error * (clampedTgtVel - clampedBoxVel) > -60.0 * scale * scale) {
            desiredHold = error > 0.0;
            modeLabel = "EdgeSave";
        }

        double calmCenterBand = Math.max(9.0 * scale, boxLen * 0.10);
        boolean suddenDart = Math.abs(rawTgtVel) > 110.0 * scale || Math.abs(clampedTgtVel) > 95.0 * scale;
        boolean isBrakingReversal = (currentHolding && !desiredHold && clampedBoxVel > 35.0 * scale)
                || (!currentHolding && desiredHold && clampedBoxVel < -35.0 * scale);
        boolean urgentOrBraking = isBrakingReversal || suddenDart || Math.abs(clampedBoxVel) > 100.0 * scale;
        boolean outsideCalmCenter = Math.abs(error) > calmCenterBand;

        double requiredDwellMs;
        if (edgeDanger) {
            requiredDwellMs = 0.0;
        } else if (urgentOrBraking) {
            requiredDwellMs = Math.min(10.0, baseMinSwitchMs * 0.18);
        } else if (outsideCalmCenter) {
            requiredDwellMs = Math.min(20.0, baseMinSwitchMs * 0.32);
        } else {
            double bias = Math.max(-10.0, Math.min(10.0, (error / scale) * 0.35));
            requiredDwellMs = currentHolding
                    ? Math.max(42.0, baseMinSwitchMs + bias)
                    : Math.max(42.0, baseMinSwitchMs - bias);
        }

        if (desiredHold != currentHolding && sinceSwitchMs < requiredDwellMs) {
            if (!"CenterHover".equals(modeLabel)) {
                pendingDwellFlip = true;
                pendingDesiredHold = desiredHold;
                pendingRequiredDwellMs = requiredDwellMs;
                pendingModeLabel = modeLabel;
            }
            outp.shouldHold = currentHolding;
            outp.modeLabel = modeLabel + "(Hold)";
        } else {
            outp.shouldHold = desiredHold;
            outp.modeLabel = modeLabel;
            if (desiredHold != currentHolding) {
                lastSwitchTimestampSec = nowSec;
            }
        }

        return outp;
    }

    // ==================== HELPER METHODS ====================

    private static boolean matchColorAdaptive(int r, int g, int b, int tr, int tg, int tb, int tol, boolean allowDimming,
            boolean isBoxColor, boolean isSolidBrightBox, int trackSum) {
        if (Math.abs(r - tr) <= tol && Math.abs(g - tg) <= tol && Math.abs(b - tb) <= tol) return true;
        if (!allowDimming) return false;

        int tSum = tr + tg + tb;
        if (tSum < 50) return false;
        int pSum = r + g + b;

        double minScale, maxScale;
        if (isSolidBrightBox) {
            if (trackSum > 0 && trackSum < 210 && pSum < trackSum + 52) return false;
            minScale = 0.64;
            maxScale = 1.24;
        } else {
            int tMax = Math.max(tr, Math.max(tg, tb));
            int tMin = Math.min(tr, Math.min(tg, tb));
            int sat = tMax - tMin;
            minScale = sat >= 36 ? 0.46 : 0.65;
            maxScale = isBoxColor ? (sat >= 36 ? 1.26 : 1.20) : 1.08;
        }

        double scale = (double) pSum / tSum;
        if (scale < minScale || scale > maxScale) return false;

        double dimTol = Math.max(9.0, tol * 0.92);
        return Math.abs(r - tr * scale) <= dimTol && Math.abs(g - tg * scale) <= dimTol && Math.abs(b - tb * scale) <= dimTol;
    }

    private static double chromaticityDistance(int r, int g, int b, int tr, int tg, int tb) {
        int pSum = r + g + b;
        int tSum = tr + tg + tb;
        if (pSum < 30 || tSum < 30) {
            double dr0 = r - tr, dg0 = g - tg, db0 = b - tb;
            return Math.sqrt(dr0 * dr0 + dg0 * dg0 + db0 * db0);
        }
        double scale = (double) pSum / tSum;
        double dr = r - tr * scale, dg = g - tg * scale, db = b - tb * scale;
        double chromaDist = Math.sqrt(dr * dr + dg * dg + db * db);
        double directDr = r - tr, directDg = g - tg, directDb = b - tb;
        double directDist = Math.sqrt(directDr * directDr + directDg * directDg + directDb * directDb);
        return chromaDist + directDist * 0.15;
    }

    private static boolean matchColorGradientSegment(int r, int g, int b,
            int aR, int aG, int aB, int dx, int dy, int dz, int lenSq,
            int tol, boolean allowDimming, int trackSum) {
        if (lenSq <= 0) return false;
        double t = ((r - aR) * dx + (g - aG) * dy + (b - aB) * dz) / (double) lenSq;
        if (t < 0.0) t = 0.0;
        else if (t > 1.0) t = 1.0;

        double mr = aR + t * dx, mg = aG + t * dy, mb = aB + t * dz;
        if (Math.abs(r - mr) <= tol && Math.abs(g - mg) <= tol && Math.abs(b - mb) <= tol) return true;
        if (!allowDimming) return false;
        double mSum = mr + mg + mb;
        if (mSum < 120.0) return false;
        int pSum = r + g + b;
        if (trackSum > 0 && trackSum < 210 && pSum < trackSum + 52) return false;
        double scale = pSum / mSum;
        if (scale < 0.64 || scale > 1.24) return false;
        double dimTol = Math.max(9.0, tol * 0.90);
        return Math.abs(r - mr * scale) <= dimTol && Math.abs(g - mg * scale) <= dimTol && Math.abs(b - mb * scale) <= dimTol;
    }

    private static boolean findBestColumnCluster(int[] colHits, int minColHits, int maxClusterWidth,
            double[] centerOut, int[] massOut, int rejectRunWiderThan, double preferX) {
        centerOut[0] = 0.0;
        massOut[0] = 0;
        int w = colHits.length;
        int bestMass = 0;
        double bestScore = 0.0;
        double bestCenter = 0.0;

        int x = 0;
        while (x < w) {
            if (colHits[x] < minColHits) { x++; continue; }

            if (rejectRunWiderThan > 0) {
                int runStart = x, runLast = x, runGap = 0, scan = x;
                while (scan < w) {
                    if (colHits[scan] >= minColHits) { runLast = scan; runGap = 0; }
                    else { runGap++; if (runGap > 2) break; }
                    scan++;
                }
                if (runLast - runStart + 1 > rejectRunWiderThan) {
                    x = runLast + 1;
                    continue;
                }
            }

            int start = x, gap = 0, mass = 0;
            double weighted = 0.0;
            while (x < w) {
                if (colHits[x] >= minColHits) {
                    mass += colHits[x];
                    weighted += x * colHits[x];
                    gap = 0;
                } else {
                    gap++;
                    if (gap > 2) break;
                }
                if (x - start > maxClusterWidth) break;
                x++;
            }

            if (mass > 0) {
                double candCenter = weighted / mass;
                double score = mass;
                if (preferX >= 0.0) {
                    double dist = Math.abs(candCenter - preferX);
                    score *= (1.0 + 0.28 * Math.exp(-dist / 50.0));
                }
                if (score > bestScore) {
                    bestScore = score;
                    bestMass = mass;
                    bestCenter = candCenter;
                }
            }
        }

        if (bestMass > 0) {
            centerOut[0] = bestCenter;
            massOut[0] = bestMass;
            return true;
        }
        return false;
    }

    private static int computeRodHueEnvelopeMask(RodProfile rod) {
        int mask = 0;
        int[] swatches = { rod.trackColor, rod.targetLineColor, rod.boxColor1, rod.boxColor2, rod.boxColor3 };
        for (int c : swatches) {
            if (c <= 0) continue;
            int r = RodProfile.r(c), g = RodProfile.g(c), b = RodProfile.b(c);
            if (r - Math.max(g, b) >= 42) mask |= 1;
            if (g - Math.max(r, b) >= 42) mask |= 2;
            if (b - Math.max(r, g) >= 42) mask |= 4;
        }
        return mask;
    }

    private static boolean isForeignSlashVfx(int r, int g, int b, boolean rodHasRed, boolean rodHasGreen, boolean rodHasBlue) {
        if (!rodHasRed && (r - Math.max(g, b)) >= 68) return true;
        if (!rodHasGreen && (g - Math.max(r, b)) >= 68) return true;
        return !rodHasBlue && (b - Math.max(r, g)) >= 68;
    }

    private static boolean findLargestHorizontalRun(int[] colHits, int minColHits, int maxGapPx,
            int[] vfxColHits, int vfxColThreshold, int maxVfxGapPx, int[] out) {
        out[0] = 0; out[1] = 0; out[2] = 0;
        int w = colHits.length;
        int bestSpan = 0, bestLeft = 0, bestRight = 0, bestPixels = 0;
        int normalGapLimit = Math.max(maxGapPx, 10);

        int x = 0;
        while (x < w) {
            if (colHits[x] < minColHits) { x++; continue; }
            int start = x, lastValid = x, pixels = 0, normalGap = 0, vfxGap = 0;
            while (x < w) {
                if (colHits[x] >= minColHits) {
                    pixels += colHits[x];
                    lastValid = x;
                    normalGap = 0;
                    vfxGap = 0;
                } else if (vfxColHits != null && vfxColHits[x] >= vfxColThreshold) {
                    vfxGap++;
                    if (vfxGap > maxVfxGapPx) break;
                } else {
                    normalGap++;
                    if (normalGap > normalGapLimit) break;
                }
                x++;
            }
            int span = lastValid - start + 1;
            if (span > bestSpan || (span == bestSpan && pixels > bestPixels)) {
                bestSpan = span;
                bestLeft = start;
                bestRight = lastValid;
                bestPixels = pixels;
            }
        }
        if (bestSpan > 0) {
            out[0] = bestLeft;
            out[1] = bestRight;
            out[2] = bestPixels;
            return true;
        }
        return false;
    }

    private static int snapToOuterVerticalBorder(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int startX, int dir, int maxDist) {
        int y0 = Math.max(1, h / 8);
        int y1 = Math.min(h - 1, Math.max(y0 + 2, (h * 7) / 8));
        int rows = Math.max(1, y1 - y0);
        int bestX = startX;
        double bestPeak = 0.0;
        for (int d = 4; d <= maxDist; d++) {
            int x = startX + dir * d;
            if (x < 1 || x >= w - 1) break;
            double sumL = 0.0, sumSq = 0.0;
            for (int y = y0; y < y1; y++) {
                int idx = y * stride + x * bpp;
                double l = 0.299 * (buf[idx + rOff] & 0xFF) + 0.587 * (buf[idx + 1] & 0xFF) + 0.114 * (buf[idx + bOff] & 0xFF);
                sumL += l;
                sumSq += l * l;
            }
            double meanL = sumL / rows;
            double stdL = Math.sqrt(Math.max(0.0, (sumSq / rows) - (meanL * meanL)));
            if (meanL >= 105.0 && stdL < 18.0 && meanL > bestPeak) {
                bestPeak = meanL;
                bestX = x;
            }
        }
        return bestX;
    }

    private boolean findContrastTargetLine(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            double minContrast, int skipEdgeLeft, int skipEdgeRight,
            boolean isDualEdgeBar, int[] box1ColHits, int[] box2ColHits,
            boolean rodHasRed, boolean rodHasGreen, boolean rodHasBlue, double preferTargetX,
            boolean ignoreForeignVfx, double[] bestXOut) {
        bestXOut[0] = 0.0;
        if (w < 30 || h < 6) return false;

        double[] colR = ctColR = rentZeroedDouble(ctColR, w);
        double[] colG = ctColG = rentZeroedDouble(ctColG, w);
        double[] colB = ctColB = rentZeroedDouble(ctColB, w);
        int[] colCnt = ctColCnt = rentZeroed(ctColCnt, w);
        int[] topCnt = ctTopCnt = rentZeroed(ctTopCnt, w);
        int[] botCnt = ctBotCnt = rentZeroed(ctBotCnt, w);
        double[] topR = ctTopR = rentZeroedDouble(ctTopR, w);
        double[] topG = ctTopG = rentZeroedDouble(ctTopG, w);
        double[] topB = ctTopB = rentZeroedDouble(ctTopB, w);
        double[] botR = ctBotR = rentZeroedDouble(ctBotR, w);
        double[] botG = ctBotG = rentZeroedDouble(ctBotG, w);
        double[] botB = ctBotB = rentZeroedDouble(ctBotB, w);
        double[] colLumaSum = ctLumaSum = rentZeroedDouble(ctLumaSum, w);
        double[] colLumaSq = ctLumaSq = rentZeroedDouble(ctLumaSq, w);

        int y0 = Math.max(1, h / 8);
        int y1 = Math.min(h - 1, Math.max(y0 + 2, (h * 7) / 8));
        int yMid = (y0 + y1) / 2;
        int rows = Math.max(1, y1 - y0);

        for (int y = y0; y < y1; y++) {
            int rowOff = y * stride;
            boolean isTop = y < yMid;
            for (int x = 0; x < w; x++) {
                int idx = rowOff + x * bpp;
                int pr = buf[idx + rOff] & 0xFF;
                int pg = buf[idx + 1] & 0xFF;
                int pb = buf[idx + bOff] & 0xFF;
                if (ignoreForeignVfx && isForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue)) continue;
                colB[x] += pb; colG[x] += pg; colR[x] += pr; colCnt[x]++;
                if (isTop) { topB[x] += pb; topG[x] += pg; topR[x] += pr; topCnt[x]++; }
                else { botB[x] += pb; botG[x] += pg; botR[x] += pr; botCnt[x]++; }
                double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                colLumaSum[x] += lum;
                colLumaSq[x] += lum * lum;
            }
        }
        for (int x = 0; x < w; x++) {
            if (colCnt[x] > 0) { colR[x] /= colCnt[x]; colG[x] /= colCnt[x]; colB[x] /= colCnt[x]; }
            if (topCnt[x] > 0) { topR[x] /= topCnt[x]; topG[x] /= topCnt[x]; topB[x] /= topCnt[x]; }
            if (botCnt[x] > 0) { botR[x] /= botCnt[x]; botG[x] /= botCnt[x]; botB[x] /= botCnt[x]; }
        }

        double maxScore = 0.0, bestRawContrast = 0.0;
        int bestCol = -1;
        // Scale contrast neighborhood delta with frame width so 10–12px wide target lines on 1440p phones lock cleanly!
        final int delta = Math.max(5, (int) Math.round(w * 5.0 / 776.0));
        final int chevSpan = Math.max(26, (int) Math.round(w * 44.0 / 776.0));
        int minValidRows = Math.max(2, rows / 2);
        int minHalfRows = Math.max(1, rows / 4);

        for (int x = delta + 2; x < w - delta - 2; x++) {
            if (colCnt[x] < minValidRows || colCnt[x - delta] < minValidRows || colCnt[x + delta] < minValidRows) continue;
            if ((skipEdgeLeft >= 0 && Math.abs(x - skipEdgeLeft) <= delta)
                    || (skipEdgeRight >= 0 && Math.abs(x - skipEdgeRight) <= delta)) continue;

            double meanL = colLumaSum[x] / colCnt[x];
            double stdL = Math.sqrt(Math.max(0.0, (colLumaSq[x] / colCnt[x]) - (meanL * meanL)));

            if (isDualEdgeBar) {
                if (skipEdgeLeft >= 0 && x > skipEdgeLeft && x < skipEdgeLeft + chevSpan && box1ColHits != null && box1ColHits[x] >= 2) continue;
                if (skipEdgeRight >= 0 && x < skipEdgeRight && x > skipEdgeRight - chevSpan && box2ColHits != null && box2ColHits[x] >= 2) continue;
                if (stdL > 30.0) continue;
                if (colB[x] > colR[x] + 18.0 && meanL > 110.0) continue;
            }

            double dL = dist3(colR[x] - colR[x - delta], colG[x] - colG[x - delta], colB[x] - colB[x - delta]);
            double dR = dist3(colR[x] - colR[x + delta], colG[x] - colG[x + delta], colB[x] - colB[x + delta]);
            double d = Math.min(dL, dR);

            if (!isDualEdgeBar && topCnt[x] >= minHalfRows && botCnt[x] >= minHalfRows
                    && topCnt[x - delta] >= minHalfRows && topCnt[x + delta] >= minHalfRows
                    && botCnt[x - delta] >= minHalfRows && botCnt[x + delta] >= minHalfRows) {
                double dtL = dist3(topR[x] - topR[x - delta], topG[x] - topG[x - delta], topB[x] - topB[x - delta]);
                double dtR = dist3(topR[x] - topR[x + delta], topG[x] - topG[x + delta], topB[x] - topB[x + delta]);
                double dbL = dist3(botR[x] - botR[x - delta], botG[x] - botG[x - delta], botB[x] - botB[x - delta]);
                double dbR = dist3(botR[x] - botR[x + delta], botG[x] - botG[x + delta], botB[x] - botB[x + delta]);
                double halfMin = Math.min(Math.min(dtL, dtR), Math.min(dbL, dbR));
                if (halfMin < minContrast * 0.45) d *= 0.35;
            }
            if (!isDualEdgeBar && stdL > 26.0) d *= 0.45;

            double score = d;
            if (preferTargetX >= 0.0) {
                score *= (1.0 + 0.18 * Math.exp(-Math.abs(x - preferTargetX) / 45.0));
            }
            if (score > maxScore) {
                maxScore = score;
                bestRawContrast = d;
                bestCol = x;
            }
        }

        if (bestCol >= 0 && bestRawContrast >= minContrast) {
            bestXOut[0] = bestCol;
            return true;
        }
        return false;
    }

    private static boolean findContrastHollowDualEdge(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int rodTrackRgb, int[] trackColHits, int minColHeight,
            boolean rodHasRed, boolean rodHasGreen, boolean rodHasBlue,
            boolean hasDistinctDualEdges, int boxColor1Rgb, int boxColor2Rgb, int[] outBounds) {
        outBounds[0] = 0; outBounds[1] = 0;
        if (w < 80 || h < 8) return false;

        int kr = RodProfile.r(rodTrackRgb), kg = RodProfile.g(rodTrackRgb), kb = RodProfile.b(rodTrackRgb);
        int b1r = RodProfile.r(boxColor1Rgb), b1g = RodProfile.g(boxColor1Rgb), b1b = RodProfile.b(boxColor1Rgb);
        int b2r = RodProfile.r(boxColor2Rgb), b2g = RodProfile.g(boxColor2Rgb), b2b = RodProfile.b(boxColor2Rgb);
        int y0 = Math.max(1, h / 8);
        int y1 = Math.min(h - 1, h - Math.max(1, h / 8));
        int bandH = Math.max(4, y1 - y0);
        int minHits = Math.max(4, (int) (bandH * 0.55));
        int minEdgeDistSq = hasDistinctDualEdges ? (26 * 26) : (36 * 36);

        boolean[] isEdgeCol = new boolean[w];
        double[] colR = new double[w], colG = new double[w], colB = new double[w];

        for (int x = 0; x < w; x++) {
            int hits = 0;
            double sr = 0, sg = 0, sb = 0, sl = 0, sl2 = 0;
            for (int y = y0; y < y1; y++) {
                int idx = y * stride + x * bpp;
                int pr = buf[idx + rOff] & 0xFF, pg = buf[idx + 1] & 0xFF, pb = buf[idx + bOff] & 0xFF;
                if (isForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue)) continue;
                int dr = pr - kr, dg = pg - kg, db = pb - kb;
                if (dr * dr + dg * dg + db * db >= minEdgeDistSq) {
                    hits++;
                    sr += pr; sg += pg; sb += pb;
                    double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                    sl += lum; sl2 += lum * lum;
                }
            }
            if (hits >= minHits) {
                double meanL = sl / hits;
                double stdL = Math.sqrt(Math.max(0.0, (sl2 / hits) - meanL * meanL));
                if (stdL <= 28.0) {
                    isEdgeCol[x] = true;
                    colR[x] = sr / hits; colG[x] = sg / hits; colB[x] = sb / hits;
                }
            }
        }

        List<int[]> runs = new ArrayList<>();
        int rs = -1;
        for (int x = 0; x < w; x++) {
            if (isEdgeCol[x] && rs < 0) rs = x;
            else if (!isEdgeCol[x] && rs >= 0) {
                int rw = x - rs;
                if (rw >= 2 && rw <= 26) runs.add(new int[]{rs, x - 1});
                rs = -1;
            }
        }
        if (rs >= 0) {
            int rw = w - rs;
            if (rw >= 2 && rw <= 26) runs.add(new int[]{rs, w - 1});
        }
        if (runs.size() < 2) return false;

        int bestSpan = -1, bestL = -1, bestR = -1;
        int minHollowSpan = Math.max(34, (int) Math.round(w * 60.0 / 776.0));
        for (int a = 0; a < runs.size(); a++) {
            int am = (runs.get(a)[0] + runs.get(a)[1]) / 2;
            int ar = clampByte(colR[am]), ag = clampByte(colG[am]), ab = clampByte(colB[am]);
            for (int b = a + 1; b < runs.size(); b++) {
                int span = runs.get(b)[1] - runs.get(a)[0] + 1;
                if (span < minHollowSpan || span > (int) (w * 0.92)) continue;
                int bm = (runs.get(b)[0] + runs.get(b)[1]) / 2;
                double cd = dist3(colR[am] - colR[bm], colG[am] - colG[bm], colB[am] - colB[bm]);
                boolean pairMatches = cd <= 55.0;
                if (!pairMatches && hasDistinctDualEdges) {
                    int br = clampByte(colR[bm]), bg = clampByte(colG[bm]), bb = clampByte(colB[bm]);
                    boolean m12 = chromaticityDistance(ar, ag, ab, b1r, b1g, b1b) <= 58.0
                            && chromaticityDistance(br, bg, bb, b2r, b2g, b2b) <= 58.0;
                    boolean m21 = chromaticityDistance(ar, ag, ab, b2r, b2g, b2b) <= 58.0
                            && chromaticityDistance(br, bg, bb, b1r, b1g, b1b) <= 58.0;
                    pairMatches = m12 || m21;
                }
                if (!pairMatches) continue;
                int inStart = runs.get(a)[1] + 10;
                int inEnd = runs.get(b)[0] - 10;
                if (inEnd <= inStart) continue;
                int trkCols = 0;
                int inTot = inEnd - inStart + 1;
                for (int x = inStart; x <= inEnd; x++) {
                    if (trackColHits[x] >= minColHeight) trkCols++;
                }
                if ((double) trkCols / inTot >= 0.45 && span > bestSpan) {
                    bestSpan = span;
                    bestL = runs.get(a)[0];
                    bestR = runs.get(b)[1];
                }
            }
        }
        if (bestL >= 0 && bestR > bestL) {
            outBounds[0] = bestL;
            outBounds[1] = bestR;
            return true;
        }
        return false;
    }

    private static int medianSmall(int[] vals, int count) {
        for (int i = 1; i < count; i++) {
            int key = vals[i];
            int j = i - 1;
            while (j >= 0 && vals[j] > key) {
                vals[j + 1] = vals[j];
                j--;
            }
            vals[j + 1] = key;
        }
        return vals[count / 2];
    }

    private static boolean hasAdjacentVfx(int[] vfxColHits, int edgeX, int dir, int vfxThreshold) {
        if (vfxColHits == null) return false;
        int w = vfxColHits.length;
        int hits = 0;
        for (int d = 1; d <= 10; d++) {
            int x = edgeX + dir * d;
            if (x < 0 || x >= w) break;
            if (vfxColHits[x] >= vfxThreshold) hits++;
        }
        return hits >= 3;
    }

    private boolean tryCompensateBoxEdges(int w, double nowSec, boolean enhancedTracking,
            int[] vfxColHits, int vfxThreshold, double[] edges) {
        if (!enhancedTracking || estimatedBoxLength < 36.0 || (nowSec - lastBoxTimestampSec) >= 0.35) return false;
        double boxLeft = edges[0], boxRight = edges[1];
        double len = boxRight - boxLeft + 1.0;
        if (len >= estimatedBoxLength * 0.96 || len < estimatedBoxLength * 0.42) return false;

        int edgeMargin = Math.max(3, w / 155);
        boolean leftViewport = boxLeft <= edgeMargin;
        boolean rightViewport = boxRight >= w - 1 - edgeMargin;
        boolean leftVfx = !leftViewport && hasAdjacentVfx(vfxColHits, (int) Math.round(boxLeft), -1, vfxThreshold);
        boolean rightVfx = !rightViewport && hasAdjacentVfx(vfxColHits, (int) Math.round(boxRight), +1, vfxThreshold);
        boolean leftLost = leftViewport || leftVfx;
        boolean rightLost = rightViewport || rightVfx;
        if (!(leftLost ^ rightLost)) return false;

        if (leftLost) {
            double newLeft = boxRight - estimatedBoxLength + 1.0;
            if (leftVfx && !leftViewport) newLeft = Math.max(0.0, newLeft);
            edges[0] = newLeft;
        } else {
            double newRight = boxLeft + estimatedBoxLength - 1.0;
            if (rightVfx && !rightViewport) newRight = Math.min(w - 1.0, newRight);
            edges[1] = newRight;
        }
        return true;
    }

    private static boolean evaluateOuterTrackSide(byte[] buf, int h, int stride, int bpp, int rOff, int bOff,
            int xStart, int xEnd, double[] statsOut) {
        statsOut[0] = 255.0; statsOut[1] = 255.0; statsOut[2] = 255.0; statsOut[3] = 255.0;
        int avail = xEnd - xStart + 1;
        if (avail < 20 || h < 8) return false;
        int y0 = Math.max(2, h / 4);
        int y1 = Math.min(h - 2, Math.max(y0 + 4, (h * 3) / 4));
        int rows = y1 - y0;
        if (rows < 4) return false;

        int step = Math.max(1, avail / 24);
        double[] stds = new double[28], lumas = new double[28], sats = new double[28];
        double[] rVals = new double[28], gVals = new double[28], bVals = new double[28];
        int count = 0;

        for (int x = xStart; x <= xEnd && count < 28; x += step) {
            double sumL = 0, sumSq = 0, sr = 0, sg = 0, sb = 0;
            for (int y = y0; y < y1; y++) {
                int idx = y * stride + x * bpp;
                int pr = buf[idx + rOff] & 0xFF, pg = buf[idx + 1] & 0xFF, pb = buf[idx + bOff] & 0xFF;
                double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                sumL += lum; sumSq += lum * lum;
                sr += pr; sg += pg; sb += pb;
            }
            double meanL = sumL / rows;
            double mr = sr / rows, mg = sg / rows, mb = sb / rows;
            lumas[count] = meanL;
            stds[count] = Math.sqrt(Math.max(0.0, (sumSq / rows) - meanL * meanL));
            sats[count] = Math.max(mr, Math.max(mg, mb)) - Math.min(mr, Math.min(mg, mb));
            rVals[count] = mr; gVals[count] = mg; bVals[count] = mb;
            count++;
        }
        if (count < 6) return false;

        Arrays.sort(stds, 0, count);
        Arrays.sort(lumas, 0, count);
        Arrays.sort(sats, 0, count);
        Arrays.sort(rVals, 0, count);
        Arrays.sort(gVals, 0, count);
        Arrays.sort(bVals, 0, count);

        statsOut[0] = lumas[count / 2]; // medLuma
        statsOut[1] = sats[count / 2];  // medSat
        statsOut[2] = stds[count / 2];  // medVStd
        double medR = rVals[count / 2], medG = gVals[count / 2], medB = bVals[count / 2];
        double spread = 0.0;
        for (int i = 0; i < count; i++) {
            spread += Math.abs(rVals[i] - medR) + Math.abs(gVals[i] - medG) + Math.abs(bVals[i] - medB);
        }
        statsOut[3] = spread / (count * 3.0); // hSpread
        return true;
    }

    private static boolean hasUniformOuterTrack(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int boxLeft, int boxRight, boolean allowColoredTrack, boolean requireBothSides) {
        if (w < 60 || h < 8) return false;
        int leftEnd = Math.max(-1, boxLeft - 8);
        int rightStart = Math.min(w, boxRight + 8);
        double[] lStats = new double[4], rStats = new double[4];
        boolean hasLeft = evaluateOuterTrackSide(buf, h, stride, bpp, rOff, bOff, 0, leftEnd, lStats);
        boolean hasRight = evaluateOuterTrackSide(buf, h, stride, bpp, rOff, bOff, rightStart, w - 1, rStats);
        if (!hasLeft && !hasRight) return false;

        double maxLuma = allowColoredTrack ? 125.0 : 108.0;
        double maxSat = allowColoredTrack ? 90.0 : 28.0;
        boolean leftClean = hasLeft && lStats[0] <= maxLuma && lStats[1] <= maxSat && lStats[2] <= 16.0 && lStats[3] <= 24.0;
        boolean rightClean = hasRight && rStats[0] <= maxLuma && rStats[1] <= maxSat && rStats[2] <= 16.0 && rStats[3] <= 24.0;
        if (requireBothSides) return leftClean && rightClean;
        if (!leftClean && !rightClean) return false;

        boolean bigLeft = (leftEnd + 1) >= 36;
        boolean bigRight = (w - rightStart) >= 36;
        if (bigLeft && bigRight) {
            boolean leftDark = hasLeft && lStats[0] <= maxLuma && lStats[2] <= 18.0;
            boolean rightDark = hasRight && rStats[0] <= maxLuma && rStats[2] <= 18.0;
            return leftDark && rightDark;
        }
        return true;
    }

    private static boolean hasSmoothUiBoxInterior(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int left, int right, double maxMedianVStd) {
        if (h < 10 || right - left < 16) return true;
        int y0 = Math.max(2, h / 4);
        int y1 = Math.min(h - 2, Math.max(y0 + 4, (h * 3) / 4));
        int rows = y1 - y0;
        if (rows < 4) return true;
        int x0 = Math.max(0, left + 4);
        int x1 = Math.min(w - 1, right - 4);
        if (x1 <= x0) return true;
        int step = Math.max(1, (x1 - x0) / 36);
        int cap = ((x1 - x0) / step) + 2;
        double[] stds = new double[cap];
        int count = 0;
        for (int x = x0; x <= x1; x += step) {
            double sum = 0.0, sumSq = 0.0;
            for (int y = y0; y < y1; y++) {
                int idx = y * stride + x * bpp;
                double lum = 0.299 * (buf[idx + rOff] & 0xFF) + 0.587 * (buf[idx + 1] & 0xFF) + 0.114 * (buf[idx + bOff] & 0xFF);
                sum += lum; sumSq += lum * lum;
            }
            double mean = sum / rows;
            stds[count++] = Math.sqrt(Math.max(0.0, (sumSq / rows) - mean * mean));
        }
        if (count == 0) return true;
        Arrays.sort(stds, 0, count);
        return stds[count / 2] <= maxMedianVStd;
    }

    private static int computeMaxBoxSaturation(RodProfile rod) {
        int maxSat = 0;
        int[] boxes = { rod.boxColor1, rod.boxColor2, rod.boxColor3 };
        for (int c : boxes) {
            if (c <= 0) continue;
            int r = RodProfile.r(c), g = RodProfile.g(c), b = RodProfile.b(c);
            int sat = Math.max(r, Math.max(g, b)) - Math.min(r, Math.min(g, b));
            if (sat > maxSat) maxSat = sat;
        }
        return maxSat;
    }

    private boolean hasFullVerticalUiBarHeight(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int left, int right, int bgR, int bgG, int bgB, double minDist, boolean darkerThanBg, double bgLuma, double minHeightRatio) {
        if (h < 10 || right - left < 12) return true;
        int effectiveBandH = h;
        int[] trackHeights = fvTrackHeights;
        int tCnt = 0;
        int outerLeftEnd = left - 6;
        int outerRightStart = right + 6;
        for (int side = 0; side < 2; side++) {
            int sx0 = side == 0 ? 2 : outerRightStart;
            int sx1 = side == 0 ? outerLeftEnd : (w - 3);
            if (sx1 - sx0 < 6) continue;
            int sStep = Math.max(1, (sx1 - sx0) / 8);
            for (int x = sx0; x <= sx1 && tCnt < 16; x += sStep) {
                int bgRows = 0;
                for (int y = 0; y < h; y++) {
                    int idx = y * stride + x * bpp;
                    int pr = buf[idx + rOff] & 0xFF, pg = buf[idx + 1] & 0xFF, pb = buf[idx + bOff] & 0xFF;
                    int dr = pr - bgR, dg = pg - bgG, db = pb - bgB;
                    if (dr * dr + dg * dg + db * db <= 28 * 28) bgRows++;
                }
                if (bgRows >= h / 3) trackHeights[tCnt++] = bgRows;
            }
        }
        if (tCnt >= 3) {
            Arrays.sort(trackHeights, 0, tCnt);
            effectiveBandH = Math.max(Math.max(10, h / 2), Math.min(h, trackHeights[tCnt / 2]));
        }

        int x0 = Math.max(0, left + 4);
        int x1 = Math.min(w - 1, right - 4);
        if (x1 <= x0) return true;
        int step = Math.max(1, (x1 - x0) / 24);
        int[] fills = fvFills;
        int count = 0;
        double minDistSq = minDist * minDist;
        for (int x = x0; x <= x1 && count < 28; x += step) {
            int hitRows = 0;
            for (int y = 0; y < h; y++) {
                int idx = y * stride + x * bpp;
                int pr = buf[idx + rOff] & 0xFF, pg = buf[idx + 1] & 0xFF, pb = buf[idx + bOff] & 0xFF;
                double dr = pr - bgR, dg = pg - bgG, db = pb - bgB;
                if (dr * dr + dg * dg + db * db >= minDistSq) {
                    if (!darkerThanBg || (0.299 * pr + 0.587 * pg + 0.114 * pb) < bgLuma - 10.0) {
                        hitRows++;
                    }
                }
            }
            fills[count++] = hitRows;
        }
        if (count == 0) return true;
        Arrays.sort(fills, 0, count);
        return fills[count / 2] >= (int) Math.ceil(effectiveBandH * minHeightRatio);
    }

    private boolean tryComputeEdgeMedian(int[] colR, int[] colG, int[] colB, boolean[] vfxCol,
            int startX, int endX, int[] rgbOut) {
        rgbOut[0] = 0; rgbOut[1] = 0; rgbOut[2] = 0;
        int span = endX - startX + 1;
        if (span < 4) return false;
        int[] rs = acEdgeR = rentInt(acEdgeR, span);
        int[] gs = acEdgeG = rentInt(acEdgeG, span);
        int[] bs = acEdgeB = rentInt(acEdgeB, span);
        int n = 0;
        for (int x = startX; x <= endX; x++) {
            if (vfxCol[x]) continue;
            rs[n] = colR[x]; gs[n] = colG[x]; bs[n] = colB[x];
            n++;
        }
        if (n < 4) return false;
        Arrays.sort(rs, 0, n);
        Arrays.sort(gs, 0, n);
        Arrays.sort(bs, 0, n);
        rgbOut[0] = rs[n / 2]; rgbOut[1] = gs[n / 2]; rgbOut[2] = bs[n / 2];
        return true;
    }

    private boolean findAdaptiveContrastSliderBox(byte[] buf, int w, int h, int stride, int bpp, int rOff, int bOff,
            int rodTrackRgb, boolean rodHasRed, boolean rodHasGreen, boolean rodHasBlue,
            int rodMaxBoxSat, boolean requireTrackLikeBg, boolean strictColdStart,
            boolean allowBossHue, boolean allowDeepDim, boolean requireFullHeight, int minBossSpan,
            boolean allowWideBarBg, boolean strictNeutralBg, int[] outBounds) {
        outBounds[0] = 0; outBounds[1] = 0; outBounds[2] = 0;
        if (w < 40 || h < 6) return false;

        int y0 = h / 4;
        int y1 = Math.max(y0 + 2, (h * 3) / 4);
        int bandH = y1 - y0;
        int minValidPerCol = Math.max(2, (bandH * 2) / 5);

        int[] colR = acColR = rentInt(acColR, w);
        int[] colG = acColG = rentInt(acColG, w);
        int[] colB = acColB = rentInt(acColB, w);
        boolean[] vfxCol = acVfxCol = rentZeroedBool(acVfxCol, w);
        long[] packedLumaIdx = acPackedLuma = rentLong(acPackedLuma, w);
        int validCount = 0;

        int[] tmpR = acTmpR = rentInt(acTmpR, bandH);
        int[] tmpG = acTmpG = rentInt(acTmpG, bandH);
        int[] tmpB = acTmpB = rentInt(acTmpB, bandH);

        for (int x = 0; x < w; x++) {
            int n = 0;
            for (int y = y0; y < y1; y++) {
                int idx = y * stride + x * bpp;
                int pr = buf[idx + rOff] & 0xFF;
                int pg = buf[idx + 1] & 0xFF;
                int pb = buf[idx + bOff] & 0xFF;
                if (!allowBossHue && isForeignSlashVfx(pr, pg, pb, rodHasRed, rodHasGreen, rodHasBlue)) continue;
                tmpR[n] = pr; tmpG[n] = pg; tmpB[n] = pb;
                n++;
            }
            if (n < minValidPerCol) {
                vfxCol[x] = true;
            } else {
                int mr = medianSmall(tmpR, n);
                int mg = medianSmall(tmpG, n);
                int mb = medianSmall(tmpB, n);
                colR[x] = mr; colG[x] = mg; colB[x] = mb;
                long lumaKey = Math.round((0.299 * mr + 0.587 * mg + 0.114 * mb) * 100.0);
                packedLumaIdx[validCount++] = (lumaKey << 20) | (x & 0xFFFFFL);
            }
        }
        if (validCount < (w * 35) / 100) return false;

        Arrays.sort(packedLumaIdx, 0, validCount);
        int bgPct = allowWideBarBg ? 15 : 35;
        int bgCount = Math.max(10, (validCount * bgPct) / 100);
        if (bgCount > validCount) bgCount = validCount;

        int[] bgRs = acBgR = rentInt(acBgR, bgCount);
        int[] bgGs = acBgG = rentInt(acBgG, bgCount);
        int[] bgBs = acBgB = rentInt(acBgB, bgCount);
        for (int i = 0; i < bgCount; i++) {
            int cx = (int) (packedLumaIdx[i] & 0xFFFFFL);
            bgRs[i] = colR[cx]; bgGs[i] = colG[cx]; bgBs[i] = colB[cx];
        }
        Arrays.sort(bgRs, 0, bgCount); Arrays.sort(bgGs, 0, bgCount); Arrays.sort(bgBs, 0, bgCount);
        int bgR = bgRs[bgCount / 2], bgG = bgGs[bgCount / 2], bgB = bgBs[bgCount / 2];
        double bgLuma = 0.299 * bgR + 0.587 * bgG + 0.114 * bgB;

        // Darker-than-track boss control bar check (e.g. Dreadfin BLACK bar) with strict outer-track safety
        boolean useDarkBarOnTrack = false;
        if (bgLuma <= 22.0 && validCount >= (w * 60) / 100) {
            int hiStart = (validCount * 85) / 100;
            int hiEnd = Math.min(validCount, (validCount * 97) / 100);
            int hiCount = hiEnd - hiStart;
            if (hiCount >= 10) {
                int[] hiRs = acHiR = rentInt(acHiR, hiCount);
                int[] hiGs = acHiG = rentInt(acHiG, hiCount);
                int[] hiBs = acHiB = rentInt(acHiB, hiCount);
                for (int i = 0; i < hiCount; i++) {
                    int cx = (int) (packedLumaIdx[hiStart + i] & 0xFFFFFL);
                    hiRs[i] = colR[cx]; hiGs[i] = colG[cx]; hiBs[i] = colB[cx];
                }
                Arrays.sort(hiRs, 0, hiCount); Arrays.sort(hiGs, 0, hiCount); Arrays.sort(hiBs, 0, hiCount);
                int hiR = hiRs[hiCount / 2], hiG = hiGs[hiCount / 2], hiB = hiBs[hiCount / 2];
                double hiLuma = 0.299 * hiR + 0.587 * hiG + 0.114 * hiB;
                int hiSat = Math.max(hiR, Math.max(hiG, hiB)) - Math.min(hiR, Math.min(hiG, hiB));
                double darkToHiDist = dist3(hiR - bgR, hiG - bgG, hiB - bgB);
                double hiMaxLuma = strictNeutralBg ? 62.0 : 88.0;
                int hiMaxSat = strictNeutralBg ? 22 : 38;
                if (hiLuma >= 32.0 && hiLuma <= hiMaxLuma && hiSat <= hiMaxSat && darkToHiDist >= 18.0) {
                    double hiSpreadSum = 0.0;
                    for (int i = 0; i < hiCount; i++) {
                        int cx = (int) (packedLumaIdx[hiStart + i] & 0xFFFFFL);
                        hiSpreadSum += Math.abs(colR[cx] - hiR) + Math.abs(colG[cx] - hiG) + Math.abs(colB[cx] - hiB);
                    }
                    if ((hiSpreadSum / (hiCount * 3.0)) <= 12.0) {
                        int edgeW = Math.max(8, w / 16);
                        boolean hasL = tryComputeEdgeMedian(colR, colG, colB, vfxCol, 0, Math.min(w - 1, edgeW - 1), edgeMedOut);
                        int lR = edgeMedOut[0], lG = edgeMedOut[1], lB = edgeMedOut[2];
                        boolean hasR = tryComputeEdgeMedian(colR, colG, colB, vfxCol, Math.max(0, w - edgeW), w - 1, edgeMedOut);
                        int rR = edgeMedOut[0], rG = edgeMedOut[1], rB = edgeMedOut[2];
                        double dL = hasL ? dist3(lR - hiR, lG - hiG, lB - hiB) : 999.0;
                        double dR = hasR ? dist3(rR - hiR, rG - hiG, rB - hiB) : 999.0;
                        boolean bothEdgesMatchTrack = hasL && hasR && dL <= 16.0 && dR <= 16.0;
                        boolean oneEdgeMatchesExactRodTrack = (dL <= 16.0 || dR <= 16.0) && rodTrackRgb > 0
                                && RodProfile.colorDistance((hiR << 16) | (hiG << 8) | hiB, rodTrackRgb) <= 18.0
                                && RodProfile.colorDistance((bgR << 16) | (bgG << 8) | bgB, rodTrackRgb) >= 30.0;
                        if (bothEdgesMatchTrack || oneEdgeMatchesExactRodTrack) {
                            bgR = hiR; bgG = hiG; bgB = hiB;
                            bgLuma = hiLuma;
                            useDarkBarOnTrack = true;
                        }
                    }
                }
            }
        }

        if (requireTrackLikeBg) {
            int bgSat = Math.max(bgR, Math.max(bgG, bgB)) - Math.min(bgR, Math.min(bgG, bgB));
            double distToRodTrack = rodTrackRgb > 0
                    ? RodProfile.colorDistance((bgR << 16) | (bgG << 8) | bgB, rodTrackRgb) : 999.0;
            int maxBgSat = strictNeutralBg ? 26 : ((allowBossHue && !strictColdStart) ? 58 : 52);
            if (bgLuma > 115.0 && distToRodTrack > 75.0) return false;
            if (bgSat > maxBgSat && distToRodTrack > 65.0) return false;

            if (!useDarkBarOnTrack) {
                double spreadSum = 0.0;
                for (int i = 0; i < bgCount; i++) {
                    int cx = (int) (packedLumaIdx[i] & 0xFFFFFL);
                    spreadSum += Math.abs(colR[cx] - bgR) + Math.abs(colG[cx] - bgG) + Math.abs(colB[cx] - bgB);
                }
                if ((spreadSum / (bgCount * 3.0)) > 24.0) return false;
            }
        }

        double[] distBg = acDistBg = rentZeroedDouble(acDistBg, w);
        double[] validDists = acValidDists = rentDouble(acValidDists, validCount);
        for (int i = 0; i < validCount; i++) {
            int cx = (int) (packedLumaIdx[i] & 0xFFFFFL);
            double colLuma = 0.299 * colR[cx] + 0.587 * colG[cx] + 0.114 * colB[cx];
            double d = 0.0;
            if (!useDarkBarOnTrack || colLuma < bgLuma - 10.0) {
                d = dist3(colR[cx] - bgR, colG[cx] - bgG, colB[cx] - bgB);
            }
            distBg[cx] = d;
            validDists[i] = d;
        }
        Arrays.sort(validDists, 0, validCount);
        int peakIdx = allowDeepDim
                ? Math.min(validCount - 1, (validCount * 97) / 100)
                : ((validCount * 92) / 100);
        double peakDist = validDists[peakIdx];
        double minPeakDist = allowDeepDim ? 16.5 : 26.0;
        if (peakDist < minPeakDist) return false;

        double threshFloor = allowDeepDim ? 15.5 : 25.0;
        double thresh = Math.max(threshFloor, Math.min(72.0, peakDist * 0.42));
        int bestSpan = 0, bestL = 0, bestR = 0;
        int vfxBridge = Math.max(42, w / 16);

        int pos = 0;
        while (pos < w) {
            if (vfxCol[pos] || distBg[pos] <= thresh) { pos++; continue; }
            int start = pos, lastValid = pos, normalGap = 0, vfxGap = 0;
            while (pos < w) {
                if (!vfxCol[pos] && distBg[pos] > thresh) {
                    lastValid = pos; normalGap = 0; vfxGap = 0;
                } else if (vfxCol[pos]) {
                    vfxGap++;
                    if (vfxGap > vfxBridge) break;
                } else {
                    normalGap++;
                    if (normalGap > 14) break;
                }
                pos++;
            }
            int span = lastValid - start + 1;
            if (span > bestSpan) { bestSpan = span; bestL = start; bestR = lastValid; }
        }

        double wScale = Math.max(0.55, Math.min(2.2, w / 776.0));
        int minBossFloor = Math.max(26, (int) Math.round(42.0 * wScale));
        int minSpan = allowBossHue
                ? Math.max(minBossFloor, minBossSpan)
                : (allowDeepDim ? Math.max(12, (int) Math.round(16.0 * wScale)) : Math.max(16, (int) Math.round(24.0 * wScale)));
        int maxSpan = useDarkBarOnTrack ? (int) (w * 0.86) : (int) (w * 0.90);
        if (bestSpan >= minSpan && bestSpan <= maxSpan) {
            if (bestSpan >= Math.max(24, (int) Math.round(40.0 * wScale))) {
                int nonVfxSpanCols = 0, gapRuns = 0, solidHits = 0;
                boolean inGap = false;
                for (int x = bestL; x <= bestR; x++) {
                    if (vfxCol[x]) { inGap = false; continue; }
                    nonVfxSpanCols++;
                    if (distBg[x] > thresh) {
                        solidHits++;
                        inGap = false;
                    } else if (!inGap) {
                        gapRuns++;
                        inGap = true;
                    }
                }
                if (gapRuns > 3 || (nonVfxSpanCols > 0 && (double) solidHits / nonVfxSpanCols < 0.72)) {
                    return false;
                }
            }

            int boxValid = 0;
            int[] bRs = acBoxR = rentInt(acBoxR, bestSpan);
            int[] bGs = acBoxG = rentInt(acBoxG, bestSpan);
            int[] bBs = acBoxB = rentInt(acBoxB, bestSpan);
            for (int x = bestL; x <= bestR; x++) {
                if (vfxCol[x] || distBg[x] <= thresh) continue;
                bRs[boxValid] = colR[x]; bGs[boxValid] = colG[x]; bBs[boxValid] = colB[x];
                boxValid++;
            }
            int minBoxValid = allowDeepDim ? 10 : 12;
            if (boxValid < minBoxValid) return false;
            Arrays.sort(bRs, 0, boxValid);
            Arrays.sort(bGs, 0, boxValid);
            Arrays.sort(bBs, 0, boxValid);
            int boxR = bRs[boxValid / 2], boxG = bGs[boxValid / 2], boxB = bBs[boxValid / 2];
            int boxSat = Math.max(boxR, Math.max(boxG, boxB)) - Math.min(boxR, Math.min(boxG, boxB));

            if (!allowBossHue) {
                if (!rodHasBlue && !rodHasGreen && (boxB - boxR) >= 48 && (boxG - boxR) >= 36) return false;
                if (rodMaxBoxSat < 45 && boxSat > 60) return false;
            }

            if (requireFullHeight || useDarkBarOnTrack) {
                double minRatio = (strictColdStart || !allowDeepDim) ? 0.64 : 0.58;
                if (!hasFullVerticalUiBarHeight(buf, w, h, stride, bpp, rOff, bOff, bestL, bestR,
                        bgR, bgG, bgB, Math.max(14.0, thresh * 0.65), useDarkBarOnTrack, bgLuma, minRatio)) {
                    return false;
                }
            }

            if (strictColdStart || requireTrackLikeBg || allowBossHue) {
                if (allowBossHue) {
                    double[] colDevs = acColDevs = rentDouble(acColDevs, boxValid);
                    int farChannelCols = 0;
                    int ci = 0;
                    for (int x = bestL; x <= bestR; x++) {
                        if (vfxCol[x] || distBg[x] <= thresh) continue;
                        int dr = Math.abs(colR[x] - boxR);
                        int dg = Math.abs(colG[x] - boxG);
                        int db = Math.abs(colB[x] - boxB);
                        colDevs[ci++] = (dr + dg + db) / 3.0;
                        if (Math.max(dr, Math.max(dg, db)) > 48) farChannelCols++;
                    }
                    if (farChannelCols > (boxValid * 34) / 100) return false;
                    Arrays.sort(colDevs, 0, ci);
                    int trimCount = Math.max(1, (ci * 72) / 100);
                    double trimSum = 0.0;
                    for (int i = 0; i < trimCount; i++) trimSum += colDevs[i];
                    if ((trimSum / trimCount) > (strictColdStart ? 18.0 : 20.0)) return false;
                } else {
                    double maxSpread = strictColdStart ? 22.0 : 28.0;
                    double boxSpread = 0.0;
                    for (int i = 0; i < boxValid; i++) {
                        boxSpread += Math.abs(bRs[i] - boxR) + Math.abs(bGs[i] - boxG) + Math.abs(bBs[i] - boxB);
                    }
                    if ((boxSpread / (boxValid * 3.0)) > maxSpread) return false;
                }
            }
            outBounds[0] = bestL;
            outBounds[1] = bestR;
            outBounds[2] = useDarkBarOnTrack ? 1 : 0;
            return true;
        }
        return false;
    }

    private static double dist3(double dr, double dg, double db) {
        return Math.sqrt(dr * dr + dg * dg + db * db);
    }

    private static int clampByte(double v) {
        int iv = (int) Math.round(v);
        return Math.max(0, Math.min(255, iv));
    }
}
