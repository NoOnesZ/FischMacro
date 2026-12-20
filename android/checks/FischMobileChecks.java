import id.romulti.fisch.core.*;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;
import java.util.List;

/**
 * Standalone JVM parity & regression test suite for FischMacro Mobile pure-Java core.
 * Mirrors Desktop v1.0.11 FischMacroTests + Android-specific chained-hold, HUD-zone & modal checks.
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
        run("Shared rod_catalog.json loads Default UI + 80+ Custom UIs & pure black #000000", FischMobileChecks::testRodCatalogJson);
        run("Fresh MacroConfig starts with Default UI only, valid PD invariant & safe clamping", FischMobileChecks::testMacroConfigDefaults);
        run("Default UI geometry across widths, edges, dimming & BOTH RGBA/BGR buffers", FischMobileChecks::testDefaultUiRgbaAndBgr);
        run("Outer-track & snow/ocean/held-fish rejection matches Desktop v1.0.11", FischMobileChecks::testSnowOceanAndOuterTrack);
        run("Astraeus dimmed hollow tracking & Onirifalx slash/gradient tracking", FischMobileChecks::testAstraeusAndOnirifalx);
        run("Fabulous Rod red/blue slash VFX & outer-edge slash occlusion immunity", FischMobileChecks::testFabulousSlashImmunity);
        run("EdgeSave (C1), NarrowRecovery (C2/C4/C5/M1), WallBrake & duplicate-frame dwell", FischMobileChecks::testPdAndNarrowRecovery);
        run("Closed-loop Fisch inertia simulation at 30, 45 & 60 FPS (mobile frame rates!)", FischMobileChecks::testClosedLoopMobileFps);
        run("Causal FishingLivenessGuard (C3 slow creep, centered hover, wall-pin, static exit)", FischMobileChecks::testLivenessGuard);
        run("CastMeter (odd height, null/short guard & rising charge trigger) + CatchProgressReader", FischMobileChecks::testCastMeterAndProgress);
        run("ModalDismissDetector: 2-button Reconnect (never Leave), 1-button OK & ocean reject", FischMobileChecks::testModalDismissDetector);
        run("RodSafeguardCadence anti-flip-flop & HudSafeZones clamping", FischMobileChecks::testSafeguardAndHudZones);
        run("TouchChainPlanner chained hold, 50s split, release tail, tap exclusion & cancel cooldown", FischMobileChecks::testTouchChainPlanner);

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

    private static void testRodCatalogJson() throws Exception {
        List<RodProfile> cat = loadRealCatalog();
        check(cat.size() >= 80, "Expected >=80 profiles, got " + cat.size());
        check(RodProfile.DEFAULT_UI_NAME.equals(cat.get(0).name), "First rod must be Default UI");

        RodProfile ast = RodCatalogLoader.resolveByName(cat, "Astraeus Serenade");
        check(FishingTracker.usesAstraeusPalette(ast), "Astraeus palette mismatch");
        RodProfile oni = RodCatalogLoader.resolveByName(cat, "Onirifalx");
        check(FishingTracker.usesOnirifalxPalette(oni), "Onirifalx palette mismatch");
        check("#000000".equals(RodProfile.toHex(oni.targetLineColor, false)), "Onirifalx target hex should be #000000");
        check("None".equals(RodProfile.toHex(0, true)), "Optional 0 should format as None");

        // User rods JSON round-trip
        RodProfile custom = RodProfile.createDefaultUi();
        custom.name = "My Mobile Rod";
        custom.isUserCreated = true;
        custom.hasCustomUi = true;
        custom.boxColor1 = 0xAABBCC;
        String ser = RodCatalogLoader.serializeUserRodsJson(Arrays.asList(custom));
        List<RodProfile> back = RodCatalogLoader.deserializeUserRodsJson(ser);
        check(back.size() == 1 && "My Mobile Rod".equals(back.get(0).name) && back.get(0).boxColor1 == 0xAABBCC && back.get(0).isUserCreated,
                "User rod round-trip failed");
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
                                        c.buf, c.w, c.h, c.stride, c.bpp, c.isRgba, rod, false, 1.0, active, 0, true, false);
                                check(FishingTracker.isUsable(f, cfg)
                                                && Math.abs(f.targetLineX - x) <= 5.0
                                                && Math.abs(f.boxCenterX - (left + (width - 1) * 0.5)) <= 5.0,
                                        "RGBA=" + rgba + " left=" + left + " w=" + width + " x=" + x + " val=" + val + " active=" + active
                                                + " -> box=" + f.boxFound + "(" + f.boxCenterX + ") tgt=" + f.targetFound + "(" + f.targetLineX + ")");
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

        // 1. Flat white snow + dark slate rock -> MUST reject!
        FrameCanvas snow = new FrameCanvas(776, 36, true);
        snow.clear(240, 240, 244);
        snow.fillRect(520, 0, 6, 36, 67, 75, 91);
        for (boolean active : new boolean[]{false, true}) {
            TrackingModels.TrackingFrameResult f = new FishingTracker().analyzeFishBuffer(
                    snow.buf, snow.w, snow.h, snow.stride, snow.bpp, true, def, false, 1.0, active, 0, true, false);
            check(!f.boxFound && !FishingTracker.isBarPresent(f), "Default UI matched flat snow (active=" + active + ")");
        }

        // 2. Dark fish left + snow middle + cyan ocean right -> MUST reject!
        FrameCanvas mixed = new FrameCanvas(776, 36, true);
        mixed.clear(80, 232, 248);
        mixed.fillRect(0, 0, 220, 36, 38, 57, 64);
        mixed.fillRect(220, 0, 260, 36, 241, 241, 241);
        mixed.fillRect(340, 0, 5, 36, 67, 75, 91);
        for (boolean active : new boolean[]{false, true}) {
            TrackingModels.TrackingFrameResult f = new FishingTracker().analyzeFishBuffer(
                    mixed.buf, mixed.w, mixed.h, mixed.stride, mixed.bpp, true, def, false, 1.0, active, 0, true, false);
            check(!FishingTracker.isUsable(f, cfg) && !FishingTracker.isBarPresent(f), "Default UI matched mixed fish+snow+ocean");
        }

        // 3. Translucent gray Default UI track (#3E3E3E over bright snow) -> MUST lock!
        FrameCanvas trans = new FrameCanvas(776, 36, true);
        trans.clear(62, 62, 62);
        trans.fillRect(250, 2, 260, 32, 241, 241, 241);
        trans.fillRect(386, 0, 6, 36, 69, 76, 92);
        TrackingModels.TrackingFrameResult ft = new FishingTracker().analyzeFishBuffer(
                trans.buf, trans.w, trans.h, trans.stride, trans.bpp, true, def, false, 1.0, false, 0, true, false);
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
                c.buf, c.w, c.h, c.stride, c.bpp, true, astra, false, 1.0, true, 0, true, false);
        check(fa.boxFound && fa.targetFound && Math.abs(fa.boxCenterX - 320.0) <= 5.0 && Math.abs(fa.targetLineX - 560.0) <= 5.0,
                "Astraeus dimmed RGBA failed: box=" + fa.boxCenterX + " tgt=" + fa.targetLineX);

        // 2. Onirifalx gradient with heavy RED slash VFX cutting through middle of bar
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
        // Thick vivid RED slash across center of bar + pure black target line at x=540
        co.fillRect(328, 0, 26, 36, 245, 22, 24);
        co.fillRect(537, 0, 6, 36, 4, 4, 4);
        TrackingModels.TrackingFrameResult fo = new FishingTracker().analyzeFishBuffer(
                co.buf, co.w, co.h, co.stride, co.bpp, true, oni, true, 1.0, true, 0, true, false);
        check(fo.boxFound && fo.targetFound && Math.abs(fo.boxCenterX - 339.5) <= 6.0 && Math.abs(fo.targetLineX - 539.5) <= 4.0,
                "Onirifalx red-slash RGBA failed: mode=" + fo.trackingMode + " box=" + fo.boxCenterX + " tgt=" + fo.targetLineX);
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
                clean.buf, clean.w, clean.h, clean.stride, clean.bpp, true, fab, true, 1.00, true, 0, true, false);
        check(f0.boxFound && Math.abs(f0.boxCenterX - 359.5) <= 4.0, "Fabulous clean prime failed");

        // Outer-edge RED slash wiping left 36px of bar
        FrameCanvas slashed = new FrameCanvas(776, 36, true);
        slashed.clear(31, 28, 31);
        slashed.fillRect(240, 3, 240, 30, 255, 227, 245);
        slashed.fillRect(232, 0, 44, 36, 245, 20, 24);
        slashed.fillRect(356, 0, 6, 36, 232, 193, 209);
        TrackingModels.TrackingFrameResult f1 = tr.analyzeFishBuffer(
                slashed.buf, slashed.w, slashed.h, slashed.stride, slashed.bpp, true, fab, true, 1.02, true, 0, true, false);
        check(f1.boxFound && Math.abs(f1.boxCenterX - 359.5) <= 8.0,
                "Fabulous outer-edge RED slash skewed BoxCenterX to " + f1.boxCenterX);
    }

    private static void testPdAndNarrowRecovery() {
        MacroConfig cfg = new MacroConfig();
        RodProfile def = RodProfile.createDefaultUi();

        // C1: EdgeSave slow-closing edge threat
        {
            FishingTracker tr = new FishingTracker();
            TrackingModels.TrackingFrameResult f1 = mkFrame(776, 350, 220, 435);
            TrackingModels.TrackingFrameResult f2 = mkFrame(776, 350.5, 220, 435);
            tr.computePdControl(f1, def, cfg, 0.02, false, 1.00);
            TrackingModels.PdControlOutput o = tr.computePdControl(f2, def, cfg, 0.02, false, 1.02);
            check(o.shouldHold && "EdgeSave".equals(o.modeLabel), "C1 EdgeSave failed: " + o.modeLabel);
        }

        // C2 & M1: NarrowRecovery keeps chasing fast-fleeing fish & Recenter flips with 0ms dwell
        {
            FishingTracker tr = new FishingTracker();
            MacroConfig cfgDwell = new MacroConfig();
            cfgDwell.minSwitchIntervalMs = 90;
            TrackingModels.PdControlOutput a = tr.computePdControl(mkFrame(776, 280, 140, 390), def, cfgDwell, 0.02, false, 1.00);
            check("Recover".equals(a.modeLabel) && a.shouldHold, "C2 initial Recover failed");
            TrackingModels.PdControlOutput b = tr.computePdControl(mkFrame(776, 289, 140, 398), def, cfgDwell, 0.02, true, 1.02);
            check("Recover".equals(b.modeLabel) && b.shouldHold, "C2 braked away from fast-fleeing fish: " + b.modeLabel);
            TrackingModels.PdControlOutput c = tr.computePdControl(mkFrame(776, 313, 140, 398), def, cfgDwell, 0.02, true, 1.04);
            check("Recenter".equals(c.modeLabel) && !c.shouldHold, "M1 Recenter blocked by dwell: " + c.modeLabel);
        }

        // C4: BoundaryLeft clears NarrowRecovery cleanly
        {
            FishingTracker tr = new FishingTracker();
            tr.computePdControl(mkFrame(776, 388, 140, 260), def, cfg, 0.02, true, 1.00);
            TrackingModels.PdControlOutput w = tr.computePdControl(mkFrame(776, 120, 140, 10), def, cfg, 0.02, false, 1.02);
            check("BoundaryLeft".equals(w.modeLabel) && !w.shouldHold, "C4 expected BoundaryLeft");
            TrackingModels.PdControlOutput next = tr.computePdControl(mkFrame(776, 120, 140, 125), def, cfg, 0.02, false, 1.04);
            check(!next.modeLabel.startsWith("Rec"), "C4 stale NarrowRecovery survived BoundaryLeft: " + next.modeLabel);
        }

        // C5: Synthetic clock when nowSec == 0.0
        {
            FishingTracker tr = new FishingTracker();
            TrackingModels.TrackingFrameResult f = mkFrame(776, 388, 140, 508);
            TrackingModels.PdControlOutput a = tr.computePdControl(f, def, cfg, 0.02, false, 0.0);
            check("Recover".equals(a.modeLabel) && a.shouldHold, "C5 Recover failed with nowSec=0");
            f.boxCenterX += 42;
            TrackingModels.PdControlOutput b = tr.computePdControl(f, def, cfg, 0.04, true, 0.0);
            check("Recenter".equals(b.modeLabel) && !b.shouldHold, "C5 Recenter failed with nowSec=0");
        }

        // WallBrake cushion on fast left-wall slam
        {
            FishingTracker tr = new FishingTracker();
            tr.computePdControl(mkFrame(776, 170, 220, 55), def, cfg, 0.03, false, 1.00);
            tr.computePdControl(mkFrame(776, 150, 220, 55), def, cfg, 0.03, false, 1.03);
            TrackingModels.PdControlOutput o = tr.computePdControl(mkFrame(776, 130, 220, 55), def, cfg, 0.03, false, 1.06);
            check(o.shouldHold && "WallBrake".equals(o.modeLabel), "Expected WallBrake, got " + o.modeLabel);
        }
    }

    private static void testClosedLoopMobileFps() {
        // Verify mobile 30 FPS, 45 FPS, and 60 FPS with realistic 20ms chained-hold actuation lag catch fast fish smoothly!
        RodProfile def = RodProfile.createDefaultUi();
        MacroConfig cfg = new MacroConfig();
        for (int fps : new int[]{30, 45, 60}) {
            FishingTracker tr = new FishingTracker();
            double dt = 1.0 / fps;
            double boxX = 388.0, boxV = 0.0, halfBox = 116.0;
            double fishX = 388.0;
            boolean hold = false;
            int inBoxFrames = 0;
            int totalFrames = fps * 8; // 8 seconds of active aggressive fish movement
            for (int i = 0; i < totalFrames; i++) {
                double t = 1.0 + i * dt;
                // Multi-frequency fish darts spanning left/right across the 776px track
                fishX = 388.0 + 210.0 * Math.sin(t * 1.45) + 75.0 * Math.sin(t * 3.7);
                fishX = Math.max(40.0, Math.min(736.0, fishX));

                TrackingModels.TrackingFrameResult f = mkFrame(776, boxX, halfBox * 2.0, fishX);
                TrackingModels.PdControlOutput out = tr.computePdControl(f, def, cfg, dt, hold, t);
                hold = out.shouldHold;

                double accel = hold ? 1120.0 : -960.0;
                boxV = Math.max(-950.0, Math.min(950.0, boxV + accel * dt));
                boxX += boxV * dt;
                if (boxX < halfBox) { boxX = halfBox; boxV = Math.max(0.0, boxV * -0.15); }
                if (boxX > 776.0 - halfBox) { boxX = 776.0 - halfBox; boxV = Math.min(0.0, boxV * -0.15); }

                if (Math.abs(fishX - boxX) <= halfBox) inBoxFrames++;
            }
            double lockPct = (double) inBoxFrames / totalFrames;
            check(lockPct >= 0.90, "Mobile " + fps + " FPS closed-loop lock ratio too low: " + String.format("%.1f%%", lockPct * 100.0));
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
        guard.reset();
        TrackingModels.TrackingFrameResult slow = mkFrame(776, 388, 232, 340);
        for (int i = 0; i < 360; i++) {
            double t = 1.0 + i / 60.0;
            if (i % 12 == 0) guard.notifyProgress(0.10 + (i / 12) * 0.015);
            check(!guard.update(slow, false, t, 2.8), "Slow progress creep falsely tripped guard");
        }

        // Tight centered hover flips must NEVER false-abort
        guard.reset();
        TrackingModels.TrackingFrameResult hover = mkFrame(776, 388, 232, 392);
        for (int i = 0; i < 300; i++) {
            double t = 1.0 + i / 60.0;
            check(!guard.update(hover, ((i / 10) % 2) == 0, t, 2.8), "Centered hover falsely tripped guard");
        }
    }

    private static void testCastMeterAndProgress() {
        CastMeter meter = new CastMeter();
        check(!meter.isReady(null, 100, 4, true, 30, 121, 1080), "Null CastMeter buffer must return false");
        check(!meter.isReady(new byte[10], 100, 4, true, 30, 121, 1080), "Short CastMeter buffer must return false");

        // Synthetic rising CastMeter on odd-height 121px RGBA buffer
        FrameCanvas m1 = new FrameCanvas(120, 121, true);
        m1.clear(30, 80, 120);
        m1.fillRect(50, 10, 1, 100, 20, 20, 20);
        m1.fillRect(55, 10, 1, 100, 20, 20, 20);
        m1.fillRect(51, 50, 4, 60, 235, 240, 235); // 60% filled
        check(!meter.isReady(m1.buf, m1.stride, m1.bpp, true, m1.w, m1.h, 1000), "60% meter should not fire early");

        FrameCanvas m2 = new FrameCanvas(120, 121, true);
        m2.clear(30, 80, 120);
        m2.fillRect(50, 10, 1, 100, 20, 20, 20);
        m2.fillRect(55, 10, 1, 100, 20, 20, 20);
        m2.fillRect(51, 12, 4, 98, 240, 245, 240); // 98% filled (+38% >= 15%)
        check(meter.isReady(m2.buf, m2.stride, m2.bpp, true, m2.w, m2.h, 1000), "98% rising CastMeter should trigger Ready!");

        // CatchProgressReader on RGBA strip
        FrameCanvas prog = new FrameCanvas(600, 24, true);
        prog.clear(20, 24, 30);
        prog.fillRect(120, 8, 360, 1, 220, 225, 230); // bright top edge
        prog.fillRect(138, 10, 162, 6, 165, 230, 245); // ~50% cyan fill
        double pct = CatchProgressReader.readProgress(prog.buf, prog.w, prog.h, prog.stride, prog.bpp, true);
        check(pct >= 0.42 && pct <= 0.58, "Expected ~50% progress, got " + pct);
    }

    private static void testModalDismissDetector() {
        // 1. 2-Button Roblox Disconnect Modal ("Leave" left dark | dark gap at 0.50 | bright white "Reconnect" right)
        FrameCanvas disc = new FrameCanvas(1280, 720, true);
        disc.clear(40, 120, 180); // background ocean
        disc.fillRect(340, 180, 600, 360, 57, 59, 61); // matte dark Roblox modal
        disc.fillRect(380, 420, 240, 56, 57, 59, 61);  // dark outlined Leave button on left
        disc.fillRect(660, 420, 240, 56, 248, 248, 248); // bright white Reconnect button on right (left=0.515, right=0.703)
        TrackingModels.ModalResult rd = ModalDismissDetector.detectInFullFrame(disc.buf, disc.w, disc.h, disc.stride, disc.bpp, true);
        check(rd.found && rd.twoButtonDisconnect && rd.tapNormX > 0.56f && rd.tapNormX < 0.66f && rd.cooldownSeconds >= 24.0,
                "2-button Disconnect modal failed: found=" + rd.found + " tapX=" + rd.tapNormX);

        // 1b. 2-Button Disconnect Modal WITH bright white "Leave" & dark "Reconnect" text right along midY!
        FrameCanvas discTxt = new FrameCanvas(1280, 720, true);
        discTxt.clear(20, 40, 80);
        discTxt.fillRect(360, 180, 560, 360, 50, 52, 54);
        discTxt.fillRect(400, 420, 224, 56, 56, 58, 60);
        discTxt.fillRect(465, 442, 95, 12, 245, 245, 245); // bright white "Leave" text right on midY (x=0.40)!
        discTxt.fillRect(656, 420, 224, 56, 248, 248, 248);
        discTxt.fillRect(720, 442, 90, 12, 30, 32, 34); // dark "Reconnect" text across midY!
        TrackingModels.ModalResult rdt = ModalDismissDetector.detectInFullFrame(discTxt.buf, discTxt.w, discTxt.h, discTxt.stride, discTxt.bpp, true);
        check(rdt.found && rdt.twoButtonDisconnect && rdt.tapNormX > 0.56f && rdt.tapNormX < 0.66f,
                "2-button Disconnect modal with centered Leave/Reconnect text failed!");

        // 2. 1-Button Centered Error Modal ("OK")
        FrameCanvas err = new FrameCanvas(1280, 720, true);
        err.clear(40, 120, 180);
        err.fillRect(340, 180, 600, 360, 52, 54, 56);
        err.fillRect(420, 420, 440, 56, 250, 250, 250); // centered wide OK button
        TrackingModels.ModalResult re = ModalDismissDetector.detectInFullFrame(err.buf, err.w, err.h, err.stride, err.bpp, true);
        check(re.found && !re.twoButtonDisconnect && Math.abs(re.tapNormX - 0.50f) <= 0.03f && re.cooldownSeconds >= 9.0,
                "1-button OK modal failed: found=" + re.found + " tapX=" + re.tapNormX);

        // 3. Normal bright ocean + snow gameplay -> MUST NOT trigger!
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

        TrackingModels.NormPoint clampedPill = HudSafeZones.clampPillTopLeft(0.50f, 0.80f, 0.24f, 0.08f);
        check(clampedPill.y + 0.08f <= HudSafeZones.PILL_MAX_BOTTOM_NORM + 0.001f, "Pill was not clamped to top safe strip!");

        check(HudSafeZones.isRobloxPackage("com.roblox.client"), "Official Roblox package rejected");
        check(HudSafeZones.isRobloxPackage("com.tencent.roblox"), "Tencent Roblox package rejected");
        check(!HudSafeZones.isRobloxPackage("com.wiki.robloxhelper"), "Unrelated roblox companion app falsely matched!");

        // RodProfile.parseOptionalHex preserves prior color on typo, clears on empty/None
        check(RodProfile.parseOptionalHex("None", 0xA059FF) == 0, "parseOptionalHex None failed");
        check(RodProfile.parseOptionalHex("", 0xA059FF) == 0, "parseOptionalHex empty failed");
        check(RodProfile.parseOptionalHex("#ZZZZZZ", 0xA059FF) == 0xA059FF, "parseOptionalHex typo did not preserve fallback");
        check(RodProfile.parseHex("#FFF", 0) == 0xFFF, "parseHex 3-digit hex failed");
    }

    private static void testTouchChainPlanner() {
        TouchChainPlanner planner = new TouchChainPlanner();

        // 1. Start hold snapshots immutable (x, y)
        TouchChainPlanner.DispatchCommand c1 = planner.setDesiredHold(true, 1000f, 350f, 40L, 1000L);
        check(c1.type == TouchChainPlanner.ActionType.START_HOLD && c1.willContinue && c1.x == 1000f && c1.y == 350f, "START_HOLD failed");

        // 2. Continue hold keeps original (1000, 350) even if caller passes moved coordinates mid-chain!
        TouchChainPlanner.DispatchCommand c2 = planner.onGestureCompleted(1100f, 400f, 40L, 1040L);
        check(c2.type == TouchChainPlanner.ActionType.CONTINUE_HOLD && c2.willContinue && c2.x == 1000f && c2.y == 350f, "CONTINUE_HOLD mutated coords");

        // 3. Approaching 50,000ms splits cleanly with END_HOLD then restarts START_HOLD
        TouchChainPlanner.DispatchCommand splitEnd = planner.onGestureCompleted(1000f, 350f, 40L, 51_050L);
        check(splitEnd.type == TouchChainPlanner.ActionType.END_HOLD && !splitEnd.willContinue, "50s split END_HOLD failed");
        TouchChainPlanner.DispatchCommand splitStart = planner.onGestureCompleted(1000f, 350f, 40L, 51_060L);
        check(splitStart.type == TouchChainPlanner.ActionType.START_HOLD && splitStart.willContinue, "50s split restart failed");

        // 4. Releasing emits terminal END_HOLD with willContinue = false
        planner.setDesiredHold(false, 1000f, 350f, 40L, 51_080L);
        TouchChainPlanner.DispatchCommand rel = planner.onGestureCompleted(1000f, 350f, 40L, 51_100L);
        check(rel.type == TouchChainPlanner.ActionType.END_HOLD && !rel.willContinue, "Release END_HOLD failed");
        TouchChainPlanner.DispatchCommand done = planner.onGestureCompleted(1000f, 350f, 40L, 51_110L);
        check(done.type == TouchChainPlanner.ActionType.NONE && !planner.isChainOpen(), "Chain did not close cleanly");

        // 5. One-shot TAP works cleanly when no hold active
        TouchChainPlanner.DispatchCommand tap = planner.requestTap(400f, 650f, 40L, 51_200L);
        check(tap.type == TouchChainPlanner.ActionType.TAP && !tap.willContinue && tap.x == 400f, "One-shot TAP failed");
        planner.onGestureCompleted(1000f, 350f, 40L, 51_240L);

        // 6. Cancellation clears chain AND desiredHold (no phantom hold on watchdog after cooldown!)
        planner.setDesiredHold(true, 1000f, 350f, 30L, 52_000L);
        planner.onGestureCancelled(52_020L);
        check(!planner.isChainOpen() && planner.isInCancelCooldown(52_200L), "Cancel cooldown missing");
        TouchChainPlanner.DispatchCommand afterWd = planner.onWatchdogTick(1000f, 350f, 30L, 52_600L);
        check(afterWd.type == TouchChainPlanner.ActionType.NONE, "Phantom hold fired after onGestureCancelled!");
        // Re-requesting hold during cooldown stays blocked, then succeeds cleanly after cooldown
        planner.onGestureCancelled(53_000L);
        TouchChainPlanner.DispatchCommand blocked = planner.setDesiredHold(true, 1000f, 350f, 30L, 53_200L);
        check(blocked.type == TouchChainPlanner.ActionType.NONE, "Cooldown did not block immediate re-dispatch");
        TouchChainPlanner.DispatchCommand resumed = planner.setDesiredHold(true, 1000f, 350f, 30L, 53_500L);
        check(resumed.type == TouchChainPlanner.ActionType.START_HOLD, "Failed to resume after cooldown");
    }

    private static TrackingModels.TrackingFrameResult mkFrame(int w, double boxCenter, double boxLen, double targetX) {
        TrackingModels.TrackingFrameResult f = new TrackingModels.TrackingFrameResult();
        f.frameWidth = w;
        f.frameHeight = 36;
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
