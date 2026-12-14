using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using FischMacro;

internal static class VideoReplay
{
    private static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using (Stream input = Console.OpenStandardInput())
        {
#if LAB
            if (args[0] == "astra" || args[0] == "astra-lab")
            {
                var profile = args[0] == "astra" ? RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade") : Calibrate(input);
                ReplayFishing(input, profile, true);
                return;
            }
            if (args[0] == "lab")
            {
                ReplayFishing(input, Calibrate(input));
                return;
            }
#endif
            if (args[0] == "meter")
                ReplayMeter(input);
            else
                ReplayFishing(input);
        }
    }

#if LAB
    private static RodProfile Calibrate(Stream input)
    {
        var frames = new System.Collections.Generic.List<System.Drawing.Bitmap>();
        try
        {
            for (int i = 0; i < 9; i++)
            {
                var pixels = new byte[776 * 36 * 4];
                if (!ReadFrame(input, pixels)) throw new EndOfStreamException();
                var bmp = new System.Drawing.Bitmap(776, 36, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                frames.Add(bmp);
                var bits = bmp.LockBits(new System.Drawing.Rectangle(0, 0, 776, 36),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly, bmp.PixelFormat);
                try { System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bits.Scan0, pixels.Length); }
                finally { bmp.UnlockBits(bits); }
            }
            var choice = BarImageAnalyzer.SelectBurst(frames, RodCatalog.BuildMergedCatalog(null), new MacroConfig());
            if (!choice.Verified) throw new InvalidDataException("Moving calibration could not be verified");
            choice.Profile.Name = "Saved Lab copy";
            return choice.Profile;
        }
        finally { foreach (var bmp in frames) bmp.Dispose(); }
    }
#endif

    private static void ReplayFishing(Stream input, RodProfile custom = null, bool astra = false)
    {
        const int width = 776, height = 36, stride = width * 4;
        var pixels = new byte[stride * height];
        var rod = custom ?? RodCatalog.GetBuiltInDefaultByName("Onirifalx");
        var tracker = new FishingTracker();
        var config = new MacroConfig();
        if (astra)
        {
            config.MinBoxPixelsToStart = 45;
            config.MinTargetLinePixelsToStart = 10;
        }
        bool hold = false;
        int missingFrames = 0;
        for (int i = 0; ReadFrame(input, pixels); i++)
        {
            double now = 1 + i / 30.0;
            var frame = tracker.AnalyzeFishBuffer(pixels, width, height, stride, 4, rod, hold, now, true);
            bool usable = frame.TargetFound && frame.BoxFound;
#if LAB
            if (custom != null) usable = FishingTracker.IsUsable(frame, config);
#endif
            if (usable)
            {
                hold = tracker.ComputePdControl(frame, rod, config, 1 / 30.0, hold, now).ShouldHold;
                missingFrames = 0;
            }
            else
            {
                hold = false;
                if (++missingFrames == 10) tracker.ResetSession();
            }
#if LAB
            if (astra)
            {
                var cold = new FishingTracker().AnalyzeFishBuffer(pixels, width, height, stride, 4, rod, false, now, false);
                Console.WriteLine("{0},{1},{2},{3}", usable ? 1 : 0, frame.BoxLengthPx,
                    FishingTracker.IsBarPresent(frame) ? 1 : 0, FishingTracker.IsUsable(cold, config) ? 1 : 0);
                continue;
            }
#endif
            Console.WriteLine("{0},{1},{2},{3},{4}", i, frame.BoxFound && (custom == null || usable) ? frame.BoxCenterX : -1,
                frame.TargetFound && (custom == null || usable) ? frame.TargetLineX : -1, frame.TrackingMode, hold ? 1 : 0);
        }
    }

    private static void ReplayMeter(Stream input)
    {
        const int width = 614, height = 388, stride = width * 4;
        var pixels = new byte[stride * height];
        Type meterType = typeof(FishingTracker).Assembly.GetType("FischMacro.CastMeter");
        var meter = meterType == null ? null : Activator.CreateInstance(meterType, true);
        var ready = meterType == null ? null : meterType.GetMethod("IsReady");
        bool found = false;
        for (int i = 0; ReadFrame(input, pixels); i++)
        {
            if (!found && ready != null && (bool)ready.Invoke(meter, new object[] { pixels, stride, 4, width, height, 1080 }))
            {
                Console.WriteLine(i);
                found = true;
            }
        }
    }

    private static bool ReadFrame(Stream input, byte[] pixels)
    {
        int offset = 0;
        while (offset < pixels.Length)
        {
            int count = input.Read(pixels, offset, pixels.Length - offset);
            if (count == 0)
            {
                if (offset != 0) throw new EndOfStreamException("Incomplete video frame");
                return false;
            }
            offset += count;
        }
        return true;
    }
}
