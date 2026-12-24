using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace TryMe;

/// <summary>
/// Spotlight: type to find an app, a file in your folders, a Windows setting, or the answer to a
/// sum or a conversion. Enter opens the highlighted result; Esc or a click elsewhere closes.
/// </summary>
internal sealed class SpotlightWindow : GlassPanel
{
    enum Group { Calculator, Conversion, Apps, Settings, Files, Web }

    sealed record Result(Group Group, string Title, string? Detail, string? IconTarget, Action Open, Action? Reveal = null);

    /// <summary>Pages of the Windows settings, by the names Windows itself gives them.</summary>
    static readonly (string English, string Indonesian, string Uri)[] SettingsPages =
    {
        ("Wi-Fi", "Wi-Fi", "ms-settings:network-wifi"), ("Bluetooth & devices", "Bluetooth & perangkat", "ms-settings:bluetooth"), ("Display", "Tampilan / Layar", "ms-settings:display"),
        ("Sound", "Suara", "ms-settings:sound"), ("Power & battery", "Baterai & daya", "ms-settings:powersleep"), ("Personalization / Background", "Personalisasi / Wallpaper", "ms-settings:personalization-background"),
        ("Colors / Dark mode", "Warna / Mode gelap", "ms-settings:colors"), ("Installed apps", "Aplikasi terinstal", "ms-settings:appsfeatures"), ("Windows Update", "Pembaruan Windows", "ms-settings:windowsupdate"),
        ("Storage", "Penyimpanan", "ms-settings:storagesense"), ("Mouse", "Mouse", "ms-settings:mousetouchpad"), ("Language & region / Keyboard", "Keyboard / Bahasa", "ms-settings:regionlanguage"),
        ("Accounts / Your info", "Akun", "ms-settings:yourinfo"), ("Date & time", "Tanggal & waktu", "ms-settings:dateandtime"), ("Privacy & security", "Privasi & keamanan", "ms-settings:privacy"),
        ("Notifications", "Notifikasi", "ms-settings:notifications"), ("Network & internet", "Jaringan & internet", "ms-settings:network-status"), ("About this PC", "Tentang PC ini", "ms-settings:about"),
    };

    static readonly string RatesFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TryMe", "rates.xml");

    readonly Settings _settings;
    readonly List<(Result Result, ClickTarget Row)> _rows = new();
    readonly Dictionary<string, ImageSource?> _icons = new(); // for this window only, freed when it closes
    TextBox _box = new();
    TextBlock _hint = new();
    StackPanel _list = new();
    Border _results = new();
    int _selected = -1;

    public SpotlightWindow(Settings settings) : base("Spotlight", fromTop: true)
    {
        _settings = settings;
        PreviewKeyDown += OnKey;
        ContentRendered += (_, _) =>
        {
            AppCatalog.Prepare(Search); // the stored list; read again after Spotlight closes
            if (_settings.SpotlightFiles) FileIndex.Prepare(Search);
        };
        Closed += (_, _) =>
        {
            FileIndex.Release();
            AppCatalog.RefreshAfterUse();
        };
    }

    protected override Point Place(Size panel, Size screen) => new((screen.Width - panel.Width) / 2, screen.Height * 0.2 + 20);

    protected override UIElement First => _box;

    protected override bool EscapeCloses()
    {
        if (_box.Text.Length == 0) return true;
        _box.Clear();
        return false;
    }

