package id.romulti.fisch.core;

import java.util.Locale;

/**
 * Roblox Mobile landscape HUD safe-zone guards & floating-pill clamping.
 * Prevents Cast/Reel holds from landing on Joystick, Hotbar, Jump, Chatbox, or the Floating Pill,
 * and clamps the Floating Pill inside the top safe strip across both portrait (up to 96% width)
 * and 360dp-tall landscape screens with optional mini-tracker bar enabled.
 */
public final class HudSafeZones {
    public static final float PILL_MAX_BOTTOM_NORM = 0.21f;

    private HudSafeZones() {}

    public static String describeProtectedHudZone(float normX, float normY) {
        return describeProtectedHudZone(normX, normY, null);
    }

    public static String describeProtectedHudZone(float normX, float normY, TrackingModels.NormPoint pillTopLeft) {
        if (normX <= 0.24f && normY >= 0.56f) return "Joystick (bottom-left)";
        if (normX >= 0.22f && normX <= 0.78f && normY >= 0.84f) return "Hotbar (bottom-center)";
        if (normX >= 0.76f && normY >= 0.54f) return "Jump / Action (bottom-right)";
        if (normX <= 0.36f && normY <= 0.42f) return "Chatbox / Menu (top-left)";
        if (pillTopLeft != null) {
            float px0 = Math.max(0.0f, pillTopLeft.x - 0.02f);
            float px1 = Math.min(1.0f, pillTopLeft.x + 0.28f);
            float py0 = Math.max(0.0f, pillTopLeft.y - 0.01f);
            float py1 = Math.min(PILL_MAX_BOTTOM_NORM + 0.02f, pillTopLeft.y + 0.14f);
            if (normX >= px0 && normX <= px1 && normY >= py0 && normY <= py1) {
                return "Floating Pill";
            }
        } else if (normX >= 0.70f && normY <= PILL_MAX_BOTTOM_NORM) {
            return "Floating Pill (top-right)";
        }
        return null;
    }

    public static boolean isInProtectedHudZone(float normX, float normY) {
        return describeProtectedHudZone(normX, normY, null) != null;
    }

    public static boolean isInProtectedHudZone(float normX, float normY, TrackingModels.NormPoint pillTopLeft) {
        return describeProtectedHudZone(normX, normY, pillTopLeft) != null;
    }

    public static TrackingModels.NormPoint clampPillTopLeft(float normX, float normY, float pillWidthNorm, float pillHeightNorm) {
        float w = TrackingModels.clampF(pillWidthNorm, 0.08f, 0.96f);
        float h = TrackingModels.clampF(pillHeightNorm, 0.04f, PILL_MAX_BOTTOM_NORM - 0.01f);
        float maxX = Math.max(0.02f, 0.98f - w);
        float x = TrackingModels.clampF(normX, 0.02f, maxX);
        float maxTop = Math.max(0.015f, PILL_MAX_BOTTOM_NORM - h);
        float y = TrackingModels.clampF(normY, 0.015f, maxTop);
        return new TrackingModels.NormPoint(x, y);
    }

    public static boolean isRobloxPackage(String packageName) {
        if (packageName == null || packageName.isEmpty()) return false;
        String lower = packageName.toLowerCase(Locale.US);
        return lower.equals("com.roblox.client")
                || lower.startsWith("com.roblox.client.")
                || lower.equals("com.tencent.roblox")
                || lower.startsWith("com.tencent.roblox.");
    }
}
