using System;

namespace FischMacro
{
    public enum HotbarState
    {
        Unknown, // not learned yet, or partly covered
        Shown,
        Gone
    }

    /// <summary>
    /// Fisch takes the hotbar off the screen while a cast is charged and during a whole fight. So a held click with the
    /// hotbar still there was not taken by the game (no rod in the hand, or too early), and a fight is over once it is back.
    /// The hotbar is learned from the screen: the strip must change while a cast is held and look the same again afterwards.
    /// Measured on 1,230 pictures and 8 casts with 3 rods: at least 56% of the points match while it is shown, at most 52% while gone.
    /// </summary>
    public sealed class HotbarWatch
    {
        private const int Step = 4;
        private const int SameLight = 26;
        private const double ShownFrom = 0.80;
        private const double GoneBelow = 0.48;

        private byte[] _hotbar;      // the learned picture
        private byte[] _beforeCast;  // strip right before the click
        private bool _changedInCast;

        public bool Learned { get { return _hotbar != null; } }

        /// <summary>The middle of the hotbar: up to 600 px wide, 62 to 10 px above the bottom edge of the game.</summary>
        public static ScreenRect ComputeRect(ScreenRect client)
        {
            if (client == null || client.Width < 480 || client.Height < 270) return null;
            int width = Math.Min(600, client.Width * 45 / 100) / Step * Step;
            return new ScreenRect(client.X + (client.Width - width) / 2, client.Y + client.Height - 62, width, 52);
        }

        public static byte[] Sample(byte[] buffer, int width, int height, int stride, int bpp)
        {
            if (buffer == null || bpp < 3 || width < Step || height < Step || buffer.Length < (height - 1) * stride + width * bpp) return null;
            var points = new byte[(width / Step) * (height / Step)];
            int n = 0;
            for (int y = 0; y < height / Step; y++)
                for (int x = 0; x < width / Step; x++)
                {
                    int i = y * Step * stride + x * Step * bpp;
                    points[n++] = (byte)((buffer[i] * 29 + buffer[i + 1] * 150 + buffer[i + 2] * 77) >> 8);
                }
            return points;
        }

        public static double Match(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return -1.0;
            int same = 0;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) <= SameLight) same++;
            return (double)same / a.Length;
        }

        public HotbarState Look(byte[] strip)
        {
            double match = Match(_hotbar, strip);
            if (match < 0.0) return HotbarState.Unknown;
            return match >= ShownFrom ? HotbarState.Shown : match < GoneBelow ? HotbarState.Gone : HotbarState.Unknown;
        }

        public void Forget()
        {
            _hotbar = _beforeCast = null;
            _changedInCast = false;
        }

        public void CastStarts(byte[] strip)
        {
            _beforeCast = strip;
            _changedInCast = false;
        }

        /// <summary>True once the strip has changed since the click: the game took the cast.</summary>
        public bool ChangedInCast(byte[] strip)
        {
            double match = Match(_beforeCast, strip);
            if (match >= 0.0 && match < GoneBelow) _changedInCast = true;
            return _changedInCast;
        }

        /// <summary>A moment after the release. Learns or refreshes the picture when the strip came back as it was.</summary>
        public bool CastIsOut(byte[] strip)
        {
            if (!_changedInCast || Match(_beforeCast, strip) < ShownFrom) return false;
            _hotbar = strip;
            return true;
        }
    }
}