    protected override UIElement Build()
    {
        // ---- the search field ----
        var glass = new TextBlock { Text = "", FontFamily = Ui.Glyphs, FontSize = 20, Foreground = Theme.Soft, VerticalAlignment = VerticalAlignment.Center };
        _hint = Kit.Text(Say.It("Spotlight Search", "Cari Spotlight"), 22, soft: true);
        _hint.IsHitTestVisible = false;
        _hint.Margin = new Thickness(3, 0, 0, 0);
        _box = new TextBox
        {
            Text = _box.Text, FontSize = 22, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Theme.Ink, CaretBrush = Theme.Lit, SelectionBrush = Theme.Lit,
            VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null,
        };
        AutomationProperties.SetName(_box, _hint.Text);
        _box.TextChanged += (_, _) => Search();
        Grid field = Kit.Row(0, (34, glass), (-1, new Grid { Children = { _hint, _box } }));
        (field.Height, field.Margin) = (56, new Thickness(16, 0, 16, 0));

        // ---- results ----
        _list = new StackPanel();
        _results = new Border
        {
            BorderBrush = Theme.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(8, 6, 8, 8),
            Child = new ScrollViewer { MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Focusable = false },
        };
        Search();
        return new Border { Width = 700, Child = Kit.Stack(field, _results) };
    }

    // ---- searching -------------------------------------------------------------

    void Search()
    {
        if (Closing_) return;
        string q = _box.Text.Trim();
        _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var results = new List<Result>();
        if (q.Length > 0)
        {
            if (Calc.TryEvaluate(q, out double value))
            {
                string answer = Calc.Format(value, Say.Culture);
                results.Add(new Result(Group.Calculator, "= " + answer, q, null, () => Clipboard.SetText(answer)));
            }
            else if (UnitConvert.TryConvert(q, Say.Culture, out string converted))
                results.Add(new Result(Group.Conversion, "= " + converted, q, null, () => Clipboard.SetText(converted)));
            else if (Money.TryRead(q, out MoneyQuery money)) Exchange(money, results);
            foreach (CatalogApp app in AppCatalog.Current.Select(a => (a, s: SearchMatch.Score(q, a.Name))).Where(x => x.s > 0)
                         .OrderByDescending(x => x.s).ThenBy(x => x.a.Name.Length).Take(6).Select(x => x.a))
                results.Add(new Result(Group.Apps, app.Name, null, app.Target, () => AppCatalog.Launch(app)));
            // Found by its name in either language.
            foreach (var page in SettingsPages.Select(p => (p, s: Math.Max(SearchMatch.Score(q, p.English), SearchMatch.Score(q, p.Indonesian)))).Where(x => x.s >= 400)
                         .OrderByDescending(x => x.s).Take(3).Select(x => x.p))
                results.Add(new Result(Group.Settings, Say.It(page.English, page.Indonesian), null, null, () => Ui.Open(page.Uri)));
            if (_settings.SpotlightFiles)
                foreach (FoundFile file in FileIndex.Search(q, 8))
                    results.Add(new Result(Group.Files, file.Name, ShortFolder(file.Path), file.Path, () => Ui.Open(file.Path),
                        () => Ui.Open(AppResolver.ExplorerPath, "/select,\"" + file.Path + "\"")));
            results.Add(new Result(Group.Web, Say.It($"Search the web for “{q}”", $"Cari “{q}” di web"), null, null,
                () => Ui.Open("https://www.google.com/search?q=" + Uri.EscapeDataString(q))));
        }
        Show(results);
    }

    /// <summary>Money by the rates of the European Central Bank; they are fetched once an amount was typed, and the answer follows then.</summary>
    void Exchange(MoneyQuery money, List<Result> results)
    {
        RateStore.Prepare(RatesFile, () => Dispatcher.BeginInvoke(Search));
        if (RateStore.Current is not { } rates) return;
        string from = Money.Format(money.Amount, money.From, Say.Culture) + ", " + rates.Day.ToString("d MMM", Say.Culture);
        foreach (string to in Money.Targets(money))
        {
            if (!rates.TryConvert(money.Amount, money.From, to, out double result)) continue;
            string answer = Money.Format(result, to, Say.Culture);
            results.Add(new Result(Group.Conversion, "= " + answer, from, null, () => Clipboard.SetText(answer)));
        }
    }

