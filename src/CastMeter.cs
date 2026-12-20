using System;

namespace FischMacro
{
    public sealed class CastMeter
    {
        private int previousX;
        private int previousTop;
        private int previousHeight;
        private double firstFill;

        public void Reset()
        {
            previousHeight = 0;
            firstFill = 0;
        }

        public bool IsReady(byte[] buffer, int stride, int bpp, int width, int height, int viewportHeight)
        {
            if (buffer == null || width < 16 || height < 24 || bpp < 3 || stride < width * bpp || viewportHeight < 100)
                return false;
            int requiredBytes = (height - 1) * stride + width * bpp;
            if (buffer.Length < requiredBytes) return false;

            int railMin = Math.Max(24, viewportHeight * 8 / 100);
            int railMax = Math.Max(railMin + 4, viewportHeight * 14 / 100);
            int gapMin = Math.Max(3, viewportHeight * 4 / 1080);
            int gapMax = Math.Max(gapMin, viewportHeight * 7 / 1080);
            if (width <= gapMax + 1) return false;

            // Precompute column rail counts so empty columns skip the inner gap loop completely (~4x faster)
            int[] colRailHits = new int[width];
            int minRailSamples = Math.Max(6, railMin / 2);
            for (int y = 0; y < height; y += 2)
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    if (IsRail(buffer, row + x * bpp)) colRailHits[x]++;
                }
            }

            int bestX = 0, bestTop = 0, bestHeight = 0;
            double bestFill = 0, bestScore = 0;
            for (int x = 0; x < width - gapMax; x++)
            {
                if (colRailHits[x] < minRailSamples) continue;
                for (int gap = gapMin; gap <= gapMax; gap++)
                {
                    if (colRailHits[x + gap] < minRailSamples) continue;
                    int top = -1, filled = 0, fillStart = -1, minSampleY = 0;
                    int center = x + gap / 2;
                    for (int y = 0; y < height + 2; y += 2)
                    {
                        bool inBounds = y < height;
                        int row = inBounds ? y * stride : 0;
                        if (inBounds && IsRail(buffer, row + x * bpp) && IsRail(buffer, row + (x + gap) * bpp))
                        {
                            if (top < 0) top = y;
                            if (IsFill(buffer, row + center * bpp))
                            {
                                if (fillStart < 0) fillStart = y;
                                filled += 2;
                            }
                            minSampleY = y;
                            continue;
                        }
                        int endY = inBounds ? y : height;
                        int length = endY - top;
                        if (top >= 0 && length >= railMin && length <= railMax && filled >= length * 0.10 &&
                            fillStart >= 0 && filled >= (minSampleY - fillStart + 2) * 0.88 &&
                            IsFill(buffer, minSampleY * stride + center * bpp))
                        {
                            double fill = (double)filled / length;
                            bool follows = previousHeight > 0 && Math.Abs(x - previousX) <= gapMax * 2 &&
                                Math.Abs(top - previousTop) <= previousHeight * 0.25 &&
                                Math.Abs(length - previousHeight) <= previousHeight * 0.25;
                            double score = length * (follows ? 2 : 1) + filled * 0.1;
                            if (score > bestScore)
                            {
                                bestX = x;
                                bestTop = top;
                                bestHeight = length;
                                bestFill = fill;
                                bestScore = score;
                            }
                        }
                        top = fillStart = -1;
                        filled = 0;
                    }
                }
            }
            if (bestHeight == 0) return false;
            bool sameMeter = previousHeight > 0 && Math.Abs(bestX - previousX) <= gapMax * 2 &&
                Math.Abs(bestTop - previousTop) <= previousHeight * 0.25 &&
                Math.Abs(bestHeight - previousHeight) <= previousHeight * 0.25;
            if (!sameMeter) firstFill = bestFill;
            previousX = bestX;
            previousTop = bestTop;
            previousHeight = bestHeight;
            return sameMeter && bestFill >= 0.93 && bestFill - firstFill >= 0.15;
        }

        private static bool IsRail(byte[] buffer, int offset)
        {
            return buffer[offset] < 85 && buffer[offset + 1] < 85 && buffer[offset + 2] < 85;
        }

        private static bool IsFill(byte[] buffer, int offset)
        {
            int b = buffer[offset], g = buffer[offset + 1], r = buffer[offset + 2];
            return Math.Min(b, Math.Min(g, r)) > 185 && Math.Max(b, Math.Max(g, r)) - Math.Min(b, Math.Min(g, r)) < 58;
        }
    }
}
