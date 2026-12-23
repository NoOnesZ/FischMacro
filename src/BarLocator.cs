using System;

namespace FischMacro
{
    /// <summary>Position of the Default UI control bar inside a capture, in capture pixels.</summary>
    public sealed class BarPose
    {
        public double Left;
        public double Right;
        public double CenterY;    // height of the bar's middle line at MidX
        public double MidX;
        public double Slope;      // rows per column, 0 when the bar is level
        public double Thickness;
        public int BrightPixels;
        public bool FishFound;
        public double FishX;
        public int FishPixels;
        public double TrackLeft;
        public double TrackRight;
    }

    /// <summary>
    /// Finds the Default UI fishing bar by its shape: one solid light block of the right height with dark track
    /// beside it, lying on a straight and possibly tilted line. Text and scenery do not form such a block.
    /// </summary>
    public static class BarLocator
    {
        private const double MaxSlope = 0.075; // about 4 degrees; Fisch shakes the bar by 1 to 3

        /// <param name="expectedThickness">Bar height at this window size, from ThicknessForTrack.</param>
        public static bool TryLocate(byte[] buf, int w, int h, int stride, int bpp, double expectedThickness, out BarPose pose)
        {
            pose = null;
            if (buf == null || bpp < 3 || w < 60 || h < 8 || buf.Length < (h - 1) * stride + w * bpp) return false;
            double t = Math.Max(8.0, expectedThickness);
            int minRun = Math.Max(5, (int)Math.Round(t * 0.62));
            int maxRun = Math.Max(minRun + 3, (int)Math.Round(t * 1.45));

            // One light vertical run per column, near the bar's height.
            var center = new double[w];
            var run = new int[w];
            int seeds = 0;
            for (int x = 0; x < w; x++)
            {
                int start = -1, best = 0, bestStart = 0;
                for (int y = 0; y <= h; y++)
                {
                    bool light = y < h && IsLight(buf, y * stride + x * bpp);
                    if (light) { if (start < 0) start = y; }
                    else if (start >= 0)
                    {
                        if (y - start > best) { best = y - start; bestStart = start; }
                        start = -1;
                    }
                }
                if (best < minRun || best > maxRun) continue;
                run[x] = best;
                center[x] = bestStart + (best - 1) * 0.5;
                seeds++;
            }
            if (seeds < t * 1.2) return false;

            double slope, mid;
            if (!FitLine(center, run, w, t, out slope, out mid)) return false;

            // Walk along that line. Arrows, the fish line and boss claws cover a few columns, so short gaps are bridged.
            double halfBand = t * 0.34;
            var solid = new bool[w];
            for (int x = 0; x < w; x++) solid[x] = LightShare(buf, h, stride, bpp, x, mid + slope * (x - w * 0.5), halfBand) >= 0.80;
            int bridge = Math.Max(6, (int)Math.Round(t * 1.5));
            int left = 0, right = -1, solidCount = 0;
            for (int x = 0; x < w; x++)
            {
                if (!solid[x]) continue;
                int last = x, count = 1, n = x + 1;
                for (; n < w && n - last <= bridge; n++)
                    if (solid[n]) { last = n; count++; }
                if (last - x > right - left) { left = x; right = last; solidCount = count; }
                x = last;
            }
            int length = right - left + 1;
            if (length < t * 1.2 || solidCount < length * 0.55) return false;

            double thick = MedianRun(run, left, right);
            if (thick <= 0) return false;

            var p = new BarPose
            {
                Left = left, Right = right, Slope = slope, Thickness = thick,
                MidX = (left + right) * 0.5, BrightPixels = (int)(solidCount * thick)
            };
            p.CenterY = mid + slope * (p.MidX - w * 0.5);

            // The fish line can stick out of one end or stand on it; the dark track is next to that.
            int trackL = TrackEnd(buf, w, h, stride, bpp, left, -1, mid, slope, t);
            int trackR = TrackEnd(buf, w, h, stride, bpp, right, 1, mid, slope, t);
            int leftDark = left - trackL, rightDark = trackR - right;
            if (leftDark + rightDark < Math.Max(6.0, t * 0.4)) return false;
            p.TrackLeft = trackL;
            p.TrackRight = trackR;

            FindFish(buf, w, h, stride, bpp, p, mid, slope, t);
            pose = p;
            return true;
        }

