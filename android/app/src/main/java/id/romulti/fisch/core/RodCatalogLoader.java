package id.romulti.fisch.core;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * Pure-Java parser & merger for data/rod_catalog.json (zero Android / org.json dependency
 * so standalone JVM regression tests verify the exact same loader as the APK).
 */
public final class RodCatalogLoader {
    private RodCatalogLoader() {}

    public static List<RodProfile> loadBuiltInFromJson(String json) {
        List<RodProfile> out = new ArrayList<>();
        Map<String, Integer> byName = new LinkedHashMap<>();

        RodProfile def = RodProfile.createDefaultUi();
        byName.put(def.name.toLowerCase(Locale.US), 0);
        out.add(def);

        if (json == null || json.trim().isEmpty()) {
            return out;
        }

        Object parsed = new MiniJsonParser(json).parseValue();
        if (!(parsed instanceof Map<?, ?>)) {
            return out;
        }
        Object profilesObj = ((Map<?, ?>) parsed).get("profiles");
        if (!(profilesObj instanceof List<?>)) {
            return out;
        }

        for (Object item : (List<?>) profilesObj) {
            if (!(item instanceof Map<?, ?>)) continue;
            RodProfile p = profileFromMap((Map<?, ?>) item);
            if (p == null || p.name == null || p.name.trim().isEmpty()) continue;
            String key = p.name.toLowerCase(Locale.US);
            Integer idx = byName.get(key);
            if (idx != null) {
                out.set(idx, p);
            } else {
                byName.put(key, out.size());
                out.add(p);
            }
        }
        return out;
    }

    public static List<RodProfile> mergeCatalog(List<RodProfile> builtIns, List<RodProfile> userRods) {
        List<RodProfile> merged = new ArrayList<>();
        Map<String, Integer> byName = new LinkedHashMap<>();

        if (builtIns == null || builtIns.isEmpty()) {
            RodProfile def = RodProfile.createDefaultUi();
            byName.put(def.name.toLowerCase(Locale.US), 0);
            merged.add(def);
        } else {
            for (RodProfile b : builtIns) {
                if (b == null || b.name == null || b.name.trim().isEmpty()) continue;
                RodProfile copy = b.copy();
                byName.put(copy.name.toLowerCase(Locale.US), merged.size());
                merged.add(copy);
            }
        }

        if (userRods != null) {
            for (RodProfile u : userRods) {
                if (u == null || u.name == null || u.name.trim().isEmpty()) continue;
                RodProfile copy = u.copy();
                if ("Default (Standard Bar)".equalsIgnoreCase(copy.name)) {
                    copy.name = RodProfile.DEFAULT_UI_NAME;
                }
                String key = copy.name.toLowerCase(Locale.US);
                Integer idx = byName.get(key);
                if (idx != null) {
                    merged.set(idx, copy);
                } else {
                    byName.put(key, merged.size());
                    merged.add(copy);
                }
            }
        }
        return merged;
    }

    public static RodProfile resolveByName(List<RodProfile> catalog, String name) {
        if (catalog == null || catalog.isEmpty()) return RodProfile.createDefaultUi();
        if (name != null && !name.trim().isEmpty()) {
            for (RodProfile p : catalog) {
                if (p != null && name.equalsIgnoreCase(p.name)) {
                    return p.copy();
                }
            }
        }
        return catalog.get(0).copy();
    }

    public static RodProfile profileFromMap(Map<?, ?> m) {
        String name = str(m.get("Name"), "");
        if (name.trim().isEmpty()) return null;
        RodProfile p = new RodProfile();
        p.name = name.trim();
        p.category = str(m.get("Category"), "Custom UI Rod");
        p.controlStat = dbl(m.get("ControlStat"), 0.0);
        p.hasCustomUi = bool(m.get("HasCustomUi"), !RodProfile.DEFAULT_UI_NAME.equalsIgnoreCase(p.name));
        p.hasWikiColors = bool(m.get("HasWikiColors"), true);
        p.description = str(m.get("Description"), "");

        p.trackColor = intVal(m.get("TrackColor"), RodProfile.parseHex(str(m.get("TrackHex"), ""), 0x26282E));
        p.targetLineColor = intVal(m.get("TargetLineColor"), RodProfile.parseHex(str(m.get("TargetLineHex"), ""), 0x434B5B));
        p.boxColor1 = intVal(m.get("BoxColor1"), RodProfile.parseHex(str(m.get("BoxColor1Hex"), ""), 0xF1F1F1));
        p.boxColor2 = intVal(m.get("BoxColor2"), RodProfile.parseHex(str(m.get("BoxColor2Hex"), ""), 0));
        p.boxColor3 = intVal(m.get("BoxColor3"), RodProfile.parseHex(str(m.get("BoxColor3Hex"), ""), 0));
        p.arrowColor = intVal(m.get("ArrowColor"), 0);

        p.targetLineTolerance = TrackingModels.clampI(intVal(m.get("TargetLineTolerance"), 14), 0, 45);
        p.boxColorTolerance = TrackingModels.clampI(intVal(m.get("BoxColorTolerance"), 14), 0, 45);
        p.arrowTolerance = TrackingModels.clampI(intVal(m.get("ArrowTolerance"), 8), 0, 45);
        p.detectionFps = TrackingModels.clampI(intVal(m.get("DetectionFps"), 60), 15, 144);
        p.adaptiveDimming = bool(m.get("AdaptiveDimming"), true);
        p.skipShake = bool(m.get("SkipShake"), false);
        p.useContrastFallback = bool(m.get("UseContrastFallback"), false);
        p.isUserCreated = bool(m.get("IsUserCreated"), false);
        return p;
    }

