using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>One cell of the Dock: an app, the separator, or the Recycle Bin.</summary>
internal sealed class DockItem
{
    public string Key = "", Target = "", Name = "";
    public bool Pinned, IsTrash, IsSeparator, IsLaunchpad, IsCalendar, IsDownloads;
    /// <summary>Built into the Dock: cannot be dragged, unpinned or replaced.</summary>
    public bool Fixed => IsTrash || IsLaunchpad || IsCalendar || IsDownloads;
    public List<IntPtr> Windows = new();
    public ImageSource? Icon;
    public bool Running => Windows.Count > 0;
    /// <summary>Bouncing while the app starts: when it began (Stopwatch ticks, 0 = still) and when to land (seconds).</summary>
    public long BounceStart;
    public double BounceEnd = double.MaxValue;

    /// <summary>The same item with its app closed.</summary>
    public DockItem AtRest()
    {
        var item = (DockItem)MemberwiseClone();
        (item.Windows, item.BounceStart) = (new List<IntPtr>(), 0);
        return item;
    }
}

/// <summary>
/// The Dock. One transparent window draws the plate, icons, dots and the name label; a second
/// click-through window underneath supplies the blur, cut to the plate. Pixels that are
/// fully transparent let clicks through to whatever is behind.
/// </summary>
internal sealed class DockWindow : Window
{
    const double Gap = 12, SepCell = 21, LabelGap = 19, PeekAfter = 0.38;
    const uint AppBarMsg = WM_APP + 3;
    const string TrashTarget = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    static readonly Brush Hit = Ui.Brush(1, 0, 0, 0), Placeholder = Ui.Brush(0x55, 0, 0, 0);
    static readonly Typeface LabelFace = new(Ui.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        BadgeFace = new(Ui.Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    /// <summary>How far above the bottom of the screen the panels over the Dock stand.</summary>
    public static double Above { get; private set; } = 98;

    readonly Settings _settings;
    readonly WindowTracker _tracker;
    readonly Panels _panels;
    readonly Action _openSettings;
    /// <summary>Opens Launchpad; set by the app.</summary>
    public Action? OpenLaunchpad;
    /// <summary>Restores a minimized window with a smooth scale animation from its Dock icon; return true if handled.</summary>
    public Func<IntPtr, Box, bool>? OnRestore;
    readonly Backdrop _backdrop;
    readonly GlassLine _line = new();
    readonly DockVisual _visual;
    readonly List<DockItem> _items = new();
    readonly DockItem _separator = new() { Key = "|sep", IsSeparator = true };
    readonly DockItem _trash = new() { Key = "|trash", Name = "Recycle Bin", Target = TrashTarget, IsTrash = true };
    readonly DockItem _launchpad = new() { Key = "|launchpad", Name = "Launchpad", IsLaunchpad = true };
    readonly DockItem _calendar = new() { Key = "|calendar", IsCalendar = true };
    readonly DockItem _downloads = new() { Key = "|downloads", IsDownloads = true };
    readonly Dictionary<string, (BitmapSource Picture, double Width)> _labels = new();
    string _day = "";
    int _fresh; // on the badge of Downloads
    readonly DispatcherTimer _trashTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    readonly DockPeek _peek = new();
    long _restedSince; // when the mouse came to the icon under it (Stopwatch ticks)

    IntPtr _hwnd;
    AppBar? _appBar;
    bool _hidden, _looping, _menuOpen, _trashFull, _trashSeen, _renewed;
    int _menuToken, _hover = -1, _iconPx, _leftPx, _topPx, _bottomPx;
    (double, double, double) _glass;
    long _lastTick, _watchTick;
    readonly DockPress<DockItem> _press = new();
    bool _dragging => _press.Dragging;
    // Mouse messages alone cannot be trusted to wake the Dock: another app may hold the mouse
    // or sit above it for a moment. A slow check of the cursor and the press covers that.
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(150) };

    // Geometry in device-independent units. Edges are measured from the plate's resting left side.
    double _scale = 1, _t = 48, _pitch, _plateH, _botPad, _reach, _radius, _gain, _w, _winW, _winH, _x0;
    double[] _edges = { 0 }, _mapped = { 0 };
    // TRYME_DIAG only: how far any icon edge moved in one frame during this animation run.
    double[]? _diagPrev;
    double _diagStep, _diagSlow;
    int _diagFrames;
    double _plateLeft, _plateRight;
    // Animation state: a = how far magnification has come in (0..1), slide = how far the Dock is pushed down.
    double _a, _cursorU, _slide, _slideTarget, _away;

    internal IReadOnlyList<DockItem> Items => _items;

    public DockWindow(Settings settings, WindowTracker tracker, Panels panels, Action openSettings)
    {
        (_settings, _tracker, _panels, _openSettings) = (settings, tracker, panels, openSettings);
        Title = "Dock";
        _backdrop = new Backdrop("Dock backdrop");
        Shell(this);
        Content = _visual = new DockVisual(this);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            AddExStyle(_hwnd, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
            HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
            _appBar = new AppBar(_hwnd, ABE_BOTTOM, AppBarMsg);
            Rebuild();
            CheckTrash();
            CountDownloads();
            _trashTimer.Start();
            _watchTick = Stopwatch.GetTimestamp();
            _watch.Start();
        };
        _trashTimer.Tick += (_, _) => { CheckTrash(); CheckDay(); };
        _panels.Downloads.Changed += CountDownloads;
        Theme.Changed += () =>
        {
            _labels.Clear();
            EndPeek();
            _backdrop.CastShadow(_scale);
            _visual.InvalidateVisual();
        };
        _watch.Tick += (_, _) => Watch();
        // A window that took "always on top" after us would cover the Dock: step back in front.
        _tracker.ActiveChanged += () =>
        {
            if (!_hidden && !_menuOpen && !PopupWindow.IsOpen && _hwnd != IntPtr.Zero)
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        };
        _tracker.AppsChanged += Rebuild;
        _settings.Changed += Rebuild;
    }

    static void Shell(Window window)
    {
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = Brushes.Transparent;
        window.ResizeMode = ResizeMode.NoResize;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
        window.Topmost = true;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = 0;
        window.Top = -200; // parked off-screen until the first layout
        window.Width = 100;
        window.Height = 100;
    }

    /// <summary>Its two windows, made now if there are none yet.</summary>
    public IntPtr[] Handles
    {
        get
        {
            var window = new WindowInteropHelper(this) { Owner = _backdrop.Handle }; // keeps the blur directly beneath the icons
            return [_backdrop.Handle, window.EnsureHandle()];
        }
    }

    public void ShowDock()
    {
        _ = Handles;
        Show();
        _backdrop.Show(true);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg == WM_MOUSEACTIVATE)
        {
            handled = true;
            return MA_NOACTIVATE;
        }
        if ((uint)msg == AppBarMsg && (int)wParam.ToInt64() == ABN_POSCHANGED) Dispatcher.BeginInvoke(Layout);
        return IntPtr.Zero;
    }

