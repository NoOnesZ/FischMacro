package id.romulti.fisch.core;

/**
 * Physics-based causal liveness watchdog (1-to-1 with Desktop v1.0.13):
 * - Exits unproven static scenery (snow/water/bait text) after stallSeconds (2.8s)
 * - Grants 5.5s grace once live fight motion (>=24px*scale displacement or >=4% progress) is observed
 *   so boss staggers/freezes (Elder Mossjaw, Frostwyrm, Kraken) never abort a real boss fight
 * - Spares wall-pinned bars and tight centered hover flips (|target - box| <= 8px*scale)
 */
public final class FishingLivenessGuard {
    private boolean anchored;
    private double anchorSec;
    private double anchorBoxX;
    private double anchorTargetX;
    private boolean anchorHold;
    private int staticFrames;
    private double lastProgress = -1.0;
    private boolean hasInitialPose;
    private double initialBoxX;
    private double initialTargetX;
    private boolean sawLiveMotion;

    public void reset() {
        anchored = false;
        anchorSec = 0.0;
        anchorBoxX = 0.0;
        anchorTargetX = 0.0;
        anchorHold = false;
        staticFrames = 0;
        lastProgress = -1.0;
        hasInitialPose = false;
        initialBoxX = 0.0;
        initialTargetX = 0.0;
        sawLiveMotion = false;
    }

    public void notifyProgress(double progress) {
        if (progress < 0.0) return;
        if (lastProgress < 0.0) {
            lastProgress = progress;
            return;
        }
        if (Math.abs(progress - lastProgress) >= 0.04) {
            anchored = false;
            staticFrames = 0;
            lastProgress = progress;
            sawLiveMotion = true;
        }
    }

    public boolean update(TrackingModels.TrackingFrameResult frame, boolean commandingHold, double nowSec, double stallSeconds) {
        if (frame == null || !frame.boxFound || !frame.targetFound || frame.frameWidth < 40) {
            anchored = false;
            staticFrames = 0;
            return false;
        }

        double motionScale = Math.max(0.58, frame.frameWidth / 776.0);
        double liveMotionMinPx = 24.0 * motionScale;
        if (!hasInitialPose) {
            hasInitialPose = true;
            initialBoxX = frame.boxCenterX;
            initialTargetX = frame.targetLineX;
        } else if (!sawLiveMotion
                && (Math.abs(frame.boxCenterX - initialBoxX) >= liveMotionMinPx
                || Math.abs(frame.targetLineX - initialTargetX) >= liveMotionMinPx)) {
            sawLiveMotion = true;
        }

        double boxLeft = frame.boxRightX > frame.boxLeftX
                ? frame.boxLeftX
                : (frame.boxCenterX - frame.boxLengthPx * 0.5);
        double boxRight = frame.boxRightX > frame.boxLeftX
                ? frame.boxRightX
                : (frame.boxCenterX + frame.boxLengthPx * 0.5);

        double wallMargin = Math.max(18.0, frame.frameWidth * 0.035);
        boolean hasOpenRunway = commandingHold
                ? (boxRight < frame.frameWidth - wallMargin)
                : (boxLeft > wallMargin);

        if (!hasOpenRunway) {
            anchored = false;
            staticFrames = 0;
            return false;
        }

        double scale = Math.max(1.0, frame.frameWidth / 776.0);
        double hoverTol = 8.0 * scale;
        double moveTol = 4.0 * scale;

        boolean centeredHoverFlip = anchored && commandingHold != anchorHold
                && Math.abs(frame.targetLineX - frame.boxCenterX) <= hoverTol;

        if (!anchored || centeredHoverFlip
                || Math.abs(frame.boxCenterX - anchorBoxX) > moveTol
                || Math.abs(frame.targetLineX - anchorTargetX) > moveTol) {
            anchored = true;
            anchorSec = nowSec;
            anchorBoxX = frame.boxCenterX;
            anchorTargetX = frame.targetLineX;
            anchorHold = commandingHold;
            staticFrames = 1;
            return false;
        }

        staticFrames++;
        double effectiveStallSec = sawLiveMotion ? Math.max(stallSeconds, 5.5) : stallSeconds;
        return staticFrames >= 15 && (nowSec - anchorSec) >= effectiveStallSec;
    }
}
