import id.romulti.fisch.core.*;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.List;

/**
 * Standalone JVM parity & regression test suite for FischMacro Mobile pure-Java core.
 * Covers Desktop v1.0.11 tracking/PD parity AND real Android multi-resolution (720p/1080p/1440p),
 * ultrawide aspect ratios (16:9, 20:9, 21:9, tablet), and real TouchChainPlanner slice-lag physics.
 */
public final class FischMobileChecks {
    private static int passed = 0;
    private static int failed = 0;

    private static final class FrameCanvas {
        final int w, h, bpp, stride;
        final boolean isRgba;
        final byte[] buf;

        FrameCanvas(int w, int h, boolean isRgba) {
            this.w = w;
            this.h = h;
            this.isRgba = isRgba;
            this.bpp = isRgba ? 4 : 3;
            this.stride = w * this.bpp;
            this.buf = new byte[this.stride * h];
        }

        void clear(int r, int g, int b) {
            fillRect(0, 0, w, h, r, g, b);
        }

        void fillRect(int x0, int y0, int rw, int rh, int r, int g, int b) {
            int cx0 = Math.max(0, x0), cy0 = Math.max(0, y0);
            int cx1 = Math.min(w, x0 + rw), cy1 = Math.min(h, y0 + rh);
            int rOff = isRgba ? 0 : 2;
            int bOff = isRgba ? 2 : 0;
            for (int y = cy0; y < cy1; y++) {
                int row = y * stride;
                for (int x = cx0; x < cx1; x++) {
                    int i = row + x * bpp;
                    buf[i + rOff] = (byte) r;
                    buf[i + 1] = (byte) g;
                    buf[i + bOff] = (byte) b;
                    if (isRgba) buf[i + 3] = (byte) 255;
                }
            }
        }
    }

    private static FrameCanvas defaultFrame(int left, int width, int line, int value, boolean isRgba) {
        FrameCanvas c = new FrameCanvas(776, 36, isRgba);
        c.clear(38, 40, 46);
        c.fillRect(left, 0, width, 36, value, value, value);
        if (line >= 0) c.fillRect(line - 2, 0, 5, 36, 67, 75, 91);
        return c;
    }

    public static void main(String[] args) throws Exception {
        run("Shared rod_catalog.json, strict hex parsing, JSON escapes & merge deduplication", FischMobileChecks::testRodCatalogAndHex);
        run("Fresh MacroConfig starts with Default UI only, valid PD invariant & safe clamping", FischMobileChecks::testMacroConfigDefaults);
        run("Default UI geometry across widths, edges, dimming & BOTH RGBA/BGR buffers", FischMobileChecks::testDefaultUiRgbaAndBgr);
        run("Outer-track & snow/ocean/held-fish rejection matches Desktop v1.0.13", FischMobileChecks::testSnowOceanAndOuterTrack);
        run("Astraeus solid+rails (incl. 720p gap=4) & Onirifalx slash/gradient tracking", FischMobileChecks::testAstraeusAndOnirifalx);
        run("Multi-resolution vision: 1440p 11px contrast target line & 720p narrow hollow bar", FischMobileChecks::testMultiResolutionVision);
        run("Fabulous Rod red/blue slash VFX & outer-edge slash occlusion immunity", FischMobileChecks::testFabulousSlashImmunity);
        run("Pure v1.0.9 PD, EdgeSave, WallBrake & continuous mobile release-lag (no NarrowRecovery)", FischMobileChecks::testPureV109PdAndMobileLag);
        run("Closed-loop Fisch physics with real TouchChainPlanner lag at 30/45/60 FPS & 720p/1080p/1440p", FischMobileChecks::testClosedLoopMobileFps);
        run("Causal FishingLivenessGuard (2.8s static exit, 5.5s boss-stagger grace, 1440p hover)", FischMobileChecks::testLivenessGuard);
        run("Boss gimmicks, off-target dimming, -70% shrink & post-catch caught-fish/text immunity", FischMobileChecks::testBossGimmicksOffTargetAndPostCatch);
        run("CastMeter (720p/1080p odd-height guard) + CatchProgressReader (720p/1080p/1440p + luma)", FischMobileChecks::testCastMeterAndProgress);
        run("ModalDismissDetector across 16:9, 20:9, 21:9 & tablet with bold text & tapNormY check", FischMobileChecks::testModalDismissDetector);
        run("RodSafeguardCadence anti-flip-flop & HudSafeZones portrait/mini-bar clamping", FischMobileChecks::testSafeguardAndHudZones);
        run("TouchChainPlanner chained hold, 50s split TAP, release tail, hung watchdog & cancel", FischMobileChecks::testTouchChainPlanner);

        System.out.println();
        System.out.println("=== FischMobileChecks: " + passed + " passed, " + failed + " failed ===");
        if (failed > 0) System.exit(1);
    }

    private static void run(String name, CheckedRunnable body) {
        try {
            body.run();
            passed++;
            System.out.println("  [PASS] " + name);
        } catch (Throwable ex) {
            failed++;
            System.out.println("  [FAIL] " + name + " -> " + ex.getMessage());
        }
    }

    private interface CheckedRunnable {
        void run() throws Exception;
    }

    private static void check(boolean cond, String msg) {
        if (!cond) throw new AssertionError(msg);
    }

    private static List<RodProfile> loadRealCatalog() throws Exception {
        Path p = Paths.get("..", "data", "rod_catalog.json");
        if (!Files.exists(p)) p = Paths.get("data", "rod_catalog.json");
        check(Files.exists(p), "Missing data/rod_catalog.json at " + p.toAbsolutePath());
        String json = new String(Files.readAllBytes(p), StandardCharsets.UTF_8);
        return RodCatalogLoader.loadBuiltInFromJson(json);
    }

    private static void testRodCatalogAndHex() throws Exception {
        List<RodProfile> cat = loadRealCatalog();
        check(cat.size() >= 80, "Expected >=80 profiles, got " + cat.size());
        check(RodProfile.DEFAULT_UI_NAME.equals(cat.get(0).name), "First rod must be Default UI");

        RodProfile ast = RodCatalogLoader.resolveByName(cat, "Astraeus Serenade");
        check(FishingTracker.usesAstraeusPalette(ast), "Astraeus palette mismatch");
        RodProfile oni = RodCatalogLoader.resolveByName(cat, "Onirifalx");
        check(FishingTracker.usesOnirifalxPalette(oni), "Onirifalx palette mismatch");
        check("#000000".equals(RodProfile.toHex(oni.targetLineColor, false)), "Onirifalx target hex should be #000000");
        check("None".equals(RodProfile.toHex(0, true)), "Optional 0 should format as None");

        // Strict hex validation & parsing
        check(RodProfile.parseHex("#FFF", 0x123456) == 0xFFFFFF, "3-digit #FFF must expand to #FFFFFF");
        check(RodProfile.parseHex("#F0A", 0x123456) == 0xFF00AA, "3-digit #F0A expansion failed");
        check(RodProfile.parseHex("-1", 0x123456) == 0x123456, "Signed -1 must be rejected");
        check(RodProfile.parseHex("-FF", 0x123456) == 0x123456, "Signed -FF must be rejected");
        check(RodProfile.parseHex("None", 0x123456) == 0x123456, "Required parseHex must reject None");
        check(RodProfile.parseHex("#434B5", 0x123456) == 0x123456, "5-digit typo must be rejected");
        check(!RodProfile.isValidHex("#434B5", false) && !RodProfile.isValidHex("None", false), "isValidHex false-positive");
        check(RodProfile.isValidHex("None", true) && RodProfile.isValidHex("#FFF", false), "isValidHex false-negative");

        check(RodProfile.parseOptionalHex("None", 0xA059FF) == 0, "parseOptionalHex None failed");
        check(RodProfile.parseOptionalHex("", 0xA059FF) == 0, "parseOptionalHex empty failed");
        check(RodProfile.parseOptionalHex("#000000", 0xA059FF) == 0x010101, "parseOptionalHex #000000 should remain enabled (>0)");
        check(RodProfile.parseOptionalHex("#ZZZZZZ", 0xA059FF) == 0xA059FF, "parseOptionalHex typo did not preserve fallback");

        // User rods JSON round-trip with special characters (quotes, backslash, newline)
        RodProfile custom = RodProfile.createDefaultUi();
        custom.name = "My \"Special\" \\ Rod\nV2";
        custom.isUserCreated = true;
        custom.hasCustomUi = true;
        custom.boxColor1 = 0xAABBCC;
        String ser = RodCatalogLoader.serializeUserRodsJson(Arrays.asList(custom));
        List<RodProfile> back = RodCatalogLoader.deserializeUserRodsJson(ser);
        check(back.size() == 1 && custom.name.equals(back.get(0).name) && back.get(0).boxColor1 == 0xAABBCC && back.get(0).isUserCreated,
                "User rod special-char round-trip failed");

        // mergeCatalog deduplicates duplicate built-in names + handles legacy rename
        RodProfile d1 = RodProfile.createDefaultUi();
        RodProfile d2 = RodProfile.createDefaultUi();
        d2.boxColor1 = 0x112233;
        List<RodProfile> merged = RodCatalogLoader.mergeCatalog(Arrays.asList(d1, d2), null);
        check(merged.size() == 1 && merged.get(0).boxColor1 == 0x112233, "mergeCatalog failed to deduplicate builtIns");

        // Overflowing scientific JSON number must not crash or produce Infinity
        List<RodProfile> infCheck = RodCatalogLoader.deserializeUserRodsJson("[{\"Name\":\"InfRod\",\"BoxColor1\":1e999}]");
        check(infCheck.size() == 1 && "InfRod".equals(infCheck.get(0).name), "Overflowing JSON number failed");
    }

