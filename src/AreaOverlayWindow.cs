using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfShapes = System.Windows.Shapes;

namespace FischMacro
{
    /// <summary>
    /// Semi-transparent draggable & resizable overlay window for positioning Fish Area & Shake Area.
    /// Correctly converts between WPF DIPs and physical Win32 pixels on high-DPI displays!
    /// </summary>
    public sealed class AreaOverlayWindow : Window
    {
        private const double EdgeGrip = 10.0;
        private readonly Action<ScreenRect> _onChanged;
        private readonly TextBlock _coordText;
        private readonly TextBlock _hintText;

        private bool _dragging;
        private int _resizeMask; // 1=L, 2=R, 4=T, 8=B
        private WpfPoint _dragStartScreen;
        private Rect _dragStartBounds;

        public AreaOverlayWindow(string title, WpfColor accentColor, ScreenRect initialPhysicalRect, Action<ScreenRect> onChanged)
        {
            _onChanged = onChanged;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(WpfColor.FromArgb(46, accentColor.R, accentColor.G, accentColor.B));

            var border = new Border
            {
                BorderBrush = new SolidColorBrush(accentColor),
                BorderThickness = new Thickness(2.5),
                CornerRadius = new CornerRadius(4)
            };

            var grid = new Grid();
            var pill = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(220, 15, 23, 42)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 3, 8, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(6, 4, 0, 0)
            };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock
            {
                Text = title + "  ",
                Foreground = new SolidColorBrush(accentColor),
                FontWeight = FontWeights.Bold,
                FontSize = 11.5
            });
            _coordText = new TextBlock
            {
                Foreground = WpfBrushes.White,
                FontSize = 11,
                FontFamily = new System.Windows.Media.FontFamily("Consolas")
            };
            sp.Children.Add(_coordText);
            pill.Child = sp;
            grid.Children.Add(pill);

