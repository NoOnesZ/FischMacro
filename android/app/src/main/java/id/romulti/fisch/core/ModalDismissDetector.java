package id.romulti.fisch.core;

/**
 * Aspect-independent zero-OCR visual verifier for Roblox Mobile center modal popups across
 * 16:9, 19.5:9, 20:9, 21:9 phones and tablets:
 *  - Normalizes horizontal card & button geometry against refW = min(frameW, round(frameH * 1.78))
 *    centered at frameW / 2 (matching Roblox's fixed-DP ErrorPrompt layout).
 *  - Uses a 38% row-continuation threshold so dark bold "Reconnect"/"OK" text never truncates
 *    detected button height or skews tapNormY.
 *  - Mirrors Left ("Leave") dark-button verification symmetrically around screen center instead
 *    of hardcoding x=0.40.
 *  - Strictly rejects bright ocean water, snow, and non-uniform gameplay scenery.
 */
public final class ModalDismissDetector {
    public static final double DISCONNECT_REJOIN_COOLDOWN_SEC = 25.0;
    public static final double ERROR_OK_COOLDOWN_SEC = 10.0;

    private ModalDismissDetector() {}

    public static TrackingModels.ModalResult detectInFullFrame(byte[] buf, int frameW, int frameH,
            int stride, int bpp, boolean isRgba) {
        TrackingModels.ModalResult res = new TrackingModels.ModalResult();
        if (buf == null || frameW < 240 || frameH < 160 || bpp < 3 || stride < frameW * bpp) return res;
        if (buf.length < (frameH - 1) * stride + frameW * bpp) return res;

        // Aspect-clamped reference width centered on screen so 20:9 / 21:9 phones & tablets match 16:9 proportions
        final int centerX = frameW / 2;
        final int refW = Math.min(frameW, Math.round(frameH * 1.78f));

        // 1. Verify Roblox dark-gray matte modal interior strictly inside upper-middle card
        int mx0 = Math.max(0, centerX - Math.round(refW * 0.16f));
        int mx1 = Math.min(frameW, centerX + Math.round(refW * 0.16f));
        int my0 = Math.round(frameH * 0.34f);
        int my1 = Math.round(frameH * 0.50f);
        int stepX = Math.max(2, (mx1 - mx0) / 32);
        int stepY = Math.max(2, (my1 - my0) / 18);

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
                if (minC >= 24 && maxC <= 82 && (maxC - minC) <= 16) {
                    modalDarkSamples++;
                }
            }
        }
        if (totalSamples < 40 || (double) modalDarkSamples / totalSamples < 0.62) {
            return res;
        }

        // 2. Scan lower modal button strip (±34% of refW around centerX covers compact 360dp 16:9 phones cleanly)
        int bx0 = Math.max(0, centerX - Math.round(refW * 0.34f));
        int bx1 = Math.min(frameW, centerX + Math.round(refW * 0.34f));
        int by0 = Math.round(frameH * 0.50f);
        int by1 = Math.round(frameH * 0.74f);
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
        // Require at least ~9% of refW white pixels on the cleanest padding row (step=2 -> 0.045 * refW samples)
        int minPeakSamples = Math.max(8, Math.round(refW * 0.045f));
        if (bestRow < 0 || bestWhiteCount < minPeakSamples) {
            return res;
        }

        // Expand vertically across the FULL button including dark "Reconnect"/"OK" text rows (38% threshold)
        int minBtnRowCount = Math.max(6, (int) (bestWhiteCount * 0.38));
        int btnTop = bestRow;
        while (btnTop > 0 && rowWhiteCounts[btnTop - 1] >= minBtnRowCount) btnTop--;
        int btnBot = bestRow;
        while (btnBot + 1 < bh && rowWhiteCounts[btnBot + 1] >= minBtnRowCount) btnBot++;
        int btnHeight = btnBot - btnTop + 1;
        if (btnHeight < Math.max(6, Math.round(frameH * 0.025f)) || btnHeight > Math.round(frameH * 0.16f)) {
            return res;
        }

        // Project white columns inside [btnTop..btnBot] (40% threshold tolerates bold centered text)
        int midY = by0 + (btnTop + btnBot) / 2;
        boolean[] whiteCol = new boolean[bw];
        int minColHits = Math.max(2, btnHeight * 40 / 100);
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
        int maxTextGap = Math.max(4, refW / 120);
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
        if (bestSpan < Math.round(refW * 0.09f) || runStart < 0) return res;

        int absLeft = bx0 + runStart;
        int absRight = bx0 + runEnd;
        float leftRel = (absLeft - centerX) / (float) refW;
        float rightRel = (absRight - centerX) / (float) refW;
        float centerRel = (leftRel + rightRel) * 0.5f;
        float spanRel = rightRel - leftRel;

        float centerNormX = ((absLeft + absRight) * 0.5f) / (float) frameW;
        float centerNormY = midY / (float) frameH;

        // Case A: 2-Button Disconnect Modal ("Leave" dark left + center gap + bright white "Reconnect" right)
        if (leftRel >= -0.01f && centerRel >= 0.04f && centerRel <= 0.24f && spanRel >= 0.09f && spanRel <= 0.32f) {
            int topStripY = Math.min(by0 + btnBot, by0 + btnTop + Math.max(1, btnHeight / 6));
            int botStripY = Math.max(by0 + btnTop, by0 + btnBot - Math.max(1, btnHeight / 6));
            int leftBtnX = Math.max(2, Math.min(frameW - 3, Math.round(frameW * (1.0f - centerNormX))));
            boolean darkGap = isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba,
                    centerX, midY, 2, Math.max(1, btnHeight / 4));
            boolean darkLeftButton = isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba,
                    leftBtnX, topStripY, Math.max(4, bestSpan / 8), 1)
                    && isRegionMostlyDarkModal(buf, frameW, frameH, stride, bpp, isRgba,
                    leftBtnX, botStripY, Math.max(4, bestSpan / 8), 1);
            if (darkGap && darkLeftButton) {
                res.found = true;
                res.twoButtonDisconnect = true;
                res.tapNormX = centerNormX;
                res.tapNormY = centerNormY;
                res.cooldownSeconds = DISCONNECT_REJOIN_COOLDOWN_SEC;
                return res;
            }
        }

        // Case B: 1-Button Centered Error Modal ("OK" spanning symmetrically across screen center)
        if (leftRel <= -0.06f && rightRel >= 0.06f && Math.abs(centerRel) <= 0.04f && spanRel >= 0.16f && spanRel <= 0.64f) {
            res.found = true;
            res.twoButtonDisconnect = false;
            res.tapNormX = centerNormX;
            res.tapNormY = centerNormY;
            res.cooldownSeconds = ERROR_OK_COOLDOWN_SEC;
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