    private static void testMacroConfigDefaults() throws Exception {
        MacroConfig cfg = new MacroConfig();
        List<RodProfile> cat = loadRealCatalog();
        RodProfile def = cat.get(0);
        RodProfile fab = RodCatalogLoader.resolveByName(cat, "Fabulous Rod");
        RodProfile mine = RodProfile.createDefaultUi();
        mine.name = "My Custom";
        mine.isUserCreated = true;
        mine.hasCustomUi = true;

        check(cfg.filterCustomUiRods, "Fresh install must default filterCustomUiRods=true");
        check(cfg.isCustomUiRodVisible(def), "Default UI must be visible on fresh install");
        check(cfg.isCustomUiRodVisible(mine), "[Mine] rods must always be visible");
        check(!cfg.isCustomUiRodVisible(fab), "Built-in Custom UI rods should start hidden on fresh install");
        check(!cfg.autoDismissModal, "Modal dismiss must default OFF");
        check(!HudSafeZones.isInProtectedHudZone(cfg.holdPin.x, cfg.holdPin.y), "Default HOLD pin landed in protected HUD zone!");

        cfg.deadzonePx = 4.0;
        cfg.pdClamp = 2.0;
        cfg.rodSafeguardFailedCasts = 99;
        cfg.holdSliceMs = 5;
        cfg.sanitize();
        check(cfg.pdClamp >= cfg.deadzonePx + 5.0, "PdClamp safety invariant violated");
        check(cfg.rodSafeguardFailedCasts == 6, "FailedCasts clamp failed");
        check(cfg.holdSliceMs == 25, "holdSliceMs clamp failed");
    }

    private static void testDefaultUiRgbaAndBgr() {
        RodProfile rod = RodProfile.createDefaultUi();
        MacroConfig cfg = new MacroConfig();
        for (boolean rgba : new boolean[]{true, false}) {
            for (int width : new int[]{140, 232, 388, 466}) {
                for (int val : new int[]{241, 108, 67}) {
                    for (int left : new int[]{0, 90, 388 - width / 2, 776 - width}) {
                        int[] xs = {8, 160, 388, 612, 768, left + width / 2};
                        for (int x : xs) {
                            FrameCanvas c = defaultFrame(left, width, x, val, rgba);
                            for (boolean active : new boolean[]{false, true}) {
                                FishingTracker tr = new FishingTracker();
                                TrackingModels.TrackingFrameResult f = tr.analyzeFishBuffer(
                                        c.buf, c.w, c.h, c.stride, c.bpp, c.isRgba, rod, 1.0, active, 0, true, false);
                                check(FishingTracker.isUsable(f, cfg)
                                                && Math.abs(f.targetLineX - x) <= 5.0
                                                && Math.abs(f.boxCenterX - (left + (width - 1) * 0.5)) <= 5.0,
                                        "RGBA=" + rgba + " left=" + left + " w=" + width + " x=" + x + " val=" + val + " active=" + active);
                            }
                        }
                    }
                }
            }
        }
    }

    private static void testSnowOceanAndOuterTrack() {
        MacroConfig cfg = new MacroConfig();
        RodProfile def = RodProfile.createDefaultUi();

        FrameCanvas snow = new FrameCanvas(776, 36, true);
        snow.clear(240, 240, 244);
        snow.fillRect(520, 0, 6, 36, 67, 75, 91);
        for (boolean active : new boolean[]{false, true}) {
            TrackingModels.TrackingFrameResult f = new FishingTracker().analyzeFishBuffer(
                    snow.buf, snow.w, snow.h, snow.stride, snow.bpp, true, def, 1.0, active, 0, true, false);
            check(!f.boxFound && !FishingTracker.isBarPresent(f), "Default UI matched flat snow (active=" + active + ")");
        }

        FrameCanvas mixed = new FrameCanvas(776, 36, true);
        mixed.clear(80, 232, 248);
        mixed.fillRect(0, 0, 220, 36, 38, 57, 64);
        mixed.fillRect(220, 0, 260, 36, 241, 241, 241);
        mixed.fillRect(340, 0, 5, 36, 67, 75, 91);
        for (boolean active : new boolean[]{false, true}) {
            TrackingModels.TrackingFrameResult f = new FishingTracker().analyzeFishBuffer(
                    mixed.buf, mixed.w, mixed.h, mixed.stride, mixed.bpp, true, def, 1.0, active, 0, true, false);
            check(!FishingTracker.isUsable(f, cfg) && !FishingTracker.isBarPresent(f), "Default UI matched mixed fish+snow+ocean");
        }

        FrameCanvas trans = new FrameCanvas(776, 36, true);
        trans.clear(62, 62, 62);
        trans.fillRect(250, 2, 260, 32, 241, 241, 241);
        trans.fillRect(386, 0, 6, 36, 69, 76, 92);
        TrackingModels.TrackingFrameResult ft = new FishingTracker().analyzeFishBuffer(
                trans.buf, trans.w, trans.h, trans.stride, trans.bpp, true, def, 1.0, false, 0, true, false);
        check(FishingTracker.isUsable(ft, cfg) && Math.abs(ft.boxCenterX - 379.5) <= 5.0 && Math.abs(ft.targetLineX - 388.5) <= 5.0,
                "Translucent gray track failed to lock");
    }