    /// <summary>The work area, display or scaling changed.</summary>
    public void Relayout() => Layout();

    /// <summary>Explorer restarted and forgot the reserved strip.</summary>
    public void OnShellRestarted()
    {
        _appBar?.Forget();
        Layout();
    }

    /// <summary>Hide while another app is fullscreen.</summary>
    public void SetHidden(bool hidden)
    {
        if (hidden == _hidden) return;
        _hidden = hidden;
        if (hidden)
        {
            StopLoop();
            EndPeek();
            _trashTimer.Stop();
            if (_menuOpen) PopupWindow.CloseAll(false);
            Hide();
            _backdrop.Show(false);
            return;
        }
        _backdrop.Show(true);
        Show();
        _trashTimer.Start();
        Layout();
    }

    public void Cleanup()
    {
        StopLoop();
        EndPeek();
        _trashTimer.Stop();
        _watch.Stop();
        _appBar?.Remove();
        _backdrop.Dispose();
        _panels.Downloads.Changed -= CountDownloads;
    }

    // ---- contents ---------------------------------------------------------

    /// <summary>Pinned apps in their saved order, then other running apps, then the Recycle Bin.</summary>
    void Rebuild()
    {
        if (_hwnd == IntPtr.Zero) return;
        if (_dragging) return; // the drop rebuilds
        Dictionary<string, DockItem> old = _items.Where(i => !i.IsSeparator && !i.Fixed).ToDictionary(i => i.Key);
        IReadOnlyList<RunningApp> apps = _tracker.Apps;
        var seen = new HashSet<string>();
        _items.Clear();
        foreach (PinnedApp pin in _settings.Pinned ?? new List<PinnedApp>())
        {
            if (!seen.Add(pin.Key)) continue;
            DockItem item = old.GetValueOrDefault(pin.Key) ?? new DockItem { Key = pin.Key, Target = pin.Target, Name = pin.Name };
            item.Pinned = true;
            item.Windows = apps.FirstOrDefault(a => a.App.Key == pin.Key)?.Windows.ToList() ?? new List<IntPtr>();
            if (item.Running) StopBounce(item); // its window is up: land
            _items.Add(item);
        }
        foreach (RunningApp app in apps)
        {
            if (!seen.Add(app.App.Key)) continue;
            DockItem item = old.GetValueOrDefault(app.App.Key) ?? new DockItem { Key = app.App.Key, Target = app.App.Target, Name = app.App.Name };
            item.Pinned = false;
            item.Windows = app.Windows.ToList();
            if (item.Running) StopBounce(item);
            _items.Add(item);
        }
        _items.Insert(Math.Min(1, _items.Count), _launchpad); // after File Explorer, as Launchpad follows Finder
        _items.Add(_separator);
        CheckDay();
        _downloads.Name = Say.It("Downloads", "Unduhan");
        CountDownloads();
        _items.Add(_calendar);
        _items.Add(_downloads);
        _items.Add(_trash);
        Layout();
    }

    void SavePins()
    {
        _settings.Pinned = _items.Where(i => i.Pinned && !i.IsSeparator && !i.Fixed)
            .Select(i => new PinnedApp { Key = i.Key, Target = i.Target, Name = i.Name }).ToList();
        _settings.Save();
    }

    void LoadIcons()
    {
        // Loaded at the size of a fully magnified icon, so growing never shows a blurry upscale.
        int px = Math.Min(256, (int)Math.Ceiling(_t * (1 + _gain) * _scale / 16) * 16);
        if (px != _iconPx)
        {
            _iconPx = px;
            foreach (DockItem item in _items) item.Icon = null;
        }
        foreach (DockItem item in _items)
            if (item.Icon is null && !item.IsSeparator)
                item.Icon = item.IsLaunchpad ? Art.LaunchpadIcon(px) : item.IsCalendar ? Art.CalendarIcon(px, _day, DateTime.Today.Day.ToString(CultureInfo.InvariantCulture))
                    : item.IsDownloads ? Art.DownloadsIcon(px) : item.IsTrash && _trashSeen ? Icons.Get(item.Target, px)
                    : _renewed ? Icons.GetStored(item.Target, px) : Icons.GetLast(item.Target, px);
    }

    /// <summary>The start took the icons of last time; meanwhile an app may have got a new one.</summary>
    public async void RenewIcons()
    {
        _renewed = true;
        int px = _iconPx;
        foreach (DockItem item in _items.Where(i => !i.Fixed && !i.IsSeparator).ToList())
        {
            ImageSource? fresh = await Task.Run(() => Icons.Fetch(item.Target, px));
            if (fresh is not null && px == _iconPx) item.Icon = fresh;
        }
        _visual.InvalidateVisual();
        MemoryRelease.Soon();
    }

    /// <summary>The Calendar icon shows today, in the language of now.</summary>
    void CheckDay()
    {
        DateTime today = DateTime.Today;
        string name = Say.It("Calendar, ", "Kalender, ") + today.ToString("ddd d", Say.Culture);
        if (name == _calendar.Name) return;
        (_calendar.Name, _day, _calendar.Icon) = (name, today.ToString("ddd", Say.Culture), null);
        if (_iconPx == 0) return;
        LoadIcons();
        _visual.InvalidateVisual();
    }

    /// <summary>The badge counts what came since the user last looked.</summary>
    async void CountDownloads()
    {
        DateTime seen = _settings.DownloadsSeen;
        int fresh = await Task.Run(() => Downloads.Fresh(_panels.Downloads.Read(), seen));
        if (fresh == _fresh) return;
        _fresh = fresh;
        _visual.InvalidateVisual();
    }

