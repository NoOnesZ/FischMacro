using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace FischMacro
{
    public sealed class RodProfile
    {
        public const string DefaultUiName = "Default UI";

        public string Name { get; set; }
        public string Category { get; set; } // "Default", "Custom UI Rod", "Custom UI Skin", "Standard Rod", "User Custom"
        public double ControlStat { get; set; } // Internal fallback width estimate only (hidden in UI)
        public bool HasCustomUi { get; set; }
        public bool HasWikiColors { get; set; }
        public string Description { get; set; }

        public int TrackColor { get; set; }
        public int TargetLineColor { get; set; }
        public int ArrowColor { get; set; } // 0 = unused
        public int BoxColor1 { get; set; }
        public int BoxColor2 { get; set; } // 0 = unused
        public int BoxColor3 { get; set; } // 0 = unused

        public int TargetLineTolerance { get; set; }
        public int ArrowTolerance { get; set; }
        public int BoxColorTolerance { get; set; }
        public bool UseContrastFallback { get; set; }
        public bool AdaptiveDimming { get; set; }
        public bool SkipShake { get; set; }

        // Per-rod Detection Speed (FPS, 0 = use global TargetFps)
        public int DetectionFps { get; set; }
        public bool IsUserCreated { get; set; }

        public double ControlWidthPercent
        {
            get
            {
                double pct = (0.30 + ControlStat) * 100.0;
                if (pct < 8.0) pct = 8.0;
                if (pct > 100.0) pct = 100.0;
                return Math.Round(pct, 1);
            }
        }

        public RodProfile Clone()
        {
            return (RodProfile)MemberwiseClone();
        }

        public static string ToHex(int rgb)
        {
            return ToHex(rgb, true);
        }

        public static string ToHex(int rgb, bool allowNone)
        {
            if (allowNone && rgb <= 0) return "None";
            return string.Format(CultureInfo.InvariantCulture, "#{0:X6}", rgb & 0xFFFFFF);
        }

        public static int ParseHex(string hex, int fallback)
        {
            if (string.IsNullOrWhiteSpace(hex)) return fallback;
            string s = hex.Trim();
            if (string.Equals(s, "none", StringComparison.OrdinalIgnoreCase)) return 0;
            if (s.StartsWith("#")) s = s.Substring(1);
            else if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int val;
            if (int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val))
                return val & 0xFFFFFF;
            return fallback;
        }

        public static void SplitRgb(int rgb, out byte r, out byte g, out byte b)
        {
            r = (byte)((rgb >> 16) & 0xFF);
            g = (byte)((rgb >> 8) & 0xFF);
            b = (byte)(rgb & 0xFF);
        }

        public static double ColorDistance(int rgbA, int rgbB)
        {
            byte r1, g1, b1, r2, g2, b2;
            SplitRgb(rgbA, out r1, out g1, out b1);
            SplitRgb(rgbB, out r2, out g2, out b2);
            int dr = r1 - r2;
            int dg = g1 - g2;
            int db = b1 - b2;
            return Math.Sqrt(dr * dr + dg * dg + db * db);
        }
    }

    public sealed class RodMatchResult
    {
        public RodProfile Rod { get; set; }
        public string DetectedRodName { get; set; }
        public bool MappedToDefaultUi { get; set; }
        public double Score { get; set; }
    }

    public static class RodCatalog
    {
        public static RodProfile CreateDefaultUiProfile()
        {
            return new RodProfile
            {
                Name = RodProfile.DefaultUiName,
                Category = "Default",
                ControlStat = 0.0,
                HasCustomUi = false,
                HasWikiColors = true,
                Description = "Standard fishing bar profile for all rods without a Custom UI in Fisch (white/gray slider bar with dark slate target line).",
                TrackColor = 0x26282E,
                TargetLineColor = 0x434B5B,
                ArrowColor = 0x848587,
                BoxColor1 = 0xF1F1F1,
                BoxColor2 = 0xFFFFFF,
                BoxColor3 = 0,
                TargetLineTolerance = 10,
                ArrowTolerance = 6,
                BoxColorTolerance = 8,
                UseContrastFallback = false,
                AdaptiveDimming = true,
                SkipShake = false,
                DetectionFps = 60
            };
        }

        /// <summary>
        /// Builds the clean UI catalog:
        ///  - 1 single "Default UI" entry (covers all non-Custom UI rods)
        ///  - All Custom UI Rods & Skins from Fischipedia
        ///  - Any user-created or user-customized overrides
        /// </summary>
        public static List<RodProfile> BuildMergedCatalog(IEnumerable<RodProfile> userCustomRods)
        {
            var list = new List<RodProfile>();
            var byName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            var def = CreateDefaultUiProfile();
            byName[def.Name] = 0;
            list.Add(def);

            foreach (var builtIn in RodCatalogData.GetBuiltInProfiles())
            {
                if (builtIn == null || !builtIn.HasCustomUi) continue;
                var copy = builtIn.Clone();
                if (copy.DetectionFps <= 0) copy.DetectionFps = 60;
                byName[copy.Name] = list.Count;
                list.Add(copy);
            }

            if (userCustomRods != null)
            {
                foreach (var u in userCustomRods)
                {
                    if (u == null || string.IsNullOrWhiteSpace(u.Name)) continue;
                    var copy = u.Clone();
                    if (copy.DetectionFps <= 0) copy.DetectionFps = 60;
                    // Migrate legacy "Default (Standard Bar)" overrides cleanly to "Default UI"
                    if (string.Equals(copy.Name, "Default (Standard Bar)", StringComparison.OrdinalIgnoreCase))
                        copy.Name = RodProfile.DefaultUiName;

                    int existingIdx;
                    if (byName.TryGetValue(copy.Name, out existingIdx))
                    {
                        list[existingIdx] = copy;
                    }
                    else
                    {
                        byName[copy.Name] = list.Count;
                        list.Add(copy);
                    }
                }
            }

            return list;
        }

        public static RodProfile GetBuiltInDefaultByName(string rodName)
        {
            if (string.IsNullOrWhiteSpace(rodName) ||
                string.Equals(rodName, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rodName, "Default (Standard Bar)", StringComparison.OrdinalIgnoreCase))
            {
                return CreateDefaultUiProfile();
            }
            foreach (var builtIn in RodCatalogData.GetBuiltInProfiles())
            {
                if (string.Equals(builtIn.Name, rodName, StringComparison.OrdinalIgnoreCase))
                {
                    var copy = builtIn.Clone();
                    if (copy.DetectionFps <= 0) copy.DetectionFps = 60;
                    return copy;
                }
            }
            return CreateDefaultUiProfile();
        }

        /// <summary>
        /// Fuzzy-matches OCR lines against ALL 295+ Fisch rods & skins.
        /// If a standard rod (without Custom UI) is detected, automatically maps it to "Default UI"!
        /// </summary>
        public static RodMatchResult MatchFromOcrLines(IEnumerable<string> ocrLines, IReadOnlyList<RodProfile> uiCatalog)
        {
            if (ocrLines == null) return null;

            var normalizedLines = new List<string>();
            foreach (var raw in ocrLines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string norm = NormalizeForOcr(raw);
                if (norm.Length >= 3) normalizedLines.Add(norm);
            }
            if (normalizedLines.Count == 0) return null;

            string joined = string.Join(" ", normalizedLines);
            string paddedJoined = " " + joined + " ";

            // Search pool = full 295 built-in rods + any extra user custom rods
            var searchPool = new List<RodProfile>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (uiCatalog != null)
            {
                foreach (var r in uiCatalog)
                {
                    if (r == null || string.IsNullOrWhiteSpace(r.Name)) continue;
                    if (seenNames.Add(r.Name)) searchPool.Add(r);
                }
            }
            foreach (var b in RodCatalogData.GetBuiltInProfiles())
            {
                if (b == null || string.IsNullOrWhiteSpace(b.Name)) continue;
                if (seenNames.Add(b.Name)) searchPool.Add(b);
            }

            RodProfile bestRaw = null;
            double bestScore = 0.0;

            foreach (var rod in searchPool)
            {
                if (rod.Name.StartsWith("Default", StringComparison.OrdinalIgnoreCase)) continue;

                string rodNorm = NormalizeForOcr(rod.Name);
                if (rodNorm.Length < 3) continue;

                // Word-boundary check prevents short names like "dred" from falsely matching inside "hundred"
                string paddedRod = " " + rodNorm + " ";
                if (paddedJoined.IndexOf(paddedRod, StringComparison.Ordinal) >= 0)
                {
                    double score = 0.95 + Math.Min(0.05, rodNorm.Length * 0.002);
                    if (bestRaw == null || score > bestScore)
                    {
                        bestRaw = rod;
                        bestScore = score;
                    }
                    continue;
                }

                // Short single-word names <= 4 chars (e.g. "Part", "D.R.E.D.") require exact word match above
                // so ordinary words like "parts", "party", "dried", "red" never false-match!
                if (rodNorm.Length <= 4 && rodNorm.IndexOf(' ') < 0) continue;

                foreach (var line in normalizedLines)
                {
                    double sim = Similarity(line, rodNorm);
                    if (sim >= 0.72 && (bestRaw == null || sim > bestScore))
                    {
                        bestRaw = rod;
                        bestScore = sim;
                    }

                    string[] lineWords = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    string[] rodWords = rodNorm.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lineWords.Length > rodWords.Length && rodWords.Length >= 1)
                    {
                        for (int i = 0; i <= lineWords.Length - rodWords.Length; i++)
                        {
                            string window = string.Join(" ", lineWords, i, rodWords.Length);
                            double wsim = Similarity(window, rodNorm);
                            if (wsim >= 0.76 && (bestRaw == null || wsim > bestScore))
                            {
                                bestRaw = rod;
                                bestScore = wsim;
                            }
                        }
                    }
                }
            }

            if (bestRaw == null) return null;

            // If rod does NOT have a Custom UI (and isn't user-created), resolve to "Default UI"!
            RodProfile defaultProfile = (uiCatalog != null
                ? uiCatalog.FirstOrDefault(r => string.Equals(r.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase))
                : null) ?? CreateDefaultUiProfile();

            bool mapToDefault = !bestRaw.HasCustomUi && !bestRaw.IsUserCreated;
            RodProfile resolved = mapToDefault
                ? defaultProfile
                : ((uiCatalog != null
                    ? uiCatalog.FirstOrDefault(r => string.Equals(r.Name, bestRaw.Name, StringComparison.OrdinalIgnoreCase))
                    : null) ?? bestRaw);

            return new RodMatchResult
            {
                Rod = resolved.Clone(),
                DetectedRodName = bestRaw.Name,
                MappedToDefaultUi = mapToDefault,
                Score = bestScore
            };
        }

        /// <summary>
        /// Matches an extracted bar color signature (track + box1 + targetLine) against Default UI + Custom UI rods.
        /// </summary>
        public static RodMatchResult MatchByBarColors(int trackColor, int box1Color, int targetLineColor, IReadOnlyList<RodProfile> catalog)
        {
            if (catalog == null || catalog.Count == 0) return null;

            RodProfile bestRod = null;
            double bestDist = double.MaxValue;

            foreach (var rod in catalog)
            {
                if (rod == null) continue;
                if (!rod.HasWikiColors && !rod.IsUserCreated && !string.Equals(rod.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase)) continue;

                double dTrack = RodProfile.ColorDistance(trackColor, rod.TrackColor);
                double dBox = RodProfile.ColorDistance(box1Color, rod.BoxColor1);
                if (rod.BoxColor2 > 0)
                    dBox = Math.Min(dBox, RodProfile.ColorDistance(box1Color, rod.BoxColor2));
                if (rod.BoxColor3 > 0)
                    dBox = Math.Min(dBox, RodProfile.ColorDistance(box1Color, rod.BoxColor3));
                double dTarget = RodProfile.ColorDistance(targetLineColor, rod.TargetLineColor);

                double total = dBox * 0.48 + dTarget * 0.34 + dTrack * 0.18;
                if (total < bestDist)
                {
                    bestDist = total;
                    bestRod = rod;
                }
            }

            if (bestRod == null || bestDist > 95.0) return null;
            double score = Math.Max(0.0, Math.Min(1.0, 1.0 - (bestDist / 160.0)));
            return new RodMatchResult
            {
                Rod = bestRod,
                DetectedRodName = bestRod.Name,
                MappedToDefaultUi = string.Equals(bestRod.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase),
                Score = score
            };
        }

        public static string NormalizeForOcr(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            var chars = new char[input.Length];
            int len = 0;
            bool lastSpace = true;
            for (int i = 0; i < input.Length; i++)
            {
                char c = char.ToLowerInvariant(input[i]);
                if (c == '0') c = 'o';
                else if (c == '1' || c == '|') c = 'l';
                if ((c >= 'a' && c <= 'z') || (c >= '2' && c <= '9'))
                {
                    chars[len++] = c;
                    lastSpace = false;
                }
                else if (c == ' ' || c == '-' || c == '_' || c == '\'')
                {
                    if (!lastSpace && c != '\'')
                    {
                        chars[len++] = ' ';
                        lastSpace = true;
                    }
                }
            }
            return new string(chars, 0, len).Trim();
        }

        private static double Similarity(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.Ordinal)) return 1.0;
            int maxLen = Math.Max(a.Length, b.Length);
            if (maxLen == 0) return 1.0;
            int dist = Levenshtein(a, b);
            return 1.0 - ((double)dist / maxLen);
        }

        private static int Levenshtein(string a, string b)
        {
            int n = a.Length, m = b.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            var prev = new int[m + 1];
            var curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    curr[j] = Math.Min(Math.Min(del, ins), sub);
                }
                var tmp = prev; prev = curr; curr = tmp;
            }
            return prev[m];
        }

        /// <summary>
        /// Exports the built-in rod catalog (Default UI + 80+ Custom UIs + standard rod names)
        /// into a portable, line-formatted JSON schema shared with companion/mobile builds.
        /// </summary>
        public static string ExportCatalogJson(string outputPath = null)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            var profiles = BuildMergedCatalog(null);
            var stdNames = RodCatalogData.GetStandardRodNames();

            var sb = new StringBuilder(32768);
            sb.AppendLine("{");
            sb.AppendLine("  \"schemaVersion\": 1,");
            sb.AppendLine("  \"appVersion\": " + ser.Serialize(MacroConfig.AppVersion) + ",");
            sb.AppendLine("  \"generatedFrom\": \"src/RodCatalogData.cs\",");
            sb.AppendLine("  \"standardRodNames\": " + ser.Serialize(stdNames) + ",");
            sb.AppendLine("  \"profiles\": [");
            for (int i = 0; i < profiles.Count; i++)
            {
                var r = profiles[i];
                var dto = new Dictionary<string, object>
                {
                    { "Name", r.Name },
                    { "Category", r.Category },
                    { "ControlStat", r.ControlStat },
                    { "HasCustomUi", r.HasCustomUi },
                    { "HasWikiColors", r.HasWikiColors },
                    { "Description", r.Description ?? "" },
                    { "TrackColor", r.TrackColor },
                    { "TrackHex", RodProfile.ToHex(r.TrackColor, false) },
                    { "TargetLineColor", r.TargetLineColor },
                    { "TargetLineHex", RodProfile.ToHex(r.TargetLineColor, false) },
                    { "BoxColor1", r.BoxColor1 },
                    { "BoxColor1Hex", RodProfile.ToHex(r.BoxColor1, false) },
                    { "BoxColor2", r.BoxColor2 },
                    { "BoxColor2Hex", RodProfile.ToHex(r.BoxColor2, true) },
                    { "BoxColor3", r.BoxColor3 },
                    { "BoxColor3Hex", RodProfile.ToHex(r.BoxColor3, true) },
                    { "ArrowColor", r.ArrowColor },
                    { "TargetLineTolerance", r.TargetLineTolerance },
                    { "BoxColorTolerance", r.BoxColorTolerance },
                    { "ArrowTolerance", r.ArrowTolerance },
                    { "DetectionFps", r.DetectionFps },
                    { "AdaptiveDimming", r.AdaptiveDimming },
                    { "SkipShake", r.SkipShake },
                    { "UseContrastFallback", r.UseContrastFallback }
                };
                sb.Append("    ");
                sb.Append(ser.Serialize(dto));
                sb.AppendLine(i + 1 < profiles.Count ? "," : "");
            }
            sb.AppendLine("  ]");
            sb.AppendLine("}");

            string json = sb.ToString();
            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                string dir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(outputPath, json, new UTF8Encoding(false));
            }
            return json;
        }
    }
}
