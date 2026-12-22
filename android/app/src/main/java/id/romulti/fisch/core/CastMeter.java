package id.romulti.fisch.core;

/**
 * Live cast charge meter detector (1-to-1 with Desktop v1.0.11 M10 fix + unsigned Java byte masking).
 * Supports both RGBA (Android ImageReader) and BGR (Desktop/test) pixel buffers.
 */
public final class CastMeter {
    private int previousX;
    private int previousTop;
    private int previousHeight;
    private double firstFill;

    public void reset() {
        previousHeight = 0;
        firstFill = 0.0;
    }

    public boolean isReady(byte[] buffer, int stride, int bpp, boolean isRgba, int width, int height, int viewportHeight) {
        if (buffer == null || width < 16 || height < 24 || bpp < 3 || stride < width * bpp || viewportHeight < 100) {
            return false;
        }
        int requiredBytes = (height - 1) * stride + width * bpp;
        if (buffer.length < requiredBytes) return false;

        int railMin = Math.max(24, viewportHeight * 8 / 100);
        int railMax = Math.max(railMin + 4, viewportHeight * 14 / 100);
        int gapMin = Math.max(3, Math.round(viewportHeight * 4.0f / 1080.0f));
        int gapMax = Math.max(gapMin, Math.round(viewportHeight * 7.0f / 1080.0f));
        if (width <= gapMax + 1) return false;

        int[] colRailHits = new int[width];
        int minRailSamples = Math.max(6, railMin / 2);
        for (int y = 0; y < height; y += 2) {
            int row = y * stride;
            for (int x = 0; x < width; x++) {
                if (isRail(buffer, row + x * bpp)) colRailHits[x]++;
            }
        }

        int bestX = 0, bestTop = 0, bestHeight = 0;
        double bestFill = 0.0, bestScore = 0.0;
        for (int x = 0; x < width - gapMax; x++) {
            if (colRailHits[x] < minRailSamples) continue;
            for (int gap = gapMin; gap <= gapMax; gap++) {
                if (colRailHits[x + gap] < minRailSamples) continue;
                int top = -1, filled = 0, fillStart = -1, minSampleY = 0;
                int center = x + gap / 2;
                for (int y = 0; y < height + 2; y += 2) {
                    boolean inBounds = y < height;
                    int row = inBounds ? y * stride : 0;
                    if (inBounds && isRail(buffer, row + x * bpp) && isRail(buffer, row + (x + gap) * bpp)) {
                        if (top < 0) top = y;
                        if (isFill(buffer, row + center * bpp, isRgba)) {
                            if (fillStart < 0) fillStart = y;
                            filled += 2;
                        }
                        minSampleY = y;
                        continue;
                    }
                    int endY = inBounds ? y : height;
                    int length = endY - top;
                    if (top >= 0 && length >= railMin && length <= railMax && filled >= length * 0.10
                            && fillStart >= 0 && filled >= (minSampleY - fillStart + 2) * 0.88
                            && isFill(buffer, minSampleY * stride + center * bpp, isRgba)) {
                        double fill = (double) filled / length;
                        boolean follows = previousHeight > 0 && Math.abs(x - previousX) <= gapMax * 2
                                && Math.abs(top - previousTop) <= previousHeight * 0.25
                                && Math.abs(length - previousHeight) <= previousHeight * 0.25;
                        double score = length * (follows ? 2 : 1) + filled * 0.1;
                        if (score > bestScore) {
                            bestX = x;
                            bestTop = top;
                            bestHeight = length;
                            bestFill = fill;
                            bestScore = score;
                        }
                    }
                    top = -1;
                    fillStart = -1;
                    filled = 0;
                }
            }
        }
        if (bestHeight == 0) return false;
        boolean sameMeter = previousHeight > 0 && Math.abs(bestX - previousX) <= gapMax * 2
                && Math.abs(bestTop - previousTop) <= previousHeight * 0.25
                && Math.abs(bestHeight - previousHeight) <= previousHeight * 0.25;
        if (!sameMeter) firstFill = bestFill;
        previousX = bestX;
        previousTop = bestTop;
        previousHeight = bestHeight;
        return sameMeter && bestFill >= 0.93 && bestFill - firstFill >= 0.15;
    }

    private static boolean isRail(byte[] buffer, int offset) {
        int c0 = buffer[offset] & 0xFF;
        int c1 = buffer[offset + 1] & 0xFF;
        int c2 = buffer[offset + 2] & 0xFF;
        return c0 < 85 && c1 < 85 && c2 < 85;
    }

    private static boolean isFill(byte[] buffer, int offset, boolean isRgba) {
        int r = (isRgba ? buffer[offset] : buffer[offset + 2]) & 0xFF;
        int g = buffer[offset + 1] & 0xFF;
        int b = (isRgba ? buffer[offset + 2] : buffer[offset]) & 0xFF;
        int minC = Math.min(b, Math.min(g, r));
        int maxC = Math.max(b, Math.max(g, r));
        return minC > 185 && (maxC - minC) < 58;
    }
}
