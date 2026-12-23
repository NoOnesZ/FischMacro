using System;

namespace FischMacro
{
    /// <summary>
    /// Automatically detects and calibrates Roblox Fisch's Fish Bar (FishArea) and Shake Area (ShakeArea)
    /// relative to the live Roblox client viewport, plus pixel-exact visual snapping onto an active fishing bar.
    /// Once locked and saved on Start, the calibrated boxes remain fixed for the rest of the session.
    /// </summary>
    public static class BoxAutoFinder
    {
        public static void ComputeClientDefaultAreas(ScreenRect clientRect, out ScreenRect fishArea, out ScreenRect shakeArea)
        {
            if (clientRect == null || clientRect.Width < 200 || clientRect.Height < 150)
            {
                var def = new MacroConfig();
                fishArea = def.FishArea.Clone();
                shakeArea = def.ShakeArea.Clone();
                return;
            }

            int cw = clientRect.Width;
            int ch = clientRect.Height;

            // Verified exact Roblox Fisch HUD proportions on 1080p (776x36 @ 573,906) and 1440p (1034x48 @ 764,1208)
            int fishW = ClampInt((int)Math.Round(cw * 0.404), 160, Math.Max(160, cw - 16));
            int fishH = ClampInt((int)Math.Round(ch * 0.0375), 22, Math.Max(24, Math.Min(84, ch / 8)));
            int fishX = clientRect.X + (cw - fishW) / 2;
            int fishY = clientRect.Y + ClampInt((int)Math.Round(DefaultBarCenterY(ch) - fishH * 0.5), 20, Math.Max(20, ch - fishH - 12));
            fishArea = new ScreenRect(fishX, fishY, fishW, fishH);

            int shakeW = ClampInt((int)Math.Round(cw * 0.670), 160, Math.Max(160, cw - 20));
            int shakeH = ClampInt((int)Math.Round(ch * 0.550), 100, Math.Max(100, ch - fishH - 40));
            int shakeX = clientRect.X + (cw - shakeW) / 2;
            int maxShakeY = Math.Max(12, (fishY - clientRect.Y) - shakeH - 16);
            int shakeY = clientRect.Y + ClampInt((int)Math.Round(ch * 0.167), 12, maxShakeY);
            shakeArea = new ScreenRect(shakeX, shakeY, shakeW, shakeH);
        }

        // Middle of the bar below the top of the Roblox window: 611.5 at 720p, 924.5 at 1080p.
        // Not a fixed share of the height, because Roblox keeps its top bar at a fixed size.
        private static double DefaultBarCenterY(int clientHeight) { return clientHeight * 0.8694 - 14.5; }

        // Colours of many Custom UI rods also match the bait text, which stands right behind the bar.
        // Their result is only used to correct the box by a little.
        private static bool IsNearBarPlace(ScreenRect found, ScreenRect clientRect)
        {
            double off = found.Y + found.Height * 0.5 - clientRect.Y - DefaultBarCenterY(clientRect.Height);
            return Math.Abs(off) <= Math.Max(8.0, clientRect.Height * 0.012);
        }

        /// <summary>
        /// Safe upper-middle open-water region inside the Roblox client window used by the Screen-Dimming
        /// Watchdog even when the user closes/hides the Blue Shake Box.
        /// </summary>
        public static ScreenRect ComputeSafeWatchdogRect(ScreenRect clientRect)
        {
            if (clientRect == null || clientRect.Width < 200 || clientRect.Height < 150)
                return null;
            int w = ClampInt((int)Math.Round(clientRect.Width * 0.56), 140, clientRect.Width - 20);
            int h = ClampInt((int)Math.Round(clientRect.Height * 0.44), 90, clientRect.Height - 40);
            int x = clientRect.X + (clientRect.Width - w) / 2;
            int y = clientRect.Y + ClampInt((int)Math.Round(clientRect.Height * 0.18), 10, Math.Max(10, clientRect.Height - h - 20));
            return new ScreenRect(x, y, w, h);
        }