        /// <summary>Bar height for a track of this width. Fisch keeps this ratio at every window size.</summary>
        public static double ThicknessForTrack(double trackWidth) { return trackWidth * 27.0 / 517.0; }

        private static bool IsLight(byte[] b, int o)
        {
            int blue = b[o], green = b[o + 1], red = b[o + 2];
            int max = Math.Max(red, Math.Max(green, blue)), min = Math.Min(red, Math.Min(green, blue));
            return min >= 168 && max - min <= 30;
        }

        private static double LightShare(byte[] b, int h, int stride, int bpp, int x, double cy, double half)
        {
            int y0 = Math.Max(0, (int)Math.Round(cy - half)), y1 = Math.Min(h - 1, (int)Math.Round(cy + half)), n = 0, hit = 0;
            for (int y = y0; y <= y1; y++) { n++; if (IsLight(b, y * stride + x * bpp)) hit++; }
            return n < half ? 0.0 : (double)hit / n;
        }

        private static bool FitLine(double[] center, int[] run, int w, double t, out double slope, out double mid)
        {
            slope = 0; mid = 0;
            double tol = Math.Max(1.6, t * 0.09);
            int bestVotes = 0;
            // Pairs of columns give candidate lines; the one that most columns agree with wins.
            int step = Math.Max(1, w / 48);
            for (int a = 0; a < w; a += step)
            {
                if (run[a] == 0) continue;
                for (int c = a + (int)(t * 1.1); c < w; c += step)
                {
                    if (run[c] == 0) continue;
                    double s = (center[c] - center[a]) / (c - a);
                    if (Math.Abs(s) > MaxSlope) continue;
                    double m = center[a] + s * (w * 0.5 - a);
                    int votes = 0;
                    for (int x = 0; x < w; x += 2)
                        if (run[x] > 0 && Math.Abs(center[x] - (m + s * (x - w * 0.5))) <= tol) votes++;
                    if (votes > bestVotes) { bestVotes = votes; slope = s; mid = m; }
                }
            }
            if (bestVotes * 2 < t) return false;

            // Least squares over the columns on that line.
            for (int pass = 0; pass < 2; pass++)
            {
                double n = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
                for (int x = 0; x < w; x++)
                {
                    double dx = x - w * 0.5;
                    if (run[x] == 0 || Math.Abs(center[x] - (mid + slope * dx)) > tol) continue;
                    n++; sx += dx; sy += center[x]; sxx += dx * dx; sxy += dx * center[x];
                }
                double det = n * sxx - sx * sx;
                if (n < 4 || Math.Abs(det) < 1e-6) return n >= 4;
                slope = (n * sxy - sx * sy) / det;
                mid = (sy - slope * sx) / n;
            }
            return Math.Abs(slope) <= MaxSlope;
        }

        private static double MedianRun(int[] run, int left, int right)
        {
            var v = new int[right - left + 1];
            int n = 0;
            for (int x = left; x <= right; x++) if (run[x] > 0) v[n++] = run[x];
            if (n == 0) return 0;
            Array.Sort(v, 0, n);
            return v[n / 2];
        }

