using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace FischMacro
{
    /// <summary>Reads a part of the screen into a reused buffer.</summary>
    public interface IScreenCapture : IDisposable
    {
        bool Capture(int x, int y, int width, int height, out byte[] buffer, out int stride, out int bpp);
    }

    /// <summary>
    /// Everything the macro engine needs from Windows: time, screen, windows, mouse and keyboard.
    /// The tests replace it with a pretend game, so the whole loop runs without Roblox and without real clicks.
    /// </summary>
    public interface IGameIo
    {
        double Now { get; }
        void Sleep(int ms);
        void BeginPreciseTimer();
        void EndPreciseTimer();

        IScreenCapture NewCapture();
        Bitmap CaptureRegion(int x, int y, int width, int height);
        void GetPrimaryScreenSize(out int width, out int height);

        IntPtr FindRobloxWindow();
        bool IsWindow(IntPtr hwnd);
        bool IsWindowFocusedAndAlive(IntPtr hwnd);
        bool IsPointOnWindow(IntPtr hwnd, int x, int y);
        bool GetWindowRect(IntPtr hwnd, out NativeMethods.RECT rect);
        bool GetClientScreenRect(IntPtr hwnd, out ScreenRect rect);
        IntPtr EnsureRobloxFocusedAndCursorInViewport(IntPtr preferred);

        bool IsLeftMouseDown();
        void SendLeftMouse(bool down);
        void SetCursorPos(int x, int y);
        void SendRelativeMouse(int dx, int dy);
        void SendKey(ushort vk, bool down);
        void TapKey(ushort vk, int holdMs);
    }

    public sealed class WindowsGameIo : IGameIo
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private bool _timerBoosted;

        public double Now { get { return _clock.Elapsed.TotalSeconds; } }
        public void Sleep(int ms) { Thread.Sleep(ms); }
        public void BeginPreciseTimer() { if (!_timerBoosted) _timerBoosted = NativeMethods.timeBeginPeriod(1) == 0; }

        public void EndPreciseTimer()
        {
            if (!_timerBoosted) return;
            _timerBoosted = false;
            NativeMethods.timeEndPeriod(1);
        }

        public IScreenCapture NewCapture() { return new NativeMethods.FastScreenCapture(); }
        public Bitmap CaptureRegion(int x, int y, int width, int height) { return NativeMethods.CaptureScreenRegion(x, y, width, height); }
        public void GetPrimaryScreenSize(out int width, out int height) { NativeMethods.GetPrimaryScreenSize(out width, out height); }

        public IntPtr FindRobloxWindow() { return NativeMethods.FindRobloxWindow(); }
        public bool IsWindow(IntPtr hwnd) { return NativeMethods.IsWindow(hwnd); }
        public bool IsWindowFocusedAndAlive(IntPtr hwnd) { return NativeMethods.IsWindowFocusedAndAlive(hwnd); }
        public bool IsPointOnWindow(IntPtr hwnd, int x, int y) { return NativeMethods.IsPointOnWindow(hwnd, x, y); }
        public bool GetWindowRect(IntPtr hwnd, out NativeMethods.RECT rect) { return NativeMethods.GetWindowRect(hwnd, out rect); }
        public bool GetClientScreenRect(IntPtr hwnd, out ScreenRect rect) { return NativeMethods.GetClientScreenRect(hwnd, out rect); }
        public IntPtr EnsureRobloxFocusedAndCursorInViewport(IntPtr preferred) { return NativeMethods.EnsureRobloxFocusedAndCursorInViewport(preferred); }

        public bool IsLeftMouseDown() { return NativeMethods.IsLeftMouseDown(); }
        public void SendLeftMouse(bool down) { NativeMethods.SendLeftMouse(down); }
        public void SetCursorPos(int x, int y) { NativeMethods.SetCursorPos(x, y); }
        public void SendRelativeMouse(int dx, int dy) { NativeMethods.SendRelativeMouse(dx, dy); }
        public void SendKey(ushort vk, bool down) { NativeMethods.SendKey(vk, down); }
        public void TapKey(ushort vk, int holdMs) { NativeMethods.TapKey(vk, holdMs); }
    }
}
