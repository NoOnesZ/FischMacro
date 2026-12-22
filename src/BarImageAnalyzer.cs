using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;

namespace FischMacro
{
    public sealed class BarAnalysisResult
    {
        public bool Success { get; set; }
        public string Summary { get; set; }
        public string DiagnosticNote { get; set; }

        public int ImageWidth { get; set; }
        public int ImageHeight { get; set; }

        public int BandTopY { get; set; }
        public int BandBottomY { get; set; }
        public int BoxLeftX { get; set; }
        public int BoxRightX { get; set; }
        public int TargetLineX { get; set; }
        public bool HasTargetLine { get; set; }
        public bool HasSliderBox { get; set; }
        public bool IsHollowDualEdge { get; set; }

        public int TrackColor { get; set; }
        public int BoxColor1 { get; set; }
        public int BoxColor2 { get; set; }
        public int BoxColor3 { get; set; }
        public int TargetLineColor { get; set; }
        public int ArrowColor { get; set; }

        public int SuggestedTargetTolerance { get; set; }
        public int SuggestedBoxTolerance { get; set; }
        public double EstimatedBoxWidthPercent { get; set; }
        public double EstimatedControlStat { get; set; }
        public bool RecommendContrastFallback { get; set; }

        public RodMatchResult ClosestCatalogMatch { get; set; }
    }

    public sealed class BurstCalibration
    {
        public RodProfile Profile;
        public int SourceIndex;
        public int Matches;
        public int Samples;
        public bool Verified;
    }

    public sealed class LabTrackerTestResult
    {
        public TrackingFrameResult NormalFrame { get; set; }
        public TrackingFrameResult DimmedFrame { get; set; }
        public bool PassedNormal { get; set; }
        public bool PassedDimmed { get; set; }
        public string Summary { get; set; }
    }

    /// <summary>
    /// Extracts track and line geometry, proposes palettes, and scores them
    /// against separate observations from a short capture.
    /// </summary>
    public static class BarImageAnalyzer
    {
        private static readonly RodProfile BlueGradient = RodCatalog.GetBuiltInDefaultByName("Onirifalx");

        private static readonly RodProfile Astraeus = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");

        private static bool TryKnownBar(byte[] buf, int stride, int bpp, int width, int height,
            BarAnalysisResult a)
        {
            // Match the two ordered halves before frequency analysis. Wide gradients can
            // dominate the background histogram. Never learn arbitrary colors from a flash.
            var f = new FishingTracker().AnalyzeFishBuffer(buf, width, height, stride, bpp, BlueGradient, false, 1, false);
            var profile = BlueGradient;
            if (!f.BoxFound || (f.TrackingMode != "OnirifalxGradient" && f.TrackingMode != "OnirifalxDimmed"))
            {
                f = new FishingTracker().AnalyzeFishBuffer(buf, width, height, stride, bpp, Astraeus, false, 1, false);
                if (f.TrackingMode != "AstraeusRails" || !f.TargetFound) return false;
                profile = Astraeus;
                a.IsHollowDualEdge = true;
            }
            a.HasSliderBox = true;
            a.BoxLeftX = (int)f.BoxLeftX;
            a.BoxRightX = (int)f.BoxRightX;
            a.EstimatedBoxWidthPercent = 100.0 * f.BoxLengthPx / width;
            a.EstimatedControlStat = a.EstimatedBoxWidthPercent / 100 - 0.30;
            a.HasTargetLine = a.Success = f.TargetFound;
            a.TargetLineX = (int)Math.Round(f.TargetLineX);
            a.TrackColor = profile.TrackColor;
            a.TargetLineColor = profile.TargetLineColor;
            a.BoxColor1 = profile.BoxColor1;
            a.BoxColor2 = profile.BoxColor2;
            a.SuggestedBoxTolerance = profile.BoxColorTolerance;
            a.SuggestedTargetTolerance = profile.TargetLineTolerance;
            a.RecommendContrastFallback = profile.UseContrastFallback;
            if (a.Success) a.ClosestCatalogMatch = new RodMatchResult { Rod = profile.Clone(), DetectedRodName = profile.Name, Score = 1 };
            a.DiagnosticNote = a.Summary = a.Success ? profile.Name + " bar and fish line detected" : "Gradient found. Capture again with the fish line visible.";
            return true;
        }

        public static BarAnalysisResult Analyze(Bitmap bmp, IReadOnlyList<RodProfile> catalog)
        {
            var res = new BarAnalysisResult
            {
                SuggestedTargetTolerance = 18,
                SuggestedBoxTolerance = 18,
                RecommendContrastFallback = true
            };
            if (bmp == null || bmp.Width < 40 || bmp.Height < 12)
            {
                res.Summary = "Image is too small to analyze (minimum 40x12 px).";
                return res;
            }

            byte[] buf;
            int stride;
            int bpp;
            if (!FishingTracker.CopyBitmapBytes(bmp, out buf, out stride, out bpp))
            {
                res.Summary = "Failed to read pixel data from image.";
                return res;
            }

            int w = bmp.Width;
            int h = bmp.Height;
            res.ImageWidth = w;
            res.ImageHeight = h;

            // 1. Locate the horizontal fishing bar band (handles both cropped strip AND full Effect Gallery image)
            int x0 = h <= 64 ? 0 : (int)(w * 0.04);
            int x1 = w - x0;
            int bandW = x1 - x0;

            int yTop, yBot;
            if (h <= 64)
            {
                yTop = Math.Max(0, (int)(h * 0.14));
                yBot = Math.Min(h, Math.Max(yTop + 4, (int)(h * 0.86)));
            }
            else
            {
                int winH = Math.Max(14, Math.Min(42, (int)(h * 0.20)));
                int yMin = (int)(h * 0.16);
                int yMax = Math.Max(yMin + 1, (int)(h * 0.78) - winH);
                int bestY = (int)(h * 0.42);
                double bestScore = -1.0;

                for (int y = yMin; y <= yMax; y += 2)
                {
                    double horizVar = 0, vertVar = 0;
                    int sampleCols = 0;
                    double prevR = 0, prevG = 0, prevB = 0;
                    bool hasPrev = false;

                    for (int x = x0; x < x1; x += 3)
                    {
                        double sr = 0, sg = 0, sb = 0;
                        int cnt = 0;
                        for (int ry = y; ry < y + winH; ry += 2)
                        {
                            int idx = ry * stride + x * bpp;
                            sb += buf[idx]; sg += buf[idx + 1]; sr += buf[idx + 2];
                            cnt++;
                        }
                        if (cnt == 0) continue;
                        double mr = sr / cnt, mg = sg / cnt, mb = sb / cnt;

                        double vv = 0;
                        for (int ry = y; ry < y + winH; ry += 2)
                        {
                            int idx = ry * stride + x * bpp;
                            vv += Math.Abs(buf[idx + 2] - mr) + Math.Abs(buf[idx + 1] - mg) + Math.Abs(buf[idx] - mb);
                        }
                        vertVar += vv / cnt;

                        if (hasPrev)
                            horizVar += Math.Abs(mr - prevR) + Math.Abs(mg - prevG) + Math.Abs(mb - prevB);
                        prevR = mr; prevG = mg; prevB = mb;
                        hasPrev = true;
                        sampleCols++;
                    }

                    if (sampleCols < 5) continue;
                    double cy = (y + winH * 0.5) / h;
                    double centerWeight = 1.0 - Math.Abs(cy - 0.52) * 0.75;
                    double score = (horizVar / sampleCols + 2.0) / ((vertVar / sampleCols) * 0.22 + 8.0) * centerWeight;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestY = y;
                    }
                }

                yTop = bestY + (int)(winH * 0.16);
                yBot = Math.Min(h, bestY + (int)(winH * 0.84));
            }

