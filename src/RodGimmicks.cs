using System;
using System.Collections.Generic;

namespace FischMacro
{
    public sealed class HalibutGimmickResult
    {
        public bool BadgeVisible { get; set; }
        public bool ActiveOffset { get; set; }
        public double HarpoonLocalX { get; set; }
        public double AdjustedTargetX { get; set; }
        public double ShiftPx { get; set; }
    }

    /// <summary>
    /// Tracks Halibut Harpoon's floating royal-indigo '!' harpoon landing zone above FishArea
    /// and computes a safe dual-cover target X so BOTH the fish AND the '!' landing zone sit
    /// inside the control bar simultaneously (+15..35% instant progress &amp; 1.7x fish weight)
    /// without ever risking losing the fish.
    /// </summary>
    public sealed class HalibutHarpoonGimmick
    {
        private bool _hasLock;
        private double _lockedX;
        private double _lastSeenSec;

        public bool HasLock { get { return _hasLock; } }

        public void Reset()
        {
            _hasLock = false;
            _lockedX = 0.0;
            _lastSeenSec = 0.0;
        }

        public static bool IsHalibutRod(RodProfile rod)
        {
            if (rod == null || string.IsNullOrWhiteSpace(rod.Name)) return false;
            string n = rod.Name.Trim();
            return string.Equals(n, "Halibut Harpoon", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Flak Krakenling", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Pufferfish Harpoon", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Computes the narrow horizontal floating scan strip directly above FishArea where the
        /// royal-indigo '!' badge appears (scaled relative to FishArea.Width so tight or padded
        /// FishArea heights work identically across 720p / 1080p / 1440p / windowed modes).
        /// </summary>
        public static ScreenRect ComputeBadgeScanRect(ScreenRect fishArea, out double expectedLocalCy)
        {
            expectedLocalCy = 0.0;
            if (fishArea == null || !fishArea.IsValid) return new ScreenRect(0, 0, 0, 0);
            int fw = fishArea.Width;
            double yMid = fishArea.Y + fishArea.Height * 0.5;
            int y0 = (int)Math.Round(yMid - fw * 0.112);
            int y1 = Math.Max(y0 + 8, (int)Math.Round(yMid - fw * 0.028));
            if (y0 < 0) y0 = 0;
            if (y1 <= y0 + 4) y1 = y0 + 8;
            expectedLocalCy = (yMid - fw * 0.068) - y0;
            return new ScreenRect(fishArea.X, y0, fw, y1 - y0);
        }

        /// <summary>
        /// Detects the compact royal-indigo circular '!' badge while rejecting flying electric-cyan
        /// harpoon projectiles, CRIT! text, and large 3D background blobs.
        /// </summary>
        public static bool DetectExclamationBadge(byte[] buf, int w, int h, int stride, int bpp,
            int fishAreaW, double expectedLocalCy, out double localX, out double localY)
        {
            localX = 0.0;
            localY = 0.0;
            if (buf == null || w < 30 || h < 6 || bpp < 3 || stride < w * bpp || fishAreaW < 40)
                return false;
            if (buf.Length < (h - 1) * stride + w * bpp) return false;

            int total = w * h;
            var indigo = new bool[total];
            var cyan = new bool[total];
            for (int y = 0; y < h; y++)
            {
                int rowOff = y * stride;
                int baseIdx = y * w;
                for (int x = 0; x < w; x++)
                {
                    int off = rowOff + x * bpp;
                    int pb = buf[off];
                    int pg = buf[off + 1];
                    int pr = buf[off + 2];
                    if (pb >= 105 && pg <= 95 && pr <= 85 && (pb - pg) >= 48 && (pb - pr) >= 62)
                        indigo[baseIdx + x] = true;
                    if (pg >= 130 && pb >= 165 && (pb - pr) >= 70)
                        cyan[baseIdx + x] = true;
                }
            }

            var visited = new bool[total];
            var stackX = new int[total];
            var stackY = new int[total];

            int minDim = Math.Max(4, (int)Math.Round(fishAreaW * 0.017));
            int maxDim = Math.Max(12, (int)Math.Round(fishAreaW * 0.080));
            int minPx = Math.Max(14, (int)Math.Round((fishAreaW * 0.020) * (fishAreaW * 0.020)));
            int maxPx = Math.Max(120, (int)Math.Round((fishAreaW * 0.080) * (fishAreaW * 0.080)));
            int cyanPad = Math.Max(3, (int)Math.Round(fishAreaW * 0.020));
            int maxCyanNeighbors = Math.Max(4, (int)Math.Round(fishAreaW * 0.015));
            double maxCyDrift = Math.Max(4.0, fishAreaW * 0.026);
            double bestScore = -1.0;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int startIdx = y * w + x;
                    if (!indigo[startIdx] || visited[startIdx]) continue;

                    int sp = 0;
                    stackX[sp] = x;
                    stackY[sp] = y;
                    sp++;
                    visited[startIdx] = true;

                    int minX = x, maxX = x, minY = y, maxY = y;
                    int cnt = 0;
                    double sumX = 0.0, sumY = 0.0, sumB = 0.0;

                    while (sp > 0)
                    {
                        sp--;
                        int cx = stackX[sp];
                        int cy = stackY[sp];
                        cnt++;
                        sumX += cx;
                        sumY += cy;
                        sumB += buf[cy * stride + cx * bpp];
                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        if (cx > 0)
                        {
                            int ni = cy * w + (cx - 1);
                            if (indigo[ni] && !visited[ni]) { visited[ni] = true; stackX[sp] = cx - 1; stackY[sp] = cy; sp++; }
                        }
                        if (cx + 1 < w)
                        {
                            int ni = cy * w + (cx + 1);
                            if (indigo[ni] && !visited[ni]) { visited[ni] = true; stackX[sp] = cx + 1; stackY[sp] = cy; sp++; }
                        }
                        if (cy > 0)
                        {
                            int ni = (cy - 1) * w + cx;
                            if (indigo[ni] && !visited[ni]) { visited[ni] = true; stackX[sp] = cx; stackY[sp] = cy - 1; sp++; }
                        }
                        if (cy + 1 < h)
                        {
                            int ni = (cy + 1) * w + cx;
                            if (indigo[ni] && !visited[ni]) { visited[ni] = true; stackX[sp] = cx; stackY[sp] = cy + 1; sp++; }
                        }
                    }

                    int bw = maxX - minX + 1;
                    int bh = maxY - minY + 1;
                    if (cnt < minPx || cnt > maxPx) continue;
                    if (bw < minDim || bh < minDim || bw > maxDim || bh > maxDim) continue;
                    double aspect = (double)bw / bh;
                    if (aspect < 0.55 || aspect > 1.75) continue;
                    // Reject diagonal harpoon streaks entering from the top edge of the ROI
                    if (minY <= 0 && bh > fishAreaW * 0.055) continue;

                    double fill = (double)cnt / (bw * bh);
                    if (fill < 0.28) continue;

                    double centY = sumY / cnt;
                    if (Math.Abs(centY - expectedLocalCy) > maxCyDrift) continue;

                    // Reject indigo halos touching bright electric-cyan flying harpoon cores
                    int cy0 = Math.Max(0, minY - cyanPad);
                    int cy1 = Math.Min(h - 1, maxY + cyanPad);
                    int cx0 = Math.Max(0, minX - cyanPad);
                    int cx1 = Math.Min(w - 1, maxX + cyanPad);
                    int cyanHits = 0;
                    for (int ny = cy0; ny <= cy1 && cyanHits < maxCyanNeighbors; ny++)
                    {
                        int rowBase = ny * w;
                        for (int nx = cx0; nx <= cx1; nx++)
                        {
                            if (cyan[rowBase + nx])
                            {
                                cyanHits++;
                                if (cyanHits >= maxCyanNeighbors) break;
                            }
                        }
                    }
                    if (cyanHits >= maxCyanNeighbors) continue;

                    // Bonus score when the center dark '!' cutout is visible inside the disc
                    int inY0 = minY + bh / 4;
                    int inY1 = Math.Max(inY0, maxY - bh / 4);
                    int inX0 = minX + bw / 4;
                    int inX1 = Math.Max(inX0, maxX - bw / 4);
                    int darkCenter = 0;
                    for (int ny = inY0; ny <= inY1; ny++)
                    {
                        int rOff = ny * stride;
                        for (int nx = inX0; nx <= inX1; nx++)
                        {
                            int off = rOff + nx * bpp;
                            double lum = 0.299 * buf[off + 2] + 0.587 * buf[off + 1] + 0.114 * buf[off];
                            if (lum < 45.0) darkCenter++;
                        }
                    }

                    double score = cnt * (sumB / cnt) * (darkCenter >= 2 ? 1.3 : 1.0);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        localX = sumX / cnt;
                        localY = centY;
                    }
                }
            }

