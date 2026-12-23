using System;
using System.Collections.Generic;

namespace FischMacro
{
    /// <summary>
    /// Custom UI rods find the bar by its colours, and white bait text or scenery can have the same colours.
    /// Before a fight starts, this looks at the shape: letters have many edges, and scenery goes on above and below the bar's place.
    /// </summary>
    public sealed class CustomBarCheck
    {
        private double _firstX = double.NaN, _firstLength;

        public void Reset() { _firstX = double.NaN; }

        public bool IsRealBar(TrackingFrameResult frame, byte[] around, int stride, int bpp, ScreenRect aroundRect, ScreenRect fishArea, bool progressSeen)
        {
            // The catch progress strip, or a whole bar that travels, settles it: text and scenery stand still.
            if (progressSeen || Travelled(frame)) return true;
            int left = Math.Max(2, (int)frame.BoxLeftX), right = Math.Min(aroundRect.Width - 3, (int)frame.BoxRightX);
            if (around == null || right - left < 8) return true;
            int top = fishArea.Y - aroundRect.Y;
            return EdgesPer100Px(around, stride, bpp, left, right, top + 2, top + fishArea.Height - 2) < 6.0 &&
                ShareGoingOn(around, stride, bpp, left, right, top + fishArea.Height / 2, aroundRect) < 0.4;
        }

        private bool Travelled(TrackingFrameResult frame)
        {
            if (double.IsNaN(_firstX) || Math.Abs(frame.BoxLengthPx - _firstLength) > 3.0)
            {
                _firstX = frame.BoxCenterX;
                _firstLength = frame.BoxLengthPx;
            }
            return Math.Abs(frame.BoxCenterX - _firstX) >= 14.0;
        }

        // Lab pictures: bait text 14 and more, bars at most 2.5.
        private static double EdgesPer100Px(byte[] b, int stride, int bpp, int left, int right, int top, int bottom)
        {
            var rows = new List<int>();
            for (int y = top; y < bottom; y += 2)
            {
                int edges = 0;
                bool inEdge = false;
                for (int x = left; x < right; x++)
                {
                    int i = y * stride + x * bpp, j = i - 2 * bpp;
                    bool edge = Math.Abs(b[i] + 2 * b[i + 1] + b[i + 2] - b[j] - 2 * b[j + 1] - b[j + 2]) >= 120;
                    if (edge && !inEdge) edges++;
                    inEdge = edge;
                }
                rows.Add(edges);
            }
            if (rows.Count == 0) return 0.0;
            rows.Sort();
            return rows[rows.Count / 2] * 100.0 / (right - left);
        }

        // Share of columns that keep their colour one bar height above and below: a bar ends there, scenery does not.
        private static double ShareGoingOn(byte[] b, int stride, int bpp, int left, int right, int middle, ScreenRect around)
        {
            int t = Math.Max(8, (int)Math.Round(BarLocator.ThicknessForTrack(around.Width)));
            if (middle - t < 0 || middle + t >= around.Height) return 0.0;
            int columns = 0, same = 0;
            for (int x = left; x < right; x += 2)
            {
                int i = middle * stride + x * bpp;
                columns++;
                if (IsSame(b, i, i - t * stride) && IsSame(b, i, i + t * stride)) same++;
            }
            return columns == 0 ? 0.0 : (double)same / columns;
        }

        private static bool IsSame(byte[] b, int i, int j)
        {
            return Math.Abs(b[i] - b[j]) < 22 && Math.Abs(b[i + 1] - b[j + 1]) < 22 && Math.Abs(b[i + 2] - b[j + 2]) < 22;
        }

        public static ScreenRect ComputeAroundRect(ScreenRect fishArea)
        {
            int t = Math.Max(8, (int)Math.Round(BarLocator.ThicknessForTrack(fishArea.Width)));
            int middle = fishArea.Y + fishArea.Height / 2;
            int top = Math.Max(0, Math.Min(fishArea.Y, middle - t - 2));
            int bottom = Math.Max(fishArea.Y + fishArea.Height, middle + t + 3);
            return new ScreenRect(fishArea.X, top, fishArea.Width, bottom - top);
        }
    }
}