        /// <summary>
        /// Lower-viewport search region (72%..90.5% client height, strictly above Roblox hotbar)
        /// where Fisch renders the fishing minigame bar across 16:9, 21:9, 16:10, and narrow RoMulti tiles.
        /// </summary>
        public static ScreenRect ComputeFishSearchRect(ScreenRect clientRect)
        {
            if (clientRect == null || clientRect.Width < 200 || clientRect.Height < 150)
                return new ScreenRect(0, 0, 0, 0);
            int cw = clientRect.Width;
            int ch = clientRect.Height;
            int padX = (int)Math.Round(cw * 0.14);
            int x = clientRect.X + padX;
            int w = Math.Max(160, cw - padX * 2);
            int y = clientRect.Y + (int)Math.Round(ch * 0.72);
            int bot = clientRect.Y + (int)Math.Round(ch * 0.905);
            int h = Math.Max(60, bot - y);
            if (y + h > clientRect.Y + ch - 4) h = Math.Max(40, clientRect.Y + ch - 4 - y);
            return new ScreenRect(x, y, w, h);
        }

        /// <summary>
        /// Safe middle-screen client zone where Fisch spawns Shake buttons (clear of topbar, chat edge, leaderboard, and hotbar).
        /// </summary>
        public static ScreenRect ComputeShakeSafeSearchRect(ScreenRect clientRect)
        {
            if (clientRect == null || clientRect.Width < 200 || clientRect.Height < 150)
                return new ScreenRect(0, 0, 0, 0);
            int cw = clientRect.Width;
            int ch = clientRect.Height;
            int x = clientRect.X + (int)Math.Round(cw * 0.10);
            int y = clientRect.Y + (int)Math.Round(ch * 0.12);
            int w = Math.Max(140, (int)Math.Round(cw * 0.80));
            int h = Math.Max(100, (int)Math.Round(ch * 0.64));
            return new ScreenRect(x, y, w, h);
        }

        public static bool AreRectsClose(ScreenRect a, ScreenRect b, int posTol = 14, int sizeTol = 24)
        {
            if (a == null || b == null) return false;
            return Math.Abs(a.X - b.X) <= posTol &&
                   Math.Abs(a.Y - b.Y) <= posTol &&
                   Math.Abs(a.Width - b.Width) <= sizeTol &&
                   Math.Abs(a.Height - b.Height) <= sizeTol;
        }

        public static bool DiffersSignificantly(ScreenRect a, ScreenRect b, int minDeltaPx = 4)
        {
            if (a == null || b == null) return true;
            return Math.Abs(a.X - b.X) >= minDeltaPx ||
                   Math.Abs(a.Y - b.Y) >= minDeltaPx ||
                   Math.Abs(a.Width - b.Width) >= minDeltaPx ||
                   Math.Abs(a.Height - b.Height) >= minDeltaPx;
        }

        public static bool IsRectInsideClient(ScreenRect r, ScreenRect clientRect)
        {
            if (r == null || !r.IsValid || clientRect == null || !clientRect.IsValid) return false;
            int cx = r.X + r.Width / 2;
            int cy = r.Y + r.Height / 2;
            return cx >= clientRect.X + 10 && cx <= clientRect.X + clientRect.Width - 10 &&
                   cy >= clientRect.Y + 10 && cy <= clientRect.Y + clientRect.Height - 10;
        }

        public static ScreenRect ExpandShakeAreaForHit(ScreenRect currentShake, ScreenRect clientRect, int hitScreenX, int hitScreenY)
        {
            ScreenRect safe = ComputeShakeSafeSearchRect(clientRect);
            if (!safe.IsValid) return currentShake != null ? currentShake.Clone() : new ScreenRect(0, 0, 0, 0);

            int pad = 64;
            int reqL = ClampInt(hitScreenX - pad, safe.X, safe.X + safe.Width - 40);
            int reqT = ClampInt(hitScreenY - pad, safe.Y, safe.Y + safe.Height - 40);
            int reqR = ClampInt(hitScreenX + pad, reqL + 40, safe.X + safe.Width);
            int reqB = ClampInt(hitScreenY + pad, reqT + 40, safe.Y + safe.Height);

            if (currentShake == null || !currentShake.IsValid || !IsRectInsideClient(currentShake, clientRect))
                return new ScreenRect(safe.X, safe.Y, safe.Width, safe.Height);

            int nl = Math.Min(currentShake.X, reqL);
            int nt = Math.Min(currentShake.Y, reqT);
            int nr = Math.Max(currentShake.X + currentShake.Width, reqR);
            int nb = Math.Max(currentShake.Y + currentShake.Height, reqB);

            nl = ClampInt(nl, safe.X, safe.X + safe.Width - 120);
            nt = ClampInt(nt, safe.Y, safe.Y + safe.Height - 90);
            nr = ClampInt(nr, nl + 120, safe.X + safe.Width);
            nb = ClampInt(nb, nt + 90, safe.Y + safe.Height);
            return new ScreenRect(nl, nt, nr - nl, nb - nt);
        }