    private static void testAstraeusAndOnirifalx() throws Exception {
        List<RodProfile> cat = loadRealCatalog();
        RodProfile astra = RodCatalogLoader.resolveByName(cat, "Astraeus Serenade");
        RodProfile oni = RodCatalogLoader.resolveByName(cat, "Onirifalx");

        // 1. Astraeus dimmed 32% solid gold+violet variant (RGBA)
        double dim = 0.68;
        FrameCanvas c = new FrameCanvas(800, 40, true);
        c.clear((int) (0x2A * dim), (int) (0x1E * dim), (int) (0x36 * dim));
        c.fillRect(220, 6, 100, 28, (int) (0xDA * dim), (int) (0xC5 * dim), (int) (0x5C * dim));
        c.fillRect(320, 6, 100, 28, (int) (0xA0 * dim), (int) (0x59 * dim), (int) (0xFF * dim));
        c.fillRect(557, 2, 6, 36, (int) (0x8C * dim), (int) (0x7A * dim), (int) (0x82 * dim));
        TrackingModels.TrackingFrameResult fa = new FishingTracker().analyzeFishBuffer(
                c.buf, c.w, c.h, c.stride, c.bpp, true, astra, 1.0, true, 0, true, false);
        check(fa.boxFound && fa.targetFound && Math.abs(fa.boxCenterX - 320.0) <= 5.0 && Math.abs(fa.targetLineX - 560.0) <= 5.0,
                "Astraeus dimmed RGBA failed: box=" + fa.boxCenterX + " tgt=" + fa.targetLineX);

        // 2. Astraeus HOLLOW RAILS variant at BOTH 1080p (776px) and tight 720p (360px, gap=4 interior check!)
        for (int w : new int[]{776, 360}) {
            int h = w == 776 ? 36 : 24;
            int gap = Math.max(4, (int) Math.round(w * 0.0116));
            int leftRail = w * 28 / 100;
            int rightRail = w * 60 / 100;
            int fishL = w * 74 / 100;
            int fishR = fishL + gap;
            FrameCanvas rails = new FrameCanvas(w, h, true);
            rails.clear(34, 24, 52); // dark purple track (r<80, g<70, b<105, b>g+6, b>r)
            rails.fillRect(leftRail, 0, 2, h, 215, 192, 92); // narrow gold left rail
            rails.fillRect(rightRail, 0, 2, h, 145, 86, 245); // narrow violet right rail
            // Dark fish marker outlined by two dimmed bright rims (even at gap=4 / r-l=3!)
            rails.fillRect(fishL, 0, 1, h, 115, 108, 118);
            rails.fillRect(fishL + 1, 0, gap - 1, h, 20, 16, 26);
            rails.fillRect(fishR, 0, 1, h, 115, 108, 118);

            TrackingModels.TrackingFrameResult fr = new FishingTracker().analyzeFishBuffer(
                    rails.buf, rails.w, rails.h, rails.stride, rails.bpp, true, astra, 1.0, true, 0, true, false);
            double expBox = (leftRail + rightRail) * 0.5;
            double expTgt = (fishL + fishR) * 0.5;
            check(fr.boxFound && fr.targetFound && "AstraeusRails".equals(fr.trackingMode)
                            && Math.abs(fr.boxCenterX - expBox) <= 4.0 && Math.abs(fr.targetLineX - expTgt) <= 3.0,
                    "AstraeusRails w=" + w + " failed: mode=" + fr.trackingMode + " box=" + fr.boxCenterX + " tgt=" + fr.targetLineX);
        }

        // 3. Onirifalx gradient with heavy RED slash VFX cutting through middle of bar
        FrameCanvas co = new FrameCanvas(776, 36, true);
        co.clear(36, 44, 54);
        int boxL = 220, boxW = 240;
        for (int x = boxL; x < boxL + boxW; x++) {
            double t = (x - boxL) / (double) (boxW - 1);
            int r = (int) Math.round(176 * (1 - t) + 102 * t);
            int g = (int) Math.round(218 * (1 - t) + 137 * t);
            int b = (int) Math.round(244 * (1 - t) + 181 * t);
            co.fillRect(x, 3, 1, 30, r, g, b);
        }
        co.fillRect(328, 0, 26, 36, 245, 22, 24);
        co.fillRect(537, 0, 6, 36, 4, 4, 4);
        TrackingModels.TrackingFrameResult fo = new FishingTracker().analyzeFishBuffer(
                co.buf, co.w, co.h, co.stride, co.bpp, true, oni, 1.0, true, 0, true, false);
        check(fo.boxFound && fo.targetFound && Math.abs(fo.boxCenterX - 339.5) <= 6.0 && Math.abs(fo.targetLineX - 539.5) <= 4.0,
                "Onirifalx red-slash RGBA failed: mode=" + fo.trackingMode + " box=" + fo.boxCenterX + " tgt=" + fo.targetLineX);
    }

    private static void testMultiResolutionVision() {
        // 1. 1440p QHD (1200x60) contrast-fallback with 11px-wide target line (previously 100% blind with delta=5!)
        RodProfile qhdRod = RodProfile.createDefaultUi();
        qhdRod.name = "QHD Custom";
        qhdRod.hasCustomUi = true;
        qhdRod.useContrastFallback = true;
        qhdRod.targetLineColor = 0x1099EE; // intentionally mismatched so contrast fallback MUST find the 11px white target!
        FrameCanvas qhd = new FrameCanvas(1200, 60, true);
        qhd.clear(38, 40, 46);
        qhd.fillRect(340, 4, 340, 52, 241, 241, 241);
        qhd.fillRect(880, 2, 11, 56, 250, 220, 60); // 11px wide high-contrast target line on 1440p track
        TrackingModels.TrackingFrameResult fq = new FishingTracker().analyzeFishBuffer(
                qhd.buf, qhd.w, qhd.h, qhd.stride, qhd.bpp, true, qhdRod, 1.0, true, 0, true, false);
        check(fq.boxFound && fq.targetFound && Math.abs(fq.targetLineX - 885.0) <= 6.0,
                "1440p 11px contrast target line failed: found=" + fq.targetFound + " x=" + fq.targetLineX + " mode=" + fq.trackingMode);

        // 2. 720p (450x24) narrow hollow dual-edge bar (span = 54px < old hardcoded 60px!)
        RodProfile hollow720 = RodProfile.createDefaultUi();
        hollow720.name = "Hollow720";
        hollow720.hasCustomUi = true;
        hollow720.useContrastFallback = true;
        hollow720.boxColor1 = 0xF0C040;
        hollow720.boxColor2 = 0x9050F0;
        hollow720.boxColorTolerance = 16;
        hollow720.targetLineColor = 0xFFFFFF;
        hollow720.targetLineTolerance = 18;
        FrameCanvas f720 = new FrameCanvas(450, 24, true);
        f720.clear(38, 40, 46);
        f720.fillRect(150, 0, 4, 24, 240, 192, 64);  // left edge
        f720.fillRect(200, 0, 4, 24, 144, 80, 240);  // right edge (span = 54px)
        f720.fillRect(320, 0, 4, 24, 252, 252, 252); // target line
        TrackingModels.TrackingFrameResult r720 = new FishingTracker().analyzeFishBuffer(
                f720.buf, f720.w, f720.h, f720.stride, f720.bpp, true, hollow720, 1.0, true, 0, true, false);
        check(r720.boxFound && r720.targetFound && Math.abs(r720.boxCenterX - 176.5) <= 6.0 && Math.abs(r720.targetLineX - 321.5) <= 4.0,
                "720p 54px narrow DualEdgeSpan failed: box=" + r720.boxFound + "(" + r720.boxCenterX + ") tgt=" + r720.targetFound + " mode=" + r720.trackingMode);
    }

    private static void testFabulousSlashImmunity() throws Exception {
        List<RodProfile> cat = loadRealCatalog();
        RodProfile fab = RodCatalogLoader.resolveByName(cat, "Fabulous Rod");
        FishingTracker tr = new FishingTracker();

        FrameCanvas clean = new FrameCanvas(776, 36, true);
        clean.clear(31, 28, 31);
        clean.fillRect(240, 3, 240, 30, 255, 227, 245);
        clean.fillRect(356, 0, 6, 36, 232, 193, 209);
        TrackingModels.TrackingFrameResult f0 = tr.analyzeFishBuffer(
                clean.buf, clean.w, clean.h, clean.stride, clean.bpp, true, fab, 1.00, true, 0, true, false);
        check(f0.boxFound && Math.abs(f0.boxCenterX - 359.5) <= 4.0, "Fabulous clean prime failed");

        FrameCanvas slashed = new FrameCanvas(776, 36, true);
        slashed.clear(31, 28, 31);
        slashed.fillRect(240, 3, 240, 30, 255, 227, 245);
        slashed.fillRect(232, 0, 44, 36, 245, 20, 24);
        slashed.fillRect(356, 0, 6, 36, 232, 193, 209);
        TrackingModels.TrackingFrameResult f1 = tr.analyzeFishBuffer(
                slashed.buf, slashed.w, slashed.h, slashed.stride, slashed.bpp, true, fab, 1.02, true, 0, true, false);
        check(f1.boxFound && Math.abs(f1.boxCenterX - 359.5) <= 8.0,
                "Fabulous outer-edge RED slash skewed BoxCenterX to " + f1.boxCenterX);
    }

