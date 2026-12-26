using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TryMe;

/// <summary>The app's settings. Every change applies at once and is saved a moment later.</summary>
internal sealed class SettingsWindow : Window
{
    readonly Settings _settings;
    readonly SystemChanges _system;
    readonly Func<string, bool> _restore;
    readonly IEnumerable<string> _takenHotkeys;
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly StackPanel _stack = new() { Margin = new Thickness(24, 16, 24, 22) };
    ListBox _backups = null!;
    TextBlock _backupStatus = null!;
    ComboBox? _ram, _mode;
    Language _language;

    public SettingsWindow(Settings settings, SystemChanges system, Func<string, bool> restoreBackup, IEnumerable<string> takenHotkeys)
    {
        (_settings, _system, _restore, _takenHotkeys) = (settings, system, restoreBackup, takenHotkeys);
        Width = 440;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = new ScrollViewer
        {
            Content = _stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = SystemParameters.WorkArea.Height * 0.88,
        };
        Shade();
        Fill();
        settings.Changed += OnSettingsChanged;
        Theme.Changed += Shade;
        _save.Tick += (_, _) => Store();
        Closed += (_, _) =>
        {
            settings.Changed -= OnSettingsChanged;
            Theme.Changed -= Shade;
            if (_save.IsEnabled) Store();
        };
    }

    void Store()
    {
        _save.Stop();
        _settings.Save();
    }

    /// <summary>Light or dark like the glass.</summary>
    void Shade()
    {
#pragma warning disable WPF0001 // Fluent theme
        ThemeMode = Theme.Dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
    }

    /// <summary>The panels can change some of these too, and another language means other words.</summary>
    void OnSettingsChanged()
    {
        if (_language != Say.Language)
        {
            Fill();
            return;
        }
        if (_ram is not null && _ram.SelectedIndex != (int)_settings.RamDisplay) _ram.SelectedIndex = (int)_settings.RamDisplay;
        if (_mode is not null && _mode.SelectedIndex != (int)_settings.Appearance) _mode.SelectedIndex = (int)_settings.Appearance;
    }