        /// <summary>
        /// Scans a captured lower-viewport search buffer for a live Fisch fishing bar using strict cold-start
        /// FishingTracker validation (zero water/bait/hotbar false positives), then refines exact vertical
        /// top/bottom borders and symmetric horizontal left/right track boundaries.
        /// </summary>
        public static bool TryFindFishBarInBuffer(
            byte[] searchBuf, int sw, int sh, int stride, int bpp,
            ScreenRect searchRect, ScreenRect clientRect,
            RodProfile rod, MacroConfig cfg, FishingTracker scratchTracker,
            out ScreenRect detectedFishArea)
        {
            detectedFishArea = null;
            if (searchBuf == null || sw < 140 || sh < 40 || bpp < 3 || stride < sw * bpp ||
                searchRect == null || clientRect == null || rod == null || cfg == null || scratchTracker == null)
                return false;
            if (searchBuf.Length < (sh - 1) * stride + sw * bpp) return false;

            if (!rod.HasCustomUi)
                return TryFindDefaultBar(searchBuf, sw, sh, stride, bpp, searchRect, clientRect, out detectedFishArea);

            int cw = clientRect.Width;
            int ch = clientRect.Height;
            int estW = ClampInt((int)Math.Round(cw * 0.404), 140, sw - 2);
            int estH = ClampInt((int)Math.Round(ch * 0.034), 22, Math.Min(64, sh - 2));

            // Width candidates: standard 40.4% first, then narrow (ultrawide 21:9) and wide (tall/square RoMulti tile)
            var widths = new int[3];
            int wCount = 0;
            widths[wCount++] = estW;
            int narrowW = ClampInt((int)Math.Round(cw * 0.32), 140, sw - 2);
            if (Math.Abs(narrowW - estW) >= 24) widths[wCount++] = narrowW;
            int wideW = ClampInt((int)Math.Round(cw * 0.50), 140, sw - 2);
            if (Math.Abs(wideW - estW) >= 24) widths[wCount++] = wideW;

            int clientCenterLocalX = (clientRect.X + cw / 2) - searchRect.X;
            int yExpected = ClampInt((clientRect.Y + (int)Math.Round(ch * 0.840)) - searchRect.Y, 0, Math.Max(0, sh - estH));
            int stepY = Math.Max(6, estH / 3);

            int maxCandY = (sh / stepY) + 4;
            var candYs = new int[maxCandY];
            int yCount = 0;
            candYs[yCount++] = yExpected;
            for (int y = 0; y <= sh - estH && yCount < maxCandY; y += stepY)
            {
                if (Math.Abs(y - yExpected) >= 4)
                    candYs[yCount++] = y;
            }

            int maxStripW = widths[0];
            for (int i = 1; i < wCount; i++) if (widths[i] > maxStripW) maxStripW = widths[i];
            var stripBuf = new byte[maxStripW * estH * bpp];

            bool foundHit = false;
            double bestScore = -1.0;
            int bestLx = 0, bestLy = 0, bestW = estW, bestH = estH;

            for (int wi = 0; wi < wCount; wi++)
            {
                int candW = widths[wi];
                int candLx = ClampInt(clientCenterLocalX - candW / 2, 0, Math.Max(0, sw - candW));

                for (int yi = 0; yi < yCount; yi++)
                {
                    int candLy = candYs[yi];
                    if (candLy < 0 || candLy + estH > sh) continue;

                    CopySubRect(searchBuf, stride, bpp, candLx, candLy, candW, estH, stripBuf);
                    scratchTracker.ResetCatchState();
                    var res = scratchTracker.AnalyzeFishBuffer(
                        stripBuf, candW, estH, candW * bpp, bpp, rod, false, 1.0, false,
                        cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking, false);

                    if (!IsValidAutoFindBarHit(res, cfg, candW)) continue;

                    double proxBonus = Math.Max(0.0, 200.0 - Math.Abs(candLy - yExpected) * 2.5);
                    double score = res.BoxPixelCount + res.TargetPixelCount * 4.0 + res.TrackCoverage * 240.0 + proxBonus;
                    if (wi == 0) score += 120.0;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        foundHit = true;
                        bestLx = candLx;
                        bestLy = candLy;
                        bestW = candW;
                        bestH = estH;
                    }
                }

                // If standard Roblox width already found a clean hit, no need to probe alternative aspect widths
                if (foundHit && wi == 0) break;
            }

