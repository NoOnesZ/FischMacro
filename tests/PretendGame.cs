using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using FischMacro;

/// <summary>
/// A small pretend Fisch at 1280x720 and 30 FPS with its own clock, so minutes of fishing run in seconds.
/// Holding and releasing the mouse casts; later the bar slides in, shakes, and must be kept on the fish.
/// </summary>
internal sealed class PretendGame : IGameIo
{
    private const int W = 1280, H = 720;
    private readonly object _drawLock = new object();
    private readonly Random _rnd;
    private readonly byte[] _screen = new byte[W * H * 4];
    private double _now = 1.0;
    private double _nextFrame;
    private double _physicsAt = 1.0;
    private bool _mouse;
    private double _mouseDownAt;
    private double _biteAt = double.PositiveInfinity;
    private double _fightStart;
    private double _barX, _barV, _fishX, _fishGoal, _fishNext, _progress;

    public bool Bites = true;
    public bool Shake = true;
    public double BarLength = 200;
    public IntPtr Window = new IntPtr(1001);
    public bool Focused = true;
    public bool HomePage; // Roblox is open, but not in a game: one flat dark colour
    public double StopAt = 60;
    public int SlowestStepMs; // above 0: skip through long waits in bigger steps
    public Action OnStop;
    public Action<PretendGame> OnTime;

    public int Casts, CastsInFight, Caught, Lost, FocusTaken;
    public bool Fighting { get; private set; }
    public readonly List<double> CastTimes = new List<double>();
    public readonly StringBuilder Trace = new StringBuilder();
    private readonly bool _keepTrace;

    public PretendGame(int seed, bool keepTrace = false) { _keepTrace = keepTrace; _rnd = new Random(seed); Draw(); }

    public double Now { get { return _now; } }

    public void Sleep(int ms)
    {
        Note("sleep " + ms);
        _now += Math.Max(ms, SlowestStepMs) / 1000.0;
        while (_physicsAt < _now) { Step(0.001); _physicsAt += 0.001; }
        if (_now >= _nextFrame) { _nextFrame = _now + 1 / 30.0; Draw(); }
        if (OnTime != null) OnTime(this);
        if (_now >= StopAt && OnStop != null) { var stop = OnStop; OnStop = null; stop(); }
    }

    private void Note(string what)
    {
        if (_keepTrace && _now < StopAt) Trace.Append(_now.ToString("0.0000", CultureInfo.InvariantCulture)).Append(' ').Append(what).Append('\n');
    }

    private void Step(double dt)
    {
        if (!Fighting)
        {
            if (Window != IntPtr.Zero && _physicsAt >= _biteAt)
            {
                _biteAt = double.PositiveInfinity;
                Fighting = true;
                _fightStart = _physicsAt;
                _barX = _fishX = _fishGoal = 640; _barV = 0; _progress = 0.25; _fishNext = _physicsAt + 0.8;
            }
            return;
        }
        double t = _physicsAt - _fightStart;
        if (t < 0.5) return;
        if (_physicsAt >= _fishNext)
        {
            _fishNext = _physicsAt + 0.6 + _rnd.NextDouble();
            _fishGoal = Math.Max(410, Math.Min(870, _fishX + (_rnd.NextDouble() < 0.5 ? -1 : 1) * (40 + 120 * _rnd.NextDouble())));
        }
        _fishX += Math.Max(-160, Math.Min(160, (_fishGoal - _fishX) * 4)) * dt;
        _barV += ((_mouse ? 760 : -700) - 0.9 * _barV) * dt;
        _barX += _barV * dt;
        double half = BarLength / 2;
        if (_barX < 382 + half) { _barX = 382 + half; _barV = Math.Abs(_barV) * 0.25; }
        if (_barX > 898 - half) { _barX = 898 - half; _barV = -Math.Abs(_barV) * 0.25; }
        _progress += (Math.Abs(_fishX - _barX) <= half ? 0.13 : -0.17) * dt;
        if (_progress >= 1) { Caught++; Fighting = false; }
        else if (_progress <= 0) { Lost++; Fighting = false; }
    }

    private bool _drewFight = true;

