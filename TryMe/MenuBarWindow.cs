using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>One clickable thing in the Menu Bar: a menu title or a status item.</summary>
internal sealed class BarItem : ClickTarget
{
    /// <summary>Shows a menu below the item.</summary>
    public Action<BarItem>? Open;
    /// <summary>Runs straight away, for items without a menu.</summary>
    public Action? Click;
    /// <summary>What a right click does: the page of Windows itself.</summary>
    public Action? Other;

    public BarItem(string name, UIElement content, double left = 8, double right = 8)
    {
        AutomationName = name;
        Height = 24;
        CornerRadius = new CornerRadius(7);
        Padding = new Thickness(left, 0, right, 0);
        Margin = new Thickness(0, 0, 2, 0);
        VerticalAlignment = VerticalAlignment.Center;
        Background = Brushes.Transparent;
        Child = content;
    }
}

/// <summary>
/// The bar across the top of the screen: system menu, the active app's name and menus on the left;
/// music, memory, network, volume, battery and the clock on the right. Its text stands straight on
/// the wallpaper, which carries a soft shade there. It never takes focus, so the window it shows
/// menus for stays the target of every command.
/// </summary>
internal sealed class MenuBarWindow : Window
{
    public const double BarHeight = 30;
    const double TitleWidth = 150;
    const uint TrayMsg = WM_APP + 1, AppBarMsg = WM_APP + 2;

    /// <summary>Windows reported that an app entered or left fullscreen.</summary>
    public event Action? FullscreenHint;
    /// <summary>The work area, the display or its scaling changed.</summary>
    public event Action? EnvironmentChanged;
    /// <summary>Explorer restarted: screen reservations and the tray icon are gone.</summary>
    public event Action? ShellRestarted;
    /// <summary>Windows switched between light and dark mode.</summary>
    public event Action? ColorsChanged;
    /// <summary>The PC starts anew or the user signs out, and no program has stopped it.</summary>
    public event Action? SessionEnds;
    /// <summary>The user chose another Windows wallpaper.</summary>
    public event Action? WallpaperChanged;
    /// <summary>Opens Spotlight; set by the app.</summary>
    public Action? OpenSpotlight;

    readonly Settings _settings;
    readonly WindowTracker _tracker;
    readonly Panels _panels;
    readonly Action _openSettings, _quit;

    readonly Grid _root = new() { Margin = new Thickness(10, 0, 8, 0) };
    readonly StackPanel _left = new() { Orientation = Orientation.Horizontal, ClipToBounds = true };
    readonly StackPanel _right = new() { Orientation = Orientation.Horizontal };
    readonly StackPanel _media = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
    readonly TextBlock _appNameText = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly List<BarItem> _titles = new();
    BarItem? _open;
    int _version; // bumps when the active window changes, so late menu results are dropped

    readonly TextBlock _ramText = Number(), _batteryText = Number(), _clockText = Number();
    readonly TextBlock _song = new() { FontWeight = FontWeights.SemiBold, MaxWidth = TitleWidth, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    readonly Mark _networkMark = new("wifi", 17), _volumeMark = new("sound", 17), _playMark = new("play", 14);
    readonly BatteryMark _battery = new() { Margin = new Thickness(7, 0, 0, 0) };
    readonly Border _cover = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(5) };
    readonly BarItem _system, _appName, _previous, _play, _next, _music, _ram, _network, _volume, _bell, _batteryItem, _themes, _controls, _clock;
    string _coverShown = "";
    readonly DispatcherTimer _ramTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly DispatcherTimer _clockTimer = new(), _recolour = new() { Interval = TimeSpan.FromSeconds(0.35) };
    readonly NetworkAddressChangedEventHandler _networkChanged;
    RamReading _reading;

    readonly Backdrop _backdrop = new("Menu Bar backdrop");
    IntPtr _hwnd, _trayIcon;
    bool _ownsTrayIcon, _hidden, _plate;
    AppBar? _appBar;
    RECT _place;
    uint _shellHookMsg, _taskbarCreatedMsg;

