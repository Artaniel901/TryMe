using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace TryMe;

/// <summary>
/// The panel at the top right. "Controls": brightness, sound, radios, nine switches, music, meters
/// and the apps in the background. "Today": the month and what came in.
/// </summary>
internal sealed class ControlPanel : GlassPanel
{
    const double Side = 20, Top_ = 14, HeadHeight = 36, Bottom_ = 18;
    readonly Settings _settings;
    readonly AudioWatcher _audio;
    readonly NowPlaying _music;
    readonly KeepAwake _awake;
    readonly WindowTracker _tracker;
    readonly Action _openThemes;
    readonly DateOnly _today = DateOnly.FromDateTime(DateTime.Today);
    int _year, _month;
    int? _brightness;
    bool _showsToday;
    PanelButton? _chosenTab;

    /// <summary>The user went from one tab to the other.</summary>
    public event Action? TabChanged;
    public bool ShowsToday => _showsToday;

    public ControlPanel(Settings settings, AudioWatcher audio, NowPlaying music, KeepAwake awake, WindowTracker tracker, bool today, Action openThemes)
        : base("TryMe Controls", fromTop: true)
    {
        (_settings, _audio, _music, _awake, _tracker, _showsToday, _openThemes) = (settings, audio, music, awake, tracker, today, openThemes);
        (_year, _month) = (_today.Year, _today.Month);
    }

    protected override Point Place(Size panel, Size screen) => new(screen.Width - 13 - panel.Width, 42);

    protected override UIElement First => _chosenTab!;

    public void Switch(bool today)
    {
        if (today == _showsToday) return;
        _showsToday = today;
        Rebuild();
        TabChanged?.Invoke();
        First.Focus();
    }

