using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using FischMacro;

public static class FischMacroTests
{
    private static int _passed;
    private static int _failed, _skipped;
    // FischMacroTests.exe "Custom UI" runs only the tests with that text in their name.
    private static readonly string _only = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();

    private static Bitmap DefaultFrame(int left, int width, int line, int value)
    {
        var bmp = new Bitmap(776, 36);
        using (var g = Graphics.FromImage(bmp))
        using (var box = new SolidBrush(Color.FromArgb(value, value, value)))
        using (var fish = new SolidBrush(Color.FromArgb(67, 75, 91)))
        {
            g.Clear(Color.FromArgb(38, 40, 46));
            g.FillRectangle(box, left, 0, width, 36);
            if (line >= 0) g.FillRectangle(fish, line - 2, 0, 5, 36);
        }
        return bmp;
    }

    [STAThread]
    public static int Main()
    {
        // These play minutes of pretend fishing each, so they run next to the other tests.
        var loops = new Action[] { TestLoopCatchesFish, TestLoopPausesWithoutFocus, TestLoopSurvivesRobloxRestart, TestLoopLeavesOtherRobloxAlone, TestLoopGivesUpWithoutBites,
            TestLoopKeepsRodInHand, TestLoopTakesRodBack, TestLoopStaysInCoveredFight, TestLoopCastsAtOnce, TestUltraFastSetsCastAndShake, TestLoopWorksWithoutHotbar, TestLoopFollowsWithoutFishMarker, TestLoopFinishesLongFight, TestLoopReportsResult }
            .ToDictionary(test => test.Method.Name, test => _only == null || _only.StartsWith("Whole") ? System.Threading.Tasks.Task.Run(test) : null);
        Run("Pure v1.0.9 PD handles narrow & boss-shrunk bars using learned accel without NarrowRecovery override", () =>
        {
            var cfg = new MacroConfig { Kp = 1.9, Kd = 0.34, MinSwitchIntervalMs = 48 };
            var rod = RodCatalog.CreateDefaultUiProfile();
            foreach (int sign in new[] { -1, 1 })
            {
                var tracker = new FishingTracker();
                var f = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true,
                    BoxCenterX = 388, BoxLengthPx = 140, TargetLineX = 388 + sign * 120 };
                var a = tracker.ComputePdControl(f, rod, cfg, 0.016, sign < 0, 1);
                Assert(a.ShouldHold == (sign > 0) && a.ModeLabel != "Recover" && a.ModeLabel != "Recenter",
                    "Expected pure v1.0.9 PD direction without NarrowRecovery override, got " + a.ModeLabel);
            }
            var wallTr = new FishingTracker();
            var fWall = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true,
                BoxCenterX = 120, BoxLengthPx = 140, TargetLineX = 5 };
            var wall = wallTr.ComputePdControl(fWall, rod, cfg, 0.016, true, 1);
            Assert(wall.ModeLabel == "BoundaryLeft" && !wall.ShouldHold, "Expected BoundaryLeft wall handling");
        });
        Run("Wide bars cannot become the track background", () =>
        {
            using (var bmp = DefaultFrame(155, 466, 388, 241))
            {
                var a = BarImageAnalyzer.Analyze(bmp, null);
                Assert(a.Success && a.TrackColor == 0x26282E && a.BoxColor1 == 0xF1F1F1, "Wide bar confused with background");
                Assert(Math.Abs(a.TargetLineX - 388) <= 3, "Wrong fish position");
            }
        });
        Run("Color Lab rejects a bar without a fish", () =>
        {
            using (var bmp = DefaultFrame(100, 232, -1, 241))
                Assert(!BarImageAnalyzer.Analyze(bmp, null).Success, "Partial calibration accepted");
        });
        Run("Default UI starts when only bar is dimmed", () =>
        {
            using (var bmp = DefaultFrame(200, 232, 345, 67))
            {
                var f = new FishingTracker().AnalyzeFishFrame(bmp, RodCatalog.CreateDefaultUiProfile(), false, 1, false);
                Assert(f.BoxFound && f.TargetFound && Math.Abs(f.BoxCenterX - 315.5) <= 3, "Missed dim start");
            }
        });
        Run("Default UI geometry across 720 width, edge, line and brightness combinations", () =>
        {
            var rod = RodCatalog.CreateDefaultUiProfile();
            var cfg = new MacroConfig();
            foreach (int width in new[] { 140, 232, 388, 466 })
            foreach (int intensity in new[] { 241, 108, 67 })
            foreach (int left in new[] { 0, 10, 90, 388 - width / 2, 766 - width, 776 - width })
            foreach (int x in new[] { 5, 40, 160, 388, 612, 735, 770, left + width / 2, left + 6, left + width - 6 })
            using (var bmp = DefaultFrame(left, width, x, intensity))
            {
                foreach (bool active in new[] { false, true })
                {
                    var f = new FishingTracker().AnalyzeFishFrame(bmp, rod, false, 1, active);
                    Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.TargetLineX - x) <= 5 &&
                           Math.Abs(f.BoxCenterX - (left + (width - 1) * 0.5)) <= 5,
                           string.Format("left={0}, w={1}, line={2}, brightness={3}, active={4}", left, width, x, intensity, active));
                }
            }
        });
        Run("One implausible fish jump cannot steer, a repeated move can", () =>
        {
            var tracker = new FishingTracker();
            var rod = RodCatalog.CreateDefaultUiProfile();
            using (var first = DefaultFrame(272, 232, 392, 241))
            using (var next = DefaultFrame(272, 232, 695, 241))
            {
                tracker.AnalyzeFishFrame(first, rod, false, 1);
                var f = tracker.AnalyzeFishFrame(next, rod, false, 1.011);
                Assert(!f.TargetFound, "Accepted one-frame teleport");
                var confirmed = tracker.AnalyzeFishFrame(next, rod, false, 1.023);
                Assert(confirmed.TargetFound && Math.Abs(confirmed.TargetLineX - 695) < 3, "Never recovered");
            }
        });
        Run("Profile saves preserve global FPS and failed scans cannot overwrite Default UI", () =>
        {
            string tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString() + ".json");
            try
            {
                using (var engine = new MacroEngine(new MacroConfig { TargetFps = 120 }))
                using (var view = new FischMacroView(engine, tmp, MacroTheme.CreateDark(), () => IntPtr.Zero, null))
                {
                    Action<string, object, object> call = (name, a, b) => typeof(FischMacroView).GetMethod(name,
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(view, new object[] { a, b });
                    call("OnSaveInlineProfileClick", null, null);
                    Assert(engine.GetConfigSnapshot().TargetFps == 120, "Saving rod changed global FPS");
                    call("LoadBitmapIntoColorLab", DefaultFrame(200, 232, 388, 210), "probe");
                    call("LoadBitmapIntoColorLab", new Bitmap(776, 36), "blank");
                    call("OnLabApplyToActiveRodClick", null, null);
                    Assert(engine.GetActiveRodSnapshot().BoxColor1 == 0xF1F1F1, "Stale draft applied");
                }
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        });
        Run("Burst requires moving evidence and rejects a blank sequence", () =>
        {
            var frames = new List<Bitmap>();
            try
            {
                for (int i = 0; i < 7; i++) frames.Add(DefaultFrame(178, 388, 312, 241));
                var cfg = new MacroConfig();
                Assert(!BarImageAnalyzer.SelectBurst(frames, null, cfg).Verified, "Repeated identical images verified");
                for (int i = 0; i < frames.Count; i++)
                {
                    frames[i].Dispose();
                    frames[i] = DefaultFrame(178 + 3*i, 388, 312 + i*7, 241);
                }
                var choice = BarImageAnalyzer.SelectBurst(frames, null, cfg);
                Assert(choice.Verified && choice.Profile.TrackColor == 0x26282E, "Failed moving bar");
                for (int i = 0; i < frames.Count; i++)
                {
                    frames[i].Dispose();
                    frames[i] = new Bitmap(776, 36);
                }
                Assert(!BarImageAnalyzer.SelectBurst(frames, null, cfg).Verified, "Blank sequence accepted");
            }
            finally { foreach (var frame in frames) frame.Dispose(); }
        });
        Run("Duplicate scans do not inflate the next velocity estimate", () =>
        {
            var cfg = new MacroConfig();
            var rod = RodCatalog.CreateDefaultUiProfile();
            Func<bool, double> signal = repeat =>
            {
                var tracker = new FishingTracker();
                var f = new TrackingFrameResult { BoxFound = true, TargetFound = true, FrameWidth = 776,
                    BoxCenterX = 350, TargetLineX = 390, BoxLengthPx = 232 };
                tracker.ComputePdControl(f, rod, cfg, 0.016, false, 1);
                if (repeat) tracker.ComputePdControl(f, rod, cfg, 0.008, false, 1.008);
                f.BoxCenterX += 4;
                return tracker.ComputePdControl(f, rod, cfg, 0.016, false, 1.016).PTerm;
            };
            Assert(Math.Abs(signal(true) - signal(false)) < 1, "Repeated sample inflated braking distance");
        });
        Run("Catalog exposes Default UI + 80+ Custom UIs (non-custom rods collapsed cleanly)", TestCatalog);
        Run("OCR fuzzy matcher maps Custom UI rods & auto-maps standard rods to Default UI", TestOcrFuzzyMatcher);
        Run("MacroConfig prevents IRUS PD_CLAMP <= Deadzone bug", TestConfigSafetyInvariant);
        Run("FishingTracker ignores stray white glare pixels (no np.min/max teleport)", TestStrayPixelImmunity);
        Run("Screen-Dimming Compensation keeps Astraeus Serenade locked at 32% darker screen", TestScreenDimmingAndAstraeus);
        Run("Center-Lock bridges fish line sitting dead-center on top of control bar", TestCenterLineOverlapBridge);
        Run("IDLE state does NOT false-trigger FISHING on background terrain (fixes Auto-Cast)", TestNoFalseTriggerWhileIdle);
        Run("Box-Anchored detection locks instantly even when Custom UI target line shifts color", TestBoxAnchoredInstantDetection);
        Run("Screen-Dimming luma drop & Config v2 migration work accurately", TestDimmingLumaAndConfigMigration);
        Run("Safeguards: Default UI ignores bright ocean foam, off-screen areas sanitize, invalid keys safe", TestAuditedSafeguards);
        Run("Dual-Edge tracker locks hollow 500px Astraeus bar (no chevron teleport)", TestDualEdgeHollowBarTracking);
        Run("Empty post-catch screen clears ghost TargetLine immediately (fixes recast hang)", TestNoGhostTargetOnEmptyPostCatchScreen);
        Run("Closed-loop Fisch inertia physics keeps tiny 140px non-OP rod locked smoothly", TestClosedLoopFischPhysicsSmallRod);
        Run("Fabulous Rod tracks accurately at 100%-25% dimmed bar with ZERO Target collision or Arrow teleport", TestFabulousRodDimmedTracking);
        Run("Default UI tracks heavily dimmed (55%-28%) bar cleanly without ArrowFallback teleport", TestDefaultUiDimmedBarTracking);
        Run("Rage/Peppermint RED & Piercing/Trident DARK BLUE slashes NEVER confuse bar or target tracking", TestSlashVfxImmunityRedBlueAndDiagonal);
        Run("Semi-transparent dimmed bars (olive/brown/gray background bleed) stay locked without teleport", TestSemiTransparentTintedDimmedBars);
        Run("Real 254-frame Fabulous Rod Ability GIF (slashes + 3-slash lilac aura + dimmed bar) tracks cleanly", TestRealFabulousRodAbilityGif);
        Run("Step-right physics brakes cleanly without right-side slamming or premature wall lock", TestNoRightSlamOvershoot);
        Run("Natural human dwell prevents 90Hz click spam when centered", TestNaturalHumanCadenceNoSpam);
        Run("PD controller discards stale velocity after capture interruption", TestTrackingGap);
        Run("PD Controller tracks left/right/boundary smoothly without derivative explosion", TestPdController);
        Run("Auto-scaled Shake button detector catches 1080p 38px circle & ignores glare", TestShakeDetector1080p);
        Run("BarImageAnalyzer extracts Track, Box & Target Line on synthetic & multi-color bars", TestBarImageAnalyzer);
        Run("Real Windows WinRT OCR detects rod name from rendered hotbar bitmap", TestLiveWinRtOcr);
        Run("Real Fischipedia Custom UI PNG batch analysis", TestRealWikiCustomUiImages);
        Run("MacroConfig Custom UI visibility filter persists & auto-unhides selected rods", TestCustomUiRodVisibilityFilter);
        Run("Color Lab detects hollow dual-edge bar & passes live 100% + 45% dimmed verification", TestColorLabLiveTrackerAndHollowBar);
        Run("Controller simulation requires full progress, with separate recorded path coverage", TestPerfectCatchKineticGovernorAndRealCsv);
        Run("Onirifalx gradient tracker bridges RED/GREEN slash VFX & dimmed bars with zero phantom frames", TestOnirifalxSlashAndDimmedTracking);
        Run("Universal global tracking locks Castbound/Masterline/Rainbow gradients, edge-clips & slash-split targets", TestUniversalGradientEdgeClipAndSlashTargetForAllRods);
        Run("Global tracking settings (FPS override, Enhanced Tracking, Tolerance Boost) sanitize & persist", TestGlobalTrackingConfigAndFpsOverride);
        Run("Astraeus rejects bait text and tracks both rails when the gold arrow disappears", TestAstraeusRails);
        Run("Astraeus dimmed hollow tracking, single-border slash occlusion & dark-water bar-clear detection", TestAstraeusDimmedHollowAndBarPresence);
        Run("Color-agnostic catch progress strip reads Onirifalx, Astraeus, Fabulous, Default & empty", TestColorAgnosticCatchProgress);
        Run("Default UI & Fabulous Rod reject cyan ocean water, held-fish shadow, bait text & purple Power bar", TestRejectCyanWaterFishAndPowerBar);
        Run("Causal FishingLivenessGuard exits static scenery, spares wall-pinned & hovering bars", TestCausalFishingLivenessGuard);
        Run("Outer-track verification rejects flat snow/fish while keeping translucent gray Default UI locked", TestPlainSnowAndOuterTrackRejection);
        Run("Slash-occluded outer edges & dimmed edge-clips preserve true box center", TestSlashOccludedOuterEdgeAndDimmedEdgeClip);
        Run("Persisted physics accel, pending duplicate-frame dwell flip, WallBrake & snow-immune Shake", TestPersistedAccelPendingDupAndWallBrake);
        Run("v1.0.10 Audit fixes: EdgeSave, NarrowRecovery C2/C4/C5/M1, LivenessGuard C3, CastMeter M10, OCR M9, Config v6 & UI", TestV1010AuditAndSafeguards);
        Run("Boss gimmicks & off-target dimming: Apex tints, Dreadfin black, translucent tracks, -70% shrink & stagger guard", TestBossGimmicksAndOffTargetDimming);
        Run("Halibut Harpoon dual-skin tracking (indigo + emerald), edge-groove immunity & '!' dual-cover gimmick", TestHalibutHarpoonTrackingAndGimmick);
        Run("Stellarwave Melody gradient bar, white note target (piano-immune) & 12-sign Zodiac Wheel solver", TestStellarwaveTrackingAndZodiacSolver);
        Run("Calibrated Custom UI library (Nevermoor, Lemonade, Polaris, Darkheart, placeholders) & Config v7 migration", TestCalibratedCustomUiLibraryProfiles);
        Run("Auto-Find Box (client defaults, visual bar snap, idle rejection, Shake expand & Config v8)", TestBoxAutoFinderAndConfigV8);
        Run("Auto-Find Box ignores bait text and only locks on a level bar", TestAutoFindIgnoresTextAndTilt);
        Run("Custom UI: bait text and scenery do not start a fight, drawn bars do", TestCustomBarCheck);
        Run("Settings: a damaged file comes back from the last good save", TestDamagedSettingsComeBack);
        Run("Whole loop: catches fish while the bar shakes and never casts during a fight", () => loops["TestLoopCatchesFish"].GetAwaiter().GetResult());
        Run("Whole loop: pauses without Roblox in front and goes on afterwards", () => loops["TestLoopPausesWithoutFocus"].GetAwaiter().GetResult());
        Run("Whole loop: goes on by itself after Roblox was closed and opened again", () => loops["TestLoopSurvivesRobloxRestart"].GetAwaiter().GetResult());
        Run("Whole loop: leaves another open Roblox alone when Fisch is closed", () => loops["TestLoopLeavesOtherRobloxAlone"].GetAwaiter().GetResult());
        Run("Whole loop: slows down and then stops when nothing ever bites", () => loops["TestLoopGivesUpWithoutBites"].GetAwaiter().GetResult());
        Run("Whole loop: never puts the rod away when fish just do not bite", () => loops["TestLoopKeepsRodInHand"].GetAwaiter().GetResult());
        Run("Whole loop: takes the rod back within seconds after the game put it away", () => loops["TestLoopTakesRodBack"].GetAwaiter().GetResult());
        Run("Whole loop: does not cast into a fight whose bar is covered by an effect", () => loops["TestLoopStaysInCoveredFight"].GetAwaiter().GetResult());
        Run("Whole loop: Ultra Fast Catch casts as soon as the hotbar is back", () => loops["TestLoopCastsAtOnce"].GetAwaiter().GetResult());
        Run("Whole loop: Ultra Fast Catch sets the cast hold and never shakes", () => loops["TestUltraFastSetsCastAndShake"].GetAwaiter().GetResult());
        Run("Whole loop: still fishes and takes the rod back when the hotbar cannot be seen", () => loops["TestLoopWorksWithoutHotbar"].GetAwaiter().GetResult());
        Run("Whole loop: holds the bar in place while only the fish marker is hidden", () => loops["TestLoopFollowsWithoutFishMarker"].GetAwaiter().GetResult());
        Run("Whole loop: finishes a fight that lasts longer than the catch limit", () => loops["TestLoopFinishesLongFight"].GetAwaiter().GetResult());
        Run("Whole loop: the log tells a lost fish from a caught one", () => loops["TestLoopReportsResult"].GetAwaiter().GetResult());
        Run("Hotbar watch: learns from a cast and tells shown, gone and covered apart", TestHotbarWatch);
        Run("Moving bar: tilted, shifted and clawed Default UI bar stays readable (720p/1080p/1440p)", TestMovingBarStaysReadable);

        Console.WriteLine();
        Console.WriteLine(string.Format("=== FischMacroTests: {0} passed, {1} failed, {2} skipped ===", _passed, _failed, _skipped));
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        if (_only != null && !name.Contains(_only)) return;
        try
        {
            if ((test == TestRealWikiCustomUiImages && ResolveWikiAsset("ui_images") == null) ||
                (test == TestRealFabulousRodAbilityGif && ResolveWikiAsset(@"effect_gallery\Fabulous Rod Ability.gif") == null) ||
                (test == TestLiveWinRtOcr && RodOcrDetector.GetAvailableLanguageTag() == null))
            {
                Console.WriteLine("  [SKIP] " + name + " (missing local fixture or OCR language)");
                _skipped++;
                return;
            }
            test();
            _passed++;
            Console.WriteLine("  [PASS] " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message);
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new Exception(msg);
    }

    private static void TestCatalog()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        Assert(cat.Count >= 80 && cat.Count <= 110, "Expected Default UI + ~84 Custom UIs, got " + cat.Count);
        Assert(cat[0].Name == RodProfile.DefaultUiName, "First profile must be Default UI, got " + cat[0].Name);
        int customCount = cat.Count(r => r.HasCustomUi);
        Assert(customCount >= 80, "Expected >= 80 Custom UI entries, got " + customCount);

        var apollo = cat.FirstOrDefault(r => r.Name == "Apollo's Sunshot");
        Assert(apollo != null && apollo.DetectionFps == 60, "Apollo's Sunshot missing or bad default DetectionFps");

        var astraeus = cat.FirstOrDefault(r => r.Name == "Astraeus Serenade");
        Assert(astraeus != null && astraeus.SkipShake && astraeus.AdaptiveDimming && astraeus.DetectionFps == 90,
            "Astraeus Serenade should default to SkipShake=true, AdaptiveDimming=true, 90 FPS");

        var polaris = cat.FirstOrDefault(r => r.Name == "Polaris Serenade");
        Assert(polaris != null && polaris.HasCustomUi, "Polaris Serenade missing");

        // Verify per-rod custom color, tolerance & DetectionFps override merges cleanly
        var customDef = RodCatalog.CreateDefaultUiProfile();
        customDef.TargetLineTolerance = 14;
        customDef.DetectionFps = 90;
        var merged = RodCatalog.BuildMergedCatalog(new[] { customDef });
        Assert(merged[0].TargetLineTolerance == 14 && merged[0].DetectionFps == 90, "User override on Default UI failed to merge");
    }

    private static void TestOcrFuzzyMatcher()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);

        var m1 = RodCatalog.MatchFromOcrLines(new[] { "1", "Onirifa1x", "Bag" }, cat);
        Assert(m1 != null && !m1.MappedToDefaultUi && m1.Rod.Name == "Onirifalx", "Expected Onirifalx, got " + (m1 != null ? m1.Rod.Name : "null"));

        var m2 = RodCatalog.MatchFromOcrLines(new[] { "Apoll0s Sunshot" }, cat);
        Assert(m2 != null && !m2.MappedToDefaultUi && m2.Rod.Name == "Apollo's Sunshot", "Expected Apollo's Sunshot, got " + (m2 != null ? m2.Rod.Name : "null"));

        var m3 = RodCatalog.MatchFromOcrLines(new[] { "2  Wingripper  [Equipped]" }, cat);
        Assert(m3 != null && !m3.MappedToDefaultUi && m3.Rod.Name == "Wingripper", "Expected Wingripper, got " + (m3 != null ? m3.Rod.Name : "null"));

        // Standard rod without Custom UI MUST automatically map to Default UI!
        var mStd = RodCatalog.MatchFromOcrLines(new[] { "1  Trident Rod" }, cat);
        Assert(mStd != null && mStd.MappedToDefaultUi && mStd.Rod.Name == RodProfile.DefaultUiName && mStd.DetectedRodName == "Trident Rod",
            "Expected Trident Rod -> Default UI, got " + (mStd != null ? (mStd.DetectedRodName + " -> " + mStd.Rod.Name) : "null"));
    }

    private static void TestConfigSafetyInvariant()
    {
        var def = new MacroConfig();
        Assert(!def.ShowLivePreview && !def.ShowActivityLog, "Tracking Monitor & Activity Log must default to OFF");
        var cfg = new MacroConfig { DeadzonePx = 3.0, PdClamp = 2.0 };
        cfg.Sanitize();
        Assert(cfg.PdClamp >= cfg.DeadzonePx + 5.0, "PdClamp must be >= DeadzonePx + 5, got " + cfg.PdClamp);
    }

    private static void TestStrayPixelImmunity()
    {
        var rod = RodCatalog.BuildMergedCatalog(null)[0]; // Default Standard Bar
        var tracker = new FishingTracker();

        using (var bmp = new Bitmap(800, 40, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(38, 40, 46)); // Track
                // Slider box at x=200..360 (center=280)
                using (var br = new SolidBrush(Color.FromArgb(241, 241, 241)))
                    g.FillRectangle(br, 200, 6, 160, 28);
                // Target line at x=480 (width 6)
                using (var br = new SolidBrush(Color.FromArgb(67, 75, 91)))
                    g.FillRectangle(br, 477, 2, 6, 36);
                // Stray bright glare pixels at far edges (would completely break IRUS np.min/np.max!)
                using (var br = new SolidBrush(Color.White))
                {
                    g.FillRectangle(br, 10, 10, 4, 15);
                    g.FillRectangle(br, 760, 10, 4, 15);
                }
            }

            var f = tracker.AnalyzeFishFrame(bmp, rod, false, 1.0);
            Assert(f.BoxFound, "Box not found");
            Assert(f.TargetFound, "Target not found");
            Assert(Math.Abs(f.BoxCenterX - 280.0) <= 3.0, "BoxCenterX skewed by stray pixels: " + f.BoxCenterX);
            Assert(Math.Abs(f.BoxLengthPx - 160.0) <= 4.0, "BoxLengthPx skewed: " + f.BoxLengthPx);
            Assert(Math.Abs(f.TargetLineX - 480.0) <= 3.0, "TargetLineX wrong: " + f.TargetLineX);
        }
    }

    private static void TestScreenDimmingAndAstraeus()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        var astraeus = cat.FirstOrDefault(r => r.Name == "Astraeus Serenade");
        Assert(astraeus != null, "Astraeus Serenade missing");
        var tracker = new FishingTracker();

        // Simulate Roblox screen darkening by 32% (dimFactor = 0.68) during reeling!
        const double dim = 0.68;
        using (var bmp = new Bitmap(800, 40, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb((int)(0x2A * dim), (int)(0x1E * dim), (int)(0x36 * dim))); // Dimmed track
                // Dimmed Astraeus gold+violet slider box at x=220..420 (center=320)
                using (var br1 = new SolidBrush(Color.FromArgb((int)(0xDA * dim), (int)(0xC5 * dim), (int)(0x5C * dim))))
                    g.FillRectangle(br1, 220, 6, 100, 28);
                using (var br2 = new SolidBrush(Color.FromArgb((int)(0xA0 * dim), (int)(0x59 * dim), (int)(0xFF * dim))))
                    g.FillRectangle(br2, 320, 6, 100, 28);
                // Astraeus Serenade real in-game target line edge (#8C7A82) at x=560 (32% darker)
                using (var brT = new SolidBrush(Color.FromArgb((int)(0x8C * dim), (int)(0x7A * dim), (int)(0x82 * dim))))
                    g.FillRectangle(brT, 557, 2, 6, 36);
            }

            var f = tracker.AnalyzeFishFrame(bmp, astraeus, false, 1.0);
            Assert(f.TargetFound, "Astraeus dimmed target line NOT detected!");
            Assert(f.BoxFound, "Astraeus dimmed slider box NOT detected!");
            Assert(Math.Abs(f.BoxCenterX - 320.0) <= 4.0, "Dimmed BoxCenterX wrong: " + f.BoxCenterX);
            Assert(Math.Abs(f.TargetLineX - 560.0) <= 4.0, "Dimmed TargetLineX wrong: " + f.TargetLineX);
        }
    }

    private static void TestCenterLineOverlapBridge()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        var astraeus = cat.FirstOrDefault(r => r.Name == "Astraeus Serenade");
        var tracker = new FishingTracker();

        // Fish target line (14px wide) sits DEAD-CENTER on top of the 200px slider bar (x=250..450, center=350)!
        using (var bmp = new Bitmap(800, 40, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(0x2A, 0x1E, 0x36));
                using (var br1 = new SolidBrush(Color.FromArgb(0xDA, 0xC5, 0x5C)))
                    g.FillRectangle(br1, 250, 6, 200, 28);
                // Wide 14px target line dead-center at x=343..357 splitting the box!
                using (var brT = new SolidBrush(Color.FromArgb(0x8C, 0x7A, 0x82)))
                    g.FillRectangle(brT, 343, 2, 14, 36);
            }

            var f = tracker.AnalyzeFishFrame(bmp, astraeus, true, 1.0);
            Assert(f.BoxFound && f.TargetFound, "Center-overlap failed to detect box/target");
            Assert(Math.Abs(f.BoxLengthPx - 200.0) <= 6.0, "Box split in half by centered fish line! Len=" + f.BoxLengthPx);
            Assert(Math.Abs(f.BoxCenterX - 350.0) <= 4.0, "BoxCenterX off when fish centered: " + f.BoxCenterX);
            Assert(Math.Abs(f.TargetLineX - 350.0) <= 4.0, "TargetLineX off: " + f.TargetLineX);
        }
    }

    private static void TestNoFalseTriggerWhileIdle()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        var astraeus = cat.FirstOrDefault(r => r.Name == "Astraeus Serenade");
        var tracker = new FishingTracker();

        // Simulate noisy ocean water + rock edges in FishArea while NO fishing bar is on screen!
        using (var bmp = new Bitmap(800, 40, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(20, 65, 110)); // Ocean blue
                using (var rock = new SolidBrush(Color.FromArgb(95, 105, 120)))
                    g.FillRectangle(rock, 300, 0, 120, 40);
                using (var foam = new SolidBrush(Color.FromArgb(200, 225, 240)))
                    g.FillRectangle(foam, 520, 0, 6, 40); // Sharp contrast vertical line!
            }
            // allowContrastFallback = false (IDLE check) MUST NOT false-trigger!
            var f = tracker.AnalyzeFishFrame(bmp, astraeus, false, 1.0, false);
            Assert(!f.TargetFound || !f.BoxFound, "IDLE check false-triggered on background water/rocks!");
        }
    }

    private static void TestNaturalHumanCadenceNoSpam()
    {
        var rod = RodCatalog.BuildMergedCatalog(null)[0];
        var tracker = new FishingTracker();
        var cfg = new MacroConfig { Kp = 1.45, Kd = 0.28, DerivativeSmoothing = 0.50, DeadzonePx = 1.8, MinSwitchIntervalMs = 50, PdClamp = 45.0 };

        // Fish is dead-center (error = 0px) — 10ms later it MUST NOT spam-flip back and forth!
        var centered = new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 400, BoxLengthPx = 180, TargetLineX = 400 };
        var o1 = tracker.ComputePdControl(centered, rod, cfg, 0.011, false, 1.000); // switches to true at t=1.000
        Assert(o1.ShouldHold, "Expected initial hover switch to HOLD");
        var o2 = tracker.ComputePdControl(centered, rod, cfg, 0.011, true, 1.015);  // only 15ms elapsed (< 50ms) -> stays HOLD!
        Assert(o2.ShouldHold, "Spam-flipped after only 15ms when centered!");
        var o3 = tracker.ComputePdControl(centered, rod, cfg, 0.011, true, 1.060);  // 60ms elapsed (>= 50ms) -> cleanly releases!
        Assert(!o3.ShouldHold, "Expected smooth natural release after 60ms dwell!");
    }

    private static void TestTrackingGap()
    {
        var config = new MacroConfig();
        var rod = RodCatalog.CreateDefaultUiProfile();
        var tracker = new FishingTracker();
        var frame = new TrackingFrameResult
        {
            FrameWidth = 776, TargetFound = true, BoxFound = true,
            BoxLengthPx = 200, BoxCenterX = 340, TargetLineX = 520
        };
        var first = tracker.ComputePdControl(frame, rod, config, 1 / 60.0, false, 1.0);
        Assert(first.ShouldHold, "An observed fish on the right should hold the bar");
        frame.BoxCenterX = 360;
        var resumed = tracker.ComputePdControl(frame, rod, config, 1 / 60.0, false, 1.22);
        Assert(resumed.ShouldHold, "Reacquisition must not treat 220 ms of movement as one frame");
        frame.TargetFound = false;
        var missing = tracker.ComputePdControl(frame, rod, config, 1 / 60.0, true, 1.24);
        Assert(!missing.ShouldHold, "Missing target must not keep mouse down");
    }

    private static void TestPdController()
    {
        var tracker = new FishingTracker();
        var cfg = new MacroConfig { Kp = 1.15, Kd = 0.09, DerivativeSmoothing = 0.35, DeadzonePx = 3.0, PdClamp = 30.0, BoundaryMarginFactor = 0.55 };
        var rod = RodCatalog.BuildMergedCatalog(null)[0];

        // Fish to the right -> HOLD
        var fRight = new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 300, BoxLengthPx = 150, TargetLineX = 420 };
        var o1 = tracker.ComputePdControl(fRight, rod, cfg, 0.016, false);
        Assert(o1.ShouldHold, "Expected HOLD when fish is right of box");

        // Tiny 1px jitter in next frame (at 120 FPS = 0.0083s) must NOT flip sign to RELEASE!
        var fJitter = new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 301, BoxLengthPx = 150, TargetLineX = 420 };
        var o2 = tracker.ComputePdControl(fJitter, rod, cfg, 0.0083, true);
        Assert(o2.ShouldHold, "1px jitter flipped HOLD to RELEASE (derivative explosion!)");

        // Predictive braking: bar rushing rapidly toward fish from left -> brakes (RELEASE) BEFORE overshooting center!
        var tBrake = new FishingTracker();
        var cfgBrake = new MacroConfig { Kp = 1.45, Kd = 0.28, DerivativeSmoothing = 0.60, DeadzonePx = 1.2, MinSwitchIntervalMs = 20, PdClamp = 45.0, BoundaryMarginFactor = 0.50 };
        tBrake.ComputePdControl(new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 355, BoxLengthPx = 180, TargetLineX = 400 }, rod, cfgBrake, 0.011, true, 1.000);
        var oBrake = tBrake.ComputePdControl(new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 385, BoxLengthPx = 180, TargetLineX = 400 }, rod, cfgBrake, 0.011, true, 1.040);
        Assert(!oBrake.ShouldHold, "Expected predictive braking (RELEASE) before overshooting center!");

        // Fish near left wall -> BoundaryLeft override -> RELEASE
        var fWallL = new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 120, BoxLengthPx = 150, TargetLineX = 40 };
        var o3 = tracker.ComputePdControl(fWallL, rod, cfg, 0.016, true);
        Assert(!o3.ShouldHold && o3.ModeLabel == "BoundaryLeft", "Expected BoundaryLeft release");

        // Fish near right wall -> BoundaryRight override -> HOLD
        var fWallR = new TrackingFrameResult { FrameWidth = 800, TargetFound = true, BoxFound = true, BoxCenterX = 680, BoxLengthPx = 150, TargetLineX = 760 };
        var o4 = tracker.ComputePdControl(fWallR, rod, cfg, 0.016, false);
        Assert(o4.ShouldHold && o4.ModeLabel == "BoundaryRight", "Expected BoundaryRight hold");
    }

    private static void TestShakeDetector1080p()
    {
        using (var bmp = new Bitmap(900, 500, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(20, 45, 75));
                // Random 2px sky glare speckle at top-left (must be ignored!)
                g.FillRectangle(Brushes.White, 12, 12, 2, 2);
                // 1080p Shake circle at (520, 290) with radius 38px (diameter 76px — IRUS minRadius=50 MISSES this!)
                using (var pen = new Pen(Color.White, 5f))
                    g.DrawEllipse(pen, 520 - 38, 290 - 38, 76, 76);
                using (var fnt = new Font("Segoe UI", 12, FontStyle.Bold))
                    g.DrawString("SHAKE", fnt, Brushes.White, 492, 280);
            }

            var res = FishingTracker.DetectShakeButton(bmp, ShakeClickType.AutoScaledCircle, 1080);
            Assert(res.Found, "1080p 38px Shake circle was not detected!");
            Assert(Math.Abs(res.LocalX - 520) <= 12 && Math.Abs(res.LocalY - 290) <= 12,
                string.Format("Shake center off: ({0},{1}) vs (520,290)", res.LocalX, res.LocalY));
        }
    }

    private static void TestBarImageAnalyzer()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        using (var bmp = new Bitmap(900, 150, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(14, 16, 22));
                // Main track band at y=55..95
                using (var tr = new SolidBrush(Color.FromArgb(30, 34, 48)))
                    g.FillRectangle(tr, 40, 55, 820, 40);
                // Custom pink-purple slider box at x=240..540
                using (var bx = new SolidBrush(Color.FromArgb(235, 173, 246)))
                    g.FillRectangle(bx, 240, 58, 300, 34);
                // Black target line at x=660
                using (var tl = new SolidBrush(Color.FromArgb(4, 4, 4)))
                    g.FillRectangle(tl, 656, 52, 8, 46);
            }

            var res = BarImageAnalyzer.Analyze(bmp, cat);
            Assert(res.Success && res.HasSliderBox && res.HasTargetLine, "BarImageAnalyzer failed: " + res.Summary);
            Assert(Math.Abs(res.TargetLineX - 660) <= 10, "TargetLineX off: " + res.TargetLineX);
            Assert(RodProfile.ColorDistance(res.BoxColor1, 0xEBADF6) < 25.0, "BoxColor1 off: " + RodProfile.ToHex(res.BoxColor1));
        }
    }

    private static void TestLiveWinRtOcr()
    {
        if (RodOcrDetector.GetAvailableLanguageTag() == null)
        {
            Console.WriteLine("    (WinRT OCR language unavailable on host — skipped live OCR assertion)");
            return;
        }
        var cat = RodCatalog.BuildMergedCatalog(null);
        using (var bmp = new Bitmap(600, 120, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(18, 22, 30));
                using (var fnt = new Font("Segoe UI", 22, FontStyle.Bold))
                    g.DrawString("Apollo's Sunshot", fnt, Brushes.White, 80, 40);
            }
            var res = RodOcrDetector.DetectRodFromBitmapAsync(bmp, cat).GetAwaiter().GetResult();
            Assert(res.BestMatch != null && res.BestMatch.Rod.Name == "Apollo's Sunshot",
                "Live WinRT OCR failed to match Apollo's Sunshot: " + res.StatusMessage);
        }
    }

    private static string ResolveWikiAsset(string relativePath)
    {
        string envRoot = Environment.GetEnvironmentVariable("FISCH_WIKI_DIR");
        if (!string.IsNullOrWhiteSpace(envRoot))
        {
            string p = Path.Combine(envRoot, relativePath);
            if (File.Exists(p) || Directory.Exists(p)) return p;
        }
        string localFixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "tests", "fixtures", "fisch_wiki", relativePath);
        if (File.Exists(localFixture) || Directory.Exists(localFixture)) return localFixture;
        return null;
    }

    private static string ResolveTestDataFile(string fileName)
    {
        string p1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "tests", fileName);
        if (File.Exists(p1)) return p1;
        string p2 = Path.Combine("tests", fileName);
        if (File.Exists(p2)) return p2;
        return null;
    }

    private static void TestRealWikiCustomUiImages()
    {
        string wikiImgDir = ResolveWikiAsset("ui_images");
        if (string.IsNullOrEmpty(wikiImgDir) || !Directory.Exists(wikiImgDir)) return;
        var cat = RodCatalog.BuildMergedCatalog(null);
        string[] samples = { "Apollo's Sunshot UI.png", "Onirifalx UI.png", "Chrysalis UI.png", "Blade Of Glorp UI.png", "Rainbow Cluster Rod UI.png" };
        int ok = 0;
        foreach (var s in samples)
        {
            string p = Path.Combine(wikiImgDir, s);
            if (!File.Exists(p)) continue;
            using (var bmp = new Bitmap(p))
            {
                var r = BarImageAnalyzer.Analyze(bmp, cat);
                Assert(r.Success, "Real Wiki image failed: " + s + " -> " + r.Summary);
                ok++;
            }
        }
        Assert(ok > 0, "No sample Wiki images checked");
    }

    private static void TestBoxAnchoredInstantDetection()
    {
        // Even in IDLE (allowContrastFallback=false), when a Custom UI's Slider Box is visible by anchor color
        // AND the thin Target Line shifted +60 RGB (e.g. glow/particles/lighting), Box-Anchored Contrast must lock
        // onto the REAL target line on Frame 1 AND never confuse the slider box's own edge for the target line!
        var rod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");
        var tracker = new FishingTracker();
        using (var bmp = new Bitmap(760, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(42, 30, 54)); // Track #2A1E36
            // Slider box (gold + violet) at x=160..360
            using (var b1 = new SolidBrush(Color.FromArgb(218, 197, 92))) g.FillRectangle(b1, 160, 4, 100, 28);
            using (var b2 = new SolidBrush(Color.FromArgb(160, 89, 255))) g.FillRectangle(b2, 260, 4, 100, 28);
            // Fish target line shifted way off from #948163 -> bright cyan-white (230, 240, 255) at x=540
            using (var t = new SolidBrush(Color.FromArgb(230, 240, 255))) g.FillRectangle(t, 538, 2, 5, 32);

            var frame = tracker.AnalyzeFishFrame(bmp, rod, false, 1.0, false);
            Assert(frame.BoxFound && frame.BoxPixelCount >= 400, "Box must be detected by anchor colors");
            Assert(frame.TargetFound, "Target line must lock on Frame 1 via Box-Anchored Contrast even when color shifted");
            Assert(Math.Abs(frame.TargetLineX - 540) <= 6.0, "Target line must NOT hit box edge (got " + frame.TargetLineX + ")");
        }
    }

    private static void TestDimmingLumaAndConfigMigration()
    {
        // 1. Verify ComputeMeanLuma accurately detects >=15% screen dimming drop
        byte[] bright = new byte[120 * 60 * 4];
        byte[] dimmed = new byte[120 * 60 * 4];
        for (int i = 0; i < bright.Length; i += 4)
        {
            bright[i] = 160; bright[i + 1] = 160; bright[i + 2] = 160; bright[i + 3] = 255;
            dimmed[i] = 120; dimmed[i + 1] = 120; dimmed[i + 2] = 120; dimmed[i + 3] = 255;
        }
        double l1 = NativeMethods.FastScreenCapture.ComputeMeanLuma(bright, 120, 60, 120 * 4, 4);
        double l2 = NativeMethods.FastScreenCapture.ComputeMeanLuma(dimmed, 120, 60, 120 * 4, 4);
        double drop = (l1 - l2) / l1;
        Assert(drop > 0.20 && drop < 0.30, "Expected ~25% luma drop, got " + (drop * 100.0).ToString("0.0") + "%");

        // 2. Verify legacy v1 MacroConfig migrates cleanly to v6 while preserving FishArea
        var oldCfg = new MacroConfig
        {
            ConfigVersion = 0,
            FishArea = new ScreenRect(573, 906, 776, 36),
            CastHoldSeconds = 0.55,
            Kp = 0.85,
            Kd = 0.12,
            MinSwitchIntervalMs = 0,
            NoBiteRecastTimeoutSeconds = 0,
            EnableScreenDimWatchdog = false,
            CustomRods = new List<RodProfile>
            {
                new RodProfile { Name = "Astraeus Serenade", TargetLineColor = 0x948163, TargetLineTolerance = 16, BoxColorTolerance = 16 }
            }
        };
        oldCfg.MigrateIfNeeded();
        oldCfg.Sanitize();
        Assert(oldCfg.ConfigVersion == 8, "ConfigVersion should upgrade to 8");
        Assert(oldCfg.FishArea.X == 573 && oldCfg.FishArea.Width == 776, "Calibrated FishArea must be preserved");
        Assert(Math.Abs(oldCfg.CastHoldSeconds - 0.95) < 0.01, "Short 0.55s CastHoldSeconds should upgrade to 0.95s");
        Assert(Math.Abs(oldCfg.NoBiteRecastTimeoutSeconds - 7.5) < 0.01, "NoBiteRecastTimeoutSeconds should default to 7.5s");
        Assert(Math.Abs(oldCfg.PostCatchDelaySeconds - 1.6) < 0.01, "PostCatchDelaySeconds should default to 1.6s");
        Assert(Math.Abs(oldCfg.MaxCatchTimeoutSeconds - 90.0) < 0.1, "MaxCatchTimeoutSeconds should default to 90s");
        Assert(oldCfg.MinSwitchIntervalMs == 75, "MinSwitchIntervalMs should upgrade to physics-calibrated 75ms");
        Assert(oldCfg.EnableScreenDimWatchdog, "EnableScreenDimWatchdog should default to true");
        Assert(oldCfg.Kp >= 1.40, "Legacy sluggish Kp=0.85 should upgrade to 1.45");
        Assert(oldCfg.CustomRods[0].TargetLineColor == 0x8C7A82, "Astraeus Serenade target color should upgrade to #8C7A82");
        Assert(oldCfg.CustomRods[0].TargetLineTolerance == 26 && oldCfg.CustomRods[0].BoxColorTolerance == 26,
            "Astraeus Serenade tolerances should upgrade from 16 to 26");
    }

    private static void TestAuditedSafeguards()
    {
        // 1. Default UI must NOT false-trigger FISHING in IDLE on bright white ocean foam/waves (no dark track present!)
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var tracker = new FishingTracker();
        using (var bmp = new Bitmap(760, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(40, 120, 175)); // Bright ocean blue (NOT dark track!)
            using (var foam = new SolidBrush(Color.FromArgb(245, 245, 248)))
                g.FillRectangle(foam, 120, 4, 210, 28); // White sea foam matching Default UI box color
            using (var rock = new SolidBrush(Color.FromArgb(25, 30, 35)))
                g.FillRectangle(rock, 500, 0, 5, 36); // Random vertical pier post
            var frame = tracker.AnalyzeFishFrame(bmp, defRod, false, 1.0, false);
            Assert(!frame.TargetFound, "Default UI must NOT synthesize contrast target line on bright ocean without dark track!");
        }

        // 2. Off-screen FishArea/ShakeArea automatically recovers on Sanitize()
        var cfg = new MacroConfig
        {
            FishArea = new ScreenRect(99999, 99999, 500, 40),
            ShakeArea = new ScreenRect(-50000, -50000, 400, 400)
        };
        cfg.Sanitize();
        Assert(cfg.FishArea.X < 10000 && cfg.FishArea.X >= -4000, "Off-screen FishArea must reset cleanly");
        Assert(cfg.ShakeArea.X > -10000, "Off-screen ShakeArea must reset cleanly");

        // 3. Unrecognized hotkey string returns 0 (never collides with '\' UI Navigation key!)
        Assert(NativeMethods.CharToVk("INVALID_KEY_XYZ") == 0, "Unknown hotkey must return 0, not backslash");
        Assert(NativeMethods.CharToVk("ESC") == 0x1B, "ESC should map to VK_ESCAPE");
        Assert(NativeMethods.CharToNavVk("INVALID") == 0xDC, "Nav fallback should still default to backslash");
    }

    private static void TestDualEdgeHollowBarTracking()
    {
        // Reproduces real in-game Astraeus Serenade hollow bar (dark purple interior, gold left edge+<,
        // violet right edge+>, bright lavender star in center, thin vertical fish target line at x=430)
        var rod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");
        var tracker = new FishingTracker();
        using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(37, 30, 46)); // Track #251E2E
            // Hollow dark-purple bar interior x=50..550 (width=500, center=300)
            using (var interior = new SolidBrush(Color.FromArgb(47, 29, 57))) g.FillRectangle(interior, 50, 2, 500, 32);
            // Gold left border (x=50..51) + gold '<' chevron at x=72..92
            using (var gold = new SolidBrush(Color.FromArgb(218, 197, 92)))
            {
                g.FillRectangle(gold, 50, 0, 2, 36);
                g.FillRectangle(gold, 72, 10, 14, 16);
            }
            // Violet right border (x=549..550) (even WITHOUT '>' chevron visible, as when moving left!)
            using (var vio = new SolidBrush(Color.FromArgb(160, 89, 255)))
                g.FillRectangle(vio, 549, 0, 2, 36);
            // Fish target line at x=430 (warm-gold border + dark core)
            using (var t = new SolidBrush(Color.FromArgb(148, 129, 99))) g.FillRectangle(t, 428, 0, 5, 36);

            var f = tracker.AnalyzeFishFrame(bmp, rod, false, 1.0, false);
            Assert(f.BoxFound, "Dual-Edge hollow bar not detected");
            Assert(f.TrackingMode == "DualEdgeSpan", "Expected DualEdgeSpan, got " + f.TrackingMode);
            Assert(Math.Abs(f.BoxLengthPx - 500.0) <= 6.0, "Expected 500px full bar width, got " + f.BoxLengthPx);
            Assert(Math.Abs(f.BoxCenterX - 300.0) <= 4.0, "BoxCenterX must be ~300 (not teleported to chevron), got " + f.BoxCenterX);
            Assert(f.TargetFound && Math.Abs(f.TargetLineX - 430.0) <= 4.0, "TargetLineX must lock onto 430, got " + f.TargetLineX);
        }
    }

    private static void TestNoGhostTargetOnEmptyPostCatchScreen()
    {
        // Reproduces exact post-catch screen where the bar disappeared (no box, no track),
        // leaving behind a gray/mauve dock/hotbar patch that matches TargetLineColor (#8C7A82).
        // Even with allowContrastFallback=true (still in FISHING state!), both BoxFound AND TargetFound
        // MUST immediately become FALSE so catch finishes cleanly and Auto-Cast triggers!
        var rod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");
        var tracker = new FishingTracker();

        // Frame 1: real active fishing bar (populates tracker cache)
        using (var active = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(active))
        {
            g.Clear(Color.FromArgb(37, 30, 46));
            using (var gold = new SolidBrush(Color.FromArgb(218, 197, 92))) g.FillRectangle(gold, 50, 0, 3, 36);
            using (var vio = new SolidBrush(Color.FromArgb(160, 89, 255))) g.FillRectangle(vio, 550, 0, 3, 36);
            using (var t = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(t, 410, 0, 5, 36);
            var f1 = tracker.AnalyzeFishFrame(active, rod, true, 1.00, true);
            Assert(f1.BoxFound && f1.TargetFound, "Active bar should be detected before catch ends");
        }

        // Frame 2: catch just ended -> ocean/dock background with gray-mauve patch matching #8C7A82 at x=289!
        using (var empty = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(empty))
        {
            g.Clear(Color.FromArgb(32, 95, 135)); // Ocean water (TrackCoverage = 0%)
            using (var dockPatch = new SolidBrush(Color.FromArgb(140, 122, 130)))
                g.FillRectangle(dockPatch, 285, 0, 12, 36); // Exact TargetLineColor on empty screen!
            var f2 = tracker.AnalyzeFishFrame(empty, rod, false, 1.05, true);
            Assert(!f2.BoxFound, "Empty post-catch screen must NOT report cached/phantom BoxFound");
            Assert(!f2.TargetFound, "Empty post-catch screen must NOT report phantom TargetFound!");
        }
    }

    private static void TestClosedLoopFischPhysicsSmallRod()
    {
        // Closed-loop 2nd-order Fisch physics simulation for a TINY 140px non-OP rod (Control ~0.00)
        // Track width = 776px, real measured accel = +/-1050 px/s^2, 30ms input delay, erratic darting fish!
        var cfg = new MacroConfig();
        var rod = RodCatalog.CreateDefaultUiProfile();
        var tracker = new FishingTracker();

        const double trackW = 776.0;
        const double boxLen = 140.0;
        const double accel = 1050.0;
        const double dt = 1.0 / 90.0;

        double boxX = trackW * 0.5;
        double boxV = 0.0;
        bool holding = false;
        var delayedInputs = new Queue<bool>();
        for (int i = 0; i < 3; i++) delayedInputs.Enqueue(false); // ~33ms Roblox render/input lag

        int totalSteps = (int)(12.0 / dt);
        int insideBarSteps = 0;
        double lastSwitchT = 0.0;
        var pulseDursMs = new List<double>();
        double absErrSum = 0.0;

        for (int step = 0; step < totalSteps; step++)
        {
            double t = step * dt;
            // Realistic aggressive Fisch darting trajectory (continuous fast sweeps up to ~360 px/s across the bar!)
            double targetX = 388.0
                + 185.0 * Math.Sin(t * 1.15)
                + 85.0 * Math.Sin(t * 2.35 + 0.7)
                + 35.0 * Math.Cos(t * 3.6);
            targetX = Math.Max(70.0, Math.Min(trackW - 70.0, targetX));

            var frame = new TrackingFrameResult
            {
                FrameWidth = (int)trackW,
                FrameHeight = 36,
                TargetFound = true,
                TargetLineX = targetX,
                BoxFound = true,
                BoxCenterX = boxX,
                BoxLengthPx = boxLen,
                BoxLeftX = boxX - boxLen * 0.5,
                BoxRightX = boxX + boxLen * 0.5
            };

            var pd = tracker.ComputePdControl(frame, rod, cfg, dt, holding, t);
            if (pd.ShouldHold != holding)
            {
                if (lastSwitchT > 0) pulseDursMs.Add((t - lastSwitchT) * 1000.0);
                lastSwitchT = t;
                holding = pd.ShouldHold;
            }

            // Apply 33ms delayed input to real 2nd-order inertial bar physics
            delayedInputs.Enqueue(holding);
            bool appliedHold = delayedInputs.Dequeue();
            double a = (appliedHold ? accel : -accel) - 0.8 * boxV;
            boxV += a * dt;
            boxX += boxV * dt;
            double minC = boxLen * 0.5;
            double maxC = trackW - boxLen * 0.5;
            if (boxX < minC) { boxX = minC; boxV = Math.Abs(boxV) * 0.25; }
            if (boxX > maxC) { boxX = maxC; boxV = -Math.Abs(boxV) * 0.25; }

            double err = Math.Abs(targetX - boxX);
            if (step > 45) // Ignore first 0.5s initial transient
            {
                absErrSum += err;
                if (err <= boxLen * 0.5) insideBarSteps++;
            }
        }

        int evalSteps = totalSteps - 46;
        double inBarPct = 100.0 * insideBarSteps / evalSteps;
        double avgErr = absErrSum / evalSteps;
        pulseDursMs.Sort();
        double medianPulse = pulseDursMs.Count > 0 ? pulseDursMs[pulseDursMs.Count / 2] : 0;

        Assert(inBarPct >= 93.0, string.Format("Tiny 140px rod stayed on fish only {0:0.1}% (avgErr={1:0.1}px, medPulse={2:0}ms)", inBarPct, avgErr, medianPulse));
        Assert(medianPulse >= 55.0, string.Format("Click pulses still too rapid/twitchy! median={0:0}ms", medianPulse));
    }

    private static void TestFabulousRodDimmedTracking()
    {
        var fab = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        Assert(fab != null, "Fabulous Rod missing from catalog");

        // Test BOTH Target INSIDE box (x=385) AND Target OUTSIDE box (x=150 on dark track) across 100% -> 25% bar dimming!
        double[] dimLevels = { 1.00, 0.70, 0.60, 0.50, 0.40, 0.30, 0.25 };
        double[] targetPositions = { 385.0, 150.0 };

        foreach (double targetX in targetPositions)
        {
            foreach (double dim in dimLevels)
            {
                var tracker = new FishingTracker();
                using (var bmp = new Bitmap(765, 40, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    // Dark track #1F1C1F
                    g.Clear(Color.FromArgb(31, 28, 31));
                    // Fabulous Rod pastel vertical gradient box at x=270..501 (center=385.5, width=232) dimmed by `dim`
                    using (var topBr = new SolidBrush(Color.FromArgb((int)(255 * dim), (int)(227 * dim), (int)(245 * dim))))
                        g.FillRectangle(topBr, 270, 4, 232, 16);
                    using (var botBr = new SolidBrush(Color.FromArgb((int)(235 * dim), (int)(238 * dim), (int)(249 * dim))))
                        g.FillRectangle(botBr, 270, 20, 232, 16);
                    // Subtle '<' and '>' arrows inside box edges (colored #A695A4 dimmed)
                    using (var arrBr = new SolidBrush(Color.FromArgb((int)(166 * dim), (int)(149 * dim), (int)(164 * dim))))
                    {
                        g.FillRectangle(arrBr, 288, 14, 14, 12);
                        g.FillRectangle(arrBr, 468, 14, 14, 12);
                    }
                    // Real dusty-rose fish Target Line (#E8C1D1, 8px wide)
                    using (var tgtBr = new SolidBrush(Color.FromArgb(232, 193, 209)))
                        g.FillRectangle(tgtBr, (int)(targetX - 4), 0, 8, 40);

                    // Test with isHoldingNow=true (the exact state where old ArrowFallback teleported BoxCenterX -232px left!)
                    var f = tracker.AnalyzeFishFrame(bmp, fab, true, 1.0, true);
                    Assert(f.BoxFound, string.Format("Fabulous box lost at dim={0:0.00} (tgt={1})", dim, targetX));
                    Assert(f.TrackingMode != "ArrowFallback", string.Format("Fabulous fell into ArrowFallback at dim={0:0.00}!", dim));
                    Assert(Math.Abs(f.BoxCenterX - 385.5) <= 5.0,
                        string.Format("Fabulous BoxCenterX wrong at dim={0:0.00} (tgt={1}): got {2:0.1} (mode={3})", dim, targetX, f.BoxCenterX, f.TrackingMode));
                    Assert(f.TargetFound, string.Format("Fabulous target lost at dim={0:0.00} (tgt={1})", dim, targetX));
                    Assert(Math.Abs(f.TargetLineX - targetX) <= 5.0,
                        string.Format("Fabulous TargetLineX polluted at dim={0:0.00} (true={1}): got {2:0.1}", dim, targetX, f.TargetLineX));
                }
            }
        }

        // Also test against the real Fischipedia Fabulous UI.png if present!
        string fabImg = ResolveWikiAsset(@"ui_images\Fabulous UI.png");
        if (!string.IsNullOrEmpty(fabImg) && File.Exists(fabImg))
        {
            using (var full = new Bitmap(fabImg))
            using (var crop = full.Clone(new Rectangle(115, 65, 765, 41), PixelFormat.Format24bppRgb))
            {
                var tracker = new FishingTracker();
                var f = tracker.AnalyzeFishFrame(crop, fab, true, 1.0, true);
                Assert(f.BoxFound && f.TargetFound, "Real Fabulous UI.png failed to detect box/target");
                Assert(Math.Abs(f.BoxCenterX - 385.5) <= 5.0, "Real Fabulous UI.png BoxCenterX off: " + f.BoxCenterX);
                Assert(Math.Abs(f.TargetLineX - 385.5) <= 6.0, "Real Fabulous UI.png TargetLineX off: " + f.TargetLineX);
            }
        }
    }

    private static void TestDefaultUiDimmedBarTracking()
    {
        var defRod = RodCatalog.CreateDefaultUiProfile();
        double[] dimLevels = { 0.55, 0.40, 0.28 };
        foreach (double dim in dimLevels)
        {
            var tracker = new FishingTracker();
            using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(38, 40, 46)); // Track #26282E
                int v = (int)Math.Round(241 * dim);
                using (var br = new SolidBrush(Color.FromArgb(v, v, v)))
                    g.FillRectangle(br, 240, 5, 200, 26); // Box center = 340
                using (var t = new SolidBrush(Color.FromArgb(67, 75, 91)))
                    g.FillRectangle(t, 520, 0, 6, 36); // Target at 523

                var f = tracker.AnalyzeFishFrame(bmp, defRod, true, 1.0, true);
                Assert(f.BoxFound && f.TrackingMode != "ArrowFallback",
                    string.Format("Default UI dimmed ({0:0.00}) failed or hit ArrowFallback (mode={1})", dim, f.TrackingMode));
                Assert(Math.Abs(f.BoxCenterX - 340.0) <= 5.0,
                    string.Format("Default UI dimmed ({0:0.00}) BoxCenterX wrong: {1:0.1}", dim, f.BoxCenterX));
                Assert(f.TargetFound && Math.Abs(f.TargetLineX - 523.0) <= 5.0,
                    string.Format("Default UI dimmed ({0:0.00}) TargetLineX wrong: {1:0.1}", dim, f.TargetLineX));
            }
        }
    }

    private static void TestNoRightSlamOvershoot()
    {
        var cfg = new MacroConfig();
        var fab = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        var tracker = new FishingTracker();

        // 1. Verify wide 388px (+20% 3-slash buff) bar does NOT prematurely lock BoundaryRight at x=605!
        var wideFrame = new TrackingFrameResult
        {
            FrameWidth = 776,
            FrameHeight = 36,
            TargetFound = true,
            TargetLineX = 605.0,
            BoxFound = true,
            BoxCenterX = 570.0,
            BoxLengthPx = 388.0
        };
        var wideOut = tracker.ComputePdControl(wideFrame, fab, cfg, 1.0 / 60.0, false, 0.5);
        Assert(wideOut.ModeLabel != "BoundaryRight", "Wide 388px bar prematurely locked BoundaryRight at x=605!");

        // 2. Closed-loop step-right response on 232px bar with real Fisch braking (a_hold=950, a_rel=750, 45ms lag, 60 FPS)
        tracker.ResetSession();
        const double trackW = 776.0;
        const double boxLen = 232.0;
        const double dt = 1.0 / 60.0;
        double boxX = 388.0;
        double boxV = 0.0;
        bool holding = false;
        var q = new Queue<bool>();
        for (int i = 0; i < 3; i++) q.Enqueue(false); // 50ms pipeline lag

        double maxRightOvershoot = 0.0;
        double settleErrSum = 0.0;
        int settleCount = 0;

        for (int step = 0; step < (int)(3.0 / dt); step++)
        {
            double t = step * dt;
            double targetX = t < 0.4 ? 388.0 : 560.0;
            var frame = new TrackingFrameResult
            {
                FrameWidth = (int)trackW,
                FrameHeight = 36,
                TargetFound = true,
                TargetLineX = targetX,
                BoxFound = true,
                BoxCenterX = boxX,
                BoxLengthPx = boxLen
            };
            var pd = tracker.ComputePdControl(frame, fab, cfg, dt, holding, t);
            holding = pd.ShouldHold;

            q.Enqueue(holding);
            bool app = q.Dequeue();
            double a = (app ? 950.0 : -750.0) - 0.4 * boxV;
            boxV += a * dt;
            boxX += boxV * dt;
            double minC = boxLen * 0.5;
            double maxC = trackW - boxLen * 0.5;
            if (boxX < minC) { boxX = minC; boxV = Math.Abs(boxV) * 0.25; }
            if (boxX > maxC) { boxX = maxC; boxV = -Math.Abs(boxV) * 0.25; }

            if (t >= 0.4)
            {
                if (boxX - 560.0 > maxRightOvershoot) maxRightOvershoot = boxX - 560.0;
                if (t >= 1.5)
                {
                    settleErrSum += Math.Abs(boxX - 560.0);
                    settleCount++;
                }
            }
        }

        double avgSettleErr = settleCount > 0 ? settleErrSum / settleCount : 999.0;
        Assert(maxRightOvershoot <= 12.0, string.Format("Right-side slam overshoot too high: +{0:0.1}px", maxRightOvershoot));
        Assert(avgSettleErr <= 5.0, string.Format("Steady-state settle oscillation too unstable: {0:0.1}px", avgSettleErr));
    }

    private static void TestSlashVfxImmunityRedBlueAndDiagonal()
    {
        var fab = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        Assert(fab != null, "Fabulous Rod missing");

        // Test 3 slash VFX overlays: Rage/Peppermint vivid RED, Piercing/Trident DARK BLUE, and diagonal white/pink slash!
        Color[] slashColors =
        {
            Color.FromArgb(245, 22, 26),  // Rage / Peppermint RED slash
            Color.FromArgb(18, 42, 210),  // Trident / Piercing DARK BLUE slash
            Color.FromArgb(255, 240, 248) // Bright diagonal white-pink slash
        };

        for (int s = 0; s < slashColors.Length; s++)
        {
            Color sc = slashColors[s];
            var tracker = new FishingTracker();

            // Prime 1 clean frame so temporal state matches active fishing
            using (var clean = new Bitmap(760, 40, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(clean))
            {
                g.Clear(Color.FromArgb(30, 28, 44));
                using (var br = new SolidBrush(Color.FromArgb(255, 227, 245)))
                    g.FillRectangle(br, 260, 4, 220, 32); // Center = 370
                using (var tb = new SolidBrush(Color.FromArgb(232, 193, 209)))
                    g.FillRectangle(tb, 160, 0, 8, 40); // Target = 164
                var f0 = tracker.AnalyzeFishFrame(clean, fab, true, 1.00, true);
                Assert(f0.BoxFound && f0.TargetFound, "Clean prime frame failed");
            }

            // Now overlay HEAVY slash VFX across BOTH the middle of the bar (28px wide!) AND diagonally across the track/target!
            using (var slashed = new Bitmap(760, 40, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(slashed))
            {
                g.Clear(Color.FromArgb(30, 28, 44));
                // Dimmed off-target bar #4F4D47 at x=260..480 (center=370)
                using (var br = new SolidBrush(Color.FromArgb(79, 77, 71)))
                    g.FillRectangle(br, 260, 4, 220, 32);
                // Real fish target line at x=164
                using (var tb = new SolidBrush(Color.FromArgb(232, 193, 209)))
                    g.FillRectangle(tb, 160, 0, 8, 40);

                // Heavy slash burst across middle of the bar (for red/blue: full height 28px; for white: thick diagonal)
                using (var pen = new Pen(sc, 7f))
                {
                    g.DrawLine(pen, 130, 0, 195, 40); // Diagonal slash across target line!
                    g.DrawLine(pen, 540, 0, 610, 40); // Extra diagonal slash on empty right track!
                }
                if (s < 2)
                {
                    // Full-height thick red/blue slash flash slicing straight through middle of bar!
                    using (var sbr = new SolidBrush(sc))
                        g.FillRectangle(sbr, 356, 0, 28, 40);
                }
                else
                {
                    using (var pen2 = new Pen(sc, 8f))
                        g.DrawLine(pen2, 340, 0, 400, 40);
                }

                var f1 = tracker.AnalyzeFishFrame(slashed, fab, true, 1.02, true);
                Assert(f1.BoxFound && f1.TrackingMode != "ArrowFallback",
                    string.Format("Slash #{0} broke box tracking (mode={1})", s, f1.TrackingMode));
                Assert(Math.Abs(f1.BoxCenterX - 370.0) <= 8.0,
                    string.Format("Slash #{0} skewed BoxCenterX: got {1:0.1} vs 370 (mode={2})", s, f1.BoxCenterX, f1.TrackingMode));
                Assert(f1.TargetFound && Math.Abs(f1.TargetLineX - 164.0) <= 10.0,
                    string.Format("Slash #{0} skewed TargetLineX: got {1:0.1} vs 164 (found={2})", s, f1.TargetLineX, f1.TargetFound));
            }
        }
    }

    private static void TestSemiTransparentTintedDimmedBars()
    {
        // Real Fisch control bars become semi-transparent when off-target, absorbing background tint:
        //  - Fabulous night ocean -> dark warm-gray #4F4D47
        //  - Ruinous Oath wood dock -> dark brown #5A4638
        //  - Trident Rod green island -> dark olive #4F6B4E
        var defRod = RodCatalog.CreateDefaultUiProfile();
        Color[] tintedBars =
        {
            Color.FromArgb(79, 77, 71),
            Color.FromArgb(90, 70, 56),
            Color.FromArgb(79, 107, 78)
        };

        for (int i = 0; i < tintedBars.Length; i++)
        {
            var tracker = new FishingTracker();
            using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(30, 28, 44)); // Dark track
                using (var br = new SolidBrush(tintedBars[i]))
                    g.FillRectangle(br, 260, 4, 210, 28); // Center = 365
                using (var tb = new SolidBrush(Color.FromArgb(67, 75, 91)))
                    g.FillRectangle(tb, 140, 0, 6, 36); // Target = 143

                var f = tracker.AnalyzeFishFrame(bmp, defRod, true, 1.0, true);
                Assert(f.BoxFound && f.TrackingMode != "ArrowFallback",
                    string.Format("Tinted dimmed bar #{0} failed (mode={1})", i, f.TrackingMode));
                Assert(Math.Abs(f.BoxCenterX - 365.0) <= 6.0,
                    string.Format("Tinted dimmed bar #{0} center off: {1:0.1} vs 365", i, f.BoxCenterX));
                Assert(f.TargetFound && Math.Abs(f.TargetLineX - 143.0) <= 6.0,
                    string.Format("Tinted dimmed bar #{0} target off: {1:0.1} vs 143", i, f.TargetLineX));
            }
        }
    }

    private static void TestRealFabulousRodAbilityGif()
    {
        string gifPath = ResolveWikiAsset(@"effect_gallery\Fabulous Rod Ability.gif");
        if (string.IsNullOrEmpty(gifPath) || !File.Exists(gifPath)) return;

        var fab = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        var tracker = new FishingTracker();
        using (var img = Image.FromFile(gifPath))
        {
            var dim = new FrameDimension(img.FrameDimensionsList[0]);
            int n = img.GetFrameCount(dim);
            int boxOk = 0, tgtOk = 0, arrowHits = 0, hugeHalo = 0;
            for (int i = 0; i < n; i++)
            {
                img.SelectActiveFrame(dim, i);
                using (var scaled = new Bitmap(700, 40, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                        g.DrawImage(img, new Rectangle(0, 0, 700, 40), new Rectangle(15, 27, 350, 20), GraphicsUnit.Pixel);
                    }
                    var f = tracker.AnalyzeFishFrame(scaled, fab, true, i * 0.033, true);
                    if (f.BoxFound) boxOk++;
                    if (f.TargetFound) tgtOk++;
                    if (f.TrackingMode == "ArrowFallback") arrowHits++;
                    if (f.BoxLengthPx > 420.0) hugeHalo++;
                    if (i >= 248)
                    {
                        // Dimmed dark-gray #4F4D47 bar at end of GIF sits around x=258..451 (center ~354)
                        Assert(f.BoxFound && f.BoxCenterX >= 310.0 && f.BoxCenterX <= 385.0,
                            string.Format("Dimmed GIF frame f{0} box jumped to {1:0.1} (mode={2})", i, f.BoxCenterX, f.TrackingMode));
                    }
                }
            }
            Assert(boxOk >= n - 2, string.Format("Fabulous GIF boxFound only {0}/{1}", boxOk, n));
            Assert(arrowHits == 0, string.Format("Fabulous GIF hit ArrowFallback {0} times!", arrowHits));
            Assert(hugeHalo == 0, string.Format("Fabulous GIF swallowed glow halo (>420px) on {0} frames!", hugeHalo));
            Assert(tgtOk >= n - 10, string.Format("Fabulous GIF tgtFound only {0}/{1}", tgtOk, n));
        }
    }

    private static void TestCustomUiRodVisibilityFilter()
    {
        var cfg = new MacroConfig();
        var cat = RodCatalog.BuildMergedCatalog(null);
        var defUi = cat.First(r => !r.HasCustomUi);
        var fab = cat.First(r => r.Name == "Fabulous Rod");
        var ast = cat.First(r => r.Name == "Astraeus Serenade");
        var oni = cat.First(r => r.Name == "Onirifalx");
        var mine = new RodProfile { Name = "My Own Rod", HasCustomUi = true, IsUserCreated = true };

        // Fresh install default: FilterCustomUiRods = true with empty VisibleCustomRodNames -> ONLY Default UI & [Mine] visible!
        Assert(cfg.FilterCustomUiRods, "FilterCustomUiRods must default to true so fresh installs start clean with Default UI only");
        Assert(cfg.IsCustomUiRodVisible(defUi), "Default UI must ALWAYS be visible on fresh install");
        Assert(cfg.IsCustomUiRodVisible(mine), "User-created [Mine] rods must ALWAYS be visible");
        Assert(!cfg.IsCustomUiRodVisible(fab) && !cfg.IsCustomUiRodVisible(ast), "Built-in Custom UI rods should start hidden until added");

        // Disabling filter shows all Custom UIs
        cfg.FilterCustomUiRods = false;
        Assert(cfg.IsCustomUiRodVisible(fab) && cfg.IsCustomUiRodVisible(ast), "All Custom UIs should be visible when filter disabled");

        // Enable filter with only 2 rods
        cfg.FilterCustomUiRods = true;
        cfg.VisibleCustomRodNames = new List<string> { "Fabulous Rod", "  Astraeus Serenade ", "fabulous rod" };
        cfg.Sanitize();
        Assert(cfg.VisibleCustomRodNames.Count == 2, "Sanitize should trim & deduplicate VisibleCustomRodNames, got " + cfg.VisibleCustomRodNames.Count);
        Assert(cfg.IsCustomUiRodVisible(defUi), "Default UI must ALWAYS remain visible");
        Assert(cfg.IsCustomUiRodVisible(mine), "User-created [Mine] rods must ALWAYS remain visible");
        Assert(cfg.IsCustomUiRodVisible(fab), "Selected Fabulous Rod must be visible");
        Assert(cfg.IsCustomUiRodVisible(ast), "Selected Astraeus Serenade must be visible");
        Assert(!cfg.IsCustomUiRodVisible(oni), "Unselected Onirifalx must be hidden");

        // EnsureCustomUiRodVisible auto-unhides a rod when OCR/Color Lab picks it
        cfg.EnsureCustomUiRodVisible(oni);
        Assert(cfg.IsCustomUiRodVisible(oni), "EnsureCustomUiRodVisible should unhide Onirifalx");

        // Round-trip JSON persistence
        string tmp = Path.Combine(Path.GetTempPath(), "fischmacro_vis_test_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            cfg.Save(tmp);
            var loaded = MacroConfig.Load(tmp);
            Assert(loaded.FilterCustomUiRods, "FilterCustomUiRods did not persist");
            Assert(loaded.IsCustomUiRodVisible(fab) && loaded.IsCustomUiRodVisible(oni), "VisibleCustomRodNames did not persist");
            var polaris = cat.First(r => r.Name == "Polaris Serenade");
            Assert(!loaded.IsCustomUiRodVisible(polaris), "Hidden Polaris Serenade became visible after reload");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static void TestColorLabLiveTrackerAndHollowBar()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);

        // 1. Synthetic Hollow Dual-Edge Bar (like Astraeus Serenade: dark interior + bright left/right borders)
        using (var bmp = new Bitmap(760, 120, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(14, 14, 18)); // Outer dark background
            // Track band at y=44..80
            using (var trk = new SolidBrush(Color.FromArgb(24, 24, 30)))
                g.FillRectangle(trk, 30, 44, 700, 36);
            // Hollow bar borders at x=210..550 (width=340px, center=380), bright coral-white edges, dark hollow interior!
            using (var edge = new SolidBrush(Color.FromArgb(240, 210, 215)))
            {
                g.FillRectangle(edge, 210, 44, 10, 36); // Left vertical border
                g.FillRectangle(edge, 540, 44, 10, 36); // Right vertical border
                g.FillRectangle(edge, 210, 44, 340, 3); // Thin top rail
                g.FillRectangle(edge, 210, 77, 340, 3); // Thin bottom rail
            }
            // Bright cyan Fish Target Line at x=312 (full vertical span)
            using (var tgt = new SolidBrush(Color.FromArgb(90, 245, 255)))
                g.FillRectangle(tgt, 309, 44, 6, 36);

            var analysis = BarImageAnalyzer.Analyze(bmp, cat);
            Assert(analysis.Success, "Hollow dual-edge bar analysis failed");
            Assert(analysis.IsHollowDualEdge, "Hollow dual-edge bar was NOT classified as IsHollowDualEdge");
            Assert(analysis.HasTargetLine && Math.Abs(analysis.TargetLineX - 312) <= 5,
                "Hollow bar TargetLineX off: " + analysis.TargetLineX);
            Assert(analysis.ArrowColor == 0, "Newly extracted rod should default ArrowColor=0 to avoid ArrowFallback");

            var draft = new RodProfile
            {
                Name = "Test Hollow",
                TrackColor = analysis.TrackColor,
                TargetLineColor = analysis.TargetLineColor,
                BoxColor1 = analysis.BoxColor1,
                BoxColor2 = analysis.BoxColor2,
                BoxColor3 = analysis.BoxColor3,
                ArrowColor = analysis.ArrowColor,
                TargetLineTolerance = analysis.SuggestedTargetTolerance,
                BoxColorTolerance = analysis.SuggestedBoxTolerance,
                ArrowTolerance = 0,
                UseContrastFallback = analysis.RecommendContrastFallback,
                AdaptiveDimming = true
            };
            var live = BarImageAnalyzer.TestWithLiveTracker(bmp, analysis, draft);
            Assert(live.PassedNormal, "Hollow bar live tracker FAILED normal test: " + live.Summary);
            Assert(live.PassedDimmed, "Hollow bar live tracker FAILED 45% dimmed test: " + live.Summary);
        }

        // 2. Real Fischipedia PNGs (Fabulous UI.png & Onirifalx UI.png if present in FISCH_WIKI_DIR / fixtures)
        string[] realPaths =
        {
            ResolveWikiAsset(@"ui_images\Fabulous UI.png"),
            ResolveWikiAsset(@"ui_images\Onirifalx UI.png")
        };
        foreach (string imgPath in realPaths)
        {
            if (string.IsNullOrEmpty(imgPath) || !File.Exists(imgPath)) continue;
            using (var bmp = new Bitmap(imgPath))
            {
                var analysis = BarImageAnalyzer.Analyze(bmp, cat);
                Assert(analysis.Success, "Real PNG Color Lab analysis failed: " + Path.GetFileName(imgPath));
                if (Path.GetFileName(imgPath) == "Fabulous UI.png")
                {
                    Assert(analysis.HasTargetLine && analysis.TargetLineX >= 475 && analysis.TargetLineX <= 525,
                        "Fabulous UI.png TargetLineX should lock center Fish Line (~500), got " + analysis.TargetLineX);
                    Assert(analysis.ClosestCatalogMatch != null && analysis.ClosestCatalogMatch.Rod.Name == "Fabulous Rod",
                        "Fabulous UI.png should match Fabulous Rod, got " +
                        (analysis.ClosestCatalogMatch != null ? analysis.ClosestCatalogMatch.Rod.Name : "null"));
                }
                var draft = new RodProfile
                {
                    Name = Path.GetFileNameWithoutExtension(imgPath),
                    TrackColor = analysis.TrackColor,
                    TargetLineColor = analysis.TargetLineColor,
                    BoxColor1 = analysis.BoxColor1,
                    BoxColor2 = analysis.BoxColor2,
                    BoxColor3 = analysis.BoxColor3,
                    ArrowColor = analysis.ArrowColor,
                    TargetLineTolerance = analysis.SuggestedTargetTolerance,
                    BoxColorTolerance = analysis.SuggestedBoxTolerance,
                    ArrowTolerance = 0,
                    UseContrastFallback = analysis.RecommendContrastFallback,
                    AdaptiveDimming = true
                };
                var live = BarImageAnalyzer.TestWithLiveTracker(bmp, analysis, draft);
                Assert(live.PassedNormal, Path.GetFileName(imgPath) + " failed normal live test: " + live.Summary);
                Assert(live.PassedDimmed, Path.GetFileName(imgPath) + " failed 45% dimmed live test: " + live.Summary);
            }
        }
    }

    private static void TestPerfectCatchKineticGovernorAndRealCsv()
    {
        var cfg = new MacroConfig();
        var rod = RodCatalog.CreateDefaultUiProfile();

        // 1. 100 synthetic multi-tier Fisch fights (Common, Rare, Mythic, Exotic/Secret) on Fabulous (232px) & Onirifalx (388px)
        var rng = new Random(101);
        int catch232 = 0, perf232 = 0, catch388 = 0, perf388 = 0;
        for (int i = 0; i < 100; i++)
        {
            int tier = i % 4;
            var traj = new double[90 * 14];
            double x = 388.0, v = 0.0, goal = 388.0, nextT = 0.30;
            double maxSpd = tier == 0 ? 190.0 : (tier == 1 ? 280.0 : (tier == 2 ? 390.0 : 520.0));
            double fAcc = tier == 0 ? 900.0 : (tier == 1 ? 1400.0 : (tier == 2 ? 2000.0 : 2800.0));
            for (int s = 0; s < traj.Length; s++)
            {
                double t = s / 90.0;
                if (t >= nextT)
                {
                    double span = tier == 0 ? 150.0 : (tier == 1 ? 220.0 : (tier == 2 ? 300.0 : 370.0));
                    goal = Math.Max(30.0, Math.Min(746.0, x + (rng.NextDouble() < 0.5 ? -1.0 : 1.0) * (50.0 + rng.NextDouble() * span)));
                    nextT = t + (tier == 0 ? 0.9 + rng.NextDouble() * 0.9
                               : tier == 1 ? 0.65 + rng.NextDouble() * 0.7
                               : tier == 2 ? 0.45 + rng.NextDouble() * 0.55
                               : 0.35 + rng.NextDouble() * 0.45);
                }
                double desV = Math.Max(-maxSpd, Math.Min(maxSpd, (goal - x) * 4.5));
                v += Math.Max(-fAcc / 90.0, Math.Min(fAcc / 90.0, desV - v));
                x = Math.Max(20.0, Math.Min(756.0, x + v / 90.0));
                traj[s] = x;
            }

            bool c2, p2, c3, p3;
            double m2, m3;
            SimulateClosedLoopCatch(traj, 232.0, 1250.0, 1150.0, 0.9, 38.0, cfg, rod, out c2, out p2, out m2);
            if (c2) catch232++;
            if (p2) perf232++;
            SimulateClosedLoopCatch(traj, 388.0, 1450.0, 1350.0, 1.1, 40.0, cfg, rod, out c3, out p3, out m3);
            if (c3) catch388++;
            if (p3) perf388++;
        }

        Console.WriteLine("    Simulation only, full progress / no exits: 232px {0}/100, {1}/100; 388px {2}/100, {3}/100", catch232, perf232, catch388, perf388);
        Assert(catch232 >= 99, string.Format("Fabulous(232px) realistic catch rate regressed: {0}/100", catch232));
        Assert(perf232 >= 75, string.Format("Fabulous(232px) realistic perfect catch regressed: {0}/100 (<75%)", perf232));
        Assert(catch388 == 100, string.Format("Onirifalx(388px) realistic catch rate regressed: {0}/100", catch388));
        Assert(perf388 >= 94, string.Format("Onirifalx(388px) realistic perfect catch regressed: {0}/100", perf388));

        // 2. Measured trajectories test containment independently of the progress model.
        string csvPath = ResolveTestDataFile("Onirifalx-2026-12-14.csv");
        if (!string.IsNullOrEmpty(csvPath) && File.Exists(csvPath))
        {
            var byClip = new Dictionary<string, List<Tuple<int, double>>>();
            foreach (var line in File.ReadAllLines(csvPath).Skip(1))
            {
                var p = line.Split(',');
                if (p.Length < 5) continue;
                if (!byClip.ContainsKey(p[0])) byClip[p[0]] = new List<Tuple<int, double>>();
                byClip[p[0]].Add(Tuple.Create(int.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture),
                    double.Parse(p[4], System.Globalization.CultureInfo.InvariantCulture)));
            }
            int realCount = 0, realPerfect = 0;
            foreach (var kv in byClip)
            {
                var pts = kv.Value.OrderBy(t => t.Item1).ToList();
                var seg = new List<Tuple<int, double>>();
                for (int i = 0; i <= pts.Count; i++)
                {
                    if (i == pts.Count || (seg.Count > 0 && pts[i].Item1 - seg[seg.Count - 1].Item1 > 20))
                    {
                        if (seg.Count >= 40)
                        {
                            int f0 = seg[0].Item1, f1 = seg[seg.Count - 1].Item1;
                            int n = Math.Max(90, (f1 - f0) * 3);
                            var arr = new double[n];
                            int idx = 0;
                            for (int s = 0; s < n; s++)
                            {
                                double f = f0 + s / 3.0;
                                while (idx + 1 < seg.Count - 1 && seg[idx + 1].Item1 < f) idx++;
                                double a = seg[idx].Item1, b = seg[idx + 1].Item1;
                                double t = b > a ? Math.Max(0, Math.Min(1, (f - a) / (b - a))) : 0;
                                arr[s] = seg[idx].Item2 * (1 - t) + seg[idx + 1].Item2 * t;
                            }
                            bool ic, ip; double mx;
                            SimulateClosedLoopCatch(arr, 388.0, 1450.0, 1350.0, 1.1, 40.0, cfg, rod, out ic, out ip, out mx);
                            realCount++;
                            // Recorded segments may end before full progress. Only assess containment here.
                            if (arr.Length < 500) Assert(!ic, "Truncated fight incorrectly scored as caught");
                            if (ip) realPerfect++;
                            Assert(mx <= 165.0, string.Format("Real CSV maxErr too high: {0:0.1}px", mx));
                        }
                        seg.Clear();
                    }
                    if (i < pts.Count) seg.Add(pts[i]);
                }
            }
            Assert(realCount >= 4 && realPerfect == realCount,
                string.Format("Recorded segments with no exits: {0}/{1}", realPerfect, realCount));
        }
    }

    private static void SimulateClosedLoopCatch(double[] traj, double boxLen, double aH, double aR, double damp, double lagMs,
        MacroConfig cfg, RodProfile rod, out bool caught, out bool perfect, out double maxErr)
    {
        var tracker = new FishingTracker();
        const double trackW = 776.0, dt = 1.0 / 90.0;
        double boxX = Math.Max(boxLen * 0.5, Math.Min(trackW - boxLen * 0.5, traj[0]));
        double boxV = 0.0;
        bool holding = false;
        int lagFrames = Math.Max(1, (int)Math.Round(lagMs / (dt * 1000.0)));
        var q = new Queue<bool>();
        for (int k = 0; k < lagFrames; k++) q.Enqueue(false);

        double progress = 0.20;
        int outSteps = 0;
        bool failed = false;
        maxErr = 0.0;

        for (int s = 0; s < traj.Length; s++)
        {
            double t = 1.0 + s * dt;
            double tx = traj[s];
            var frame = new TrackingFrameResult
            {
                FrameWidth = (int)trackW, FrameHeight = 36,
                TargetFound = true, TargetLineX = tx,
                BoxFound = true, BoxCenterX = boxX, BoxLengthPx = boxLen,
                BoxLeftX = boxX - boxLen * 0.5, BoxRightX = boxX + boxLen * 0.5
            };
            holding = tracker.ComputePdControl(frame, rod, cfg, dt, holding, t).ShouldHold;
            q.Enqueue(holding);
            bool app = q.Dequeue();
            boxV += ((app ? aH : -aR) - damp * boxV) * dt;
            boxX += boxV * dt;
            double minC = boxLen * 0.5, maxC = trackW - boxLen * 0.5;
            if (boxX < minC) { boxX = minC; boxV = Math.Abs(boxV) * 0.25; }
            if (boxX > maxC) { boxX = maxC; boxV = -Math.Abs(boxV) * 0.25; }

            double e = Math.Abs(tx - boxX);
            if (e > maxErr) maxErr = e;
            if (e <= boxLen * 0.5) progress = Math.Min(1.0, progress + 0.14 * dt);
            else
            {
                outSteps++;
                progress = Math.Max(0.0, progress - 0.16 * dt);
                if (progress <= 0) failed = true;
            }
            if (progress >= 1.0 || failed) break;
        }
        caught = !failed && progress >= 1.0;
        perfect = !failed && outSteps == 0;
    }

    private static void TestOnirifalxSlashAndDimmedTracking()
    {
        var oni = RodCatalog.GetBuiltInDefaultByName("Onirifalx");
        Assert(oni != null && oni.DetectionFps == 90, "Onirifalx should default to 90 FPS");
        var tracker = new FishingTracker();

        // 1. Prime normal Onirifalx blue gradient bar at x=190..570 (width=380, center=380), black Fish Line at x=310
        using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(18, 18, 20));
                for (int x = 190; x <= 570; x++)
                {
                    double u = (x - 190) / 380.0;
                    int r = (int)Math.Round(180 * (1 - u) + 102 * u);
                    int gg = (int)Math.Round(222 * (1 - u) + 137 * u);
                    int b = (int)Math.Round(246 * (1 - u) + 181 * u);
                    using (var pen = new Pen(Color.FromArgb(r, gg, b)))
                        g.DrawLine(pen, x, 2, x, 33);
                }
                using (var tb = new SolidBrush(Color.FromArgb(8, 8, 8)))
                    g.FillRectangle(tb, 307, 0, 6, 36);
            }
            var f0 = tracker.AnalyzeFishFrame(bmp, oni, true, 1.00, true);
            Assert(f0.BoxFound && f0.TargetFound && f0.TrackingMode == "OnirifalxGradient", "Normal Onirifalx prime failed");
            Assert(Math.Abs(f0.BoxCenterX - 380.0) <= 5.0, "Normal Onirifalx center off: " + f0.BoxCenterX);
            Assert(Math.Abs(f0.TargetLineX - 310.0) <= 5.0, "Normal Onirifalx target off: " + f0.TargetLineX);

            // 2. Slice a thick 28px Rage/Peppermint RED slash right through the middle of the bar (x=366..393)!
            using (var g = Graphics.FromImage(bmp))
            using (var redSlash = new SolidBrush(Color.FromArgb(245, 22, 26)))
                g.FillRectangle(redSlash, 366, 0, 28, 36);

            var fSlash = tracker.AnalyzeFishFrame(bmp, oni, true, 1.02, true);
            Assert(fSlash.BoxFound && fSlash.TargetFound, "Onirifalx lost tracking during 28px RED slash!");
            Assert(Math.Abs(fSlash.BoxCenterX - 380.0) <= 6.0, "Onirifalx center skewed by RED slash: " + fSlash.BoxCenterX);
            Assert(Math.Abs(fSlash.TargetLineX - 310.0) <= 6.0, "Onirifalx target skewed by RED slash: " + fSlash.TargetLineX);
        }

        // 3. Dimmed Onirifalx bar (58% brightness) during active fishing
        using (var dimBmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(dimBmp))
            {
                g.Clear(Color.FromArgb(18, 18, 20));
                for (int x = 190; x <= 570; x++)
                {
                    double u = (x - 190) / 380.0;
                    int r = (int)Math.Round((180 * (1 - u) + 102 * u) * 0.58);
                    int gg = (int)Math.Round((222 * (1 - u) + 137 * u) * 0.58);
                    int b = (int)Math.Round((246 * (1 - u) + 181 * u) * 0.58);
                    using (var pen = new Pen(Color.FromArgb(r, gg, b)))
                        g.DrawLine(pen, x, 2, x, 33);
                }
                using (var tb = new SolidBrush(Color.FromArgb(8, 8, 8)))
                    g.FillRectangle(tb, 315, 0, 6, 36);
            }
            var fDim = tracker.AnalyzeFishFrame(dimBmp, oni, true, 1.04, true);
            Assert(fDim.BoxFound && fDim.TargetFound && fDim.TrackingMode == "OnirifalxDimmed",
                "Dimmed Onirifalx failed: mode=" + fDim.TrackingMode);
            Assert(Math.Abs(fDim.BoxCenterX - 380.0) <= 6.0, "Dimmed Onirifalx center off: " + fDim.BoxCenterX);
        }

        // 4. Empty post-catch ocean background must NEVER trigger phantom Onirifalx bar
        using (var ocean = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(ocean))
                g.Clear(Color.FromArgb(30, 88, 130));
            var fEmpty = tracker.AnalyzeFishFrame(ocean, oni, false, 1.06, true);
            Assert(!fEmpty.BoxFound, "Empty ocean falsely matched Onirifalx!");
        }
    }

    private static void TestUniversalGradientEdgeClipAndSlashTargetForAllRods()
    {
        // 1. Smooth horizontal gradient on Castbound (#6EFFCB -> #7C94FC, 117 RGB apart!) + Rainbow Cluster (#F48F8A -> #9470BB -> #6EC8E8)
        string[] gradRods = { "Castbound", "Masterline Rod", "Rainbow Cluster Rod" };
        foreach (string rodName in gradRods)
        {
            var rod = RodCatalog.GetBuiltInDefaultByName(rodName);
            Assert(rod != null, "Missing rod: " + rodName);
            var tracker = new FishingTracker();

            byte b1r, b1g, b1b, b2r, b2g, b2b, tr, tg, tb, kr, kg, kb;
            RodProfile.SplitRgb(rod.BoxColor1, out b1r, out b1g, out b1b);
            RodProfile.SplitRgb(rod.BoxColor2, out b2r, out b2g, out b2b);
            RodProfile.SplitRgb(rod.TargetLineColor, out tr, out tg, out tb);
            RodProfile.SplitRgb(rod.TrackColor, out kr, out kg, out kb);

            // Frame 1: Full gradient bar x=220..460 (width=240, center=340) with Fish Line at x=310 + middle-only distractor icon at x=620!
            using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(kr, kg, kb));
                    for (int x = 220; x <= 460; x++)
                    {
                        double u = (x - 220) / 240.0;
                        int rr = (int)Math.Round(b1r * (1 - u) + b2r * u);
                        int gg = (int)Math.Round(b1g * (1 - u) + b2g * u);
                        int bb = (int)Math.Round(b1b * (1 - u) + b2b * u);
                        using (var pen = new Pen(Color.FromArgb(rr, gg, bb)))
                            g.DrawLine(pen, x, 3, x, 32);
                    }
                    // Full-height Fish Target Line at x=310
                    using (var tbr = new SolidBrush(Color.FromArgb(tr, tg, tb)))
                    {
                        g.FillRectangle(tbr, 308, 0, 5, 36);
                        // Middle-only decorative blob matching target color at x=620 (must be ignored by Top+Bottom straightness!)
                        g.FillRectangle(tbr, 616, 13, 10, 10);
                    }
                }

                var f1 = tracker.AnalyzeFishFrame(bmp, rod, true, 1.00, true, 0, true);
                Assert(f1.BoxFound && f1.TrackingMode == "ColorCluster", rodName + " gradient box failed: " + f1.TrackingMode);
                Assert(Math.Abs(f1.BoxLengthPx - 241.0) <= 8.0, rodName + " gradient bar split/shrunk! Len=" + f1.BoxLengthPx);
                Assert(Math.Abs(f1.BoxCenterX - 340.0) <= 5.0, rodName + " gradient center off: " + f1.BoxCenterX);
                Assert(f1.TargetFound && Math.Abs(f1.TargetLineX - 310.0) <= 5.0, rodName + " target stolen by middle distractor: " + f1.TargetLineX);
            }

            // Frame 2: Left edge-clipping (bar slides 40px past left edge -> visible x=0..200, true unclipped center = 80!)
            using (var clipBmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(clipBmp))
                {
                    g.Clear(Color.FromArgb(kr, kg, kb));
                    for (int x = 0; x <= 200; x++)
                    {
                        double u = (x + 40) / 240.0;
                        int rr = (int)Math.Round(b1r * (1 - u) + b2r * u);
                        int gg = (int)Math.Round(b1g * (1 - u) + b2g * u);
                        int bb = (int)Math.Round(b1b * (1 - u) + b2b * u);
                        using (var pen = new Pen(Color.FromArgb(rr, gg, bb)))
                            g.DrawLine(pen, x, 3, x, 32);
                    }
                    // Slash-split/tilted Fish Target Line (top half at x=306, bottom half shifted to x=311!)
                    using (var tbr = new SolidBrush(Color.FromArgb(tr, tg, tb)))
                    {
                        g.FillRectangle(tbr, 305, 0, 5, 16);
                        g.FillRectangle(tbr, 309, 20, 5, 16);
                    }
                }

                var f2 = tracker.AnalyzeFishFrame(clipBmp, rod, false, 1.20, true, 0, true);
                Assert(f2.BoxFound, rodName + " edge-clipped bar lost!");
                Assert(Math.Abs(f2.BoxCenterX - 80.5) <= 8.0, rodName + " edge-clipped center not compensated! Got " + f2.BoxCenterX);
                Assert(f2.TargetFound && Math.Abs(f2.TargetLineX - 309.5) <= 8.0, rodName + " slash-split target line missed! Got " + f2.TargetLineX);
            }
        }

        // 2. Global Tolerance Boost (+10 RGB shader shift) rescues tight-tolerance Custom UI during active fishing!
        var chrysalis = RodCatalog.GetBuiltInDefaultByName("Chrysalis");
        chrysalis.BoxColor1 = 0xEBADF6;
        chrysalis.BoxColor2 = 0xC4ACF4;
        chrysalis.BoxColor3 = 0;
        chrysalis.BoxColorTolerance = 10;
        var trBoost = new FishingTracker();
        using (var shifted = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(shifted))
        {
            g.Clear(Color.FromArgb(18, 18, 18));
            // Shifted +16 RGB away from BoxColor1 (#EBADF6 -> 235,173,246) so default tol=10 misses, boost=+10 locks!
            using (var br = new SolidBrush(Color.FromArgb(219, 189, 230)))
                g.FillRectangle(br, 260, 3, 220, 30);
            using (var tbr = new SolidBrush(Color.FromArgb(14, 14, 14)))
                g.FillRectangle(tbr, 360, 0, 6, 36);

            var fNoBoost = new FishingTracker().AnalyzeFishFrame(shifted, chrysalis, true, 1.0, true, 0, true);
            Assert(fNoBoost.BoxPixelCount < 3000, "Shifted Chrysalis should fall back without boost, got BoxPx=" + fNoBoost.BoxPixelCount);
            var fBoost = trBoost.AnalyzeFishFrame(shifted, chrysalis, true, 1.0, true, 10, true);
            Assert(fBoost.BoxFound && fBoost.BoxPixelCount >= 5000 && Math.Abs(fBoost.BoxCenterX - 370.0) <= 5.0,
                "GlobalToleranceBoost=+10 failed to lock shifted Chrysalis bar! Mode=" + fBoost.TrackingMode + " Px=" + fBoost.BoxPixelCount);
        }
    }

    private static void TestGlobalTrackingConfigAndFpsOverride()
    {
        var cfg = new MacroConfig();
        Assert(cfg.GlobalEnhancedTracking, "GlobalEnhancedTracking must default to true");
        Assert(cfg.GlobalOverrideFps, "GlobalOverrideFps must default to true");
        Assert(cfg.GlobalToleranceBoost == 0, "GlobalToleranceBoost must default to 0");

        cfg.GlobalToleranceBoost = 99;
        cfg.TargetFps = 120;
        cfg.Sanitize();
        Assert(cfg.GlobalToleranceBoost == 18, "GlobalToleranceBoost must clamp to 18");
        Assert(cfg.TargetFps == 120, "TargetFps should keep 120");

        string tmp = Path.Combine(Path.GetTempPath(), "fischmacro_global_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            cfg.Save(tmp);
            var loaded = MacroConfig.Load(tmp);
            Assert(loaded.GlobalEnhancedTracking && loaded.GlobalOverrideFps && loaded.GlobalToleranceBoost == 18 && loaded.TargetFps == 120,
                "Global tracking settings failed JSON round-trip");
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    private static void TestAstraeusRails()
    {
        var rod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");
        var tracker = new FishingTracker();
        using (var bmp = new Bitmap(776, 36))
        using (var g = Graphics.FromImage(bmp))
        {
            Action<int, int, int, int, int> stripe = (x, width, r, green, b) =>
            {
                using (var brush = new SolidBrush(Color.FromArgb(r, green, b)))
                    g.FillRectangle(brush, x, 0, width, 36);
            };
            g.Clear(Color.FromArgb(37, 30, 46));
            stripe(67, 1, 200, 189, 181);
            stripe(68, 1, 74, 58, 22);
            stripe(566, 1, 128, 101, 180);
            stripe(567, 2, 70, 40, 121);
            stripe(315, 3, 224, 199, 248); // star at center, distinct from the target
            stripe(337, 1, 145, 128, 135);
            stripe(346, 1, 145, 128, 140);
            var live = tracker.AnalyzeFishFrame(bmp, rod, false, 1.0, false);
            Assert(FishingTracker.IsUsable(live, new MacroConfig()) && Math.Abs(live.BoxCenterX - 316.5) < 3 &&
                Math.Abs(live.BoxLengthPx - 500) < 4 && Math.Abs(live.TargetLineX - 341.5) < 3, "Lost rail or locked star");
            // Occluding one rail must not shorten the control bar to the star.
            stripe(67, 2, 37, 30, 46);
            // A slightly brighter cosmic sparkle elsewhere on the track must not steal the fish lock during active fishing.
            stripe(180, 1, 155, 136, 145);
            stripe(189, 1, 155, 136, 145);
            var clipped = tracker.AnalyzeFishFrame(bmp, rod, false, 1.02, true);
            Assert(FishingTracker.IsUsable(clipped, new MacroConfig()) && Math.Abs(clipped.BoxCenterX - 316.5) < 3 &&
                Math.Abs(clipped.TargetLineX - 341.5) < 3 &&
                clipped.TrackingMode == "AstraeusInferred", "Hidden rail or distant cosmic sparkle broke lock");
            g.Clear(Color.FromArgb(70, 98, 147));
            stripe(260, 180, 160, 89, 255);
            stripe(459, 5, 140, 122, 130);
            var idle = tracker.AnalyzeFishFrame(bmp, rod, false, 1.04, true);
            Assert(!FishingTracker.IsBarPresent(idle), "Post-catch scene still active");
        }
    }

    private static void TestAstraeusDimmedHollowAndBarPresence()
    {
        var rod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");
        Assert(rod != null, "Astraeus Serenade missing from catalog");
        var tracker = new FishingTracker();

        // 1. Prime normal Astraeus hollow dual-edge bar: gold left border (#DAC55C) at x=190..194,
        //    violet right border (#A059FF) at x=570..574 (width=385, center=382), fish line (#8C7A82) at x=360
        using (var normal = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(normal))
        {
            g.Clear(Color.FromArgb(38, 30, 48)); // Track #261E30
            using (var gold = new SolidBrush(Color.FromArgb(218, 197, 92))) g.FillRectangle(gold, 190, 0, 5, 36);
            using (var vio = new SolidBrush(Color.FromArgb(160, 89, 255))) g.FillRectangle(vio, 570, 0, 5, 36);
            using (var tgt = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(tgt, 358, 0, 5, 36);
            var f0 = tracker.AnalyzeFishFrame(normal, rod, true, 1.00, true);
            Assert(f0.BoxFound && f0.TargetFound && FishingTracker.IsBarPresent(f0), "Normal Astraeus prime failed");
            Assert(Math.Abs(f0.BoxCenterX - 382.0) <= 6.0, "Normal Astraeus center off: " + f0.BoxCenterX);
        }

        // 2. Dimmed Astraeus hollow bar (45% brightness -> below 0.64x!) MUST still lock via two-tone HollowContrast!
        using (var dimmed = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(dimmed))
        {
            g.Clear(Color.FromArgb(38, 30, 48));
            using (var goldDim = new SolidBrush(Color.FromArgb(98, 89, 41))) g.FillRectangle(goldDim, 190, 0, 5, 36);
            using (var vioDim = new SolidBrush(Color.FromArgb(72, 40, 115))) g.FillRectangle(vioDim, 570, 0, 5, 36);
            using (var tgt = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(tgt, 362, 0, 5, 36);
            var fDim = tracker.AnalyzeFishFrame(dimmed, rod, true, 1.03, true);
            Assert(fDim.BoxFound && FishingTracker.IsBarPresent(fDim),
                "Dimmed 45% Astraeus hollow bar lost! Mode=" + fDim.TrackingMode);
            Assert(Math.Abs(fDim.BoxCenterX - 382.0) <= 8.0, "Dimmed Astraeus center off: " + fDim.BoxCenterX);
        }

        // 3. Single-border slash occlusion: RED Rage slash wipes out left gold border while right violet border stays visible
        using (var slashed = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(slashed))
        {
            g.Clear(Color.FromArgb(38, 30, 48));
            using (var red = new SolidBrush(Color.FromArgb(240, 20, 20))) g.FillRectangle(red, 180, 0, 26, 36);
            using (var vio = new SolidBrush(Color.FromArgb(160, 89, 255))) g.FillRectangle(vio, 570, 0, 5, 36);
            using (var tgt = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(tgt, 365, 0, 5, 36);
            var fSl = tracker.AnalyzeFishFrame(slashed, rod, true, 1.05, true);
            Assert(fSl.BoxFound && FishingTracker.IsBarPresent(fSl),
                "Single-border occluded Astraeus bar lost! Mode=" + fSl.TrackingMode);
            Assert(Math.Abs(fSl.BoxCenterX - 382.0) <= 10.0, "Single-border occluded center off: " + fSl.BoxCenterX);
        }

        // 4. Post-catch DARK NIGHT WATER matching TrackColor (#261E30) with NO bar and NO target line:
        //    IsBarPresent MUST return false immediately so fast bar-clear recast never hangs on dark water!
        using (var darkWater = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(darkWater))
        {
            g.Clear(Color.FromArgb(38, 30, 48));
            var fGone = tracker.AnalyzeFishFrame(darkWater, rod, false, 1.08, true);
            Assert(!FishingTracker.IsBarPresent(fGone),
                "Dark night water falsely reported IsBarPresent=true! Mode=" + fGone.TrackingMode);
        }
    }

    private static void TestColorAgnosticCatchProgress()
    {
        // Build a synthetic 776x36 progress-strip capture with bright top edge at y=10 and colored fill at y=13
        Color[] fillColors =
        {
            Color.FromArgb(75, 225, 215),   // Onirifalx cyan-green
            Color.FromArgb(238, 215, 118),  // Astraeus Serenade gold
            Color.FromArgb(255, 210, 240),  // Fabulous pink
            Color.FromArgb(240, 240, 240)   // Default white
        };
        foreach (var fc in fillColors)
        {
            var buf = new byte[776 * 36 * 4];
            int stride = 776 * 4;
            int left = 776 * 23 / 100, right = 776 * 77 / 100;
            // Bright top border at row 10, dark above at row 8, 96% filled at row 13
            for (int x = left; x < right; x++)
            {
                int edgeOff = 10 * stride + x * 4;
                buf[edgeOff] = 220; buf[edgeOff + 1] = 220; buf[edgeOff + 2] = 220;
                int fillOff = 13 * stride + x * 4;
                bool filled = x < left + (int)((right - left) * 0.96);
                buf[fillOff] = filled ? fc.B : (byte)28;
                buf[fillOff + 1] = filled ? fc.G : (byte)28;
                buf[fillOff + 2] = filled ? fc.R : (byte)28;
            }
            double p = MacroEngine.ReadCatchProgressFromBuffer(buf, 776, 36, stride, 4);
            Assert(p >= 0.93 && p <= 1.0, string.Format("Progress bar ({0}) read {1:0.00} instead of >=0.93", fc, p));
        }

        // Empty strip (0% filled) must read < 0.05
        var emptyBuf = new byte[776 * 36 * 4];
        int eStride = 776 * 4;
        for (int x = 776 * 23 / 100; x < 776 * 77 / 100; x++)
        {
            int edgeOff = 10 * eStride + x * 4;
            emptyBuf[edgeOff] = 210; emptyBuf[edgeOff + 1] = 210; emptyBuf[edgeOff + 2] = 210;
            int fillOff = 13 * eStride + x * 4;
            emptyBuf[fillOff] = 25; emptyBuf[fillOff + 1] = 25; emptyBuf[fillOff + 2] = 25;
        }
        double pe = MacroEngine.ReadCatchProgressFromBuffer(emptyBuf, 776, 36, eStride, 4);
        Assert(pe >= 0.0 && pe < 0.05, "Empty progress strip read " + pe);
    }

    private static void TestRejectCyanWaterFishAndPowerBar()
    {
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var fabRod = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");

        // 1. Bright cyan Fisch water on left (x=0..360) + dark held-fish & Luminous Larva shadow on right (x=360..776)
        using (var scene1 = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(scene1))
        {
            g.Clear(Color.FromArgb(80, 232, 250)); // Vivid cyan Fisch ocean water
            using (var darkShadow = new SolidBrush(Color.FromArgb(38, 40, 46)))
                g.FillRectangle(darkShadow, 360, 0, 200, 36); // Held fish / bait text shadow (~26% TrackCoverage)
            using (var slateStripe = new SolidBrush(Color.FromArgb(67, 75, 91)))
                g.FillRectangle(slateStripe, 440, 0, 6, 36); // Dark slate outline stroke

            foreach (var rod in new[] { defRod, fabRod })
            foreach (bool active in new[] { false, true })
            {
                var tr = new FishingTracker();
                var f = tr.AnalyzeFishFrame(scene1, rod, false, 1.0, active, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                Assert(!FishingTracker.IsUsable(f, cfg),
                    string.Format("{0} (active={1}) falsely matched cyan ocean + fish shadow! mode={2}", rod.Name, active, f.TrackingMode));
                Assert(!FishingTracker.IsBarPresent(f),
                    string.Format("{0} (active={1}) kept IsBarPresent=true on cyan ocean + fish shadow! mode={2}", rod.Name, active, f.TrackingMode));
            }
        }

        // 2. Rod passive "55.2% Power" purple-to-dark-purple bar sitting right above the hotbar
        using (var powerBar = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(powerBar))
        {
            g.Clear(Color.FromArgb(38, 30, 48)); // Dark unfilled half
            using (var purple = new SolidBrush(Color.FromArgb(148, 108, 245)))
                g.FillRectangle(purple, 40, 8, 390, 20); // Filled 55.2% purple power bar
            using (var txtOutline = new SolidBrush(Color.FromArgb(67, 75, 91)))
                g.FillRectangle(txtOutline, 375, 0, 5, 36);

            foreach (bool active in new[] { false, true })
            {
                var tr = new FishingTracker();
                var f = tr.AnalyzeFishFrame(powerBar, defRod, false, 1.0, active, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                Assert(!FishingTracker.IsUsable(f, cfg),
                    string.Format("Default UI (active={0}) falsely matched 55.2% Power bar! mode={1}", active, f.TrackingMode));
            }
        }

        // 3. White snow terrain on right + dark held fish (38,57,64) on left + horizontal Luminous Larva text bands
        using (var snowText = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(snowText))
        {
            g.Clear(Color.FromArgb(240, 240, 244)); // Bright white snow matching #F1F1F1
            using (var darkFish = new SolidBrush(Color.FromArgb(38, 57, 64)))
                g.FillRectangle(darkFish, 0, 0, 260, 36); // Dark teal-gray Cragged Santa Walrus
            using (var textRow = new SolidBrush(Color.FromArgb(52, 42, 62)))
            {
                g.FillRectangle(textRow, 240, 10, 480, 6); // Horizontal bait text band cutting across snow
                g.FillRectangle(textRow, 240, 21, 480, 6);
            }

            foreach (bool active in new[] { false, true })
            {
                var tr = new FishingTracker();
                var f = tr.AnalyzeFishFrame(snowText, defRod, false, 1.0, active, cfg.GlobalToleranceBoost, cfg.GlobalEnhancedTracking);
                Assert(!FishingTracker.IsUsable(f, cfg) && !FishingTracker.IsBarPresent(f),
                    string.Format("Default UI (active={0}) falsely matched white snow + dark fish + bait text! mode={1}", active, f.TrackingMode));
            }
        }
    }

    private static void TestCausalFishingLivenessGuard()
    {
        var guard = new FishingLivenessGuard();
        var staticFrame = new TrackingFrameResult
        {
            FrameWidth = 776, FrameHeight = 36,
            BoxFound = true, TargetFound = true,
            BoxLeftX = 320, BoxRightX = 552, BoxCenterX = 436, BoxLengthPx = 232,
            TargetLineX = 164
        };

        // 1. Commanding REL while BoxLeftX=320 (wide open left runway) and bar never moves -> trips at ~2.8s!
        bool tripped = false;
        double tripTime = -1;
        for (int i = 0; i < 300; i++)
        {
            double t = 1.0 + i * (1.0 / 90.0);
            if (guard.Update(staticFrame, false, t, 2.8))
            {
                tripped = true;
                tripTime = t - 1.0;
                break;
            }
        }
        Assert(tripped && tripTime >= 2.79 && tripTime <= 2.90,
            string.Format("Static scene should trip liveness guard at ~2.8s, got tripped={0} t={1:0.2}s", tripped, tripTime));

        // 2. Wall-pinned fish on left (BoxLeftX=4 while commanding REL) MUST NEVER trip even after 5s!
        guard.Reset();
        var wallPinned = new TrackingFrameResult
        {
            FrameWidth = 776, FrameHeight = 36,
            BoxFound = true, TargetFound = true,
            BoxLeftX = 4, BoxRightX = 236, BoxCenterX = 120, BoxLengthPx = 232,
            TargetLineX = 22
        };
        for (int i = 0; i < 450; i++)
        {
            double t = 1.0 + i * (1.0 / 90.0);
            Assert(!guard.Update(wallPinned, false, t, 2.8), "Wall-pinned bar falsely tripped liveness guard!");
        }

        // 3. Normal live bar hovering/oscillating +/- 8px around stationary fish MUST NEVER trip!
        guard.Reset();
        for (int i = 0; i < 450; i++)
        {
            double t = 1.0 + i * (1.0 / 90.0);
            double osc = 8.0 * Math.Sin(t * 9.0);
            var liveHover = new TrackingFrameResult
            {
                FrameWidth = 776, FrameHeight = 36,
                BoxFound = true, TargetFound = true,
                BoxLeftX = 272 + osc, BoxRightX = 504 + osc, BoxCenterX = 388 + osc, BoxLengthPx = 232,
                TargetLineX = 388
            };
            Assert(!guard.Update(liveHover, osc > 0, t, 2.8), "Oscillating live hover falsely tripped liveness guard!");
        }

        // 4. Rising progress resets guard cleanly
        guard.Reset();
        for (int i = 0; i < 360; i++)
        {
            double t = 1.0 + i * (1.0 / 90.0);
            if (i % 90 == 0) guard.NotifyProgress(0.20 + (i / 90) * 0.15);
            Assert(!guard.Update(staticFrame, false, t, 2.8), "Rising catch progress should reset liveness guard!");
        }
    }

    private static void TestPlainSnowAndOuterTrackRejection()
    {
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var fabRod = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");

        // 1. Flat white snow (0% dark track!) + single dark slate pier/rock matching #434B5B -> MUST reject!
        using (var flatSnow = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(flatSnow))
        {
            g.Clear(Color.FromArgb(240, 240, 244));
            using (var rock = new SolidBrush(Color.FromArgb(67, 75, 91)))
                g.FillRectangle(rock, 520, 0, 6, 36);
            foreach (bool active in new[] { false, true })
            {
                var f = new FishingTracker().AnalyzeFishFrame(flatSnow, defRod, false, 1.0, active);
                Assert(!f.BoxFound && !FishingTracker.IsBarPresent(f),
                    string.Format("Default UI (active={0}) matched flat white snow with 0% track! mode={1}", active, f.TrackingMode));
            }
        }

        // 2. Dark held fish on left + smooth white snow in middle + bright cyan ocean on right -> MUST reject!
        using (var mixed = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(mixed))
        {
            g.Clear(Color.FromArgb(80, 232, 248)); // Cyan ocean right
            using (var fish = new SolidBrush(Color.FromArgb(38, 57, 64)))
                g.FillRectangle(fish, 0, 0, 220, 36); // Dark fish left
            using (var snow = new SolidBrush(Color.FromArgb(241, 241, 241)))
                g.FillRectangle(snow, 220, 0, 260, 36); // Smooth white snow middle
            using (var line = new SolidBrush(Color.FromArgb(67, 75, 91)))
                g.FillRectangle(line, 340, 0, 5, 36);
            foreach (bool active in new[] { false, true })
            {
                var f = new FishingTracker().AnalyzeFishFrame(mixed, defRod, false, 1.0, active);
                Assert(!FishingTracker.IsUsable(f, cfg) && !FishingTracker.IsBarPresent(f),
                    string.Format("Default UI (active={0}) matched dark-fish + snow + cyan water! mode={1}", active, f.TrackingMode));
            }
        }

        // 3. Real translucent gray Default UI track (62,62,62 over bright snow, 0% direct #26282E match!) -> MUST LOCK!
        using (var transTrack = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(transTrack))
        {
            g.Clear(Color.FromArgb(62, 62, 62)); // Translucent gray Fisch track over snow
            using (var box = new SolidBrush(Color.FromArgb(241, 241, 241)))
                g.FillRectangle(box, 250, 2, 260, 32); // Center = 379.5
            using (var line = new SolidBrush(Color.FromArgb(69, 76, 92)))
                g.FillRectangle(line, 386, 0, 6, 36); // Target = 388.5
            foreach (bool active in new[] { false, true })
            {
                var f = new FishingTracker().AnalyzeFishFrame(transTrack, defRod, false, 1.0, active);
                Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.BoxCenterX - 379.5) <= 5.0 && Math.Abs(f.TargetLineX - 388.5) <= 5.0,
                    string.Format("Translucent gray Default UI track (active={0}) failed! box={1} tgt={2}", active, f.BoxFound, f.TargetFound));
            }
        }

        // 4. Custom UI (Fabulous) over bright cyan ocean + stray pink fish belly + sharp rock edge (0% track) -> NO phantom BoxAnchoredContrast target!
        using (var customNoise = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(customNoise))
        {
            g.Clear(Color.FromArgb(80, 232, 248)); // Bright cyan ocean
            using (var pinkBelly = new SolidBrush(Color.FromArgb(255, 227, 245)))
                g.FillRectangle(pinkBelly, 260, 4, 180, 28);
            using (var rockEdge = new SolidBrush(Color.FromArgb(30, 40, 45)))
                g.FillRectangle(rockEdge, 580, 0, 6, 36);
            var f = new FishingTracker().AnalyzeFishFrame(customNoise, fabRod, false, 1.0, true);
            Assert(!f.TargetFound, "Custom UI fabricated BoxAnchoredContrast target over bright cyan ocean without dark track!");
        }
    }

    private static void TestSlashOccludedOuterEdgeAndDimmedEdgeClip()
    {
        // 1. Rage RED slash slicing off the LEFT outer 36px of Fabulous Rod bar (x=240..480, true center=360)
        var fab = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        var tr1 = new FishingTracker();
        using (var clean = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(clean))
        {
            g.Clear(Color.FromArgb(31, 28, 31));
            using (var bx = new SolidBrush(Color.FromArgb(255, 227, 245))) g.FillRectangle(bx, 240, 3, 240, 30);
            using (var tl = new SolidBrush(Color.FromArgb(232, 193, 209))) g.FillRectangle(tl, 356, 0, 6, 36);
            var f0 = tr1.AnalyzeFishFrame(clean, fab, true, 1.00, true);
            Assert(f0.BoxFound && Math.Abs(f0.BoxCenterX - 359.5) <= 4.0, "Clean prime failed");
        }
        using (var edgeSlashed = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(edgeSlashed))
        {
            g.Clear(Color.FromArgb(31, 28, 31));
            using (var bx = new SolidBrush(Color.FromArgb(255, 227, 245))) g.FillRectangle(bx, 240, 3, 240, 30);
            using (var red = new SolidBrush(Color.FromArgb(245, 20, 24))) g.FillRectangle(red, 232, 0, 44, 36); // Wipes x=240..275!
            using (var tl = new SolidBrush(Color.FromArgb(232, 193, 209))) g.FillRectangle(tl, 356, 0, 6, 36);
            var f1 = tr1.AnalyzeFishFrame(edgeSlashed, fab, true, 1.02, true);
            Assert(f1.BoxFound && Math.Abs(f1.BoxCenterX - 359.5) <= 8.0,
                string.Format("Outer-edge RED slash skewed BoxCenterX to {0:0.1} (expected ~359.5, len={1:0.1})", f1.BoxCenterX, f1.BoxLengthPx));
        }

        // 2. Dimmed Default UI bar (40% brightness -> ContrastFallback) sliding smoothly into left edge (visible 0..199, true center=79.5)
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var tr2 = new FishingTracker();
        using (var fullDim = DefaultFrame(40, 240, 200, 96))
        {
            var f0 = tr2.AnalyzeFishFrame(fullDim, defRod, true, 1.00, true);
            Assert(f0.BoxFound && Math.Abs(f0.BoxLengthPx - 240.0) <= 6.0, "Dimmed prime failed");
        }
        using (var clippedDim = DefaultFrame(0, 200, 120, 96))
        {
            var f1 = tr2.AnalyzeFishFrame(clippedDim, defRod, false, 1.04, true);
            Assert(f1.BoxFound && Math.Abs(f1.BoxCenterX - 79.5) <= 8.0,
                string.Format("Dimmed ContrastFallback edge-clip center not compensated! got {0:0.1} vs 79.5", f1.BoxCenterX));
        }
    }

    private static void TestPersistedAccelPendingDupAndWallBrake()
    {
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();

        // 1. ResetCatchState preserves learned accel across catches while ResetSession & rod change reset it
        var tr = new FishingTracker();
        var fR = typeof(FishingTracker).GetField("_estAccelRight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        double bx = 200.0, bv = 0.0, dt = 1.0 / 90.0;
        for (int s = 0; s < 25; s++)
        {
            var fr = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = bx, TargetLineX = 650, BoxLengthPx = 200 };
            tr.ComputePdControl(fr, defRod, cfg, dt, true, 1.0 + s * dt);
            bv += 1600.0 * dt;
            bx += bv * dt;
        }
        double learned = (double)fR.GetValue(tr);
        Assert(learned > 1050.0, "Expected online accel estimator to learn high 1600 px/s^2 thrust, got " + learned);
        tr.ResetCatchState();
        double afterCatchReset = (double)fR.GetValue(tr);
        Assert(Math.Abs(afterCatchReset - learned) < 0.01, "ResetCatchState must preserve learned accel!");
        tr.ResetSession();
        Assert((double)fR.GetValue(tr) == 0.0, "ResetSession must clear learned accel");

        // 2. Pending non-hover dwell flip executes immediately on a duplicate 90Hz/60Hz scan once dwell expires
        var trDup = new FishingTracker();
        var cfgDup = new MacroConfig { MinSwitchIntervalMs = 60, DeadzonePx = 1.5 };
        // Establish initial HOLD at t=1.000 (stationary target slightly right)
        var fr0 = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = 340, TargetLineX = 360, BoxLengthPx = 220 };
        var d0 = trDup.ComputePdControl(fr0, defRod, cfgDup, 0.011, false, 1.000);
        Assert(d0.ShouldHold, "Initial step should HOLD");
        // At t=1.006 (6ms elapsed < 10ms braking dwell), box moves right fast enough to trigger predictive brake -> blocked by dwell!
        var fr1 = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = 344, TargetLineX = 360, BoxLengthPx = 220 };
        var d1 = trDup.ComputePdControl(fr1, defRod, cfgDup, 0.006, true, 1.006);
        Assert(d1.ShouldHold && d1.ModeLabel.EndsWith("(Hold)"), "Expected dwell hold at 6ms, got " + d1.ModeLabel);
        // At t=1.016 (10ms later, duplicate unchanged frame -> total 16ms >= 10ms dwell) -> MUST release immediately!
        var d2 = trDup.ComputePdControl(fr1, defRod, cfgDup, 0.010, true, 1.016);
        Assert(!d2.ShouldHold, "Duplicate frame stalled a pending dwell-expired release!");

        // 3. WallBrake cushions high-speed left-wall slam when fish is safely inside & not fleeing left
        var trWall = new FishingTracker();
        var fW1 = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = 170, TargetLineX = 55, BoxLengthPx = 220 };
        var fW2 = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = 150, TargetLineX = 55, BoxLengthPx = 220 };
        var fW3 = new TrackingFrameResult { FrameWidth = 776, FrameHeight = 36, BoxFound = true, TargetFound = true, BoxCenterX = 130, TargetLineX = 55, BoxLengthPx = 220 };
        trWall.ComputePdControl(fW1, defRod, cfg, 0.030, false, 1.000);
        trWall.ComputePdControl(fW2, defRod, cfg, 0.030, false, 1.030);
        var wOut = trWall.ComputePdControl(fW3, defRod, cfg, 0.030, false, 1.060); // boxLeftEdge=20, target=55 (35px inside >= 28.6px), vel=-667px/s
        Assert(wOut.ShouldHold && wOut.ModeLabel == "WallBrake",
            string.Format("Expected WallBrake cushion on -667px/s slam, got hold={0} mode={1}", wOut.ShouldHold, wOut.ModeLabel));

        // 4. Click-mode DetectShakeButton (AutoScaledCircle) rejects solid white snow blob (fill > 0.78)
        using (var snowBlob = new Bitmap(900, 500, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(snowBlob))
        {
            g.Clear(Color.FromArgb(40, 90, 140));
            g.FillRectangle(Brushes.White, 380, 210, 90, 90); // Solid white 90x90 snow patch
            var sh = FishingTracker.DetectShakeButton(snowBlob, ShakeClickType.AutoScaledCircle, 1080);
            Assert(!sh.Found, "AutoScaledCircle Shake detector falsely clicked solid white snow patch!");
        }
    }

    private static void TestV1010AuditAndSafeguards()
    {
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();

        // 1. v1.0.9 EdgeSave fires when fish is near right edge and moving AWAY from the bar (never fights predictive braking!)
        {
            var tr = new FishingTracker();
            var f1 = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxCenterX = 350, BoxLengthPx = 220, TargetLineX = 435 };
            var f2 = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxCenterX = 349, BoxLengthPx = 220, TargetLineX = 438 };
            tr.ComputePdControl(f1, defRod, cfg, 0.02, false, 1.00);
            var o = tr.ComputePdControl(f2, defRod, cfg, 0.02, false, 1.02);
            Assert(o.ShouldHold && o.ModeLabel == "EdgeSave",
                string.Format("Expected v1.0.9 EdgeSave on escaping edge threat, got hold={0} mode={1}", o.ShouldHold, o.ModeLabel));
        }

        // 2. Default nowSec = 0.0 synthesizes monotonic clock cleanly for pure v1.0.9 PD
        {
            var tr = new FishingTracker();
            var f = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxCenterX = 388, BoxLengthPx = 140, TargetLineX = 508 };
            var a = tr.ComputePdControl(f, defRod, cfg, 0.02, false, 0.0);
            Assert(a.ShouldHold && a.ModeLabel != "Recover", "Expected pure v1.0.9 HOLD with default nowSec=0.0, got " + a.ModeLabel);
        }

        // 5. C3: FishingLivenessGuard resets on slow +0.015 progress steps & spares tight centered hover flips
        {
            var guard = new FishingLivenessGuard();
            var slowFish = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxLeftX = 272, BoxRightX = 504, BoxCenterX = 388, BoxLengthPx = 232, TargetLineX = 340 };
            for (int i = 0; i < 540; i++) // 6 seconds at 90 FPS
            {
                double t = 1.0 + i * (1.0 / 90.0);
                if (i % 18 == 0) guard.NotifyProgress(0.10 + (i / 18) * 0.015); // +1.5% every 0.2s
                Assert(!guard.Update(slowFish, false, t, 2.8), "C3: Slow +1.5% progress creep false-aborted liveness guard at i=" + i);
            }

            guard.Reset();
            var tightHover = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxLeftX = 272, BoxRightX = 504, BoxCenterX = 388, BoxLengthPx = 232, TargetLineX = 392 };
            for (int i = 0; i < 450; i++) // 5 seconds flipping HOLD/REL every 15 frames while within +-4px
            {
                double t = 1.0 + i * (1.0 / 90.0);
                bool hold = ((i / 15) % 2) == 0;
                Assert(!guard.Update(tightHover, hold, t, 2.8), "C3: Tight centered hover flip false-aborted liveness guard!");
            }
        }

        // 6. M10: CastMeter handles odd height & invalid buffers without throwing
        {
            var meter = new CastMeter();
            Assert(!meter.IsReady(null, 100, 3, 30, 121, 1080), "M10: Null buffer should return false");
            Assert(!meter.IsReady(new byte[10], 100, 3, 30, 121, 1080), "M10: Short buffer should return false");
            byte[] oddBuf = new byte[121 * 120 * 3];
            Assert(!meter.IsReady(oddBuf, 120 * 3, 3, 120, 121, 1080), "M10: Odd height blank buffer should return false cleanly");
        }

        // 7. M9 & Pure-Black Hex: ToHex(0, false) == "#000000" and short OCR rods don't false-match substrings
        {
            Assert(RodProfile.ToHex(0, false) == "#000000", "Expected #000000 when allowNone=false");
            Assert(RodProfile.ToHex(0, true) == "None", "Expected None when allowNone=true");
            var cat = RodCatalog.BuildMergedCatalog(null);
            var falseMatch1 = RodCatalog.MatchFromOcrLines(new[] { "Spare Parts Inventory" }, cat);
            Assert(falseMatch1 == null || falseMatch1.Rod.Name != "Part", "M9: 'Parts' falsely matched short rod 'Part'!");
            var falseMatch2 = RodCatalog.MatchFromOcrLines(new[] { "Dried Seaweed" }, cat);
            Assert(falseMatch2 == null || falseMatch2.Rod.Name != "D.R.E.D.", "M9: 'Dried' falsely matched 'D.R.E.D.'!");
            var exactPart = RodCatalog.MatchFromOcrLines(new[] { "1  Part" }, cat);
            Assert(exactPart != null && exactPart.Rod.Name == "Part", "M9: Exact 'Part' hotbar label should still match!");
        }

        // 8. Config v5 -> v6 migration, hotkey conflict fix, and safeguard clamping
        {
            string tmp = Path.Combine(Path.GetTempPath(), "fisch_v6_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(tmp, "{\"ConfigVersion\":5,\"FreezeDetectKey\":\"F9\",\"EmergencyStopKey\":\"F12\",\"RefreshRod\":true,\"RodHotbarSlot\":99,\"AutoZoomOutSteps\":0,\"RodSafeguardFailedCasts\":99}");
                var loaded = MacroConfig.Load(tmp);
                Assert(loaded.ConfigVersion == 8, "ConfigVersion should migrate to 8");
                Assert(loaded.FreezeDetectKey == "F7", "Legacy F9 should migrate to F7, got " + loaded.FreezeDetectKey);
                Assert(loaded.EmergencyStopKey == "End", "Legacy F12 should migrate to End, got " + loaded.EmergencyStopKey);
                Assert(loaded.RodSafeguard == RodSafeguardMode.BeforeEveryCast, "Legacy RefreshRod=true should map to BeforeEveryCast");
                Assert(loaded.RodHotbarSlot == 9, "RodHotbarSlot should clamp to 9, got " + loaded.RodHotbarSlot);
                Assert(loaded.AutoZoomOutSteps == 1, "AutoZoomOutSteps should clamp to 1, got " + loaded.AutoZoomOutSteps);
                Assert(loaded.RodSafeguardFailedCasts == 6, "RodSafeguardFailedCasts should clamp to 6, got " + loaded.RodSafeguardFailedCasts);

                // Custom hotkey must NOT be overwritten during migration!
                File.WriteAllText(tmp, "{\"ConfigVersion\":5,\"FreezeDetectKey\":\"F10\",\"EmergencyStopKey\":\"Pause\",\"RefreshRod\":false}");
                var customHk = MacroConfig.Load(tmp);
                Assert(customHk.FreezeDetectKey == "F10" && customHk.EmergencyStopKey == "Pause",
                    "Custom v5 hotkeys should be preserved during v6 migration!");
                Assert(customHk.RodSafeguard == RodSafeguardMode.OnStuckOrNuke, "Default v6 safeguard should be OnStuckOrNuke");
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        // 9. UI regression: ApplyQuickShakeStyle must NOT pollute CustomRods, and Reset protects [Mine] rods
        {
            string tmp = Path.Combine(Path.GetTempPath(), "fisch_ui_test_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using (var engine = new MacroEngine(new MacroConfig()))
                using (var view = new FischMacroView(engine, tmp, MacroTheme.CreateDark(), () => IntPtr.Zero, null))
                {
                    var applyShake = typeof(FischMacroView).GetMethod("ApplyQuickShakeStyle",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    applyShake.Invoke(view, new object[] { ShakeMode.NoShake });
                    var snap = engine.GetConfigSnapshot();
                    Assert(snap.ShakeMode == ShakeMode.NoShake && !snap.AutoShake, "Quick shake mode did not update global config");
                    Assert(snap.CustomRods == null || snap.CustomRods.Count == 0,
                        "ApplyQuickShakeStyle polluted CustomRods with built-in rod override!");
                }
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }

        // 10. Rod Safeguard cadence guard prevents post-Nuke flip-flop unequip & respects focus-loss resume
        {
            Assert(!MacroEngine.ShouldTriggerStuckRodRecovery(0, 2, 0), "Should not trigger at 0 fails");
            Assert(!MacroEngine.ShouldTriggerStuckRodRecovery(1, 2, 0), "Should not trigger at 1 fail (threshold=2)");
            Assert(MacroEngine.ShouldTriggerStuckRodRecovery(2, 2, 0), "Should trigger at 2 fails");
            Assert(!MacroEngine.ShouldTriggerStuckRodRecovery(2, 2, 2), "Must NOT double-trigger at 2 fails after focus loss");
            Assert(!MacroEngine.ShouldTriggerStuckRodRecovery(3, 2, 2), "Must give 2 full cast attempts after re-equip (no flip-flop at fail #3!)");
            Assert(MacroEngine.ShouldTriggerStuckRodRecovery(4, 2, 2), "Should trigger again at fail #4");
            Assert(MacroEngine.ShouldTriggerStuckRodRecovery(1, 1, 0), "Threshold=1 should trigger on fail #1");
            Assert(!MacroEngine.ShouldTriggerStuckRodRecovery(1, 1, 1), "Threshold=1 must not double-trigger at fail #1");
        }

        // 11. Shared rod catalog JSON export produces valid portable catalog for mobile sync
        {
            string json = RodCatalog.ExportCatalogJson();
            var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            var root = ser.Deserialize<Dictionary<string, object>>(json);
            Assert(root != null && Convert.ToInt32(root["schemaVersion"]) == 1, "Invalid catalog JSON schemaVersion");
            Assert(Convert.ToString(root["appVersion"]) == MacroConfig.AppVersion, "Catalog JSON appVersion mismatch");
            var profiles = root["profiles"] as System.Collections.ArrayList;
            var stdNames = root["standardRodNames"] as System.Collections.ArrayList;
            Assert(profiles != null && profiles.Count >= 80, "Expected >=80 exported profiles");
            Assert(stdNames != null && stdNames.Count >= 100, "Expected >=100 exported standard rod names");
            Assert(json.Contains("\"Default UI\"") && json.Contains("\"Astraeus Serenade\"") && json.Contains("\"Onirifalx\"") && json.Contains("\"Fabulous Rod\""),
                "Missing expected key rods in exported catalog JSON");
        }
    }

    private static void TestBossGimmicksAndOffTargetDimming()
    {
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var fabRod = RodCatalog.GetBuiltInDefaultByName("Fabulous Rod");
        var oniRod = RodCatalog.GetBuiltInDefaultByName("Onirifalx");
        var astRod = RodCatalog.GetBuiltInDefaultByName("Astraeus Serenade");

        // 1. Fischipedia Apex & Boss Control Bar Color Overrides (BOTH Cold-Start active=false AND active=true!)
        var bossColors = new[]
        {
            Tuple.Create("Apex Leviathan (Cyan)", Color.FromArgb(40, 225, 240), Color.FromArgb(67, 75, 91)),
            Tuple.Create("Mosslurker (Light Green)", Color.FromArgb(105, 235, 115), Color.FromArgb(67, 75, 91)),
            Tuple.Create("Bloop Fish (Gray)", Color.FromArgb(128, 128, 132), Color.FromArgb(67, 75, 91)),
            Tuple.Create("Terrosunder (Light Tan)", Color.FromArgb(218, 198, 152), Color.FromArgb(67, 75, 91)),
            Tuple.Create("Bellona / War Boss (Vivid Red + white-shifted fish inside bar)", Color.FromArgb(230, 42, 46), Color.FromArgb(245, 245, 245)),
            Tuple.Create("Styx Angler (Vivid Purple + dimmed fish inside bar)", Color.FromArgb(152, 62, 235), Color.FromArgb(22, 24, 30)),
            Tuple.Create("Helios Sunray (Gold + slate fish)", Color.FromArgb(240, 182, 48), Color.FromArgb(67, 75, 91)),
            Tuple.Create("Frostwyrm / Poseidon (Ice Blue + white fish inside bar)", Color.FromArgb(52, 132, 245), Color.FromArgb(242, 246, 255))
        };
        foreach (var bc in bossColors)
        {
            // Cold-start (active=false) works when standard #434B5B fish line is present on #26282E track (exact v1.0.9 IDLE strictness);
            // Active fishing (active=true) handles ALL boss bar color overrides INCLUDING boss-recolored/shifted target lines!
            bool hasDefaultTargetColor = bc.Item3.R == 67 && bc.Item3.G == 75 && bc.Item3.B == 91;
            bool[] modes = hasDefaultTargetColor ? new[] { false, true } : new[] { true };
            foreach (bool active in modes)
            {
                // Fish target INSIDE the boss-tinted bar (x=370) AND outside (x=140)
                foreach (int tx in new[] { 370, 140 })
                {
                    using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.FromArgb(38, 40, 46)); // Standard track #26282E
                        using (var bx = new SolidBrush(bc.Item2)) g.FillRectangle(bx, 250, 4, 240, 28); // Center = 369.5
                        using (var tl = new SolidBrush(bc.Item3)) g.FillRectangle(tl, tx - 2, 0, 5, 36);
                        var tr = new FishingTracker();
                        var f = tr.AnalyzeFishFrame(bmp, defRod, true, 1.0, active);
                        Assert(FishingTracker.IsUsable(f, cfg),
                            string.Format("{0} (active={1}, tx={2}) failed! box={3} tgt={4} mode={5}", bc.Item1, active, tx, f.BoxFound, f.TargetFound, f.TrackingMode));
                        Assert(Math.Abs(f.BoxCenterX - 369.5) <= 6.0,
                            string.Format("{0} BoxCenterX off: {1:0.0} vs 369.5", bc.Item1, f.BoxCenterX));
                        Assert(Math.Abs(f.TargetLineX - tx) <= 6.0,
                            string.Format("{0} TargetLineX off: {1:0.0} vs {2}", bc.Item1, f.TargetLineX, tx));
                    }
                }
            }
        }

        // 2. Dreadfin BLACK Control Bar (darker than track!) at center & pinned to left wall on #26282E, and at center on translucent track!
        {
            var dreadCases = new[]
            {
                Tuple.Create(Color.FromArgb(38, 40, 46), 260, true),
                Tuple.Create(Color.FromArgb(38, 40, 46), 0, true),
                Tuple.Create(Color.FromArgb(62, 62, 62), 260, true)
            };
            foreach (var dc in dreadCases)
            {
                var trD = new FishingTracker();
                // Prime 1 active frame so active boss-bar tracking has recent live context
                using (var prime = DefaultFrame(260, 220, 370, 241))
                    Assert(trD.AnalyzeFishFrame(prime, defRod, true, 1.00, true).BoxFound, "Dreadfin prime failed");
                using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(dc.Item1);
                    using (var blk = new SolidBrush(Color.FromArgb(14, 14, 18))) g.FillRectangle(blk, dc.Item2, 3, 220, 30);
                    using (var tl = new SolidBrush(Color.FromArgb(185, 195, 210))) g.FillRectangle(tl, dc.Item2 + 110, 0, 5, 36);
                    var f = trD.AnalyzeFishFrame(bmp, defRod, true, 1.20, dc.Item3);
                    double expectedCenter = dc.Item2 + 109.5;
                    Assert(FishingTracker.IsUsable(f, cfg),
                        string.Format("Dreadfin black bar (track={0}, left={1}) failed! box={2} tgt={3} mode={4}", dc.Item1, dc.Item2, f.BoxFound, f.TargetFound, f.TrackingMode));
                    Assert(Math.Abs(f.BoxCenterX - expectedCenter) <= 6.0,
                        string.Format("Dreadfin BoxCenterX off (left={0}): {1:0.0} vs {2:0.0}", dc.Item2, f.BoxCenterX, expectedCenter));
                    Assert(Math.Abs(f.TargetLineX - (dc.Item2 + 112)) <= 6.0,
                        string.Format("Dreadfin TargetLineX off: {0:0.0}", f.TargetLineX));
                }
            }
        }

        // 3. Off-target dimmed Default UI bar over shifted translucent snow/water/boss tracks (0% TrackCoverage!) & wide 82% dimmed bar
        {
            var tr = new FishingTracker();
            // Prime 1 active frame on translucent snow track (62,62,62)
            using (var prime = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(prime))
            {
                g.Clear(Color.FromArgb(62, 62, 62));
                using (var bx = new SolidBrush(Color.FromArgb(241, 241, 241))) g.FillRectangle(bx, 250, 4, 220, 28);
                using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 360, 0, 6, 36);
                var fp = tr.AnalyzeFishFrame(prime, defRod, true, 1.00, true);
                Assert(FishingTracker.IsUsable(fp, cfg), "Translucent track prime failed");
            }
            // Now fish darts outside -> bar dims off-target to (102,102,102) AND deep dim (76,76,76) (dist ~24 RGB, 0% TrackCoverage!)
            double dimTime = 1.12;
            foreach (int dimVal in new[] { 102, 76 })
            {
                using (var dimSnow = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(dimSnow))
                {
                    g.Clear(Color.FromArgb(62, 62, 62));
                    using (var bx = new SolidBrush(Color.FromArgb(dimVal, dimVal, dimVal))) g.FillRectangle(bx, 250, 4, 220, 28);
                    using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 140, 0, 6, 36);
                    var fd = tr.AnalyzeFishFrame(dimSnow, defRod, false, dimTime, true);
                    dimTime += 0.04;
                    Assert(FishingTracker.IsUsable(fd, cfg) && Math.Abs(fd.BoxCenterX - 359.5) <= 6.0 && Math.Abs(fd.TargetLineX - 142.5) <= 6.0,
                        string.Format("Off-target dimmed bar (val={0}) over translucent snow track lost! box={1} tgt={2} cx={3:0.1} mode={4}",
                            dimVal, fd.BoxFound, fd.TargetFound, fd.BoxCenterX, fd.TrackingMode));
                }
            }
            // Wide 82% control bar (only 18% track visible < 20%!) dimmed off-target to 40% during active fight
            var trWide = new FishingTracker();
            using (var widePrime = DefaultFrame(70, 636, 388, 241))
                Assert(trWide.AnalyzeFishFrame(widePrime, defRod, true, 1.00, true).BoxFound, "Wide 82% prime failed");
            using (var wideDim = DefaultFrame(70, 636, 30, 96))
            {
                var fw = trWide.AnalyzeFishFrame(wideDim, defRod, false, 1.15, true);
                Assert(FishingTracker.IsUsable(fw, cfg) && Math.Abs(fw.BoxCenterX - 387.5) <= 6.0,
                    "Wide 82% off-target dimmed bar failed! box=" + fw.BoxFound + " mode=" + fw.TrackingMode);
            }
        }

        // 4. Boss bar color-overrides on Custom UIs (Onirifalx, Astraeus Serenade, Fabulous Rod)
        {
            // Onirifalx hit by Mosslurker light green & Bellona red bar
            foreach (Color bossCol in new[] { Color.FromArgb(105, 235, 115), Color.FromArgb(230, 42, 46) })
            {
                using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(18, 18, 20)); // Onirifalx track #121214
                    using (var bx = new SolidBrush(bossCol)) g.FillRectangle(bx, 210, 3, 340, 30); // Center = 379.5
                    using (var tl = new SolidBrush(Color.FromArgb(6, 6, 6))) g.FillRectangle(tl, 320, 0, 6, 36);
                    var f = new FishingTracker().AnalyzeFishFrame(bmp, oniRod, true, 1.0, true);
                    Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.BoxCenterX - 379.5) <= 6.0 && Math.Abs(f.TargetLineX - 322.5) <= 6.0,
                        string.Format("Onirifalx boss-tinted ({0}) failed! box={1} tgt={2} cx={3:0.1} mode={4}", bossCol, f.BoxFound, f.TargetFound, f.BoxCenterX, f.TrackingMode));
                }
            }
            // Astraeus Serenade hit by Apex Leviathan cyan & Boss red bar on dark Astraeus track
            foreach (Color bossCol in new[] { Color.FromArgb(40, 225, 240), Color.FromArgb(230, 42, 46) })
            {
                using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(37, 30, 46)); // Astraeus track #251E2E
                    using (var bx = new SolidBrush(bossCol)) g.FillRectangle(bx, 200, 3, 320, 30); // Center = 359.5
                    using (var tl = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(tl, 420, 0, 5, 36);
                    var f = new FishingTracker().AnalyzeFishFrame(bmp, astRod, true, 1.0, true);
                    Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.BoxCenterX - 359.5) <= 6.0 && Math.Abs(f.TargetLineX - 422.0) <= 6.0,
                        string.Format("Astraeus boss-tinted ({0}) failed! box={1} tgt={2} cx={3:0.1} mode={4}", bossCol, f.BoxFound, f.TargetFound, f.BoxCenterX, f.TrackingMode));
                }
            }
            // Fabulous Rod hit by Apex Leviathan cyan bar
            using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(31, 28, 31));
                using (var bx = new SolidBrush(Color.FromArgb(40, 225, 240))) g.FillRectangle(bx, 240, 4, 240, 28);
                using (var tl = new SolidBrush(Color.FromArgb(232, 193, 209))) g.FillRectangle(tl, 160, 0, 6, 36);
                var f = new FishingTracker().AnalyzeFishFrame(bmp, fabRod, true, 1.0, true);
                Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.BoxCenterX - 359.5) <= 6.0 && Math.Abs(f.TargetLineX - 162.5) <= 6.0,
                    "Fabulous Rod boss-tinted cyan failed! mode=" + f.TrackingMode);
            }
        }

        // 5. Dynamic Boss Bar Shrink (-70% Profane Leviathan Whip) & Restore on Default UI + Onirifalx
        {
            var tr = new FishingTracker();
            using (var wide = DefaultFrame(20, 360, 100, 241))
            {
                var f0 = tr.AnalyzeFishFrame(wide, defRod, true, 1.00, true);
                Assert(f0.BoxFound && Math.Abs(f0.BoxLengthPx - 360.0) <= 4.0, "Shrink prime failed");
            }
            // Sustained 3-frame -70% shrink near left side (360px -> 108px, dimmed off-target)
            using (var shrunk = DefaultFrame(20, 108, 74, 96))
            {
                for (int i = 0; i < 3; i++)
                {
                    var fs = tr.AnalyzeFishFrame(shrunk, defRod, false, 1.15 + i * 0.02, true);
                    Assert(fs.BoxFound && Math.Abs(fs.BoxLengthPx - 108.0) <= 6.0, "Shrunk bar frame failed");
                }
            }
            // Now slide the shrunk 108px bar smoothly 28px into the left edge (visible 0..79 -> true center = 25.5, NOT -100!)
            using (var shrunkClip = DefaultFrame(0, 80, 40, 96))
            {
                var fc = tr.AnalyzeFishFrame(shrunkClip, defRod, false, 1.22, true);
                Assert(fc.BoxFound && Math.Abs(fc.BoxCenterX - 25.5) <= 8.0,
                    string.Format("Stale pre-shrink width distorted clipped center! found={0} got {1:0.0} (len={2:0.0}) vs 25.5", fc.BoxFound, fc.BoxCenterX, fc.BoxLengthPx));
            }
            // Debuff expires (108px -> 360px): adapts smoothly back to 360px after 3 unclipped frames
            using (var restored = DefaultFrame(120, 360, 240, 241))
            {
                for (int i = 0; i < 3; i++)
                {
                    var fr = tr.AnalyzeFishFrame(restored, defRod, true, 1.40 + i * 0.02, true);
                    Assert(fr.BoxFound && Math.Abs(fr.BoxLengthPx - 360.0) <= 6.0, "Restored bar frame failed");
                }
            }

            // Onirifalx sustained -60% Leviathan shrink (380px -> 152px) must recover after 3 frames instead of locking out!
            var trOni = new FishingTracker();
            Action<int, int, double, bool> drawOni = (left, width, t, expectBox) =>
            {
                using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.FromArgb(18, 18, 20));
                    for (int x = left; x < left + width; x++)
                    {
                        double u = (double)(x - left) / Math.Max(1, width - 1);
                        int r = (int)Math.Round(180 * (1 - u) + 102 * u);
                        int gg = (int)Math.Round(222 * (1 - u) + 137 * u);
                        int b = (int)Math.Round(246 * (1 - u) + 181 * u);
                        using (var pen = new Pen(Color.FromArgb(r, gg, b))) g.DrawLine(pen, x, 2, x, 33);
                    }
                    using (var tb = new SolidBrush(Color.FromArgb(8, 8, 8))) g.FillRectangle(tb, left + width / 2, 0, 6, 36);
                    var f = trOni.AnalyzeFishFrame(bmp, oniRod, true, t, true);
                    if (expectBox)
                        Assert(f.BoxFound && Math.Abs(f.BoxLengthPx - width) <= 8.0,
                            string.Format("Onirifalx shrink failed at width={0}, t={1:0.2}: found={2} len={3:0.1}", width, t, f.BoxFound, f.BoxLengthPx));
                }
            };
            drawOni(190, 380, 1.00, true);
            drawOni(304, 152, 1.02, false); // confirm 1
            drawOni(304, 152, 1.04, false); // confirm 2
            drawOni(304, 152, 1.06, true);  // confirm 3 -> adapted to 152px!
        }

        // 6. Boss Stagger/Freeze liveness grace (Elder Mossjaw 1.8s stagger / Frostwyrm freeze never aborts live fight!)
        {
            var guard = new FishingLivenessGuard();
            // Live motion first (box moves 40px) -> marks fight live
            var fStart = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxLeftX = 240, BoxRightX = 472, BoxCenterX = 356, BoxLengthPx = 232, TargetLineX = 420 };
            var fMoved = new TrackingFrameResult { FrameWidth = 776, BoxFound = true, TargetFound = true, BoxLeftX = 280, BoxRightX = 512, BoxCenterX = 396, BoxLengthPx = 232, TargetLineX = 420 };
            Assert(!guard.Update(fStart, true, 1.00, 2.8), "Initial frame tripped");
            Assert(!guard.Update(fMoved, true, 1.10, 2.8), "Moved frame tripped");
            // Boss freezes input for 3.6s (exceeds 2.8s static threshold, stays below 5.5s live grace!)
            for (int i = 1; i <= 324; i++)
                Assert(!guard.Update(fMoved, true, 1.10 + i * (1.0 / 90.0), 2.8), "Boss freeze prematurely aborted live fight at i=" + i);
            // Permanent dead stall eventually still exits safely after 5.5s
            bool eventualAbort = false;
            for (int i = 325; i <= 540; i++)
            {
                if (guard.Update(fMoved, true, 1.10 + i * (1.0 / 90.0), 2.8)) { eventualAbort = true; break; }
            }
            Assert(eventualAbort, "Live fight permanent freeze never exited after 5.5s safety cap");
        }

        // 7. Extra negative safeguards: thin 20px vivid RED/CYAN HUD meters & stray 28px red slash on empty dark track MUST reject!
        foreach (Color hudCol in new[] { Color.FromArgb(230, 42, 46), Color.FromArgb(40, 225, 240), Color.FromArgb(105, 235, 115) })
        {
            using (var thinHud = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(thinHud))
            {
                g.Clear(Color.FromArgb(38, 40, 46));
                using (var br = new SolidBrush(hudCol)) g.FillRectangle(br, 40, 8, 360, 20); // Only 20/36 = 55.6% tall!
                using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 350, 0, 5, 36);
                foreach (bool active in new[] { false, true })
                {
                    var f = new FishingTracker().AnalyzeFishFrame(thinHud, defRod, false, 1.0, active);
                    Assert(!FishingTracker.IsUsable(f, cfg),
                        string.Format("Thin 20px {0} HUD meter (active={1}) falsely matched as boss bar! mode={2}", hudCol, active, f.TrackingMode));
                }
            }
        }
        using (var straySlash = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(straySlash))
        {
            g.Clear(Color.FromArgb(38, 40, 46));
            using (var red = new SolidBrush(Color.FromArgb(240, 25, 25))) g.FillRectangle(red, 350, 0, 28, 36); // Narrow 28px slash
            using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 520, 0, 5, 36);
            var f = new FishingTracker().AnalyzeFishFrame(straySlash, defRod, false, 1.0, false);
            Assert(!FishingTracker.IsUsable(f, cfg), "Stray 28px red slash on empty dark track cold-started FISHING!");
        }

        // 8. Audit hardening regressions (#1-#9):
        // 8a (#1): Narrow 50px (-70% Leviathan shrunk + dimmed) bar (<8% width) still locks via p97!
        {
            var trNar = new FishingTracker();
            using (var p = DefaultFrame(270, 232, 386, 241))
                Assert(trNar.AnalyzeFishFrame(p, defRod, true, 1.00, true).BoxFound, "Narrow prime failed");
            using (var tiny = DefaultFrame(360, 50, 385, 96))
            {
                var fn = trNar.AnalyzeFishFrame(tiny, defRod, false, 1.04, true);
                Assert(fn.BoxFound && Math.Abs(fn.BoxCenterX - 384.5) <= 6.0,
                    string.Format("Audit #1: 50px shrunk dimmed bar lost! found={0} cx={1:0.0} mode={2}", fn.BoxFound, fn.BoxCenterX, fn.TrackingMode));
            }
        }
        // 8b (#2): Edge dark-fish shadow (0..130) + bright cyan ocean (131..775) MUST reject on IDLE, fresh active, & right after catch!
        using (var edgeOcean = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(edgeOcean))
        {
            g.Clear(Color.FromArgb(80, 232, 250));
            using (var fish = new SolidBrush(Color.FromArgb(38, 57, 64))) g.FillRectangle(fish, 0, 0, 130, 36);
            using (var fin = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(fin, 420, 0, 5, 36);
            foreach (bool active in new[] { false, true })
            {
                var f = new FishingTracker().AnalyzeFishFrame(edgeOcean, defRod, false, 1.0, active);
                Assert(!FishingTracker.IsUsable(f, cfg) && !FishingTracker.IsBarPresent(f),
                    string.Format("Audit #2: Edge dark-fish + cyan ocean matched (active={0})! mode={1}", active, f.TrackingMode));
            }
            var trAfter = new FishingTracker();
            using (var live = DefaultFrame(260, 232, 376, 241))
                Assert(trAfter.AnalyzeFishFrame(live, defRod, true, 1.00, true).BoxFound, "After-catch prime failed");
            var fAfter = trAfter.AnalyzeFishFrame(edgeOcean, defRod, false, 1.05, true);
            Assert(!FishingTracker.IsBarPresent(fAfter),
                "Audit #2: Edge dark-fish + cyan ocean stayed IsBarPresent right after catch! mode=" + fAfter.TrackingMode);
        }
        // 8c (#3): Wide 62% (480px) boss-recolored Astraeus bar locks cleanly, AND thin 20px purple Power bar rejects on Astraeus & Onirifalx!
        using (var wideAst = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(wideAst))
        {
            g.Clear(Color.FromArgb(37, 30, 46)); // TrackCoverage = 38% < 55%!
            using (var cyan = new SolidBrush(Color.FromArgb(40, 225, 240))) g.FillRectangle(cyan, 148, 3, 480, 30);
            using (var tl = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(tl, 390, 0, 5, 36);
            var fa = new FishingTracker().AnalyzeFishFrame(wideAst, astRod, true, 1.0, true);
            Assert(FishingTracker.IsUsable(fa, cfg) && Math.Abs(fa.BoxCenterX - 387.5) <= 6.0,
                "Audit #3: Wide 62% boss-recolored Astraeus bar failed! box=" + fa.BoxFound + " mode=" + fa.TrackingMode);
        }
        using (var powerDark = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(powerDark))
        {
            g.Clear(Color.FromArgb(30, 26, 40)); // Matches both Astraeus dark purple & Onirifalx dark track
            using (var purple = new SolidBrush(Color.FromArgb(148, 108, 245))) g.FillRectangle(purple, 40, 8, 310, 20); // 20/36 = 55.6% tall!
            using (var txt = new SolidBrush(Color.FromArgb(140, 122, 130))) g.FillRectangle(txt, 260, 0, 5, 36);
            foreach (var r in new[] { astRod, oniRod })
            foreach (bool active in new[] { false, true })
            {
                var fp = new FishingTracker().AnalyzeFishFrame(powerDark, r, false, 1.0, active);
                Assert(!FishingTracker.IsUsable(fp, cfg),
                    string.Format("Audit #3/#6: Thin 20px Power bar falsely matched on {0} (active={1})! mode={2}", r.Name, active, fp.TrackingMode));
            }
        }
        // 8d (#4): Wide 78% Dreadfin black bar on #26282E & Live-Regression A (dark biome dimmed white bar at left wall MUST NOT invert!)
        using (var dreadWide = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(dreadWide))
        {
            g.Clear(Color.FromArgb(38, 40, 46));
            using (var blk = new SolidBrush(Color.FromArgb(14, 14, 18))) g.FillRectangle(blk, 85, 3, 605, 30); // 78% wide!
            using (var tl = new SolidBrush(Color.FromArgb(190, 200, 215))) g.FillRectangle(tl, 385, 0, 5, 36);
            var fw = new FishingTracker().AnalyzeFishFrame(dreadWide, defRod, true, 1.0, true);
            Assert(FishingTracker.IsUsable(fw, cfg) && Math.Abs(fw.BoxCenterX - 387.0) <= 6.0,
                string.Format("Audit #4: Wide 78% Dreadfin black bar failed! box={0} cx={1:0.0} mode={2}", fw.BoxFound, fw.BoxCenterX, fw.TrackingMode));
        }
        // Live-Regression A: Night / Atlantis / Olympus dark track (19,20,23) + dimmed white bar (92,92,92) at LEFT WALL (x=0..231):
        // MUST lock onto x=0..231 (cx~115.5) and NEVER invert onto the empty right track!
        {
            var trDarkWall = new FishingTracker();
            using (var prime = DefaultFrame(20, 232, 380, 241))
                Assert(trDarkWall.AnalyzeFishFrame(prime, defRod, false, 1.00, true).BoxFound, "Dark-wall prime failed");
            using (var darkWall = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(darkWall))
            {
                g.Clear(Color.FromArgb(19, 20, 23));
                using (var dimBar = new SolidBrush(Color.FromArgb(92, 92, 92))) g.FillRectangle(dimBar, 0, 4, 232, 28);
                using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 378, 0, 5, 36);
                var fd = trDarkWall.AnalyzeFishFrame(darkWall, defRod, false, 1.04, true);
                Assert(FishingTracker.IsUsable(fd, cfg) && Math.Abs(fd.BoxCenterX - 115.5) <= 6.0,
                    string.Format("Live-Reg A: Dimmed white bar at left wall over dark biome inverted! box={0} cx={1:0.0} mode={2}", fd.BoxFound, fd.BoxCenterX, fd.TrackingMode));
            }
        }
        // Live-Regression B: Semi-transparent track (42,44,50) with 90px dark avatar/rock shadow (18,18,22) behind left end:
        // MUST lock onto the real dimmed bar (x=260..479, cx~369.5) and NEVER merge the track into a 680px frozen slab!
        using (var shadowTrack = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(shadowTrack))
        {
            g.Clear(Color.FromArgb(42, 44, 50));
            using (var sh = new SolidBrush(Color.FromArgb(18, 18, 22))) g.FillRectangle(sh, 0, 0, 90, 36);
            using (var dimBar = new SolidBrush(Color.FromArgb(105, 105, 105))) g.FillRectangle(dimBar, 260, 4, 220, 28);
            using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 540, 0, 5, 36);
            var fs = new FishingTracker().AnalyzeFishFrame(shadowTrack, defRod, false, 1.0, true);
            Assert(FishingTracker.IsUsable(fs, cfg) && Math.Abs(fs.BoxCenterX - 369.5) <= 6.0 && Math.Abs(fs.BoxLengthPx - 220.0) <= 8.0,
                string.Format("Live-Reg B: 90px shadow under translucent track hijacked bg! cx={0:0.0} len={1:0.0} mode={2}", fs.BoxCenterX, fs.BoxLengthPx, fs.TrackingMode));
        }
        // Live-Regression C: Dark Atlantis/Olympus IDLE scenery (dark floor + glowing rock + pillar edge, NO real bar)
        // MUST stay 100% idle (BoxFound=false, IsUsable=false) so Auto-Cast NEVER gets blocked!
        using (var idleDark = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(idleDark))
        {
            g.Clear(Color.FromArgb(44, 48, 56));
            using (var rock = new SolidBrush(Color.FromArgb(165, 145, 110))) g.FillRectangle(rock, 240, 0, 220, 36);
            using (var pillar = new SolidBrush(Color.FromArgb(20, 22, 26))) g.FillRectangle(pillar, 600, 0, 5, 36);
            var fi = new FishingTracker().AnalyzeFishFrame(idleDark, defRod, false, 1.0, false);
            Assert(!fi.BoxFound && !FishingTracker.IsUsable(fi, cfg),
                string.Format("Live-Reg C: Dark Atlantis/Olympus IDLE scenery blocked Auto-Cast! box={0} mode={1}", fi.BoxFound, fi.TrackingMode));
        }
        // 8e (#5): Active fishing followed by narrow 28px red slash on empty dark track must NOT hijack BossTintContrast!
        {
            var trSl = new FishingTracker();
            using (var live = DefaultFrame(260, 232, 376, 241))
                Assert(trSl.AnalyzeFishFrame(live, defRod, true, 1.00, true).BoxFound, "Slash prime failed");
            using (var emptyRedSlash = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(emptyRedSlash))
            {
                g.Clear(Color.FromArgb(38, 40, 46));
                using (var red = new SolidBrush(Color.FromArgb(245, 22, 26))) g.FillRectangle(red, 360, 0, 28, 36);
                var fs = trSl.AnalyzeFishFrame(emptyRedSlash, defRod, false, 1.04, true);
                Assert(!fs.BoxFound, "Audit #5: 28px red slash on empty dark track hijacked BossTintContrast! mode=" + fs.TrackingMode);
            }
        }
        // 8f (#6): Onirifalx boss-tinted bar 12px from left wall must NOT let #121214 wall sliver steal black target!
        using (var oniWall = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(oniWall))
        {
            g.Clear(Color.FromArgb(18, 18, 20));
            using (var green = new SolidBrush(Color.FromArgb(105, 235, 115))) g.FillRectangle(green, 12, 3, 340, 30);
            using (var blk = new SolidBrush(Color.FromArgb(4, 4, 4))) g.FillRectangle(blk, 240, 0, 6, 36);
            var fo = new FishingTracker().AnalyzeFishFrame(oniWall, oniRod, true, 1.0, true);
            Assert(FishingTracker.IsUsable(fo, cfg) && Math.Abs(fo.TargetLineX - 242.5) <= 6.0,
                string.Format("Audit #6: Onirifalx wall sliver stole target! tx={0:0.0}", fo.TargetLineX));
        }
        // 8g (#7): Vertically padded 50px FishArea around a 28px cyan boss bar locks cleanly!
        using (var padded = new Bitmap(776, 50, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(padded))
        {
            g.Clear(Color.FromArgb(30, 95, 145)); // Ocean padding above & below the 28px bar band
            using (var trk = new SolidBrush(Color.FromArgb(38, 40, 46))) g.FillRectangle(trk, 0, 11, 776, 28);
            using (var cyan = new SolidBrush(Color.FromArgb(40, 225, 240))) g.FillRectangle(cyan, 250, 11, 240, 28);
            using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 370, 11, 5, 28);
            foreach (bool active in new[] { false, true })
            {
                var fp = new FishingTracker().AnalyzeFishFrame(padded, defRod, true, 1.0, active);
                Assert(FishingTracker.IsUsable(fp, cfg) && Math.Abs(fp.BoxCenterX - 369.5) <= 6.0,
                    string.Format("Audit #7: Padded 50px FishArea boss bar failed (active={0})! box={1} mode={2}", active, fp.BoxFound, fp.TrackingMode));
            }
        }
        // 8h (#9): Shrunk 110px cyan boss bar crossed by a 28px Rage RED slash stays locked!
        using (var bossSlash = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bossSlash))
        {
            g.Clear(Color.FromArgb(38, 40, 46));
            using (var cyan = new SolidBrush(Color.FromArgb(40, 225, 240))) g.FillRectangle(cyan, 330, 4, 110, 28);
            using (var red = new SolidBrush(Color.FromArgb(245, 22, 26))) g.FillRectangle(red, 370, 0, 28, 36);
            using (var tl = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(tl, 180, 0, 5, 36);
            var fbs = new FishingTracker().AnalyzeFishFrame(bossSlash, defRod, true, 1.0, true);
            Assert(FishingTracker.IsUsable(fbs, cfg) && Math.Abs(fbs.BoxCenterX - 384.5) <= 6.0,
                string.Format("Audit #9: 28px red slash broke 110px cyan boss bar! box={0} cx={1:0.0} mode={2}", fbs.BoxFound, fbs.BoxCenterX, fbs.TrackingMode));
        }

        // 9. Post-catch & fish-caught regression guards (real 23-37-10.mp4 + Astraeus post-catch video regressions):
        // 9a: Warm reddish held fish (50,29,34) on left + bright cyan ocean (104,211,214) on right MUST reject in IDLE & post-catch ACTIVE!
        using (var caughtOcean = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(caughtOcean))
        {
            g.Clear(Color.FromArgb(50, 29, 34));
            using (var cy = new SolidBrush(Color.FromArgb(104, 211, 214))) g.FillRectangle(cy, 555, 0, 221, 36);
            using (var ln = new SolidBrush(Color.FromArgb(67, 75, 91))) g.FillRectangle(ln, 255, 0, 6, 36);
            var fIdle = new FishingTracker().AnalyzeFishFrame(caughtOcean, defRod, false, 1.0, false);
            Assert(!fIdle.BoxFound && !FishingTracker.IsBarPresent(fIdle), "Reg 9a: Caught fish + cyan ocean triggered IDLE! mode=" + fIdle.TrackingMode);
            var trPost = new FishingTracker();
            using (var p = DefaultFrame(250, 260, 380, 241))
                Assert(trPost.AnalyzeFishFrame(p, defRod, true, 1.00, true).BoxFound, "9a prime failed");
            var fPost = trPost.AnalyzeFishFrame(caughtOcean, defRod, false, 1.05, true);
            Assert(!fPost.BoxFound && !FishingTracker.IsBarPresent(fPost), "Reg 9a: Caught fish + cyan ocean stayed stuck post-catch! mode=" + fPost.TrackingMode);
        }
        // 9b: White multi-gap "You just caught a ..." / bait text over dark water MUST reject in IDLE & post-catch ACTIVE!
        using (var caughtText = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(caughtText))
        {
            g.Clear(Color.FromArgb(20, 28, 38));
            using (var wh = new SolidBrush(Color.FromArgb(235, 235, 235)))
            {
                for (int x = 220; x < 550; x += 8) g.FillRectangle(wh, x, 6, 5, 24);
            }
            using (var ln = new SolidBrush(Color.FromArgb(55, 60, 72))) g.FillRectangle(ln, 385, 0, 5, 36);
            var fIdle = new FishingTracker().AnalyzeFishFrame(caughtText, defRod, false, 1.0, false);
            Assert(!fIdle.BoxFound && !FishingTracker.IsBarPresent(fIdle), "Reg 9b: White caught-banner text triggered IDLE! mode=" + fIdle.TrackingMode);
            var trPost = new FishingTracker();
            using (var p = DefaultFrame(250, 260, 380, 241))
                Assert(trPost.AnalyzeFishFrame(p, defRod, true, 1.00, true).BoxFound, "9b prime failed");
            var fPost = trPost.AnalyzeFishFrame(caughtText, defRod, false, 1.05, true);
            Assert(!fPost.BoxFound && !FishingTracker.IsBarPresent(fPost), "Reg 9b: White caught-banner text stayed stuck post-catch! mode=" + fPost.TrackingMode);
        }
        // 9c: Pink held fish over teal dark water (18,42,54) & black shadow on medium-gray dock (62,66,72) MUST clear post-catch!
        using (var pinkFish = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(pinkFish))
        {
            g.Clear(Color.FromArgb(18, 42, 54));
            using (var sh = new SolidBrush(Color.FromArgb(22, 24, 28))) g.FillRectangle(sh, 280, 0, 220, 36);
            using (var pk = new SolidBrush(Color.FromArgb(210, 175, 185))) g.FillRectangle(pk, 315, 4, 150, 28);
            using (var fn = new SolidBrush(Color.FromArgb(45, 35, 40))) g.FillRectangle(fn, 380, 0, 6, 36);
            var trPost = new FishingTracker();
            using (var p = DefaultFrame(250, 260, 380, 241))
                Assert(trPost.AnalyzeFishFrame(p, defRod, true, 1.00, true).BoxFound, "9c prime failed");
            var fPost = trPost.AnalyzeFishFrame(pinkFish, defRod, false, 1.05, true);
            Assert(!fPost.BoxFound && !FishingTracker.IsBarPresent(fPost), "Reg 9c: Pink held fish over teal water stayed stuck post-catch! mode=" + fPost.TrackingMode);
        }
        // 9d: Snow border rows y=0..2, 34..35 (138..172 gray) above/below translucent track (59,59,59) MUST NOT bloat 286px bar to 602px!
        using (var snowBorder = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(snowBorder))
        {
            g.Clear(Color.FromArgb(59, 59, 59));
            using (var topB = new SolidBrush(Color.FromArgb(155, 155, 155)))
            {
                g.FillRectangle(topB, 85, 0, 602, 3);
                g.FillRectangle(topB, 85, 34, 602, 2);
            }
            using (var bar = new SolidBrush(Color.FromArgb(241, 241, 241))) g.FillRectangle(bar, 244, 0, 286, 36);
            using (var ln = new SolidBrush(Color.FromArgb(66, 74, 91))) g.FillRectangle(ln, 385, 0, 5, 36);
            var f = new FishingTracker().AnalyzeFishFrame(snowBorder, defRod, true, 1.0, true);
            Assert(FishingTracker.IsUsable(f, cfg) && Math.Abs(f.BoxLengthPx - 286.0) <= 10.0,
                string.Format("Reg 9d: Snow top/bottom border bloated bar length to {0:0.0}px (expected 286px)!", f.BoxLengthPx));
        }
    }

    private static void TestHalibutHarpoonTrackingAndGimmick()
    {
        var cfg = new MacroConfig();
        var halibut = RodCatalog.GetBuiltInDefaultByName("Halibut Harpoon");
        Assert(halibut != null && halibut.BoxColor1 == 0x5348A0 && halibut.BoxColor3 == 0,
            "Halibut Harpoon profile colors not calibrated");

        // 1. Base indigo/purple Halibut Harpoon (normal + dimmed) with black outer margins & black barbed harpoon
        using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            using (var tr = new SolidBrush(Color.FromArgb(42, 38, 117))) g.FillRectangle(tr, 24, 0, 728, 36);
            using (var bar = new SolidBrush(Color.FromArgb(83, 72, 160))) g.FillRectangle(bar, 230, 3, 280, 30);
            using (var hp = new SolidBrush(Color.FromArgb(11, 11, 16))) g.FillRectangle(hp, 380, 0, 6, 36);
            var f = new FishingTracker().AnalyzeFishFrame(bmp, halibut, false, 1.0, false);
            Assert(FishingTracker.IsUsable(f, cfg) && f.TrackingMode == "HalibutIndigo",
                "Base Halibut Harpoon failed: mode=" + f.TrackingMode + " box=" + f.BoxFound + " tgt=" + f.TargetFound);
            Assert(Math.Abs(f.BoxCenterX - 369.5) <= 6.0 && Math.Abs(f.TargetLineX - 382.5) <= 5.0,
                string.Format("Base Halibut coords off: box={0:0.0} tgt={1:0.0}", f.BoxCenterX, f.TargetLineX));
        }

        // 2. Emerald/forest-green mastery skin (Flak Krakenling) with 2px dark inner vertical grooves at bar edges!
        using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(29, 50, 78)); // Deep navy track
            using (var bar = new SolidBrush(Color.FromArgb(22, 43, 36))) g.FillRectangle(bar, 210, 4, 340, 28);
            using (var rim = new SolidBrush(Color.FromArgb(20, 80, 57)))
            {
                g.FillRectangle(rim, 210, 0, 340, 4);
                g.FillRectangle(rim, 210, 32, 340, 4);
            }
            // Dark inner vertical grooves right inside left/right edges (must NOT steal fish target!)
            using (var groove = new SolidBrush(Color.FromArgb(5, 25, 20)))
            {
                g.FillRectangle(groove, 212, 2, 2, 32);
                g.FillRectangle(groove, 546, 2, 2, 32);
            }
            // Real black barbed harpoon at x=420
            using (var hp = new SolidBrush(Color.FromArgb(4, 8, 6))) g.FillRectangle(hp, 418, 0, 5, 36);

            var f = new FishingTracker().AnalyzeFishFrame(bmp, halibut, true, 1.0, true);
            Assert(FishingTracker.IsUsable(f, cfg) && f.TrackingMode == "HalibutEmerald",
                "Halibut Emerald skin failed: mode=" + f.TrackingMode);
            Assert(Math.Abs(f.BoxCenterX - 379.5) <= 6.0 && Math.Abs(f.TargetLineX - 420.0) <= 5.0,
                string.Format("Halibut Emerald coords off (edge groove?): box={0:0.0} tgt={1:0.0}", f.BoxCenterX, f.TargetLineX));
        }

        // 3. '!' Harpoon landing zone badge detection + electric-cyan flying harpoon rejection
        var fishArea = new ScreenRect(200, 800, 600, 32);
        double expCy;
        var badgeRect = HalibutHarpoonGimmick.ComputeBadgeScanRect(fishArea, out expCy);
        using (var roi = new Bitmap(badgeRect.Width, badgeRect.Height, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(roi))
        {
            g.Clear(Color.FromArgb(25, 30, 38));
            // Fake electric-cyan flying harpoon with indigo halo at x=120 (must reject!)
            using (var halo = new SolidBrush(Color.FromArgb(42, 55, 160))) g.FillEllipse(halo, 108, (int)expCy - 14, 24, 24);
            using (var core = new SolidBrush(Color.FromArgb(55, 165, 205))) g.FillEllipse(core, 114, (int)expCy - 8, 12, 12);
            // Real royal-indigo '!' badge at x=410 with dark '!' cutout!
            using (var disc = new SolidBrush(Color.FromArgb(45, 58, 175))) g.FillEllipse(disc, 396, (int)expCy - 14, 28, 28);
            using (var excl = new SolidBrush(Color.FromArgb(5, 8, 35)))
            {
                g.FillRectangle(excl, 408, (int)expCy - 8, 4, 10);
                g.FillRectangle(excl, 408, (int)expCy + 4, 4, 4);
            }
            byte[] buf; int stride, bpp;
            Assert(FishingTracker.CopyBitmapBytes(roi, out buf, out stride, out bpp), "CopyBitmapBytes failed");
            double lx, ly;
            bool hit = HalibutHarpoonGimmick.DetectExclamationBadge(buf, roi.Width, roi.Height, stride, bpp, fishArea.Width, expCy, out lx, out ly);
            Assert(hit && Math.Abs(lx - 410.0) <= 4.0, string.Format("Expected '!' badge at x=410, got hit={0} lx={1:0.0}", hit, lx));
        }

        // 4. Dual-cover target offset: covers BOTH fish & '!' when within bar width, and clamps safely when far away!
        double effClose = HalibutHarpoonGimmick.ComputeDualCoverTargetX(300.0, 260.0, 420.0, 776);
        Assert(Math.Abs(effClose - 360.0) <= 1.0, "Dual-cover should center midpoint 360 when both fit: got " + effClose);
        double effFar = HalibutHarpoonGimmick.ComputeDualCoverTargetX(300.0, 260.0, 740.0, 776);
        // Half-box = 130, safeMargin = 36 -> maxShift = 94 -> fish stays >=36px inside bar edge!
        Assert(effFar >= 385.0 && effFar <= 395.0, "Dual-cover must clamp to safe fish margin (~394): got " + effFar);
    }

    private static void TestStellarwaveTrackingAndZodiacSolver()
    {
        var cfg = new MacroConfig();
        var stellar = RodCatalog.GetBuiltInDefaultByName("Stellarwave Melody");
        Assert(stellar != null && stellar.HasWikiColors && stellar.BoxColor1 == 0x9EC6DA,
            "Stellarwave Melody profile not calibrated");

        // 1. Pastel cyan->pink->lavender gradient bar with hollow Zodiac gaps & center piano keys
        using (var bmp = new Bitmap(776, 36, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(18, 7, 20)); // Night vignette plum track
            using (var c1 = new SolidBrush(Color.FromArgb(158, 198, 218))) g.FillRectangle(c1, 140, 2, 175, 32);
            using (var c2 = new SolidBrush(Color.FromArgb(200, 125, 170))) g.FillRectangle(c2, 315, 2, 175, 32);
            using (var c3 = new SolidBrush(Color.FromArgb(126, 92, 159))) g.FillRectangle(c3, 490, 2, 175, 32);
            // Center black piano keys attached to control bar center (x=402) — must NOT steal fish target!
            using (var pk = new SolidBrush(Color.FromArgb(18, 10, 22))) g.FillRectangle(pk, 392, 5, 20, 26);
            // Real white-lavender fish capsule at x=540
            using (var ed = new SolidBrush(Color.FromArgb(95, 88, 102))) g.FillRectangle(ed, 535, 0, 11, 36);
            using (var cp = new SolidBrush(Color.FromArgb(192, 182, 204))) g.FillRectangle(cp, 538, 0, 5, 36);

            var tracker = new FishingTracker();
            var f = tracker.AnalyzeFishFrame(bmp, stellar, false, 1.0, false);
            Assert(FishingTracker.IsUsable(f, cfg) && f.TrackingMode == "StellarwaveBar",
                "Stellarwave bar failed: mode=" + f.TrackingMode + " box=" + f.BoxFound + " tgt=" + f.TargetFound);
            Assert(Math.Abs(f.BoxCenterX - 402.0) <= 6.0 && Math.Abs(f.TargetLineX - 540.0) <= 6.0,
                string.Format("Stellarwave coords off: box={0:0.0} tgt={1:0.0}", f.BoxCenterX, f.TargetLineX));

            // 2. White floating '♪' note head detector above FishArea refines TargetLineX cleanly
            using (var noteBand = new Bitmap(776, 32, PixelFormat.Format24bppRgb))
            using (var ng = Graphics.FromImage(noteBand))
            {
                ng.Clear(Color.FromArgb(16, 8, 22));
                using (var wh = new SolidBrush(Color.FromArgb(245, 245, 252))) ng.FillEllipse(wh, 595, 12, 10, 10);
                byte[] nb; int ns, nbpp;
                Assert(FishingTracker.CopyBitmapBytes(noteBand, out nb, out ns, out nbpp), "Note copy failed");
                double nx; int npx;
                bool ok = StellarwaveZodiacSolver.DetectWhiteNoteTargetX(nb, 776, 32, ns, nbpp, 540.0, out nx, out npx);
                Assert(ok && Math.Abs(nx - 600.0) <= 3.0, string.Format("White note target failed: ok={0} x={1:0.0}", ok, nx));
                Assert(tracker.ApplyExternalTargetHint(f, nx, npx, 1.08, true) && Math.Abs(f.TargetLineX - 600.0) <= 3.0,
                    "External note target hint failed to apply");
            }
        }

        // 3. Closed-loop Zodiac solver verification against real captured HD frame if available locally
        string shotDir = @"C:\Users\ASUS\.gemini\antigravity\brain\49a3e08c-615d-4f72-82aa-1bb139f283d5\browser_sandbox\screenshots";
        string c1Path = Path.Combine(shotDir, "step_379_shot_3_cw_clean_2.png");
        string c2Path = Path.Combine(shotDir, "step_388_shot_4_cw_41_3.png");
        if (File.Exists(c1Path) && File.Exists(c2Path))
        {
            var fishRect = new ScreenRect(274, 436, 464, 24);
            var capRect = StellarwaveZodiacSolver.ComputeZodiacCaptureRect(fishRect, 1024, 640);
            using (var full1 = new Bitmap(c1Path))
            using (var crop1 = full1.Clone(new Rectangle(capRect.X, capRect.Y, capRect.Width, capRect.Height), PixelFormat.Format24bppRgb))
            {
                byte[] b1; int s1, bpp1;
                Assert(FishingTracker.CopyBitmapBytes(crop1, out b1, out s1, out bpp1), "Zodiac crop1 copy failed");
                var solver = new StellarwaveZodiacSolver();
                var z1 = solver.AnalyzeAndDecide(b1, crop1.Width, crop1.Height, s1, bpp1, capRect, fishRect, 30, 356, 258, 1.0);
                Assert(z1.HasZodiacUi && z1.LitStars == 0 && z1.ShouldClick && z1.NextSignIndex == 0 && z1.ClickSlotIndex == 11,
                    string.Format("Real Catch1 Zodiac expected Aries at slot 11, got lit={0} click={1} slot={2} ({3})",
                        z1.LitStars, z1.ShouldClick, z1.ClickSlotIndex, z1.StatusNote));
            }
            using (var full2 = new Bitmap(c2Path))
            using (var crop2 = full2.Clone(new Rectangle(capRect.X, capRect.Y, capRect.Width, capRect.Height), PixelFormat.Format24bppRgb))
            {
                byte[] b2; int s2, bpp2;
                Assert(FishingTracker.CopyBitmapBytes(crop2, out b2, out s2, out bpp2), "Zodiac crop2 copy failed");
                var solver2 = new StellarwaveZodiacSolver();
                var z2 = solver2.AnalyzeAndDecide(b2, crop2.Width, crop2.Height, s2, bpp2, capRect, fishRect, 50, 427, 207, 1.0);
                // First call settles (activeSlots=9 == 12-3 -> settled immediately!) -> Cancer (index 3) is at slot 7!
                Assert(z2.HasZodiacUi && z2.LitStars == 3 && z2.ShouldClick && z2.NextSignIndex == 3 && z2.ClickSlotIndex == 7,
                    string.Format("Real Catch2 Zodiac expected Cancer at slot 7, got lit={0} click={1} slot={2} ({3})",
                        z2.LitStars, z2.ShouldClick, z2.ClickSlotIndex, z2.StatusNote));
                // Verify failed-click rejection blacklist prevents infinite retry loop on same slot
                solver2.NotifyClickSent(3, 7, 1.0);
                var zRetry = solver2.AnalyzeAndDecide(b2, crop2.Width, crop2.Height, s2, bpp2, capRect, fishRect, 50, 427, 207, 1.35);
                Assert(!zRetry.ShouldClick || zRetry.ClickSlotIndex != 7, "Zodiac solver failed to blacklist unconfirmed slot 7");
            }
        }
    }

    private static void TestCalibratedCustomUiLibraryProfiles()
    {
        var cat = RodCatalog.BuildMergedCatalog(null);
        // Verify new rods & skins added + key broken colors fixed + all non-Onirifalx Custom UIs have UseContrastFallback=true
        var nevermoor = cat.FirstOrDefault(r => r.Name == "Nevermoor");
        Assert(nevermoor != null && nevermoor.HasWikiColors && nevermoor.TrackColor == 0x0A1229 && nevermoor.BoxColor1 == 0xA0E4FF,
            "Nevermoor missing or wrong colors");
        var flak = cat.FirstOrDefault(r => r.Name == "Flak Krakenling");
        Assert(flak != null && HalibutHarpoonGimmick.IsHalibutRod(flak), "Flak Krakenling skin missing");
        var lemonade = cat.FirstOrDefault(r => r.Name == "Lemonade Serenade");
        Assert(lemonade != null && lemonade.TrackColor == 0x633715 && lemonade.BoxColor1 == 0xFFDA5E,
            "Lemonade Serenade still has broken green/white colors");
        var polaris = cat.FirstOrDefault(r => r.Name == "Polaris Serenade");
        Assert(polaris != null && polaris.TrackColor == 0x165C71 && polaris.UseContrastFallback,
            "Polaris Serenade still has white track or disabled contrast fallback");
        var darkheart = cat.FirstOrDefault(r => r.Name == "Darkheart");
        Assert(darkheart != null && darkheart.TrackColor == 0x2F2F31 && darkheart.BoxColor1 == 0x131313,
            "Darkheart inverted bar colors not calibrated");
        var pinion = cat.FirstOrDefault(r => r.Name == "Pinion's Aria");
        Assert(pinion != null && pinion.HasWikiColors && pinion.BoxColor1 == 0x7CE8BE,
            "Pinion's Aria colors not updated");
        int missingFallback = cat.Count(r => r.HasCustomUi && r.Name != "Onirifalx" && !r.UseContrastFallback);
        Assert(missingFallback == 0, "Expected all non-Onirifalx Custom UI rods to enable UseContrastFallback, found " + missingFallback + " disabled");

        // Verify Config v6 -> v8 auto-enables EnableRodGimmicks & EnableShakeBox, keeps AutoFindBoxOnStart OFF by default, and marks FirstRunSetupCompleted for upgrading users
        var v6 = new MacroConfig { ConfigVersion = 6, EnableRodGimmicks = false, AutoFindBoxOnStart = true, EnableShakeBox = false, FirstRunSetupCompleted = false };
        v6.MigrateIfNeeded();
        Assert(v6.ConfigVersion == 8 && v6.EnableRodGimmicks && !v6.AutoFindBoxOnStart && v6.EnableShakeBox && v6.FirstRunSetupCompleted,
            "Config v6->v8 migration must set EnableRodGimmicks=true, AutoFindBoxOnStart=false, EnableShakeBox=true, FirstRunSetupCompleted=true");
    }

    // Draws the Default UI fishing bar the way Fisch shows it: translucent dark track, white control bar with
    // grey arrows, slate fish line, thin progress bar below. tilt is in degrees, dx/dy in 720p pixels.
    private static byte[] DrawFischScene(int cw, int ch, bool bar, bool baitText, double tilt, double dx, double dy,
        double barLeft, double fishX, bool claws, out int stride)
    {
        float k = ch / 720f;
        using (var bmp = new Bitmap(cw, ch, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.Clear(Color.FromArgb(84, 88, 80));
                using (var plank = new SolidBrush(Color.FromArgb(70, 82, 74)))
                    for (int i = 0; i < 12; i++) g.FillRectangle(plank, 0, i * 64 * k, cw, 8 * k);
                if (baitText)
                {
                    using (var big = new Font("Arial", 17 * k, FontStyle.Italic, GraphicsUnit.Pixel))
                    using (var bold = new Font("Arial", 16 * k, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (var orange = new SolidBrush(Color.FromArgb(240, 170, 80)))
                    {
                        g.DrawString("Current Bait: Instant Catcher [x6,446]", big, Brushes.White, 486 * k, 594 * k);
                        g.DrawString("Raised chances for utility catches", bold, orange, 516 * k, 616 * k);
                        g.DrawString("Press (G) To Open", bold, Brushes.White, 580 * k, 636 * k);
                    }
                }
                if (bar)
                {
                    g.TranslateTransform((float)((640 + dx) * k), (float)((611.5 + dy) * k));
                    g.RotateTransform((float)tilt);
                    using (var track = new SolidBrush(Color.FromArgb(225, 10, 12, 18)))
                    using (var white = new SolidBrush(Color.FromArgb(241, 241, 241)))
                    using (var grey = new Pen(Color.FromArgb(132, 132, 132), 4 * k))
                    using (var slate = new SolidBrush(Color.FromArgb(67, 75, 91)))
                    using (var green = new SolidBrush(Color.FromArgb(130, 215, 60)))
                    {
                        g.FillRectangle(track, -258 * k, -11 * k, 516 * k, 22 * k);
                        float l = (float)(barLeft - 640);
                        g.FillRectangle(white, l * k, -13.5f * k, 200 * k, 27 * k);
                        g.DrawLine(grey, (l + 22) * k, 0, (l + 42) * k, 0);
                        g.DrawLine(grey, (l + 22) * k, 0, (l + 31) * k, -9 * k);
                        g.DrawLine(grey, (l + 22) * k, 0, (l + 31) * k, 9 * k);
                        if (claws)
                            for (int i = 0; i < 3; i++)
                                g.FillPolygon(green, new[] { new PointF((l + 70 + i * 34) * k, -26 * k), new PointF((l + 86 + i * 34) * k, -20 * k), new PointF((l + 80 + i * 34) * k, 20 * k) });
                        g.FillRectangle(slate, (float)((fishX - 640 - 4) * k), -22 * k, 8 * k, 44 * k);
                        g.FillRectangle(track, -140 * k, 35 * k, 280 * k, 7 * k);
                        g.FillRectangle(Brushes.White, -140 * k, 35 * k, 90 * k, 7 * k);
                    }
                }
            }
            var d = bmp.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            stride = d.Stride;
            var buf = new byte[stride * ch];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, buf, 0, buf.Length);
            bmp.UnlockBits(d);
            return buf;
        }
    }

    private static byte[] CropBuffer(byte[] src, int stride, ScreenRect r)
    {
        var dst = new byte[r.Width * r.Height * 3];
        for (int y = 0; y < r.Height; y++)
            Buffer.BlockCopy(src, (r.Y + y) * stride + r.X * 3, dst, y * r.Width * 3, r.Width * 3);
        return dst;
    }

    private static void TestCustomBarCheck()
    {
        var cfg = new MacroConfig();
        var area = new ScreenRect(381, 598, 517, 28);
        var around = CustomBarCheck.ComputeAroundRect(area);
        var rods = RodCatalog.BuildMergedCatalog(null).Where(r => r.HasCustomUi).ToList();
        int stride;
        byte[] text = DrawFischScene(1280, 720, false, true, 0, 0, 0, 0, 0, false, out stride);
        var texts = new[] { 18, 21, 24, 27 }.SelectMany(size => new[] { Color.FromArgb(43, 45, 60), Color.FromArgb(18, 20, 34), Color.FromArgb(67, 75, 91) }
            .Select(water => DrawBaitText(size, water))).ToArray();
        int fooled = 0, sceneryFooled = 0, barsRead = 0;
        var refused = new List<string>();
        var wrong = new List<string>();
        foreach (var rod in rods)
        {
            Func<byte[], TrackingFrameResult> read = s => new FishingTracker().AnalyzeFishBuffer(CropBuffer(s, stride, area), area.Width, area.Height, area.Width * 3, 3, rod, false, 1.0, false, 0, true, false);
            Func<byte[], TrackingFrameResult, bool> real = (s, f) => new CustomBarCheck().IsRealBar(f, CropBuffer(s, stride, around), around.Width * 3, 3, around, area, false);

            foreach (byte[] bait in texts)
            {
                var onText = read(bait);
                if (!FishingTracker.IsUsable(onText, cfg)) continue;
                fooled++;
                if (real(bait, onText)) wrong.Add(rod.Name + " took text for a bar");
            }

            foreach (bool scenery in new[] { false, true })
            {
                byte[] drawn = DrawCustomBar(text, stride, rod, scenery);
                var f = read(drawn);
                if (!FishingTracker.IsUsable(f, cfg)) continue; // a few rods need more than two colours to be read
                if (scenery)
                {
                    sceneryFooled++;
                    if (real(drawn, f)) wrong.Add(rod.Name + " took scenery for a bar");
                    continue;
                }
                barsRead++;
                if (real(drawn, f)) continue;
                refused.Add(rod.Name);

                // A bar in the colour of the water is refused at first, but not once it moves or the catch progress shows.
                var check = new CustomBarCheck();
                var crop = CropBuffer(drawn, stride, around);
                Assert(check.IsRealBar(f, crop, around.Width * 3, 3, around, area, true), rod.Name + ": refused although the catch progress shows");
                check.IsRealBar(f, crop, around.Width * 3, 3, around, area, false);
                f.BoxCenterX += 20;
                Assert(check.IsRealBar(f, crop, around.Width * 3, 3, around, area, false), rod.Name + ": refused although the bar moved");
            }
        }
        Assert(fooled >= 10 && sceneryFooled >= 50, "the pictures fool nobody, so they prove nothing: " + fooled + ", " + sceneryFooled);
        Assert(barsRead >= rods.Count * 9 / 10 && refused.Count <= 2, barsRead + " bars read, at first refused: " + string.Join(", ", refused));
        Assert(wrong.Count == 0, wrong.Count + " wrong, for example " + string.Join("; ", wrong.Take(6)));
    }

    private static byte[] DrawBaitText(int size, Color water)
    {
        using (var bmp = new Bitmap(1280, 720, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Arial", size, FontStyle.Bold | FontStyle.Italic, GraphicsUnit.Pixel))
            {
                g.Clear(water);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                for (int line = 0; line < 3; line++)
                {
                    g.DrawString("Current Bait: Instant Catcher [x6,446]", font, Brushes.Black, 432, 590 + line * size);
                    g.DrawString("Current Bait: Instant Catcher [x6,446]", font, Brushes.White, 430, 588 + line * size);
                }
            }
            var d = bmp.LockBits(new Rectangle(0, 0, 1280, 720), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            var s = new byte[d.Stride * 720];
            System.Runtime.InteropServices.Marshal.Copy(d.Scan0, s, 0, s.Length);
            bmp.UnlockBits(d);
            return s;
        }
    }

    // A bar in the rod's own colours; as scenery the same colours fill the picture from top to bottom.
    private static byte[] DrawCustomBar(byte[] scene, int stride, RodProfile rod, bool scenery)
    {
        var s = (byte[])scene.Clone();
        Func<int, Color> rgb = c => Color.FromArgb(c >> 16 & 255, c >> 8 & 255, c & 255);
        var a = rgb(rod.BoxColor1);
        var b = rod.BoxColor2 == 0 ? a : rgb(rod.BoxColor2);
        for (int y = scenery ? 540 : 598; y < (scenery ? 690 : 625); y++)
        {
            for (int x = 382; x < 898; x++)
            {
                double at = (x - 500) / 200.0;
                Color c = at < 0 || at > 1 ? Color.FromArgb(12, 12, 18)
                    : x >= 566 && x < 572 ? rgb(rod.TargetLineColor)
                    : Color.FromArgb((int)(a.R + (b.R - a.R) * at), (int)(a.G + (b.G - a.G) * at), (int)(a.B + (b.B - a.B) * at));
                int i = y * stride + x * 3;
                s[i] = c.B; s[i + 1] = c.G; s[i + 2] = c.R;
            }
        }
        return s;
    }

    private static void TestDamagedSettingsComeBack()
    {
        string dir = Path.Combine(Path.GetTempPath(), "FischMacroTests-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(dir, "fischmacro-config.json");
        try
        {
            string notice;
            Assert(MacroConfig.Load(path, out notice).Kp > 0 && notice == null, "a first start must not warn");

            var cfg = new MacroConfig { Kp = 1.11 };
            cfg.Save(path);
            cfg.Kp = 1.22; cfg.Save(path);
            Assert(MacroConfig.Load(path, out notice).Kp == 1.22 && notice == null, "good settings must load without a warning");

            string good = File.ReadAllText(path);
            foreach (string broken in new[] { good.Substring(0, good.Length / 2), "", new string('\0', 900) })
            {
                cfg.Kp = 1.11; cfg.Save(path);
                cfg.Kp = 1.22; cfg.Save(path);
                File.WriteAllText(path, broken);
                Assert(MacroConfig.Load(path, out notice).Kp == 1.11, "the backup was not used");
                Assert(notice != null && notice.Contains("damaged"), "nobody was told about the damaged file");
                Assert(File.ReadAllText(path + ".damaged") == broken, "the damaged file was not kept");
                Assert(MacroConfig.Load(path, out notice).Kp == 1.11 && notice == null, "the main file was not repaired");
            }

            // Saving over a file that broke while the macro was open must not push the damage into the backup.
            cfg.Kp = 1.33; cfg.Save(path);
            File.WriteAllText(path, "{broken");
            cfg.Kp = 1.44; cfg.Save(path);
            File.WriteAllText(path, "{broken");
            Assert(MacroConfig.Load(path, out notice).Kp == 1.11, "a damaged file replaced the good backup");

            // Both unreadable: start with defaults, keep the damaged file and say so.
            File.WriteAllText(path, "{broken");
            File.WriteAllText(path + ".bak", "{broken");
            Assert(MacroConfig.Load(path, out notice).Kp == new MacroConfig().Kp && notice != null, "defaults expected, with a warning");
            Assert(File.Exists(path + ".damaged"), "the damaged file is gone");
            Assert(Directory.GetFiles(dir, "*.tmp").Length == 0, "temporary files were left behind");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    private static MacroConfig LoopConfig()
    {
        return new MacroConfig
        {
            FishArea = new ScreenRect(381, 598, 517, 28),
            ShakeArea = new ScreenRect(212, 120, 794, 396),
            EnableShakeBox = false,
            AutoZoomIn = false,
            NoBiteRecastTimeoutSeconds = 5.0
        };
    }

    private static void TestLoopCatchesFish()
    {
        for (int seed = 1; seed <= 3; seed++)
        {
            var game = new PretendGame(seed) { StopAt = 121 };
            var log = game.Play(LoopConfig());
            string got = string.Format("seed {0}: {1} caught, {2} lost, {3} casts, {4} casts during a fight", seed, game.Caught, game.Lost, game.Casts, game.CastsInFight);
            Assert(game.CastsInFight == 0, got);
            Assert(game.Caught >= 8 && game.Lost <= 1, got + Environment.NewLine + string.Join(Environment.NewLine, log.Skip(Math.Max(0, log.Count - 12))));
        }
    }

    private static void TestLoopPausesWithoutFocus()
    {
        var game = new PretendGame(4) { StopAt = 80 };
        bool heldWhileAway = false;
        game.OnTime = g =>
        {
            if (g.Now >= 30 && g.Now < 45) g.Focused = false;
            else if (g.Now >= 45 && g.Now < 46) g.Focused = true;
            if (g.Now >= 30.3 && g.Now < 45 && g.IsLeftMouseDown()) heldWhileAway = true;
        };
        game.Play(LoopConfig());
        Assert(game.FocusTaken == 0, "it pulled Roblox to the front while the user was in another window");
        Assert(!heldWhileAway, "the mouse was held while another window was in front");
        Assert(!game.CastTimes.Any(t => t > 30.2 && t < 45), "it cast while another window was in front");
        Assert(game.CastTimes.Any(t => t > 45 && t < 60), "it did not go on after Roblox came back");
    }

    private static void TestLoopSurvivesRobloxRestart()
    {
        var game = new PretendGame(5) { StopAt = 90 };
        game.OnTime = g =>
        {
            if (g.Now >= 30 && g.Now < 42) g.Window = IntPtr.Zero;
            else if (g.Now >= 42) g.Window = new IntPtr(2002);
            g.HomePage = g.Now >= 42 && g.Now < 55;
        };
        var log = game.Play(LoopConfig());
        Assert(!game.CastTimes.Any(t => t > 30.2 && t < 55), "it clicked without Roblox or on the Roblox home page");
        Assert(game.CastTimes.Any(t => t > 55 && t < 75), "it stayed paused after Roblox was opened again:" + Environment.NewLine + string.Join(Environment.NewLine, log.Skip(Math.Max(0, log.Count - 5))));
    }

    private static void TestLoopLeavesOtherRobloxAlone()
    {
        // Fisch closes while a second Roblox (another account) is open: that one must not get any clicks.
        var game = new PretendGame(8) { StopAt = 70 };
        game.OnTime = g => { if (g.Now >= 30) { g.Window = new IntPtr(3003); } };
        game.Play(LoopConfig());
        Assert(game.CastTimes.Any(t => t < 30) && !game.CastTimes.Any(t => t > 30.2), "it went on fishing in the other Roblox window");
    }

    private static void TestLoopGivesUpWithoutBites()
    {
        var game = new PretendGame(6) { Bites = false, StopAt = 4 * 3600, SlowestStepMs = 250 };
        var log = game.Play(LoopConfig());
        Assert(game.CastTimes.Count >= 20 && game.CastTimes.Count <= 80, "casts without a single bite: " + game.CastTimes.Count);
        double early = game.CastTimes[5] - game.CastTimes[4], late = game.CastTimes[game.CastTimes.Count - 1] - game.CastTimes[game.CastTimes.Count - 2];
        Assert(early < 12 && late >= 45, "it did not slow down: " + early + " s, later " + late + " s");
        Assert(game.Now < 2 * 3600, "it was still trying after " + game.Now + " s");
        Assert(log.Any(l => l.Contains("no fish bar for")), "the log does not say why it stopped");

        // One catch in between starts the count again.
        var later = new PretendGame(7) { Bites = false, StopAt = 400 };
        later.OnTime = g => { g.Bites = g.Now > 230; };
        later.Play(LoopConfig());
        Assert(later.Caught >= 3, "it did not get back to normal after bites returned: " + later.Caught);
    }

    private static string LastLines(List<string> log, int count = 14)
    {
        return Environment.NewLine + string.Join(Environment.NewLine, log.Skip(Math.Max(0, log.Count - count)));
    }

    private static void TestLoopKeepsRodInHand()
    {
        // The rod's slot key also puts the rod away, so it must not be pressed while the rod is in the hand.
        foreach (bool reelsInFirst in new[] { false, true })
        {
            var game = new PretendGame(9) { StopAt = 130, ReelsInFirst = reelsInFirst };
            game.OnTime = g => { g.Bites = g.Now < 25 || g.Now > 75; };
            var log = game.Play(LoopConfig());
            Assert(game.RodPutAway == 0, "the macro put the rod away " + game.RodPutAway + " times" + LastLines(log.Where(l => l.Contains("Slot")).ToList()));
            Assert(game.CastTimes.Count(t => t > 27 && t < 75) >= 4 && game.Caught >= 4, "it stopped fishing: " + game.Casts + " casts, " + game.Caught + " caught" + LastLines(log));
        }
    }

    private static void TestLoopTakesRodBack()
    {
        foreach (var mode in new[] { RodSafeguardMode.OnStuckOrNuke, RodSafeguardMode.BeforeEveryCast })
        {
            var game = new PretendGame(10) { StopAt = 90 };
            double lostAt = 0, backAt = 0;
            game.OnTime = g =>
            {
                if (lostAt == 0 && g.Now > 30 && !g.Fighting) { g.RodInHand = false; lostAt = g.Now; }
                else if (lostAt > 0 && backAt == 0 && g.RodInHand) backAt = g.Now;
            };
            var cfg = LoopConfig();
            cfg.RodSafeguard = mode;
            var log = game.Play(cfg);
            Assert(backAt > 0 && backAt - lostAt <= 9 && game.RodInHand, mode + ": rod back after " + (backAt - lostAt) + " s, in hand at the end: " + game.RodInHand + LastLines(log));
            Assert(game.CastTimes.Any(t => t > 45), mode + ": it did not go on fishing" + LastLines(log));
        }
    }

    private static void TestLoopStaysInCoveredFight()
    {
        for (int seed = 11; seed <= 12; seed++)
        {
            var game = new PretendGame(seed) { StopAt = 121, BarCovered = t => t > 2.0 && t < 4.0 };
            var log = game.Play(LoopConfig());
            string got = string.Format("seed {0}: {1} caught, {2} lost, {3} casts, {4} casts during a fight", seed, game.Caught, game.Lost, game.Casts, game.CastsInFight);
            Assert(game.CastsInFight == 0, got + LastLines(log));
            Assert(game.Caught >= 7 && game.Lost <= 2, got + LastLines(log));
        }
    }

    private static void TestLoopCastsAtOnce()
    {
        var slow = new PretendGame(13) { StopAt = 121 };
        slow.Play(LoopConfig());
        var fast = new PretendGame(13) { StopAt = 121 };
        var cfg = LoopConfig();
        cfg.UltraFastCatch = true;
        var log = fast.Play(cfg);
        double gap = fast.Gaps.Skip(1).OrderBy(g => g).ElementAt(fast.Gaps.Count / 2);
        string got = string.Format("{0:0.00} s from the end of a fight to the next cast; {1} caught instead of {2}, {3} lost, {4} casts during a fight", gap, fast.Caught, slow.Caught, fast.Lost, fast.CastsInFight);
        Assert(gap <= 0.75 && fast.Caught >= slow.Caught + 2 && fast.Lost <= 1 && fast.CastsInFight == 0, got + LastLines(log));
    }

    private static void TestUltraFastSetsCastAndShake()
    {
        var game = new PretendGame(13) { StopAt = 61 };
        var cfg = LoopConfig();
        cfg.UltraFastCatch = true;
        cfg.CastHoldSeconds = 1.30;
        cfg.AutoShake = true;
        cfg.ShakeMode = ShakeMode.Navigation;
        var log = game.Play(cfg);
        string got = string.Format("holds {0} s, {1} other keys, {2} caught, {3} casts during a fight",
            string.Join(" ", game.CastHolds.Select(h => h.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))), game.OtherKeys, game.Caught, game.CastsInFight);
        Assert(game.CastHolds.Count >= 3 && game.CastHolds.Max() <= 0.4 && game.OtherKeys == 0 && game.Caught >= 3 && game.CastsInFight == 0, got + LastLines(log));
    }

    private static void TestLoopWorksWithoutHotbar()
    {
        var game = new PretendGame(14) { StopAt = 150, Hotbar = false };
        double lostAt = 0;
        game.OnTime = g => { if (lostAt == 0 && g.Now > 60 && !g.Fighting) { g.RodInHand = false; lostAt = g.Now; } };
        var cfg = LoopConfig();
        cfg.UltraFastCatch = true;
        var log = game.Play(cfg);
        Assert(game.CastsInFight == 0 && game.Lost <= 1 && game.CastTimes.Any(t => t < 60) && game.CastTimes.Any(t => t > 90),
            string.Format("{0} caught, {1} lost, {2} casts, {3} during a fight", game.Caught, game.Lost, game.Casts, game.CastsInFight) + LastLines(log));
    }

    private static void TestLoopFollowsWithoutFishMarker()
    {
        var game = new PretendGame(41) { StopAt = 121, FishMarkerHidden = t => t > 3.0 && t < 5.5 };
        var log = game.Play(LoopConfig());
        string got = string.Format("{0} caught, {1} lost, {2} casts during a fight", game.Caught, game.Lost, game.CastsInFight);
        Assert(game.CastsInFight == 0 && game.Lost == 0 && game.Caught >= 9, got + LastLines(log));
    }

    private static void TestLoopFinishesLongFight()
    {
        // At -95% Progress Speed (Scylla, Ancient Kraken) even a perfect fight takes more than two minutes.
        var game = new PretendGame(43) { StopAt = 170, ProgressSpeed = 0.045 };
        var log = game.Play(LoopConfig());
        Assert(game.Caught >= 1 && game.Lost == 0 && game.CastsInFight == 0, game.Caught + " caught, " + game.Lost + " lost" + LastLines(log));
    }

    private static void TestLoopReportsResult()
    {
        // The fish gets away: the bar stops answering to the mouse halfway through every second fight.
        var game = new PretendGame(44) { StopAt = 121 };
        game.OnTime = g => { g.Stuck = (g.Caught + g.Lost) % 2 == 1; };
        var log = game.Play(LoopConfig());
        int caught = log.Count(l => l.Contains("Bar cleared") && l.Contains("caught")), lost = log.Count(l => l.Contains("Bar cleared") && l.Contains("(lost"));
        string got = string.Format("game: {0} caught, {1} lost; log: {2} caught, {3} lost", game.Caught, game.Lost, caught, lost);
        Assert(game.Lost >= 3 && Math.Abs(game.Caught - caught) <= 1 && Math.Abs(game.Lost - lost) <= 1, got + LastLines(log.Where(l => l.Contains("Bar cleared")).ToList()));
    }

    private static void TestHotbarWatch()
    {
        Assert(HotbarWatch.ComputeRect(null) == null && HotbarWatch.ComputeRect(new ScreenRect(0, 0, 300, 200)) == null, "a tiny window has no usable hotbar");
        var rect = HotbarWatch.ComputeRect(new ScreenRect(100, 50, 1280, 720));
        Assert(rect.Y >= 50 + 720 - 67 && rect.Y + rect.Height <= 50 + 720 && Math.Abs(rect.X + rect.Width / 2 - (100 + 640)) <= 4, "wrong place: " + rect);

        var rnd = new Random(5);
        var hotbar = new byte[1950];
        for (int i = 0; i < hotbar.Length; i++) hotbar[i] = (byte)(i % 7 < 5 ? 20 : 200);
        Func<int, byte[]> noisy = by => hotbar.Select(v => (byte)Math.Max(0, Math.Min(255, v + rnd.Next(-by, by + 1)))).ToArray();
        var water = Enumerable.Repeat((byte)90, hotbar.Length).ToArray();
        var half = hotbar.Select((v, i) => i % 3 == 0 ? (byte)120 : v).ToArray();

        var watch = new HotbarWatch();
        Assert(!watch.Learned && watch.Look(hotbar) == HotbarState.Unknown, "nothing is known at the start");
        watch.CastStarts(noisy(8));
        Assert(!watch.ChangedInCast(noisy(8)) && !watch.CastIsOut(noisy(8)) && !watch.Learned, "a click without any change teaches nothing");
        watch.CastStarts(noisy(8));
        Assert(watch.ChangedInCast(water) && !watch.CastIsOut(water) && !watch.Learned, "a strip that never came back is not the hotbar");
        watch.CastStarts(noisy(8));
        Assert(watch.ChangedInCast(water) && watch.CastIsOut(noisy(8)) && watch.Learned, "gone during the cast and back afterwards is the hotbar");
        Assert(watch.Look(noisy(8)) == HotbarState.Shown && watch.Look(water) == HotbarState.Gone && watch.Look(half) == HotbarState.Unknown && watch.Look(null) == HotbarState.Unknown, "wrong answer about the hotbar");
        watch.Forget();
        Assert(!watch.Learned && watch.Look(hotbar) == HotbarState.Unknown, "it must forget");
    }

    private static void TestAutoFindIgnoresTextAndTilt()
    {
        // Measured on 720p game pictures: bar at y 598..624, track x 382..898.
        ScreenRect fish720, shake720;
        BoxAutoFinder.ComputeClientDefaultAreas(new ScreenRect(0, 0, 1280, 720), out fish720, out shake720);
        Assert(Math.Abs(fish720.X - 381) <= 2 && Math.Abs(fish720.Y - 598) <= 2 && Math.Abs(fish720.Y + fish720.Height - 625) <= 2,
            "720p client default FishArea is off the bar: " + fish720);
        var client720 = new ScreenRect(0, 0, 1280, 720);
        var search720 = BoxAutoFinder.ComputeFishSearchRect(client720);
        int strideText;
        // Custom UI colours also match text around the bar, so a find away from the bar's place must be dropped.
        var customRod = RodCatalog.CreateDefaultUiProfile();
        customRod.HasCustomUi = true;
        foreach (int dy in new[] { 0, -40 })
        {
            ScreenRect hit;
            var scene = CropBuffer(DrawFischScene(1280, 720, true, false, 0, 0, dy, 460, 600, false, out strideText), strideText, search720);
            bool ok = BoxAutoFinder.TryFindFishBarInBuffer(scene, search720.Width, search720.Height, search720.Width * 3, 3,
                search720, client720, customRod, new MacroConfig(), new FishingTracker(), out hit);
            Assert(ok == (dy == 0), "Custom UI bar at offset " + dy + ": found=" + ok + " " + hit);
        }
        var rod = RodCatalog.CreateDefaultUiProfile();
        var cfg = new MacroConfig();
        int[][] sizes = { new[] { 1280, 720 }, new[] { 1920, 1080 }, new[] { 2560, 1440 } };
        foreach (var size in sizes)
        {
            int cw = size[0], ch = size[1], stride;
            double k = ch / 720.0;
            var client = new ScreenRect(0, 0, cw, ch);
            var search = BoxAutoFinder.ComputeFishSearchRect(client);
            ScreenRect found;
            var text = CropBuffer(DrawFischScene(cw, ch, false, true, 0, 0, 0, 0, 0, false, out stride), stride, search);
            Assert(!BoxAutoFinder.TryFindFishBarInBuffer(text, search.Width, search.Height, search.Width * 3, 3, search, client, rod, cfg, new FishingTracker(), out found),
                ch + "p: bait text was taken for the fishing bar: " + found);
            var tilted = CropBuffer(DrawFischScene(cw, ch, true, false, 1.6, 0, -14, 460, 600, false, out stride), stride, search);
            Assert(!BoxAutoFinder.TryFindFishBarInBuffer(tilted, search.Width, search.Height, search.Width * 3, 3, search, client, rod, cfg, new FishingTracker(), out found),
                ch + "p: the box was locked on a bar that is shaking: " + found);
            var level = CropBuffer(DrawFischScene(cw, ch, true, true, 0, 0, 0, 460, 600, false, out stride), stride, search);
            Assert(BoxAutoFinder.TryFindFishBarInBuffer(level, search.Width, search.Height, search.Width * 3, 3, search, client, rod, cfg, new FishingTracker(), out found),
                ch + "p: a level bar was not found");
            Assert(Math.Abs(found.X - 382 * k) <= 5 * k && Math.Abs(found.Width - 516 * k) <= 10 * k && Math.Abs(found.Y - 598 * k) <= 4 * k && Math.Abs(found.Y + found.Height - 625 * k) <= 4 * k,
                ch + "p: box is off the bar: " + found);
        }
    }

    private static void TestMovingBarStaysReadable()
    {
        var rod = RodCatalog.CreateDefaultUiProfile();
        var cfg = new MacroConfig();
        int[][] sizes = { new[] { 1280, 720 }, new[] { 1920, 1080 }, new[] { 2560, 1440 } };
        double[][] poses = { new double[] { 0, 0, 0 }, new double[] { 1.6, 0, -6 }, new double[] { -1.6, -12, 5 }, new double[] { 2.2, 14, -22 }, new double[] { 0, 0, 24 } };
        foreach (var size in sizes)
        {
            int cw = size[0], ch = size[1], stride;
            double k = ch / 720.0;
            var area = new ScreenRect((int)(381 * k), (int)(598 * k), (int)(517 * k), (int)(28 * k));
            var wide = FishingTracker.ComputeMovingBarRect(area, new ScreenRect(0, 0, cw, ch));
            foreach (var pose in poses)
                foreach (bool claws in new[] { false, true })
                {
                    var buf = CropBuffer(DrawFischScene(cw, ch, true, true, pose[0], pose[1], pose[2], 460, 640, claws, out stride), stride, wide);
                    var tracker = new FishingTracker();
                    var res = tracker.AnalyzeFishRegion(buf, wide, area, wide.Width * 3, 3, rod, false, 1.0, true, 0, true, false);
                    string at = ch + "p tilt " + pose[0] + " dx " + pose[1] + " dy " + pose[2] + " claws " + claws;
                    Assert(FishingTracker.IsUsable(res, cfg), at + ": bar not readable (" + res.TrackingMode + ")");
                    Assert(Math.Abs(res.BoxCenterX - (560 + pose[1] - 381) * k) <= 5 * k, at + ": bar centre off, got " + res.BoxCenterX);
                    Assert(Math.Abs(res.TargetLineX - (640 + pose[1] - 381) * k) <= 4 * k, at + ": fish line off, got " + res.TargetLineX);
                }
            var idle = CropBuffer(DrawFischScene(cw, ch, false, true, 0, 0, 0, 0, 0, false, out stride), stride, wide);
            foreach (bool fighting in new[] { false, true })
            {
                var res = new FishingTracker().AnalyzeFishRegion(idle, wide, area, wide.Width * 3, 3, rod, false, 1.0, fighting, 0, true, false);
                Assert(!FishingTracker.IsUsable(res, cfg) && !FishingTracker.IsBarPresent(res), ch + "p: bait text was read as a bar");
            }
        }
    }

    private static void TestBoxAutoFinderAndConfigV8()
    {
        // 1. Client-relative default areas for 1080p fullscreen and offset RoMulti/windowed tile
        ScreenRect fish1080, shake1080;
        BoxAutoFinder.ComputeClientDefaultAreas(new ScreenRect(0, 0, 1920, 1080), out fish1080, out shake1080);
        Assert(Math.Abs(fish1080.X - 572) <= 3 && Math.Abs(fish1080.Y - 907) <= 3 &&
               Math.Abs(fish1080.Width - 776) <= 4 && Math.Abs(fish1080.Height - 37) <= 3,
               "1080p client default FishArea off: " + fish1080);
        Assert(shake1080.Y + shake1080.Height < fish1080.Y, "ShakeArea must sit strictly above FishArea");

        ScreenRect tile = new ScreenRect(240, 110, 1280, 720);
        ScreenRect fishTile, shakeTile;
        BoxAutoFinder.ComputeClientDefaultAreas(tile, out fishTile, out shakeTile);
        Assert(BoxAutoFinder.IsRectInsideClient(fishTile, tile) && BoxAutoFinder.IsRectInsideClient(shakeTile, tile),
            "Windowed/RoMulti tile areas must stay inside client rect: " + fishTile + " / " + shakeTile);
        Assert(Math.Abs((fishTile.X + fishTile.Width / 2) - (tile.X + tile.Width / 2)) <= 2,
            "Windowed tile FishArea must stay horizontally centered");

        // 2. Visual Fish Bar auto-detection on a shifted bar inside lower 1080p search band
        var client1080 = new ScreenRect(0, 0, 1920, 1080);
        var search1080 = BoxAutoFinder.ComputeFishSearchRect(client1080);
        var cfg = new MacroConfig();
        var defRod = RodCatalog.CreateDefaultUiProfile();
        var scratch = new FishingTracker();

        int sw = search1080.Width, sh = search1080.Height, stride = sw * 3;
        var waterBuf = new byte[sh * stride];
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
            {
                int o = y * stride + x * 3;
                waterBuf[o] = 175; waterBuf[o + 1] = 135; waterBuf[o + 2] = 65; // bright teal ocean water
            }

        // Idle open-water scene (no fishing bar) MUST be rejected with 0 false positives!
        ScreenRect idleFound;
        Assert(!BoxAutoFinder.TryFindFishBarInBuffer(waterBuf, sw, sh, stride, 3, search1080, client1080, defRod, cfg, scratch, out idleFound),
            "BoxAutoFinder falsely detected a bar on empty ocean water: " + idleFound);

        // Draw a real Default UI fishing bar shifted +18px lower than expected (screen y=924..954, x=582..1338)
        int trueScreenX0 = 582, trueScreenX1 = 1338, trueScreenY0 = 924, trueScreenY1 = 954;
        int lx0 = trueScreenX0 - search1080.X, lx1 = trueScreenX1 - search1080.X;
        int ly0 = trueScreenY0 - search1080.Y, ly1 = trueScreenY1 - search1080.Y;
        for (int y = ly0; y <= ly1; y++)
        {
            for (int x = lx0; x <= lx1; x++)
            {
                int o = y * stride + x * 3;
                // Track color #26282E
                waterBuf[o] = 0x2E; waterBuf[o + 1] = 0x28; waterBuf[o + 2] = 0x26;
            }
            // Bright white control bar (#F1F1F1) in middle-left
            for (int x = lx0 + 180; x <= lx0 + 410; x++)
            {
                int o = y * stride + x * 3;
                waterBuf[o] = 0xF1; waterBuf[o + 1] = 0xF1; waterBuf[o + 2] = 0xF1;
            }
            // Dark slate fish target line (#434B5B) inside bar
            for (int x = lx0 + 295; x <= lx0 + 303; x++)
            {
                int o = y * stride + x * 3;
                waterBuf[o] = 0x5B; waterBuf[o + 1] = 0x4B; waterBuf[o + 2] = 0x43;
            }
        }

        ScreenRect visFound;
        bool visOk = BoxAutoFinder.TryFindFishBarInBuffer(waterBuf, sw, sh, stride, 3, search1080, client1080, defRod, cfg, scratch, out visFound);
        Assert(visOk && visFound != null, "BoxAutoFinder failed to detect shifted live Default UI bar");
        Assert(Math.Abs(visFound.Y - (trueScreenY0 - 2)) <= 5 && Math.Abs((visFound.Y + visFound.Height) - (trueScreenY1 + 2)) <= 6,
            "BoxAutoFinder Y snap inaccurate: expected ~922..956, got " + visFound);
        Assert(Math.Abs(visFound.X - trueScreenX0) <= 10 && Math.Abs(visFound.Width - (trueScreenX1 - trueScreenX0)) <= 20,
            "BoxAutoFinder X/Width snap inaccurate: expected ~756+582, got " + visFound);

        // 3. Shake area expansion when Shake button spawns near left edge
        var smallShake = new ScreenRect(500, 300, 900, 400);
        var expanded = BoxAutoFinder.ExpandShakeAreaForHit(smallShake, client1080, 290, 260);
        Assert(expanded.X <= 290 && expanded.Y <= 260 && expanded.Width > smallShake.Width,
            "ExpandShakeAreaForHit failed to expand to enclose Shake hit: " + expanded);

        // 4. Fresh-download defaults & Config v8 persistence:
        //    - Fresh install: AutoFindBoxOnStart=false (OFF), EnableShakeBox=true, FirstRunSetupCompleted=false (mini-tutorial shown)
        //    - Enabling AutoFindBoxOnStart, closing Shake Box, and skipping tutorial persist cleanly across Save/Load!
        string tmp = Path.Combine(Path.GetTempPath(), "fisch_v8_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var fresh = MacroConfig.Load(tmp); // file does not exist -> first download
            Assert(fresh.ConfigVersion == 8 && !fresh.AutoFindBoxOnStart && fresh.EnableShakeBox && !fresh.FirstRunSetupCompleted,
                "Fresh download must default to AutoFindBoxOnStart=false, EnableShakeBox=true, FirstRunSetupCompleted=false");

            // Verify WPF Mini-Tutorial shows on fresh install and hides/saves on Skip
            using (var eng = new MacroEngine(fresh))
            using (var view = new FischMacroView(eng, tmp, MacroTheme.CreateDark(), () => IntPtr.Zero, null))
            {
                var cardField = typeof(FischMacroView).GetField("_firstRunTutorialCard",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var card = (System.Windows.Controls.Border)cardField.GetValue(view);
                Assert(card != null && card.Visibility == System.Windows.Visibility.Visible,
                    "First-run mini-tutorial card must be visible on fresh download");

                var dismissMethod = typeof(FischMacroView).GetMethod("DismissFirstRunTutorial",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                dismissMethod.Invoke(view, new object[] { true });
                Assert(card.Visibility == System.Windows.Visibility.Collapsed,
                    "Skipping mini-tutorial must collapse the tutorial card immediately");
                Assert(eng.GetConfigSnapshot().FirstRunSetupCompleted,
                    "Skipping mini-tutorial must set FirstRunSetupCompleted=true");
            }

            var afterSkip = MacroConfig.Load(tmp);
            Assert(afterSkip.FirstRunSetupCompleted && !afterSkip.AutoFindBoxOnStart,
                "Skipped first-run state must persist cleanly on reload");

            afterSkip.AutoFindBoxOnStart = true;
            afterSkip.EnableShakeBox = false;
            afterSkip.Save(tmp);
            var reloaded = MacroConfig.Load(tmp);
            Assert(reloaded.ConfigVersion == 8 && reloaded.AutoFindBoxOnStart && !reloaded.EnableShakeBox && reloaded.FirstRunSetupCompleted,
                "AutoFindBoxOnStart=true, EnableShakeBox=false, FirstRunSetupCompleted=true must persist after Save/Load");
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