        // Follows the dark track from one end of the bar and returns its last column.
        private static int TrackEnd(byte[] b, int w, int h, int stride, int bpp, int from, int dir, double mid, double slope, double t)
        {
            int last = from, miss = 0;
            int maxMiss = Math.Max(5, (int)Math.Round(t * 0.55)); // fish line with its outline
            for (int x = from + dir; x >= 0 && x < w; x += dir)
            {
                double cy = mid + slope * (x - w * 0.5);
                int y0 = Math.Max(0, (int)Math.Round(cy - t * 0.26)), y1 = Math.Min(h - 1, (int)Math.Round(cy + t * 0.26)), n = 0, dark = 0;
                for (int y = y0; y <= y1; y++)
                {
                    int o = y * stride + x * bpp;
                    int max = Math.Max(b[o + 2], Math.Max(b[o + 1], b[o])), min = Math.Min(b[o + 2], Math.Min(b[o + 1], b[o]));
                    n++;
                    if (max <= 96 && max - min <= 60) dark++;
                }
                if (n > 0 && dark >= n * 0.8) { last = x; miss = 0; }
                else if (++miss > maxMiss) break;
            }
            return last;
        }

        // How far the column at x is from the fish line's own brightness.
        private static double LumaStep(byte[] b, int w, int h, int stride, int bpp, int x, double mid, double slope, double t)
        {
            if (x < 0 || x >= w) return 0;
            double cy = mid + slope * (x - w * 0.5), sum = 0;
            int y0 = Math.Max(0, (int)Math.Round(cy - t * 0.26)), y1 = Math.Min(h - 1, (int)Math.Round(cy + t * 0.26)), n = 0;
            for (int y = y0; y <= y1; y++) { int o = y * stride + x * bpp; sum += b[o + 2] * 0.299 + b[o + 1] * 0.587 + b[o] * 0.114; n++; }
            return n == 0 ? 0 : Math.Abs(sum / n - 74.0);
        }

        // The fish line is a narrow slate column (#434B5B), inside the bar or on the track.
        private static void FindFish(byte[] b, int w, int h, int stride, int bpp, BarPose p, double mid, double slope, double t)
        {
            int x0 = Math.Max(0, (int)Math.Min(p.TrackLeft, p.Left)), x1 = Math.Min(w - 1, (int)Math.Max(p.TrackRight, p.Right));
            int maxWidth = Math.Max(5, (int)Math.Round(t * 0.5));
            double bestScore = 0;
            int start = -1;
            double wx = 0, sum = 0;
            for (int x = x0; x <= x1 + 1; x++)
            {
                double share = 0;
                int n = 0, hit = 0;
                if (x <= x1)
                {
                    double cy = mid + slope * (x - w * 0.5);
                    int y0 = Math.Max(0, (int)Math.Round(cy - t * 0.42)), y1 = Math.Min(h - 1, (int)Math.Round(cy + t * 0.42));
                    for (int y = y0; y <= y1; y++)
                    {
                        int o = y * stride + x * bpp;
                        n++;
                        if (Math.Abs(b[o + 2] - 67) <= 26 && Math.Abs(b[o + 1] - 75) <= 26 && Math.Abs(b[o] - 91) <= 28 && b[o] > b[o + 2] + 6) hit++;
                    }
                    share = n > 0 ? (double)hit / n : 0;
                }
                if (share >= 0.62)
                {
                    if (start < 0) { start = x; wx = 0; sum = 0; }
                    wx += x * (double)hit; sum += hit;
                }
                else if (start >= 0)
                {
                    int width = x - start;
                    // White bar or near-black track must follow on both sides; scenery behind the track fades slowly.
                    int away = Math.Max(3, (int)Math.Round(t * 0.16));
                    double edge = Math.Min(LumaStep(b, w, h, stride, bpp, start - away, mid, slope, t), LumaStep(b, w, h, stride, bpp, x - 1 + away, mid, slope, t));
                    double score = sum * edge;
                    if (width >= 2 && width <= maxWidth && edge >= 24 && score > bestScore)
                    {
                        bestScore = score;
                        p.FishFound = true;
                        p.FishX = wx / sum;
                        p.FishPixels = (int)sum;
                    }
                    start = -1;
                }
            }
        }
    }
}