    public MenuBarWindow(Settings settings, WindowTracker tracker, Panels panels, Action openSettings, Action quit)
    {
        (_settings, _tracker, _panels, _openSettings, _quit) = (settings, tracker, panels, openSettings, quit);
        Title = "Menu Bar";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = BarHeight;
        FontFamily = Ui.Font;
        FontSize = Ui.FontSize;
        UseLayoutRounding = true;

        // ---- left: system menu, app name, the app's menus ----
        _system = new BarItem("", new Mark("windows", 14)) { Kind = AutomationControlType.MenuItem };
        _system.Open = item => ShowMenuFor(item, SystemMenu);
        _appName = new BarItem("", _appNameText, 6) { Kind = AutomationControlType.MenuItem };
        _appName.Open = item => ShowMenuFor(item, AppMenu);
        _left.Children.Add(Wire(_system));
        _left.Children.Add(Wire(_appName));

        // ---- right: music, memory, network, volume, messages, battery, themes, controls, clock ----
        NowPlaying music = panels.Music;
        _previous = new BarItem("", new Mark("previous", 14), 6, 6) { Click = music.Previous };
        _play = new BarItem("", _playMark, 6, 6) { Click = music.Toggle };
        _next = new BarItem("", new Mark("next", 14), 6, 6) { Click = music.Next };
        _previous.Margin = _play.Margin = default; // the three stand together
        _music = new BarItem("", new StackPanel { Orientation = Orientation.Horizontal, Children = { _cover, _song } }, 5, 6)
        {
            Click = () => panels.Toggle(PanelKind.Music, Ui.ScreenRect(_cover).Left),
        };
        foreach (BarItem item in new[] { _previous, _play, _next, _music }) _media.Children.Add(Wire(item));
        _right.Children.Add(_media);

        _ramText.TextAlignment = TextAlignment.Right;
        void Controls() => panels.Toggle(PanelKind.Controls);
        void Today() => panels.Toggle(PanelKind.Today);
        _ram = new BarItem("", _ramText) { Click = Controls, Other = () => Ui.Open("taskmgr.exe") };
        _network = new BarItem("", _networkMark) { Click = Controls, Other = () => Ui.Open("ms-availablenetworks:") };
        _volume = new BarItem("", _volumeMark) { Click = () => panels.Toggle(PanelKind.Volume), Other = () => PressWinKey(0x41) }; // Win+A
        _volume.MouseWheel += (_, e) => panels.StepVolume(e.Delta);
        _bell = new BarItem("", new Mark("bell", 17)) { Click = Today };
        _batteryItem = new BarItem("", new StackPanel { Orientation = Orientation.Horizontal, Children = { _batteryText, _battery } }) { Click = Controls, Other = () => Ui.Open("ms-settings:powersleep") };
        _themes = new BarItem("", new Mark("palette", 17)) { Click = () => panels.Toggle(PanelKind.Themes) };
        _controls = new BarItem("", new Mark("sliders", 17)) { Click = Controls };
        _clock = new BarItem("", _clockText) { Click = Today };
        foreach (BarItem item in new[] { _ram, _network, _volume, _bell, _batteryItem, _themes, _controls, _clock }) _right.Children.Add(Wire(item));

        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_right, 1);
        _root.Children.Add(_left);
        _root.Children.Add(_right);
        Content = _root;
        MouseLeftButtonDown += (_, _) => // a click on the empty bar closes what is open
        {
            PopupWindow.CloseAll(true);
            panels.Close(true);
        };

        _ramTimer.Tick += (_, _) => ReadRam();
        _clockTimer.Tick += (_, _) => { UpdateClock(); UpdateBattery(); };
        panels.Audio.Changed += UpdateVolume;
        panels.Music.Changed += UpdateMusic;
        panels.Changed += () => { foreach (BarItem item in new[] { _music, _volume, _themes, _controls }) Paint(item); };
        _networkChanged = (_, _) => Dispatcher.BeginInvoke(RefreshNetwork);
        NetworkChange.NetworkAddressChanged += _networkChanged;
        _tracker.ActiveChanged += OnActiveChanged;
        _tracker.ForegroundMoved += CheckOverlap;
        _settings.Changed += () => { UpdateNames(); ApplyRamSettings(); };
        _recolour.Tick += (_, _) => ApplyTheme();
        Theme.Changed += _recolour.Start; // halfway through the change of the wallpaper
        new WindowInteropHelper(this).Owner = _backdrop.Handle; // the blur stays directly beneath the bar
        SourceInitialized += (_, _) => OnHandleReady();

