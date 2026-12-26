using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// macOS-style Screenshot HUD (Ctrl+Shift+4): freezes the screen for clean area selection or
/// Space-toggled window capture, saves PNG + copies to clipboard, and shows a 5-second floating
/// draggable glass thumbnail in the bottom-right corner above the Dock.
/// </summary>
internal sealed class ScreenshotHud : Window
{
    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    static ScreenshotHud? s_open;

    readonly RECT _mon;
    readonly double _scale;
    readonly BitmapSource _screen;
    readonly CaptureCanvas _canvas;
    readonly List<(IntPtr Hwnd, Box Bounds)> _windows;
    bool _windowMode, _dragging;
    POINT _startPx;
    Box? _selection;

    ScreenshotHud(RECT mon, double scale, BitmapSource screen, List<(IntPtr, Box)> windows)
    {
        (_mon, _scale, _screen, _windows) = (mon, scale, screen, windows);
        Title = "Screenshot HUD";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = mon.Left / scale;
        Top = mon.Top / scale;
        Width = mon.Width / scale;
        Height = mon.Height / scale;
        Cursor = Cursors.Cross;

        _canvas = new CaptureCanvas(screen, scale);
        Content = _canvas;

        SourceInitialized += (_, _) =>
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            AddExStyle(h, WS_EX_TOOLWINDOW);
            SetWindowPos(h, HWND_TOPMOST, mon.Left, mon.Top, mon.Width, mon.Height, SWP_SHOWWINDOW);
        };
        PreviewKeyDown += OnKey;
        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, _) => Close();
        Closed += (_, _) =>
        {
            if (s_open == this) s_open = null;
            MemoryRelease.Soon();
        };
    }

    public static void Begin()
    {
        if (s_open is not null) { s_open.Close(); return; }
        RECT mon = PrimaryMonitor().monitor;
        if (mon.Width < 100 || mon.Height < 100) return;

        BitmapSource? snap = CapturePrimary(mon);
        if (snap is null) return;
        double scale = PrimaryScale();
        List<(IntPtr, Box)> windows = SnapshotWindows(mon);

        var hud = s_open = new ScreenshotHud(mon, scale, snap, windows);
        hud.Show();
        IntPtr h = new WindowInteropHelper(hud).Handle;
        if (GetForegroundWindow() != h) FocusWindow(h);
        hud.Activate();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        else if (e.Key == Key.Space && !_dragging)
        {
            e.Handled = true;
            _windowMode = !_windowMode;
            Cursor = _windowMode ? Cursors.Hand : Cursors.Cross;
            if (_windowMode) UpdateWindowHover();
            else { _selection = null; _canvas.Update(null, null, false); }
        }
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_windowMode)
        {
            UpdateWindowHover();
            if (_selection is { } box) Finish(box);
            else Close();
            return;
        }
        if (!GetCursorPos(out _startPx)) return;
        _dragging = true;
        CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (!GetCursorPos(out POINT p)) return;
        if (_windowMode)
        {
            UpdateWindowHover();
            return;
        }
        if (!_dragging)
        {
            _canvas.Update(null, new Point((p.X - _mon.Left) / _scale, (p.Y - _mon.Top) / _scale), false);
            return;
        }
        Box? local = ScreenshotPlan.Normalize(_startPx.X - _mon.Left, _startPx.Y - _mon.Top, p.X - _mon.Left, p.Y - _mon.Top);
        _selection = local;
        _canvas.Update(local, new Point((p.X - _mon.Left) / _scale, (p.Y - _mon.Top) / _scale), false);
    }

    void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        if (GetCursorPos(out POINT p))
            _selection = ScreenshotPlan.Normalize(_startPx.X - _mon.Left, _startPx.Y - _mon.Top, p.X - _mon.Left, p.Y - _mon.Top);
        if (_selection is { } box) Finish(box);
        else Close();
    }

    void UpdateWindowHover()
    {
        if (!GetCursorPos(out POINT p)) return;
        int lx = p.X - _mon.Left, ly = p.Y - _mon.Top;
        Box? hit = null;
        foreach (var (_, b) in _windows)
        {
            if (lx >= b.Left && lx < b.Right && ly >= b.Top && ly < b.Bottom) { hit = b; break; }
        }
        _selection = hit;
        _canvas.Update(hit, new Point(lx / _scale, ly / _scale), true);
    }

    void Finish(Box local)
    {
        int x = Math.Clamp(local.Left, 0, _screen.PixelWidth - 1);
        int y = Math.Clamp(local.Top, 0, _screen.PixelHeight - 1);
        int w = Math.Clamp(local.Right - x, 1, _screen.PixelWidth - x);
        int h = Math.Clamp(local.Bottom - y, 1, _screen.PixelHeight - y);

        var crop = new CroppedBitmap(_screen, new Int32Rect(x, y, w, h));
        crop.Freeze();
        Close();

        try { Clipboard.SetImage(crop); }
        catch (COMException e) { Log.Write(e); }

        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        string file = Path.Combine(dir, ScreenshotPlan.DefaultFileName(DateTime.Now));
        try
        {
            Directory.CreateDirectory(dir);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(crop));
            using var fs = File.Create(file);
            enc.Save(fs);
        }
        catch (Exception e) { Log.Write(e); return; }

        ScreenshotThumb.ShowNew(crop, file);
    }

    static BitmapSource? CapturePrimary(RECT mon)
    {
        IntPtr screenDc = LiveNative.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        IntPtr memDc = LiveNative.CreateCompatibleDC(screenDc);
        IntPtr hbmp = CreateCompatibleBitmap(screenDc, mon.Width, mon.Height);
        if (memDc == IntPtr.Zero || hbmp == IntPtr.Zero)
        {
            if (hbmp != IntPtr.Zero) DeleteObject(hbmp);
            if (memDc != IntPtr.Zero) LiveNative.DeleteDC(memDc);
            LiveNative.ReleaseDC(IntPtr.Zero, screenDc);
            return null;
        }
        IntPtr old = LiveNative.SelectObject(memDc, hbmp);
        try
        {
            if (!LiveNative.BitBlt(memDc, 0, 0, mon.Width, mon.Height, screenDc, mon.Left, mon.Top, LiveNative.SRCCOPY)) return null;
            BitmapSource bmp = Imaging.CreateBitmapSourceFromHBitmap(hbmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            LiveNative.SelectObject(memDc, old);
            DeleteObject(hbmp);
            LiveNative.DeleteDC(memDc);
            LiveNative.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    static List<(IntPtr, Box)> SnapshotWindows(RECT mon)
    {
        var list = new List<(IntPtr, Box)>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == AppResolver.OwnPid) return true;
            long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            if (Native.DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            string cls = ClassName(hwnd);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, 16) != 0) GetWindowRect(hwnd, out r);
            int l = Math.Clamp(r.Left - mon.Left, 0, mon.Width), t = Math.Clamp(r.Top - mon.Top, 0, mon.Height);
            int ri = Math.Clamp(r.Right - mon.Left, 0, mon.Width), b = Math.Clamp(r.Bottom - mon.Top, 0, mon.Height);
            if (ri - l >= 40 && b - t >= 40) list.Add((hwnd, new Box(l, t, ri, b)));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    static double PrimaryScale()
    {
        GetDpiForMonitor(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY), 0, out uint dpi, out _);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

    sealed class CaptureCanvas(BitmapSource screen, double scale) : FrameworkElement
    {
        static readonly Brush Veil = Ui.Brush(0x66, 0, 0, 0), PillBg = Ui.Brush(0xCC, 0x16, 0x16, 0x1A);
        static readonly Pen BorderPen = MakePen(Brushes.White, 1.5);
        static readonly Typeface PillFont = new(Ui.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        Box? _sel;
        Point? _cursor;
        bool _winMode;

        static Pen MakePen(Brush b, double t) { var p = new Pen(b, t); p.Freeze(); return p; }

        public void Update(Box? sel, Point? cursor, bool winMode)
        {
            (_sel, _cursor, _winMode) = (sel, cursor, winMode);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var all = new Rect(0, 0, ActualWidth, ActualHeight);
            dc.DrawImage(screen, all);
            if (_sel is { } s)
            {
                var cut = new Rect(s.Left / scale, s.Top / scale, s.Width / scale, s.Height / scale);
                var geom = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(cut));
                dc.DrawGeometry(Veil, null, geom);
                if (_winMode) dc.DrawRectangle(Theme.Of(Theme.Glass.Lit, 0.16), MakePen(Theme.Lit, 2), cut);
                else dc.DrawRectangle(null, BorderPen, cut);
            }
            else dc.DrawRectangle(Veil, null, all);

            if (_cursor is { } c)
            {
                string label = _sel is { } b
                    ? $"{b.Width} × {b.Height}"
                    : _winMode ? Say.It("Click a window (Space: area)", "Klik jendela (Spasi: area)") : Say.It("Drag area (Space: window)", "Tarik area (Spasi: jendela)");
                var ft = new FormattedText(label, Say.Culture, FlowDirection.LeftToRight, PillFont, 12, Brushes.White, scale);
                double pw = ft.Width + 14, ph = ft.Height + 8;
                double px = c.X + 16 + pw > ActualWidth ? c.X - pw - 12 : c.X + 16;
                double py = c.Y + 18 + ph > ActualHeight ? c.Y - ph - 12 : c.Y + 18;
                dc.DrawRoundedRectangle(PillBg, null, new Rect(px, py, pw, ph), 7, 7);
                dc.DrawText(ft, new Point(px + 7, py + 4));
            }
        }
    }
}

/// <summary>Floating 5-second glass thumbnail card after a screenshot, supporting click-to-open and drag-out.</summary>
internal sealed class ScreenshotThumb : GlassPanel
{
    static ScreenshotThumb? s_open;

    readonly BitmapSource _image;
    readonly string _filePath;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };
    Point _dragStart;
    bool _dragArmed;

    ScreenshotThumb(BitmapSource image, string filePath)
        : base("Screenshot", fromTop: false, takesFocus: false, radius: 14)
    {
        (_image, _filePath) = (image, filePath);
        _timer.Tick += (_, _) => { _timer.Stop(); Dismiss(false); };
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (s_open == this) s_open = null;
        };
        _timer.Start();
    }

    public static void ShowNew(BitmapSource image, string filePath)
    {
        s_open?.Dismiss(false);
        var thumb = s_open = new ScreenshotThumb(image, filePath);
        thumb.Present();
    }

    protected override Point Place(Size panel, Size screen)
    {
        RECT w = PrimaryMonitor().work;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        Box bounds = ScreenshotPlan.ThumbnailBounds(new Box(w.Left, w.Top, w.Right, w.Bottom), scale);
        return new Point(Math.Max(10, bounds.Right / scale - panel.Width), Math.Max(46, bounds.Bottom / scale - panel.Height));
    }

    protected override UIElement Build()
    {
        var preview = new Image { Source = _image, MaxWidth = 224, MaxHeight = 124, Stretch = Stretch.Uniform, Cursor = Cursors.Hand };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.HighQuality);
        var frame = new Border
        {
            Child = preview,
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Background = Ui.Brush(0x40, 0, 0, 0),
            ToolTip = Say.It("Drag to drop into another app, or click to open", "Tarik ke aplikasi lain, atau klik untuk membuka"),
        };
        frame.MouseLeftButtonDown += (_, e) => { _dragArmed = true; _dragStart = e.GetPosition(frame); };
        frame.MouseMove += (_, e) =>
        {
            if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed) return;
            Vector d = e.GetPosition(frame) - _dragStart;
            if (Math.Abs(d.X) < 6 && Math.Abs(d.Y) < 6) return;
            _dragArmed = false;
            _timer.Stop();
            try { DragDrop.DoDragDrop(frame, new DataObject(DataFormats.FileDrop, new[] { _filePath }), DragDropEffects.Copy); }
            catch { }
            _timer.Start();
        };
        frame.MouseLeftButtonUp += (_, _) =>
        {
            if (!_dragArmed) return;
            _dragArmed = false;
            Dismiss(false);
            Ui.Open(_filePath);
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Chip(Say.It("Copy", "Salin"), () => { try { Clipboard.SetImage(_image); } catch { } }));
        actions.Children.Add(Chip(Say.It("Folder", "Folder"), () => { Dismiss(false); Ui.Open(AppResolver.ExplorerPath, $"/select,\"{_filePath}\""); }));
        actions.Children.Add(Chip("✕", () => Dismiss(false)));

        var info = new TextBlock
        {
            Text = $"{_image.PixelWidth} × {_image.PixelHeight}",
            Foreground = Theme.Soft,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var bottom = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(actions, Dock.Right);
        bottom.Children.Add(actions);
        bottom.Children.Add(info);

        var stack = new StackPanel { Margin = new Thickness(10) };
        stack.Children.Add(frame);
        stack.Children.Add(bottom);
        return stack;
    }

    static ClickTarget Chip(string text, Action click)
    {
        var btn = new ClickTarget
        {
            AutomationName = text,
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Background = Theme.Control,
            Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = Theme.Ink },
            Invoked = click,
        };
        btn.MouseEnter += (_, _) => btn.Background = Theme.ControlHot;
        btn.MouseLeave += (_, _) => btn.Background = Theme.Control;
        btn.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return btn;
    }
}
