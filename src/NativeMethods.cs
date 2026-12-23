using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FischMacro
{
    public static class NativeMethods
    {
        public const int INPUT_MOUSE = 0;
        public const int INPUT_KEYBOARD = 1;

        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint KEYEVENTF_SCANCODE = 0x0008;

        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;
        public const int SM_CXSCREEN = 0;
        public const int SM_CYSCREEN = 1;

        public const int SRCCOPY = 0x00CC0020;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public int type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public int mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool fAttach);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetCursorPos(int X, int Y);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT Point);

        [DllImport("user32.dll")]
        public static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

        public const uint GA_ROOT = 2;
        public const int VK_LBUTTON = 0x01;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        public static extern short VkKeyScan(char ch);

        [DllImport("shcore.dll")]
        public static extern int SetProcessDpiAwareness(int awareness);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage,
            out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        public static extern bool BitBlt(IntPtr hdcDest, int nXDest, int nYDest, int nWidth, int nHeight,
            IntPtr hdcSrc, int nXSrc, int nYSrc, int dwRop);

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint uMilliseconds);

        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint uMilliseconds);

        public static IntPtr FindRobloxWindow()
        {
            IntPtr firstFound = IntPtr.Zero;
            IntPtr fg = GetForegroundWindow();
            try
            {
                var procs = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta");
                foreach (var p in procs)
                {
                    try
                    {
                        IntPtr h = p.MainWindowHandle;
                        if (h == IntPtr.Zero) continue;
                        // Prefer the currently focused Roblox window when running multiple instances (RoMulti)!
                        if (h == fg) return h;
                        if (firstFound == IntPtr.Zero) firstFound = h;
                    }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            return firstFound;
        }

        private static IntPtr ResolveRootWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return IntPtr.Zero;
            IntPtr root = GetAncestor(hwnd, GA_ROOT);
            return root != IntPtr.Zero ? root : hwnd;
        }

        public static bool TryFocusWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
            IntPtr root = ResolveRootWindow(hwnd);
            if (IsIconic(root)) ShowWindow(root, 9); // SW_RESTORE
            if (GetForegroundWindow() == root) return true;

            IntPtr fg = GetForegroundWindow();
            uint curTid = GetCurrentThreadId();
            uint fgPid;
            uint fgTid = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out fgPid) : 0;
            uint targetPid;
            uint targetTid = GetWindowThreadProcessId(root, out targetPid);

            bool attachedFg = false;
            bool attachedTarget = false;
            try
            {
                if (fgTid != 0 && fgTid != curTid)
                    attachedFg = AttachThreadInput(curTid, fgTid, true);
                if (targetTid != 0 && targetTid != curTid && targetTid != fgTid)
                    attachedTarget = AttachThreadInput(curTid, targetTid, true);

                BringWindowToTop(root);
                SetForegroundWindow(root);
            }
            catch { }
            finally
            {
                if (attachedTarget) AttachThreadInput(curTid, targetTid, false);
                if (attachedFg) AttachThreadInput(curTid, fgTid, false);
            }

            if (GetForegroundWindow() != root)
            {
                System.Threading.Thread.Sleep(60);
            }
            return GetForegroundWindow() == root;
        }

        public static bool IsWindowFocusedAndAlive(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
            IntPtr root = ResolveRootWindow(hwnd);
            return !IsIconic(root) && GetForegroundWindow() == root;
        }

        /// <summary>
        /// Checks whether screen coordinate (x, y) is unobstructed and hits the target Roblox window
        /// (supports both standalone top-level Roblox windows and child Roblox windows docked inside RoMulti!).
        /// </summary>
        public static bool IsPointOnWindow(IntPtr targetHwnd, int x, int y)
        {
            if (targetHwnd == IntPtr.Zero) return false;
            IntPtr hit = WindowFromPoint(new POINT { X = x, Y = y });
            if (hit == IntPtr.Zero) return false;
            if (hit == targetHwnd || IsChild(targetHwnd, hit)) return true;
            IntPtr targetRoot = ResolveRootWindow(targetHwnd);
            if (targetRoot == targetHwnd)
                return GetAncestor(hit, GA_ROOT) == targetHwnd;
            return false;
        }

        /// <summary>
        /// Ensures Roblox is focused (with AttachThreadInput fallback) and places the cursor in the
        /// GUI-free open-water center viewport (30%..70% X, 22%..54% Y — away from Roblox Chat, Leaderboard,
        /// Topbar, and Hotbar so gameProcessedEvent is ALWAYS false and Cast Hold registers 100%!).
        /// </summary>
        public static IntPtr EnsureRobloxFocusedAndCursorInViewport(IntPtr preferredHwnd)
        {
            IntPtr hwnd = (preferredHwnd != IntPtr.Zero && IsWindow(preferredHwnd))
                ? preferredHwnd
                : FindRobloxWindow();
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return IntPtr.Zero;

            if (!TryFocusWindow(hwnd))
                return IntPtr.Zero;

            RECT r;
            if (!GetWindowRect(hwnd, out r)) return IntPtr.Zero;
            int w = r.Right - r.Left;
            int h = r.Bottom - r.Top;
            if (w < 200 || h < 150) return IntPtr.Zero;

            // Keep cursor only if it's already in the open 3D center zone (clear of Chat left, Leaderboard right, HUD top, Hotbar bottom)
            POINT cur;
            bool insideOpenWater = GetCursorPos(out cur)
                && cur.X >= r.Left + (int)(w * 0.30) && cur.X <= r.Left + (int)(w * 0.70)
                && cur.Y >= r.Top + (int)(h * 0.22) && cur.Y <= r.Top + (int)(h * 0.54)
                && IsPointOnWindow(hwnd, cur.X, cur.Y);

            if (insideOpenWater) return hwnd;

            // Probe clean open-water center spots (avoiding Always-On-Top overlays like FischMacro)
            double[,] probes = new double[,]
            {
                { 0.50, 0.38 },
                { 0.38, 0.36 },
                { 0.62, 0.36 },
                { 0.50, 0.26 },
                { 0.34, 0.48 },
                { 0.66, 0.48 }
            };
            for (int i = 0; i < probes.GetLength(0); i++)
            {
                int tx = r.Left + (int)(w * probes[i, 0]);
                int ty = r.Top + (int)(h * probes[i, 1]);
                if (!IsPointOnWindow(hwnd, tx, ty)) continue;

                SetCursorPos(tx, ty);
                MoveMouseAbsolute(tx, ty);
                System.Threading.Thread.Sleep(25);
                return hwnd;
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Returns the physical screen rectangle of a window's drawable client area (excluding titlebar
        /// and DWM borders), falling back to GetWindowRect if client query fails.
        /// </summary>
        public static bool GetClientScreenRect(IntPtr hwnd, out ScreenRect rect)
        {
            rect = null;
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd)) return false;
            RECT cr;
            if (GetClientRect(hwnd, out cr))
            {
                int cw = cr.Right - cr.Left;
                int ch = cr.Bottom - cr.Top;
                if (cw >= 200 && ch >= 150)
                {
                    POINT pt = new POINT { X = cr.Left, Y = cr.Top };
                    if (ClientToScreen(hwnd, ref pt))
                    {
                        rect = new ScreenRect(pt.X, pt.Y, cw, ch);
                        return true;
                    }
                }
            }
            RECT wr;
            if (GetWindowRect(hwnd, out wr))
            {
                int ww = wr.Right - wr.Left;
                int wh = wr.Bottom - wr.Top;
                if (ww >= 200 && wh >= 150)
                {
                    rect = new ScreenRect(wr.Left, wr.Top, ww, wh);
                    return true;
                }
            }
            return false;
        }

        public static void EnablePerMonitorDpiAwareness()
        {
            try { SetProcessDpiAwareness(2); }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }
        }

        public static void GetPrimaryScreenSize(out int width, out int height)
        {
            width = Math.Max(640, GetSystemMetrics(SM_CXSCREEN));
            height = Math.Max(480, GetSystemMetrics(SM_CYSCREEN));
        }

        public static void GetVirtualScreenBounds(out int left, out int top, out int width, out int height)
        {
            left = GetSystemMetrics(SM_XVIRTUALSCREEN);
            top = GetSystemMetrics(SM_YVIRTUALSCREEN);
            width = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
            height = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
        }

        /// <summary>
        /// Zero-delay Win32 mouse_event left button down/up (exact same Win32 path as IRUS / pyautogui.mouseDown,
        /// proven to register continuous Cast Hold & Reeling in Roblox without 100ms Python overhead).
        /// </summary>
        public static void SendLeftMouse(bool down)
        {
            mouse_event(down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP, 0, 0, 0, UIntPtr.Zero);
        }

        public static bool IsLeftMouseDown()
        {
            return (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
        }

        public static void MoveMouseAbsolute(int x, int y)
        {
            int left, top, width, height;
            GetVirtualScreenBounds(out left, out top, out width, out height);
            long rawX = ((2L * (x - left) + 1) * 32768) / Math.Max(1, width);
            long rawY = ((2L * (y - top) + 1) * 32768) / Math.Max(1, height);
            int nx = (int)Math.Max(0, Math.Min(65535, rawX));
            int ny = (int)Math.Max(0, Math.Min(65535, rawY));

            var inp = new[]
            {
                new INPUT
                {
                    type = INPUT_MOUSE,
                    U = new InputUnion
                    {
                        mi = new MOUSEINPUT
                        {
                            dx = nx,
                            dy = ny,
                            dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK
                        }
                    }
                }
            };
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendRelativeMouse(int dx, int dy)
        {
            var inp = new[]
            {
                new INPUT
                {
                    type = INPUT_MOUSE,
                    U = new InputUnion
                    {
                        mi = new MOUSEINPUT { dx = dx, dy = dy, dwFlags = MOUSEEVENTF_MOVE }
                    }
                }
            };
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendMouseWheel(int delta)
        {
            var inp = new[]
            {
                new INPUT
                {
                    type = INPUT_MOUSE,
                    U = new InputUnion
                    {
                        mi = new MOUSEINPUT { mouseData = delta, dwFlags = MOUSEEVENTF_WHEEL }
                    }
                }
            };
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKey(ushort vk, bool down)
        {
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            uint flags = KEYEVENTF_SCANCODE | (down ? 0u : KEYEVENTF_KEYUP);
            if (vk == 0x26 || vk == 0x28 || vk == 0x25 || vk == 0x27) // Arrow keys are extended
                flags |= KEYEVENTF_EXTENDEDKEY;

            var inp = new[]
            {
                new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion
                    {
                        ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags }
                    }
                }
            };
            SendInput(1, inp, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void TapKey(ushort vk, int holdMs)
        {
            SendKey(vk, true);
            if (holdMs > 0) System.Threading.Thread.Sleep(holdMs);
            SendKey(vk, false);
        }

        public static ushort CharToVk(string keyStr)
        {
            if (string.IsNullOrWhiteSpace(keyStr)) return 0;
            string k = keyStr.Trim().ToUpperInvariant();
            if (k == "\\" || k == "BACKSLASH") return 0xDC;
            if (k == "#" || k == "HASH") return 0xBF;
            if (k == "ENTER" || k == "RETURN") return 0x0D;
            if (k == "SPACE") return 0x20;
            if (k == "TAB") return 0x09;
            if (k == "ESC" || k == "ESCAPE") return 0x1B;
            if (k == "END") return 0x23;
            if (k == "HOME") return 0x24;
            if (k == "INS" || k == "INSERT") return 0x2D;
            if (k == "DEL" || k == "DELETE") return 0x2E;
            if (k == "PAUSE") return 0x13;
            if (k == "UP") return 0x26;
            if (k == "DOWN") return 0x28;
            if (k == "LEFT") return 0x25;
            if (k == "RIGHT") return 0x27;
            if (k.Length >= 2 && k[0] == 'F')
            {
                int fn;
                if (int.TryParse(k.Substring(1), out fn) && fn >= 1 && fn <= 24)
                    return (ushort)(0x70 + (fn - 1));
            }
            if (k.Length == 1)
            {
                char ch = keyStr.Trim()[0];
                short vkScan = VkKeyScan(ch);
                if (vkScan != -1) return (ushort)(vkScan & 0xFF);
            }
            return 0;
        }

        public static ushort CharToNavVk(string keyStr)
        {
            ushort vk = CharToVk(keyStr);
            return vk != 0 ? vk : (ushort)0xDC;
        }

        public static Bitmap CaptureScreenRegion(int x, int y, int width, int height)
        {
            if (width <= 0 || height <= 0) return null;
            var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            try
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(x, y, 0, 0, new Size(width, height), CopyPixelOperation.SourceCopy);
                }
                return bmp;
            }
            catch
            {
                bmp.Dispose();
                return null;
            }
        }

        /// <summary>
        /// Zero-allocation reusable Win32 GDI BitBlt + DIBSection screen capturer.
        /// Eliminates per-frame Bitmap/Graphics/LockBits allocations (~5-10x lower capture latency at 90-144 FPS).
        /// </summary>
        public sealed class FastScreenCapture : IScreenCapture
        {
            private IntPtr _screenDc;
            private IntPtr _memDc;
            private IntPtr _dibBitmap;
            private IntPtr _oldBitmap;
            private IntPtr _bitsPtr;
            private int _width;
            private int _height;
            private byte[] _buffer;
            private bool _disposed;

            public bool Capture(int x, int y, int width, int height, out byte[] buffer, out int stride, out int bpp)
            {
                buffer = null;
                stride = 0;
                bpp = 4;
                if (_disposed || width <= 0 || height <= 0 || width > 8192 || height > 4320) return false;

                if (!EnsureSurface(width, height)) return false;
                if (!BitBlt(_memDc, 0, 0, width, height, _screenDc, x, y, SRCCOPY))
                {
                    // Auto-recover if desktop DC went stale after Win+L lock, UAC prompt, or GPU/display mode reset!
                    ReleaseSurface();
                    if (!EnsureSurface(width, height)) return false;
                    if (!BitBlt(_memDc, 0, 0, width, height, _screenDc, x, y, SRCCOPY))
                    {
                        ReleaseSurface();
                        return false;
                    }
                }

                stride = width * 4;
                int byteCount = stride * height;
                if (_buffer == null || _buffer.Length < byteCount)
                    _buffer = new byte[byteCount];

                Marshal.Copy(_bitsPtr, _buffer, 0, byteCount);
                buffer = _buffer;
                return true;
            }

            ~FastScreenCapture()
            {
                ReleaseSurface();
            }

            /// <summary>
            /// Samples mean perceived brightness (0..255) of a region cheaply (subsampled every 8px)
            /// to detect Roblox/Fisch reeling screen dimming without per-frame allocations.
            /// </summary>
            public double SampleMeanLuma(int x, int y, int width, int height)
            {
                byte[] buf;
                int stride, bpp;
                if (!Capture(x, y, width, height, out buf, out stride, out bpp)) return -1.0;
                return ComputeMeanLuma(buf, width, height, stride, bpp);
            }

            public static double ComputeMeanLuma(byte[] buf, int width, int height, int stride, int bpp)
            {
                if (buf == null || width <= 0 || height <= 0 || bpp < 3) return -1.0;
                int stepX = Math.Max(1, width / 40);
                int stepY = Math.Max(1, height / 24);
                double sum = 0.0;
                int count = 0;
                for (int yy = 0; yy < height; yy += stepY)
                {
                    int row = yy * stride;
                    for (int xx = 0; xx < width; xx += stepX)
                    {
                        int idx = row + xx * bpp;
                        if (idx + 2 >= buf.Length) continue;
                        double b = buf[idx];
                        double g = buf[idx + 1];
                        double r = buf[idx + 2];
                        sum += 0.299 * r + 0.587 * g + 0.114 * b;
                        count++;
                    }
                }
                return count > 0 ? (sum / count) : -1.0;
            }

            private bool EnsureSurface(int width, int height)
            {
                if (_screenDc != IntPtr.Zero && _memDc != IntPtr.Zero && _dibBitmap != IntPtr.Zero
                    && _width == width && _height == height)
                    return true;

                ReleaseSurface();

                _screenDc = GetDC(IntPtr.Zero);
                if (_screenDc == IntPtr.Zero) return false;

                _memDc = CreateCompatibleDC(_screenDc);
                if (_memDc == IntPtr.Zero) { ReleaseSurface(); return false; }

                var bmi = new BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = width;
                bmi.bmiHeader.biHeight = -height; // top-down DIB so row 0 is top
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0; // BI_RGB

                _dibBitmap = CreateDIBSection(_memDc, ref bmi, 0, out _bitsPtr, IntPtr.Zero, 0);
                if (_dibBitmap == IntPtr.Zero || _bitsPtr == IntPtr.Zero) { ReleaseSurface(); return false; }

                _oldBitmap = SelectObject(_memDc, _dibBitmap);
                _width = width;
                _height = height;
                return true;
            }

            private void ReleaseSurface()
            {
                if (_memDc != IntPtr.Zero && _oldBitmap != IntPtr.Zero)
                {
                    SelectObject(_memDc, _oldBitmap);
                    _oldBitmap = IntPtr.Zero;
                }
                if (_dibBitmap != IntPtr.Zero)
                {
                    DeleteObject(_dibBitmap);
                    _dibBitmap = IntPtr.Zero;
                }
                if (_memDc != IntPtr.Zero)
                {
                    DeleteDC(_memDc);
                    _memDc = IntPtr.Zero;
                }
                if (_screenDc != IntPtr.Zero)
                {
                    ReleaseDC(IntPtr.Zero, _screenDc);
                    _screenDc = IntPtr.Zero;
                }
                _bitsPtr = IntPtr.Zero;
                _width = 0;
                _height = 0;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                ReleaseSurface();
                _buffer = null;
            }
        }
    }
}