            // Corner resize hint (hidden automatically on thin Fish-Bar boxes so it never obscures the bar)
            _hintText = new TextBlock
            {
                Text = "Drag inside to move • Drag edges/corners to resize",
                Foreground = new SolidColorBrush(WpfColor.FromArgb(215, 241, 245, 249)),
                Background = new SolidColorBrush(WpfColor.FromArgb(165, 15, 23, 42)),
                Padding = new Thickness(6, 2, 6, 2),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 6, 4)
            };
            grid.Children.Add(_hintText);

            border.Child = grid;
            Content = border;

            Loaded += (s, e) => ApplyPhysicalRect(initialPhysicalRect);
            SizeChanged += (s, e) => { if (_hintText != null) _hintText.Visibility = ActualHeight < 56 ? Visibility.Collapsed : Visibility.Visible; };
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            LostMouseCapture += (s, e) => { _dragging = false; };
        }

        public void ApplyPhysicalRect(ScreenRect phys)
        {
            if (phys == null || !phys.IsValid) return;
            double sx, sy;
            GetDpiScale(out sx, out sy);
            Left = phys.X / sx;
            Top = phys.Y / sy;
            Width = Math.Max(40, phys.Width / sx);
            Height = Math.Max(22, phys.Height / sy);
            UpdateCoordText(phys);
        }

        public ScreenRect GetPhysicalRect()
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            NativeMethods.RECT wr;
            if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out wr))
            {
                int w = wr.Right - wr.Left;
                int h = wr.Bottom - wr.Top;
                if (w >= 20 && h >= 14)
                    return new ScreenRect(wr.Left, wr.Top, w, h);
            }
            double sx, sy;
            GetDpiScale(out sx, out sy);
            return new ScreenRect(
                (int)Math.Round(Left * sx),
                (int)Math.Round(Top * sy),
                Math.Max(20, (int)Math.Round(Width * sx)),
                Math.Max(14, (int)Math.Round(Height * sy)));
        }

        private void GetDpiScale(out double scaleX, out double scaleY)
        {
            scaleX = 1.0; scaleY = 1.0;
            var src = PresentationSource.FromVisual(this);
            if (src != null && src.CompositionTarget != null)
            {
                var m = src.CompositionTarget.TransformToDevice;
                if (m.M11 > 0.1) scaleX = m.M11;
                if (m.M22 > 0.1) scaleY = m.M22;
            }
        }

        private int HitTestResize(WpfPoint pt)
        {
            double hGrip = Math.Min(EdgeGrip, Math.Max(4.0, ActualWidth * 0.20));
            double vGrip = Math.Min(EdgeGrip, Math.Max(3.0, ActualHeight * 0.25));
            int mask = 0;
            if (pt.X <= hGrip) mask |= 1;
            else if (pt.X >= ActualWidth - hGrip) mask |= 2;
            if (pt.Y <= vGrip) mask |= 4;
            else if (pt.Y >= ActualHeight - vGrip) mask |= 8;
            return mask;
        }

        private void UpdateCursorForMask(int mask)
        {
            if (mask == 0) { Cursor = Cursors.SizeAll; return; }
            if (mask == (1 | 4) || mask == (2 | 8)) { Cursor = Cursors.SizeNWSE; return; }
            if (mask == (2 | 4) || mask == (1 | 8)) { Cursor = Cursors.SizeNESW; return; }
            if ((mask & (1 | 2)) != 0) { Cursor = Cursors.SizeWE; return; }
            Cursor = Cursors.SizeNS;
        }

        private void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            var pt = e.GetPosition(this);
            _resizeMask = HitTestResize(pt);
            _dragging = true;
            _dragStartScreen = PointToScreen(pt);
            _dragStartBounds = new Rect(Left, Top, Width, Height);
            CaptureMouse();
            e.Handled = true;
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragging)
            {
                UpdateCursorForMask(HitTestResize(e.GetPosition(this)));
                return;
            }

            double sx, sy;
            GetDpiScale(out sx, out sy);
            var nowScreen = PointToScreen(e.GetPosition(this));
            double dx = (nowScreen.X - _dragStartScreen.X) / sx;
            double dy = (nowScreen.Y - _dragStartScreen.Y) / sy;

            if (_resizeMask == 0)
            {
                Left = _dragStartBounds.Left + dx;
                Top = _dragStartBounds.Top + dy;
            }
            else
            {
                double nl = _dragStartBounds.Left;
                double nt = _dragStartBounds.Top;
                double nw = _dragStartBounds.Width;
                double nh = _dragStartBounds.Height;

                if ((_resizeMask & 1) != 0)
                {
                    double maxDx = _dragStartBounds.Width - 50;
                    double cdx = Math.Min(maxDx, dx);
                    nl += cdx;
                    nw -= cdx;
                }
                if ((_resizeMask & 2) != 0) nw = Math.Max(50, _dragStartBounds.Width + dx);
                if ((_resizeMask & 4) != 0)
                {
                    double maxDy = _dragStartBounds.Height - 20;
                    double cdy = Math.Min(maxDy, dy);
                    nt += cdy;
                    nh -= cdy;
                }
                if ((_resizeMask & 8) != 0) nh = Math.Max(20, _dragStartBounds.Height + dy);

                Left = nl; Top = nt; Width = nw; Height = nh;
            }

            var phys = GetPhysicalRect();
            UpdateCoordText(phys);
            if (_onChanged != null) _onChanged(phys);
        }

        private void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            var phys = GetPhysicalRect();
            UpdateCoordText(phys);
            if (_onChanged != null) _onChanged(phys);
        }

        private void UpdateCoordText(ScreenRect phys)
        {
            _coordText.Text = string.Format("{0}x{1} @ ({2}, {3})", phys.Width, phys.Height, phys.X, phys.Y);
        }
    }

    /// <summary>
    /// Fullscreen freeze-frame snipper: freezes the virtual desktop so the user can drag a box
    /// around the Fisch minigame bar while fishing and send the cropped Bitmap straight to Color Lab!
    /// </summary>
    public sealed class FreezeCaptureWindow : Window
    {
        private readonly Bitmap _frozenScreen;
        private readonly Canvas _canvas;
        private readonly WpfShapes.Rectangle _selRect;
        private bool _selecting;
        private WpfPoint _startDip;

        public Bitmap CroppedResult { get; private set; }

        public FreezeCaptureWindow(Bitmap frozenScreen, int originX = 0, int originY = 0)
        {
            _frozenScreen = frozenScreen;
            WindowStyle = WindowStyle.None;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Cursor = Cursors.Cross;
            Background = WpfBrushes.Black;

            int sw = frozenScreen != null ? frozenScreen.Width : 1920;
            int sh = frozenScreen != null ? frozenScreen.Height : 1080;
            Left = originX; Top = originY;

            var root = new Grid();
            var img = new System.Windows.Controls.Image
            {
                Source = BitmapToImageSource(frozenScreen),
                Stretch = Stretch.Fill
            };
            root.Children.Add(img);

            // Slight dim overlay
            root.Children.Add(new Border { Background = new SolidColorBrush(WpfColor.FromArgb(70, 0, 0, 0)) });

            _canvas = new Canvas();
            _selRect = new WpfShapes.Rectangle
            {
                Stroke = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                StrokeThickness = 2.0,
                Fill = new SolidColorBrush(WpfColor.FromArgb(40, 56, 189, 248)),
                Visibility = Visibility.Collapsed
            };
            _canvas.Children.Add(_selRect);
            root.Children.Add(_canvas);

            var banner = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(230, 15, 23, 42)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(16, 8, 16, 8),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 24, 0, 0)
            };
            banner.Child = new TextBlock
            {
                Text = "FREEZE SCREEN — Drag a box around the Fisch fishing bar then release (Press ESC to cancel)",
                Foreground = WpfBrushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13
            };
            root.Children.Add(banner);

            Content = root;

            Loaded += (s, e) =>
            {
                double sx = 1.0, sy = 1.0;
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    var m = src.CompositionTarget.TransformToDevice;
                    if (m.M11 > 0.1) sx = m.M11;
                    if (m.M22 > 0.1) sy = m.M22;
                }
                Left = originX / sx;
                Top = originY / sy;
                Width = sw / sx;
                Height = sh / sy;
            };

            KeyDown += (s, e) => { if (e.Key == Key.Escape) { DialogResult = false; Close(); } };
            MouseLeftButtonDown += OnStartSelect;
            MouseMove += OnMoveSelect;
            MouseLeftButtonUp += OnEndSelect;
            LostMouseCapture += (s, e) => { _selecting = false; };
        }

        private void OnStartSelect(object sender, MouseButtonEventArgs e)
        {
            _selecting = true;
            _startDip = e.GetPosition(_canvas);
            Canvas.SetLeft(_selRect, _startDip.X);
            Canvas.SetTop(_selRect, _startDip.Y);
            _selRect.Width = 0;
            _selRect.Height = 0;
            _selRect.Visibility = Visibility.Visible;
            CaptureMouse();
        }

        private void OnMoveSelect(object sender, MouseEventArgs e)
        {
            if (!_selecting) return;
            var cur = e.GetPosition(_canvas);
            double x = Math.Min(_startDip.X, cur.X);
            double y = Math.Min(_startDip.Y, cur.Y);
            double w = Math.Abs(cur.X - _startDip.X);
            double h = Math.Abs(cur.Y - _startDip.Y);
            Canvas.SetLeft(_selRect, x);
            Canvas.SetTop(_selRect, y);
            _selRect.Width = w;
            _selRect.Height = h;
        }

        private void OnEndSelect(object sender, MouseButtonEventArgs e)
        {
            if (!_selecting) return;
            _selecting = false;
            ReleaseMouseCapture();
            if (_frozenScreen == null || ActualWidth <= 1 || ActualHeight <= 1)
            {
                DialogResult = false;
                Close();
                return;
            }

            var cur = e.GetPosition(_canvas);
            double x1 = Math.Max(0.0, Math.Min(ActualWidth, Math.Min(_startDip.X, cur.X)));
            double x2 = Math.Max(0.0, Math.Min(ActualWidth, Math.Max(_startDip.X, cur.X)));
            double y1 = Math.Max(0.0, Math.Min(ActualHeight, Math.Min(_startDip.Y, cur.Y)));
            double y2 = Math.Max(0.0, Math.Min(ActualHeight, Math.Max(_startDip.Y, cur.Y)));

            double sx = _frozenScreen.Width / ActualWidth;
            double sy = _frozenScreen.Height / ActualHeight;

            int px = Math.Max(0, Math.Min(_frozenScreen.Width - 1, (int)Math.Floor(x1 * sx)));
            int py = Math.Max(0, Math.Min(_frozenScreen.Height - 1, (int)Math.Floor(y1 * sy)));
            int px2 = Math.Max(px, Math.Min(_frozenScreen.Width, (int)Math.Ceiling(x2 * sx)));
            int py2 = Math.Max(py, Math.Min(_frozenScreen.Height, (int)Math.Ceiling(y2 * sy)));
            int pw = px2 - px;
            int ph = py2 - py;

            if (pw >= 30 && ph >= 12)
            {
                CroppedResult = _frozenScreen.Clone(new System.Drawing.Rectangle(px, py, pw, ph), _frozenScreen.PixelFormat);
                DialogResult = true;
            }
            else
            {
                DialogResult = false;
            }
            Close();
        }

        public static BitmapSource BitmapToImageSource(Bitmap bmp)
        {
            if (bmp == null) return null;
            IntPtr hBmp = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap();
                var src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch
            {
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    ms.Position = 0;
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.StreamSource = ms;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            finally
            {
                if (hBmp != IntPtr.Zero) NativeMethods.DeleteObject(hBmp);
            }
        }
    }

    /// <summary>
    /// Fullscreen freeze-frame eyedropper with a live 11x11 pixel magnifier loupe following the cursor.
    /// Hover any pixel to inspect its exact color & Hex live; left-click to pick, right-click or ESC to cancel.
    /// </summary>
    public sealed class ScreenColorPickerWindow : Window
    {
        private const int GridHalf = 5; // 11x11 pixels
        private const int CellPx = 11;  // 121x121 zoomed grid
        private readonly Bitmap _frozenScreen;
        private readonly byte[] _screenBytes;
        private readonly int _screenStride;
        private readonly int _screenBpp;
        private readonly int _screenW;
        private readonly int _screenH;
        private readonly Canvas _overlayCanvas;
        private readonly Border _loupeCard;
        private readonly Canvas _zoomGridCanvas;
        private readonly Border _liveSwatch;
        private readonly SolidColorBrush _liveSwatchBrush;
        private readonly TextBlock _liveHexText;
        private readonly TextBlock _liveCoordText;
        private readonly SolidColorBrush[,] _cellBrushes;

        public int PickedRgb { get; private set; }

        public ScreenColorPickerWindow(Bitmap frozenScreen, string targetLabel, int originX = 0, int originY = 0)
        {
            _frozenScreen = frozenScreen;
            if (frozenScreen != null)
            {
                _screenW = frozenScreen.Width;
                _screenH = frozenScreen.Height;
                FishingTracker.CopyBitmapBytes(frozenScreen, out _screenBytes, out _screenStride, out _screenBpp);
            }
            WindowStyle = WindowStyle.None;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Cursor = Cursors.Cross;
            Background = WpfBrushes.Black;

            int sw = frozenScreen != null ? frozenScreen.Width : 1920;
            int sh = frozenScreen != null ? frozenScreen.Height : 1080;
            Left = originX; Top = originY;

            var root = new Grid();
            root.Children.Add(new System.Windows.Controls.Image
            {
                Source = FreezeCaptureWindow.BitmapToImageSource(frozenScreen),
                Stretch = Stretch.Fill
            });

            _overlayCanvas = new Canvas { IsHitTestVisible = false };

            // Top instruction pill
            var banner = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(232, 11, 15, 25)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 7, 14, 7),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 20, 0, 0)
            };
            banner.Child = new TextBlock
            {
                Text = "PICK COLOR (" + (targetLabel ?? "Color") + ") — Hover over target color and LEFT-CLICK • Right-click / ESC to cancel",
                Foreground = WpfBrushes.White,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5
            };

            // Floating live magnifier loupe card following cursor (pre-allocated brushes for 0-allocation MouseMove!)
            int gridSide = (GridHalf * 2 + 1) * CellPx;
            _zoomGridCanvas = new Canvas { Width = gridSide, Height = gridSide, ClipToBounds = true };
            _cellBrushes = new SolidColorBrush[GridHalf * 2 + 1, GridHalf * 2 + 1];
            var centerStroke = new SolidColorBrush(WpfColor.FromRgb(250, 204, 21));
            centerStroke.Freeze();
            var gridStroke = new SolidColorBrush(WpfColor.FromArgb(40, 255, 255, 255));
            gridStroke.Freeze();
            for (int r = 0; r <= GridHalf * 2; r++)
            {
                for (int c = 0; c <= GridHalf * 2; c++)
                {
                    var fillBrush = new SolidColorBrush(WpfColor.FromRgb(12, 14, 20));
                    _cellBrushes[r, c] = fillBrush;
                    var rect = new WpfShapes.Rectangle
                    {
                        Width = CellPx,
                        Height = CellPx,
                        Fill = fillBrush,
                        Stroke = (r == GridHalf && c == GridHalf) ? centerStroke : gridStroke,
                        StrokeThickness = (r == GridHalf && c == GridHalf) ? 2.0 : 0.5
                    };
                    Canvas.SetLeft(rect, c * CellPx);
                    Canvas.SetTop(rect, r * CellPx);
                    _zoomGridCanvas.Children.Add(rect);
                }
            }

            _liveSwatchBrush = new SolidColorBrush(WpfColor.FromRgb(0, 0, 0));
            _liveSwatch = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(5),
                Background = _liveSwatchBrush,
                BorderBrush = WpfBrushes.White,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 8, 0)
            };
            _liveHexText = new TextBlock
            {
                Text = "#000000",
                Foreground = WpfBrushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                FontSize = 13
            };
            _liveCoordText = new TextBlock
            {
                Text = "0, 0",
                Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)),
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 10.5
            };

            var infoRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            infoRow.Children.Add(_liveSwatch);
            var txtCol = new StackPanel();
            txtCol.Children.Add(_liveHexText);
            txtCol.Children.Add(_liveCoordText);
            infoRow.Children.Add(txtCol);

            var loupeStack = new StackPanel();
            loupeStack.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(4),
                Child = _zoomGridCanvas
            });
            loupeStack.Children.Add(infoRow);

            _loupeCard = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromArgb(240, 15, 20, 32)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8),
                Child = loupeStack,
                Visibility = Visibility.Collapsed
            };
            _overlayCanvas.Children.Add(_loupeCard);

            root.Children.Add(_overlayCanvas);
            root.Children.Add(banner);
            Content = root;

            Loaded += (s, e) =>
            {
                double sx = 1.0, sy = 1.0;
                var src = PresentationSource.FromVisual(this);
                if (src != null && src.CompositionTarget != null)
                {
                    var m = src.CompositionTarget.TransformToDevice;
                    if (m.M11 > 0.1) sx = m.M11;
                    if (m.M22 > 0.1) sy = m.M22;
                }
                Left = originX / sx;
                Top = originY / sy;
                Width = sw / sx;
                Height = sh / sy;
            };

            KeyDown += (s, e) => { if (e.Key == Key.Escape) { DialogResult = false; Close(); } };
            MouseRightButtonDown += (s, e) => { DialogResult = false; Close(); };
            MouseMove += OnCursorMove;
            MouseLeftButtonDown += OnCursorClick;
        }

        private void ReadPixelRgb(int x, int y, out byte r, out byte g, out byte b)
        {
            if (_screenBytes != null && _screenBpp >= 3 && x >= 0 && x < _screenW && y >= 0 && y < _screenH)
            {
                int idx = y * _screenStride + x * _screenBpp;
                if (idx + 2 < _screenBytes.Length)
                {
                    b = _screenBytes[idx];
                    g = _screenBytes[idx + 1];
                    r = _screenBytes[idx + 2];
                    return;
                }
            }
            if (_frozenScreen != null && x >= 0 && x < _frozenScreen.Width && y >= 0 && y < _frozenScreen.Height)
            {
                var c = _frozenScreen.GetPixel(x, y);
                r = c.R; g = c.G; b = c.B;
                return;
            }
            r = 12; g = 14; b = 20;
        }

        private void OnCursorMove(object sender, MouseEventArgs e)
        {
            if (_frozenScreen == null || ActualWidth <= 1 || ActualHeight <= 1) return;
            var pos = e.GetPosition(this);
            int px = Math.Max(0, Math.Min(_screenW - 1, (int)(pos.X * _screenW / ActualWidth)));
            int py = Math.Max(0, Math.Min(_screenH - 1, (int)(pos.Y * _screenH / ActualHeight)));

            byte cr, cg, cb;
            ReadPixelRgb(px, py, out cr, out cg, out cb);
            int rgb = (cr << 16) | (cg << 8) | cb;
            _liveSwatchBrush.Color = WpfColor.FromRgb(cr, cg, cb);
            _liveHexText.Text = RodProfile.ToHex(rgb, false);
            _liveCoordText.Text = string.Format("X:{0} Y:{1}  RGB({2},{3},{4})", px, py, cr, cg, cb);

            for (int dy = -GridHalf; dy <= GridHalf; dy++)
            {
                int sy = py + dy;
                for (int dx = -GridHalf; dx <= GridHalf; dx++)
                {
                    int sx = px + dx;
                    byte pr, pg, pb;
                    ReadPixelRgb(sx, sy, out pr, out pg, out pb);
                    _cellBrushes[dy + GridHalf, dx + GridHalf].Color = WpfColor.FromRgb(pr, pg, pb);
                }
            }

            // Position loupe card smartly (flip left/up near screen borders)
            double lx = pos.X + 22;
            double ly = pos.Y + 22;
            if (lx + 165 > ActualWidth) lx = pos.X - 170;
            if (ly + 195 > ActualHeight) ly = pos.Y - 200;
            Canvas.SetLeft(_loupeCard, Math.Max(8, lx));
            Canvas.SetTop(_loupeCard, Math.Max(8, ly));
            _loupeCard.Visibility = Visibility.Visible;
        }

        private void OnCursorClick(object sender, MouseButtonEventArgs e)
        {
            if (_frozenScreen == null || ActualWidth <= 1 || ActualHeight <= 1) return;
            var pos = e.GetPosition(this);
            int px = Math.Max(0, Math.Min(_screenW - 1, (int)(pos.X * _screenW / ActualWidth)));
            int py = Math.Max(0, Math.Min(_screenH - 1, (int)(pos.Y * _screenH / ActualHeight)));
            byte cr, cg, cb;
            ReadPixelRgb(px, py, out cr, out cg, out cb);
            PickedRgb = (cr << 16) | (cg << 8) | cb;
            DialogResult = true;
            Close();
        }
    }

    /// <summary>
    /// Clean themed modal dialog allowing the user to pick exactly which built-in Custom UI rods
    /// appear in the main Quick Fish list (Default UI and [Mine] user rods are always visible).
    /// </summary>
    public sealed class ManageCustomRodsWindow : Window
    {
        private readonly MacroTheme _theme;
        private readonly List<RodProfile> _allCustomRods;
        private readonly string _activeRodName;
        private readonly HashSet<string> _selectedSet;
        private readonly TextBox _searchBox;
        private readonly TextBlock _countPillText;
        private readonly System.Windows.Controls.Primitives.UniformGrid _grid;

        public bool ResultFilterEnabled { get; private set; }
        public List<string> ResultVisibleNames { get; private set; }

        public ManageCustomRodsWindow(MacroTheme theme, IReadOnlyList<RodProfile> catalog, MacroConfig cfg, string activeRodName)
        {
            _theme = theme ?? MacroTheme.CreateDark();
            _activeRodName = activeRodName ?? "";
            _allCustomRods = (catalog ?? new List<RodProfile>())
                .Where(r => r != null && r.HasCustomUi && !r.IsUserCreated && !string.Equals(r.Name, RodProfile.DefaultUiName, StringComparison.OrdinalIgnoreCase))
                .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _selectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg != null && cfg.FilterCustomUiRods)
            {
                if (cfg.VisibleCustomRodNames != null)
                {
                    foreach (var n in cfg.VisibleCustomRodNames)
                        if (!string.IsNullOrWhiteSpace(n)) _selectedSet.Add(n.Trim());
                }
            }
            else
            {
                foreach (var r in _allCustomRods) _selectedSet.Add(r.Name);
            }

            Title = "Choose Visible Custom UI Rods";
            Width = 690;
            Height = 580;
            MinWidth = 540;
            MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = _theme.BgCanvas;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = UiFactory.CreateScrollBarStyle(_theme);

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Search + quick actions
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Checklist
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // Header
            var hdr = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var countPill = new Border
            {
                Background = _theme.AccentBg,
                BorderBrush = _theme.Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(10, 3, 10, 3),
                VerticalAlignment = VerticalAlignment.Center
            };
            _countPillText = new TextBlock
            {
                Foreground = _theme.Accent,
                FontWeight = FontWeights.SemiBold,
                FontSize = 11
            };
            countPill.Child = _countPillText;
            DockPanel.SetDock(countPill, Dock.Right);
            hdr.Children.Add(countPill);

            var hdrTitles = new StackPanel();
            hdrTitles.Children.Add(new TextBlock
            {
                Text = "Choose Visible Custom UI Rods",
                Foreground = _theme.TextPrimary,
                FontWeight = FontWeights.Bold,
                FontSize = 15
            });
            hdrTitles.Children.Add(new TextBlock
            {
                Text = "Pick only the Custom UI rods you own or use. Default UI & [Mine] rods are always shown.",
                Foreground = _theme.TextSecondary,
                FontSize = 11.2,
                Margin = new Thickness(0, 2, 0, 0)
            });
            hdr.Children.Add(hdrTitles);
            Grid.SetRow(hdr, 0);
            root.Children.Add(hdr);

            // Search + quick action buttons
            var toolGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            toolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            toolGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var searchHost = UiFactory.MakeSearchInput(_theme, "Filter Custom UI rods...", out _searchBox);
            _searchBox.TextChanged += (s, e) => RebuildChecklist();
            Grid.SetColumn(searchHost, 0);
            toolGrid.Children.Add(searchHost);

            var qBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var bAll = UiFactory.MakeButton(_theme, "Select All", _theme.BgElevated, _theme.TextPrimary, (s, e) =>
            {
                foreach (var r in GetFilteredRods()) _selectedSet.Add(r.Name);
                RebuildChecklist();
            }, 0, 6);
            bAll.Padding = new Thickness(10, 5, 10, 5);
            bAll.FontSize = 11.2;
            bAll.Margin = new Thickness(0, 0, 6, 0);
            qBtns.Children.Add(bAll);

            var bNone = UiFactory.MakeButton(_theme, "Clear All", _theme.BgElevated, _theme.TextSecondary, (s, e) =>
            {
                foreach (var r in GetFilteredRods()) _selectedSet.Remove(r.Name);
                RebuildChecklist();
            }, 0, 6);
            bNone.Padding = new Thickness(10, 5, 10, 5);
            bNone.FontSize = 11.2;
            bNone.Margin = new Thickness(0, 0, 6, 0);
            qBtns.Children.Add(bNone);

            var bActive = UiFactory.MakeButton(_theme, "Active Only", _theme.BgElevated, _theme.Accent, (s, e) =>
            {
                _selectedSet.Clear();
                if (!string.IsNullOrWhiteSpace(_activeRodName) && _allCustomRods.Any(r => string.Equals(r.Name, _activeRodName, StringComparison.OrdinalIgnoreCase)))
                    _selectedSet.Add(_activeRodName);
                RebuildChecklist();
            }, 0, 6);
            bActive.Padding = new Thickness(10, 5, 10, 5);
            bActive.FontSize = 11.2;
            qBtns.Children.Add(bActive);

            Grid.SetColumn(qBtns, 2);
            toolGrid.Children.Add(qBtns);
            Grid.SetRow(toolGrid, 1);
            root.Children.Add(toolGrid);

            // Scrollable 2-column checklist inside surface container
            _grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
            var sv = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _grid,
                Padding = new Thickness(4)
            };
            var listHost = new Border
            {
                Background = _theme.BgSurface,
                BorderBrush = _theme.BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(4),
                Child = sv
            };
            Grid.SetRow(listHost, 2);
            root.Children.Add(listHost);

            // Footer
            var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var resetAllBtn = UiFactory.MakeButton(_theme, "Show All (" + _allCustomRods.Count + ")", _theme.BgElevated, _theme.TextSecondary, (s, e) =>
            {
                ResultFilterEnabled = false;
                ResultVisibleNames = new List<string>();
                DialogResult = true;
                Close();
            }, 0, 7);
            resetAllBtn.Padding = new Thickness(11, 6, 11, 6);
            DockPanel.SetDock(resetAllBtn, Dock.Left);
            foot.Children.Add(resetAllBtn);

            var rightFoot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancelBtn = UiFactory.MakeButton(_theme, "Cancel", _theme.BgElevated, _theme.TextSecondary, (s, e) =>
            {
                DialogResult = false;
                Close();
            }, 0, 7);
            cancelBtn.Padding = new Thickness(14, 6, 14, 6);
            cancelBtn.Margin = new Thickness(0, 0, 8, 0);
            rightFoot.Children.Add(cancelBtn);

            var saveBtn = UiFactory.MakeButton(_theme, "Save Selection", _theme.GreenBg, _theme.Green, (s, e) =>
            {
                bool allSelected = _selectedSet.Count >= _allCustomRods.Count
                    && _allCustomRods.All(r => _selectedSet.Contains(r.Name));
                ResultFilterEnabled = !allSelected;
                ResultVisibleNames = allSelected
                    ? new List<string>()
                    : _allCustomRods.Where(r => _selectedSet.Contains(r.Name)).Select(r => r.Name).ToList();
                DialogResult = true;
                Close();
            }, 0, 7);
            saveBtn.BorderBrush = _theme.Green;
            saveBtn.FontWeight = FontWeights.Bold;
            saveBtn.Padding = new Thickness(16, 6, 16, 6);
            rightFoot.Children.Add(saveBtn);

            foot.Children.Add(rightFoot);
            Grid.SetRow(foot, 3);
            root.Children.Add(foot);

            Content = new Border
            {
                Background = _theme.BgCanvas,
                Padding = new Thickness(16, 14, 16, 14),
                Child = root
            };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) { DialogResult = false; Close(); } };
            RebuildChecklist();
        }

        private List<RodProfile> GetFilteredRods()
        {
            string q = (_searchBox != null ? _searchBox.Text : "").Trim();
            if (q.Length == 0) return _allCustomRods;
            return _allCustomRods.Where(r =>
                r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (r.Category ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        private void RebuildChecklist()
        {
            _grid.Children.Clear();
            var list = GetFilteredRods();
            for (int i = 0; i < list.Count; i++)
            {
                var rod = list[i];
                bool isChecked = _selectedSet.Contains(rod.Name);
                bool isActive = string.Equals(rod.Name, _activeRodName, StringComparison.OrdinalIgnoreCase);

                var card = new Border
                {
                    Background = isChecked ? _theme.AccentBg : _theme.BgInput,
                    BorderBrush = isChecked ? _theme.Accent : _theme.BorderSubtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(9, 7, 9, 7),
                    Margin = new Thickness(4),
                    Cursor = Cursors.Hand
                };

                var row = new DockPanel { LastChildFill = true };

                var checkBox = new Border
                {
                    Width = 16,
                    Height = 16,
                    CornerRadius = new CornerRadius(4),
                    Background = isChecked ? _theme.Accent : _theme.BgElevated,
                    BorderBrush = isChecked ? _theme.Accent : _theme.BorderStrong,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (isChecked)
                {
                    checkBox.Child = new TextBlock
                    {
                        Text = "✓",
                        Foreground = WpfBrushes.White,
                        FontSize = 10.5,
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                }
                DockPanel.SetDock(checkBox, Dock.Left);
                row.Children.Add(checkBox);

                var swatch = new Border
                {
                    Width = 10,
                    Height = 10,
                    CornerRadius = new CornerRadius(3),
                    Background = MacroTheme.FromRgbInt(rod.BoxColor1),
                    BorderBrush = _theme.BorderStrong,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(swatch, Dock.Left);
                row.Children.Add(swatch);

                if (isActive || (rod.Category != null && rod.Category.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    var badge = new Border
                    {
                        Background = isActive ? _theme.GreenBg : _theme.BgElevated,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1, 5, 1),
                        Margin = new Thickness(6, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    badge.Child = new TextBlock
                    {
                        Text = isActive ? "Active" : "Skin",
                        Foreground = isActive ? _theme.Green : _theme.TextMuted,
                        FontSize = 9.5,
                        FontWeight = FontWeights.SemiBold
                    };
                    DockPanel.SetDock(badge, Dock.Right);
                    row.Children.Add(badge);
                }

                row.Children.Add(new TextBlock
                {
                    Text = rod.Name,
                    Foreground = isChecked ? _theme.TextPrimary : _theme.TextSecondary,
                    FontWeight = isChecked ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = 11.8,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });

                card.Child = row;
                string capturedName = rod.Name;
                card.MouseLeftButtonDown += (s, e) =>
                {
                    if (_selectedSet.Contains(capturedName)) _selectedSet.Remove(capturedName);
                    else _selectedSet.Add(capturedName);
                    RebuildChecklist();
                };

                _grid.Children.Add(card);
            }

            _countPillText.Text = string.Format("Showing {0} / {1}", _selectedSet.Count, _allCustomRods.Count);
        }
    }
}
