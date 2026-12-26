using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// Mission Control: every open window, side by side and scaled down, as live pictures drawn by
/// Windows itself (DWM thumbnails: no copies of the windows are kept in memory). Click a
/// window to go to it; Esc, the hot corner or a click on empty space goes back.
/// </summary>
internal sealed class MissionControl : FullScreenOverlay
{
    sealed class Shown
    {
        public IntPtr Window;
        public WindowPicture? Picture;
        public string Title = "", App = "";
        public Area Place;
        public Border Frame = null!;
    }

    readonly Canvas _canvas = new();
    readonly List<Shown> _shown = new();
    readonly List<(IntPtr Window, string Title, string App)> _windows;
    Shown? _hot;

    /// <summary>False when no open window is visible, so Mission Control does not show an empty blurred screen.</summary>
    public static bool HasWindows(WindowTracker tracker) => OpenWindows(tracker).Count > 0;

    static List<(IntPtr Window, string Title, string App)> OpenWindows(WindowTracker tracker)
    {
        // Windows that are on screen now, the most recently used first (the order Windows keeps).
        var apps = tracker.Apps.SelectMany(a => a.Windows.Select(w => (w, a.App.Name))).ToDictionary(x => x.w, x => x.Name);
        var list = new List<(IntPtr, string, string)>();
        EnumWindows((hwnd, _) =>
        {
            if (apps.TryGetValue(hwnd, out string? app) && IsWindowVisible(hwnd) && !IsIconic(hwnd)) list.Add((hwnd, WindowTitle(hwnd), app));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public MissionControl(WindowTracker tracker) : base("Mission Control")
    {
        _windows = OpenWindows(tracker);

        var root = new Grid { Background = Brushes.Transparent }; // so clicks on empty space reach it
        root.Children.Add(_canvas);
        Content = root;
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (Hit(e.GetPosition(_canvas)) is { } s) Go(s);
            else Dismiss();
        };
        root.MouseMove += (_, e) => SetHot(Hit(e.GetPosition(_canvas)));
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(Arrange));
        Closed += (_, _) =>
        {
            foreach (Shown s in _shown) s.Picture?.Dispose();
            _shown.Clear();
        };
    }

    void Arrange()
    {
        Size screen = ScreenDip(this);
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var sizes = new List<(double, double)>();
        var keep = new List<(IntPtr Window, string Title, string App)>();
        foreach (var w in _windows)
        {
            if (DwmGetWindowAttribute(w.Window, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, Marshal.SizeOf<RECT>()) != 0) GetWindowRect(w.Window, out r);
            if (r.Width < 40 || r.Height < 40) continue;
            sizes.Add((r.Width / scale, r.Height / scale));
            keep.Add(w);
        }
        // Room for each window's name below it.
        var space = new Area(56, 56, screen.Width - 112, screen.Height - 56 - 96);
        List<Area> places = ExposeLayout.Arrange(sizes, space, 48);
        for (int i = 0; i < keep.Count; i++)
        {
            var s = new Shown { Window = keep[i].Window, Title = keep[i].Title, App = keep[i].App, Place = places[i] };
            s.Frame = new Border
            {
                Width = s.Place.W + 10, Height = s.Place.H + 10, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(3),
                BorderBrush = Brushes.Transparent, Background = Ui.Brush(0x30, 0, 0, 0), IsHitTestVisible = false,
            };
            Canvas.SetLeft(s.Frame, s.Place.X - 5);
            Canvas.SetTop(s.Frame, s.Place.Y - 5);
            _canvas.Children.Add(s.Frame);
            var (name, wide) = NameLabel.Draw(s.Title.Length > 0 ? s.Title : s.App, Math.Max(120, s.Place.W) - 22, scale);
            var label = new Image { Source = name, Stretch = Stretch.None, IsHitTestVisible = false };
            Canvas.SetLeft(label, s.Place.X + (s.Place.W - wide) / 2 - NameLabel.Room(scale));
            Canvas.SetTop(label, s.Place.Bottom + 12 - NameLabel.Room(scale));
            _canvas.Children.Add(label);
            // Invisible control over the picture, so screen readers (and tests) can pick the window.
            Shown chosen = s;
            var target = new ClickTarget
            {
                AutomationName = s.Title.Length > 0 ? s.Title : s.App, Width = s.Place.W, Height = s.Place.H, Background = Brushes.Transparent,
                Invoked = () => Go(chosen),
            };
            Canvas.SetLeft(target, s.Place.X);
            Canvas.SetTop(target, s.Place.Y);
            _canvas.Children.Add(target);

            s.Picture = WindowPicture.Of(s.Window, Hwnd);
            s.Picture?.Show(new RECT
            {
                Left = (int)Math.Round(s.Place.X * scale), Top = (int)Math.Round(s.Place.Y * scale),
                Right = (int)Math.Round(s.Place.Right * scale), Bottom = (int)Math.Round(s.Place.Bottom * scale),
            });
            _shown.Add(s);
        }
        Log.Diag($"mission control: {_shown.Count} windows, {_shown.Count(s => s.Picture is not null)} live thumbnails");
    }

    Shown? Hit(Point p) => _shown.FirstOrDefault(s => p.X >= s.Place.X && p.X <= s.Place.Right && p.Y >= s.Place.Y && p.Y <= s.Place.Bottom);

    void SetHot(Shown? s)
    {
        if (s == _hot) return;
        if (_hot is not null) _hot.Frame.BorderBrush = Brushes.Transparent;
        _hot = s;
        if (s is not null) s.Frame.BorderBrush = Theme.Of(Theme.Scene.Dark.Lit);
    }

    void Go(Shown s) => Dismiss(() => FocusWindow(s.Window));

    void OnKey(object sender, KeyEventArgs e)
    {
        if (_shown.Count == 0) return;
        int i = _hot is null ? -1 : _shown.IndexOf(_hot);
        switch (e.Key)
        {
            case Key.Right or Key.Down or Key.Tab:
                SetHot(_shown[(i + 1) % _shown.Count]);
                break;
            case Key.Left or Key.Up:
                SetHot(_shown[(i - 1 + _shown.Count) % _shown.Count]);
                break;
            case Key.Enter or Key.Space when _hot is not null:
                Go(_hot);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
}
