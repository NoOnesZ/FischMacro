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
            if (args[0] == "meter")
                ReplayMeter(input);
            else
                ReplayFishing(input);
        }
    }

    private static void ReplayFishing(Stream input)
    {
        const int width = 776, height = 36, stride = width * 4;
        var pixels = new byte[stride * height];
        var rod = RodCatalog.GetBuiltInDefaultByName("Onirifalx");
        var tracker = new FishingTracker();
        var config = new MacroConfig();
        bool hold = false;
        int missingFrames = 0;
        for (int i = 0; ReadFrame(input, pixels); i++)
        {
            double now = 1 + i / 30.0;
            var frame = tracker.AnalyzeFishBuffer(pixels, width, height, stride, 4, rod, hold, now, true);
            if (frame.TargetFound && frame.BoxFound)
            {
                hold = tracker.ComputePdControl(frame, rod, config, 1 / 30.0, hold, now).ShouldHold;
                missingFrames = 0;
            }
            else
            {
                hold = false;
                if (++missingFrames == 10) tracker.ResetSession();
            }
            Console.WriteLine("{0},{1},{2},{3},{4}", i, frame.BoxFound ? frame.BoxCenterX : -1,
                frame.TargetFound ? frame.TargetLineX : -1, frame.TrackingMode, hold ? 1 : 0);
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