            if (yBot - yTop < 4) { yTop = 0; yBot = h; }
            res.BandTopY = yTop;
            res.BandBottomY = yBot;
            if (h <= 64)
            {
                if (TryKnownBar(buf, stride, bpp, w, h, res)) return res;
            }
            else
            {
                var band = new byte[(yBot - yTop) * stride];
                Buffer.BlockCopy(buf, yTop * stride, band, 0, band.Length);
                if (TryKnownBar(band, stride, bpp, w, yBot - yTop, res)) return res;
            }

            // 2. Compute per-column median RGB (full band, OUTER top third, OUTER bottom third) + vertical luma std
            //    Using outer thirds rejects middle-only '<'/'>' arrows & diagonal slashes with 100% precision!
            int bandH = yBot - yTop;
            int thirdH = Math.Max(1, bandH / 3);
            int botStart = Math.Max(thirdH, bandH - thirdH);
            int botH = Math.Max(1, bandH - botStart);

            var colR = new byte[bandW];
            var colG = new byte[bandW];
            var colB = new byte[bandW];
            var topR = new byte[bandW];
            var topG = new byte[bandW];
            var topB = new byte[bandW];
            var botR = new byte[bandW];
            var botG = new byte[bandW];
            var botB = new byte[bandW];
            var colStd = new double[bandW];

            var rTmp = new byte[bandH];
            var gTmp = new byte[bandH];
            var bTmp = new byte[bandH];
            var rTop = new byte[thirdH];
            var gTop = new byte[thirdH];
            var bTop = new byte[thirdH];
            var rBot = new byte[botH];
            var gBot = new byte[botH];
            var bBot = new byte[botH];

            for (int cx = 0; cx < bandW; cx++)
            {
                int x = x0 + cx;
                double sumL = 0, sumSq = 0;
                for (int ry = 0; ry < bandH; ry++)
                {
                    int idx = (yTop + ry) * stride + x * bpp;
                    byte pb = buf[idx];
                    byte pg = buf[idx + 1];
                    byte pr = buf[idx + 2];
                    bTmp[ry] = pb; gTmp[ry] = pg; rTmp[ry] = pr;
                    if (ry < thirdH) { bTop[ry] = pb; gTop[ry] = pg; rTop[ry] = pr; }
                    if (ry >= botStart) { int bi = ry - botStart; bBot[bi] = pb; gBot[bi] = pg; rBot[bi] = pr; }
                    double lum = 0.299 * pr + 0.587 * pg + 0.114 * pb;
                    sumL += lum; sumSq += lum * lum;
                }
                double meanL = sumL / bandH;
                colStd[cx] = Math.Sqrt(Math.Max(0.0, (sumSq / bandH) - meanL * meanL));

                Array.Sort(rTmp); Array.Sort(gTmp); Array.Sort(bTmp);
                colR[cx] = rTmp[bandH / 2]; colG[cx] = gTmp[bandH / 2]; colB[cx] = bTmp[bandH / 2];

                Array.Sort(rTop); Array.Sort(gTop); Array.Sort(bTop);
                topR[cx] = rTop[thirdH / 2]; topG[cx] = gTop[thirdH / 2]; topB[cx] = bTop[thirdH / 2];

                Array.Sort(rBot); Array.Sort(gBot); Array.Sort(bBot);
                botR[cx] = rBot[botH / 2]; botG[cx] = gBot[botH / 2]; botB[cx] = bBot[botH / 2];
            }

            // 3. Exact unquantized Track background color (find dominant 12-step bin, then exact median of matching columns)
            var trackBins = new Dictionary<int, int>();
            for (int cx = 0; cx < bandW; cx++)
            {
                int key = ((colR[cx] / 12) << 16) | ((colG[cx] / 12) << 8) | (colB[cx] / 12);
                int cur;
                trackBins[key] = trackBins.TryGetValue(key, out cur) ? cur + 1 : 1;
            }
            int domBin;
            if (h <= 64)
            {
                // On cropped FishArea strips, a continuous track background sits at the ends.
                // Prefer the darker end when a wide bar fills more than half the strip.
                var edges = new Dictionary<int, int>();
                int margin = Math.Max(4, bandW / 10);
                for (int i = 0; i < margin * 2; i++)
                {
                    int j = i < margin ? i : bandW - 1 - (i - margin);
                    int key = ((colR[j] / 12) << 16) | ((colG[j] / 12) << 8) | (colB[j] / 12);
                    int n;
                    edges[key] = edges.TryGetValue(key, out n) ? n + 1 : 1;
                }
                domBin = trackBins.OrderByDescending(kv =>
                {
                    int count;
                    edges.TryGetValue(kv.Key, out count);
                    double brightness = ((kv.Key >> 16) + ((kv.Key >> 8) & 255) + (kv.Key & 255)) / 63.0;
                    return Math.Min(kv.Value, bandW * 0.25) + count * (6.0 - 4.0 * brightness);
                }).First().Key;
            }
            else
            {
                // On full gallery screenshots (h > 64), the outer 10% can be dark page margins outside the track.
                domBin = trackBins.OrderByDescending(kv => kv.Value).First().Key;
            }
            var trList = new List<byte>();
            var tgList = new List<byte>();
            var tbList = new List<byte>();
            for (int cx = 0; cx < bandW; cx++)
            {
                int key = ((colR[cx] / 12) << 16) | ((colG[cx] / 12) << 8) | (colB[cx] / 12);
                if (key == domBin)
                {
                    trList.Add(colR[cx]);
                    tgList.Add(colG[cx]);
                    tbList.Add(colB[cx]);
                }
            }
            trList.Sort(); tgList.Sort(); tbList.Sort();
            byte tr = trList[trList.Count / 2];
            byte tg = tgList[tgList.Count / 2];
            byte tb = tbList[tbList.Count / 2];
            int trackRgb = (tr << 16) | (tg << 8) | tb;
            res.TrackColor = trackRgb;