    static string ShortFolder(string path)
    {
        string dir = Path.GetDirectoryName(path) ?? "";
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return dir.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? "~" + dir[home.Length..] : dir;
    }

    static string NameOf(Group group) => group switch
    {
        Group.Calculator => Say.It("Calculator", "Kalkulator"),
        Group.Conversion => Say.It("Conversion", "Konversi"),
        Group.Apps => Say.It("Apps", "Aplikasi"),
        Group.Settings => Say.It("Settings", "Pengaturan"),
        Group.Files => Say.It("Files", "File"),
        _ => "Web",
    };

    void Show(List<Result> results)
    {
        _list.Children.Clear();
        _rows.Clear();
        _results.Visibility = results.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Group? group = null;
        foreach (Result r in results)
        {
            if (r.Group != group)
            {
                group = r.Group;
                TextBlock heading = Kit.Text(NameOf(r.Group), 12, soft: true);
                heading.Margin = new Thickness(10, _rows.Count == 0 ? 2 : 10, 0, 3);
                _list.Children.Add(heading);
            }
            ClickTarget row = Row(r);
            int index = _rows.Count;
            row.MouseEnter += (_, _) => Select(index);
            row.MouseLeftButtonUp += (_, _) => Open(index, false);
            row.Invoked = () => Open(index, false);
            _rows.Add((r, row));
            _list.Children.Add(row);
        }
        Select(_rows.Count > 0 ? 0 : -1);
    }

    ImageSource? IconFor(string target)
    {
        if (!_icons.TryGetValue(target, out ImageSource? image)) _icons[target] = image = Icons.Get(target, 48);
        return image;
    }

    /// <summary>Its texts take the colour of the row, which changes when the row is chosen.</summary>
    ClickTarget Row(Result r)
    {
        FrameworkElement icon = r.IconTarget is not null && IconFor(r.IconTarget) is { } image
            ? new Image { Source = image, Width = 24, Height = 24 }
            : new TextBlock
            {
                Text = r.Group switch { Group.Conversion => "", Group.Calculator => "", Group.Settings => "", Group.Web => "", _ => "" },
                FontFamily = Ui.Glyphs, FontSize = 18,
            };
        (icon.HorizontalAlignment, icon.VerticalAlignment) = (HorizontalAlignment.Center, VerticalAlignment.Center);
        var title = new TextBlock
        {
            Text = r.Title, FontSize = r.Group is Group.Calculator or Group.Conversion ? 18 : 14, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        TextBlock? detail = r.Detail is null ? null : new TextBlock
        {
            Text = r.Detail, Opacity = 0.82, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0), MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid cells = Kit.Row(0, (40, icon), (-1, title), (0, detail));
        cells.Height = 34;
        return new ClickTarget { AutomationName = NameOf(r.Group) + ": " + r.Title, Child = cells, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent };
    }

    void Select(int index)
    {
        if (_selected >= 0 && _selected < _rows.Count)
        {
            _rows[_selected].Row.Background = Brushes.Transparent;
            TextElement.SetForeground(_rows[_selected].Row, Theme.Ink);
        }
        _selected = index;
        if (index < 0) return;
        ClickTarget row = _rows[index].Row;
        row.Background = Theme.Lit;
        TextElement.SetForeground(row, Theme.OnLit);
        row.BringIntoView();
    }

    void Open(int index, bool reveal)
    {
        if (Closing_ || index < 0 || index >= _rows.Count) return;
        Result r = _rows[index].Result;
        Dismiss(r.Group is Group.Calculator or Group.Conversion); // an answer was copied: back to where it is needed
        (reveal && r.Reveal is not null ? r.Reveal : r.Open)();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when _rows.Count > 0:
                Select((_selected + 1) % _rows.Count);
                break;
            case Key.Up when _rows.Count > 0:
                Select((_selected - 1 + _rows.Count) % _rows.Count);
                break;
            case Key.Enter:
                Open(_selected, Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