    protected override UIElement Build()
    {
        Grid head = Head();
        head.Margin = new Thickness(Side, Top_, Side, 0);
        FrameworkElement content = _showsToday ? Today() : Controls();
        content.Margin = new Thickness(Side, 0, Side, Bottom_);
        // On a low screen the tabs stay and the rest moves with the wheel.
        var rest = new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false,
            MaxHeight = Math.Max(200, SystemParameters.PrimaryScreenHeight - 54 - Top_ - HeadHeight),
        };
        return new Border { Width = 422, Child = Kit.Stack(head, rest) };
    }

    Grid Head()
    {
        PanelButton Tab(string name, bool today)
        {
            bool here = today == _showsToday;
            var tab = new PanelButton(name, Kit.Text(name, 16, bold: here, soft: !here), () => Switch(today), 6)
            {
                Height = 32, FillsWhenHot = false, Kind = AutomationControlType.TabItem, Checked = here,
            };
            if (here) _chosenTab = tab;
            return tab;
        }
        PanelButton controls = Tab(Say.It("Controls", "Kontrol"), false), day = Tab(Say.It("Today", "Hari ini"), true);
        day.Margin = new Thickness(14, 0, 0, 0);
        Grid head = Kit.Row(4, (0, controls), (0, day), (-1, null),
            (32, Kit.Square(Say.It("Themes", "Tema"), "palette", _openThemes)),
            (32, Kit.Square(Say.It("Settings", "Pengaturan"), "gear", () => Leave("ms-settings:"))));
        head.Height = HeadHeight;
        return head;
    }

    /// <summary>Close and open something else.</summary>
    void Leave(string target)
    {
        Dismiss(false);
        Ui.Open(target);
    }

    // ---- controls ------------------------------------------------------------------

    StackPanel Controls() => Kit.Stack(Kit.Section(Kit.Stack(Light(), Sound()), first: true), Kit.Section(Networks()), Kit.Section(Nine()), Music(), Meters(), Others());

    static Grid Lamp(Mark icon, string name, Ticks ticks, TextBlock number)
    {
        number.HorizontalAlignment = HorizontalAlignment.Right;
        ticks.AutomationName = name;
        Grid row = Kit.Row(12, (18, icon), (78, Kit.Text(name, bold: true)), (-1, ticks), (34, number));
        row.Height = 38;
        return row;
    }

    UIElement Light()
    {
        TextBlock number = Kit.Number();
        var ticks = new Ticks(34, 18, v =>
        {
            _brightness = (int)v;
            number.Text = _brightness + "%";
            Brightness.Set((int)v);
        }) { Least = 10 };
        Grid row = Lamp(new Mark("sun"), Say.It("Brightness", "Kecerahan"), ticks, number);
        void Show()
        {
            row.Visibility = _brightness is null ? Visibility.Collapsed : Visibility.Visible; // an external monitor has no brightness here
            ticks.Value = _brightness ?? 0;
            number.Text = _brightness + "%";
        }
        Show();
        _ = Load();
        return row;

        async Task Load()
        {
            int? level = await Brightness.Read();
            if (Closing_ || level is null) return;
            _brightness = level;
            Show();
        }
    }

    UIElement Sound()
    {
        TextBlock number = Kit.Number();
        var icon = new Mark("sound");
        var ticks = new Ticks(34, 18, v => _audio.SetLevel((float)(v / 100)));
        Grid row = Lamp(icon, Say.It("Sound", "Suara"), ticks, number);
        void Show()
        {
            row.IsEnabled = _audio.Available;
            row.Opacity = _audio.Available ? 1 : PanelButton.Away;
            double level = _audio.Muted || !_audio.Available ? 0 : Math.Round(_audio.Level * 100);
            (ticks.Value, number.Text, icon.Level) = (level, level + "%", level / 100);
        }
        Show();
        _audio.Changed += Show;
        Later(() => _audio.Changed -= Show);
        return row;
    }

    // ---- Wi-Fi and Bluetooth ----

    UIElement Networks() => Kit.Row(20,
        (-1, Network("Wi-Fi", "wifi", RadioKind.WiFi, "ms-availablenetworks:", "ms-settings:network-wifi", WifiName)),
        (-1, Network("Bluetooth", "bluetooth", RadioKind.Bluetooth, "ms-settings:bluetooth", "ms-settings:bluetooth", () => Say.It("On", "Menyala"))));

    /// <summary>The switch turns the radio on and off; its name opens Windows' list of networks or devices.</summary>
    UIElement Network(string name, string icon, RadioKind kind, string list, string page, Func<string> whenOn)
    {
        TextBlock state = Kit.Text("", 12, soft: true);
        var sign = new SwitchMark();
        Radio? radio = null;
        bool known = false;
        Action press = () => { };
        var toggle = new PanelButton(name, sign, () => press(), 11) { Height = 22, FillsWhenHot = false, Checked = false };
        var open = new PanelButton(name, Kit.Row(12, (18, new Mark(icon)), (-1, Kit.Lines(Kit.Text(name, bold: true), state))),
            () => Leave(list)) { FillsWhenHot = false };
        Grid row = Kit.Row(12, (-1, open), (38, toggle));
        row.Height = 42;
        press = () => _ = Flip();
        _ = Load();
        return row;

        void Show()
        {
            bool on = radio?.State == RadioState.On;
            (sign.On, toggle.Checked) = (on, on);
            state.Text = radio is null ? Say.It("Unavailable", "Tidak tersedia") : on ? whenOn() : Say.It("Off", "Mati");
            open.AutomationName = name + ", " + state.Text;
            row.Opacity = radio is null ? PanelButton.Away : 1;
        }

        async Task Load()
        {
            radio = await Radios.Find(kind);
            if (Closing_) return;
            known = true;
            Show();
            if (radio is null) return;
            void Changed(Radio sender, object args) => Dispatcher.BeginInvoke(() => { if (!Closing_) Show(); });
            radio.StateChanged += Changed;
            Later(() => radio.StateChanged -= Changed);
        }

        async Task Flip()
        {
            if (!known) return;
            if (radio is null)
            {
                Leave(page);
                return;
            }
            await Radios.Set(radio, radio.State != RadioState.On);
            if (!Closing_) Show();
        }
    }

    /// <summary>The name of the wireless network in use.</summary>
    static string WifiName()
    {
        try
        {
            string? name = NetworkInformation.GetConnectionProfiles()
                .FirstOrDefault(p => p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)?.ProfileName;
            if (!string.IsNullOrWhiteSpace(name)) return name;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { Log.Write("Wi-Fi name: " + e.Message); }
        return Say.It("Not connected", "Tidak tersambung");
    }

    // ---- nine switches ----

    UIElement Nine()
    {
        UIElement[] tiles =
        {
            Tile("quiet", Say.It("Do Not Disturb", "Jangan Ganggu"), "ms-settings:notifications", () => Task.Run(DoNotDisturb.Get), on => Task.Run(() => DoNotDisturb.Set(on))),
            Tile("dark", Say.It("Dark Mode", "Mode Gelap"), "ms-settings:colors", () => Task.FromResult<bool?>(Theme.Dark), on =>
            {
                _settings.Appearance = on ? ThemeChoice.Dark : ThemeChoice.Light;
                _settings.Commit(); // Windows and the glass follow; this panel is built again
                return Task.FromResult(true);
            }),
            Tile("awake", Say.It("Keep Awake", "Tetap Menyala"), "ms-settings:powersleep", () => Task.FromResult<bool?>(_awake.On), on => Task.FromResult(_awake.Set(on))),
            Tile("plane", Say.It("Airplane Mode", "Mode Pesawat"), "ms-settings:network-airplanemode", () => Task.Run(Airplane.Get), on => Task.Run(() => Airplane.Set(on))),
            Tile("hotspot", "Hotspot", "ms-settings:network-mobilehotspot", Hotspot.Get, Hotspot.Set),
            Tile("night", Say.It("Night Light", "Cahaya Malam"), "ms-settings:nightlight", () => Task.Run(NightLight.Get), on => Task.Run(() => NightLight.Set(on))),
            Tile("cast", "Cast", false, () => Native.PressWinKey(0x4B)), // Win+K
            Tile("captions", Say.It("Live Captions", "Teks Langsung"), Native.FindWindow("LiveCaptionsDesktopWindow", null) != IntPtr.Zero, () => Native.PressWinKey(0x4C, control: true)), // Win+Ctrl+L
            Tile("dictate", Say.It("Dictation", "Dikte"), false, () => Native.PressWinKey(0x48)), // Win+H
        };
        var grid = new Grid { Margin = new Thickness(-6, 0, 0, 0) };
        for (int i = 0; i < 5; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i % 2 == 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 3; i++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(i == 0 ? 36 : 40) });
        for (int i = 0; i < tiles.Length; i++)
        {
            Grid.SetColumn(tiles[i], i % 3 * 2);
            Grid.SetRow(tiles[i], i / 3);
            ((FrameworkElement)tiles[i]).VerticalAlignment = VerticalAlignment.Bottom;
            grid.Children.Add(tiles[i]);
        }
        return grid;
    }

    static (PanelButton Tile, Action<bool> Show) Tile(string icon, string name, Action run)
    {
        var mark = new Mark(icon, 17);
        var circle = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Child = mark };
        TextBlock text = Kit.Text(name, 12, bold: true);
        text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        (text.MinWidth, text.Margin) = (Math.Ceiling(text.DesiredSize.Width), new Thickness(7, 0, 0, 0)); // as wide as when it is on: nothing moves
        var tile = new PanelButton(name, new StackPanel { Orientation = Orientation.Horizontal, Children = { circle, text } }, run) { Height = 36, FillsWhenHot = false };
        bool on = false;
        tile.Painted = () =>
        {
            circle.Background = on ? Theme.Lit : tile.Glow;
            mark.SetValue(Mark.ForegroundProperty, on ? Theme.OnLit : Theme.Soft);
            (text.Foreground, text.FontWeight) = on ? (Theme.Ink, FontWeights.SemiBold) : (Theme.Soft, FontWeights.Normal);
        };
        tile.Painted();
        return (tile, value => { on = value; tile.Painted(); });
    }

    /// <summary>A switch. Where this PC does not offer it, it is faint and leads to its page in Windows' settings.</summary>
    UIElement Tile(string icon, string name, string page, Func<Task<bool?>> read, Func<bool, Task<bool>> set)
    {
        Action press = () => { };
        var (tile, show) = Tile(icon, name, () => press());
        tile.Checked = false;
        bool busy = false;
        _ = Read();
        return tile;

        async Task Read()
        {
            bool? on = await read();
            if (Closing_) return;
            tile.Checked = on == true;
            tile.Opacity = on is null ? PanelButton.Away : 1;
            tile.AutomationName = on is null ? name + ", " + Say.It("unavailable", "tidak tersedia") : name;
            show(on == true);
            press = on is null ? () => Leave(page) : () => _ = Flip();
        }

        async Task Flip()
        {
            if (busy) return;
            busy = true;
            bool on = tile.Checked != true;
            show(on); // at once; Windows may take a second
            await set(on);
            busy = false;
            if (!Closing_) await Read();
        }
    }

    /// <summary>Something Windows shows itself; the window from before must be active for it.</summary>
    UIElement Tile(string icon, string name, bool on, Action run)
    {
        var (tile, show) = Tile(icon, name, () =>
        {
            Dismiss(true);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, run);
        });
        show(on);
        return tile;
    }

    // ---- music ----

    UIElement Music()
    {
        var cover = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(9) };
        TextBlock title = Kit.Text("", bold: true), artist = Kit.Text("", 12, soft: true);
        var play = new Mark("play");
        PanelButton previous = Kit.Square(Say.It("Previous", "Sebelumnya"), "previous", _music.Previous, 36, 9),
            toggle = new(Say.It("Play", "Putar"), play, _music.Toggle, 9) { Width = 36, Height = 36 },
            next = Kit.Square(Say.It("Next", "Berikutnya"), "next", _music.Next, 36, 9);
        Border section = Kit.Section(Kit.Row(2, (46, cover), (8, null), (-1, Kit.Lines(title, artist)), (36, previous), (36, toggle), (36, next)));
        string shown = "";
        void Show()
        {
            section.Visibility = _music.Any ? Visibility.Visible : Visibility.Collapsed;
            (title.Text, artist.Text) = (_music.Title, _music.Artist);
            MusicPanel.Buttons(_music, previous, toggle, play, next);
            MusicPanel.Paint(cover, _music, 46, ref shown);
        }
        Show();
        _music.Changed += Show;
        Later(() => _music.Changed -= Show);
        return section;
    }

    // ---- meters ----

    UIElement Meters()
    {
        var meters = new SystemMeters();
        static (StackPanel Cell, Ticks Ticks, TextBlock Number, TextBlock Detail) Meter(string name)
        {
            TextBlock title = Kit.Text(name), number = Kit.Number(18, font: Kit.Display), detail = Kit.Number(12, soft: true);
            detail.Margin = new Thickness(6, 0, 0, 0);
            var top = new BaselineRow(19.5, title, detail, number);
            var ticks = new Ticks(28, 9) { AutomationName = name, Margin = new Thickness(0, 7, 0, 0) };
            return (Kit.Stack(top, ticks), ticks, number, detail);
        }
        var battery = Meter(Say.It("Battery", "Baterai"));
        var cpu = Meter(Say.It("CPU", "Prosesor"));
        var memory = Meter(Say.It("Memory", "Memori"));
        var gpu = Meter(Say.It("GPU", "Grafis"));
        static void Put(Ticks ticks, TextBlock number, double? value) =>
            (ticks.Value, number.Text) = value is { } v && !double.IsNaN(v) ? (v, Math.Round(v) + "%") : (0, "");
        void Show(bool first) // a load takes two readings: before the second one there is nothing to say
        {
            SystemMeters.Reading now = meters.Read();
            battery.Cell.Visibility = now.Battery is null ? Visibility.Collapsed : Visibility.Visible;
            Put(battery.Ticks, battery.Number, now.Battery ?? 0);
            battery.Detail.Text = !now.PluggedIn && now.Left is { } left ? Say.Duration(left) : "";
            Put(cpu.Ticks, cpu.Number, first ? null : now.Cpu);
            Put(memory.Ticks, memory.Number, 100 * now.UsedGb / now.AllGb);
            gpu.Cell.Visibility = now.Gpu is null ? Visibility.Collapsed : Visibility.Visible;
            Put(gpu.Ticks, gpu.Number, first ? null : now.Gpu);
        }
        Show(first: true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromSeconds(1);
            Show(first: false);
        };
        timer.Start();
        Later(() => { timer.Stop(); meters.Dispose(); });
        return Kit.Section(Pairs(12, battery.Cell, cpu.Cell, memory.Cell, gpu.Cell));
    }

    /// <summary>Two columns, 28 apart, filled row by row; what is not there leaves no hole.</summary>
    static Panel Pairs(double down, params FrameworkElement[] cells)
    {
        var grid = new TwoColumns(28, down);
        foreach (FrameworkElement cell in cells) grid.Children.Add(cell);
        return grid;
    }

    // ---- apps in the background ----

    UIElement Others()
    {
        const int most = 8;
        var holder = new Border { Visibility = Visibility.Collapsed };
        _ = Load();
        return holder;

        async Task Load()
        {
            List<uint> running = await Task.Run(BackgroundApps.Read);
            if (Closing_) return;
            HashSet<string> inWindows = _tracker.Apps.Select(a => a.App.Name).ToHashSet(); // these are in the Dock already
            List<AppIdentity> apps = running.Select(AppResolver.ForProcess).OfType<AppIdentity>().Where(a => !inWindows.Contains(a.Name)).DistinctBy(a => a.Name)
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Take(most).ToList();
            if (apps.Count == 0) return;
            int pixels = (int)Math.Round(22 * VisualTreeHelper.GetDpi(this).DpiScaleX);
            TextBlock heading = Kit.Text(Say.It("Background apps", "Aplikasi latar"), 12, soft: true);
            heading.Margin = new Thickness(0, 0, 0, 6);
            Border section = Kit.Section(Kit.Stack(heading, Pairs(2, apps.Select(app =>
            {
                var icon = new Image { Source = Icons.GetStored(app.Target, pixels), Width = 22, Height = 22 };
                return (FrameworkElement)new PanelButton(app.Name, Kit.Row(10, (22, icon), (-1, Kit.Text(app.Name))), () => Leave(app.Target))
                {
                    Height = 32, Margin = new Thickness(-6, 0, -6, 0), Padding = new Thickness(6, 0, 6, 0), // the face reaches beyond the icon
                };
            }).ToArray())));
            section.Padding = new Thickness(0, 12, 0, 0);
            holder.Child = section;
            holder.Visibility = Visibility.Visible;
        }
    }

    // ---- today -----------------------------------------------------------------------

    StackPanel Today()
    {
        var month = new ContentControl { Focusable = false };
        ShowMonth(month, 0);
        var list = new StackPanel();
        Border incoming = Kit.Section(list);
        incoming.Padding = new Thickness(0, 12, 0, 0);
        incoming.Visibility = Visibility.Collapsed;
        _ = LoadNotices(list, incoming);
        return Kit.Stack(Kit.Section(month, first: true), incoming);
    }

    void ShowMonth(ContentControl holder, int focus)
    {
        var culture = Say.Culture;
        PanelButton Arrow(string icon, string name, int step) => Kit.Square(name, icon, () =>
        {
            (_year, _month) = MonthGrid.Shift(_year, _month, step);
            ShowMonth(holder, step);
        });
        TextBlock name = Kit.Text(new DateTime(_year, _month, 1).ToString("MMMM yyyy", culture), 15, bold: true);
        PanelButton back = Arrow("left", Say.It("Previous month", "Bulan sebelumnya"), -1), forward = Arrow("right", Say.It("Next month", "Bulan berikutnya"), 1);
        var days = new UniformGrid { Columns = 7 };
        var names = new UniformGrid { Columns = 7, Height = 24, Margin = new Thickness(0, 4, 0, 4) };
        for (int i = 1; i <= 7; i++)
        {
            TextBlock day = Kit.Text(culture.DateTimeFormat.AbbreviatedDayNames[i % 7], 12, soft: true);
            day.HorizontalAlignment = HorizontalAlignment.Center;
            names.Children.Add(day);
        }
        List<MonthCell> cells = MonthGrid.Build(_year, _month, DayOfWeek.Monday);
        foreach (MonthCell cell in cells.Take((cells.FindLastIndex(c => c.InMonth) / 7 + 1) * 7)) // no empty weeks
        {
            bool today = cell.InMonth && cell.Date == _today;
            TextBlock number = Kit.Number();
            number.Text = cell.InMonth ? cell.Date.Day.ToString(culture) : "";
            number.HorizontalAlignment = HorizontalAlignment.Center;
            if (today)
            {
                (number.Foreground, number.FontWeight) = (Theme.OnLit, FontWeights.SemiBold);
                System.Windows.Automation.AutomationProperties.SetName(number, Say.It("Today, ", "Hari ini, ") + Say.LongDay(DateTime.Today));
            }
            days.Children.Add(new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = today ? Theme.Lit : Brushes.Transparent, Child = number });
        }
        holder.Content = Kit.Stack(Kit.Row(4, (-1, name), (32, back), (32, forward)), names, days);
        if (focus == 0) return;
        holder.UpdateLayout(); // only now can the new arrows take the keyboard
        (focus < 0 ? back : forward).Focus();
    }

    async Task LoadNotices(StackPanel list, FrameworkElement section)
    {
        List<Notice>? found = await Task.Run(() => Notices.Read(5));
        if (Closing_ || found is null || found.Count == 0) return;
        int pixels = (int)Math.Round(26 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        foreach (Notice notice in found)
        {
            string target = AppResolver.AppsFolder + notice.AppId;
            UIElement icon = AppResolver.ShellName(target) is not null // Windows' own messages have no app behind them
                ? new Image { Source = Icons.GetStored(target, pixels), Width = 26, Height = 26 } : new Mark("bell", 20);
            TextBlock text = Kit.Text(notice.Text, 12, soft: true), time = Kit.Number(12, soft: true);
            time.Text = notice.When.Date == DateTime.Today ? Say.Time(notice.When) : Say.Day(notice.When);
            TextBlock title = Kit.Text(notice.Title, bold: true);
            UIElement words = notice.Text.Length > 0 ? Kit.Lines(title, text) : title;
            list.Children.Add(new PanelButton($"{notice.Title}, {notice.Text}, {time.Text}", Kit.Row(12, (26, icon), (-1, words), (0, time)), () => Leave("ms-actioncenter:")) { Height = 48 });
        }
        section.Visibility = Visibility.Visible;
    }
}

