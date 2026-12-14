using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace FischMacro
{
    public sealed class RodOcrResult
    {
        public bool Available { get; set; }
        public string StatusMessage { get; set; }
        public List<string> RawLines { get; set; }
        public RodMatchResult BestMatch { get; set; }

        public RodOcrResult()
        {
            RawLines = new List<string>();
        }
    }

    /// <summary>
    /// Built-in Windows 10/11 WinRT OCR detector (zero external installs!) to read equipped Fisch rod names
    /// from the Roblox hotbar/screen or from a pasted screenshot.
    /// </summary>
    public static class RodOcrDetector
    {
        private static readonly object EngineLock = new object();
        private static OcrEngine _cachedEngine;

        public static string GetAvailableLanguageTag()
        {
            var eng = GetEngine();
            return eng != null ? eng.RecognizerLanguage.LanguageTag : null;
        }

        private static OcrEngine GetEngine()
        {
            lock (EngineLock)
            {
                if (_cachedEngine != null) return _cachedEngine;
                try
                {
                    Windows.Globalization.Language engExact = null;
                    Windows.Globalization.Language engAny = null;
                    foreach (var lang in OcrEngine.AvailableRecognizerLanguages)
                    {
                        string tag = lang.LanguageTag ?? "";
                        if (string.Equals(tag, "en-US", StringComparison.OrdinalIgnoreCase))
                        {
                            engExact = lang;
                            break;
                        }
                        if (engAny == null && tag.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
                            engAny = lang;
                    }
                    if (engExact != null) _cachedEngine = OcrEngine.TryCreateFromLanguage(engExact);
                    if (_cachedEngine == null && engAny != null) _cachedEngine = OcrEngine.TryCreateFromLanguage(engAny);
                    if (_cachedEngine == null) _cachedEngine = OcrEngine.TryCreateFromUserProfileLanguages();
                }
                catch { }
                return _cachedEngine;
            }
        }

        /// <summary>
        /// Captures the bottom hotbar strip (where Roblox displays equipped Rod name) on the primary screen
        /// or a specific window rect and runs WinRT OCR to auto-detect the Fishing Rod!
        /// </summary>
        public static async Task<RodOcrResult> DetectRodFromScreenAsync(IReadOnlyList<RodProfile> catalog, IntPtr targetHwnd)
        {
            int left = 0, top = 0, width, height;
            NativeMethods.GetPrimaryScreenSize(out width, out height);

            if (targetHwnd != IntPtr.Zero)
            {
                NativeMethods.RECT r;
                if (NativeMethods.GetWindowRect(targetHwnd, out r) && (r.Right - r.Left) >= 300 && (r.Bottom - r.Top) >= 200)
                {
                    left = r.Left;
                    top = r.Top;
                    width = r.Right - r.Left;
                    height = r.Bottom - r.Top;
                }
            }

            // Bottom 24% centered 75% covers Roblox Fisch hotbar + equipped tool tooltip
            int cropX = left + (int)(width * 0.12);
            int cropY = top + (int)(height * 0.74);
            int cropW = Math.Max(200, (int)(width * 0.76));
            int cropH = Math.Max(80, (int)(height * 0.25));

            using (var bmp = NativeMethods.CaptureScreenRegion(cropX, cropY, cropW, cropH))
            {
                if (bmp == null)
                {
                    return new RodOcrResult
                    {
                        Available = GetEngine() != null,
                        StatusMessage = "Failed to capture hotbar screen region."
                    };
                }
                return await DetectRodFromBitmapAsync(bmp, catalog).ConfigureAwait(false);
            }
        }

        public static async Task<RodOcrResult> DetectRodFromBitmapAsync(Bitmap source, IReadOnlyList<RodProfile> catalog)
        {
            var result = new RodOcrResult();
            var engine = GetEngine();
            result.Available = engine != null;
            if (engine == null)
            {
                result.StatusMessage = "Windows OCR is unavailable (make sure an English language pack is installed in Windows).";
                return result;
            }
            if (source == null)
            {
                result.StatusMessage = "Empty image.";
                return result;
            }

            try
            {
                var allLines = new List<string>();
                // Pass 1: Upscaled 2x normal image (best for crisp white-on-dark Roblox hotbar text)
                using (var up = UpscaleBitmap(source, 2.0))
                {
                    var lines1 = await RunOcrPassAsync(engine, up).ConfigureAwait(false);
                    allLines.AddRange(lines1);
                }

                // Pass 2: Inverted high-contrast grayscale if Pass 1 found no match (helps colored/glowing rod names!)
                var match = RodCatalog.MatchFromOcrLines(allLines, catalog);
                if (match == null || match.Score < 0.85)
                {
                    using (var inv = CreateInvertedGrayscaleUpscaled(source, 2.0))
                    {
                        var lines2 = await RunOcrPassAsync(engine, inv).ConfigureAwait(false);
                        allLines.AddRange(lines2);
                    }
                    match = RodCatalog.MatchFromOcrLines(allLines, catalog);
                }

                result.RawLines = DedupeLines(allLines);
                result.BestMatch = match;
                result.StatusMessage = match != null
                    ? (match.MappedToDefaultUi
                        ? string.Format("OCR: '{0}' detected -> using Default UI ({1:0}%)", match.DetectedRodName, match.Score * 100.0)
                        : string.Format("OCR matched Custom UI: {0} ({1:0}% confidence)", match.Rod.Name, match.Score * 100.0))
                    : (result.RawLines.Count > 0
                        ? "Text read (" + string.Join(" | ", result.RawLines.GetRange(0, Math.Min(3, result.RawLines.Count))) + ") — no matching Fisch rod found."
                        : "No rod name text detected in the hotbar area.");
            }
            catch (Exception ex)
            {
                result.StatusMessage = "OCR error: " + ex.Message;
            }

            return result;
        }

        public static async Task<string> ReadCatchBannerAsync(Bitmap source)
        {
            // The capture belongs to this request even if fishing resumes before OCR finishes.
            using (source)
            {
                try
                {
                    var engine = GetEngine();
                    if (engine == null) return null;
                    var allLines = new List<string>();
                    using (var image = UpscaleBitmap(source, 1.75))
                    {
                        var lines1 = await RunOcrPassAsync(engine, image).ConfigureAwait(false);
                        allLines.AddRange(lines1);
                    }
                    string text1 = string.Join(" ", allLines);
                    bool completeOutcome = FishingStats.IsFailure(text1) || FishingStats.IsCatch(text1);
                    // Pass 2: high-contrast inverted grayscale catches glowing gold/white text over bright cosmic particles!
                    if (!completeOutcome)
                    {
                        using (var inv = CreateInvertedGrayscaleUpscaled(source, 1.75))
                        {
                            var lines2 = await RunOcrPassAsync(engine, inv).ConfigureAwait(false);
                            allLines.AddRange(lines2);
                        }
                    }
                    string combined = string.Join(" ", DedupeLines(allLines));
                    if (FishingStats.IsCatch(combined) || FishingStats.IsFailure(combined))
                        return combined.ToLowerInvariant();
                }
                catch { } // Visual tracking still works when OCR is unavailable.
                return null;
            }
        }

        private static async Task<List<string>> RunOcrPassAsync(OcrEngine engine, Bitmap bmp)
        {
            var lines = new List<string>();
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                ms.Position = 0;
                using (var ras = new InMemoryRandomAccessStream())
                {
                    using (var outStream = ras.GetOutputStreamAt(0))
                    using (var dw = new DataWriter(outStream))
                    {
                        dw.WriteBytes(ms.ToArray());
                        await AsTask(dw.StoreAsync()).ConfigureAwait(false);
                        await AsTask(dw.FlushAsync()).ConfigureAwait(false);
                        dw.DetachStream();
                    }
                    ras.Seek(0);
                    var decoder = await AsTask(BitmapDecoder.CreateAsync(ras)).ConfigureAwait(false);
                    using (var sbmp = await AsTask(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)).ConfigureAwait(false))
                    {
                        var ocrRes = await AsTask(engine.RecognizeAsync(sbmp)).ConfigureAwait(false);
                        if (ocrRes != null && ocrRes.Lines != null)
                        {
                            foreach (var line in ocrRes.Lines)
                            {
                                string txt = (line.Text ?? "").Trim();
                                if (txt.Length > 0) lines.Add(txt);
                            }
                        }
                    }
                }
            }
            return lines;
        }

        private static Bitmap UpscaleBitmap(Bitmap src, double factor)
        {
            int nw = Math.Min(2600, Math.Max(src.Width, (int)Math.Round(src.Width * factor)));
            int nh = Math.Min(1200, Math.Max(src.Height, (int)Math.Round(src.Height * factor)));
            var dst = new Bitmap(nw, nh, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(src, 0, 0, nw, nh);
            }
            return dst;
        }

        private static Bitmap CreateInvertedGrayscaleUpscaled(Bitmap src, double factor)
        {
            using (var up = UpscaleBitmap(src, factor))
            {
                var cm = new ColorMatrix(new[]
                {
                    new[] { -0.45f, -0.45f, -0.45f, 0f, 0f },
                    new[] { -0.45f, -0.45f, -0.45f, 0f, 0f },
                    new[] { -0.45f, -0.45f, -0.45f, 0f, 0f },
                    new[] {  0f,     0f,     0f,    1f, 0f },
                    new[] {  1.15f,  1.15f,  1.15f, 0f, 1f }
                });
                var dst = new Bitmap(up.Width, up.Height, PixelFormat.Format24bppRgb);
                using (var g = Graphics.FromImage(dst))
                using (var attrs = new ImageAttributes())
                {
                    attrs.SetColorMatrix(cm);
                    g.DrawImage(up, new Rectangle(0, 0, dst.Width, dst.Height), 0, 0, up.Width, up.Height, GraphicsUnit.Pixel, attrs);
                }
                return dst;
            }
        }

        private static List<string> DedupeLines(List<string> raw)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var outList = new List<string>();
            foreach (var s in raw)
            {
                if (seen.Add(s)) outList.Add(s);
            }
            return outList;
        }

        private static Task<T> AsTask<T>(IAsyncOperation<T> op)
        {
            var tcs = new TaskCompletionSource<T>();
            op.Completed = (info, status) =>
            {
                if (status == AsyncStatus.Completed) tcs.TrySetResult(info.GetResults());
                else if (status == AsyncStatus.Canceled) tcs.TrySetCanceled();
                else tcs.TrySetException(info.ErrorCode ?? new Exception("WinRT async operation failed."));
            };
            return tcs.Task;
        }
    }
}
