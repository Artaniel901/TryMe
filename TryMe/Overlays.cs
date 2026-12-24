using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// A window that covers the main screen (Launchpad, Mission Control): opaque, so it is cheap to
/// draw, over a softened copy of the desktop picture. It closes on Esc or when another window
/// takes the focus, and its memory is released after closing.
/// </summary>
internal class FullScreenOverlay : Window
{
    protected IntPtr Hwnd { get; private set; }
    bool _closing;

    protected FullScreenOverlay(string title)
    {
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Ui.Font;
        FontSize = Ui.FontSize;
        UseLayoutRounding = true;
        Background = Wallpaper.Softened();
        Foreground = Light();
        SourceInitialized += (_, _) =>
        {
            Hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(Hwnd, WS_EX_TOOLWINDOW);
            int on = 1;
            _cloaked = DwmSetWindowAttribute(Hwnd, DWMWA_CLOAK, ref on, sizeof(int)) == 0;
            // Exactly the monitor, in pixels, whatever the scaling.
            RECT m = PrimaryMonitor().monitor;
            SetWindowPos(Hwnd, HWND_TOPMOST, m.Left, m.Top, m.Width, m.Height, SWP_NOACTIVATE);
        };
        // Kept invisible (cloaked) until its first frame is drawn: on the CPU a full-screen frame takes
        // about 150 ms, and showing it half-drawn reads as a stutter. Then the opening motion starts.
        ContentRendered += (_, _) => Reveal();
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            e.Handled = true;
            if (EscapeCloses()) Dismiss();
        };
        Closed += (_, _) => MemoryRelease.Soon();
    }

    /// <summary>The text on it: always the light ink, in light mode too, for the picture is always darkened.</summary>
    protected static Brush Light(double alpha = 1) => Theme.Of(Theme.Scene.Dark.Ink, alpha);

    const int DWMWA_CLOAK = 13;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    bool _cloaked, _revealed;

    void Reveal()
    {
        if (_revealed) return;
        _revealed = true;
        Revealed(); // first, while still invisible: any preparation it does is never seen half-done
        bool fade = FadesIn && _cloaked;
        if (fade)
        {
            // The finished frame fades in through the desktop compositor (on the graphics card): the
            // window is never drawn again for it, so the fade runs at full frame rate.
            AddExStyle(Hwnd, WS_EX_LAYERED);
            SetLayeredWindowAttributes(Hwnd, 0, 0, LWA_ALPHA);
        }
        if (_cloaked)
        {
            int off = 0;
            DwmSetWindowAttribute(Hwnd, DWMWA_CLOAK, ref off, sizeof(int));
            _cloaked = false;
        }
        if (fade) StartFade();
    }

    /// <summary>Fade the whole window in after its first frame (Launchpad).</summary>
    protected virtual bool FadesIn => false;
    public const int FadeMs = 200;

    void StartFade()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int steps = 0; double last = 0, worst = 0;
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(8) };
        timer.Tick += (_, _) =>
        {
            double t = Math.Min(1, clock.Elapsed.TotalMilliseconds / FadeMs);
            double eased = 1 - Math.Pow(1 - t, 3);
            if (_closing) { timer.Stop(); return; }
            SetLayeredWindowAttributes(Hwnd, 0, (byte)Math.Round(eased * 255), LWA_ALPHA);
            double now = clock.Elapsed.TotalMilliseconds;
            steps++; worst = Math.Max(worst, now - last); last = now;
            if (t >= 1) { timer.Stop(); Faded($"{steps} steps in {now:0} ms, longest step {worst:0} ms"); }
        };
        timer.Start();
    }

    /// <summary>The fade has finished (for diagnostics).</summary>
    protected virtual void Faded(string detail) { }

    const int LWA_ALPHA = 2;
    const long WS_EX_LAYERED = 0x80000;
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    /// <summary>The first frame is drawn and about to be shown: start any opening motion here, not before.</summary>
    protected virtual void Revealed() { }

    /// <summary>Esc closes, unless the overlay first uses it (e.g. to clear a search).</summary>
    protected virtual bool EscapeCloses() => true;

    /// <summary>Screen size in device-independent units.</summary>
    protected static Size ScreenDip(Visual v)
    {
        RECT m = PrimaryMonitor().monitor;
        DpiScale dpi = VisualTreeHelper.GetDpi(v);
        return new Size(m.Width / dpi.DpiScaleX, m.Height / dpi.DpiScaleY);
    }

    public void Present()
    {
        RECT m = PrimaryMonitor().monitor;
        Left = m.Left;
        Top = m.Top;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        Show();
        // Never left invisible over the screen, even if the first-frame event does not come.
        var guard = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        guard.Tick += (_, _) => { guard.Stop(); Reveal(); };
        guard.Start();
        if (GetForegroundWindow() != Hwnd && !SetForegroundWindow(Hwnd)) FocusWindow(Hwnd);
        Activate();
    }

    /// <summary>Close, optionally running an action (open an app, focus a window) once gone.</summary>
    public void Dismiss(Action? then = null)
    {
        if (_closing) return;
        _closing = true;
        Close();
        then?.Invoke();
    }
}