    void Fill()
    {
        Settings settings = _settings;
        _language = Say.Language;
        _stack.Children.Clear();
        Title = Say.It("TryMe Settings", "Pengaturan TryMe");

        Choice(Say.It("Language", "Bahasa"), new[] { "English", "Bahasa Indonesia" }, (int)settings.Language, i => settings.Language = (Language)i);

        Heading("Dock");
        Slider(Say.It("Icon size", "Ukuran ikon"), 32, 80, 4, settings.IconSize, v => v.ToString("0") + " px", v => settings.IconSize = v);
        Slider(Say.It("Magnification", "Kekuatan pembesaran"), 1.0, 2.2, 0.1, settings.Magnification,
            v => v <= 1.001 ? Say.It("Off", "Mati") : v.ToString("0.0", Say.Culture) + "×", v => settings.Magnification = v);
        Check(Say.It("Hide the Dock automatically", "Sembunyikan Dock otomatis"), settings.DockAutoHide, v => settings.DockAutoHide = v);

        Heading("Menu Bar");
        _ram = Choice(Say.It("RAM in the menu bar", "Indikator RAM"),
            new[] { Say.It("Percent", "Persen"), Say.It("GB used / total", "GB terpakai / total"), Say.It("Hidden", "Sembunyikan") },
            (int)settings.RamDisplay, i => settings.RamDisplay = (RamDisplay)i);

        Heading("Windows");
        Check(Say.It("Remove the Windows taskbar", "Hilangkan taskbar Windows"), settings.HideTaskbar, v => settings.HideTaskbar = v,
            Say.It("The taskbar comes back when you quit TryMe", "Taskbar kembali saat TryMe ditutup"));
        Check(Say.It("Open apps in a window, not full size", "Buka jendela aplikasi tidak penuh layar"), settings.WindowedApps, v => settings.WindowedApps = v);
        Check(Say.It("Send a full screen app to the Dock when you switch apps", "Simpan aplikasi layar penuh ke Dock saat pindah aplikasi"), settings.FullscreenSpaces, v => settings.FullscreenSpaces = v);

        Heading(Say.It("Mac features", "Fitur Mac"));
        Check(Say.It("Alt+Tab opens TryMe's app switcher", "Alt+Tab memakai pengalih aplikasi TryMe"), settings.AppSwitcher, v => settings.AppSwitcher = v);
        Check(Say.It("Slide when switching virtual desktops (Ctrl+Win+Left/Right)", "Geser layar saat pindah desktop virtual (Ctrl+Win+Kiri/Kanan)"), settings.SpaceSlide, v => settings.SpaceSlide = v);
        Check(Say.It("3-finger swipe switches apps; 4-finger pinch/spread opens Launchpad or Desktop", "Geser 3 jari pindah aplikasi; cubit/buka 4 jari untuk Launchpad atau Desktop"), settings.TouchpadSwipe, v => settings.TouchpadSwipe = v,
            Say.It("Your Windows 3-finger gesture comes back when you quit TryMe", "Gesture 3 jari Windows kembali saat TryMe ditutup"));
        Check(Say.It("Quick Look in File Explorer (Space)", "Quick Look di File Explorer (Spasi)"), settings.QuickLook, v => settings.QuickLook = v);
        Check(Say.It("Window tiling menu when hovering the green button", "Menu tata letak jendela saat kursor di tombol hijau"), settings.WindowTiling, v => settings.WindowTiling = v);
        Check(Say.It("Animate windows into the Dock on minimize and restore", "Animasi jendela mengecil dan membesar ke ikon Dock"), settings.DockScale, v => settings.DockScale = v);
        Check(Say.It("Keyboard shortcuts", "Pintasan keyboard"), settings.Shortcuts, v => settings.Shortcuts = v);
        Shortcut("Spotlight", Hotkeys.Id.Spotlight);
        Shortcut("Mission Control", Hotkeys.Id.MissionControl);
        Shortcut("Launchpad", Hotkeys.Id.Launchpad);
        Shortcut(Say.It("Screenshot", "Tangkapan layar"), Hotkeys.Id.Screenshot);
        Check(Say.It("Spotlight also searches your files", "Spotlight juga mencari file di folder Anda"), settings.SpotlightFiles, v => settings.SpotlightFiles = v);

        Heading(Say.It("Hot corners", "Sudut aktif"));
        Check(Say.It("Do something when the pointer rests in a corner", "Jalankan aksi saat kursor didiamkan di sudut layar"), settings.HotCorners, v => settings.HotCorners = v);
        Corner(Say.It("Top left", "Kiri atas"), settings.CornerTopLeft, v => settings.CornerTopLeft = v);
        Corner(Say.It("Top right", "Kanan atas"), settings.CornerTopRight, v => settings.CornerTopRight = v);
        Corner(Say.It("Bottom left", "Kiri bawah"), settings.CornerBottomLeft, v => settings.CornerBottomLeft = v);
        Corner(Say.It("Bottom right", "Kanan bawah"), settings.CornerBottomRight, v => settings.CornerBottomRight = v);

        Heading(Say.It("Appearance", "Tampilan"));
        _mode = Choice(Say.It("Mode", "Mode tampilan"),
            new[] { Say.It("Follow the wallpaper", "Ikuti wallpaper"), Say.It("Light", "Terang"), Say.It("Dark", "Gelap"), Say.It("Auto (day / night)", "Otomatis (siang / malam)") },
            (int)settings.Appearance, i => settings.Appearance = (ThemeChoice)i);
        _mode.ToolTip = Say.It("Light, Dark and Auto (07:00–18:00 light) change Windows too, until you quit TryMe", "Terang, Gelap dan Otomatis (07.00–18.00 terang) juga mengubah Windows, sampai TryMe ditutup");
        Check(Say.It("Use TryMe's wallpaper", "Pakai wallpaper TryMe"), settings.MacWallpaper, v => settings.MacWallpaper = v,
            _system.WallpaperBlocked ? Say.It("Windows is showing a slideshow, so the wallpaper stays as it is", "Windows sedang memutar tayangan slide, jadi wallpaper tidak diganti")
                : Say.It("Your own wallpaper comes back when you quit TryMe", "Wallpaper Anda kembali saat TryMe ditutup"));
        Check(Say.It("Use TryMe's pointers", "Pakai kursor TryMe"), settings.MacCursors, v => settings.MacCursors = v,
            Say.It("Your own pointers come back when you quit TryMe", "Kursor Anda kembali saat TryMe ditutup"));
        string? explorerBlock = ExplorerGlass.BlockReason(settings.LightExplorerGlass);
        Check(Say.It("Use TryMe's look in File Explorer", "Pakai tampilan TryMe di File Explorer"), settings.GlassExplorer, v => settings.GlassExplorer = v, explorerBlock);
        Check(Say.It("Light translucency in File Explorer during Light mode", "Transparan ringan di File Explorer saat mode Terang"), settings.LightExplorerGlass, v => settings.LightExplorerGlass = v,
            Say.It("Uses light Acrylic on the title bar and subtle whole-window translucency without injecting into Explorer", "Memakai Acrylic terang di baris judul dan transparan ringan tanpa menyuntikkan kode ke Explorer"));
        if (settings.GlassExplorer && explorerBlock is not null)
            _stack.Children.Add(new TextBlock { Text = explorerBlock, TextWrapping = TextWrapping.Wrap, Opacity = 0.72, FontSize = 11.5, Margin = new Thickness(24, 2, 0, 2) });
        Check(Say.It("Use round window buttons in other apps", "Pakai tombol jendela bulat di aplikasi lain"), settings.RoundButtons, v => settings.RoundButtons = v);

        Heading(Say.It("Backups", "Cadangan"), Say.It("TryMe makes one before it changes a Windows setting and keeps the latest 20",
            "TryMe membuatnya sebelum mengubah pengaturan Windows dan menyimpan 20 yang terbaru"));
        _backups = new ListBox { Height = 150, Margin = new Thickness(0, 8, 0, 0) };
        _backupStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.82, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetName(_backups, Say.It("List of backups", "Daftar cadangan"));
        _stack.Children.Add(_backups);
        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(Button(Say.It("Back up now", "Buat cadangan sekarang"), () =>
        {
            string? path = _system.Backup(Say.It("Made by you", "Dibuat manual"), false);
            _backupStatus.Text = path is null
                ? Say.It("The backup could not be saved; see error.log in TryMe's folder.", "Cadangan gagal disimpan; lihat error.log di folder TryMe.")
                : Say.It("Backup saved.", "Cadangan disimpan.");
            FillBackups();
        }));
        buttons.Children.Add(Button(Say.It("Restore", "Pulihkan"), () =>
        {
            if (_backups.SelectedItem is not ListBoxItem { Tag: string path })
            {
                _backupStatus.Text = Say.It("Choose a backup in the list first.", "Pilih cadangan di daftar dulu.");
                return;
            }
            bool ok = _restore(path);
            _backupStatus.Text = ok
                ? Say.It("Backup restored. What you had before was backed up too, so you can go back.", "Cadangan dipulihkan. Keadaan sebelum pemulihan juga dicadangkan, jadi bisa dikembalikan.")
                : Say.It("The backup could not be read; nothing was changed.", "Cadangan tidak dapat dibaca; tidak ada yang diubah.");
            FillBackups();
        }));
        buttons.Children.Add(Button(Say.It("Open folder", "Buka folder"), () =>
        {
            Directory.CreateDirectory(_system.Backups.Folder);
            Ui.Open(AppResolver.ExplorerPath, "\"" + _system.Backups.Folder + "\"");
        }));
        _stack.Children.Add(buttons);
        _stack.Children.Add(_backupStatus);
        FillBackups();

        Heading(Say.It("Startup", "Mulai"));
        var startup = new CheckBox { Content = Say.It("Start with Windows", "Jalankan saat Windows dimulai"), IsChecked = Autostart.On, Margin = new Thickness(0, 6, 0, 0) };
        startup.Checked += (_, _) => Autostart.On = true;
        startup.Unchecked += (_, _) => Autostart.On = false;
        _stack.Children.Add(startup);
    }

