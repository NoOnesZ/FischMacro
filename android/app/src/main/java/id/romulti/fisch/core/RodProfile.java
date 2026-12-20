package id.romulti.fisch.core;

import java.util.Locale;

/**
 * Fishing rod UI color & tracking profile — 1-to-1 compatible with Desktop RodProfile & rod_catalog.json.
 */
public final class RodProfile {
    public static final String DEFAULT_UI_NAME = "Default UI";

    public String name = DEFAULT_UI_NAME;
    public String category = "Default";
    public double controlStat = 0.0;
    public boolean hasCustomUi = false;
    public boolean hasWikiColors = true;
    public String description = "";

    public int trackColor = 0x26282E;
    public int targetLineColor = 0x434B5B;
    public int arrowColor = 0x848587;
    public int boxColor1 = 0xF1F1F1;
    public int boxColor2 = 0xFFFFFF;
    public int boxColor3 = 0;

    public int targetLineTolerance = 10;
    public int arrowTolerance = 6;
    public int boxColorTolerance = 8;
    public boolean useContrastFallback = false;
    public boolean adaptiveDimming = true;
    public boolean skipShake = false;
    public int detectionFps = 60;
    public boolean isUserCreated = false;

    public static RodProfile createDefaultUi() {
        RodProfile p = new RodProfile();
        p.name = DEFAULT_UI_NAME;
        p.category = "Default";
        p.controlStat = 0.0;
        p.hasCustomUi = false;
        p.hasWikiColors = true;
        p.description = "Standard fishing bar profile for all rods without a Custom UI in Fisch (white/gray slider bar with dark slate target line).";
        p.trackColor = 0x26282E;
        p.targetLineColor = 0x434B5B;
        p.arrowColor = 0x848587;
        p.boxColor1 = 0xF1F1F1;
        p.boxColor2 = 0xFFFFFF;
        p.boxColor3 = 0;
        p.targetLineTolerance = 10;
        p.arrowTolerance = 6;
        p.boxColorTolerance = 8;
        p.useContrastFallback = false;
        p.adaptiveDimming = true;
        p.skipShake = false;
        p.detectionFps = 60;
        p.isUserCreated = false;
        return p;
    }

    public RodProfile copy() {
        RodProfile c = new RodProfile();
        c.name = this.name;
        c.category = this.category;
        c.controlStat = this.controlStat;
        c.hasCustomUi = this.hasCustomUi;
        c.hasWikiColors = this.hasWikiColors;
        c.description = this.description;
        c.trackColor = this.trackColor;
        c.targetLineColor = this.targetLineColor;
        c.arrowColor = this.arrowColor;
        c.boxColor1 = this.boxColor1;
        c.boxColor2 = this.boxColor2;
        c.boxColor3 = this.boxColor3;
        c.targetLineTolerance = this.targetLineTolerance;
        c.arrowTolerance = this.arrowTolerance;
        c.boxColorTolerance = this.boxColorTolerance;
        c.useContrastFallback = this.useContrastFallback;
        c.adaptiveDimming = this.adaptiveDimming;
        c.skipShake = this.skipShake;
        c.detectionFps = this.detectionFps;
        c.isUserCreated = this.isUserCreated;
        return c;
    }

    public static int r(int rgb) {
        return (rgb >> 16) & 0xFF;
    }

    public static int g(int rgb) {
        return (rgb >> 8) & 0xFF;
    }

    public static int b(int rgb) {
        return rgb & 0xFF;
    }

    public static double colorDistance(int rgbA, int rgbB) {
        int dr = r(rgbA) - r(rgbB);
        int dg = g(rgbA) - g(rgbB);
        int db = b(rgbA) - b(rgbB);
        return Math.sqrt(dr * dr + dg * dg + db * db);
    }

    public static String toHex(int rgb, boolean allowNone) {
        if (rgb < 0) return allowNone ? "None" : "#000000";
        if (rgb == 0 && allowNone) return "None";
        return String.format(Locale.US, "#%06X", rgb & 0xFFFFFF);
    }

    public static int parseHex(String hex, int fallback) {
        if (hex == null) return fallback;
        String s = hex.trim();
        if (s.isEmpty()) return fallback;
        if ("none".equalsIgnoreCase(s)) return 0;
        if (s.startsWith("#")) s = s.substring(1);
        else if (s.startsWith("0x") || s.startsWith("0X")) s = s.substring(2);
        if (s.isEmpty() || s.length() > 6) return fallback;
        try {
            return Integer.parseInt(s, 16) & 0xFFFFFF;
        } catch (NumberFormatException ex) {
            return fallback;
        }
    }

    /** Parses optional color fields: empty or "None" clears to 0, while invalid typos preserve prior fallback. */
    public static int parseOptionalHex(String hex, int fallback) {
        if (hex == null) return fallback;
        String s = hex.trim();
        if (s.isEmpty() || "none".equalsIgnoreCase(s)) return 0;
        return parseHex(s, fallback);
    }
}