            // 4. Separate non-track foreground columns (Slider Box + Target Line)
            var colDist = new double[bandW];
            for (int cx = 0; cx < bandW; cx++)
            {
                int dr = colR[cx] - tr;
                int dg = colG[cx] - tg;
                int db = colB[cx] - tb;
                colDist[cx] = Math.Sqrt(dr * dr + dg * dg + db * db);
            }

            var sortedDist = (double[])colDist.Clone();
            Array.Sort(sortedDist);
            double p55 = sortedDist[(int)(bandW * 0.55)];
            double fgThresh = Math.Max(16.0, Math.Min(36.0, p55 * 0.85));

            var isFg = new bool[bandW];
            for (int cx = 0; cx < bandW; cx++) isFg[cx] = colDist[cx] > fgThresh;
            for (int cx = 2; cx < bandW - 2; cx++)
            {
                if (!isFg[cx] && (isFg[cx - 1] || isFg[cx - 2]) && (isFg[cx + 1] || isFg[cx + 2]))
                    isFg[cx] = true;
            }

            var runs = new List<Tuple<int, int>>();
            int rs = -1;
            for (int cx = 0; cx < bandW; cx++)
            {
                if (isFg[cx] && rs < 0) rs = cx;
                else if (!isFg[cx] && rs >= 0) { runs.Add(Tuple.Create(rs, cx - 1)); rs = -1; }
            }
            if (rs >= 0) runs.Add(Tuple.Create(rs, bandW - 1));

            // 5. Pick Slider Box: first try solid contrasting run (6%..86% of track width)
            int minBoxW = Math.Max(18, (int)(bandW * 0.06));
            int maxBoxW = (int)(bandW * 0.86);
            Tuple<int, int> bestBoxRun = null;
            double bestBoxScore = -1.0;

            foreach (var r in runs)
            {
                int rw = r.Item2 - r.Item1 + 1;
                if (rw < minBoxW || rw > maxBoxW) continue;
                double avgD = 0;
                for (int cx = r.Item1; cx <= r.Item2; cx++) avgD += colDist[cx];
                avgD /= rw;
                double sc = rw * (0.5 + avgD / 100.0);
                if (sc > bestBoxScore) { bestBoxScore = sc; bestBoxRun = r; }
            }

            // 5b. Hollow / Dual-Edge bordered bar fallback (e.g. Astraeus Serenade where interior is dark and only thin vertical edges glow!)
            Tuple<int, int> hollowLeftBorder = null;
            Tuple<int, int> hollowRightBorder = null;
            if (bestBoxRun == null && runs.Count >= 2)
            {
                var thinBorders = new List<Tuple<int, int>>();
                foreach (var r in runs)
                {
                    int rw = r.Item2 - r.Item1 + 1;
                    if (rw < 1 || rw > 32) continue;
                    int midCx = (r.Item1 + r.Item2) / 2;
                    if (colStd[midCx] < 32.0 && colDist[midCx] > Math.Max(28.0, fgThresh))
                        thinBorders.Add(r);
                }
                if (thinBorders.Count >= 2)
                {
                    // Prefer the widest pair of matching-color borders (so an outside Fish Line never steals an edge!)
                    Tuple<int, int> bestL = null;
                    Tuple<int, int> bestR = null;
                    int bestSpan = -1;
                    for (int a = 0; a < thinBorders.Count; a++)
                    {
                        int aMid = (thinBorders[a].Item1 + thinBorders[a].Item2) / 2;
                        for (int b = a + 1; b < thinBorders.Count; b++)
                        {
                            int span = thinBorders[b].Item2 - thinBorders[a].Item1 + 1;
                            if (span < (int)(bandW * 0.18) || span > (int)(bandW * 0.88)) continue;
                            int bMid = (thinBorders[b].Item1 + thinBorders[b].Item2) / 2;
                            double edgeColorDist = RgbDist(colR[aMid], colG[aMid], colB[aMid], colR[bMid], colG[bMid], colB[bMid]);
                            if (edgeColorDist <= 65.0 && span > bestSpan)
                            {
                                bestSpan = span;
                                bestL = thinBorders[a];
                                bestR = thinBorders[b];
                            }
                        }
                    }
                    if (bestL == null)
                    {
                        var leftB = thinBorders[0];
                        var rightB = thinBorders[thinBorders.Count - 1];
                        int span = rightB.Item2 - leftB.Item1 + 1;
                        if (span >= (int)(bandW * 0.18) && span <= (int)(bandW * 0.88))
                        {
                            bestL = leftB;
                            bestR = rightB;
                        }
                    }

                    if (bestL != null && bestR != null)
                    {
                        hollowLeftBorder = bestL;
                        hollowRightBorder = bestR;
                        bestBoxRun = Tuple.Create(bestL.Item1, bestR.Item2);
                        res.IsHollowDualEdge = true;
                        int lMid = (bestL.Item1 + bestL.Item2) / 2;
                        int rMid = (bestR.Item1 + bestR.Item2) / 2;
                        int c1 = (colR[lMid] << 16) | (colG[lMid] << 8) | colB[lMid];
                        int c2 = (colR[rMid] << 16) | (colG[rMid] << 8) | colB[rMid];
                        res.BoxColor1 = c1;
                        res.BoxColor2 = RodProfile.ColorDistance(c1, c2) > 18.0 ? c2 : 0;
                        res.BoxColor3 = 0;
                    }
                }
            }

            if (bestBoxRun != null)
            {
                res.HasSliderBox = true;
                res.BoxLeftX = x0 + bestBoxRun.Item1;
                res.BoxRightX = x0 + bestBoxRun.Item2;
                double boxPct = (bestBoxRun.Item2 - bestBoxRun.Item1 + 1) * 100.0 / bandW;
                res.EstimatedBoxWidthPercent = Math.Round(boxPct, 1);
                res.EstimatedControlStat = Math.Round((boxPct / 100.0) - 0.30, 2);
            }