/// <summary>The desktop picture, small and blurred by scaling, as the background of overlays.</summary>
internal static class Wallpaper
{
    /// <summary>Whether the user's own Windows wallpaper is dark behind the Menu Bar.</summary>
    public static bool IsDark()
    {
        string? path = Path();
        DateTime changed = path is null ? default : File.GetLastWriteTimeUtc(path);
        if (s_judged is { } last && last.Path == path && last.Changed == changed) return last.Dark; // the same picture as before
        bool dark = Judge(path);
        s_judged = (path, changed, dark);
        return dark;
    }

    static (string? Path, DateTime Changed, bool Dark)? s_judged;

    static bool Judge(string? path)
    {
        try
        {
            if (path is not null)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 64;
                image.UriSource = new Uri(path);
                image.EndInit();
                var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                int w = pixels.PixelWidth, rows = Math.Max(1, pixels.PixelHeight / 12); // the strip behind the bar
                byte[] data = new byte[w * 4 * rows];
                pixels.CopyPixels(new Int32Rect(0, 0, w, rows), data, w * 4, 0);
                double sum = 0;
                for (int i = 0; i < data.Length; i += 4) sum += 0.114 * data[i] + 0.587 * data[i + 1] + 0.299 * data[i + 2];
                return sum / (w * rows) < 150;
            }
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FormatException
                                      or ArgumentException or COMException) { }
        uint c = GetSysColor(1); // desktop colour, 0x00BBGGRR
        return 0.299 * (c & 0xFF) + 0.587 * ((c >> 8) & 0xFF) + 0.114 * ((c >> 16) & 0xFF) < 150;
    }

    /// <summary>The picture on the desktop now: the first one of the video, or the user's own wallpaper.</summary>
    static string? Shown() => Theme.Scene.Id is { Length: > 0 } video ? LiveDesktop.FileOf(video, ".jpg") : Path();

    public static string? Path()
    {
        var path = new StringBuilder(520);
        return SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)path.Capacity, path, 0) && path.Length > 0 && File.Exists(path.ToString())
            ? path.ToString()
            : null;
    }

    public static Brush Softened()
    {
        var group = new DrawingGroup();
        Brush veil = Theme.Of(Theme.Scene.Dark.Fill, 0.63); // even over a white picture the light text keeps 4.5 : 1
        try
        {
            if (Shown() is { } path)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.DecodePixelWidth = 48; // tiny on purpose: stretched, it is a soft blur that costs no memory
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
                brush.Freeze();
                group.Children.Add(new GeometryDrawing(brush, null, new RectangleGeometry(new Rect(0, 0, 16, 10))));
            }
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FormatException
                                      or ArgumentException or COMException) { }
        if (group.Children.Count == 0) group.Children.Add(new GeometryDrawing(Ui.Brush(0xFF, 0x2B, 0x33, 0x4A), null, new RectangleGeometry(new Rect(0, 0, 16, 10))));
        group.Children.Add(new GeometryDrawing(veil, null, new RectangleGeometry(new Rect(0, 0, 16, 10))));
        // Drawn once into a small finished picture: as a live drawing it was built again for every
        // frame of an opening animation (70-90 ms a frame on the CPU). A blur scaled up stays smooth.
        const int w = 320, h = 200; // 250 KB; a screen-sized copy (measured) cost 31 MB more and was no smoother
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(w / 16.0, h / 10.0));
            dc.DrawDrawing(group);
        }
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        var picture = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        picture.Freeze();
        var result = new ImageBrush(picture) { Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(result, BitmapScalingMode.Linear);
        result.Freeze();
        return result;
    }
}
