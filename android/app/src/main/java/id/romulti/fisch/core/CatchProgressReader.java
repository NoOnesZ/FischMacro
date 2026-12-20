package id.romulti.fisch.core;

/**
 * Color-agnostic catch progress strip reader & watchdog mean-luma sampler
 * (1-to-1 with Desktop MacroEngine.ReadCatchProgressFromBuffer & ComputeMeanLuma).
 */
public final class CatchProgressReader {
    private CatchProgressReader() {}

    public static double readProgress(byte[] buffer, int width, int height, int stride, int bpp, boolean isRgba) {
        if (buffer == null || width < 100 || height < 10 || bpp < 3 || stride < width * bpp) return -1.0;
        if (buffer.length < (height - 1) * stride + width * bpp) return -1.0;

        int left = width * 23 / 100;
        int right = width * 77 / 100;
        int points = (right - left + 2) / 3;
        if (points <= 0) return -1.0;

        for (int row = 2; row < height - 4; row++) {
            int border = 0;
            int filled = 0;
            for (int x = left; x < right; x += 3) {
                int center = row * stride + x * bpp;
                int above = center - 2 * stride;
                int below = center + 3 * stride;

                int a0 = buffer[above] & 0xFF, a1 = buffer[above + 1] & 0xFF, a2 = buffer[above + 2] & 0xFF;
                int c0 = buffer[center] & 0xFF, c1 = buffer[center + 1] & 0xFF, c2 = buffer[center + 2] & 0xFF;
                int upperLight = Math.min(a0, Math.min(a1, a2));
                int edgeLight = Math.min(c0, Math.min(c1, c2));
                if (edgeLight > 145 && edgeLight - upperLight > 24) border++;

                int red = (isRgba ? buffer[below] : buffer[below + 2]) & 0xFF;
                int green = buffer[below + 1] & 0xFF;
                int blue = (isRgba ? buffer[below + 2] : buffer[below]) & 0xFF;
                int maxCh = Math.max(red, Math.max(green, blue));
                boolean isCyanFill = green >= 150 && blue >= 155 && green - red >= 9 && green >= blue - 36;
                boolean isBrightFill = maxCh >= 145 && (red + green + blue) >= 270;
                if (isCyanFill || isBrightFill) filled++;
            }
            if (border >= points * 0.73) return (double) filled / points;
        }
        return -1.0;
    }

    public static double sampleMeanLuma(byte[] buffer, int width, int height, int stride, int bpp, boolean isRgba) {
        if (buffer == null || width < 4 || height < 4 || bpp < 3 || stride < width * bpp) return -1.0;
        if (buffer.length < (height - 1) * stride + width * bpp) return -1.0;

        int stepX = Math.max(1, width / 40);
        int stepY = Math.max(1, height / 20);
        double sum = 0.0;
        int count = 0;
        for (int y = 0; y < height; y += stepY) {
            int rowOff = y * stride;
            for (int x = 0; x < width; x += stepX) {
                int idx = rowOff + x * bpp;
                int r = (isRgba ? buffer[idx] : buffer[idx + 2]) & 0xFF;
                int g = buffer[idx + 1] & 0xFF;
                int b = (isRgba ? buffer[idx + 2] : buffer[idx]) & 0xFF;
                sum += 0.299 * r + 0.587 * g + 0.114 * b;
                count++;
            }
        }
        return count > 0 ? (sum / count) : -1.0;
    }
}