/// <summary>Texts of different sizes on one line: the first two from the left, the last one at the right.</summary>
internal sealed class BaselineRow : Panel
{
    readonly double _high;

    public BaselineRow(double high, params TextBlock[] texts)
    {
        _high = high;
        foreach (TextBlock text in texts) Children.Add(text);
    }

    protected override Size MeasureOverride(Size room)
    {
        foreach (UIElement child in Children) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(0, _high);
    }

    protected override Size ArrangeOverride(Size size)
    {
        const double baseline = 15.5; // from the top of the row
        double x = 0;
        for (int i = 0; i < Children.Count; i++)
        {
            var text = (TextBlock)Children[i];
            Size own = text.DesiredSize;
            double line = text.BaselineOffset;
            if (double.IsNaN(line)) line = text.FontSize * text.FontFamily.Baseline;
            double left = i == Children.Count - 1 ? size.Width - own.Width : x;
            text.Arrange(new Rect(left, baseline - line, own.Width, own.Height));
            x += own.Width;
        }
        return size;
    }
}

/// <summary>Cells in two equal columns; cells that are not shown take no place.</summary>
internal sealed class TwoColumns(double across, double down) : Panel
{
    List<UIElement> Shown => Children.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToList();

    protected override Size MeasureOverride(Size room)
    {
        List<UIElement> cells = Shown;
        double wide = (room.Width - across) / 2, high = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            cells[i].Measure(new Size(wide, double.PositiveInfinity));
            if (i % 2 == 0) high += cells[i].DesiredSize.Height + (i > 0 ? down : 0);
        }
        return new Size(room.Width, high);
    }

    protected override Size ArrangeOverride(Size size)
    {
        List<UIElement> cells = Shown;
        double wide = (size.Width - across) / 2, y = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            cells[i].Arrange(new Rect(i % 2 * (wide + across), y, wide, cells[i].DesiredSize.Height));
            if (i % 2 == 1) y += cells[i].DesiredSize.Height + down;
        }
        return size;
    }
}
