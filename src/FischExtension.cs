#if ROMULTI_EXTENSION
using System;
using System.IO;
using System.Linq;
using System.Windows;
using RoMulti.Extensions;

namespace FischMacro
{
    /// <summary>
    /// RoMulti Extension adapter (API v1) so FischMacro can be installed manually as an add-on inside RoMulti!
    /// Shares 100% of the same engine, 295-rod catalog, OCR detector, Color Lab, and WPF UI as standalone FischMacro.exe.
    /// </summary>
    public sealed class FischExtension : IRoMultiExtension
    {
        private IRoMultiHost _host;
        private string _configPath;
        private MacroEngine _engine;
        private FischMacroView _view;
        private readonly object _lock = new object();
        private volatile bool _disposed;

        public string Id { get { return "fisch-macro"; } }
        public string DisplayName { get { return "Fisch Macro"; } }
        public string Version { get { return "1.0.9-center.1"; } }
        public bool HasActiveBackgroundWork { get { return _engine != null && _engine.IsRunning; } }

        public void Initialize(IRoMultiHost host)
        {
            _host = host;
            string dataDir = (host != null && !string.IsNullOrWhiteSpace(host.ExtensionDataDir)) ? host.ExtensionDataDir : ".";
            _configPath = Path.Combine(dataDir, "fischmacro-config.json");
            var cfg = MacroConfig.Load(_configPath);
            _engine = new MacroEngine(cfg, ResolveMainRobloxHwnd);

            if (_host != null)
            {
                _host.ThemeChanged += OnHostThemeChanged;
                string ocrTag = "unavailable";
                try { ocrTag = RodOcrDetector.GetAvailableLanguageTag() ?? "unavailable"; } catch { }
                _host.Log("INFO", "Fisch Macro v" + Version + " ready (OCR: " + ocrTag + ").");
            }
        }

        public UIElement CreateView()
        {
            lock (_lock)
            {
                if (_disposed || _engine == null) return null;
                if (_view == null)
                {
                    var theme = ConvertHostTheme(_host != null ? _host.CurrentTheme : null);
                    _view = new FischMacroView(
                        _engine,
                        _configPath,
                        theme,
                        ResolveMainRobloxHwnd,
                        msg => { if (_host != null) _host.Log("INFO", "[FischMacro] " + msg); });
                }
                return _view;
            }
        }

        public void OnActiveChanged(bool isSelectedInUi)
        {
            // View stays reactive; no extra polling needed when inactive.
        }

        public void Dispose()
        {
            FischMacroView v;
            MacroEngine eng;
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                v = _view;
                _view = null;
                eng = _engine;
                _engine = null;
            }
            if (_host != null)
                _host.ThemeChanged -= OnHostThemeChanged;
            if (v != null)
            {
                try
                {
                    if (v.Dispatcher != null && !v.Dispatcher.HasShutdownStarted)
                        v.Dispatcher.Invoke(() => v.Dispose());
                }
                catch { }
            }
            if (eng != null) eng.Dispose();
        }

        private IntPtr ResolveMainRobloxHwnd()
        {
            if (_host != null)
            {
                try
                {
                    var list = _host.GetInstances();
                    if (list != null && list.Count > 0)
                    {
                        IntPtr fg = NativeMethods.GetForegroundWindow();
                        var focused = list.FirstOrDefault(i => i != null && i.WindowHandle != IntPtr.Zero && i.WindowHandle == fg);
                        if (focused != null) return focused.WindowHandle;
                        var main = list.FirstOrDefault(i => i != null && i.IsMain && i.WindowHandle != IntPtr.Zero)
                                ?? list.FirstOrDefault(i => i != null && i.WindowHandle != IntPtr.Zero);
                        if (main != null) return main.WindowHandle;
                    }
                }
                catch { }
            }
            return IntPtr.Zero;
        }

        private void OnHostThemeChanged(ExtensionThemePalette palette)
        {
            FischMacroView v;
            lock (_lock) v = _disposed ? null : _view;
            if (v == null || palette == null) return;
            var mapped = ConvertHostTheme(palette);
            v.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_disposed) v.ApplyTheme(mapped);
            }));
        }

        private static MacroTheme ConvertHostTheme(ExtensionThemePalette p)
        {
            if (p == null) return MacroTheme.CreateDark();
            var baseT = p.IsDark ? MacroTheme.CreateDark() : MacroTheme.CreateLight();
            if (p.BgCanvas != null) baseT.BgCanvas = p.BgCanvas;
            if (p.BgSurface != null) baseT.BgSurface = p.BgSurface;
            if (p.BgElevated != null) baseT.BgElevated = p.BgElevated;
            if (p.BorderSubtle != null) baseT.BorderSubtle = p.BorderSubtle;
            if (p.TextPrimary != null) baseT.TextPrimary = p.TextPrimary;
            if (p.TextSecondary != null) baseT.TextSecondary = p.TextSecondary;
            if (p.AccentBlue != null) baseT.Accent = p.AccentBlue;
            if (p.AccentBlueBg != null) baseT.AccentBg = p.AccentBlueBg;
            if (p.StatusGreen != null) baseT.Green = p.StatusGreen;
            if (p.StatusGreenBg != null) baseT.GreenBg = p.StatusGreenBg;
            if (p.StatusAmber != null) baseT.Amber = p.StatusAmber;
            if (p.StatusAmberBg != null) baseT.AmberBg = p.StatusAmberBg;
            if (p.StatusRed != null) baseT.Red = p.StatusRed;
            if (p.StatusRedBg != null) baseT.RedBg = p.StatusRedBg;
            return baseT;
        }
    }
}
#endif