    private static void testPureV109PdAndMobileLag() {
        MacroConfig cfg = new MacroConfig();
        RodProfile def = RodProfile.createDefaultUi();

        // 1. Pure v1.0.9 PD on narrow/boss-shrunk 140px bar: NEVER emits NarrowRecovery ("Recover"/"Recenter")!
        {
            FishingTracker tr = new FishingTracker();
            TrackingModels.PdControlOutput a = tr.computePdControl(mkFrame(776, 280, 140, 390), def, cfg, 0.02, false, 1.00);
            check(a.shouldHold && !"Recover".equals(a.modeLabel) && !"Recenter".equals(a.modeLabel),
                    "NarrowRecovery leaked onto narrow bar: " + a.modeLabel);
            TrackingModels.PdControlOutput b = tr.computePdControl(mkFrame(776, 305, 140, 390), def, cfg, 0.02, true, 1.02);
            check(!"Recover".equals(b.modeLabel) && !"Recenter".equals(b.modeLabel),
                    "NarrowRecovery leaked on chase frame: " + b.modeLabel);
        }

        // 2. Exact v1.0.9 EdgeSave fires when fish sits/flees near edge, and preserves predictive braking when closing fast
        {
            FishingTracker tr = new FishingTracker();
            tr.computePdControl(mkFrame(776, 350, 220, 442), def, cfg, 0.02, false, 1.00);
            TrackingModels.PdControlOutput flee = tr.computePdControl(mkFrame(776, 349, 220, 444), def, cfg, 0.02, false, 1.02);
            check(flee.shouldHold && "EdgeSave".equals(flee.modeLabel), "v1.0.9 EdgeSave failed on fleeing edge fish: " + flee.modeLabel);
        }

        // 3. Synthetic clock when nowSec == 0.0 stays monotonic and responsive
        {
            FishingTracker tr = new FishingTracker();
            TrackingModels.TrackingFrameResult f = mkFrame(776, 388, 140, 508);
            TrackingModels.PdControlOutput a = tr.computePdControl(f, def, cfg, 0.02, false, 0.0);
            check(a.shouldHold, "Expected HOLD chasing right with nowSec=0");
        }

        // 4. WallBrake cushion on fast left-wall slam
        {
            FishingTracker tr = new FishingTracker();
            tr.computePdControl(mkFrame(776, 170, 220, 55), def, cfg, 0.03, false, 1.00);
            tr.computePdControl(mkFrame(776, 150, 220, 55), def, cfg, 0.03, false, 1.03);
            TrackingModels.PdControlOutput o = tr.computePdControl(mkFrame(776, 130, 220, 55), def, cfg, 0.03, false, 1.06);
            check(o.shouldHold && "WallBrake".equals(o.modeLabel), "Expected WallBrake, got " + o.modeLabel);
        }

        // 5. Continuous release-lag decay: commanding RELEASE at +400px/s with 60ms slice must NOT chatter back to HOLD next frame!
        {
            FishingTracker tr = new FishingTracker();
            MacroConfig cfg60 = new MacroConfig();
            cfg60.holdSliceMs = 60; // releaseLagSec = 0.035s
            double bx = 300.0;
            for (int i = 0; i < 6; i++) {
                double t = 1.0 + i * 0.016;
                bx += 400.0 * 0.016;
                tr.computePdControl(mkFrame(776, bx, 180, 480), def, cfg60, 0.016, true, t);
            }
            double tRel = 1.0 + 6 * 0.016;
            bx += 400.0 * 0.016;
            TrackingModels.PdControlOutput relOut = tr.computePdControl(mkFrame(776, bx, 180, bx + 112), def, cfg60, 0.016, true, tRel);
            check(!relOut.shouldHold, "Expected RELEASE before overshoot, got hold (" + relOut.modeLabel + ")");
            bx += 400.0 * 0.016;
            TrackingModels.PdControlOutput nextOut = tr.computePdControl(mkFrame(776, bx, 180, bx + 106), def, cfg60, 0.016, false, tRel + 0.016);
            check(!nextOut.shouldHold, "Chatter bug: bounced back to HOLD 16ms after commanding RELEASE!");
        }
    }

    private static void testClosedLoopMobileFps() {
        // Real TouchChainPlanner slice-lag closed-loop simulation at 30/45/60 FPS across 720p (450px), 1080p (776px), 1440p (1200px)!
        RodProfile def = RodProfile.createDefaultUi();
        int[][] configs = {
                {776, 30, 30},
                {776, 45, 30},
                {776, 60, 30},
                {776, 60, 60},  // worst-case 60ms slice lag!
                {450, 60, 30},  // 720p phone scaling!
                {1200, 60, 30}  // 1440p QHD phone scaling!
        };
        for (int[] sc : configs) {
            int trackW = sc[0], fps = sc[1], sliceMs = sc[2];
            double scale = trackW / 776.0;
            MacroConfig cfg = new MacroConfig();
            cfg.holdSliceMs = sliceMs;

            FishingTracker tr = new FishingTracker();
            TouchChainPlanner planner = new TouchChainPlanner();

            double dt = 1.0 / fps;
            double boxX = trackW * 0.5, boxV = 0.0, halfBox = 116.0 * scale;
            boolean commandedHold = false;
            boolean physicalFingerDown = false;
            long gestureEndsAtMs = -1L;
            boolean gestureWillContinue = false;

            int inBoxFrames = 0;
            int totalFrames = fps * 8;
            for (int i = 0; i < totalFrames; i++) {
                double t = 1.0 + i * dt;
                long nowMs = Math.round(t * 1000.0);

                // Advance TouchChainPlanner completions on millisecond grid
                while (gestureEndsAtMs >= 0 && nowMs >= gestureEndsAtMs) {
                    long doneMs = gestureEndsAtMs;
                    if (!gestureWillContinue) physicalFingerDown = false;
                    TouchChainPlanner.DispatchCommand next = planner.onGestureCompleted(500f, 300f, sliceMs, doneMs);
                    if (next.type == TouchChainPlanner.ActionType.NONE) {
                        gestureEndsAtMs = -1L;
                        gestureWillContinue = false;
                    } else {
                        gestureEndsAtMs = doneMs + next.durationMs;
                        gestureWillContinue = next.willContinue;
                        if (next.type == TouchChainPlanner.ActionType.START_HOLD || next.type == TouchChainPlanner.ActionType.CONTINUE_HOLD) {
                            physicalFingerDown = true;
                        }
                    }
                }

                double fishX = trackW * 0.5 + (210.0 * scale) * Math.sin(t * 1.45) + (75.0 * scale) * Math.sin(t * 3.7);
                fishX = Math.max(40.0 * scale, Math.min(trackW - 40.0 * scale, fishX));

                TrackingModels.TrackingFrameResult f = mkFrame(trackW, boxX, halfBox * 2.0, fishX);
                TrackingModels.PdControlOutput out = tr.computePdControl(f, def, cfg, dt, commandedHold, t);
                if (out.shouldHold != commandedHold) {
                    commandedHold = out.shouldHold;
                    TouchChainPlanner.DispatchCommand cmd = planner.setDesiredHold(commandedHold, 500f, 300f, sliceMs, nowMs);
                    if (cmd.type != TouchChainPlanner.ActionType.NONE) {
                        gestureEndsAtMs = nowMs + cmd.durationMs;
                        gestureWillContinue = cmd.willContinue;
                        if (cmd.type == TouchChainPlanner.ActionType.START_HOLD) physicalFingerDown = true;
                    }
                }

                // Physics integrates ACTUAL physicalFingerDown (including realistic slice release lag!)
                double accel = (physicalFingerDown ? 1120.0 : -960.0) * scale;
                boxV = Math.max(-950.0 * scale, Math.min(950.0 * scale, boxV + accel * dt));
                boxX += boxV * dt;
                if (boxX < halfBox) { boxX = halfBox; boxV = Math.max(0.0, boxV * -0.15); }
                if (boxX > trackW - halfBox) { boxX = trackW - halfBox; boxV = Math.min(0.0, boxV * -0.15); }

                if (Math.abs(fishX - boxX) <= halfBox) inBoxFrames++;
            }
            double lockPct = (double) inBoxFrames / totalFrames;
            check(lockPct >= 0.88, "Real-lag w=" + trackW + " " + fps + "fps slice=" + sliceMs + "ms lock too low: "
                    + String.format("%.1f%%", lockPct * 100.0));
        }
    }

