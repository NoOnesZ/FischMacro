package id.romulti.fisch.core;

/**
 * Pure-Java data models shared between Android capture/touch services and standalone JVM checks.
 */
public final class TrackingModels {
    private TrackingModels() {}

    public static final class NormRect {
        public float left;
        public float top;
        public float width;
        public float height;

        public NormRect(float left, float top, float width, float height) {
            this.left = left;
            this.top = top;
            this.width = width;
            this.height = height;
        }

        public NormRect copy() {
            return new NormRect(left, top, width, height);
        }

        public void clamp(float minW, float minH) {
            width = clampF(width, minW, 1.0f);
            height = clampF(height, minH, 1.0f);
            left = clampF(left, 0.0f, 1.0f - width);
            top = clampF(top, 0.0f, 1.0f - height);
        }
    }

    public static final class NormPoint {
        public float x;
        public float y;

        public NormPoint(float x, float y) {
            this.x = x;
            this.y = y;
        }

        public NormPoint copy() {
            return new NormPoint(x, y);
        }

        public void clamp() {
            x = clampF(x, 0.01f, 0.99f);
            y = clampF(y, 0.01f, 0.99f);
        }
    }

    public static final class TrackingFrameResult {
        public int frameWidth;
        public int frameHeight;

        public boolean targetFound;
        public double targetLineX;
        public int targetPixelCount;

        public boolean boxFound;
        public double boxLeftX;
        public double boxRightX;
        public double boxCenterX;
        public double boxLengthPx;
        public int boxPixelCount;
        public double trackCoverage;
        public String trackingMode = "None";
    }

    public static final class PdControlOutput {
        public boolean shouldHold;
        public double errorPx;
        public String modeLabel = "Idle";
    }

    public static final class ModalResult {
        public boolean found;
        public boolean twoButtonDisconnect;
        public float tapNormX;
        public float tapNormY;
        public double cooldownSeconds;
    }

    public static float clampF(float v, float min, float max) {
        if (Float.isNaN(v) || Float.isInfinite(v)) return min;
        return Math.max(min, Math.min(max, v));
    }

    public static double clampD(double v, double min, double max) {
        if (Double.isNaN(v) || Double.isInfinite(v)) return min;
        return Math.max(min, Math.min(max, v));
    }

    public static int clampI(int v, int min, int max) {
        return Math.max(min, Math.min(max, v));
    }
}