            if (!foundHit) return false;

            // Refine exact vertical top/bottom edges & symmetric horizontal left/right track boundaries
            int refLx = bestLx, refLy = bestLy, refW = bestW, refH = bestH;
            RefineVerticalBounds(searchBuf, sw, sh, stride, bpp, bestLx, bestLy, bestW, bestH, ch, out refLy, out refH);
            RefineHorizontalBounds(searchBuf, sw, sh, stride, bpp, clientCenterLocalX, cw, refLx, refLy, refW, refH, out refLx, out refW);

            // Re-verify the refined rectangle with strict cold-start tracker before accepting
            var verifyBuf = new byte[refW * refH * bpp];
            CopySubRect(searchBuf, stride, bpp, refLx, refLy, refW, refH, verifyBuf);
            scratchTracker.ResetCatchState();
            var verifyRes = scratchTracker.AnalyzeFishBuffer(
                verifyBuf, refW, refH, refW * bpp, bpp, rod, false, 1.0, false,
                cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking, false);

            if (IsValidAutoFindBarHit(verifyRes, cfg, refW))
            {
                detectedFishArea = new ScreenRect(searchRect.X + refLx, searchRect.Y + refLy, refW, refH);
                return IsNearBarPlace(detectedFishArea, clientRect);
            }

            detectedFishArea = new ScreenRect(searchRect.X + bestLx, searchRect.Y + bestLy, bestW, bestH);
            return IsNearBarPlace(detectedFishArea, clientRect);
        }

        // Default UI: lock only on a level bar with both track ends in view. The bar shakes and slides in when a fight
        // starts; a box saved from such a frame sits off the bar for the rest of the session.
        private static bool TryFindDefaultBar(byte[] buf, int sw, int sh, int stride, int bpp,
            ScreenRect searchRect, ScreenRect clientRect, out ScreenRect found)
        {
            found = null;
            double trackWidth = Math.Min(clientRect.Width * 0.404, clientRect.Height * 0.718);
            BarPose p;
            if (!BarLocator.TryLocate(buf, sw, sh, stride, bpp, BarLocator.ThicknessForTrack(trackWidth), out p)) return false;
            if (!p.FishFound || Math.Abs(p.Slope) * trackWidth > Math.Max(1.5, p.Thickness * 0.08)) return false;
            double middle = clientRect.X + clientRect.Width * 0.5 - searchRect.X;
            double half = FindTrackHalfWidth(buf, sw, sh, stride, bpp, p, middle, trackWidth * 0.5);
            if (half <= 0 || p.Left < middle - half - 3 || p.Right > middle + half + 3) return false;
            int top = Math.Max(0, (int)Math.Round(p.CenterY - p.Thickness * 0.5));
            int bottom = Math.Min(sh, (int)Math.Round(p.CenterY + p.Thickness * 0.5) + 1);
            if (top <= 1 || bottom >= sh - 1) return false; // still sliding in, partly outside the search area
            found = new ScreenRect(searchRect.X + (int)Math.Round(middle - half), searchRect.Y + top, (int)Math.Round(half * 2), bottom - top);
            return true;
        }

        // The track is centred in the window, so its two ends are brightness steps at the same distance from the middle.
        // Returns 0 when they are not there, which is the case while the bar is shaken sideways.
        private static double FindTrackHalfWidth(byte[] buf, int sw, int sh, int stride, int bpp, BarPose p, double middle, double expected)
        {
            double best = 0, bestScore = 0;
            for (double half = expected * 0.90; half <= expected * 1.10; half += 1.0)
            {
                double score = Math.Min(EdgeStep(buf, sw, sh, stride, bpp, p, middle - half), EdgeStep(buf, sw, sh, stride, bpp, p, middle + half))
                    * (1.0 - 0.5 * Math.Abs(half - expected) / expected);
                if (score > bestScore) { bestScore = score; best = half; }
            }
            return bestScore >= 9.0 ? best : 0.0;
        }