    private static void testLivenessGuard() {
        FishingLivenessGuard guard = new FishingLivenessGuard();
        TrackingModels.TrackingFrameResult staticFrame = mkFrame(776, 436, 232, 164);

        boolean tripped = false;
        double tripTime = -1;
        for (int i = 0; i < 220; i++) {
            double t = 1.0 + i / 60.0;
            if (guard.update(staticFrame, false, t, 2.8)) {
                tripped = true;
                tripTime = t - 1.0;
                break;
            }
        }
        check(tripped && tripTime >= 2.79 && tripTime <= 2.95, "Static scene failed to trip liveness guard: " + tripTime);

        // Slow +1.5% progress creep every 0.2s must NEVER false-abort over 6s
        FishingLivenessGuard creepGuard = new FishingLivenessGuard();
        double prog = 0.20;
        for (int i = 0; i < 360; i++) {
            double t = 1.0 + i / 60.0;
            if (i % 12 == 0) {
                prog += 0.015;
                creepGuard.notifyProgress(prog);
            }
            check(!creepGuard.update(staticFrame, false, t, 2.8), "Slow creep falsely tripped liveness guard at t=" + t);
        }

        // 1440p centered hover flip with 10px jitter (scales to 8 * 1200/776 = 12.37px!) must NOT false-abort
        FishingLivenessGuard qhdGuard = new FishingLivenessGuard();
        TrackingModels.TrackingFrameResult qhdHover = mkFrame(1200, 600, 320, 610);
        for (int i = 0; i < 240; i++) {
            double t = 1.0 + i / 60.0;
            boolean hold = (i / 10) % 2 == 0;
            check(!qhdGuard.update(qhdHover, hold, t, 2.8), "1440p centered hover falsely tripped liveness guard!");
        }

        // Boss stagger / freeze grace: once live motion (>=24px) occurred, 3.6s freeze must NOT abort (still exits >=5.5s!)
        FishingLivenessGuard bossGuard = new FishingLivenessGuard();
        TrackingModels.TrackingFrameResult f0 = mkFrame(776, 356, 232, 420);
        TrackingModels.TrackingFrameResult f1 = mkFrame(776, 396, 232, 420);
        check(!bossGuard.update(f0, true, 1.00, 2.8), "Boss guard initial frame tripped");
        check(!bossGuard.update(f1, true, 1.10, 2.8), "Boss guard moved frame tripped");
        for (int i = 1; i <= 216; i++) { // 3.6s at 60 FPS
            check(!bossGuard.update(f1, true, 1.10 + i / 60.0, 2.8), "Boss stagger falsely aborted live fight at i=" + i);
        }
        boolean eventualExit = false;
        for (int i = 217; i <= 360; i++) {
            if (bossGuard.update(f1, true, 1.10 + i / 60.0, 2.8)) { eventualExit = true; break; }
        }
        check(eventualExit, "Permanent dead freeze after live motion never exited after 5.5s cap!");
    }