    /// <summary>The number on Downloads, 0 = none.</summary>
    internal int Fresh => _fresh;

    /// <summary>The Recycle Bin icon shows whether there is anything in it.</summary>
    async void CheckTrash()
    {
        bool full = await Task.Run(() =>
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            return SHQueryRecycleBin(null, ref info) == 0 && info.i64NumItems > 0;
        });
        if (full == _trashFull && _trashSeen) return;
        (_trashFull, _trashSeen) = (full, true);
        _trash.Icon = null;
        LoadIcons();
        _visual.InvalidateVisual();
    }

    // ---- geometry ---------------------------------------------------------

    void Measure(double iconSize)
    {
        _t = iconSize;
        _pitch = Math.Round(iconSize * 1.18);
        _plateH = Math.Round(iconSize * 1.5);
        _botPad = Math.Round(iconSize * 15 / 48);
        _reach = iconSize * 160 / 48;
        _radius = _plateH * 22 / 72;
        _edges = new double[_items.Count + 1];
        _mapped = new double[_items.Count + 1];
        double side = iconSize * 9.5 / 48, x = side;
        for (int i = 0; i < _items.Count; i++)
        {
            _edges[i] = x;
            x += _items[i].IsSeparator ? SepCell : _pitch;
        }
        _edges[_items.Count] = x;
        _w = x + side;
    }

    /// <summary>Everything that follows from the items, the settings and the display. The size is that of the window, in pixels.</summary>
    (int Width, int Height) Arrange(RECT monitor)
    {
        _gain = _settings.Magnification - 1;
        double room = monitor.Width / _scale - 40;
        Measure(_settings.IconSize);
        if (_w > room) Measure(Math.Floor(_settings.IconSize * room / _w)); // too many icons: shrink them to fit
        LoadIcons();

        // Room for the widened plate, the tallest icon and the name label above it.
        int wpx = (int)Math.Ceiling((_w + _gain * _reach + 140) * _scale);
        int hpx = (int)Math.Ceiling((Gap + _botPad + _t * (1 + _gain) + LabelGap + NameLabel.Height + NameLabel.Room(_scale)) * _scale);
        _winW = wpx / _scale;
        _winH = hpx / _scale;
        _x0 = Math.Round((_winW - _w) / 2 * _scale) / _scale;
        return (wpx, hpx);
    }

    /// <summary>Size and place both windows for the current items, settings and display.</summary>
    void Layout()
    {
        if (_hwnd == IntPtr.Zero || _hidden || _appBar is null) return;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (scale != _scale)
        {
            _scale = scale;
            _labels.Clear();
        }
        RECT monitor = PrimaryMonitor().monitor;
        var (wpx, hpx) = Arrange(monitor);

        int bottom;
        if (_settings.DockAutoHide)
        {
            _appBar.Remove(); // a hidden Dock keeps no screen space for itself
            bottom = PrimaryMonitor().work.Bottom;
        }
        else bottom = _appBar.Reserve((int)Math.Round((Gap + _plateH + 4) * scale)).Bottom;
        _leftPx = monitor.Left + (monitor.Width - wpx) / 2;
        _bottomPx = bottom;
        _topPx = bottom - hpx;
        Above = Gap + _plateH + 14;
        _backdrop.Place(_leftPx, _topPx, wpx, hpx);
        _backdrop.CastShadow(scale);
        SetWindowPos(_hwnd, HWND_TOPMOST, _leftPx, _topPx, wpx, hpx, SWP_NOACTIVATE);

        if (!_settings.DockAutoHide) _slide = _slideTarget = 0;
        _cursorU = Math.Clamp(_cursorU, 0, _w);
        _hover = -1;
        EndPeek();
        MapEdges();
        _glass = default;
        UpdateBackdrop();
        _visual.InvalidateVisual();
        ResetPeers();
        StartLoop();
    }

    void MapEdges()
    {
        double gain = _gain * _a;
        for (int i = 0; i < _edges.Length; i++) _mapped[i] = _x0 + DockMath.Map(_edges[i], _cursorU, gain, _reach);
        // On whole pixels, so the glass, its tint and its line of light always meet.
        _plateLeft = Snap(_x0 + DockMath.Map(0, _cursorU, gain, _reach));
        _plateRight = Snap(_x0 + DockMath.Map(_w, _cursorU, gain, _reach));
    }

    double PlateBottom => _winH - Gap + _slide;
    double Snap(double value) => Math.Round(value * _scale) / _scale;

    /// <summary>Where icon i is drawn. Its bottom stays on the baseline, so growth rises upwards.</summary>
    Rect IconRect(int i)
    {
        double baseline = PlateBottom - _botPad;
        double x1 = _mapped[i], cell = _mapped[i + 1] - x1, size = _t * cell / _pitch;
        if (_a != 0) return new Rect(x1 + (cell - size) / 2, baseline - size, size, size);
        size = Snap(size); // at rest, sit on whole pixels so icons are crisp
        return new Rect(Snap(x1 + (cell - size) / 2), Snap(baseline) - size, size, size);
    }

    internal Rect ScreenRectPx(DockItem item)
    {
        int i = _items.IndexOf(item);
        if (i < 0) return Rect.Empty;
        Rect r = IconRect(i);
        return new Rect(_leftPx + r.X * _scale, _topPx + r.Y * _scale, r.Width * _scale, r.Height * _scale);
    }

    Rect ScreenRectDip(DockItem item)
    {
        Rect r = ScreenRectPx(item);
        return new Rect(r.X / _scale, r.Y / _scale, r.Width / _scale, r.Height / _scale);
    }

    /// <summary>Keep the blur exactly under the plate.</summary>
    void UpdateBackdrop()
    {
        double bottom = PlateBottom;
        var glass = (_plateLeft * _scale, (bottom - _plateH) * _scale, (_plateRight - _plateLeft) * _scale);
        if (glass == _glass) return;
        _glass = glass;
        _backdrop.Shape(glass.Item1, glass.Item2, glass.Item3, _plateH * _scale, _radius * _scale);
    }

    // ---- drawing ----------------------------------------------------------

    internal void Render(DrawingContext dc)
    {
        if (_items.Count == 0 || _winW == 0) return;
        DrawPlate(dc, _line);
        for (int i = 0; i < _items.Count; i++) DrawItem(dc, i);
        if (LabelIndex is int labelled) DrawLabel(dc, labelled);
        if (_settings.DockAutoHide) dc.DrawRectangle(Hit, null, new Rect(_x0, _winH - 2, _w, 2)); // edge that brings the Dock back
    }

    Rect Plate => new(_plateLeft, PlateBottom - _plateH, _plateRight - _plateLeft, _plateH);

    void DrawPlate(DrawingContext dc, GlassLine line)
    {
        dc.DrawRoundedRectangle(_backdrop.Works ? Theme.Plate : Theme.Solid, null, Plate, _radius, _radius);
        line.Draw(dc, Plate, _radius, _scale);
    }

    void DrawItem(DrawingContext dc, int i)
    {
        DockItem item = _items[i];
        double x1 = _mapped[i], x2 = _mapped[i + 1], mid = (x1 + x2) / 2, bottom = PlateBottom;
        if (item.IsSeparator)
        {
            double hair = Math.Max(1, Math.Round(_scale, MidpointRounding.AwayFromZero)) / _scale;
            dc.DrawRectangle(Theme.Rule, null, new Rect(Snap(mid - hair / 2), Snap(Plate.Y + _plateH * 16 / 72), hair, Snap(_plateH / 2)));
            return;
        }
        Rect r = IconRect(i);
        dc.DrawRectangle(Hit, null, new Rect(x1, r.Y, x2 - x1, bottom - r.Y)); // icons taller than the plate stay clickable
        if (_dragging && item == _press.Item) r.Offset(0, -6);
        r.Offset(0, -BounceOffset(item));
        if (item.Icon is { } icon)
        {
            // Keep the icon's own proportions inside its square.
            double fit = Math.Min(r.Width / icon.Width, r.Height / icon.Height);
            double w = icon.Width * fit, h = icon.Height * fit;
            dc.DrawImage(icon, new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
        }
        else if (r.Height >= 2)
        {
            // No icon to show: the app behind this pin is gone. (A cell that is just appearing
            // has no height yet; text of size 0 would throw and cut the rest of the frame.)
            dc.DrawRoundedRectangle(Placeholder, null, r, r.Width * 0.22, r.Width * 0.22);
            var mark = new FormattedText("?", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelFace, r.Height * 0.62, Brushes.White, _scale);
            dc.DrawText(mark, new Point(r.X + (r.Width - mark.Width) / 2, r.Y + (r.Height - mark.Height) / 2));
        }
        if (item.Running) dc.DrawEllipse(Theme.Ink, null, new Point(mid, bottom - 6), 2, 2);
        if (item.IsDownloads && _fresh > 0) DrawBadge(dc, r);
    }

    // ---- the start --------------------------------------------------------

    /// <summary>
    /// The Dock as it stands after a sign-in, for <see cref="StartPicture"/>: what is pinned, no app
    /// open, the mouse elsewhere. The plate and each icon apart, so that an icon can hop when it is clicked.
    /// </summary>
    public void Rest(StartSheet to)
    {
        if (_settings.DockAutoHide || _hwnd == IntPtr.Zero)
        {
            to.Add(0);
            return;
        }
        DockItem[] now = _items.ToArray();
        (double a, double slide) = (_a, _slide);
        RECT monitor = PrimaryMonitor().monitor;
        _items.Clear();
        _items.AddRange(now.Where(i => i.Pinned || i.Fixed || i.IsSeparator).Select(i => i.AtRest()));
        (_a, _slide) = (0, 0);
        try
        {
            var (wide, high) = Arrange(monitor);
            MapEdges();
            to.Add(1, monitor.Left + (monitor.Width - wide) / 2, _bottomPx - high, wide, high);
            _backdrop.Rest(to, Plate, _radius, _scale);
            Cut Part(Rect part, Action<DrawingContext> draw)
            {
                var visual = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
                using (DrawingContext dc = visual.RenderOpen()) draw(dc);
                int x = (int)Math.Floor(part.X * _scale), y = (int)Math.Floor(part.Y * _scale);
                return StartPicture.Draw(visual, new Int32Rect(x, y, (int)Math.Ceiling(part.Right * _scale) - x, (int)Math.Ceiling(part.Bottom * _scale) - y), _scale);
            }
            to.Add(Part(Plate, dc =>
            {
                DrawPlate(dc, new GlassLine());
                for (int i = 0; i < _items.Count; i++)
                    if (_items[i].IsSeparator) DrawItem(dc, i);
            }));
            to.AddReal(BounceHeight * _t * _scale);
            to.AddReal(BouncePeriod);
            to.Add(_items.Count(i => !i.IsSeparator));
            for (int i = 0; i < _items.Count; i++)
            {
                DockItem item = _items[i];
                if (item.IsSeparator) continue;
                Rect icon = IconRect(i), around = Rect.Inflate(icon, 9, 9); // the badge stands out a little
                to.Add((int)Math.Round(_mapped[i] * _scale), (int)Math.Round(_mapped[i + 1] * _scale));
                var (file, words) = item.IsTrash ? (AppResolver.ExplorerPath, "shell:RecycleBinFolder") : item.Fixed ? ("", "") : Command(item);
                to.Add(file);
                to.Add(words);
                to.Add(item.IsCalendar ? StartPicture.Days.Count() : 1);
                foreach (DateTime? day in item.IsCalendar ? StartPicture.Days.Cast<DateTime?>() : [null])
                {
                    if (day is { } date) item.Icon = Art.CalendarIcon(_iconPx, date.ToString("ddd", Say.Culture), date.Day.ToString(CultureInfo.InvariantCulture));
                    to.Add(day is { } known ? StartPicture.Number(known) : 0);
                    to.Add(Part(new Rect(around.X, around.Y, around.Width, PlateBottom - around.Y), dc => DrawItem(dc, i)));
                }
            }
        }
        finally
        {
            _items.Clear();
            _items.AddRange(now);
            (_a, _slide) = (a, slide);
            Arrange(monitor);
            MapEdges();
        }
    }

    /// <summary>A click on something that the picture of the Dock could not open itself.</summary>
    /// <param name="number">Which one in the picture; apps that are open but not pinned do not count.</param>
    public void PressResting(int number)
    {
        if (_items.Where(i => i.Pinned || i.Fixed).ElementAtOrDefault(number) is { Fixed: true } item) Activate(item);
    }

    /// <summary>The item whose name is showing above it, if any.</summary>
    int? LabelIndex => _hover >= 0 && _hover < _items.Count && !_dragging && !_menuOpen && !_items[_hover].IsSeparator && _peek.Item is null ? _hover : null;

    internal bool ShowsLabel(DockItem item) => LabelIndex is int i && _items[i] == item;
    internal bool ShowsWindows(DockItem item) => _peek.Item == item;

    /// <summary>After a moment on a running app its windows show in place of its name.</summary>
    void Peek(long now)
    {
        if (_hover < 0 || !_items[_hover].Running || _press.Item is not null) return;
        Rect icon = IconRect(_hover);
        double middle = _leftPx + (icon.X + icon.Width / 2) * _scale, bottom = _topPx + (icon.Y - LabelGap) * _scale;
        if (_peek.Item is not null) _peek.Place(middle, bottom);
        else if (_restedSince != 0 && (now - _restedSince) / (double)Stopwatch.Frequency >= PeekAfter)
        {
            if (_peek.Show(_items[_hover], middle, bottom, _scale)) _visual.InvalidateVisual();
            else _restedSince = 0;
        }
    }

    /// <param name="again">Whether they come back when the mouse stays where it is.</param>
    void EndPeek(bool again = true)
    {
        _peek.Hide();
        _restedSince = again ? Stopwatch.GetTimestamp() : 0;
    }

    void DrawLabel(DrawingContext dc, int index)
    {
        string name = _items[index].Name;
        if (!_labels.TryGetValue(name, out var label)) _labels[name] = label = NameLabel.Draw(name, 320, _scale);
        Rect icon = IconRect(index);
        // At least 8 from the sides of the screen.
        RECT screen = PrimaryMonitor().monitor;
        double least = Math.Max(2, (screen.Left - _leftPx) / _scale + 8), most = Math.Min(_winW - 2, (screen.Right - _leftPx) / _scale - 8) - label.Width;
        double x = Math.Clamp(icon.X + (icon.Width - label.Width) / 2, least, Math.Max(least, most)), room = NameLabel.Room(_scale);
        dc.DrawImage(label.Picture, new Rect(Snap(x) - room, Snap(icon.Y - LabelGap - NameLabel.Height) - room, label.Picture.Width, label.Picture.Height));
    }

    /// <summary>How many new files, at the top right of the icon; it grows with the icon.</summary>
    void DrawBadge(DrawingContext dc, Rect icon)
    {
        var text = new FormattedText(_fresh > 99 ? "99+" : _fresh.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BadgeFace, 11, Theme.Ink, _scale);
        double grown = icon.Width / 48, wide = Math.Max(20, text.Width + 10);
        dc.PushTransform(new MatrixTransform(grown, 0, 0, grown, icon.X, icon.Y));
        var plate = new Rect(48 + 5 - wide, -4, wide, 20);
        dc.DrawRoundedRectangle(Theme.Of(Theme.Glass.Ink, 0.30), null, Rect.Inflate(plate, 1, 1), 11, 11);
        dc.DrawRoundedRectangle(Theme.Of(Theme.Glass.Fill), null, plate, 10, 10);
        dc.DrawText(text, new Point(plate.X + (wide - text.Width) / 2, plate.Y + (20 - text.Height) / 2));
        dc.Pop();
    }

    // ---- animation --------------------------------------------------------

    void StartLoop()
    {
        if (_looping || _hidden || _hwnd == IntPtr.Zero) return;
        _looping = true;
        _lastTick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnFrame;
    }

    /// <summary>
    /// Wakes the Dock when the cursor is over it even if no mouse message arrived, and drops a
    /// press whose release was lost while the animation loop was not running.
    /// </summary>
    void Watch()
    {
        long now = Stopwatch.GetTimestamp();
        double dt = (now - _watchTick) / (double)Stopwatch.Frequency;
        _watchTick = now;
        if (_hidden || _looping || _hwnd == IntPtr.Zero) return;
        if (_press.Stale(LeftButtonDown(), dt)) CancelPress();
        if (!GetCursorPos(out POINT p)) return;
        GetWindowRect(_hwnd, out RECT r);
        // Only the strip where the resting icons sit; the clear area above them is other apps' space.
        if (p.X >= r.Left && p.X < r.Right && p.Y >= r.Bottom - (_plateH + Gap) * _scale && p.Y < r.Bottom) StartLoop();
    }

    void StopLoop()
    {
        if (!_looping) return;
        _looping = false;
        CompositionTarget.Rendering -= OnFrame;
        if (_diagFrames > 0) Log.Diag($"dock run: {_diagFrames} frames, largest step per frame {_diagStep * _scale:0.0} px, slowest while moving {_diagSlow * 1000:0} ms");
        (_diagPrev, _diagStep, _diagSlow, _diagFrames) = (null, 0, 0, 0);
        MemoryRelease.Soon(); // the animation's frames are garbage once the Dock is still
    }

    /// <summary>
    /// One animation step. Runs only while the cursor is near the Dock or something is still
    /// moving; the cursor position alone decides the picture, so the peak follows it smoothly.
    /// </summary>
    void OnFrame(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double since = (now - _lastTick) / (double)Stopwatch.Frequency, dt = Math.Clamp(since, 0.001, 0.05);
        _lastTick = now;
        // A press whose release never reached the Dock must not leave a drag behind (the loop would never stop
        // and the name label would stay off). Allow time for a release that is still queued.
        if (_press.Stale(LeftButtonDown(), dt)) CancelPress();
        if (_menuOpen) return; // the Dock holds still under its own menu

        bool hasCursor = GetCursorPos(out POINT p);
        double cx = (p.X - _leftPx) / _scale, cy = (p.Y - _topPx) / _scale, u = cx - _x0;
        bool autoHide = _settings.DockAutoHide;
        double bottom = PlateBottom;
        // The zone reaches as high as the icons currently are: it grows as they grow and never flickers at the edge.
        double zoneTop = Math.Min(bottom - _plateH, bottom - _botPad - _t * (1 + _gain * _a)) - 2;
        bool across = u >= 0 && u <= _w, below = cy <= _winH + 1;
        bool inside = _dragging || (hasCursor && across && below && cy >= zoneTop && _slideTarget == 0);
        bool sensor = hasCursor && autoHide && across && below && cy >= _winH - 3;
        if (inside) _cursorU = Math.Clamp(u, 0, _w);

        if (!autoHide) _slideTarget = 0;
        else if (inside || sensor)
        {
            _slideTarget = 0;
            _away = 0;
        }
        else if ((_away += dt) > 0.5) _slideTarget = _plateH + Gap + 40; // its shadow goes too

        // Entering or leaving the Dock spreads the icons by up to ~65 px; 70 ms keeps a 60 Hz frame under ~15 px.
        double a = DockMath.Ease(_a, inside ? 1 : 0, dt, 0.07);
        double slide = DockMath.Ease(_slide, _slideTarget, dt, 0.06);
        bool moved = a != _a || slide != _slide || (inside && a > 0);
        (_a, _slide) = (a, slide);
        MapEdges();
        if (Log.Diagnosing)
        {
            if (_diagPrev is { } prev && prev.Length == _mapped.Length)
                for (int k = 0; k < prev.Length; k++) _diagStep = Math.Max(_diagStep, Math.Abs(_mapped[k] - prev[k]));
            _diagPrev = (double[])_mapped.Clone();
            if (moved && _diagFrames > 0) _diagSlow = Math.Max(_diagSlow, since);
            if (_diagFrames++ % 240 == 0)
                Log.Diag($"dock state: inside={inside} across={across} below={below} cy={cy:0} zoneTop={zoneTop:0} drag={_dragging} press={_press.Item?.Name} cursor={p.X},{p.Y} menu={_menuOpen} a={_a:0.00} slide={_slide:0} hover={_hover} captured={IsMouseCaptured}");
        }
        int hover = inside && !_dragging ? DockMath.CellAt(_mapped, cx) : -1;
        bool bouncing = StepBounces();
        if (hover != _hover) EndPeek();
        if (bouncing || moved || hover != _hover)
        {
            _hover = hover;
            UpdateBackdrop();
            _visual.InvalidateVisual();
        }
        Peek(now);
        if (!inside && !bouncing && _a == 0 && _slide == _slideTarget && !(autoHide && _slideTarget == 0)) StopLoop();
    }

    // ---- mouse ------------------------------------------------------------

    int ItemAt(Point p)
    {
        int i = DockMath.CellAt(_mapped, p.X);
        return i >= 0 && !_items[i].IsSeparator ? i : -1;
    }

    protected override void OnMouseEnter(MouseEventArgs e) => StartLoop();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (PopupWindow.IsOpen)
        {
            PopupWindow.CloseAll(true);
            return;
        }
        int i = ItemAt(e.GetPosition(this));
        if (i < 0 || !(_items[i].IsCalendar || _items[i].IsDownloads)) _panels.Close(false); // those two close their own panel
        if (i < 0) return;
        EndPeek(again: false);
        GetCursorPos(out POINT s);
        _press.Down(_items[i], s.X / _scale, s.Y / _scale);
        CaptureMouse();
        StartLoop();
    }

    /// <summary>Forget a press without acting on it; a drag in progress is dropped back where it was.</summary>
    void CancelPress()
    {
        Log.Diag($"dock press cancelled: drag={_dragging} item={_press.Item?.Name}");
        bool wasDragging = _dragging;
        _press.Clear();
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (wasDragging) Rebuild();
        StartLoop(); // let the label and the icons settle again
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        StartLoop();
        if (_press.Item is not { } item || e.LeftButton != MouseButtonState.Pressed) return;
        Point p = e.GetPosition(this);
        // Measured on the screen: the Dock window itself may move or resize under a held button
        // (an app opens or closes), which is not the user dragging.
        GetCursorPos(out POINT now);
        if (!_press.Move(now.X / _scale, now.Y / _scale, !item.Fixed)) return;
        // The dragged icon takes the place of the app under the cursor; the others close ranks.
        int from = _items.IndexOf(item), over = DockMath.CellAt(_mapped, p.X);
        if (from < 0 || over < 0 || over == from || _items[over].IsSeparator || _items[over].Fixed) return;
        _items.RemoveAt(from);
        _items.Insert(over, item);
        ResetPeers();
        _visual.InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var (item, dragged) = _press.Up();
        ReleaseMouseCapture();
        StartLoop();
        if (item is null) return;
        if (dragged)
        {
            item.Pinned = true; // an app you place by hand stays where you put it
            SavePins();
            Rebuild();
            return;
        }
        int i = ItemAt(e.GetPosition(this));
        if (i >= 0 && _items[i] == item) Activate(item);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_press.Item is null) return; // a normal release
        var (_, dragged) = _press.Up();
        if (dragged) Rebuild();
        StartLoop();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        Point p = e.GetPosition(this);
        int i = ItemAt(p);
        if (i >= 0)
        {
            ShowItemMenu(_items[i]);
            return;
        }
        OpenMenu(new Rect(_leftPx / _scale + p.X, _topPx / _scale + p.Y, 1, 1), new List<MenuNode> { new(Say.It("TryMe Settings…", "Pengaturan TryMe…"), _openSettings) });
    }

    // ---- actions ----------------------------------------------------------

    /// <summary>Screen pixel rectangle of the Dock icon representing <paramref name="window"/>, or null if not shown.</summary>
    public Box? IconPixelBox(IntPtr window)
    {
        if (_hwnd == IntPtr.Zero || _hidden) return null;
        for (int i = 0; i < _items.Count; i++)
        {
            if (!_items[i].Windows.Contains(window)) continue;
            Rect r = IconRect(i);
            int l = _leftPx + (int)Math.Round(r.X * _scale);
            int t = _topPx + (int)Math.Round(r.Y * _scale);
            return new Box(l, t, l + Math.Max(16, (int)Math.Round(r.Width * _scale)), t + Math.Max(16, (int)Math.Round(r.Height * _scale)));
        }
        return null;
    }

    /// <summary>Click on an icon: open the app, or bring its window forward.</summary>
    internal void Activate(DockItem item)
    {
        if (item.IsLaunchpad)
        {
            OpenLaunchpad?.Invoke();
            return;
        }
        if (item.IsTrash)
        {
            Ui.Open(AppResolver.ExplorerPath, "shell:RecycleBinFolder");
            return;
        }
        if (item.IsCalendar)
        {
            _panels.Toggle(PanelKind.Today);
            return;
        }
        if (item.IsDownloads)
        {
            Rect at = ScreenRectDip(item);
            _panels.Toggle(PanelKind.Downloads, at.X + at.Width / 2);
            return;
        }
        List<IntPtr> windows = item.Windows.Where(w => IsWindow(w)).ToList();
        if (windows.Count == 0) Launch(item);
        else if (windows.Count == 1)
        {
            IntPtr w = windows[0];
            if (IsIconic(w) && IconPixelBox(w) is { } icon && OnRestore?.Invoke(w, icon) == true) return;
            FocusWindow(w);
        }
        else OpenMenu(ScreenRectDip(item), WindowChoices(windows));
    }

    /// <summary>What opens the app: Explorer for one from the Store.</summary>
    static (string File, string Words) Command(DockItem item) =>
        item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? (AppResolver.ExplorerPath, "\"" + item.Target + "\"") : (item.Target, "");

    void Launch(DockItem item)
    {
        bool packaged = item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        // Explorer opens a folder of its own when handed an app that no longer exists, so check first.
        bool gone = packaged ? AppResolver.ShellName(item.Target) is null : !File.Exists(item.Target);
        var (file, words) = Command(item);
        if (!gone && Ui.Open(file, words))
        {
            StartBounce(item);
            return;
        }

        // The icon stays where it is and says what is wrong; the rest of the Dock keeps working.
        var nodes = new List<MenuNode>
        {
            new("“" + item.Name + (gone ? Say.It("” was not found", "” tidak ditemukan") : Say.It("” could not be opened", "” tidak dapat dibuka"))) { Enabled = false },
            new(gone ? Say.It("The app was moved or deleted.", "Aplikasinya sudah dipindahkan atau dihapus.") : Say.It("Windows refused to open it.", "Windows menolak membukanya.")) { Enabled = false },
        };
        if (item.Pinned)
        {
            nodes.Add(MenuNode.Sep());
            nodes.Add(new MenuNode(Say.It("Remove from Dock", "Hapus dari Dock"), () => TogglePin(item)));
        }
        OpenMenu(ScreenRectDip(item), nodes);
    }

    // ---- launch bounce ----------------------------------------------------

    const double BouncePeriod = 0.6, BounceLimit = 8, BounceHeight = 0.5;

    /// <summary>The icon hops while the app starts, like on the Mac, until its first window shows.</summary>
    void StartBounce(DockItem item)
    {
        if (item.BounceStart != 0) return;
        item.BounceStart = Stopwatch.GetTimestamp();
        item.BounceEnd = double.MaxValue;
        Log.Diag($"dock bounce start: {item.Name}");
        StartLoop();
    }

    static double BounceSeconds(DockItem item) => (Stopwatch.GetTimestamp() - item.BounceStart) / (double)Stopwatch.Frequency;

    /// <summary>Landing is on the next touchdown, so a hop is never cut off in the air.</summary>
    static void StopBounce(DockItem item)
    {
        if (item.BounceStart != 0 && item.BounceEnd == double.MaxValue)
            item.BounceEnd = DockMath.BounceEnd(BounceSeconds(item), BouncePeriod);
    }

    /// <summary>Called every frame: ends bounces that have landed; true while any icon is still hopping.</summary>
    bool StepBounces()
    {
        bool any = false;
        foreach (DockItem item in _items)
        {
            if (item.BounceStart == 0) continue;
            double t = BounceSeconds(item);
            if (t >= BounceLimit && item.BounceEnd == double.MaxValue) item.BounceEnd = DockMath.BounceEnd(t, BouncePeriod);
            if (t >= item.BounceEnd)
            {
                Log.Diag($"dock bounce end: {item.Name} after {item.BounceEnd:0.0} s, {item.BounceEnd / BouncePeriod:0} hops, running={item.Running}");
                item.BounceStart = 0;
                item.BounceEnd = double.MaxValue;
                continue;
            }
            any = true;
        }
        return any;
    }

    /// <summary>How far above its place the icon is drawn right now, in DIP.</summary>
    double BounceOffset(DockItem item) => item.BounceStart == 0 ? 0 : DockMath.BounceLift(BounceSeconds(item), BouncePeriod) * BounceHeight * _t;

    void TogglePin(DockItem item)
    {
        item.Pinned = !item.Pinned;
        SavePins();
        Rebuild();
    }

    static List<MenuNode> WindowChoices(List<IntPtr> windows)
    {
        IntPtr front = GetForegroundWindow();
        var nodes = new List<MenuNode>();
        foreach (IntPtr window in windows)
        {
            string title = WindowTitle(window);
            if (title.Length == 0) title = Say.It("(untitled)", "(tanpa judul)");
            if (title.Length > 60) title = title[..59] + "…";
            nodes.Add(new MenuNode(title, () => FocusWindow(window)) { Checked = window == front });
        }
        return nodes;
    }

    void ShowItemMenu(DockItem item)
    {
        var nodes = new List<MenuNode>();
        if (item.IsLaunchpad)
        {
            OpenMenu(ScreenRectDip(item), new List<MenuNode> { new(Say.It("Open Launchpad", "Buka Launchpad"), () => Activate(item)) });
            return;
        }
        if (item.IsTrash)
        {
            nodes.Add(new MenuNode(Say.It("Open", "Buka"), () => Activate(item)));
            nodes.Add(MenuNode.Sep());
            nodes.Add(new MenuNode(Say.It("Empty Recycle Bin…", "Kosongkan Recycle Bin…"), EmptyTrash) { Enabled = _trashFull });
            OpenMenu(ScreenRectDip(item), nodes);
            return;
        }
        if (item.IsCalendar || item.IsDownloads)
        {
            OpenMenu(ScreenRectDip(item), new List<MenuNode>
            {
                new(Say.It("Open", "Buka"), () => Activate(item)),
                item.IsCalendar ? new(Say.It("Date & Time Settings…", "Pengaturan Tanggal & Waktu…"), () => Ui.Open("ms-settings:dateandtime"))
                    : new(Say.It("Open in File Explorer", "Buka di File Explorer"), () => Ui.Open(_panels.Downloads.Path)),
            });
            return;
        }
        List<IntPtr> windows = item.Windows.Where(w => IsWindow(w)).ToList();
        if (windows.Count > 0)
        {
            nodes.AddRange(WindowChoices(windows));
            nodes.Add(MenuNode.Sep());
        }
        nodes.Add(new MenuNode(windows.Count > 0 ? Say.It("New Window", "Jendela Baru") : Say.It("Open", "Buka"), () => Launch(item)));
        nodes.Add(new MenuNode(item.Pinned ? Say.It("Remove from Dock", "Hapus dari Dock") : Say.It("Keep in Dock", "Simpan di Dock"), () => TogglePin(item)));
        if (windows.Count > 0)
        {
            nodes.Add(MenuNode.Sep());
            nodes.Add(new MenuNode(Say.It("Quit", "Keluar"), () =>
            {
                foreach (IntPtr window in windows)
                {
                    GlassWindow.Leaving(window);
                    if (IsWindow(window)) PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }));
        }
        OpenMenu(ScreenRectDip(item), nodes);
    }

    /// <summary>Windows shows its own confirmation before anything is deleted.</summary>
    static void EmptyTrash()
    {
        var thread = new Thread(() => SHEmptyRecycleBin(IntPtr.Zero, null, 0)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    void OpenMenu(Rect anchor, List<MenuNode> nodes)
    {
        int token = ++_menuToken;
        _menuOpen = true;
        EndPeek(again: false);
        Log.Diag($"dock menu {token} open: {nodes.Count} rows");
        _visual.InvalidateVisual(); // drops the name label
        IntPtr target = _tracker.Active is { IsDesktop: false } active ? active.Hwnd : IntPtr.Zero;
        PopupWindow.ShowMenu(anchor, Placement.Above, nodes, target, () =>
        {
            Log.Diag($"dock menu {token} closed (current {_menuToken})");
            if (token != _menuToken) return; // a newer Dock menu replaced this one
            _menuOpen = false;
            StartLoop();
        });
    }

    // ---- UI Automation ----------------------------------------------------

    readonly Dictionary<DockItem, AutomationPeer> _peers = new();

    void ResetPeers()
    {
        foreach (DockItem gone in _peers.Keys.Where(k => !_items.Contains(k)).ToList()) _peers.Remove(gone);
        UIElementAutomationPeer.FromElement(_visual)?.ResetChildrenCache();
    }

    internal List<AutomationPeer> ItemPeers()
    {
        var list = new List<AutomationPeer>();
        foreach (DockItem item in _items)
        {
            if (item.IsSeparator) continue;
            if (!_peers.TryGetValue(item, out AutomationPeer? peer)) _peers[item] = peer = new DockItemPeer(this, item);
            list.Add(peer);
        }
        return list;
    }
}

/// <summary>The Dock's drawing surface.</summary>
internal sealed class DockVisual : FrameworkElement
{
    readonly DockWindow _dock;

    public DockVisual(DockWindow dock)
    {
        _dock = dock;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override void OnRender(DrawingContext dc) => _dock.Render(dc);
    protected override AutomationPeer OnCreateAutomationPeer() => new DockPeer(this, _dock);

    sealed class DockPeer : FrameworkElementAutomationPeer
    {
        readonly DockWindow _dock;
        public DockPeer(DockVisual owner, DockWindow dock) : base(owner) { _dock = dock; }
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ToolBar;
        protected override string GetNameCore() => "Dock";
        protected override string GetClassNameCore() => "Dock";
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
        protected override List<AutomationPeer> GetChildrenCore() => _dock.ItemPeers();
    }
}

/// <summary>Makes each Dock icon a real button for screen readers and UI Automation.</summary>
internal sealed class DockItemPeer : AutomationPeer, IInvokeProvider
{
    readonly DockWindow _dock;
    readonly DockItem _item;

    public DockItemPeer(DockWindow dock, DockItem item)
    {
        _dock = dock;
        _item = item;
    }

    public void Invoke() => _dock.Dispatcher.BeginInvoke(() => _dock.Activate(_item));

    public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Invoke ? this : null;
    protected override string GetNameCore() => _item.IsDownloads && _dock.Fresh > 0 ? $"{_item.Name}, {_dock.Fresh} " + Say.It("new", "baru") : _item.Name;
    protected override string GetAutomationIdCore() => _item.Key;
    protected override string GetClassNameCore() => "DockItem";
    protected override string GetItemStatusCore() =>
(_item.IsTrash ? "recycle bin" : _item.IsLaunchpad ? "launchpad" : _item.IsCalendar ? "calendar" : _item.IsDownloads ? "downloads" : (_item.Running ? "running" : "not running") + (_item.Pinned ? ";pinned" : ""))
        + (_dock.ShowsLabel(_item) ? ";label" : _dock.ShowsWindows(_item) ? ";windows" : "");
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
    protected override Rect GetBoundingRectangleCore() => _dock.ScreenRectPx(_item);

    protected override Point GetClickablePointCore()
    {
        Rect r = _dock.ScreenRectPx(_item);
        return r.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    protected override List<AutomationPeer>? GetChildrenCore() => null;
    protected override string GetAcceleratorKeyCore() => "";
    protected override string GetAccessKeyCore() => "";
    protected override string GetHelpTextCore() => "";
    protected override string GetItemTypeCore() => "";
    protected override AutomationPeer? GetLabeledByCore() => null;
    protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;
    protected override bool HasKeyboardFocusCore() => false;
    protected override bool IsContentElementCore() => true;
    protected override bool IsControlElementCore() => true;
    protected override bool IsEnabledCore() => true;
    protected override bool IsKeyboardFocusableCore() => false;
    protected override bool IsOffscreenCore() => !_dock.IsVisible;
    protected override bool IsPasswordCore() => false;
    protected override bool IsRequiredForFormCore() => false;
    protected override void SetFocusCore() { }
}
