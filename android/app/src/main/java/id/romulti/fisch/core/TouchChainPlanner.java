package id.romulti.fisch.core;

/**
 * Pure-Java state machine governing Android AccessibilityService chained continuous holds
 * (StrokeDescription with willContinue = true) and mutually-exclusive one-shot taps.
 *
 * Key Android API 26+ invariants enforced:
 *  1. Immutable (activeHoldX, activeHoldY) snapped at START_HOLD so continueStroke start == previous end.
 *  2. Short hold slices (default 30ms) keep average release latency ~15-20ms with unbroken ACTION_DOWN.
 *  3. Splits any hold approaching 50,000ms safely under Android's 60,000ms max gesture duration cap,
 *     and dispatches any pending TAP cleanly if requested during a split END_HOLD.
 *  4. On OS/user gesture cancellation, immediately drops active chain + desiredHold and yields 450ms.
 *  5. Watchdog resets stuck inFlight (>1500ms) and reports reset via consumeHungReset() so callers
 *     always bump callback generation IDs even when immediately restarting a hold.
 */
public final class TouchChainPlanner {
    public static final long MAX_CONTINUOUS_CHAIN_MS = 50_000L;
    public static final long RELEASE_TAIL_MS = 5L;
    public static final long USER_CANCEL_COOLDOWN_MS = 450L;
    public static final long IN_FLIGHT_WATCHDOG_MS = 1500L;

    public enum ActionType {
        NONE,
        START_HOLD,
        CONTINUE_HOLD,
        END_HOLD,
        TAP
    }

    public static final class DispatchCommand {
        public final ActionType type;
        public final float x;
        public final float y;
        public final long durationMs;
        public final boolean willContinue;

        public DispatchCommand(ActionType type, float x, float y, long durationMs, boolean willContinue) {
            this.type = type;
            this.x = x;
            this.y = y;
            this.durationMs = durationMs;
            this.willContinue = willContinue;
        }

        public static final DispatchCommand NOOP = new DispatchCommand(ActionType.NONE, 0f, 0f, 0L, false);
    }

    private boolean desiredHold;
    private boolean chainOpen;
    private boolean inFlight;
    private boolean restartAfterSplit;
    private boolean lastWatchdogResetHung;
    private float activeX;
    private float activeY;
    private long chainStartMs;
    private long lastDispatchMs;
    private volatile long cooldownUntilMs;

    private boolean hasPendingTap;
    private float pendingTapX;
    private float pendingTapY;
    private long pendingTapDurationMs;

    public boolean isChainOpen() {
        return chainOpen;
    }

    public boolean isInFlight() {
        return inFlight;
    }

    public boolean isInCancelCooldown(long nowMs) {
        return nowMs < cooldownUntilMs;
    }

    /** Returns true once if the most recent onWatchdogTick() broke a hung >=1500ms gesture. */
    public boolean consumeHungReset() {
        boolean v = lastWatchdogResetHung;
        lastWatchdogResetHung = false;
        return v;
    }

    public void resetAll() {
        desiredHold = false;
        chainOpen = false;
        inFlight = false;
        restartAfterSplit = false;
        lastWatchdogResetHung = false;
        hasPendingTap = false;
        chainStartMs = 0L;
        lastDispatchMs = 0L;
        cooldownUntilMs = 0L;
    }

    public DispatchCommand setDesiredHold(boolean hold, float holdX, float holdY, long sliceMs, long nowMs) {
        this.desiredHold = hold;
        if (hold) {
            hasPendingTap = false;
        }
        return pollNextCommand(holdX, holdY, sliceMs, nowMs);
    }

    public DispatchCommand requestTap(float tapX, float tapY, long durationMs, long nowMs) {
        if (nowMs < cooldownUntilMs) return DispatchCommand.NOOP;
        desiredHold = false;
        hasPendingTap = true;
        pendingTapX = tapX;
        pendingTapY = tapY;
        pendingTapDurationMs = Math.max(20L, Math.min(200L, durationMs));
        return pollNextCommand(activeX, activeY, 30L, nowMs);
    }

    public DispatchCommand onGestureCompleted(float latestHoldX, float latestHoldY, long sliceMs, long nowMs) {
        inFlight = false;
        if (restartAfterSplit) {
            restartAfterSplit = false;
            chainOpen = false;
            return pollNextCommand(latestHoldX, latestHoldY, sliceMs, nowMs);
        }
        if (chainOpen) {
            return advanceOpenChain(sliceMs, nowMs);
        }
        return pollNextCommand(latestHoldX, latestHoldY, sliceMs, nowMs);
    }

    public void onGestureCancelled(long nowMs) {
        desiredHold = false;
        inFlight = false;
        chainOpen = false;
        restartAfterSplit = false;
        hasPendingTap = false;
        cooldownUntilMs = nowMs + USER_CANCEL_COOLDOWN_MS;
    }

    public DispatchCommand onWatchdogTick(float latestHoldX, float latestHoldY, long sliceMs, long nowMs) {
        lastWatchdogResetHung = false;
        if (inFlight && (nowMs - lastDispatchMs) >= IN_FLIGHT_WATCHDOG_MS) {
            inFlight = false;
            chainOpen = false;
            restartAfterSplit = false;
            lastWatchdogResetHung = true;
        }
        return pollNextCommand(latestHoldX, latestHoldY, sliceMs, nowMs);
    }

    private DispatchCommand pollNextCommand(float holdX, float holdY, long sliceMs, long nowMs) {
        if (inFlight) return DispatchCommand.NOOP;
        if (chainOpen) {
            return advanceOpenChain(sliceMs, nowMs);
        }
        if (nowMs < cooldownUntilMs) return DispatchCommand.NOOP;
        if (desiredHold) {
            return beginNewHold(holdX, holdY, sliceMs, nowMs);
        }
        if (hasPendingTap) {
            hasPendingTap = false;
            inFlight = true;
            lastDispatchMs = nowMs;
            return new DispatchCommand(ActionType.TAP, pendingTapX, pendingTapY, pendingTapDurationMs, false);
        }
        return DispatchCommand.NOOP;
    }

    private DispatchCommand beginNewHold(float holdX, float holdY, long sliceMs, long nowMs) {
        long clampedSlice = Math.max(25L, Math.min(80L, sliceMs));
        activeX = holdX;
        activeY = holdY;
        chainOpen = true;
        inFlight = true;
        restartAfterSplit = false;
        chainStartMs = nowMs;
        lastDispatchMs = nowMs;
        return new DispatchCommand(ActionType.START_HOLD, activeX, activeY, clampedSlice, true);
    }

    private DispatchCommand advanceOpenChain(long sliceMs, long nowMs) {
        long clampedSlice = Math.max(25L, Math.min(80L, sliceMs));
        if (!desiredHold || nowMs < cooldownUntilMs) {
            chainOpen = false;
            inFlight = true;
            restartAfterSplit = false;
            lastDispatchMs = nowMs;
            return new DispatchCommand(ActionType.END_HOLD, activeX, activeY, RELEASE_TAIL_MS, false);
        }
        if ((nowMs - chainStartMs) >= MAX_CONTINUOUS_CHAIN_MS) {
            inFlight = true;
            restartAfterSplit = true;
            lastDispatchMs = nowMs;
            return new DispatchCommand(ActionType.END_HOLD, activeX, activeY, RELEASE_TAIL_MS, false);
        }
        inFlight = true;
        lastDispatchMs = nowMs;
        return new DispatchCommand(ActionType.CONTINUE_HOLD, activeX, activeY, clampedSlice, true);
    }
}