    private static void testBossGimmicksOffTargetAndPostCatch() throws Exception {
        MacroConfig cfg = new MacroConfig();
        RodProfile def = RodProfile.createDefaultUi();
        List<RodProfile> cat = loadRealCatalog();
        RodProfile oni = RodCatalogLoader.resolveByName(cat, "Onirifalx");
        RodProfile ast = RodCatalogLoader.resolveByName(cat, "Astraeus Serenade");

        // 1. Apex/Boss bar color overrides (Apex Leviathan cyan, Mosslurker green, Helios gold, Terrosunder tan) in BOTH RGBA & BGR + IDLE & ACTIVE!
        int[][] bossColors = {
                {55, 220, 240},  // Apex Leviathan cyan
                {105, 235, 115}, // Mosslurker green
                {245, 200, 60},  // Helios gold
                {222, 196, 152}  // Terrosunder tan
        };
        for (boolean rgba : new boolean[]{true, false}) {
            for (int[] col : bossColors) {
                for (boolean active : new boolean[]{false, true}) {
                    FrameCanvas c = new FrameCanvas(776, 36, rgba);
                    c.clear(38, 40, 46);
                    c.fillRect(250, 4, 240, 28, col[0], col[1], col[2]);
                    c.fillRect(368, 0, 5, 36, 67, 75, 91);
                    TrackingModels.TrackingFrameResult f = new FishingTracker().analyzeFishBuffer(
                            c.buf, c.w, c.h, c.stride, c.bpp, rgba, def, 1.0, active, 0, true, false);
                    check(FishingTracker.isUsable(f, cfg) && Math.abs(f.boxCenterX - 369.5) <= 6.0 && Math.abs(f.targetLineX - 370.0) <= 6.0,
                            "Boss bar rgb=" + Arrays.toString(col) + " rgba=" + rgba + " active=" + active + " failed: box=" + f.boxFound + " mode=" + f.trackingMode);
                }
            }
        }

        // 2. Dreadfin BLACK bar + Left-wall dark-biome dimmed white bar non-inversion!
        {
            FishingTracker trD = new FishingTracker();
            FrameCanvas p = defaultFrame(260, 220, 370, 241, true);
            check(trD.analyzeFishBuffer(p.buf, p.w, p.h, p.stride, p.bpp, true, def, 1.00, true, 0, true, false).boxFound, "Dreadfin prime");
            FrameCanvas dread = new FrameCanvas(776, 36, true);
            dread.clear(38, 40, 46);
            dread.fillRect(260, 3, 220, 30, 14, 14, 18);
            dread.fillRect(370, 0, 5, 36, 185, 195, 210);
            TrackingModels.TrackingFrameResult fd = trD.analyzeFishBuffer(dread.buf, dread.w, dread.h, dread.stride, dread.bpp, true, def, 1.05, true, 0, true, false);
            check(FishingTracker.isUsable(fd, cfg) && Math.abs(fd.boxCenterX - 369.5) <= 6.0, "Dreadfin black bar failed: mode=" + fd.trackingMode);

            // Live-Reg A: Night/Atlantis dark track (19,20,23) + dimmed white bar (92,92,92) at LEFT WALL MUST NOT invert!
            FishingTracker trW = new FishingTracker();
            FrameCanvas wp = defaultFrame(20, 232, 380, 241, true);
            check(trW.analyzeFishBuffer(wp.buf, wp.w, wp.h, wp.stride, wp.bpp, true, def, 1.00, true, 0, true, false).boxFound, "Dark-wall prime");
            FrameCanvas dw = new FrameCanvas(776, 36, true);
            dw.clear(19, 20, 23);
            dw.fillRect(0, 4, 232, 28, 92, 92, 92);
            dw.fillRect(378, 0, 5, 36, 67, 75, 91);
            TrackingModels.TrackingFrameResult fw = trW.analyzeFishBuffer(dw.buf, dw.w, dw.h, dw.stride, dw.bpp, true, def, 1.04, true, 0, true, false);
            check(FishingTracker.isUsable(fw, cfg) && Math.abs(fw.boxCenterX - 115.5) <= 6.0, "Dark-wall dimmed bar inverted! cx=" + fw.boxCenterX);
        }

        // 3. Off-target dimmed bar over translucent snow track (0% TrackCoverage) + 720p (450x24) scaling + -70% boss shrink!
        {
            FishingTracker tr = new FishingTracker();
            FrameCanvas p = new FrameCanvas(776, 36, true);
            p.clear(62, 62, 62);
            p.fillRect(250, 4, 220, 28, 241, 241, 241);
            p.fillRect(360, 0, 6, 36, 67, 75, 91);
            check(tr.analyzeFishBuffer(p.buf, p.w, p.h, p.stride, p.bpp, true, def, 1.00, true, 0, true, false).boxFound, "Snow prime");

            FrameCanvas dim = new FrameCanvas(776, 36, true);
            dim.clear(62, 62, 62);
            dim.fillRect(250, 4, 220, 28, 84, 94, 76); // real off-target dimmed green-tinted bar
            dim.fillRect(140, 0, 6, 36, 67, 75, 91);
            TrackingModels.TrackingFrameResult fd = tr.analyzeFishBuffer(dim.buf, dim.w, dim.h, dim.stride, dim.bpp, true, def, 1.12, true, 0, true, false);
            check(FishingTracker.isUsable(fd, cfg) && Math.abs(fd.boxCenterX - 359.5) <= 6.0 && Math.abs(fd.targetLineX - 142.5) <= 6.0,
                    "Off-target dimmed bar over snow lost! box=" + fd.boxFound + " mode=" + fd.trackingMode);

            // 720p (450x24) shrunk 34px boss cyan bar stays locked!
            FrameCanvas c720 = new FrameCanvas(450, 24, true);
            c720.clear(38, 40, 46);
            c720.fillRect(190, 2, 42, 20, 50, 220, 240);
            c720.fillRect(110, 0, 4, 24, 67, 75, 91);
            TrackingModels.TrackingFrameResult f720 = new FishingTracker().analyzeFishBuffer(
                    c720.buf, c720.w, c720.h, c720.stride, c720.bpp, true, def, 1.0, true, 0, true, false);
            check(f720.boxFound && f720.targetFound && Math.abs(f720.boxCenterX - 210.5) <= 5.0,
                    "720p shrunk cyan boss bar failed: box=" + f720.boxFound + " mode=" + f720.trackingMode);
        }

        // 4. Onirifalx & Astraeus boss bar override + thin 20px Power bar reject
        {
            FrameCanvas oniBoss = new FrameCanvas(776, 36, true);
            oniBoss.clear(18, 18, 20);
            oniBoss.fillRect(210, 3, 340, 30, 105, 235, 115);
            oniBoss.fillRect(320, 0, 6, 36, 6, 6, 6);
            TrackingModels.TrackingFrameResult fo = new FishingTracker().analyzeFishBuffer(
                    oniBoss.buf, oniBoss.w, oniBoss.h, oniBoss.stride, oniBoss.bpp, true, oni, 1.0, true, 0, true, false);
            check(FishingTracker.isUsable(fo, cfg) && Math.abs(fo.boxCenterX - 379.5) <= 6.0 && Math.abs(fo.targetLineX - 322.5) <= 6.0,
                    "Onirifalx boss green override failed: mode=" + fo.trackingMode);

            FrameCanvas astBoss = new FrameCanvas(776, 36, true);
            astBoss.clear(37, 30, 46);
            astBoss.fillRect(200, 3, 320, 30, 40, 225, 240);
            astBoss.fillRect(420, 0, 5, 36, 140, 122, 130);
            TrackingModels.TrackingFrameResult fa = new FishingTracker().analyzeFishBuffer(
                    astBoss.buf, astBoss.w, astBoss.h, astBoss.stride, astBoss.bpp, true, ast, 1.0, true, 0, true, false);
            check(FishingTracker.isUsable(fa, cfg) && Math.abs(fa.boxCenterX - 359.5) <= 6.0 && Math.abs(fa.targetLineX - 422.0) <= 6.0,
                    "Astraeus boss cyan override failed: mode=" + fa.trackingMode);
        }

        // 5. Post-catch & fish-caught regression guards (9a-9d parity with Desktop v1.0.13!)
        {
            // 9a: Warm reddish held fish (50,29,34) + right cyan ocean (104,211,214) MUST reject in IDLE & post-catch ACTIVE!
            FrameCanvas caughtOcean = new FrameCanvas(776, 36, true);
            caughtOcean.clear(50, 29, 34);
            caughtOcean.fillRect(555, 0, 221, 36, 104, 211, 214);
            caughtOcean.fillRect(255, 0, 6, 36, 67, 75, 91);
            TrackingModels.TrackingFrameResult fIdle = new FishingTracker().analyzeFishBuffer(
                    caughtOcean.buf, caughtOcean.w, caughtOcean.h, caughtOcean.stride, caughtOcean.bpp, true, def, 1.0, false, 0, true, false);
            check(!fIdle.boxFound && !FishingTracker.isBarPresent(fIdle), "Reg 9a IDLE caught fish + cyan ocean triggered: " + fIdle.trackingMode);
            FishingTracker trPost = new FishingTracker();
            FrameCanvas pr = defaultFrame(250, 260, 380, 241, true);
            check(trPost.analyzeFishBuffer(pr.buf, pr.w, pr.h, pr.stride, pr.bpp, true, def, 1.00, true, 0, true, false).boxFound, "9a prime");
            TrackingModels.TrackingFrameResult fPost = trPost.analyzeFishBuffer(
                    caughtOcean.buf, caughtOcean.w, caughtOcean.h, caughtOcean.stride, caughtOcean.bpp, true, def, 1.05, true, 0, true, false);
            check(!fPost.boxFound && !FishingTracker.isBarPresent(fPost), "Reg 9a ACTIVE caught fish + cyan ocean stuck: " + fPost.trackingMode);

            // 9b: White multi-gap "You just caught..." text banner over dark water MUST reject in IDLE & ACTIVE!
            FrameCanvas caughtText = new FrameCanvas(776, 36, true);
            caughtText.clear(20, 28, 38);
            for (int x = 220; x < 550; x += 8) caughtText.fillRect(x, 6, 5, 24, 235, 235, 235);
            caughtText.fillRect(385, 0, 5, 36, 55, 60, 72);
            check(!new FishingTracker().analyzeFishBuffer(caughtText.buf, caughtText.w, caughtText.h, caughtText.stride, caughtText.bpp, true, def, 1.0, false, 0, true, false).boxFound,
                    "Reg 9b IDLE caught-banner text triggered!");
            FishingTracker trTxt = new FishingTracker();
            trTxt.analyzeFishBuffer(pr.buf, pr.w, pr.h, pr.stride, pr.bpp, true, def, 1.00, true, 0, true, false);
            check(!trTxt.analyzeFishBuffer(caughtText.buf, caughtText.w, caughtText.h, caughtText.stride, caughtText.bpp, true, def, 1.05, true, 0, true, false).boxFound,
                    "Reg 9b ACTIVE caught-banner text stuck!");

            // 9c: Pink held fish over teal dark water (18,42,54) MUST clear post-catch!
            FrameCanvas pinkFish = new FrameCanvas(776, 36, true);
            pinkFish.clear(18, 42, 54);
            pinkFish.fillRect(280, 0, 220, 36, 22, 24, 28);
            pinkFish.fillRect(315, 4, 150, 28, 210, 175, 185);
            pinkFish.fillRect(380, 0, 6, 36, 45, 35, 40);
            FishingTracker trPink = new FishingTracker();
            trPink.analyzeFishBuffer(pr.buf, pr.w, pr.h, pr.stride, pr.bpp, true, def, 1.00, true, 0, true, false);
            check(!trPink.analyzeFishBuffer(pinkFish.buf, pinkFish.w, pinkFish.h, pinkFish.stride, pinkFish.bpp, true, def, 1.05, true, 0, true, false).boxFound,
                    "Reg 9c ACTIVE pink held fish over teal water stuck!");

            // 9d: Snow top/bottom border rows (y=0..2, 34..35) MUST NOT bloat 286px bar to 602px!
            FrameCanvas snowBorder = new FrameCanvas(776, 36, true);
            snowBorder.clear(59, 59, 59);
            snowBorder.fillRect(85, 0, 602, 3, 155, 155, 155);
            snowBorder.fillRect(85, 34, 602, 2, 155, 155, 155);
            snowBorder.fillRect(244, 0, 286, 36, 241, 241, 241);
            snowBorder.fillRect(385, 0, 5, 36, 66, 74, 91);
            TrackingModels.TrackingFrameResult fsb = new FishingTracker().analyzeFishBuffer(
                    snowBorder.buf, snowBorder.w, snowBorder.h, snowBorder.stride, snowBorder.bpp, true, def, 1.0, true, 0, true, false);
            check(FishingTracker.isUsable(fsb, cfg) && Math.abs(fsb.boxLengthPx - 286.0) <= 10.0,
                    "Reg 9d snow border bloated bar length to " + fsb.boxLengthPx);
        }
    }

