package id.romulti.fisch.core;

import java.util.Locale;

/**
 * Lean mobile fishing rod UI color & tracking profile compatible with shared data/rod_catalog.json.
 */
public final class RodProfile {
    public static final String DEFAULT_UI_NAME = "Default UI";

    public String name = DEFAULT_UI_NAME;
    public boolean hasCustomUi = false;

    public int trackColor = 0x26282E;
    public int targetLineColor = 0x434B5B;
    public int boxColor1 = 0xF1F1F1;
    public int boxColor2 = 0xFFFFFF;
    public int boxColor3 = 0;

    public int targetLineTolerance = 10;
    public int boxColorTolerance = 8;
    public boolean useContrastFallback = false;
    public boolean adaptiveDimming = true;
    public boolean isUserCreated = false;

    public static RodProfile createDefaultUi() {
        RodProfile p = new RodProfile();
        p.name = DEFAULT_UI_NAME;
        p.hasCustomUi = false;
        p.trackColor = 0x26282E;
        p.targetLineColor = 0x434B5B;
        p.boxColor1 = 0xF1F1F1;
        p.boxColor2 = 0xFFFFFF;
        p.boxColor3 = 0;
        p.targetLineTolerance = 10;
        p.boxColorTolerance = 8;
        p.useContrastFallback = false;
        p.adaptiveDimming = true;
        p.isUserCreated = false;
        return p;
    }

    public RodProfile copy() {
        RodProfile c = new RodProfile();
        c.name = this.name;
        c.hasCustomUi = this.hasCustomUi;
        c.trackColor = this.trackColor;
        c.targetLineColor = this.targetLineColor;
        c.boxColor1 = this.boxColor1;
        c.boxColor2 = this.boxColor2;
        c.boxColor3 = this.boxColor3;
        c.targetLineTolerance = this.targetLineTolerance;
        c.boxColorTolerance = this.boxColorTolerance;
        c.useContrastFallback = this.useContrastFallback;
        c.adaptiveDimming = this.adaptiveDimming;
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

    /**
     * Validates a hex string strictly: accepts 6 hex digits (#RRGGBB / 0xRRGGBB / RRGGBB)
     * or 3-digit shorthand (#RGB -> #RRGGBB), never signs (+/-) or arbitrary lengths.
     */
    public static boolean isValidHex(String hex, boolean allowNone) {
        if (hex == null) return false;
        String s = hex.trim();
        if (s.isEmpty() || "none".equalsIgnoreCase(s)) return allowNone;
        return normalizeHexDigits(s) != null;
    }

    /**
     * Parses a required hex color (rejects "None", signs, and invalid lengths, returning fallback).
     * Expands 3-digit shorthand (#RGB -> #RRGGBB).
     */
    public static int parseHex(String hex, int fallback) {
        if (hex == null) return fallback;
        String digits = normalizeHexDigits(hex.trim());
        if (digits == null) return fallback;
        try {
            return Integer.parseInt(digits, 16) & 0xFFFFFF;
        } catch (NumberFormatException ex) {
            return fallback;
        }
    }

    /**
     * Parses optional color fields (Box2, Box3, Track):
     * - Empty or "None" clears to 0 (disabled).
     * - Explicit "#000000" maps to 0x010101 (visually identical pure black, kept > 0 so it stays enabled).
     * - Invalid typos preserve prior fallback.
     */
    public static int parseOptionalHex(String hex, int fallback) {
        if (hex == null) return fallback;
        String s = hex.trim();
        if (s.isEmpty() || "none".equalsIgnoreCase(s)) return 0;
        String digits = normalizeHexDigits(s);
        if (digits == null) return fallback;
        try {
            int val = Integer.parseInt(digits, 16) & 0xFFFFFF;
            return val == 0 ? 0x010101 : val;
        } catch (NumberFormatException ex) {
            return fallback;
        }
    }

    private static String normalizeHexDigits(String raw) {
        if (raw == null || raw.isEmpty()) return null;
        String s = raw;
        if (s.startsWith("#")) s = s.substring(1);
        else if (s.startsWith("0x") || s.startsWith("0X")) s = s.substring(2);
        int len = s.length();
        if (len != 3 && len != 6) return null;
        for (int i = 0; i < len; i++) {
            char c = s.charAt(i);
            boolean hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!hex) return null;
        }
        if (len == 3) {
            char r = s.charAt(0), g = s.charAt(1), b = s.charAt(2);
            return new String(new char[]{r, r, g, g, b, b});
        }
        return s;
    }
}
