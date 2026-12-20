package id.romulti.fisch.core;

/**
 * Zero-OCR visual verifier for Roblox Mobile center modal popups:
 *  - 2-Button Disconnect Modal ("Leave" left dark/outlined | dark gap at x~0.50 | bright white "Reconnect" right)
 *    -> targets ONLY the right bright button ("Reconnect"), NEVER "Leave", with 25s rejoin cooldown!
 *  - 1-Button Error Modal (dark modal card + single wide centered bright white "OK" button spanning x~0.50)
 *    -> targets centered "OK" with 10s cooldown.
 *
 * Strictly rejects bright ocean water, snow, and non-uniform gameplay scenery.
 */
public final class ModalDismissDetector {
    public static final double DISCONNECT_REJOIN_COOLDOWN_SEC = 25.0;
    public static final double ERROR_OK_COOLDOWN_SEC = 10.0;

    private ModalDismissDetector() {}

    /**
     * Scans a full-frame (or center-cropped with known frame size) buffer for Roblox's center modal.
     * Coordinates in {@link TrackingModels.ModalResult} are normalized [0..1] full-display coordinates.
     */
    public static TrackingModels.ModalResult detectInFullFrame(byte[] buf, int frameW, int frameH,
            int stride, int bpp, boolean isRgba) {
        TrackingModels.ModalResult res = new TrackingModels.ModalResult();
        if (buf == null || frameW < 240 || frameH < 160 || bpp < 3 || stride < frameW * bpp) return res;
        if (buf.length < (frameH - 1) * stride + frameW * bpp) return res;

        // 1. Verify Roblox dark-gray matte modal interior in upper-middle box (x: 0.30..0.70, y: 0.30..0.52)
        int mx0 = Math.round(frameW * 0.30f);
        int mx1 = Math.round(frameW * 0.70f);
        int my0 = Math.round(frameH * 0.30f);
        int my1 = Math.round(frameH * 0.52f);
        int stepX = Math.max(2, (mx1 - mx0) / 36);
        int stepY = Math.max(2, (my1 - my0) / 20);

        int modalDarkSamples = 0;
        int totalSamples = 0;
        for (int y = my0; y < my1; y += stepY) {
            int row = y * stride;
            for (int x = mx0; x < mx1; x += stepX) {
                int idx = row + x * bpp;
                int r = (isRgba ? buf[idx] : buf[idx + 2]) & 0xFF;
                int g = buf[idx + 1] & 0xFF;
                int b = (isRgba ? buf[idx + 2] : buf[idx]) & 0xFF;
                totalSamples++;
                int maxC = Math.max(r, Math.max(g, b));
                int minC = Math.min(r, Math.min(g, b));
                // Roblox modal card is matte dark neutral gray (#232527 .. #46494E)
                if (minC >= 24 && maxC <= 82 && (maxC - minC) <= 16) {
                    modalDarkSamples++;
                }
            }
        }
        if (totalSamples < 40 || (double) modalDarkSamples / totalSamples < 0.62) {
            return res;
        }

        // 2. Scan lower modal button strip (y: 0.52..0.72, x: 0.28..0.72) for bright white button row(s)
        int bx0 = Math.round(frameW * 0.28f);
        int bx1 = Math.round(frameW * 0.72f);
        int by0 = Math.round(frameH * 0.52f);
        int by1 = Math.round(frameH * 0.72f);
        int bw = bx1 - bx0;
        int bh = by1 - by0;
        if (bw < 60 || bh < 16) return res;

        int bestRow = -1;
        int bestWhiteCount = 0;
        int[] rowWhiteCounts = new int[bh];
        for (int dy = 0; dy < bh; dy++) {
            int row = (by0 + dy) * stride;
            int wc = 0;
            for (int dx = 0; dx < bw; dx += 2) {
                int idx = row + (bx0 + dx) * bpp;
                if (isBrightWhiteButton(buf, idx, isRgba)) wc++;
            }
            rowWhiteCounts[dy] = wc;
            if (wc > bestWhiteCount) {
                bestWhiteCount = wc;
                bestRow = dy;
            }
        }
        int halfSamples = Math.max(1, bw / 2);
        if (bestRow < 0 || bestWhiteCount < halfSamples * 0.22) {
            return res;
        }

        // Find contiguous vertical span of the white button band around bestRow
        int minBtnRowCount = Math.max(8, (int) (bestWhiteCount * 0.72));
        int btnTop = bestRow;
        while (btnTop > 0 && rowWhiteCounts[btnTop - 1] >= minBtnRowCount) btnTop--;
        int btnBot = bestRow;
        while (btnBot + 1 < bh && rowWhiteCounts[btnBot + 1] >= minBtnRowCount) btnBot++;
        int btnHeight = btnBot - btnTop + 1;
        if (btnHeight < Math.max(6, Math.round(frameH * 0.025f)) || btnHeight > Math.round(frameH * 0.14f)) {
            return res;
        }

        // Project white columns inside [btnTop..btnBot] (45% threshold tolerates bold centered "Reconnect"/"OK" text)
        int midY = by0 + (btnTop + btnBot) / 2;
        boolean[] whiteCol = new boolean[bw];
        int minColHits = Math.max(2, btnHeight * 45 / 100);
        for (int dx = 0; dx < bw; dx++) {
            int hits = 0;
            for (int dy = btnTop; dy <= btnBot; dy++) {
                int idx = (by0 + dy) * stride + (bx0 + dx) * bpp;
                if (isBrightWhiteButton(buf, idx, isRgba)) hits++;
            }
            whiteCol[dx] = hits >= minColHits;
        }

        // Find widest contiguous white button run (bridge dark letter strokes inside "Reconnect"/"OK")
        int runStart = -1, runEnd = -1, bestSpan = 0;
        int maxTextGap = Math.max(4, frameW / 120);
        int cur = 0;
        while (cur < bw) {
            if (!whiteCol[cur]) { cur++; continue; }
            int s = cur;
            int gap = 0;
            int last = cur;
            while (cur < bw) {
                if (whiteCol[cur]) { last = cur; gap = 0; }
                else {
                    gap++;
                    if (gap > maxTextGap) break;
                }
                cur++;
            }
            int span = last - s + 1;
            if (span > bestSpan) {
                bestSpan = span;
                runStart = s;
                runEnd = last;
            }
        }
        if (bestSpan < Math.round(frameW * 0.10f) || runStart < 0) return res;

        float leftNorm = (bx0 + runStart) / (float) frameW;
        float rightNorm = (bx0 + runEnd) / (float) frameW;
        float centerNormX = (leftNorm + rightNorm) * 0.5f;
        float centerNormY = midY / (float) frameH;
        float spanNorm = rightNorm - leftNorm;

        // Case A: 2-Button Disconnect Modal ("Leave" dark left + gap at 0.50 + bright white "Reconnect" right)
        if (leftNorm >= 0.495f && centerNormX >= 0.54f && centerNormX <= 0.69f && spanNorm >= 0.10f && spanNorm <= 0.24f) {
            // Sample top/bottom button padding strips (avoids centered white "Leave" text along midY!)
            int topStripY = Math.min(by0 + btnBot, by0 + btnTop + Math.max(1, btnHeight / 6));
            int botStripY = Math.max(by0 + btnTop, by0 + btnBot - Math.max(1, btnHeight / 6));
            int gapX = Math.round(frameW * 0.50f);
            int leftBtnX = Math.round(frameW * 0.40f);
            boolean darkGap = isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba, gapX, midY, 2, Math.max(1, btnHeight / 4));
            boolean darkLeftButton = isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba, leftBtnX, topStripY, 6, 1)
                    && isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba, leftBtnX, botStripY, 6, 1);
            if (darkGap && darkLeftButton) {
                res.found = true;
                res.twoButtonDisconnect = true;
                res.tapNormX = centerNormX;
                res.tapNormY = centerNormY;
                res.cooldownSeconds = DISCONNECT_REJOIN_COOLDOWN_SEC;
                res.label = "Disconnect (Reconnect)";
                return res;
            }
        }

        // Case B: 1-Button Centered Error Modal ("OK" spanning across x = 0.50)
        if (leftNorm <= 0.44f && rightNorm >= 0.56f && Math.abs(centerNormX - 0.50f) <= 0.04f && spanNorm >= 0.18f && spanNorm <= 0.44f) {
            res.found = true;
            res.twoButtonDisconnect = false;
            res.tapNormX = centerNormX;
            res.tapNormY = centerNormY;
            res.cooldownSeconds = ERROR_OK_COOLDOWN_SEC;
            res.label = "Error Modal (OK)";
            return res;
        }

        return res;
    }

    private static boolean isBrightWhiteButton(byte[] buf, int idx, boolean isRgba) {
        int r = (isRgba ? buf[idx] : buf[idx + 2]) & 0xFF;
        int g = buf[idx + 1] & 0xFF;
        int b = (isRgba ? buf[idx + 2] : buf[idx]) & 0xFF;
        int minC = Math.min(r, Math.min(g, b));
        int maxC = Math.max(r, Math.max(g, b));
        return minC >= 210 && (maxC - minC) <= 24;
    }

    private static boolean isRegionMostlyDarkModal(byte[] buf, int frameW, int frameH,
            int stride, int bpp, boolean isRgba, int cx, int cy, int halfW, int halfH) {
        int x0 = Math.max(0, cx - halfW);
        int x1 = Math.min(frameW - 1, cx + halfW);
        int y0 = Math.max(0, cy - halfH);
        int y1 = Math.min(frameH - 1, cy + halfH);
        int dark = 0;
        int total = 0;
        int stepX = Math.max(1, (x1 - x0) / 4);
        int stepY = Math.max(1, (y1 - y0) / 2);
        for (int y = y0; y <= y1; y += stepY) {
            int row = y * stride;
            for (int x = x0; x <= x1; x += stepX) {
                total++;
                if (isDarkModalPixel(buf, row + x * bpp, isRgba)) dark++;
            }
        }
        return total > 0 && dark * 100 >= total * 65;
    }

    private static boolean isDarkModalPixel(byte[] buf, int idx, boolean isRgba) {
        int r = (isRgba ? buf[idx] : buf[idx + 2]) & 0xFF;
        int g = buf[idx + 1] & 0xFF;
        int b = (isRgba ? buf[idx + 2] : buf[idx]) & 0xFF;
        int maxC = Math.max(r, Math.max(g, b));
        int minC = Math.min(r, Math.min(g, b));
        return maxC <= 105 && (maxC - minC) <= 22;
    }
}