    private void Draw()
    {
        if (!Fighting && !_drewFight) return; // still water
        _drewFight = Fighting;
        using (var bmp = new Bitmap(W, 200, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                g.TranslateTransform(0, -520);
                using (var water = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 519, W, 202), Color.FromArgb(72, 76, 68), Color.FromArgb(108, 112, 104), 0f))
                    g.FillRectangle(water, 0, 520, W, 200);
                using (var plank = new SolidBrush(Color.FromArgb(70, 82, 74)))
                    for (int i = 8; i < 12; i++) g.FillRectangle(plank, 0, i * 64, W, 8);
                if (!Fighting)
                {
                    using (var big = new Font("Arial", 17, FontStyle.Italic, GraphicsUnit.Pixel))
                        g.DrawString("Current Bait: Instant Catcher [x6,446]", big, Brushes.White, 486, 594);
                }
                else
                {
                    double t = _physicsAt - _fightStart;
                    bool shaking = Shake && t > 1.5 && (t % 2.0) < 0.7;
                    float dy = (float)(Math.Max(0, 0.4 - t) * 95 + (shaking ? 14 * Math.Sin(t * 9) : 0));
                    g.TranslateTransform(640, 611.5f + dy);
                    if (shaking) g.RotateTransform((float)(2.0 * Math.Sin(t * 7)));
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using (var track = new SolidBrush(Color.FromArgb(10, 12, 18)))
                    using (var white = new SolidBrush(Color.FromArgb(241, 241, 241)))
                    using (var slate = new SolidBrush(Color.FromArgb(67, 75, 91)))
                    {
                        g.FillRectangle(track, -258, -11, 516, 22);
                        g.FillRectangle(white, (float)(_barX - 640 - BarLength / 2), -13.5f, (float)BarLength, 27);
                        g.FillRectangle(slate, (float)(_fishX - 644), -22, 8, 44);
                        g.FillRectangle(white, -140, 31, 280, 8);
                        g.FillRectangle(track, -139, 32, 278, 6);
                        g.FillRectangle(white, -139, 32, (float)(278 * _progress), 6);
                    }
                }
            }
            var d = bmp.LockBits(new Rectangle(0, 0, W, 200), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
            lock (_drawLock)
            {
                if (_screen[0] == 0) for (int i = 0; i < W * 520 * 4; i += 4) { int c = 70 + i / 4 % W / 20 + i / 4 / W / 20; _screen[i] = (byte)c; _screen[i + 1] = (byte)(c + 8); _screen[i + 2] = (byte)(c + 4); }
                Marshal.Copy(d.Scan0, _screen, W * 520 * 4, W * 200 * 4);
            }
            bmp.UnlockBits(d);
        }
    }

    private sealed class Capturer : IScreenCapture
    {
        public PretendGame Game;
        public bool Capture(int x, int y, int width, int height, out byte[] buffer, out int stride, out int bpp)
        {
            stride = width * 4; bpp = 4;
            buffer = new byte[stride * height];
            Game.Note("read " + x + "," + y + " " + width + "x" + height);
            if (Game.HomePage)
            {
                for (int i = 0; i < buffer.Length; i++) buffer[i] = 24;
                return true;
            }
            for (int row = 0; row < height; row++)
            {
                int sy = y + row;
                if (sy < 0 || sy >= H) continue;
                int from = Math.Max(0, x), to = Math.Min(W, x + width);
                if (to > from) Buffer.BlockCopy(Game._screen, (sy * W + from) * 4, buffer, row * stride + (from - x) * 4, (to - from) * 4);
            }
            return true;
        }
        public void Dispose() { }
    }

    public IScreenCapture NewCapture() { return new Capturer { Game = this }; }
    public Bitmap CaptureRegion(int x, int y, int width, int height) { return new Bitmap(width, height, PixelFormat.Format24bppRgb); }
    public void GetPrimaryScreenSize(out int width, out int height) { width = W; height = H; }
    public void BeginPreciseTimer() { }
    public void EndPreciseTimer() { }

    public IntPtr FindRobloxWindow() { return Window; }
    public bool IsWindow(IntPtr hwnd) { return hwnd != IntPtr.Zero && hwnd == Window; }
    public bool IsWindowFocusedAndAlive(IntPtr hwnd) { return IsWindow(hwnd) && Focused; }
    public bool IsPointOnWindow(IntPtr hwnd, int x, int y) { return IsWindow(hwnd); }
    public IntPtr EnsureRobloxFocusedAndCursorInViewport(IntPtr preferred)
    {
        Note("focus");
        if (Window != IntPtr.Zero && !Focused) { FocusTaken++; Focused = true; }
        return Window;
    }
    public bool GetWindowRect(IntPtr hwnd, out NativeMethods.RECT rect)
    {
        rect = new NativeMethods.RECT { Left = 0, Top = 0, Right = W, Bottom = H };
        return IsWindow(hwnd);
    }
    public bool GetClientScreenRect(IntPtr hwnd, out ScreenRect rect)
    {
        rect = IsWindow(hwnd) ? new ScreenRect(0, 0, W, H) : null;
        return rect != null;
    }

    public bool IsLeftMouseDown() { return _mouse; }
    public void SendLeftMouse(bool down)
    {
        Note(down ? "DOWN" : "UP");
        if (down == _mouse) return;
        _mouse = down;
        if (down) { _mouseDownAt = Fighting ? double.PositiveInfinity : _now; return; }
        if (Window == IntPtr.Zero) return;
        if (!Fighting && _now - _mouseDownAt >= 0.3)
        {
            Casts++;
            CastTimes.Add(_now);
            _biteAt = Bites ? _now + 1.6 : double.PositiveInfinity;
        }
    }
    public void SetCursorPos(int x, int y) { Note("cursor " + x + "," + y); }
    public void SendRelativeMouse(int dx, int dy) { Note("move " + dx + "," + dy); }
    public void SendKey(ushort vk, bool down) { Note("key " + vk + (down ? " down" : " up")); }
    public void TapKey(ushort vk, int holdMs) { Note("tap " + vk); Sleep(holdMs); }

    /// <summary>Runs the real engine against this game until StopAt and returns its log.</summary>
    public List<string> Play(MacroConfig cfg)
    {
        var log = new List<string>();
        var done = new ManualResetEvent(false);
        using (var engine = new MacroEngine(cfg, () => Window, this))
        {
            engine.LogMessage += m => { lock (log) log.Add(_now.ToString("0.00", CultureInfo.InvariantCulture) + " " + m); };
            engine.LogMessage += m => { if (Fighting && m.StartsWith("Auto-Cast: HOLDING")) CastsInFight++; };
            if (_keepTrace) engine.TelemetryUpdated += m => Note("shown " + m.State + " | " + m.StatusDetail + " | " + m.IsHoldingMouse + " | " + m.CatchElapsedSec.ToString("0.000", CultureInfo.InvariantCulture));
            engine.RunningStateChanged += running => { if (!running) done.Set(); };
            OnStop = engine.Stop;
            engine.Start();
            if (!done.WaitOne(60000)) throw new Exception("the engine did not reach the end of the pretend game");
        }
        return log;
    }
}
