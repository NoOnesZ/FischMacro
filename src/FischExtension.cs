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
        private IDisposable _focusLease;
        private System.Windows.Threading.DispatcherTimer _bgHotkeyTimer;
        private bool _prevBgStartDown;
        private bool _prevBgEmergDown;
        private readonly object _lock = new object();
        private volatile bool _disposed;

        public string Id { get { return "fisch-macro"; } }
        public string DisplayName { get { return "Fisch Macro"; } }
        public string Version { get { return MacroConfig.AppVersion; } }
        public bool HasActiveBackgroundWork
        {
            get
            {
                var eng = _engine;
                return eng != null && eng.IsRunning;
            }
        }

        public void Initialize(IRoMultiHost host)
        {
            _host = host;
            string dataDir = (host != null && !string.IsNullOrWhiteSpace(host.ExtensionDataDir)) ? host.ExtensionDataDir : ".";
            _configPath = Path.Combine(dataDir, "fischmacro-config.json");
            string notice;
            var cfg = MacroConfig.Load(_configPath, out notice);
            _engine = new MacroEngine(cfg, ResolveMainRobloxHwnd) { StartupNotice = notice };
            _engine.LogMessage += OnEngineLogWithoutView;
            _engine.RunningStateChanged += OnEngineRunningStateChanged;
            _engine.AreasAutoUpdated += OnEngineAreasAutoUpdated;

            if (_host != null)
            {
                _host.ThemeChanged += OnHostThemeChanged;
                string ocrTag = "unavailable";
                try { ocrTag = RodOcrDetector.GetAvailableLanguageTag() ?? "unavailable"; } catch { }
                _host.Log("INFO", "Fisch Macro v" + Version + " ready (OCR: " + ocrTag + ").");
                if (notice != null) _host.Log("WARN", notice);
            }

            // Lightweight background hotkey poller so Start/Stop & Emergency Stop work in RoMulti
            // even before the user opens the Extensions -> Fisch Macro tab!
            try
            {
                var disp = Application.Current != null ? Application.Current.Dispatcher : null;
                if (disp != null && !disp.HasShutdownStarted)
                {
                    disp.BeginInvoke(new Action(() =>
                    {
                        if (_disposed) return;
                        _bgHotkeyTimer = new System.Windows.Threading.DispatcherTimer
                        {
                            Interval = TimeSpan.FromMilliseconds(50)
                        };
                        _bgHotkeyTimer.Tick += OnBackgroundHotkeyTick;
                        _bgHotkeyTimer.Start();
                    }));
                }
            }
            catch { }
        }

        private void OnBackgroundHotkeyTick(object sender, EventArgs e)
        {
            if (_disposed) return;
            MacroEngine eng;
            FischMacroView v;
            lock (_lock)
            {
                eng = _engine;
                v = _view;
            }
            // Once the view is created, FischMacroView handles all hotkeys directly
            if (eng == null || v != null) return;
            var cfg = eng.GetConfigSnapshot();
            bool modsDown = ((NativeMethods.GetAsyncKeyState(0x10) & 0x8000) != 0)
                || ((NativeMethods.GetAsyncKeyState(0x11) & 0x8000) != 0)
                || ((NativeMethods.GetAsyncKeyState(0x12) & 0x8000) != 0);

            ushort startVk = NativeMethods.CharToVk(cfg.StartStopKey);
            ushort emergVk = NativeMethods.CharToVk(cfg.EmergencyStopKey);
            bool startDown = !modsDown && startVk != 0 && (NativeMethods.GetAsyncKeyState(startVk) & 0x8000) != 0;
            bool emergDown = emergVk != 0 && (NativeMethods.GetAsyncKeyState(emergVk) & 0x8000) != 0;

            if (emergDown && !_prevBgEmergDown)
            {
                if (eng.IsRunning) eng.Stop();
            }
            else if (startDown && !_prevBgStartDown)
            {
                if (eng.IsRunning) eng.Stop();
                else eng.Start();
            }
            _prevBgStartDown = startDown;
            _prevBgEmergDown = emergDown;
        }

        // The view writes the engine's messages to the RoMulti log. Before it is opened (started with the hotkey), this does.
        private void OnEngineLogWithoutView(string message)
        {
            var host = _host;
            if (_view == null && !_disposed && host != null) host.Log("INFO", message);
        }

        private void OnEngineAreasAutoUpdated(ScreenRect fishArea, ScreenRect shakeArea, bool shakeIncluded)
        {
            FischMacroView v;
            MacroEngine eng;
            lock (_lock)
            {
                if (_disposed) return;
                v = _view;
                eng = _engine;
            }
            // If the user started FischMacro headless via global hotkey before opening the tab, persist immediately here.
            if (v == null && eng != null)
            {
                try { eng.GetConfigSnapshot().Save(_configPath); } catch { }
            }
        }

        private void OnEngineRunningStateChanged(bool running)
        {
            IDisposable toRelease = null;
            lock (_lock)
            {
                if (_disposed || !running)
                {
                    toRelease = _focusLease;
                    _focusLease = null;
                }
                else if (_focusLease == null && _host != null)
                {
                    IDisposable acquired;
                    try
                    {
                        if (_host.TryAcquireFocusLock(Id, "Fisch Macro active", out acquired))
                            _focusLease = acquired;
                    }
                    catch { }
                }
            }
            if (toRelease != null)
            {
                try { toRelease.Dispose(); } catch { }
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
                        msg => { var h = _host; if (h != null) h.Log("INFO", msg); });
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
            IDisposable lease;
            System.Windows.Threading.DispatcherTimer bgTimer;
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                v = _view;
                _view = null;
                eng = _engine;
                _engine = null;
                lease = _focusLease;
                _focusLease = null;
                bgTimer = _bgHotkeyTimer;
                _bgHotkeyTimer = null;
            }
            if (_host != null)
            {
                try { _host.ThemeChanged -= OnHostThemeChanged; } catch { }
            }
            if (eng != null)
            {
                try { eng.RunningStateChanged -= OnEngineRunningStateChanged; } catch { }
                try { eng.AreasAutoUpdated -= OnEngineAreasAutoUpdated; } catch { }
            }
            if (bgTimer != null)
            {
                try
                {
                    if (bgTimer.Dispatcher != null && !bgTimer.Dispatcher.HasShutdownStarted)
                    {
                        if (bgTimer.Dispatcher.CheckAccess()) { bgTimer.Stop(); bgTimer.Tick -= OnBackgroundHotkeyTick; }
                        else bgTimer.Dispatcher.BeginInvoke(new Action(() => { bgTimer.Stop(); bgTimer.Tick -= OnBackgroundHotkeyTick; }));
                    }
                }
                catch { }
            }
            if (v != null)
            {
                try
                {
                    if (v.Dispatcher == null || v.Dispatcher.CheckAccess())
                        v.Dispose();
                    else if (!v.Dispatcher.HasShutdownStarted)
                        v.Dispatcher.Invoke(() => v.Dispose(), System.Windows.Threading.DispatcherPriority.Send, System.Threading.CancellationToken.None, TimeSpan.FromMilliseconds(600));
                    else
                        v.Dispose();
                }
                catch
                {
                    try { v.Dispose(); } catch { }
                }
            }
            if (eng != null) eng.Dispose();
            if (lease != null)
            {
                try { lease.Dispose(); } catch { }
            }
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
                        var activePool = list.Where(i => i != null && i.WindowHandle != IntPtr.Zero && !i.IsDisconnected).ToList();
                        var playablePool = activePool.Where(i => !i.IsAfkSaver).ToList();
                        var pool = playablePool.Count > 0 ? playablePool : activePool;

                        var focused = pool.FirstOrDefault(i => i.WindowHandle == fg);
                        if (focused != null) return focused.WindowHandle;
                        var main = pool.FirstOrDefault(i => i.IsMain) ?? pool.FirstOrDefault();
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
            try
            {
                if (v.Dispatcher == null || v.Dispatcher.HasShutdownStarted) return;
                var mapped = ConvertHostTheme(palette);
                v.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_disposed) v.ApplyTheme(mapped);
                }));
            }
            catch { }
        }

        private static MacroTheme ConvertHostTheme(ExtensionThemePalette p)
        {
            if (p == null) return MacroTheme.CreateDark();
            var baseT = p.IsDark ? MacroTheme.CreateDark() : MacroTheme.CreateLight();
            if (p.BgCanvas != null) baseT.BgCanvas = p.BgCanvas;
            if (p.BgSurface != null) baseT.BgSurface = p.BgSurface;
            if (p.BgElevated != null) baseT.BgElevated = p.BgElevated;
            if (p.BgHover != null) baseT.BgHover = p.BgHover;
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