            // 6. Pick Target Line BEFORE Box swatches (so Target pixels never leak into BoxColor1/2/3!)
            //    Restricts scan to active interior Track span (ignoring outer decorative track walls/triangles!),
            //    enforces Top+Bottom outer-third verticality & neighbor symmetry, and rewards Fish Line protrusion!
            int trackSpanL = 0, trackSpanR = bandW - 1;
            {
                var inTrack = new bool[bandW];
                for (int cx = 0; cx < bandW; cx++)
                {
                    bool inBox = bestBoxRun != null && cx >= bestBoxRun.Item1 && cx <= bestBoxRun.Item2;
                    inTrack[cx] = inBox || colDist[cx] <= 26.0;
                }
                int bestS = 0, bestE = bandW - 1, bestSpanLen = 0;
                int curS = -1, curE = -1, gap = 0;
                for (int cx = 0; cx < bandW; cx++)
                {
                    if (inTrack[cx])
                    {
                        if (curS < 0) curS = cx;
                        curE = cx;
                        gap = 0;
                    }
                    else if (curS >= 0)
                    {
                        gap++;
                        if (gap > 16)
                        {
                            if (curE - curS + 1 > bestSpanLen) { bestSpanLen = curE - curS + 1; bestS = curS; bestE = curE; }
                            curS = -1; curE = -1; gap = 0;
                        }
                    }
                }
                if (curS >= 0 && (curE - curS + 1) > bestSpanLen) { bestSpanLen = curE - curS + 1; bestS = curS; bestE = curE; }
                if (bestSpanLen >= bandW / 3) { trackSpanL = bestS; trackSpanR = bestE; }
            }

            double bestLineScore = 0;
            double bestLineRaw = 0;
            int bestLineCx = -1;
            int nbrOff = Math.Max(6, Math.Min(12, bandW / 40));
            int scanL = Math.Max(nbrOff, trackSpanL + (trackSpanL > 4 ? 4 : 0));
            int scanR = Math.Min(bandW - nbrOff - 1, trackSpanR - (trackSpanR < bandW - 5 ? 4 : 0));
            if (scanR <= scanL) { scanL = nbrOff; scanR = bandW - nbrOff - 1; }