    public static String serializeUserRodsJson(List<RodProfile> rods) {
        StringBuilder sb = new StringBuilder();
        sb.append('[');
        if (rods != null) {
            boolean first = true;
            for (RodProfile r : rods) {
                if (r == null || r.name == null || r.name.trim().isEmpty()) continue;
                if (!first) sb.append(',');
                first = false;
                sb.append('{');
                kvStr(sb, "Name", r.name, true);
                kvStr(sb, "Category", r.category, false);
                kvNum(sb, "ControlStat", r.controlStat);
                kvBool(sb, "HasCustomUi", r.hasCustomUi);
                kvBool(sb, "HasWikiColors", r.hasWikiColors);
                kvStr(sb, "Description", r.description, false);
                kvInt(sb, "TrackColor", r.trackColor);
                kvInt(sb, "TargetLineColor", r.targetLineColor);
                kvInt(sb, "BoxColor1", r.boxColor1);
                kvInt(sb, "BoxColor2", r.boxColor2);
                kvInt(sb, "BoxColor3", r.boxColor3);
                kvInt(sb, "ArrowColor", r.arrowColor);
                kvInt(sb, "TargetLineTolerance", r.targetLineTolerance);
                kvInt(sb, "BoxColorTolerance", r.boxColorTolerance);
                kvInt(sb, "ArrowTolerance", r.arrowTolerance);
                kvInt(sb, "DetectionFps", r.detectionFps);
                kvBool(sb, "AdaptiveDimming", r.adaptiveDimming);
                kvBool(sb, "SkipShake", r.skipShake);
                kvBool(sb, "UseContrastFallback", r.useContrastFallback);
                kvBool(sb, "IsUserCreated", r.isUserCreated);
                sb.append('}');
            }
        }
        sb.append(']');
        return sb.toString();
    }

    public static List<RodProfile> deserializeUserRodsJson(String json) {
        List<RodProfile> out = new ArrayList<>();
        if (json == null || json.trim().isEmpty()) return out;
        Object parsed = new MiniJsonParser(json).parseValue();
        if (!(parsed instanceof List<?>)) return out;
        for (Object item : (List<?>) parsed) {
            if (!(item instanceof Map<?, ?>)) continue;
            RodProfile p = profileFromMap((Map<?, ?>) item);
            if (p != null) out.add(p);
        }
        return out;
    }

    private static void kvStr(StringBuilder sb, String k, String v, boolean first) {
        if (!first) sb.append(',');
        sb.append('"').append(k).append("\":");
        appendEscapedString(sb, v == null ? "" : v);
    }

    private static void kvInt(StringBuilder sb, String k, int v) {
        sb.append(",\"").append(k).append("\":").append(v);
    }

    private static void kvNum(StringBuilder sb, String k, double v) {
        sb.append(",\"").append(k).append("\":").append(Double.isFinite(v) ? v : 0.0);
    }

    private static void kvBool(StringBuilder sb, String k, boolean v) {
        sb.append(",\"").append(k).append("\":").append(v ? "true" : "false");
    }

    private static void appendEscapedString(StringBuilder sb, String s) {
        sb.append('"');
        for (int i = 0; i < s.length(); i++) {
            char ch = s.charAt(i);
            switch (ch) {
                case '"': sb.append("\\\""); break;
                case '\\': sb.append("\\\\"); break;
                case '\b': sb.append("\\b"); break;
                case '\f': sb.append("\\f"); break;
                case '\n': sb.append("\\n"); break;
                case '\r': sb.append("\\r"); break;
                case '\t': sb.append("\\t"); break;
                default:
                    if (ch < 0x20) sb.append(String.format(Locale.US, "\\u%04x", (int) ch));
                    else sb.append(ch);
            }
        }
        sb.append('"');
    }

    private static String str(Object o, String fallback) {
        return o instanceof String ? (String) o : fallback;
    }

    private static boolean bool(Object o, boolean fallback) {
        return o instanceof Boolean ? (Boolean) o : fallback;
    }

    private static int intVal(Object o, int fallback) {
        if (o instanceof Number) return ((Number) o).intValue();
        return fallback;
    }