        // Difference between the columns on both sides of x, averaged over the height of the track.
        private static double EdgeStep(byte[] buf, int sw, int sh, int stride, int bpp, BarPose p, double x)
        {
            int c = (int)Math.Round(x);
            if (c < 5 || c > sw - 6) return 0;
            int y0 = Math.Max(0, (int)Math.Round(p.CenterY - p.Thickness * 0.3)), y1 = Math.Min(sh - 1, (int)Math.Round(p.CenterY + p.Thickness * 0.3));
            double sum = 0;
            for (int y = y0; y <= y1; y++)
            {
                double a = 0, b = 0;
                for (int d = 2; d <= 4; d++)
                {
                    int l = y * stride + (c - d) * bpp, r = y * stride + (c + d) * bpp;
                    a += buf[l] + buf[l + 1] + buf[l + 2];
                    b += buf[r] + buf[r + 1] + buf[r + 2];
                }
                sum += (b - a) / 9.0;
            }
            return Math.Abs(sum) / (y1 - y0 + 1);
        }

        private static bool IsValidAutoFindBarHit(TrackingFrameResult res, MacroConfig cfg, int stripW)
        {
            if (!FishingTracker.IsUsable(res, cfg)) return false;
            if (res.BoxLengthPx < stripW * 0.08 || res.BoxLengthPx > stripW * 0.90) return false;
            if (res.BoxCenterX < stripW * 0.03 || res.BoxCenterX > stripW * 0.97) return false;
            if (res.TargetLineX < stripW * 0.02 || res.TargetLineX > stripW * 0.98) return false;
            return true;
        }

        private static void RefineVerticalBounds(
            byte[] buf, int sw, int sh, int stride, int bpp,
            int lx, int ly, int bw, int bh, int clientH,
            out int refLy, out int refH)
        {
            refLy = ly;
            refH = bh;

            int yMid = ly + bh / 2;
            int scanTop = Math.Max(2, yMid - bh);
            int scanBot = Math.Min(sh - 3, yMid + bh);
            if (scanBot - scanTop < 12) return;

            int x0 = ClampInt(lx + bw / 6, 0, sw - 1);
            int x1 = ClampInt(lx + (bw * 5) / 6, x0 + 1, sw - 1);
            int stepX = Math.Max(2, (x1 - x0) / 80);

            int minHalf = Math.Max(7, (int)Math.Round(bh * 0.28));
            int maxHalf = Math.Max(minHalf + 6, (int)Math.Round(bh * 0.72));

            int bestTop = -1;
            double bestTopGrad = 18.0;
            for (int y = Math.Max(scanTop, yMid - maxHalf); y <= Math.Max(scanTop, yMid - minHalf); y++)
            {
                double g = ComputeHorizontalRowGradient(buf, stride, bpp, x0, x1, stepX, y);
                if (g > bestTopGrad)
                {
                    bestTopGrad = g;
                    bestTop = y;
                }
            }

            int bestBot = -1;
            double bestBotGrad = 18.0;
            for (int y = Math.Min(scanBot, yMid + minHalf); y <= Math.Min(scanBot, yMid + maxHalf); y++)
            {
                double g = ComputeHorizontalRowGradient(buf, stride, bpp, x0, x1, stepX, y);
                if (g > bestBotGrad)
                {
                    bestBotGrad = g;
                    bestBot = y;
                }
            }

            if (bestTop >= 0 && bestBot > bestTop)
            {
                int span = bestBot - bestTop;
                int minSpan = Math.Max(14, (int)Math.Round(bh * 0.55));
                int maxSpan = Math.Max(minSpan + 8, (int)Math.Round(bh * 1.45));
                if (span >= minSpan && span <= maxSpan)
                {
                    int topPadded = Math.Max(0, bestTop - 2);
                    int maxH = Math.Min(sh - topPadded, Math.Max(24, (int)Math.Round(clientH * 0.055)));
                    refLy = topPadded;
                    refH = ClampInt(span + 5, 22, maxH);
                }
            }
        }

        private static double ComputeHorizontalRowGradient(byte[] buf, int stride, int bpp, int x0, int x1, int stepX, int y)
        {
            int rowAbove = (y - 1) * stride;
            int rowBelow = (y + 1) * stride;
            double sum = 0.0;
            int cnt = 0;
            for (int x = x0; x <= x1; x += stepX)
            {
                int off = x * bpp;
                int db = Math.Abs(buf[rowBelow + off] - buf[rowAbove + off]);
                int dg = Math.Abs(buf[rowBelow + off + 1] - buf[rowAbove + off + 1]);
                int dr = Math.Abs(buf[rowBelow + off + 2] - buf[rowAbove + off + 2]);
                sum += (dr + dg + db) / 3.0;
                cnt++;
            }
            return cnt > 0 ? (sum / cnt) : 0.0;
        }

