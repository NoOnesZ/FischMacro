using System;
using System.Globalization;
using FischMacro;

// Run with compare-tracking.ps1. Input delay is rounded to the nearest 90 Hz tick.
internal static class TrackingStress
{
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var cfg = args.Length > 0 ? MacroConfig.Load(args[0]) : new MacroConfig();
        var rod = RodCatalog.GetBuiltInDefaultByName(cfg.SelectedRodName) ?? RodCatalog.CreateDefaultUiProfile();
        int seed = args.Length > 1 ? int.Parse(args[1]) : 101;
        int renderHz = args.Length > 2 ? int.Parse(args[2]) : 60;
        if (renderHz < 1 || renderHz > 90) throw new ArgumentOutOfRangeException("renderHz");
        bool sweep = args.Length > 3 && args[3] == "rods";
        Console.WriteLine("renderHz,lagMs,lagTicks,width,completedOf100,containedOf100,meanPeakErrorPx,tier1Of25,tier2Of25,tier3Of25,tier4Of25,accelRight,accelLeft");
        bool variable = args.Length > 3 && args[3] == "variable";
        int[] delays = sweep ? new[] { 90, 120, 150, -1 } : variable ? new[] { 90 } : new[] { 38, 65, 90, 120, 150 };
        int[] widths = sweep ? new[] { 140 } : variable ? new[] { 100, 120, 140, 180 } : new[] { 140, 232, 388, 500 };
        // Same number of samples per difficulty, retaining learned state across
        // catches for one rod. -1 requests the same variable queue as the cold test.
        int[,] rods = { { 850, 790 }, { 1250, 1150 }, { 1800, 1650 }, { 1750, 900 }, { 850, 1610 } };
        for (int profile = 0; profile < (sweep ? rods.GetLength(0) : 1); profile++)
        foreach (int requested in delays)
        foreach (int width in widths)
        {
            bool varying = variable || requested == -1;
            int lag = varying ? 90 : requested;
            var session = sweep ? new FishingTracker() : null;
            bool heavy = width == 388;
            int right = sweep ? rods[profile, 0] : heavy ? 1450 : 1250;
            int left = sweep ? rods[profile, 1] : heavy ? 1350 : 1150;
            var rng = new Random(seed);
            var tiers = new int[4];
            int completed = 0, contained = 0;
            double totalPeak = 0;
            for (int i = 0; i < 100; i++)
            {
                var trajectory = FischMacroTests.GenerateTrajectory(rng, i % 4);
                bool caught, inside;
                double peak;
                FischMacroTests.SimulateClosedLoopCatch(trajectory, width, right, left,
                    heavy ? 1.1 : 0.9, lag, cfg, rod, out caught, out inside, out peak, renderHz, varying, session);
                if (caught)
                {
                    completed++;
                    tiers[i % 4]++;
                }
                if (inside) contained++;
                totalPeak += peak;
            }
            Console.WriteLine("{0},{1},{2},{3},{4},{5},{6:F1},{7},{8},{9}", renderHz, varying ? "90-150" : lag.ToString(),
                varying ? "8-14" : Math.Round(lag * 0.09).ToString(),
                width, completed, contained, totalPeak / 100, string.Join(",", tiers), right, left);
        }
    }
}