            for (int cx = scanL; cx <= scanR; cx++)
            {
                double edgePenalty = 1.0;
                if (res.IsHollowDualEdge && hollowLeftBorder != null && hollowRightBorder != null)
                {
                    if ((cx >= hollowLeftBorder.Item1 - 4 && cx <= hollowLeftBorder.Item2 + 4) ||
                        (cx >= hollowRightBorder.Item1 - 4 && cx <= hollowRightBorder.Item2 + 4))
                        continue;
                }
                else if (bestBoxRun != null)
                {
                    if (Math.Abs(cx - bestBoxRun.Item1) <= 6 || Math.Abs(cx - bestBoxRun.Item2) <= 6)
                        edgePenalty = 0.15;
                }

                double dL = RgbDist(colR[cx], colG[cx], colB[cx], colR[cx - nbrOff], colG[cx - nbrOff], colB[cx - nbrOff]);
                double dR = RgbDist(colR[cx], colG[cx], colB[cx], colR[cx + nbrOff], colG[cx + nbrOff], colB[cx + nbrOff]);
                double dFull = Math.Min(dL, dR);

                double dtL = RgbDist(topR[cx], topG[cx], topB[cx], topR[cx - nbrOff], topG[cx - nbrOff], topB[cx - nbrOff]);
                double dtR = RgbDist(topR[cx], topG[cx], topB[cx], topR[cx + nbrOff], topG[cx + nbrOff], topB[cx + nbrOff]);
                double dbL = RgbDist(botR[cx], botG[cx], botB[cx], botR[cx - nbrOff], botG[cx - nbrOff], botB[cx - nbrOff]);
                double dbR = RgbDist(botR[cx], botG[cx], botB[cx], botR[cx + nbrOff], botG[cx + nbrOff], botB[cx + nbrOff]);
                double halfMin = Math.Min(Math.Min(dtL, dtR), Math.Min(dbL, dbR));

                // Reject middle-only '<'/'>' arrows and diagonal slashes!
                double verticalFactor = (halfMin < dFull * 0.45 || colStd[cx] > 28.0) ? 0.25 : 1.0;

                // Neighbor symmetry: a real Fish Line sits inside ONE background (Track or Box), not on a wall between 2 surfaces!
                double nbrDiff = RgbDist(colR[cx - nbrOff], colG[cx - nbrOff], colB[cx - nbrOff],
                                         colR[cx + nbrOff], colG[cx + nbrOff], colB[cx + nbrOff]);
                double symFactor = nbrDiff > 48.0 ? 0.45 : 1.0;

                // Measure true continuous vertical span of this candidate column (walking UP and DOWN from band center).
                // Real Fish Target Lines run top-to-bottom across 100% of the bar AND often protrude above/below the bar
                // into the dark track/margin, whereas '<'/'>' arrows & diagonal slashes terminate inside the middle of the bar!
                int xPx = x0 + cx;
                int xL = x0 + cx - nbrOff;
                int xR = x0 + cx + nbrOff;
                int midY = (yTop + yBot) / 2;
                int maxWalk = Math.Max(bandH * 2, 48);
                int upSpan = 0;
                double tipContrast = dFull;

                for (int dy = 0; dy <= maxWalk && midY - dy >= 0; dy++)
                {
                    int ry = midY - dy;
                    int iC = ry * stride + xPx * bpp;
                    int iL = ry * stride + xL * bpp;
                    int iR = ry * stride + xR * bpp;
                    double matchCol = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], colR[cx], colG[cx], colB[cx]);
                    double cL = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], buf[iL + 2], buf[iL + 1], buf[iL]);
                    double cR = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], buf[iR + 2], buf[iR + 1], buf[iR]);
                    double cMin = Math.Min(cL, cR);
                    if (matchCol <= 45.0 && cMin >= 18.0)
                    {
                        upSpan++;
                        if (ry < yTop && cMin > tipContrast) tipContrast = cMin;
                    }
                    else if (dy >= 3) break;
                }

                int downSpan = 0;
                for (int dy = 1; dy <= maxWalk && midY + dy < h; dy++)
                {
                    int ry = midY + dy;
                    int iC = ry * stride + xPx * bpp;
                    int iL = ry * stride + xL * bpp;
                    int iR = ry * stride + xR * bpp;
                    double matchCol = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], colR[cx], colG[cx], colB[cx]);
                    double cL = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], buf[iL + 2], buf[iL + 1], buf[iL]);
                    double cR = RgbDist(buf[iC + 2], buf[iC + 1], buf[iC], buf[iR + 2], buf[iR + 1], buf[iR]);
                    double cMin = Math.Min(cL, cR);
                    if (matchCol <= 45.0 && cMin >= 18.0)
                    {
                        downSpan++;
                        if (ry >= yBot && cMin > tipContrast) tipContrast = cMin;
                    }
                    else if (dy >= 3) break;
                }

                int contSpan = upSpan + downSpan;
                double spanRatio = (double)contSpan / Math.Max(bandH, 1);
                double spanWeight;
                if (spanRatio < 0.72)
                    spanWeight = 0.20; // Partial-height '<'/'>' arrow or diagonal slash!
                else if (spanRatio >= 1.25)
                    spanWeight = 1.0 + Math.Min(2.0, (spanRatio - 1.0) * 1.4); // Full-height protruding Fish Target Line!
                else
                    spanWeight = 1.0;

                double effectiveContrast = spanRatio >= 1.25 ? Math.Max(dFull, tipContrast * 0.85) : dFull;
                double score = effectiveContrast * edgePenalty * verticalFactor * symFactor * spanWeight;
                if (score > bestLineScore)
                {
                    bestLineScore = score;
                    bestLineRaw = effectiveContrast;
                    bestLineCx = cx;
                }
            }

            // Near either screen boundary a full neighbor window may not fit (still exclude hollow/box edges!).
            if (bestLineRaw < 18 && h <= 64)
            {
                for (int i = 3; i < bandW - 3; i++)
                {
                    if (res.IsHollowDualEdge && hollowLeftBorder != null && hollowRightBorder != null &&
                        ((i >= hollowLeftBorder.Item1 - 4 && i <= hollowLeftBorder.Item2 + 4) ||
                         (i >= hollowRightBorder.Item1 - 4 && i <= hollowRightBorder.Item2 + 4)))
                        continue;
                    if (bestBoxRun != null && !res.IsHollowDualEdge && (Math.Abs(i - bestBoxRun.Item1) <= 3 || Math.Abs(i - bestBoxRun.Item2) <= 3))
                        continue;
                    int offset = Math.Min(nbrOff, Math.Min(i, bandW - 1 - i));
                    double contrast = Math.Min(
                        RgbDist(colR[i], colG[i], colB[i], colR[i-offset], colG[i-offset], colB[i-offset]),
                        RgbDist(colR[i], colG[i], colB[i], colR[i+offset], colG[i+offset], colB[i+offset]));
                    if (contrast > bestLineRaw && colStd[i] < 22) { bestLineCx = i; bestLineRaw = contrast; }
                }
            }
            if (bestLineCx >= 0 && bestLineRaw >= 18.0)
            {
                res.HasTargetLine = true;
                res.TargetLineX = x0 + bestLineCx;
                res.TargetLineColor = (colR[bestLineCx] << 16) | (colG[bestLineCx] << 8) | colB[bestLineCx];
            }
            else
            {
                res.TargetLineColor = 0x434B5B;
            }

            // 7. Extract exact unquantized BoxColor1/2/3 for solid bars (excluding TargetLineX ± 6!)
            if (bestBoxRun != null && !res.IsHollowDualEdge)
            {
                var binCounts = new Dictionary<int, int>();
                var binSumR = new Dictionary<int, long>();
                var binSumG = new Dictionary<int, long>();
                var binSumB = new Dictionary<int, long>();

                int skipTgtX = res.HasTargetLine ? res.TargetLineX : -999;
                int yPad = Math.Max(1, bandH / 10);
                int sy0 = yTop + yPad;
                int sy1 = Math.Max(sy0 + 1, yBot - yPad);

                for (int y = sy0; y < sy1; y++)
                {
                    int rowOff = y * stride;
                    for (int x = res.BoxLeftX + 2; x <= res.BoxRightX - 2; x++)
                    {
                        if (Math.Abs(x - skipTgtX) <= 6) continue;
                        int idx = rowOff + x * bpp;
                        byte pb = buf[idx], pg = buf[idx + 1], pr = buf[idx + 2];
                        int key = ((pr / 12) << 16) | ((pg / 12) << 8) | (pb / 12);
                        int cur;
                        if (binCounts.TryGetValue(key, out cur))
                        {
                            binCounts[key] = cur + 1;
                            binSumR[key] += pr; binSumG[key] += pg; binSumB[key] += pb;
                        }
                        else
                        {
                            binCounts[key] = 1;
                            binSumR[key] = pr; binSumG[key] = pg; binSumB[key] = pb;
                        }
                    }
                }

                var picked = new List<int>();
                int totalBoxPx = binCounts.Values.Sum();
                foreach (var kv in binCounts.OrderByDescending(k => k.Value))
                {
                    if (picked.Count > 0 && totalBoxPx > 0 && kv.Value < totalBoxPx * 0.04) break;
                    int cnt = kv.Value;
                    int exactRgb = ((int)(binSumR[kv.Key] / cnt) << 16) | ((int)(binSumG[kv.Key] / cnt) << 8) | (int)(binSumB[kv.Key] / cnt);
                    if (RodProfile.ColorDistance(exactRgb, trackRgb) < 20.0) continue;
                    if (res.HasTargetLine && RodProfile.ColorDistance(exactRgb, res.TargetLineColor) < 20.0) continue;
                    if (picked.All(p => RodProfile.ColorDistance(exactRgb, p) > 22.0))
                    {
                        picked.Add(exactRgb);
                        if (picked.Count >= 3) break;
                    }
                }

                if (picked.Count > 0) res.BoxColor1 = picked[0];
                if (picked.Count > 1) res.BoxColor2 = picked[1];
                if (picked.Count > 2) res.BoxColor3 = picked[2];
                res.RecommendContrastFallback = true;
            }
            else if (bestBoxRun == null)
            {
                res.BoxColor1 = 0xF1F1F1;
                res.BoxColor2 = 0xFFFFFF;
                res.RecommendContrastFallback = true;
            }

            // 8. Smart Auto-Tolerance Calibration (adapts to gradient spread + Target-vs-Box distance!)
            double tgtBoxDist = RodProfile.ColorDistance(res.TargetLineColor, res.BoxColor1);
            if (res.IsHollowDualEdge)
            {
                res.SuggestedBoxTolerance = 24;
                res.SuggestedTargetTolerance = 24;
            }
            else if (tgtBoxDist < 65.0)
            {
                res.SuggestedTargetTolerance = 16;
                res.SuggestedBoxTolerance = 18;
            }
            else
            {
                res.SuggestedTargetTolerance = 20;
                res.SuggestedBoxTolerance = res.BoxColor3 > 0 ? 22 : 18;
            }

            // Keep ArrowColor = 0 by default for newly extracted custom rods (avoids dimmed-bar ArrowFallback collision!)
            res.ArrowColor = 0;
            res.Success = res.HasSliderBox && res.HasTargetLine && res.BoxColor1 != 0;

            // 9. Match extracted color signature against built-in Custom UI catalog
            if (catalog != null && res.Success)
            {
                res.ClosestCatalogMatch = RodCatalog.MatchByBarColors(res.TrackColor, res.BoxColor1, res.TargetLineColor, catalog);
            }

            string barKind = res.IsHollowDualEdge ? "Hollow Dual-Edge" : (res.BoxColor2 > 0 ? "Gradient/Multi-Color" : "Solid");
            res.DiagnosticNote = res.Success
                ? string.Format("{0} bar (~{1:0}% width) · Recommended Tol: Line ±{2}, Bar ±{3}",
                    barKind, res.EstimatedBoxWidthPercent, res.SuggestedTargetTolerance, res.SuggestedBoxTolerance)
                : "Capture the full bar again with the fish line visible.";

            res.Summary = res.Success
                ? string.Format("Extracted ({0}): Bar {1}{2} | Fish Line {3} | Track {4}{5}",
                    barKind,
                    RodProfile.ToHex(res.BoxColor1),
                    res.BoxColor2 > 0 ? " + " + RodProfile.ToHex(res.BoxColor2) : "",
                    res.TargetLineColor > 0 ? RodProfile.ToHex(res.TargetLineColor) : "#000000",
                    res.TrackColor > 0 ? RodProfile.ToHex(res.TrackColor) : "#000000",
                    res.ClosestCatalogMatch != null
                        ? string.Format(" | Match: {0} ({1:0}%)", res.ClosestCatalogMatch.Rod.Name, res.ClosestCatalogMatch.Score * 100.0)
                        : "")
                : "Could not auto-detect bar structure — click the image with Eyedropper to sample manually.";

            return res;
        }

        /// <summary>
        /// Runs the ACTUAL FishingTracker against the loaded screenshot using the user's current Color Lab colors & tolerances,
        /// at BOTH 100% normal brightness AND simulated 45% dimmed bar brightness!
        /// </summary>
        private static bool Agrees(TrackingFrameResult f, BarAnalysisResult a, MacroConfig cfg)
        {
            if (a == null || !a.Success || !FishingTracker.IsUsable(f, cfg)) return false;
            double tolerance = Math.Max(4, a.ImageWidth * 0.009);
            return Math.Abs(f.TargetLineX - a.TargetLineX) <= tolerance &&
                Math.Abs(f.BoxCenterX - (a.BoxLeftX + a.BoxRightX) * 0.5) <= tolerance &&
                Math.Abs(f.BoxLengthPx - (a.BoxRightX - a.BoxLeftX + 1)) <= tolerance * 2;
        }

        public static LabTrackerTestResult TestWithLiveTracker(Bitmap source, BarAnalysisResult analysis, RodProfile draftRod)
        {
            return TestWithLiveTracker(source, analysis, draftRod, null);
        }

        // Even frames nominate palettes. Odd frames independently check their geometry.
        public static BurstCalibration SelectBurst(IList<Bitmap> frames, IReadOnlyList<RodProfile> catalog, MacroConfig cfg)
        {
            var best = new BurstCalibration();
            if (frames == null || frames.Count < 5 || frames.Any(b => b == null ||
                b.Width != frames[0].Width || b.Height != frames[0].Height)) return best;
            cfg = cfg ?? new MacroConfig();
            var refs = frames.Select(b => Analyze(b, catalog)).ToArray();
            var tried = new HashSet<string>();
            double bestScore = double.NegativeInfinity;
            for (int i = 0; i < frames.Count; i += 2)
            {
                var a = refs[i];
                if (!a.Success) continue;
                var candidate = new RodProfile
                {
                    Name = "Burst", HasCustomUi = true, TrackColor = a.TrackColor, TargetLineColor = a.TargetLineColor,
                    BoxColor1 = a.BoxColor1, BoxColor2 = a.BoxColor2, BoxColor3 = a.BoxColor3,
                    TargetLineTolerance = a.SuggestedTargetTolerance, BoxColorTolerance = a.SuggestedBoxTolerance,
                    UseContrastFallback = a.RecommendContrastFallback, AdaptiveDimming = true
                };
                var variants = new List<RodProfile> { candidate };
                if (!FishingTracker.UsesOnirifalxPalette(candidate))
                {
                    foreach (int offset in new[] { -6, 6 })
                    {
                        var copy = candidate.Clone();
                        copy.TargetLineTolerance = Math.Max(4, copy.TargetLineTolerance + offset);
                        copy.BoxColorTolerance = Math.Max(4, copy.BoxColorTolerance + offset);
                        variants.Add(copy);
                    }
                    if (a.ClosestCatalogMatch != null && a.ClosestCatalogMatch.Score >= 0.65)
                        variants.Add(a.ClosestCatalogMatch.Rod.Clone());
                }
                foreach (var rod in variants)
                {
                    rod.ArrowColor = 0;
                    rod.AdaptiveDimming = true;
                    rod.HasCustomUi = !string.Equals(rod.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase);
                    string key = string.Join("/", rod.TrackColor, rod.TargetLineColor, rod.BoxColor1, rod.BoxColor2,
                        rod.BoxColor3, rod.TargetLineTolerance, rod.BoxColorTolerance, rod.UseContrastFallback);
                    if (tried.Contains(key)) continue;
                    var test = TestWithLiveTracker(frames[i], a, rod, cfg);
                    if (!test.PassedNormal) continue;
                    if (test.PassedDimmed) tried.Add(key);
                    var tracker = new FishingTracker();
                    int agree = 0;
                    double error = 0, movement = 0;
                    TrackingFrameResult first = null;
                    for (int j = 1; j < frames.Count; j += 2)
                    {
                        var f = tracker.AnalyzeFishFrame(frames[j], rod, false, 1 + j * 0.04,
                            j > 1, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                        if (!Agrees(f, refs[j], cfg) || Math.Abs(f.BoxLengthPx - test.NormalFrame.BoxLengthPx) >
                            Math.Max(8, test.NormalFrame.BoxLengthPx * 0.1)) continue;
                        if (first == null) first = f;
                        movement = Math.Max(movement, Math.Max(Math.Abs(f.TargetLineX - first.TargetLineX),
                            Math.Abs(f.BoxCenterX - first.BoxCenterX)));
                        error += Math.Abs(f.TargetLineX - refs[j].TargetLineX) +
                            Math.Abs(f.BoxCenterX - (refs[j].BoxLeftX + refs[j].BoxRightX) * 0.5);
                        agree++;
                    }
                    int count = frames.Count / 2;
                    int minAgree = Math.Min(3, count);
                    bool verified = count >= 2 && agree >= minAgree && agree >= count * 0.8 && movement >= 3;
                    double score = (verified ? 10000 : 0) + agree * 100 + (test.PassedDimmed ? 20 : 0)
                        - error - (rod.TargetLineTolerance + rod.BoxColorTolerance) * 0.01;
                    if (score <= bestScore) continue;
                    bestScore = score;
                    best = new BurstCalibration { Profile = rod, SourceIndex = i, Matches = agree,
                        Samples = count, Verified = verified };
                }
            }
            return best;
        }

        public static LabTrackerTestResult TestWithLiveTracker(Bitmap source, BarAnalysisResult analysis, RodProfile draftRod, MacroConfig settings)
        {
            var res = new LabTrackerTestResult();
            if (source == null || draftRod == null || source.Width < 30 || source.Height < 10)
            {
                res.Summary = "Load a bar screenshot to test live tracking.";
                return res;
            }

            int yTop = (analysis != null && analysis.BandBottomY > analysis.BandTopY)
                ? Math.Max(0, analysis.BandTopY - 3)
                : Math.Max(0, (int)(source.Height * 0.25));
            int yBot = (analysis != null && analysis.BandBottomY > analysis.BandTopY)
                ? Math.Min(source.Height, analysis.BandBottomY + 3)
                : Math.Min(source.Height, (int)(source.Height * 0.75));
            int bh = Math.Max(10, yBot - yTop);
            if (yTop + bh > source.Height) yTop = Math.Max(0, source.Height - bh);

            if (source.Height <= 64) { yTop = 0; bh = source.Height; }
            var cfg = settings ?? new MacroConfig();

            using (var strip = new Bitmap(source.Width, bh, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(strip))
                    g.DrawImage(source, new Rectangle(0, 0, source.Width, bh), new Rectangle(0, yTop, source.Width, bh), GraphicsUnit.Pixel);

                var tracker = new FishingTracker();
                var cold = tracker.AnalyzeFishFrame(strip, draftRod, false, 1, false, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                res.NormalFrame = tracker.AnalyzeFishFrame(strip, draftRod, false, 1.02, true, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                if (analysis != null && analysis.Success)
                {
                    res.PassedNormal = Agrees(cold, analysis, cfg) && Agrees(res.NormalFrame, analysis, cfg);
                }
                else
                {
                    // Allow manual eyedropper recovery even when automatic BarImageAnalyzer.Analyze failed
                    double tol = Math.Max(6, source.Width * 0.015);
                    res.PassedNormal = FishingTracker.IsUsable(cold, cfg) && FishingTracker.IsUsable(res.NormalFrame, cfg) &&
                        Math.Abs(cold.TargetLineX - res.NormalFrame.TargetLineX) <= tol &&
                        Math.Abs(cold.BoxCenterX - res.NormalFrame.BoxCenterX) <= tol;
                }
                int preserveLineX = (res.NormalFrame != null && res.NormalFrame.TargetFound)
                    ? (int)Math.Round(res.NormalFrame.TargetLineX)
                    : (analysis != null && analysis.HasTargetLine ? analysis.TargetLineX : -999);
                using (var dimmed = CreateDimmedBarSimulation(strip, draftRod.TrackColor, preserveLineX, 0.45, analysis))
                {
                    res.DimmedFrame = tracker.AnalyzeFishFrame(dimmed, draftRod, false, 1.04, true, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                    if (analysis != null && analysis.Success)
                        res.PassedDimmed = Agrees(res.DimmedFrame, analysis, cfg);
                    else if (res.PassedNormal && FishingTracker.IsUsable(res.DimmedFrame, cfg))
                    {
                        double tol = Math.Max(8, source.Width * 0.02);
                        res.PassedDimmed = Math.Abs(res.DimmedFrame.TargetLineX - res.NormalFrame.TargetLineX) <= tol &&
                            Math.Abs(res.DimmedFrame.BoxCenterX - res.NormalFrame.BoxCenterX) <= tol;
                    }
                }
            }

            if (res.PassedNormal)
            {
                res.Summary = string.Format("Single frame · Bar {0:0}px · Dim 45% {1} · Use Burst to verify motion",
                    res.NormalFrame.BoxLengthPx, res.PassedDimmed ? "OK" : "uncertain");
            }
            else if (res.NormalFrame != null && res.NormalFrame.BoxFound && !res.NormalFrame.TargetFound)
            {
                res.Summary = "⚠ Bar locked, but Fish Line missed — click the Fish Line on the image or raise Line Tol.";
            }
            else if (res.NormalFrame != null && !res.NormalFrame.BoxFound && res.NormalFrame.TargetFound)
            {
                res.Summary = "⚠ Fish Line locked, but Control Bar missed — click the Control Bar on the image or raise Bar Tol.";
            }
            else
            {
                res.Summary = "Positions uncertain. Capture the full track with the line visible.";
            }

            return res;
        }

        public static Bitmap CreateDimmedBarSimulation(Bitmap src, int trackRgb, int preserveTargetX, double dimFactor, BarAnalysisResult area = null)
        {
            byte[] buf;
            int stride, bpp;
            var dst = new Bitmap(src.Width, src.Height, PixelFormat.Format24bppRgb);
            if (!FishingTracker.CopyBitmapBytes(src, out buf, out stride, out bpp))
            {
                using (var g = Graphics.FromImage(dst)) g.DrawImage(src, 0, 0);
                return dst;
            }

            byte kr, kg, kb;
            RodProfile.SplitRgb(trackRgb, out kr, out kg, out kb);
            var outBuf = new byte[stride * src.Height];
            Array.Copy(buf, outBuf, Math.Min(buf.Length, outBuf.Length));

            for (int y = 0; y < src.Height; y++)
            {
                int rowOff = y * stride;
                for (int x = 0; x < src.Width; x++)
                {
                    if (area != null && area.HasSliderBox && (x < area.BoxLeftX || x > area.BoxRightX)) continue;
                    if (preserveTargetX >= 0 && Math.Abs(x - preserveTargetX) <= 5) continue;
                    int idx = rowOff + x * bpp;
                    byte pb = buf[idx], pg = buf[idx + 1], pr = buf[idx + 2];
                    int dr = pr - kr, dg = pg - kg, db = pb - kb;
                    if (dr * dr + dg * dg + db * db > 32 * 32)
                    {
                        outBuf[idx] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(pb * dimFactor)));
                        outBuf[idx + 1] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(pg * dimFactor)));
                        outBuf[idx + 2] = (byte)Math.Max(0, Math.Min(255, (int)Math.Round(pr * dimFactor)));
                    }
                }
            }

            var rect = new Rectangle(0, 0, dst.Width, dst.Height);
            BitmapData data = dst.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int dstStride = Math.Abs(data.Stride);
                for (int y = 0; y < dst.Height; y++)
                {
                    int srcOff = y * stride;
                    IntPtr dstRow = IntPtr.Add(data.Scan0, y * dstStride);
                    if (bpp == 3)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(outBuf, srcOff, dstRow, dst.Width * 3);
                    }
                    else
                    {
                        var line = new byte[dst.Width * 3];
                        for (int x = 0; x < dst.Width; x++)
                        {
                            line[x * 3] = outBuf[srcOff + x * bpp];
                            line[x * 3 + 1] = outBuf[srcOff + x * bpp + 1];
                            line[x * 3 + 2] = outBuf[srcOff + x * bpp + 2];
                        }
                        System.Runtime.InteropServices.Marshal.Copy(line, 0, dstRow, line.Length);
                    }
                }
            }
            finally
            {
                dst.UnlockBits(data);
            }
            return dst;
        }

        public static int SamplePixelRgb(Bitmap bmp, int x, int y)
        {
            if (bmp == null) return 0;
            int cx = Math.Max(0, Math.Min(bmp.Width - 1, x));
            int cy = Math.Max(0, Math.Min(bmp.Height - 1, y));
            var c = bmp.GetPixel(cx, cy);
            return (c.R << 16) | (c.G << 8) | c.B;
        }

        public static Bitmap RenderAnnotatedPreview(Bitmap source, BarAnalysisResult analysis,
            LabTrackerTestResult liveTest, bool showDimmedSimulation, int overrideTrackColor = -1)
        {
            if (source == null) return null;
            var copy = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(copy))
            {
                if (showDimmedSimulation && analysis != null)
                {
                    int preserveX = (liveTest != null && liveTest.NormalFrame != null && liveTest.NormalFrame.TargetFound)
                        ? (int)Math.Round(liveTest.NormalFrame.TargetLineX)
                        : (analysis.HasTargetLine ? analysis.TargetLineX : -999);
                    int trackRgb = overrideTrackColor >= 0 ? overrideTrackColor : analysis.TrackColor;
                    using (var dimFull = CreateDimmedBarSimulation(source, trackRgb, preserveX, 0.45, analysis))
                        g.DrawImage(dimFull, 0, 0, source.Width, source.Height);
                }
                else
                {
                    g.DrawImage(source, 0, 0, source.Width, source.Height);
                }

                int bandTop = analysis != null ? analysis.BandTopY : Math.Max(0, source.Height / 4);
                int bandH = analysis != null ? Math.Max(8, analysis.BandBottomY - analysis.BandTopY) : Math.Max(8, source.Height / 2);

                using (var trackPen = new Pen(Color.FromArgb(170, 56, 189, 248), 1.5f))
                {
                    trackPen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    g.DrawRectangle(trackPen, 2, bandTop, Math.Max(4, source.Width - 5), bandH);
                }

                // Prefer REAL FishingTracker live test results when available; fall back to static analysis
                TrackingFrameResult tf = liveTest != null
                    ? (showDimmedSimulation ? liveTest.DimmedFrame : liveTest.NormalFrame)
                    : null;

                bool drawBox = tf != null ? tf.BoxFound : (analysis != null && analysis.HasSliderBox);
                float bxL = tf != null ? (float)tf.BoxLeftX : (analysis != null ? analysis.BoxLeftX : 0);
                float bxR = tf != null ? (float)tf.BoxRightX : (analysis != null ? analysis.BoxRightX : 0);
                bool drawTgt = tf != null ? tf.TargetFound : (analysis != null && analysis.HasTargetLine);
                float tgtX = tf != null ? (float)tf.TargetLineX : (analysis != null ? analysis.TargetLineX : 0);

                if (drawBox && bxR > bxL + 4)
                {
                    using (var boxFill = new SolidBrush(Color.FromArgb(46, 34, 197, 94)))
                    using (var boxPen = new Pen(Color.FromArgb(235, 34, 197, 94), 2.2f))
                    {
                        g.FillRectangle(boxFill, bxL, bandTop, bxR - bxL, bandH);
                        g.DrawRectangle(boxPen, bxL, bandTop, bxR - bxL, bandH);
                    }
                }

                if (drawTgt)
                {
                    using (var linePen = new Pen(Color.FromArgb(245, 239, 68, 68), 2.5f))
                    using (var markerBrush = new SolidBrush(Color.FromArgb(245, 239, 68, 68)))
                    {
                        float y0 = Math.Max(0, bandTop - 7);
                        float y1 = Math.Min(source.Height - 1, bandTop + bandH + 7);
                        g.DrawLine(linePen, tgtX, y0, tgtX, y1);
                        // Crisp top triangle target indicator
                        PointF[] tri =
                        {
                            new PointF(tgtX, Math.Min(source.Height - 2, y0 + 6)),
                            new PointF(tgtX - 5, Math.Max(0, y0)),
                            new PointF(tgtX + 5, Math.Max(0, y0))
                        };
                        g.FillPolygon(markerBrush, tri);
                    }
                }
            }
            return copy;
        }

        private static double RgbDist(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        {
            int dr = r1 - r2, dg = g1 - g2, db = b1 - b2;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }
    }
}