        private static void RefineHorizontalBounds(
            byte[] buf, int sw, int sh, int stride, int bpp,
            int centerX, int clientW, int lx, int ly, int bw, int bh,
            out int refLx, out int refW)
        {
            refLx = lx;
            refW = bw;
            if (bh < 12 || ly < 6) return;

            int inY0 = Math.Min(sh - 1, ly + Math.Max(3, bh / 5));
            int inY1 = Math.Min(sh - 1, ly + bh - Math.Max(3, bh / 5));
            int bgY0 = Math.Max(0, ly - 8);
            int bgY1 = Math.Max(bgY0, ly - 3);
            if (inY1 <= inY0) return;

            var colDiff = new double[sw];
            for (int x = 0; x < sw; x++)
            {
                double inR = 0, inG = 0, inB = 0; int inCnt = 0;
                for (int y = inY0; y <= inY1; y += 2)
                {
                    int o = y * stride + x * bpp;
                    inB += buf[o]; inG += buf[o + 1]; inR += buf[o + 2]; inCnt++;
                }
                double bgR = 0, bgG = 0, bgB = 0; int bgCnt = 0;
                for (int y = bgY0; y <= bgY1; y++)
                {
                    int o = y * stride + x * bpp;
                    bgB += buf[o]; bgG += buf[o + 1]; bgR += buf[o + 2]; bgCnt++;
                }
                if (inCnt > 0 && bgCnt > 0)
                {
                    colDiff[x] = (Math.Abs(inR / inCnt - bgR / bgCnt) +
                                  Math.Abs(inG / inCnt - bgG / bgCnt) +
                                  Math.Abs(inB / inCnt - bgB / bgCnt)) / 3.0;
                }
            }

            int minHalf = Math.Max(70, (int)Math.Round(clientW * 0.13));
            int maxHalf = Math.Min(Math.Min(centerX - 2, sw - 3 - centerX), (int)Math.Round(clientW * 0.32));
            if (maxHalf <= minHalf) return;

            int leftEdge = -1;
            int lowRun = 0;
            for (int d = minHalf; d <= maxHalf; d++)
            {
                int x = centerX - d;
                if (colDiff[x] < 16.0)
                {
                    lowRun++;
                    if (lowRun >= 3) { leftEdge = x + 3; break; }
                }
                else lowRun = 0;
            }

            int rightEdge = -1;
            lowRun = 0;
            for (int d = minHalf; d <= maxHalf; d++)
            {
                int x = centerX + d;
                if (colDiff[x] < 16.0)
                {
                    lowRun++;
                    if (lowRun >= 3) { rightEdge = x - 3; break; }
                }
                else lowRun = 0;
            }

            if (leftEdge >= 0 && rightEdge > leftEdge)
            {
                int halfL = centerX - leftEdge;
                int halfR = rightEdge - centerX;
                int totalW = rightEdge - leftEdge + 1;
                if (Math.Abs(halfL - halfR) <= Math.Max(14, (int)Math.Round(clientW * 0.015)) &&
                    totalW >= (int)Math.Round(clientW * 0.26) &&
                    totalW <= (int)Math.Round(clientW * 0.62))
                {
                    int symHalf = (halfL + halfR) / 2 + 2;
                    int nl = ClampInt(centerX - symHalf, 0, sw - 140);
                    int nw = ClampInt(symHalf * 2, 140, sw - nl);
                    refLx = nl;
                    refW = nw;
                }
            }
        }

        private static void CopySubRect(byte[] src, int srcStride, int bpp, int lx, int ly, int cw, int ch, byte[] dst)
        {
            int rowBytes = cw * bpp;
            for (int y = 0; y < ch; y++)
            {
                Buffer.BlockCopy(src, (ly + y) * srcStride + lx * bpp, dst, y * rowBytes, rowBytes);
            }
        }

        private static int ClampInt(int v, int min, int max)
        {
            return v < min ? min : (v > max ? max : v);
        }
    }
}