    /// <summary>Apply now, write to disk once the user stops moving things.</summary>
    void Apply(Action change)
    {
        change();
        _settings.Notify();
        _save.Stop();
        _save.Start();
    }

    void FillBackups()
    {
        _backups.Items.Clear();
        foreach (var (path, backup) in _system.Backups.List())
            _backups.Items.Add(new ListBoxItem
            {
                Tag = path,
                Content = backup.Created.ToString("d MMM yyyy  HH':'mm':'ss", Say.Culture) + "   " + backup.Reason + (backup.Automatic ? Say.It(" (automatic)", " (otomatis)") : ""),
            });
        _backups.Visibility = _backups.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 6), Padding = new Thickness(12, 4, 12, 5) };
        button.Click += (_, _) => click();
        return button;
    }

    static ComboBox Box(string name, IEnumerable<string> choices, int chosen)
    {
        var box = new ComboBox { Width = 190, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (string choice in choices) box.Items.Add(choice);
        box.SelectedIndex = chosen;
        AutomationProperties.SetName(box, name);
        return box;
    }

    ComboBox Choice(string text, string[] choices, int chosen, Action<int> set)
    {
        ComboBox box = Box(text, choices, chosen);
        box.Margin = new Thickness(0, 4, 0, 0);
        box.SelectionChanged += (_, _) => Apply(() => set(box.SelectedIndex));
        _stack.Children.Add(new TextBlock { Text = text });
        _stack.Children.Add(box);
        return box;
    }

    void Corner(string text, CornerAction value, Action<CornerAction> set)
    {
        string[] choices =
        {
            Say.It("None", "Tidak ada"), "Mission Control", "Launchpad", Say.It("Show desktop", "Tampilkan desktop"), "Spotlight", Say.It("Notifications", "Notifikasi"),
        };
        ComboBox box = Box(text, choices, (int)value);
        box.SelectionChanged += (_, _) => Apply(() => set((CornerAction)box.SelectedIndex));
        Grid row = Kit.Row(0, (110, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }), (-1, box));
        row.Margin = new Thickness(28, 6, 0, 0);
        _stack.Children.Add(row);
    }

    /// <summary>What a shortcut opens and its keys; faint when another app has taken them.</summary>
    void Shortcut(string name, Hotkeys.Id id)
    {
        static TextBlock Text(string text) => new() { Text = text };
        string keys = Hotkeys.Keys(id);
        bool taken = _takenHotkeys.Contains(keys);
        Grid row = Kit.Row(16, (-1, Text(name)), (0, Text(taken ? Say.It("In use by another app", "Dipakai aplikasi lain") : "")), (0, Text(keys)));
        (row.Margin, row.Opacity) = (new Thickness(28, 6, 0, 0), taken ? PanelButton.Away : 1);
        _stack.Children.Add(row);
    }

    void Heading(string text, string? tip = null) => _stack.Children.Add(new TextBlock
    {
        Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 10), ToolTip = tip,
    });

    void Check(string text, bool value, Action<bool> set, string? tip = null)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 6, 0, 0), ToolTip = tip };
        // Checked/Unchecked rather than Click: screen readers toggle the box without a click.
        RoutedEventHandler changed = (_, _) => Apply(() => set(box.IsChecked == true));
        box.Checked += changed;
        box.Unchecked += changed;
        _stack.Children.Add(box);
    }

    void Slider(string text, double min, double max, double step, double value, Func<double, string> format, Action<double> set)
    {
        var shown = new TextBlock { Text = format(value), HorizontalAlignment = HorizontalAlignment.Right, Opacity = 0.82 };
        var header = new Grid();
        header.Children.Add(new TextBlock { Text = text });
        header.Children.Add(shown);
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 2,
            Margin = new Thickness(0, 2, 0, 10),
        };
        AutomationProperties.SetName(slider, text);
        slider.ValueChanged += (_, e) =>
        {
            shown.Text = format(e.NewValue);
            Apply(() => set(e.NewValue));
        };
        _stack.Children.Add(header);
        _stack.Children.Add(slider);
    }
}