    private static void testCastMeterAndProgress() {
        // 1. CastMeter odd-height & rising charge at BOTH 1080p and 720p!
        for (int vh : new int[]{1080, 720}) {
            CastMeter cm = new CastMeter();
            int w = 220, h = (vh == 1080 ? 221 : 151); // odd heights!
            int railH = vh * 10 / 100;
            int gap = Math.max(3, Math.round(vh * 5.0f / 1080.0f));
            boolean fired = false;
            for (int step = 0; step < 5; step++) {
                FrameCanvas fc = new FrameCanvas(w, h, true);
                fc.clear(90, 140, 180);
                fc.fillRect(100, 20, 1, railH, 40, 40, 40);
                fc.fillRect(100 + gap, 20, 1, railH, 40, 40, 40);
                double frac = 0.30 + step * 0.175;
                int fillH = Math.min(railH, (int) Math.round(railH * frac));
                fc.fillRect(101, 20 + railH - fillH, gap - 1, fillH, 235, 235, 235);
                if (cm.isReady(fc.buf, fc.stride, fc.bpp, true, fc.w, fc.h, vh)) {
                    fired = true;
                    break;
                }
            }
            check(fired, "CastMeter failed to trigger at vh=" + vh);
        }

        // 2. CatchProgressReader across 720p, 1080p, 1440p + BGR + sampleMeanLuma
        for (int[] sz : new int[][]{{450, 20}, {776, 36}, {1200, 56}}) {
            int pw = sz[0], ph = sz[1];
            FrameCanvas pc = new FrameCanvas(pw, ph, true);
            pc.clear(30, 34, 42);
            int topRow = Math.max(4, ph / 5);
            int left = pw * 23 / 100, right = pw * 77 / 100, span = right - left;
            pc.fillRect(left, topRow, span, 2, 220, 225, 230); // bright top edge
            pc.fillRect(left, topRow + 2, (int) (span * 0.65), Math.max(6, ph / 3), 80, 225, 240); // 65% cyan fill
            double prog = CatchProgressReader.readProgress(pc.buf, pc.w, pc.h, pc.stride, pc.bpp, true);
            check(prog >= 0.58 && prog <= 0.72, "CatchProgressReader " + pw + "x" + ph + " returned " + prog);
        }

        // sampleMeanLuma accuracy
        FrameCanvas lum = new FrameCanvas(120, 60, true);
        lum.clear(100, 150, 200);
        double expectedLuma = 0.299 * 100 + 0.587 * 150 + 0.114 * 200;
        double gotLuma = CatchProgressReader.sampleMeanLuma(lum.buf, lum.w, lum.h, lum.stride, lum.bpp, true);
        check(Math.abs(gotLuma - expectedLuma) <= 1.0, "sampleMeanLuma mismatch: " + gotLuma);
    }

    private static void testModalDismissDetector() {
        // Test 2-Button Disconnect WITH bold centered "Leave" & "Reconnect" text across 16:9, 20:9, 21:9, and Tablet!
        int[][] viewports = {
                {1280, 720},  // 16:9 standard
                {1200, 540},  // 20:9 downsampled (2400x1080 / 2)
                {1260, 540},  // 21:9 downsampled (2520x1080 / 2)
                {1280, 800}   // 16:10 tablet
        };
        for (int[] vp : viewports) {
            int vw = vp[0], vh = vp[1];
            int cx = vw / 2;
            int refW = Math.min(vw, Math.round(vh * 1.78f));
            int cardW = Math.round(refW * 0.36f);
            int cardH = Math.round(vh * 0.44f);
            int cardX = cx - cardW / 2;
            int cardY = Math.round(vh * 0.28f);

            int btnW = Math.round(cardW * 0.42f);
            int btnH = Math.round(vh * 0.075f);
            int gap = Math.max(8, Math.round(cardW * 0.04f));
            int btnY = cardY + Math.round(cardH * 0.72f);
            int leftBtnX = cx - gap / 2 - btnW;
            int rightBtnX = cx + gap / 2;

            // 2-button Disconnect modal with thick dark text covering 45% of Reconnect width & white text on Leave
            FrameCanvas disc = new FrameCanvas(vw, vh, true);
            disc.clear(20, 40, 80);
            disc.fillRect(cardX, cardY, cardW, cardH, 50, 52, 54);
            disc.fillRect(leftBtnX, btnY, btnW, btnH, 56, 58, 60);
            disc.fillRect(leftBtnX + btnW / 4, btnY + btnH * 38 / 100, btnW / 2, Math.max(4, btnH * 24 / 100), 245, 245, 245); // white "Leave"
            disc.fillRect(rightBtnX, btnY, btnW, btnH, 248, 248, 248);
            disc.fillRect(rightBtnX + btnW * 26 / 100, btnY + btnH * 36 / 100, btnW * 48 / 100, Math.max(5, btnH * 28 / 100), 30, 32, 34); // dark "Reconnect"

            TrackingModels.ModalResult rd = ModalDismissDetector.detectInFullFrame(disc.buf, vw, vh, disc.stride, disc.bpp, true);
            float expX = (rightBtnX + btnW * 0.5f) / vw;
            float expY = (btnY + btnH * 0.5f) / vh;
            check(rd.found && rd.twoButtonDisconnect
                            && Math.abs(rd.tapNormX - expX) <= 0.02f
                            && Math.abs(rd.tapNormY - expY) <= 0.02f
                            && rd.cooldownSeconds >= 24.0,
                    "Disconnect " + vw + "x" + vh + " failed: found=" + rd.found
                            + " tap=(" + rd.tapNormX + "," + rd.tapNormY + ") exp=(" + expX + "," + expY + ")");

            // 1-button Error OK modal
            int okW = Math.round(cardW * 0.86f);
            int okX = cx - okW / 2;
            FrameCanvas err = new FrameCanvas(vw, vh, true);
            err.clear(40, 120, 180);
            err.fillRect(cardX, cardY, cardW, cardH, 52, 54, 56);
            err.fillRect(okX, btnY, okW, btnH, 250, 250, 250);
            err.fillRect(cx - okW / 8, btnY + btnH * 38 / 100, okW / 4, Math.max(5, btnH * 24 / 100), 30, 32, 34); // dark "OK"
            TrackingModels.ModalResult re = ModalDismissDetector.detectInFullFrame(err.buf, vw, vh, err.stride, err.bpp, true);
            check(re.found && !re.twoButtonDisconnect
                            && Math.abs(re.tapNormX - 0.50f) <= 0.025f
                            && Math.abs(re.tapNormY - expY) <= 0.02f
                            && re.cooldownSeconds >= 9.0,
                    "1-button OK " + vw + "x" + vh + " failed: found=" + re.found + " tapY=" + re.tapNormY + " expY=" + expY);
        }

        // Normal bright ocean + snow gameplay -> MUST NOT trigger!
        FrameCanvas ocean = new FrameCanvas(1280, 720, true);
        ocean.clear(70, 210, 245);
        ocean.fillRect(400, 420, 480, 60, 250, 250, 252);
        TrackingModels.ModalResult ro = ModalDismissDetector.detectInFullFrame(ocean.buf, ocean.w, ocean.h, ocean.stride, ocean.bpp, true);
        check(!ro.found, "ModalDismissDetector falsely triggered on bright ocean + snow!");
    }