        ReadRam();
        ApplyRamSettings();
        UpdateNames();
        _clockTimer.Start();
        ApplyTheme();
        RefreshNetwork();
    }

    static TextBlock Number(string words = "")
    {
        var text = new TextBlock { Text = words, VerticalAlignment = VerticalAlignment.Center };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    static void SetText(TextBlock block, string text)
    {
        if (block.Text != text) block.Text = text; // untouched text costs no layout
    }

    double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    // ---- window plumbing --------------------------------------------------

    void OnHandleReady()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        AddExStyle(_hwnd, WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
        _appBar = new AppBar(_hwnd, ABE_TOP, AppBarMsg);
        _shellHookMsg = RegisterWindowMessage("SHELLHOOK");
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        RegisterShellHookWindow(_hwnd);
        Reposition();
    }

    /// <summary>The part of the start that needs Explorer.</summary>
    public void Settle()
    {
        AddTray();
        Reposition();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        uint m = (uint)msg;
        if (m == WM_MOUSEACTIVATE)
        {
            handled = true;
            return MA_NOACTIVATE;
        }
        if (m == _shellHookMsg) _tracker.OnShellHook((int)wParam.ToInt64(), lParam);
        else if (m == AppBarMsg)
        {
            int code = (int)wParam.ToInt64();
            if (code == ABN_POSCHANGED) Reposition();
            else if (code == ABN_FULLSCREENAPP) FullscreenHint?.Invoke();
        }
        else if (m == TrayMsg)
        {
            uint mouse = (uint)(lParam.ToInt64() & 0xFFFF);
            if (mouse is WM_LBUTTONUP or WM_RBUTTONUP) ShowTrayMenu();
        }
        else if (m == WM_SETTINGCHANGE)
        {
            uint what = (uint)wParam.ToInt64();
            if (what == SPI_SETDESKWALLPAPER) WallpaperChanged?.Invoke();
            else if (what == 0 && lParam != IntPtr.Zero && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet") ColorsChanged?.Invoke();
            else if (what == SPI_SETHIGHCONTRAST) Dispatcher.BeginInvoke(() => ColorsChanged?.Invoke()); // WPF has to hear of it first
            else if (what == SPI_SETWORKAREA) EnvironmentChanged?.Invoke();
        }
        else if (m is WM_DISPLAYCHANGE or WM_DPICHANGED)
            Dispatcher.BeginInvoke(() => { Reposition(); EnvironmentChanged?.Invoke(); });
        else if (m == WM_TIMECHANGE) UpdateClock();
        else if (m == WM_POWERBROADCAST) UpdateBattery();
        else if (m == WM_ENDSESSION && wParam != IntPtr.Zero) SessionEnds?.Invoke();
        else if (m == _taskbarCreatedMsg && m != 0)
        {
            _appBar?.Forget();
            AddTray();
            Reposition();
            ShellRestarted?.Invoke();
        }
        return IntPtr.Zero;
    }

    /// <summary>Reserve the top strip of the screen and sit exactly on it.</summary>
    void Reposition()
    {
        if (_appBar is null || _hidden) return;
        double scale = Scale;
        int thickness = (int)Math.Round(BarHeight * scale);
        RECT rc = _place = _appBar.Reserve(thickness);
        Height = thickness / scale;
        SetWindowPos(_hwnd, HWND_TOPMOST, rc.Left, rc.Top, rc.Width, thickness, SWP_NOACTIVATE);
        _backdrop.Place(rc.Left, rc.Top, rc.Width, thickness);
        _backdrop.Shape(0, 0, rc.Width, thickness, 0);
    }

    /// <summary>Hide while another app is fullscreen.</summary>
    public void SetHidden(bool hidden)
    {
        if (hidden == _hidden) return;
        _hidden = hidden;
        if (hidden)
        {
            PopupWindow.CloseAll(false);
            GlassPanel.DropAll();
            Hide();
            _backdrop.Show(false);
        }
        else
        {
            Show();
            Reposition();
            _backdrop.Show(_plate);
        }
        UpdateRamTimer();
    }

    public void Cleanup()
    {
        _ramTimer.Stop();
        _clockTimer.Stop();
        NetworkChange.NetworkAddressChanged -= _networkChanged;
        _appBar?.Remove();
        _backdrop.Dispose();
        if (_hwnd == IntPtr.Zero) return;
        var data = new NOTIFYICONDATA { cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1, szTip = "", szInfo = "", szInfoTitle = "" };
        Shell_NotifyIcon(NIM_DELETE, ref data);
        if (_ownsTrayIcon) DestroyIcon(_trayIcon);
        DeregisterShellHookWindow(_hwnd);
    }

    // ---- tray icon --------------------------------------------------------

    void AddTray()
    {
        if (_trayIcon == IntPtr.Zero)
        {
            const uint ImageIcon = 1;
            int px = (int)Math.Round(16 * Scale);
            _trayIcon = LoadImage(GetModuleHandle(null), 32512, ImageIcon, px, px, 0); // the app's own icon
            _ownsTrayIcon = _trayIcon != IntPtr.Zero;
            if (!_ownsTrayIcon) _trayIcon = LoadIcon(IntPtr.Zero, 32512);
        }
        var data = new NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATA>(), hWnd = _hwnd, uID = 1, uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = (int)TrayMsg, hIcon = _trayIcon, szTip = "TryMe", szInfo = "", szInfoTitle = "",
        };
        Shell_NotifyIcon(NIM_ADD, ref data);
    }

    void ShowTrayMenu()
    {
        GetCursorPos(out POINT p);
        double scale = Scale;
        PopupWindow.ShowMenu(new Rect(p.X / scale, p.Y / scale, 1, 1), Placement.Above, new List<MenuNode>
        {
            new(Say.It("Settings…", "Pengaturan…"), _openSettings),
            MenuNode.Sep(),
            new(Say.It("Quit", "Keluar"), _quit),
        });
    }

    // ---- look -------------------------------------------------------------

    static readonly Brush Catch = Ui.Brush(1, 0, 0, 0); // as good as invisible, but clicks on the empty bar stay here

    void ApplyTheme()
    {
        _recolour.Stop();
        TextElement.SetForeground(_root, _plate ? Theme.Ink : Theme.WallInk);
        Background = !_plate ? Catch : _backdrop.Works ? Theme.Sheet : Theme.Solid;
        foreach (BarItem item in _left.Children.OfType<BarItem>().Concat(_media.Children.OfType<BarItem>()).Concat(_right.Children.OfType<BarItem>())) Paint(item);
        _coverShown = ""; // a cover that is missing is drawn in the colours of now
        UpdateMusic();
    }

    /// <summary>
    /// The text stands on the wallpaper. When a window lies under the bar, which only happens after
    /// the user pushed it there, a plate of glass keeps the text readable.
    /// </summary>
    void CheckOverlap()
    {
        IntPtr front = _tracker.RawForeground;
        GetWindowThreadProcessId(front, out uint pid);
        if (front == IntPtr.Zero || pid == AppResolver.OwnPid) return;
        bool plate = false;
        if (_tracker.Active is { IsDesktop: false } active && active.Hwnd == front && !IsIconic(front))
        {
            GetWindowRect(front, out RECT r);
            const int hidden = 12; // the invisible frame Windows adds round a window
            plate = r.Top + hidden < _place.Bottom && r.Bottom > _place.Top && r.Right - hidden > _place.Left && r.Left + hidden < _place.Right;
        }
        if (plate == _plate) return;
        _plate = plate;
        _backdrop.Show(plate && !_hidden);
        ApplyTheme();
    }

    void Paint(BarItem item)
    {
        bool shown = item == _open || _panels.Shown switch
        {
            PanelKind.Controls or PanelKind.Today => item == _controls,
            PanelKind.Music => item == _music,
            PanelKind.Volume => item == _volume,
            PanelKind.Themes => item == _themes,
            _ => false,
        };
        item.Background = shown || item.IsMouseOver && item.IsEnabled ? _plate ? Theme.ControlHot : Theme.WallHot : Brushes.Transparent;
    }

    // ---- the start --------------------------------------------------------

    /// <summary>Its window, made now if there is none yet.</summary>
    public IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();

    /// <summary>
    /// The bar as it stands after a sign-in, for <see cref="StartPicture"/>: no app open, no music. The
    /// time, the charge and the memory are left out; their digits stand beside them, one by one.
    /// </summary>
    public void Rest(StartSheet to, double scale)
    {
        int Px(double units) => (int)Math.Round(units * scale);
        // All of it stands side by side in one bar, so that it is laid out like the real one and drawn in one go.
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        T Put<T>(T item) where T : UIElement
        {
            row.Children.Add(item);
            return item;
        }
        BarItem Icon(string name, double level = 1, double opacity = 1) => Put(new BarItem("", new Mark(name, 17) { Level = level, Opacity = opacity }));
        double Wide(string text)
        {
            TextBlock block = Number(text);
            (block.FontFamily, block.FontSize) = (FontFamily, FontSize);
            block.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return block.DesiredSize.Width * scale;
        }
        // A text may begin between two pixels: one picture for each eighth of a pixel.
        BarItem[] Text(string text) => Enumerable.Range(0, StartPicture.Eighths)
            .Select(i => Put(new BarItem("", Number(text)) { RenderTransform = new TranslateTransform(i / (double)StartPicture.Eighths / scale, 0) })).ToArray();
        (BarItem Item, BatteryMark Mark) Charge(string text, double level = 1, bool charging = false)
        {
            TextBlock number = Number(text);
            number.Visibility = Visibility.Hidden; // it only takes its place
            var mark = new BatteryMark { Margin = _battery.Margin };
            mark.Set(level, charging);
            return (Put(new BarItem("", new StackPanel { Orientation = Orientation.Horizontal, Children = { number, mark } })), mark);
        }

        const int levels = 20;
        bool gb = _settings.RamDisplay == RamDisplay.Gb;
        string before = gb ? "" : Spaced("RAM "), after = gb ? " / " + RamFormat.Gb(_reading.Total) : "%";
        DateTime[] days = StartPicture.Days.ToArray();
        var desktop = Put(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new BarItem("", new Mark("windows", 14)),
                new BarItem("", new TextBlock { Text = "Desktop", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }, 6),
            },
        });
        BarItem[][] signs = "0123456789:%.".Select(c => Text(c.ToString())).ToArray();
        BarItem[] name = Text(before), unit = Text(after);
        BarItem[] times = days.Select(day => Put(new BarItem("", Number(Say.BarTime(day))))).ToArray(), dates = days.Select(day => Put(new BarItem("", Number(Say.BarTime(day)[..^5].TrimEnd())))).ToArray(); // it ends with "12:41"
        BarItem sliders = Icon("sliders"), palette = Icon("palette"), bell = Icon("bell"),
            sound = Icon("sound", _panels.Audio is { Available: true, Muted: false } audio ? audio.Level : 0), network = Icon(_networkMark.Icon, opacity: _networkMark.Opacity),
            memory = Put(new BarItem("", new TextBlock { Width = _ramText.Width }));
        var room = new[] { "0%", "00%", "000%" }.Select(text => Charge(text)).ToArray();
        var charge = Enumerable.Range(0, levels + 2).Select(i => Charge("", i / (double)levels, i > levels)).ToArray(); // the last one is for while it charges

        var bar = new Grid { Height = BarHeight, UseLayoutRounding = true, Children = { row } };
        TextElement.SetFontFamily(bar, FontFamily);
        TextElement.SetFontSize(bar, FontSize);
        TextElement.SetForeground(bar, Theme.WallInk);
        VisualTreeHelper.SetRootDpi(bar, new DpiScale(scale, scale));
        bar.Measure(new Size(double.PositiveInfinity, BarHeight));
        bar.Arrange(new Rect(bar.DesiredSize));
        int width = Px(bar.DesiredSize.Width), x = 0;
        uint[] pixels = StartPicture.Pixels(bar, new Int32Rect(0, 0, width, Px(BarHeight)), scale);
        var pictures = new Dictionary<UIElement, Cut>();
        foreach (UIElement item in row.Children)
        {
            pictures[item] = Cut.From(pixels, width, x, Step(item));
            x += Step(item);
        }
        int Step(UIElement item) => Px(item.DesiredSize.Width); // how far the next one stands from it
        int pen = Px(memory.Padding.Left); // where the text begins in an item

        // ---- in the order in which the starter reads it ----
        void Sign(BarItem[] places, double step)
        {
            to.AddReal(step);
            foreach (BarItem place in places) to.Add(pictures[place].Moved(-pen));
        }
        void Still(BarItem item)
        {
            to.Add(0, Step(item));
            to.Add(pictures[item]);
        }
        to.Add(Px(BarHeight));
        to.Add(pictures[desktop].Moved(Px(_root.Margin.Left)));
        to.Add(Px(_root.Margin.Right));
        double digit = Wide("00000") - Wide("0000");
        for (int i = 0; i < signs.Length; i++) Sign(signs[i], i < 10 ? digit : Wide("0" + ":%."[i - 10] + "0") - 2 * digit);

        // The items from the right to the left.
        bool battery = _batteryItem.Visibility == Visibility.Visible, shown = _settings.RamDisplay != RamDisplay.Hidden;
        to.Add(6 + (battery ? 1 : 0) + (shown ? 1 : 0));
        to.Add(1, days.Length);
        for (int i = 0; i < days.Length; i++)
        {
            string whole = Say.BarTime(days[i]);
            to.Add(StartPicture.Number(days[i]), Step(times[i]));
            to.AddReal(pen + Wide(whole) - Wide(whole[^5..]));
            to.Add(pictures[dates[i]]);
        }
        Still(sliders);
        Still(palette);
        if (battery)
        {
            int Place(BatteryMark mark, BarItem item) => Px(mark.TranslatePoint(default, item).X);
            to.Add(2, pen);
            foreach (var (item, mark) in room) to.Add(Step(item), Place(mark, item));
            to.Add(levels);
            foreach (var (item, mark) in charge) to.Add(pictures[item].Moved(-Place(mark, item)));
        }
        Still(bell);
        Still(sound);
        Still(network);
        if (shown)
        {
            to.Add(3, Step(memory), Step(memory) - Px(memory.Margin.Right) - pen, gb ? 1 : 0); // the text ends there
            Sign(name, Wide(before + "0") - Wide("0"));
            Sign(unit, Wide("0" + after) - Wide("0"));
        }
    }

    /// <summary>A click at this place of the screen, made while the picture of the bar stood here.</summary>
    public void PressAt(POINT place)
    {
        Point p = _root.PointFromScreen(new Point(place.X, place.Y));
        BarItem? item = _left.Children.OfType<BarItem>().Concat(_right.Children.OfType<BarItem>())
            .FirstOrDefault(i => i.IsVisible && new Rect(i.TranslatePoint(default, _root), i.RenderSize).Contains(p));
        if (item is not null) Press(item);
    }

    // ---- items and menus --------------------------------------------------

    BarItem Wire(BarItem item)
    {
        item.MouseLeftButtonDown += (_, e) => { e.Handled = true; Press(item); };
        item.MouseEnter += (_, _) => { Paint(item); Hover(item); };
        item.MouseLeave += (_, _) => Paint(item);
        item.MouseRightButtonUp += (_, _) =>
        {
            if (item.Other is null) return;
            PopupWindow.CloseAll(false);
            _panels.Close(false);
            item.Other();
        };
        item.IsEnabledChanged += (_, _) => item.Opacity = item.IsEnabled ? 1 : PanelButton.Away;
        item.Invoked = () => Press(item);
        return item;
    }

    void Press(BarItem item)
    {
        if (_open == item)
        {
            PopupWindow.CloseAll(true);
            return;
        }
        if (item.Open is not null)
        {
            _panels.Close(false);
            item.Open(item);
            return;
        }
        PopupWindow.CloseAll(true);
        item.Click?.Invoke();
    }

    /// <summary>While a menu is open, moving to another title opens that one, as on macOS.</summary>
    void Hover(BarItem item)
    {
        if (_open is not null && _open != item && item.Open is not null && PopupWindow.IsOpen) item.Open(item);
    }

    void MarkOpen(BarItem item)
    {
        _open = item;
        Paint(item);
    }

    void MarkClosed(BarItem item)
    {
        if (_open == item) _open = null;
        Paint(item);
    }

    void ShowMenuFor(BarItem item, Func<List<MenuNode>?> source)
    {
        IntPtr target = _tracker.Active is { IsDesktop: false } active ? active.Hwnd : IntPtr.Zero;
        List<MenuNode>? nodes = source();
        if (nodes is null || nodes.Count == 0)
        {
            PopupWindow.CloseAll(true); // nothing to show, or the app is showing its own menu
            return;
        }
        MarkOpen(item);
        PopupWindow.ShowMenu(Ui.ScreenRect(item), Placement.Below, nodes, target, () => MarkClosed(item));
    }

    static string OwnSettings => Say.It("TryMe Settings…", "Pengaturan TryMe…");

    List<MenuNode> SystemMenu() => new()
    {
        new(Say.It("About This PC", "Tentang PC Ini"), () => Ui.Open("ms-settings:about")),
        MenuNode.Sep(),
        new(Say.It("Search…", "Cari…"), () => OpenSpotlight?.Invoke()) { Shortcut = "Alt+Space" },
        new(Say.It("Windows Settings…", "Pengaturan Windows…"), () => Ui.Open("ms-settings:")),
        new(OwnSettings, _openSettings),
        MenuNode.Sep(),
        new("Task Manager", () => Ui.Open("taskmgr.exe")),
        MenuNode.Sep(),
        new(Say.It("Lock Screen", "Kunci Layar"), () => LockWorkStation()),
        new(Say.It("Shut Down or Restart…", "Matikan atau Mulai Ulang…"), ShowShutdownDialog),
        MenuNode.Sep(),
        new(Say.It("Quit TryMe", "Keluar dari TryMe"), _quit),
    };

    /// <summary>The standard Windows shut down dialog; nothing happens until the user confirms there.</summary>
    static void ShowShutdownDialog()
    {
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type) return;
            dynamic shell = Activator.CreateInstance(type)!;
            shell.ShutdownWindows();
        }
        catch (COMException e) { Log.Write(e); }
    }

    List<MenuNode> AppMenu()
    {
        ActiveWindow? active = _tracker.Active;
        if (active is null || active.IsDesktop)
            return new()
            {
                new(Say.It("Open File Explorer", "Buka File Explorer"), () => Ui.Open(AppResolver.ExplorerPath)),
                MenuNode.Sep(),
                new(OwnSettings, _openSettings),
            };
        string name = active.App.Name;
        List<IntPtr> windows = _tracker.Apps.FirstOrDefault(a => a.App.Key == active.App.Key)?.Windows.ToList() ?? new() { active.Hwnd };
        return new()
        {
            new(Say.It("Hide ", "Sembunyikan ") + name, () => { foreach (IntPtr w in windows) MenuReader.SysCommand(w, SC_MINIMIZE); }),
            MenuNode.Sep(),
            new(Say.It("Quit ", "Keluar dari ") + name, () => { foreach (IntPtr w in windows) { GlassWindow.Leaving(w); if (IsWindow(w)) PostMessage(w, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); } }),
        };
    }

    void OnActiveChanged()
    {
        int version = ++_version;
        ActiveWindow? active = _tracker.Active;
        string name = active?.App.Name ?? "Desktop";
        SetText(_appNameText, name);
        _appName.AutomationName = name;
        if (active is null || active.IsDesktop)
        {
            SetTitles(new List<MenuNode>());
            return;
        }
        IntPtr hwnd = active.Hwnd;
        List<MenuNode>? classic = MenuReader.Win32Titles(hwnd);
        SetTitles(WithWindowMenu(classic ?? new List<MenuNode>(), hwnd));
        if (classic is null && UiaMenus.Allowed(active.ClassName)) LoadUiaTitles(hwnd, version);
    }

    /// <summary>Looking for a UI Automation menu bar can take a moment, so it runs off the UI thread.</summary>
    async void LoadUiaTitles(IntPtr hwnd, int version)
    {
        List<MenuNode>? found = await Task.Run(() => UiaMenus.Titles(hwnd));
        if (found is not null && version == _version) SetTitles(WithWindowMenu(found, hwnd));
    }

    static List<MenuNode> WithWindowMenu(List<MenuNode> titles, IntPtr hwnd)
    {
        if (!titles.Any(t => t.Text.ToLowerInvariant() is "window" or "jendela")) titles.Add(MenuReader.WindowMenu(hwnd));
        return titles;
    }

    void SetTitles(List<MenuNode> nodes)
    {
        if (_open is not null && _titles.Contains(_open)) PopupWindow.CloseAll(true);
        foreach (BarItem old in _titles) _left.Children.Remove(old);
        _titles.Clear();
        foreach (MenuNode node in nodes)
        {
            var item = new BarItem(node.Text, new TextBlock { Text = node.Text, VerticalAlignment = VerticalAlignment.Center }) { Kind = AutomationControlType.MenuItem };
            if (node.Children is { } children) item.Open = i => ShowMenuFor(i, children);
            else item.Click = node.Invoke;
            _titles.Add(item);
            _left.Children.Add(Wire(item));
        }
    }

    // ---- status items -----------------------------------------------------

    /// <summary>All words, in the language of now.</summary>
    void UpdateNames()
    {
        _system.AutomationName = Say.It("Windows menu", "Menu Windows");
        SetText(_appNameText, _tracker.Active?.App.Name ?? "Desktop");
        _appName.AutomationName = _appNameText.Text;
        _previous.AutomationName = Say.It("Previous", "Sebelumnya");
        _next.AutomationName = Say.It("Next", "Berikutnya");
        _bell.AutomationName = Say.It("Notifications", "Pemberitahuan");
        _themes.AutomationName = Say.It("Themes", "Tema");
        _controls.AutomationName = Say.It("Controls", "Kontrol");
        UpdateClock();
        UpdateBattery();
        UpdateVolume();
        UpdateMusic();
        RefreshNetwork();
    }

    public void UpdateClock()
    {
        DateTime now = DateTime.Now;
        SetText(_clockText, Say.BarTime(now));
        _clock.AutomationName = Say.It("Clock, ", "Jam, ") + _clockText.Text;
        _clockTimer.Interval = TimeSpan.FromSeconds(60.05 - now.Second - now.Millisecond / 1000.0); // next full minute
    }

    void UpdateBattery()
    {
        bool has = GetSystemPowerStatus(out SYSTEM_POWER_STATUS status) && status.BatteryFlag != 255
                   && (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
        _batteryItem.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has) return;
        bool charging = status.ACLineStatus == 1;
        _battery.Set(status.BatteryLifePercent / 100.0, charging);
        SetText(_batteryText, status.BatteryLifePercent + "%");
        _batteryItem.AutomationName = Say.It("Battery ", "Baterai ") + _batteryText.Text + (charging ? Say.It(", plugged in", ", tersambung ke daya") : "");
    }

    void UpdateVolume()
    {
        AudioWatcher audio = _panels.Audio;
        bool silent = !audio.Available || audio.Muted;
        _volumeMark.Level = silent ? 0 : audio.Level;
        _volume.AutomationName = "Volume" + (audio.Available ? " " + Math.Round(audio.Level * 100) + "%" + (audio.Muted ? Say.It(", muted", ", dibisukan") : "") : "");
    }

    /// <summary>The buttons are there while an app has something to play; the title only while it plays.</summary>
    void UpdateMusic()
    {
        NowPlaying music = _panels.Music;
        _media.Visibility = music.Any ? Visibility.Visible : Visibility.Collapsed;
        if (!music.Any) return;
        MusicPanel.Buttons(music, _previous, _play, _playMark, _next);
        MusicPanel.Paint(_cover, music, 20, ref _coverShown);
        bool fresh = music.Playing && (_song.Visibility != Visibility.Visible || _song.Text != music.Title);
        SetText(_song, music.Title);
        _song.Visibility = music.Playing ? Visibility.Visible : Visibility.Collapsed;
        if (fresh && Ui.Moves) _song.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        _music.AutomationName = Say.It("Now playing, ", "Sedang diputar, ") + music.Title;
    }

    async void RefreshNetwork()
    {
        var (icon, name) = await Task.Run(ReadNetwork);
        _networkMark.Icon = icon ?? "wifi";
        _networkMark.Opacity = icon is null ? PanelButton.Away : 1;
        _network.AutomationName = name;
    }

    static (string? Icon, string Name) ReadNetwork()
    {
        bool wifi = false, wired = false;
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                if (nic.GetIPProperties().GatewayAddresses.Count == 0) continue; // not a route to anywhere
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) wifi = true;
                else wired = true;
            }
        }
        catch (NetworkInformationException) { }
        return wired ? ("cable", "Ethernet") : wifi ? ("wifi", "Wi-Fi") : (null, Say.It("Network, not connected", "Jaringan, tidak tersambung"));
    }

    // ---- memory -----------------------------------------------------------

    /// <summary>Runs every 2 seconds, and only while the bar shows it.</summary>
    void ReadRam()
    {
        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref status)) return;
        _reading = new RamReading(status.ullTotalPhys, status.ullAvailPhys);
        if (Log.Diagnosing) Log.Diag($"ram read, managed heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB");
        if (_settings.RamDisplay == RamDisplay.Hidden) return;
        ShowRam();
    }

    void UpdateRamTimer()
    {
        bool run = !_hidden && _settings.RamDisplay != RamDisplay.Hidden;
        if (run == _ramTimer.IsEnabled) return;
        Log.Diag(run ? "ram timer on" : "ram timer off");
        if (!run)
        {
            _ramTimer.Stop();
            return;
        }
        ReadRam();
        _ramTimer.Start();
    }

    void ShowRam()
    {
        string text = RamFormat.Indicator(_reading, _settings.RamDisplay);
        SetText(_ramText, Spaced(text));
        _ram.AutomationName = text;
    }

    /// <summary>An en space: name and number stand a little further apart than two words.</summary>
    static string Spaced(string text) => text.Replace("RAM ", "RAM\u2002");

    void ApplyRamSettings()
    {
        RamDisplay mode = _settings.RamDisplay;
        _ram.Visibility = mode == RamDisplay.Hidden ? Visibility.Collapsed : Visibility.Visible;
        if (mode != RamDisplay.Hidden)
        {
            // Fixed width for the widest possible text, so the icons beside it never shift.
            TextBlock probe = Number(Spaced(RamFormat.WidestIndicator(_reading.Total, mode)));
            (probe.FontFamily, probe.FontSize) = (Ui.Font, Ui.FontSize);
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _ramText.Width = Math.Ceiling(probe.DesiredSize.Width) + 1;
            ShowRam();
        }
        UpdateRamTimer();
    }
}