    private static double dbl(Object o, double fallback) {
        if (o instanceof Number) return ((Number) o).doubleValue();
        return fallback;
    }

    /**
     * Minimal RFC-8259 recursive-descent JSON parser (objects, arrays, strings with Unicode escapes, numbers, booleans, null).
     */
    static final class MiniJsonParser {
        private final String s;
        private int pos;

        MiniJsonParser(String s) {
            this.s = s == null ? "" : s;
            this.pos = 0;
        }

        Object parseValue() {
            skipWs();
            if (pos >= s.length()) return null;
            char ch = s.charAt(pos);
            if (ch == '{') return parseObject();
            if (ch == '[') return parseArray();
            if (ch == '"') return parseString();
            if (ch == 't' && s.startsWith("true", pos)) { pos += 4; return Boolean.TRUE; }
            if (ch == 'f' && s.startsWith("false", pos)) { pos += 5; return Boolean.FALSE; }
            if (ch == 'n' && s.startsWith("null", pos)) { pos += 4; return null; }
            if (ch == '-' || (ch >= '0' && ch <= '9')) return parseNumber();
            return null;
        }

        private Map<String, Object> parseObject() {
            Map<String, Object> map = new LinkedHashMap<>();
            pos++; // '{'
            skipWs();
            if (pos < s.length() && s.charAt(pos) == '}') { pos++; return map; }
            while (pos < s.length()) {
                skipWs();
                if (pos >= s.length() || s.charAt(pos) != '"') break;
                String key = parseString();
                skipWs();
                if (pos >= s.length() || s.charAt(pos) != ':') break;
                pos++; // ':'
                Object val = parseValue();
                map.put(key, val);
                skipWs();
                if (pos < s.length() && s.charAt(pos) == ',') { pos++; continue; }
                if (pos < s.length() && s.charAt(pos) == '}') { pos++; break; }
                break;
            }
            return map;
        }

        private List<Object> parseArray() {
            List<Object> list = new ArrayList<>();
            pos++; // '['
            skipWs();
            if (pos < s.length() && s.charAt(pos) == ']') { pos++; return list; }
            while (pos < s.length()) {
                list.add(parseValue());
                skipWs();
                if (pos < s.length() && s.charAt(pos) == ',') { pos++; continue; }
                if (pos < s.length() && s.charAt(pos) == ']') { pos++; break; }
                break;
            }
            return list;
        }

        private String parseString() {
            pos++; // '"'
            StringBuilder sb = new StringBuilder();
            while (pos < s.length()) {
                char ch = s.charAt(pos++);
                if (ch == '"') return sb.toString();
                if (ch == '\\' && pos < s.length()) {
                    char esc = s.charAt(pos++);
                    switch (esc) {
                        case '"': sb.append('"'); break;
                        case '\\': sb.append('\\'); break;
                        case '/': sb.append('/'); break;
                        case 'b': sb.append('\b'); break;
                        case 'f': sb.append('\f'); break;
                        case 'n': sb.append('\n'); break;
                        case 'r': sb.append('\r'); break;
                        case 't': sb.append('\t'); break;
                        case 'u':
                            if (pos + 4 <= s.length()) {
                                try {
                                    int cp = Integer.parseInt(s.substring(pos, pos + 4), 16);
                                    sb.append((char) cp);
                                } catch (NumberFormatException ignored) {}
                                pos += 4;
                            }
                            break;
                        default:
                            sb.append(esc);
                    }
                } else {
                    sb.append(ch);
                }
            }
            return sb.toString();
        }

        private Number parseNumber() {
            int start = pos;
            if (s.charAt(pos) == '-') pos++;
            while (pos < s.length() && s.charAt(pos) >= '0' && s.charAt(pos) <= '9') pos++;
            boolean isFloat = false;
            if (pos < s.length() && s.charAt(pos) == '.') {
                isFloat = true;
                pos++;
                while (pos < s.length() && s.charAt(pos) >= '0' && s.charAt(pos) <= '9') pos++;
            }
            if (pos < s.length() && (s.charAt(pos) == 'e' || s.charAt(pos) == 'E')) {
                isFloat = true;
                pos++;
                if (pos < s.length() && (s.charAt(pos) == '+' || s.charAt(pos) == '-')) pos++;
                while (pos < s.length() && s.charAt(pos) >= '0' && s.charAt(pos) <= '9') pos++;
            }
            String token = s.substring(start, pos);
            try {
                if (isFloat) return Double.parseDouble(token);
                long lv = Long.parseLong(token);
                if (lv >= Integer.MIN_VALUE && lv <= Integer.MAX_VALUE) return (int) lv;
                return lv;
            } catch (NumberFormatException ex) {
                return 0;
            }
        }

        private void skipWs() {
            while (pos < s.length()) {
                char c = s.charAt(pos);
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                else break;
            }
        }
    }
}