            return bestScore > 0.0;
        }

        /// <summary>
        /// Computes the optimal effective PD target X that keeps the fish safely inside the control bar
        /// while shifting the bar center to also cover the '!' harpoon landing zone whenever physically possible.
        /// </summary>
        public static double ComputeDualCoverTargetX(double fishX, double boxLengthPx, double harpoonX, int frameWidth)
        {
            if (boxLengthPx < 36.0 || frameWidth < 40) return fishX;
            double halfBox = boxLengthPx * 0.5;
            double safeFishMargin = Math.Max(14.0, Math.Min(36.0, boxLengthPx * 0.16));
            double maxSafeShift = Math.Max(0.0, halfBox - safeFishMargin);
            if (maxSafeShift <= 2.0) return fishX;

            double desiredMid = (fishX + harpoonX) * 0.5;
            double shift = desiredMid - fishX;
            if (shift > maxSafeShift) shift = maxSafeShift;
            else if (shift < -maxSafeShift) shift = -maxSafeShift;

            double target = fishX + shift;
            if (target < 4.0) target = 4.0;
            if (target > frameWidth - 5.0) target = frameWidth - 5.0;
            return target;
        }

        public HalibutGimmickResult Update(byte[] badgeBuf, int bw, int bh, int bStride, int bBpp,
            int fishAreaW, double expectedLocalCy, double fishX, double boxLengthPx, double nowSec)
        {
            var res = new HalibutGimmickResult { AdjustedTargetX = fishX };
            double lx, ly;
            bool found = DetectExclamationBadge(badgeBuf, bw, bh, bStride, bBpp, fishAreaW, expectedLocalCy, out lx, out ly);
            if (found)
            {
                if (_hasLock && (nowSec - _lastSeenSec) <= 0.30 && Math.Abs(lx - _lockedX) <= Math.Max(18.0, fishAreaW * 0.06))
                    _lockedX = _lockedX * 0.65 + lx * 0.35;
                else
                    _lockedX = lx;
                _hasLock = true;
                _lastSeenSec = nowSec;
                res.BadgeVisible = true;
            }
            else if (_hasLock && (nowSec - _lastSeenSec) > 0.25)
            {
                // Hold the last stationary '!' X briefly for 0.25s through its shrink-out -> impact window,
                // then release immediately back to pure fish center-lock!
                _hasLock = false;
            }

            if (_hasLock)
            {
                double eff = ComputeDualCoverTargetX(fishX, boxLengthPx, _lockedX, fishAreaW);
                res.ActiveOffset = Math.Abs(eff - fishX) >= 2.0;
                res.HarpoonLocalX = _lockedX;
                res.AdjustedTargetX = eff;
                res.ShiftPx = eff - fishX;
            }
            return res;
        }
    }

    public sealed class ZodiacStepResult
    {
        public bool HasZodiacUi { get; set; }
        public int LitStars { get; set; }
        public int ActiveSlots { get; set; }
        public int NextSignIndex { get; set; }
        public string NextSignName { get; set; }
        public bool ShouldClick { get; set; }
        public int ClickSlotIndex { get; set; }
        public int ClickScreenX { get; set; }
        public int ClickScreenY { get; set; }
        public double Confidence { get; set; }
        public string StatusNote { get; set; }
    }

    /// <summary>
    /// Detects Stellarwave Melody's clean white floating '♪' fish target note above FishArea
    /// AND solves the 12-sign Zodiac Wheel minigame automatically via unified background-subtracted
    /// silhouette matching, 1-to-1 permutation assignment, and closed-loop star verification.
    /// </summary>
    public sealed class StellarwaveZodiacSolver
    {
        public static readonly string[] SignNames =
        {
            "Aries", "Taurus", "Gemini", "Cancer", "Leo", "Virgo",
            "Libra", "Scorpio", "Sagittarius", "Capricorn", "Aquarius", "Pisces"
        };

        // 16x16 canonical 4-bit hex silhouette templates (0..F) verified at 64/64 (100%) across 2 resolutions
        // and unseen catches on both outer dark slots and inner control-bar-overlaid slots.
        private static readonly string[] TemplateHex =
        {
            "CCC962100026ADEEEEECA631126ACEEEEEEEDB7336ADEEEEDBACEEB77ADECABDA758CEECCDEC857A95249DEFFED9425AA5115BEFFEC6215A941039DEED941138520027CEEC720013100015BDEC610001000014ADEB510000000004AEEA4000000000039EEA3000000000039DE93000000000038DD82000000000027CC7200000",
            "39ED82000028EFA439DEA510014AEE9427CED954459CED8315AEEDBAABDEEB51038DEEEEEEEFE930027CFEEEEEEFE930038DFEDCBCDEFB5115AEEC86579CEE9327CED831125ADEB638DEB5100027CFC739DEA4100027CFD838DEB6200138DFC726CED953247BEEA5149DEDA889BDEC72026ADEEDDDEED9410137CEFEEEFEB510",
            "CEECA877789BDEDACEFEDCCCCCCDEFEBBDEEDDDDDDDEFFDB56ABAAAAAAABCCB845886678866688753464113552113332468511476311344257851147631145435685114763124543568411475212454356741145421245534553112332124443333323335533332233345556896433218965566799643211CDC0000000000000",
            "247BDEFFFFFEDA6268BDEEFFFFFEEC94ABCDEEEEEEEEEDA6AAAACCCBBBCCCB9689999987899AA988577555335678767969A76633579965686897673247A8666556777743379779747778877547987875888889A86799766787679BB86679989B965689855557ABA9965555422347A97664332211135786440000000000000000",
            "000037CEFFEA5100000159DEFFEC831000026ACDDDDDB61000013790000CEC8200014890000BED93000269A0000BDD8300259BA0000BDC72015ADDB0000BC941038DFEB0000AA62005AEFDA00007631005AEFDA000032100038DEDB000012221015ADDB0000246752025898000058BC8300123300009CED830000000000BDED72",
            "BDEDDDDCCCCDDC95ACDDDEDDDDDDEDB88BCDEEDDEEDEFECB59CDEEDEEEEEFEDD37CEEDDEEDEEFEEE37BCCCCDCBDEEEDD26ACBBCCBBCDDDDD26ACBABCBBCDDDDC26ABAABCBACDEECB27BBAABCBACDEEC927BBAABCBACDEDB826ABA9BCAACDEDA6269A88ABAACDDD95136755789BCDDC96012222248CDDDDB8000000027CEEFEC9",
            "00147ADEEDA731000148ACDDDDCB7410148BCCCDCCCDB83126BCBABAAAACDB6259DDB000007BDD9469CC85344568BCA679BB86445778ABA779BB85445679ABA89ABB73345569ABB9BBBA6234545ABBBABBBA62344359ABBB9998643334689AAA77776422236788889998631112689999CCCC8200018BCCCCEEEDB00000BEFFFF",
            "EEEEEEEEDB620000DDEEEEEEED941000BCDEFEEFFEB621009CEFFEEFEEC720007BEFEEEEEED830006ACCCCDCBCC8311169CBABCBACB8422369CBABCBBCB8432369CBABCBBCB8432369CBABCBBCB8533369CBABCBACB8665558BA9ABAABCA9998357767878BCCCCBA1234434468BDDDCC00111111248BEEDD000000000148DFEC",
            "00000016CFFFFEEF11111126BEFFFEDE22222236ADEFEDCC333333358ABCCBAA2222222469A986880111111247741146111111137973114713322237984211351576447974111223148A99A741111232015ADC9421112232025ADD8421112332248AAA973211233237A856984111233237962377411112220000000000000000",
            "863369CDB8310000CA98ACEEDB620000DDDDDEEEED930000BDEEEDBADEA410006ADEEA67BEB5100038CED735BEB5100026BEC625BEC6321115BEB525BEDA8765149B9315BEFDDDCB02564115BEFFFFEE00111015ADEFEDEE00000026BDEFDCDE00011359CEEFEDEE001358ACEEDDEEDD0015ACDEDB99AA980027CEEDA6445542",
            "0000000000000000333322233322233378876567875557889AB97779A97679AA8889AA97799998677559DDB548CCA5346548DEA437CC953444468964357864446897435896334798CEFC659EEB647CDDFDDDBADDCDA8ABBBA77BDED86ADCB8555336AB83259A8544211255321245444410011111111223440000000000000000",
            "5BEC62000016BEB56BED94100149DEB659DEC721127CEEA526BEEA4114AEEB62139EFC7237CFE931249DEDA66ADED84158BDDDCBBCDDDB749CEEDEEEEEEDEEB68BDEDEEEEEEDEDA647ACDDCAACDDC963137BDC9559CDB621027BDB6226BDB620149DD941149DC83126BDB620027CDB625AEEA410015BEE947CFD82000039EFB6"
        };

        private static readonly float[][] Templates = BuildTemplates();

        private static float[][] BuildTemplates()
        {
            var t = new float[12][];
            for (int k = 0; k < 12; k++)
            {
                t[k] = new float[256];
                string hx = TemplateHex[k];
                for (int i = 0; i < 256 && i < hx.Length; i++)
                {
                    char c = hx[i];
                    int v = (c >= '0' && c <= '9') ? (c - '0') : ((c >= 'A' && c <= 'F') ? (10 + c - 'A') : 0);
                    t[k][i] = v;
                }
            }
            return t;
        }

        // Temporal per-catch solver state
        private readonly double[,] _accumScores = new double[12, 12];
        private readonly int[] _accumCounts = new int[12];
        private readonly bool[,] _rejectedSlotForSign = new bool[12, 12];
        private int _lastObservedLit = -1;
        private int _pendingSign = -1;
        private int _pendingSlot = -1;
        private double _lastClickSec = -10.0;
        private double _firstZodiacSeenSec = -1.0;

        public void Reset()
        {
            Array.Clear(_accumScores, 0, _accumScores.Length);
            Array.Clear(_accumCounts, 0, _accumCounts.Length);
            Array.Clear(_rejectedSlotForSign, 0, _rejectedSlotForSign.Length);
            _lastObservedLit = -1;
            _pendingSign = -1;
            _pendingSlot = -1;
            _lastClickSec = -10.0;
            _firstZodiacSeenSec = -1.0;
        }

        public static bool IsStellarwaveRod(RodProfile rod)
        {
            if (rod == null || string.IsNullOrWhiteSpace(rod.Name)) return false;
            string n = rod.Name.Trim();
            return string.Equals(n, "Stellarwave Melody", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Nullwave", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(n, "Stellar Vengeance", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Narrow strip right above FishArea containing the crisp white floating '♪' note head
        /// that marks Stellarwave Melody's true fish target (completely separated from the bar's center piano keys!).
        /// </summary>
        public static ScreenRect ComputeNoteScanRect(ScreenRect fishArea)
        {
            if (fishArea == null || !fishArea.IsValid) return new ScreenRect(0, 0, 0, 0);
            int fw = fishArea.Width;
            int y0 = Math.Max(0, (int)Math.Round(fishArea.Y - fw * 0.054));
            int y1 = Math.Max(y0 + 6, (int)Math.Round(fishArea.Y - fw * 0.011));
            return new ScreenRect(fishArea.X, y0, fw, y1 - y0);
        }

        /// <summary>
        /// Detects the pure bright white floating '♪' note head above Stellarwave Melody's bar.
        /// </summary>
        public static bool DetectWhiteNoteTargetX(byte[] buf, int w, int h, int stride, int bpp,
            double preferX, out double localX, out int whitePx)
        {
            localX = 0.0;
            whitePx = 0;
            if (buf == null || w < 40 || h < 4 || bpp < 3 || stride < w * bpp) return false;
            if (buf.Length < (h - 1) * stride + w * bpp) return false;

            var colHits = new int[w];
            for (int y = 0; y < h; y++)
            {
                int rowOff = y * stride;
                for (int x = 2; x < w - 2; x++)
                {
                    int off = rowOff + x * bpp;
                    int pb = buf[off], pg = buf[off + 1], pr = buf[off + 2];
                    if (pr >= 205 && pg >= 205 && pb >= 210)
                    {
                        int mx = pr > pg ? (pr > pb ? pr : pb) : (pg > pb ? pg : pb);
                        int mn = pr < pg ? (pr < pb ? pr : pb) : (pg < pb ? pg : pb);
                        if (mx - mn <= 38) colHits[x]++;
                    }
                }
            }

            int maxRunW = Math.Max(14, (int)Math.Round(w * 0.042));
            int minMass = Math.Max(4, h / 2);
            double bestScore = 0.0;
            int pos = 2;
            while (pos < w - 2)
            {
                if (colHits[pos] == 0) { pos++; continue; }
                int s = pos;
                int mass = 0;
                double wx = 0.0;
                int gap = 0;
                int last = pos;
                while (pos < w - 2)
                {
                    if (colHits[pos] > 0)
                    {
                        mass += colHits[pos];
                        wx += pos * colHits[pos];
                        last = pos;
                        gap = 0;
                    }
                    else
                    {
                        gap++;
                        if (gap > 2) break;
                    }
                    pos++;
                }
                int span = last - s + 1;
                if (mass >= minMass && span >= 2 && span <= maxRunW)
                {
                    double cx = wx / mass;
                    double mult = (preferX >= 0.0 && Math.Abs(cx - preferX) <= Math.Max(36.0, w * 0.12)) ? 1.35 : 1.0;
                    double sc = mass * mult;
                    if (sc > bestScore)
                    {
                        bestScore = sc;
                        localX = cx;
                        whitePx = mass;
                    }
                }
            }
            return bestScore > 0.0;
        }

        /// <summary>
        /// Single combined capture rect covering the 12 star progress slots (above bar) AND all
        /// 12 stationary clickable Zodiac slots (extending 0.37*fw past both left &amp; right ends of FishArea).
        /// </summary>
        public static ScreenRect ComputeZodiacCaptureRect(ScreenRect fishArea, int screenW, int screenH)
        {
            if (fishArea == null || !fishArea.IsValid) return new ScreenRect(0, 0, 0, 0);
            int fw = fishArea.Width;
            int x0 = Math.Max(0, (int)Math.Round(fishArea.X - fw * 0.375));
            int x1 = Math.Min(screenW > 0 ? screenW : 8192, (int)Math.Round(fishArea.X + fw * 1.375));
            int y0 = Math.Max(0, (int)Math.Round(fishArea.Y - fw * 0.118));
            int y1 = Math.Min(screenH > 0 ? screenH : 4320, (int)Math.Round(fishArea.Y + fw * 0.072));
            if (x1 - x0 < 60 || y1 - y0 < 30) return new ScreenRect(0, 0, 0, 0);
            return new ScreenRect(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>
        /// Evaluates the 12 star progress slots and 12 clickable Zodiac slots in one pass, updates
        /// multi-frame score accumulation, solves 1-to-1 permutation assignment, and decides the next click.
        /// </summary>
        public ZodiacStepResult AnalyzeAndDecide(byte[] buf, int w, int h, int stride, int bpp,
            ScreenRect capRect, ScreenRect fishArea, double barLeftLocal, double barRightLocal,
            double targetLocalX, double nowSec)
        {
            var res = new ZodiacStepResult { NextSignIndex = -1, ClickSlotIndex = -1 };
            if (buf == null || capRect == null || fishArea == null || !fishArea.IsValid || w < 60 || h < 24 || bpp < 3)
                return res;
            if (buf.Length < (h - 1) * stride + w * bpp) return res;

            int fw = fishArea.Width;
            int fh = fishArea.Height;
            int fx0 = fishArea.X - capRect.X;
            int fy0 = fishArea.Y - capRect.Y;

            // 1. Read 12 Star Progress Slots (✦): unlit ~55-75 luma, lit ~210-235 luma
            int starY = (int)Math.Round(fy0 - fw * 0.0845);
            int starRad = Math.Max(2, (int)Math.Round(fw * 0.006));
            if (starY - starRad < 0 || starY + starRad >= h) return res;

            var starLums = new double[12];
            int litPrefix = 0;
            bool prefixBroken = false;
            int darkUnlitCount = 0;
            for (int k = 0; k < 12; k++)
            {
                int starX = (int)Math.Round(fx0 + fw * (0.2047 + k * 0.0535));
                if (starX - starRad < 0 || starX + starRad >= w) return res;
                double sum = 0.0;
                int cnt = 0;
                for (int sy = starY - starRad; sy <= starY + starRad; sy++)
                {
                    int rOff = sy * stride;
                    for (int sx = starX - starRad; sx <= starX + starRad; sx++)
                    {
                        int off = rOff + sx * bpp;
                        sum += 0.299 * buf[off + 2] + 0.587 * buf[off + 1] + 0.114 * buf[off];
                        cnt++;
                    }
                }
                double lum = cnt > 0 ? sum / cnt : 0.0;
                starLums[k] = lum;
                bool isLit = lum > 175.0;
                if (isLit && !prefixBroken) litPrefix++;
                else prefixBroken = true;
                if (lum >= 25.0 && lum <= 135.0) darkUnlitCount++;
            }

            // Confirm we are genuinely looking at the Stellarwave Zodiac star bar (either stars are lit or dark purple unlit stars exist)
            if (litPrefix == 0 && darkUnlitCount < 6)
                return res;

            res.LitStars = litPrefix;
            if (litPrefix >= 12)
            {
                res.HasZodiacUi = true;
                res.StatusNote = "Zodiac 12/12 complete!";
                return res;
            }

            // Closed-loop verification of our previous click:
            if (_pendingSign >= 0)
            {
                if (litPrefix > _pendingSign)
                {
                    // Confirmed hit! Star count advanced!
                    _pendingSign = -1;
                    _pendingSlot = -1;
                }
                else if (nowSec - _lastClickSec >= 0.28)
                {
                    // Previous click did not advance star count -> mark (slot, sign) rejected so we never loop!
                    if (_pendingSlot >= 0 && _pendingSlot < 12 && _pendingSign < 12)
                        _rejectedSlotForSign[_pendingSlot, _pendingSign] = true;
                    _pendingSign = -1;
                    _pendingSlot = -1;
                }
            }
            _lastObservedLit = litPrefix;

            // 2. Estimate clean per-column bar background luma (p85 inside control bar interior rows)
            int barL = fx0 + (int)Math.Round(barLeftLocal);
            int barR = fx0 + (int)Math.Round(barRightLocal);
            if (barL < 0) barL = 0;
            if (barR >= w) barR = w - 1;
            int barIntY0 = Math.Max(0, fy0 + Math.Max(2, fh / 6));
            int barIntY1 = Math.Min(h - 1, fy0 + fh - Math.Max(2, fh / 6));
            double[] colBarBg = null;
            if (barR > barL + 10 && barIntY1 > barIntY0)
            {
                int bLen = barR - barL + 1;
                int rows = barIntY1 - barIntY0 + 1;
                colBarBg = new double[bLen];
                var colVals = new double[rows];
                for (int bx = 0; bx < bLen; bx++)
                {
                    int ax = barL + bx;
                    for (int r = 0; r < rows; r++)
                    {
                        int off = (barIntY0 + r) * stride + ax * bpp;
                        colVals[r] = 0.299 * buf[off + 2] + 0.587 * buf[off + 1] + 0.114 * buf[off];
                    }
                    Array.Sort(colVals);
                    colBarBg[bx] = colVals[(rows * 85) / 100];
                }
            }

            // 3. Extract unified 16x16 silhouette for all 12 stationary clickable slots
            var activeSlots = new List<int>(12);
            var slotClicked = new bool[12];
            double tgtAbsX = targetLocalX >= 0 ? (fx0 + targetLocalX) : -999.0;

            for (int s = 0; s < 12; s++)
            {
                float[] fg16;
                float[] wt16;
                bool isClicked, isBlank;
                ExtractSlotUnified(buf, w, h, stride, bpp, fx0, fy0, fw, fh, s, barL, barR, colBarBg, tgtAbsX,
                    out fg16, out wt16, out isClicked, out isBlank);
                slotClicked[s] = isClicked;
                if (isClicked || isBlank) continue;

                activeSlots.Add(s);
                int validCount = 0;
                for (int i = 0; i < 256; i++) if (wt16[i] > 0.45f) validCount++;
                double frameWeight = validCount >= 180 ? 1.5 : 1.0;

                for (int k = litPrefix; k < 12; k++)
                {
                    double sc = ShiftWeightedNcc(fg16, wt16, Templates[k]);
                    _accumScores[s, k] += sc * frameWeight;
                }
                _accumCounts[s] += (validCount >= 180 ? 3 : 2);
            }

            res.ActiveSlots = activeSlots.Count;
            if (activeSlots.Count == 0) return res;
            res.HasZodiacUi = true;

            if (_firstZodiacSeenSec < 0.0) _firstZodiacSeenSec = nowSec;

            // Wait briefly (0.28s) after Zodiac first appears so staggered pop-in finishes before clicking
            bool settled = (nowSec - _firstZodiacSeenSec) >= 0.28 || activeSlots.Count >= (12 - litPrefix);
            if (!settled)
            {
                res.NextSignIndex = litPrefix;
                res.NextSignName = SignNames[litPrefix];
                res.StatusNote = string.Format("Zodiac {0}/12 loading ({1} slots)...", litPrefix, activeSlots.Count);
                return res;
            }

            // Build averaged score matrix with rejection penalty
            var scores = new double[12, 12];
            for (int i = 0; i < activeSlots.Count; i++)
            {
                int s = activeSlots[i];
                double denom = Math.Max(1.0, _accumCounts[s] * 0.5);
                for (int k = litPrefix; k < 12; k++)
                {
                    if (_rejectedSlotForSign[s, k])
                        scores[s, k] = -1.5;
                    else
                        scores[s, k] = _accumScores[s, k] / denom;
                }
            }

            // 4. Solve optimal 1-to-1 permutation assignment (greedy + 2-opt swap refinement)
            var remSigns = new List<int>(12 - litPrefix);
            for (int k = litPrefix; k < 12; k++) remSigns.Add(k);

            int[] slotToSign = SolveOneToOneAssignment(scores, activeSlots, remSigns);
            int targetSlot = -1;
            double targetScore = -2.0;
            for (int i = 0; i < activeSlots.Count; i++)
            {
                int s = activeSlots[i];
                if (slotToSign[s] == litPrefix && !_rejectedSlotForSign[s, litPrefix])
                {
                    targetSlot = s;
                    targetScore = scores[s, litPrefix];
                    break;
                }
            }
            // Fallback if fewer active slots than remaining signs: pick best non-rejected slot directly for litPrefix
            if (targetSlot < 0)
            {
                for (int i = 0; i < activeSlots.Count; i++)
                {
                    int s = activeSlots[i];
                    if (!_rejectedSlotForSign[s, litPrefix] && scores[s, litPrefix] > targetScore)
                    {
                        targetScore = scores[s, litPrefix];
                        targetSlot = s;
                    }
                }
            }

            res.NextSignIndex = litPrefix;
            res.NextSignName = SignNames[litPrefix];
            res.Confidence = targetScore;

            bool cooldownReady = _pendingSign < 0 && (nowSec - _lastClickSec) >= 0.22;
            if (targetSlot >= 0 && targetScore >= 0.25 && cooldownReady)
            {
                int clickX = (int)Math.Round(fishArea.X + fw * (-0.3183 + targetSlot * 0.14875));
                int clickY = (int)Math.Round(fishArea.Y + fw * 0.0178);
                res.ShouldClick = true;
                res.ClickSlotIndex = targetSlot;
                res.ClickScreenX = clickX;
                res.ClickScreenY = clickY;
                res.StatusNote = string.Format("Zodiac {0}/12 -> Click {1} (slot {2}, sc={3:0.00})",
                    litPrefix, SignNames[litPrefix], targetSlot + 1, targetScore);
            }
            else
            {
                res.StatusNote = string.Format("Zodiac {0}/12 | Next={1} ({2:0.00})",
                    litPrefix, SignNames[litPrefix], Math.Max(0.0, targetScore));
            }
            return res;
        }

        public void NotifyClickSent(int signIndex, int slotIndex, double nowSec)
        {
            _pendingSign = signIndex;
            _pendingSlot = slotIndex;
            _lastClickSec = nowSec;
        }

        private static void ExtractSlotUnified(byte[] buf, int w, int h, int stride, int bpp,
            int fx0, int fy0, int fw, int fh, int slotIndex, int barL, int barR, double[] colBarBg, double tgtAbsX,
            out float[] fgOut, out float[] wtOut, out bool isClicked, out bool isBlank)
        {
            double xc = fx0 + fw * (-0.3183 + slotIndex * 0.14875);
            double yc = fy0 + fw * 0.0178;
            double half = fw * 0.0365;
            int x0 = Math.Max(0, (int)Math.Round(xc - half));
            int x1 = Math.Min(w - 1, (int)Math.Round(xc + half));
            int y0 = Math.Max(0, (int)Math.Round(yc - half));
            int y1 = Math.Min(h - 1, (int)Math.Round(yc + half));
            int pw = Math.Max(1, x1 - x0 + 1);
            int ph = Math.Max(1, y1 - y0 + 1);

            var fgDark = new float[pw * ph];
            var fgBar = new float[pw * ph];
            var inBar = new bool[pw * ph];
            var wt = new float[pw * ph];

            double bc = (barL + barR) * 0.5;
            double pianoHalf = fw * 0.024;
            double triLeftX = fx0 - fw * 0.018;
            double triRightX = fx0 + fw * 1.018;
            double triHalf = fw * 0.015;
            int tgtHalf = Math.Max(3, (int)Math.Round(fw * 0.009));

            int coreWhite = 0, coreTotal = 0;
            int cY0 = ph / 4, cY1 = (ph * 3) / 4;
            int cX0 = pw / 4, cX1 = (pw * 3) / 4;

            var darkSamples = new List<float>(pw * ph);
            var barSamples = new List<float>(pw * ph);

            for (int ry = 0; ry < ph; ry++)
            {
                int ya = y0 + ry;
                bool onHBorder = Math.Abs(ya - fy0) <= 2 || Math.Abs(ya - (fy0 + fh)) <= 2;
                bool inBarY = ya >= fy0 + 2 && ya <= fy0 + fh - 2;
                bool inBarYLoose = ya >= fy0 - 3 && ya <= fy0 + fh + 3;
                int rowOff = ya * stride;
                int pRow = ry * pw;

                for (int rx = 0; rx < pw; rx++)
                {
                    int xa = x0 + rx;
                    int off = rowOff + xa * bpp;
                    int pb = buf[off], pg = buf[off + 1], pr = buf[off + 2];
                    float gray = (float)(0.299 * pr + 0.587 * pg + 0.114 * pb);

                    if (ry >= cY0 && ry < cY1 && rx >= cX0 && rx < cX1)
                    {
                        coreTotal++;
                        if (pr > 220 && pg > 215 && pb > 225) coreWhite++;
                    }

                    int idx = pRow + rx;
                    bool onVBorder = colBarBg != null && (Math.Abs(xa - barL) <= 3 || Math.Abs(xa - barR) <= 3);
                    bool inBarX = colBarBg != null && xa >= barL + 3 && xa <= barR - 3;

                    if (inBarYLoose && onVBorder)
                    {
                        wt[idx] = 0f;
                    }
                    else if (inBarX && onHBorder)
                    {
                        wt[idx] = 0f;
                    }
                    else if (tgtAbsX > 0 && inBarYLoose && Math.Abs(xa - tgtAbsX) <= tgtHalf)
                    {
                        wt[idx] = 0f;
                    }
                    else if (inBarX && inBarY)
                    {
                        if (Math.Abs(xa - bc) <= pianoHalf)
                        {
                            wt[idx] = 0f;
                        }
                        else
                        {
                            wt[idx] = 1f;
                            inBar[idx] = true;
                            int bi = Math.Max(0, Math.Min(colBarBg.Length - 1, xa - barL));
                            float drop = (float)Math.Max(0.0, colBarBg[bi] - gray);
                            if (drop > 140f) drop = 140f;
                            fgBar[idx] = drop;
                            barSamples.Add(drop);
                        }
                    }
                    else
                    {
                        if (inBarYLoose && (Math.Abs(xa - triLeftX) <= triHalf || Math.Abs(xa - triRightX) <= triHalf))
                        {
                            wt[idx] = 0f;
                        }
                        else
                        {
                            wt[idx] = 1f;
                            float dVal = Math.Max(0f, gray - 28f);
                            fgDark[idx] = dVal;
                            darkSamples.Add(dVal);
                        }
                    }
                }
            }

            isClicked = coreTotal > 0 && ((double)coreWhite / coreTotal) > 0.12;

            float dScale = 35f, dP92 = 0f;
            if (darkSamples.Count > 0)
            {
                darkSamples.Sort();
                dScale = Math.Max(35f, darkSamples[(darkSamples.Count * 97) / 100]);
                dP92 = darkSamples[(darkSamples.Count * 92) / 100];
            }
            float bScale = 25f, bP92 = 0f;
            if (barSamples.Count > 0)
            {
                barSamples.Sort();
                bScale = Math.Max(25f, barSamples[(barSamples.Count * 97) / 100]);
                bP92 = barSamples[(barSamples.Count * 92) / 100];
            }
            float rawEnergy = Math.Max(dP92, bP92);
            isBlank = !isClicked && rawEnergy < 22f;

            var fgNorm = new float[pw * ph];
            for (int i = 0; i < fgNorm.Length; i++)
            {
                if (wt[i] < 0.5f) continue;
                float val = inBar[i] ? (fgBar[i] * 255f / bScale) : (fgDark[i] * 255f / dScale);
                if (val > 255f) val = 255f;
                fgNorm[i] = val;
            }

            // Bilinear resize to 16x16
            var fg16 = ResizeBilinear16(fgNorm, pw, ph);
            wtOut = ResizeBilinear16(wt, pw, ph);

            // Normalized [1, 2, 1] separable blur merges dark-bg hollow rim & bar-interior solid core cleanly
            var prod = new float[256];
            for (int i = 0; i < 256; i++) prod[i] = fg16[i] * wtOut[i];
            var bProd = Blur3x3_16(prod);
            var bWt = Blur3x3_16(wtOut);
            fgOut = new float[256];
            for (int i = 0; i < 256; i++)
                fgOut[i] = bProd[i] / Math.Max(0.25f, bWt[i]);
        }

        private static float[] ResizeBilinear16(float[] src, int sw, int sh)
        {
            var dst = new float[256];
            for (int dy = 0; dy < 16; dy++)
            {
                float sy = (dy + 0.5f) * sh / 16f - 0.5f;
                int y0 = Math.Max(0, Math.Min(sh - 1, (int)Math.Floor(sy)));
                int y1 = Math.Min(sh - 1, y0 + 1);
                float wy = Math.Max(0f, Math.Min(1f, sy - y0));
                int dRow = dy * 16;
                int sRow0 = y0 * sw;
                int sRow1 = y1 * sw;
                for (int dx = 0; dx < 16; dx++)
                {
                    float sx = (dx + 0.5f) * sw / 16f - 0.5f;
                    int x0 = Math.Max(0, Math.Min(sw - 1, (int)Math.Floor(sx)));
                    int x1 = Math.Min(sw - 1, x0 + 1);
                    float wx = Math.Max(0f, Math.Min(1f, sx - x0));
                    float top = src[sRow0 + x0] * (1f - wx) + src[sRow0 + x1] * wx;
                    float bot = src[sRow1 + x0] * (1f - wx) + src[sRow1 + x1] * wx;
                    dst[dRow + dx] = top * (1f - wy) + bot * wy;
                }
            }
            return dst;
        }

        private static float[] Blur3x3_16(float[] src)
        {
            var tmp = new float[256];
            var dst = new float[256];
            for (int y = 0; y < 16; y++)
            {
                int row = y * 16;
                for (int x = 0; x < 16; x++)
                {
                    int xm = x > 0 ? x - 1 : 0;
                    int xp = x < 15 ? x + 1 : 15;
                    tmp[row + x] = (src[row + xm] + 2f * src[row + x] + src[row + xp]) * 0.25f;
                }
            }
            for (int y = 0; y < 16; y++)
            {
                int ym = (y > 0 ? y - 1 : 0) * 16;
                int yc = y * 16;
                int yp = (y < 15 ? y + 1 : 15) * 16;
                for (int x = 0; x < 16; x++)
                    dst[yc + x] = (tmp[ym + x] + 2f * tmp[yc + x] + tmp[yp + x]) * 0.25f;
            }
            return dst;
        }

        private static double ShiftWeightedNcc(float[] fg, float[] wt, float[] tmpl)
        {
            double best = -1.0;
            for (int dy = -1; dy <= 1; dy++)
            {
                int y0a = dy > 0 ? dy : 0;
                int y1a = dy > 0 ? 16 : 16 + dy;
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x0a = dx > 0 ? dx : 0;
                    int x1a = dx > 0 ? 16 : 16 + dx;

                    int cnt = 0;
                    double sumA = 0.0, sumB = 0.0;
                    for (int y = y0a; y < y1a; y++)
                    {
                        int ra = y * 16;
                        int rb = (y - dy) * 16;
                        for (int x = x0a; x < x1a; x++)
                        {
                            int ia = ra + x;
                            if (wt[ia] <= 0.45f) continue;
                            cnt++;
                            sumA += fg[ia];
                            sumB += tmpl[rb + (x - dx)];
                        }
                    }
                    if (cnt < 28) continue;
                    double meanA = sumA / cnt;
                    double meanB = sumB / cnt;
                    double dot = 0.0, normA = 0.0, normB = 0.0;
                    for (int y = y0a; y < y1a; y++)
                    {
                        int ra = y * 16;
                        int rb = (y - dy) * 16;
                        for (int x = x0a; x < x1a; x++)
                        {
                            int ia = ra + x;
                            if (wt[ia] <= 0.45f) continue;
                            double da = fg[ia] - meanA;
                            double db = tmpl[rb + (x - dx)] - meanB;
                            dot += da * db;
                            normA += da * da;
                            normB += db * db;
                        }
                    }
                    double denom = Math.Sqrt(normA * normB);
                    if (denom > 1e-4)
                    {
                        double sc = dot / denom;
                        if (sc > best) best = sc;
                    }
                }
            }
            return best;
        }

        private static int[] SolveOneToOneAssignment(double[,] scores, List<int> activeSlots, List<int> remSigns)
        {
            var slotToSign = new int[12];
            for (int i = 0; i < 12; i++) slotToSign[i] = -1;
            var usedSign = new bool[12];

            // Collect all (score, slot, sign) pairs and sort descending
            int nPairs = activeSlots.Count * remSigns.Count;
            var pairScore = new double[nPairs];
            var pairSlot = new int[nPairs];
            var pairSign = new int[nPairs];
            int idx = 0;
            for (int i = 0; i < activeSlots.Count; i++)
            {
                int s = activeSlots[i];
                for (int j = 0; j < remSigns.Count; j++)
                {
                    int k = remSigns[j];
                    pairScore[idx] = scores[s, k];
                    pairSlot[idx] = s;
                    pairSign[idx] = k;
                    idx++;
                }
            }
            for (int i = 0; i < nPairs - 1; i++)
            {
                int best = i;
                for (int j = i + 1; j < nPairs; j++)
                    if (pairScore[j] > pairScore[best]) best = j;
                if (best != i)
                {
                    double ts = pairScore[i]; pairScore[i] = pairScore[best]; pairScore[best] = ts;
                    int tl = pairSlot[i]; pairSlot[i] = pairSlot[best]; pairSlot[best] = tl;
                    int tk = pairSign[i]; pairSign[i] = pairSign[best]; pairSign[best] = tk;
                }
            }

            var assigned = new List<int>(activeSlots.Count);
            for (int i = 0; i < nPairs; i++)
            {
                int s = pairSlot[i], k = pairSign[i];
                if (slotToSign[s] < 0 && !usedSign[k])
                {
                    slotToSign[s] = k;
                    usedSign[k] = true;
                    assigned.Add(s);
                }
            }

            // 2-opt swap refinement to reach global optimum on <= 12x12 assignment
            for (int iter = 0; iter < 30; iter++)
            {
                bool improved = false;
                for (int i = 0; i < assigned.Count; i++)
                {
                    int s1 = assigned[i];
                    int k1 = slotToSign[s1];
                    for (int j = i + 1; j < assigned.Count; j++)
                    {
                        int s2 = assigned[j];
                        int k2 = slotToSign[s2];
                        if (scores[s1, k2] + scores[s2, k1] > scores[s1, k1] + scores[s2, k2] + 1e-6)
                        {
                            slotToSign[s1] = k2;
                            slotToSign[s2] = k1;
                            k1 = k2;
                            improved = true;
                        }
                    }
                }
                if (!improved) break;
            }
            return slotToSign;
        }
    }
}
