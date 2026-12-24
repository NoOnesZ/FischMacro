using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace FischMacro
{
    public sealed class ScreenRect
    {
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }

        public ScreenRect() { }
        public ScreenRect(int x, int y, int width, int height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public ScreenRect Clone()
        {
            return new ScreenRect(X, Y, Width, Height);
        }

        public bool IsValid { get { return Width >= 10 && Height >= 10; } }

        public override string ToString()
        {
            return string.Format("{0}x{1}+{2}+{3}", Width, Height, X, Y);
        }
    }

    public enum ShakeMode
    {
        Navigation,
        Click,
        NoShake
    }

    public enum ShakeClickType
    {
        AutoScaledCircle,
        WhiteCluster
    }

    public enum RodSafeguardMode
    {
        Off,
        OnStuckOrNuke,
        BeforeEveryCast
    }

    public sealed class MacroConfig
    {
        public const string AppVersion = "1.1.0";

        public int ConfigVersion { get; set; }

        // Window & Overlay geometry (auto-scaled on first run)
        public ScreenRect FishArea { get; set; }
        public ScreenRect ShakeArea { get; set; }
        public bool AutoFindBoxOnStart { get; set; } // Optional: auto-detect Fish Bar (and Shake Area if enabled) once on Start (default OFF)
        public bool EnableShakeBox { get; set; } // Show & auto-find the Blue Shake Area box (turn off to hide/close Shake Box)
        public bool FirstRunSetupCompleted { get; set; } // True after user finishes or skips the first-time Quick Setup mini-tutorial
        public bool AlwaysOnTop { get; set; }
        public bool DarkTheme { get; set; }
        public bool ShowLivePreview { get; set; }
        public bool ShowActivityLog { get; set; }

        // Hotkeys
        public string StartStopKey { get; set; }
        public string ToggleOverlayKey { get; set; }
        public string FreezeDetectKey { get; set; }
        public string EmergencyStopKey { get; set; }

        // Selected rod
        public string SelectedRodName { get; set; }

        // Cast & Shake
        public bool AutoCast { get; set; }
        public double CastHoldSeconds { get; set; }
        public double CastWaitSeconds { get; set; }
        public double PostCatchDelaySeconds { get; set; } // Buffer after catch animation finishes before next cast (Fisch ~1.5-2.0s)
        public double MaxCatchTimeoutSeconds { get; set; } // Hard safety cap so macro can never get permanently trapped in FISHING
        public double NoBiteRecastTimeoutSeconds { get; set; } // Fallback watchdog: recast if no screen dim & no bar after N sec
        public bool UltraFastCatch { get; set; } // Cast with a very short hold as soon as the hotbar is back after a fight
        public bool EnableScreenDimWatchdog { get; set; } // Monitor screen dimming after cast to boost bar lock & trigger clean recast
        public bool RefreshRod { get; set; } // Legacy compatibility (mapped to RodSafeguard in v6)
        public double RefreshRodDelaySeconds { get; set; }
        public RodSafeguardMode RodSafeguard { get; set; }
        public int RodHotbarSlot { get; set; }
        public int RodSafeguardFailedCasts { get; set; }
        public bool AutoZoomIn { get; set; }
        public int AutoZoomOutSteps { get; set; }

        public bool AutoShake { get; set; }
        public ShakeMode ShakeMode { get; set; }
        public ShakeClickType ShakeClickType { get; set; }
        public string NavigationKey { get; set; }
        public double EnterSpamDelaySeconds { get; set; }
        public double NavigationRecastTimeoutSeconds { get; set; }
        public int ShakeClickDelayMs { get; set; }
        public int ShakeClickCount { get; set; }
        public int ShakeDuplicateOverrideMs { get; set; }

        // PD Controller & Global Tracking Tuning (applies across Default UI + ALL Custom UI rods)
        public int TargetFps { get; set; }
        public bool GlobalOverrideFps { get; set; } // Ensures all Custom UIs run at >= TargetFps instead of legacy 60 FPS
        public bool GlobalEnhancedTracking { get; set; } // Universal Gradient Segments + Edge-Clip + Slash-Split Target + VFX Immunity
        public bool EnableRodGimmicks { get; set; } // Auto-handle rod-specific minigames (Halibut Harpoon ! alignment, Stellarwave Zodiac Wheel)
        public int GlobalToleranceBoost { get; set; } // Optional global +RGB headroom (0..18) added during active fishing across all rods
        public double Kp { get; set; }
        public double Kd { get; set; }
        public double DerivativeSmoothing { get; set; } // 0.1..1.0 EMA alpha (lower = smoother)
        public double DeadzonePx { get; set; }
        public int MinSwitchIntervalMs { get; set; } // Natural human-like minimum hold/release pulse (ms)
        public double PdClamp { get; set; }
        public double BoundaryMarginFactor { get; set; }
        public int MinTargetLinePixelsToStart { get; set; }
        public int MinBoxPixelsToStart { get; set; }
        public double TargetLostCooldownSeconds { get; set; }

        // User-created/edited custom rod profiles
        public List<RodProfile> CustomRods { get; set; }

        // Optional visibility filter for built-in Custom UI rods (true by default so fresh installs show only Default UI until user adds rods)
        public bool FilterCustomUiRods { get; set; }
        public List<string> VisibleCustomRodNames { get; set; }

        public MacroConfig()
        {
            ApplyDefaultsForCurrentScreen();
        }

        public void ApplyDefaultsForCurrentScreen()
        {
            int sw, sh;
            NativeMethods.GetPrimaryScreenSize(out sw, out sh);
            double sx = sw / 2560.0;
            double sy = sh / 1440.0;

            FishArea = new ScreenRect(
                (int)Math.Round(764 * sx),
                (int)Math.Round(1208 * sy),
                Math.Max(200, (int)Math.Round(1034 * sx)),
                Math.Max(24, (int)Math.Round(48 * sy)));

            ShakeArea = new ScreenRect(
                (int)Math.Round(424 * sx),
                (int)Math.Round(241 * sy),
                Math.Max(300, (int)Math.Round(1588 * sx)),
                Math.Max(200, (int)Math.Round(792 * sy)));

            ConfigVersion = 8;
            AutoFindBoxOnStart = false;
            EnableShakeBox = true;
            FirstRunSetupCompleted = false;
            AlwaysOnTop = true;
            DarkTheme = true;
            ShowLivePreview = false;
            ShowActivityLog = false;

            StartStopKey = "F6";
            ToggleOverlayKey = "F8";
            FreezeDetectKey = "F7";
            EmergencyStopKey = "End";

            SelectedRodName = RodProfile.DefaultUiName;

            AutoCast = true;
            CastHoldSeconds = 0.95;
            CastWaitSeconds = 2.2;
            PostCatchDelaySeconds = 1.6;
            MaxCatchTimeoutSeconds = 90.0;
            NoBiteRecastTimeoutSeconds = 7.5;
            EnableScreenDimWatchdog = true;
            RefreshRod = false;
            RefreshRodDelaySeconds = 0.45;
            RodSafeguard = RodSafeguardMode.OnStuckOrNuke;
            RodHotbarSlot = 1;
            RodSafeguardFailedCasts = 2;
            AutoZoomIn = false;
            AutoZoomOutSteps = 1;

            AutoShake = true;
            ShakeMode = ShakeMode.Navigation;
            ShakeClickType = ShakeClickType.AutoScaledCircle;
            NavigationKey = "\\";
            EnterSpamDelaySeconds = 0.10;
            NavigationRecastTimeoutSeconds = 9.0;
            ShakeClickDelayMs = 60;
            ShakeClickCount = 2;
            ShakeDuplicateOverrideMs = 900;

            TargetFps = 90;
            GlobalOverrideFps = true;
            GlobalEnhancedTracking = true;
            EnableRodGimmicks = true;
            GlobalToleranceBoost = 0;
            Kp = 1.45;
            Kd = 0.28;
            DerivativeSmoothing = 0.50;
            DeadzonePx = 2.0;
            MinSwitchIntervalMs = 75;
            PdClamp = 45.0;
            BoundaryMarginFactor = 0.50;
            MinTargetLinePixelsToStart = 6;
            MinBoxPixelsToStart = 28;
            TargetLostCooldownSeconds = 1.15;

            if (CustomRods == null) CustomRods = new List<RodProfile>();
            FilterCustomUiRods = true;
            if (VisibleCustomRodNames == null) VisibleCustomRodNames = new List<string>();
        }

        public void Sanitize()
        {
            int vl, vt, vw, vh;
            NativeMethods.GetVirtualScreenBounds(out vl, out vt, out vw, out vh);
            bool fishOk = FishArea != null && FishArea.IsValid && IsRectVisibleInVirtualScreen(FishArea, vl, vt, vw, vh);
            bool shakeOk = ShakeArea != null && ShakeArea.IsValid && IsRectVisibleInVirtualScreen(ShakeArea, vl, vt, vw, vh);
            if (!fishOk || !shakeOk)
            {
                var def = new MacroConfig();
                if (!fishOk) FishArea = def.FishArea;
                if (!shakeOk) ShakeArea = def.ShakeArea;
            }
            FishArea.Width = ClampInt(FishArea.Width, 20, Math.Min(8192, vw));
            FishArea.Height = ClampInt(FishArea.Height, 10, Math.Min(4320, vh));
            ShakeArea.Width = ClampInt(ShakeArea.Width, 30, Math.Min(8192, vw));
            ShakeArea.Height = ClampInt(ShakeArea.Height, 30, Math.Min(4320, vh));

            if (string.IsNullOrWhiteSpace(StartStopKey) || NativeMethods.CharToVk(StartStopKey) == 0) StartStopKey = "F6";
            if (string.IsNullOrWhiteSpace(ToggleOverlayKey) || NativeMethods.CharToVk(ToggleOverlayKey) == 0) ToggleOverlayKey = "F8";
            if (string.IsNullOrWhiteSpace(FreezeDetectKey) || NativeMethods.CharToVk(FreezeDetectKey) == 0) FreezeDetectKey = "F7";
            if (string.IsNullOrWhiteSpace(EmergencyStopKey) || NativeMethods.CharToVk(EmergencyStopKey) == 0) EmergencyStopKey = "End";
            if (string.IsNullOrWhiteSpace(SelectedRodName) ||
                string.Equals(SelectedRodName, "Default (Standard Bar)", StringComparison.OrdinalIgnoreCase))
                SelectedRodName = RodProfile.DefaultUiName;
            if (string.IsNullOrWhiteSpace(NavigationKey)) NavigationKey = "\\";

            TargetFps = ClampInt(TargetFps, 15, 144);
            GlobalToleranceBoost = ClampInt(GlobalToleranceBoost, 0, 18);
            CastHoldSeconds = ClampDouble(CastHoldSeconds, 0.15, 3.0);
            CastWaitSeconds = ClampDouble(CastWaitSeconds, 0.8, 10.0);
            PostCatchDelaySeconds = PostCatchDelaySeconds <= 0.05
                ? 1.6
                : ClampDouble(PostCatchDelaySeconds, 0.3, 6.0);
            MaxCatchTimeoutSeconds = MaxCatchTimeoutSeconds <= 1.0
                ? 90.0
                : ClampDouble(MaxCatchTimeoutSeconds, 15.0, 300.0);
            NoBiteRecastTimeoutSeconds = NoBiteRecastTimeoutSeconds <= 0.1
                ? 7.5
                : ClampDouble(NoBiteRecastTimeoutSeconds, 3.0, 25.0);
            RefreshRodDelaySeconds = ClampDouble(RefreshRodDelaySeconds, 0.1, 3.0);
            if (!Enum.IsDefined(typeof(RodSafeguardMode), RodSafeguard))
                RodSafeguard = RodSafeguardMode.OnStuckOrNuke;
            RodHotbarSlot = ClampInt(RodHotbarSlot, 1, 9);
            RodSafeguardFailedCasts = ClampInt(RodSafeguardFailedCasts, 1, 6);
            AutoZoomOutSteps = ClampInt(AutoZoomOutSteps, 1, 5);
            RefreshRod = (RodSafeguard == RodSafeguardMode.BeforeEveryCast);
            EnterSpamDelaySeconds = ClampDouble(EnterSpamDelaySeconds, 0.04, 1.0);
            NavigationRecastTimeoutSeconds = ClampDouble(NavigationRecastTimeoutSeconds, 3.0, 25.0);
            ShakeClickDelayMs = ClampInt(ShakeClickDelayMs, 10, 1000);
            ShakeClickCount = ClampInt(ShakeClickCount, 1, 3);
            ShakeDuplicateOverrideMs = ClampInt(ShakeDuplicateOverrideMs, 200, 5000);

            Kp = ClampDouble(Kp, 0.1, 20.0);
            Kd = ClampDouble(Kd, 0.0, 5.0);
            DerivativeSmoothing = ClampDouble(DerivativeSmoothing, 0.05, 1.0);
            DeadzonePx = ClampDouble(DeadzonePx, 0.4, 25.0);
            MinSwitchIntervalMs = ClampInt(MinSwitchIntervalMs, 15, 220);
            // Critical safety invariant: PdClamp MUST always be > DeadzonePx + 5 so IRUS's permanent Dead Zone SPAM bug can NEVER occur!
            PdClamp = ClampDouble(PdClamp, DeadzonePx + 5.0, 200.0);
            BoundaryMarginFactor = ClampDouble(BoundaryMarginFactor, 0.15, 0.90);
            MinTargetLinePixelsToStart = ClampInt(MinTargetLinePixelsToStart, 4, 200);
            MinBoxPixelsToStart = ClampInt(MinBoxPixelsToStart, 15, 500);
            TargetLostCooldownSeconds = ClampDouble(TargetLostCooldownSeconds, 0.35, 5.0);

            if (CustomRods == null) CustomRods = new List<RodProfile>();
            if (VisibleCustomRodNames == null)
            {
                VisibleCustomRodNames = new List<string>();
            }
            else if (VisibleCustomRodNames.Count > 0)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var cleaned = new List<string>();
                for (int i = 0; i < VisibleCustomRodNames.Count; i++)
                {
                    string s = (VisibleCustomRodNames[i] ?? "").Trim();
                    if (s.Length > 0 && seen.Add(s)) cleaned.Add(s);
                }
                VisibleCustomRodNames = cleaned;
            }
        }

        public bool IsCustomUiRodVisible(RodProfile rod)
        {
            if (rod == null) return false;
            if (!FilterCustomUiRods) return true;
            if (rod.IsUserCreated || !rod.HasCustomUi || string.Equals(rod.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase))
                return true;
            if (VisibleCustomRodNames == null) return false;
            for (int i = 0; i < VisibleCustomRodNames.Count; i++)
            {
                if (string.Equals(VisibleCustomRodNames[i], rod.Name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        public void EnsureCustomUiRodVisible(RodProfile rod)
        {
            if (!FilterCustomUiRods || rod == null || rod.IsUserCreated || !rod.HasCustomUi) return;
            if (string.Equals(rod.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase)) return;
            if (VisibleCustomRodNames == null) VisibleCustomRodNames = new List<string>();
            for (int i = 0; i < VisibleCustomRodNames.Count; i++)
            {
                if (string.Equals(VisibleCustomRodNames[i], rod.Name, StringComparison.OrdinalIgnoreCase))
                    return;
            }
            VisibleCustomRodNames.Add(rod.Name);
        }

        public MacroConfig Clone()
        {
            var ser = new JavaScriptSerializer();
            var copy = ser.Deserialize<MacroConfig>(ser.Serialize(this));
            copy.Sanitize();
            return copy;
        }

        public static MacroConfig Load(string path)
        {
            string ignored;
            return Load(path, out ignored);
        }

        /// <summary>
        /// Loads the settings. A damaged file (power loss, full disk) is kept as ".damaged" and the last good save (".bak")
        /// takes its place; notice then says so and is null otherwise.
        /// </summary>
        public static MacroConfig Load(string path, out string notice)
        {
            notice = null;
            MacroConfig cfg = null;
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                cfg = TryRead(path);
                if (cfg == null)
                {
                    string backup = path + ".bak";
                    try { File.Copy(path, path + ".damaged", true); } catch { }
                    cfg = TryRead(backup);
                    if (cfg != null)
                    {
                        try { File.Copy(backup, path, true); } catch { }
                        notice = "The settings file was damaged. Your last saved backup is used instead; check your latest changes.";
                    }
                    else
                    {
                        notice = "The settings file is damaged and there is no usable backup, so default settings are used. The damaged file is kept as " + Path.GetFileName(path) + ".damaged.";
                    }
                }
            }
            if (cfg == null) cfg = new MacroConfig();
            else cfg.MigrateIfNeeded();
            cfg.Sanitize();
            return cfg;
        }

        private static MacroConfig TryRead(string path)
        {
            try { return new JavaScriptSerializer().Deserialize<MacroConfig>(File.ReadAllText(path)); }
            catch { return null; }
        }

        private static readonly object SaveLock = new object();

        public void Save(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            Sanitize();
            lock (SaveLock)
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var ser = new JavaScriptSerializer();
                string json = ser.Serialize(this);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                    {
                        byte[] bytes = new System.Text.UTF8Encoding(false).GetBytes(json);
                        file.Write(bytes, 0, bytes.Length);
                        file.Flush(true); // on the disk before it replaces the old file
                    }
                    if (File.Exists(path))
                    {
                        if (TryRead(path) != null) File.Copy(path, path + ".bak", true);
                        try { File.Replace(tmp, path, null); }
                        catch (IOException) { File.Copy(tmp, path, true); }
                    }
                    else
                    {
                        File.Move(tmp, path);
                    }
                }
                finally
                {
                    if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
                }
            }
        }

        public void MigrateIfNeeded()
        {
            if (ConfigVersion < 2)
            {
                // Upgrade legacy v0/v1 configs cleanly while preserving user's calibrated FishArea/ShakeArea & hotkeys!
                NoBiteRecastTimeoutSeconds = 7.5;
                EnableScreenDimWatchdog = true;
                if (MinSwitchIntervalMs <= 0) MinSwitchIntervalMs = 42;

                if (Math.Abs(Kp - 0.85) < 0.02 && Math.Abs(Kd - 0.12) < 0.02)
                {
                    Kp = 1.45;
                    Kd = 0.28;
                    DerivativeSmoothing = 0.50;
                    DeadzonePx = 1.8;
                    PdClamp = 45.0;
                    BoundaryMarginFactor = 0.50;
                    MinTargetLinePixelsToStart = 6;
                    MinBoxPixelsToStart = 28;
                }

                if (CustomRods != null)
                {
                    foreach (var r in CustomRods)
                    {
                        if (r != null && string.Equals(r.Name, "Astraeus Serenade", StringComparison.OrdinalIgnoreCase))
                        {
                            if (r.TargetLineTolerance <= 18) r.TargetLineTolerance = 24;
                            if (r.BoxColorTolerance <= 18) r.BoxColorTolerance = 24;
                        }
                    }
                }
            }

            if (ConfigVersion < 3)
            {
                if (PostCatchDelaySeconds <= 0.05) PostCatchDelaySeconds = 1.6;
                if (MaxCatchTimeoutSeconds <= 1.0) MaxCatchTimeoutSeconds = 90.0;
            }

            if (ConfigVersion < 4)
            {
                // Upgrade old twitchy 42-45ms dwell to physics-calibrated 75ms natural hold/release commitment
                if (MinSwitchIntervalMs <= 50) MinSwitchIntervalMs = 75;
            }

            if (ConfigVersion < 5)
            {
                // Upgrade short 0.55s cast hold (often too brief for Fisch cast bar windup) to reliable 0.95s
                if (CastHoldSeconds < 0.65) CastHoldSeconds = 0.95;
                if (CustomRods != null)
                {
                    foreach (var r in CustomRods)
                    {
                        if (r != null && string.Equals(r.Name, "Astraeus Serenade", StringComparison.OrdinalIgnoreCase))
                        {
                            if (r.TargetLineColor == 0x948163) r.TargetLineColor = 0x8C7A82;
                            if (r.TargetLineTolerance < 26) r.TargetLineTolerance = 26;
                            if (r.BoxColorTolerance < 26) r.BoxColorTolerance = 26;
                        }
                    }
                }
            }

            if (ConfigVersion < 6)
            {
                // Migrate legacy F9 (Roblox Dev Console) & F12 (Roblox Video Record) defaults cleanly
                if (string.Equals(FreezeDetectKey, "F9", StringComparison.OrdinalIgnoreCase))
                    FreezeDetectKey = "F7";
                if (string.Equals(EmergencyStopKey, "F12", StringComparison.OrdinalIgnoreCase))
                    EmergencyStopKey = "End";

                // Migrate legacy RefreshRod bool into structured RodSafeguard without losing user intent
                RodSafeguard = RefreshRod ? RodSafeguardMode.BeforeEveryCast : RodSafeguardMode.OnStuckOrNuke;
                if (RodHotbarSlot <= 0) RodHotbarSlot = 1;
                if (RodSafeguardFailedCasts <= 0) RodSafeguardFailedCasts = 2;
                if (AutoZoomOutSteps <= 0) AutoZoomOutSteps = 1;
                ConfigVersion = 6;
            }

            if (ConfigVersion < 7)
            {
                EnableRodGimmicks = true;
                ConfigVersion = 7;
            }

            if (ConfigVersion < 8)
            {
                AutoFindBoxOnStart = false;
                EnableShakeBox = true;
                FirstRunSetupCompleted = true; // Existing users upgrading already configured their boxes
                ConfigVersion = 8;
            }
        }

        private static bool IsRectVisibleInVirtualScreen(ScreenRect r, int vl, int vt, int vw, int vh)
        {
            if (r == null || !r.IsValid) return false;
            if (r.Width > 8192 || r.Height > 4320) return false;
            int right = r.X + r.Width;
            int bottom = r.Y + r.Height;
            return right > vl + 10 && r.X < vl + vw - 10 && bottom > vt + 10 && r.Y < vt + vh - 10;
        }

        private static int ClampInt(int v, int min, int max) { return v < min ? min : (v > max ? max : v); }
        private static double ClampDouble(double v, double min, double max)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return min;
            return v < min ? min : (v > max ? max : v);
        }
    }
}
