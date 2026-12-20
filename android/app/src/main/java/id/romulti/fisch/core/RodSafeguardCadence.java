package id.romulti.fisch.core;

/**
 * Anti-flip-flop cadence guard for OnStuckOrNuke rod recovery (1-to-1 with Desktop v1.0.11).
 * Fires once per threshold failed casts since the previous recovery so a newly re-equipped rod
 * gets a full retry window instead of toggling unequip on the next failed cast.
 */
public final class RodSafeguardCadence {
    private RodSafeguardCadence() {}

    public static boolean shouldTrigger(int consecutiveFailedCasts, int threshold, int lastRecoveredAtCount) {
        int req = TrackingModels.clampI(threshold, 1, 6);
        if (consecutiveFailedCasts < req) return false;
        if (consecutiveFailedCasts <= lastRecoveredAtCount) return false;
        return (consecutiveFailedCasts - lastRecoveredAtCount) >= req;
    }
}