    private static void testSafeguardAndHudZones() {
        check(!RodSafeguardCadence.shouldTrigger(0, 2, 0), "0 fails");
        check(!RodSafeguardCadence.shouldTrigger(1, 2, 0), "1 fail");
        check(RodSafeguardCadence.shouldTrigger(2, 2, 0), "2 fails should trigger");
        check(!RodSafeguardCadence.shouldTrigger(2, 2, 2), "no double-trigger on resume");
        check(!RodSafeguardCadence.shouldTrigger(3, 2, 2), "no flip-flop on fail #3");
        check(RodSafeguardCadence.shouldTrigger(4, 2, 2), "fail #4 should trigger");

        check(HudSafeZones.isInProtectedHudZone(0.10f, 0.80f), "Joystick zone missed");
        check(HudSafeZones.isInProtectedHudZone(0.50f, 0.90f), "Hotbar zone missed");
        check(HudSafeZones.isInProtectedHudZone(0.88f, 0.78f), "Jump zone missed");
        check(HudSafeZones.isInProtectedHudZone(0.15f, 0.20f), "Chatbox zone missed");
        check(!HudSafeZones.isInProtectedHudZone(0.78f, 0.36f), "Default HOLD spot falsely flagged!");

        // Portrait pill (63% screen width!) MUST NOT clip off right edge
        TrackingModels.NormPoint portraitPill = HudSafeZones.clampPillTopLeft(0.74f, 0.02f, 0.63f, 0.05f);
        check(portraitPill.x + 0.63f <= 0.985f, "Portrait pill clipped off right edge: x=" + portraitPill.x);

        // Landscape 360dp phone with mini-bar (15% height) stays inside PILL_MAX_BOTTOM_NORM with top clearance
        TrackingModels.NormPoint miniPill = HudSafeZones.clampPillTopLeft(0.50f, 0.80f, 0.24f, 0.15f);
        check(miniPill.y >= 0.015f && miniPill.y + 0.15f <= HudSafeZones.PILL_MAX_BOTTOM_NORM + 0.001f,
                "Mini-bar pill violated safe strip: y=" + miniPill.y);

        // Dynamic pill overlap check when user moved pill to top-center
        TrackingModels.NormPoint movedPill = new TrackingModels.NormPoint(0.40f, 0.02f);
        check(HudSafeZones.isInProtectedHudZone(0.50f, 0.06f, movedPill), "Dynamic moved pill zone missed");
        check(!HudSafeZones.isInProtectedHudZone(0.82f, 0.06f, movedPill), "Old top-right spot should be clear when pill moved");

        check(HudSafeZones.isRobloxPackage("com.roblox.client"), "Official Roblox package rejected");
        check(HudSafeZones.isRobloxPackage("com.tencent.roblox"), "Tencent Roblox package rejected");
        check(!HudSafeZones.isRobloxPackage("com.wiki.robloxhelper"), "Unrelated roblox companion app falsely matched!");
    }

    private static void testTouchChainPlanner() {
        TouchChainPlanner planner = new TouchChainPlanner();

        TouchChainPlanner.DispatchCommand c1 = planner.setDesiredHold(true, 1000f, 350f, 30L, 1000L);
        check(c1.type == TouchChainPlanner.ActionType.START_HOLD && c1.willContinue && c1.x == 1000f && c1.y == 350f, "START_HOLD failed");

        TouchChainPlanner.DispatchCommand c2 = planner.onGestureCompleted(1100f, 400f, 30L, 1030L);
        check(c2.type == TouchChainPlanner.ActionType.CONTINUE_HOLD && c2.willContinue && c2.x == 1000f && c2.y == 350f, "CONTINUE_HOLD mutated coords");

        // 50s split + normal hold restart
        TouchChainPlanner.DispatchCommand splitEnd = planner.onGestureCompleted(1000f, 350f, 30L, 51_050L);
        check(splitEnd.type == TouchChainPlanner.ActionType.END_HOLD && !splitEnd.willContinue, "50s split END_HOLD failed");
        TouchChainPlanner.DispatchCommand splitStart = planner.onGestureCompleted(1000f, 350f, 30L, 51_055L);
        check(splitStart.type == TouchChainPlanner.ActionType.START_HOLD && splitStart.willContinue, "50s split restart failed");

        // Pending TAP requested DURING a 50s split END_HOLD MUST dispatch after END_HOLD completes!
        TouchChainPlanner.DispatchCommand splitEnd2 = planner.onGestureCompleted(1000f, 350f, 30L, 101_100L);
        check(splitEnd2.type == TouchChainPlanner.ActionType.END_HOLD, "2nd 50s split END_HOLD failed");
        TouchChainPlanner.DispatchCommand queuedTap = planner.requestTap(420f, 680f, 50L, 101_102L);
        check(queuedTap.type == TouchChainPlanner.ActionType.NONE, "TAP should wait for in-flight split END_HOLD");
        TouchChainPlanner.DispatchCommand firedTap = planner.onGestureCompleted(1000f, 350f, 30L, 101_105L);
        check(firedTap.type == TouchChainPlanner.ActionType.TAP && firedTap.x == 420f && firedTap.y == 680f,
                "Pending TAP during 50s split was dropped! got=" + firedTap.type);
        planner.onGestureCompleted(1000f, 350f, 30L, 101_155L);

        // Hung watchdog reset (>= 1500ms) while desiredHold == true MUST report consumeHungReset() == true!
        planner.setDesiredHold(true, 1000f, 350f, 30L, 102_000L);
        TouchChainPlanner.DispatchCommand wdRestart = planner.onWatchdogTick(1000f, 350f, 30L, 103_600L);
        check(planner.consumeHungReset() && wdRestart.type == TouchChainPlanner.ActionType.START_HOLD,
                "Hung watchdog reset flag or restart failed!");
        check(!planner.consumeHungReset(), "consumeHungReset should auto-clear");

        // Cancellation clears chain AND desiredHold (no phantom hold on watchdog after cooldown!)
        planner.onGestureCancelled(103_620L);
        check(!planner.isChainOpen() && planner.isInCancelCooldown(103_800L), "Cancel cooldown missing");
        TouchChainPlanner.DispatchCommand afterWd = planner.onWatchdogTick(1000f, 350f, 30L, 104_200L);
        check(afterWd.type == TouchChainPlanner.ActionType.NONE, "Phantom hold fired after onGestureCancelled!");

        planner.onGestureCancelled(105_000L);
        TouchChainPlanner.DispatchCommand blocked = planner.setDesiredHold(true, 1000f, 350f, 30L, 105_200L);
        check(blocked.type == TouchChainPlanner.ActionType.NONE, "Cooldown did not block immediate re-dispatch");
        TouchChainPlanner.DispatchCommand resumed = planner.setDesiredHold(true, 1000f, 350f, 30L, 105_500L);
        check(resumed.type == TouchChainPlanner.ActionType.START_HOLD, "Failed to resume after cooldown");
    }

    private static TrackingModels.TrackingFrameResult mkFrame(int w, double boxCenter, double boxLen, double targetX) {
        TrackingModels.TrackingFrameResult f = new TrackingModels.TrackingFrameResult();
        f.frameWidth = w;
        f.frameHeight = Math.max(20, (int) Math.round(w * 36.0 / 776.0));
        f.boxFound = true;
        f.targetFound = true;
        f.boxCenterX = boxCenter;
        f.boxLengthPx = boxLen;
        f.boxLeftX = boxCenter - boxLen * 0.5;
        f.boxRightX = boxCenter + boxLen * 0.5;
        f.boxPixelCount = (int) (boxLen * 20);
        f.targetLineX = targetX;
        f.targetPixelCount = 30;
        f.trackCoverage = 0.60;
        f.trackingMode = "ColorCluster";
        return f;
    }
}
