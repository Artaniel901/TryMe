using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>
/// The wallpapers side by side like a book of swatches: the one in use lies open, the others show
/// their best strip. Below it the switches that belong to the desktop.
/// </summary>
internal sealed class ThemesPanel : GlassPanel
{
    readonly Settings _settings;
    readonly Action<string?> _choose;
    SwatchRow? _row;

    /// <param name="choose">Take this video, or null for the user's own wallpaper.</param>
    public ThemesPanel(Settings settings, Action<string?> choose) : base("TryMe Themes", fromTop: false) => (_settings, _choose) = (settings, choose);

    protected override Point Place(Size panel, Size screen) => new(Math.Round((screen.Width - panel.Width) / 2), screen.Height - DockWindow.Above - panel.Height);

    protected override UIElement First => _row!.Children[_row.Chosen];

    protected override void OnThemeChanged()
    {
        // The swatches are still opening and closing after a click: they stay, only the colours change.
        (_row?.Parent as Panel)?.Children.Remove(_row);
        base.OnThemeChanged();
        if (IsActive && !Closing_) First.Focus();
    }

    protected override UIElement Build()
    {
        if (_row is null)
        {
            var items = Scene.Videos
                .Select(v => (v.Id, (string?)LiveDesktop.FileOf(v.Id, "-small.jpg"), v.Focus))
                .Where(v => File.Exists(v.Item2))
                .Concat(Scene.BuiltIn.Select(s => (s.Id, (string?)Art.ThemeThumb(s.Id), s.Focus)))
                .Append(("", Wallpaper.Path(), Scene.OwnLight.Focus))
                .ToList();
            _row = new SwatchRow(items, VisualTreeHelper.GetDpi(this).DpiScaleX);
        }
        _row.Show(_settings.LiveVideo ?? "", id => _choose(id.Length == 0 ? null : id));
        (string Name, Func<bool> Get, Action<bool> Set)[] all =
        {
            (Say.It("Change after sleep or shutdown", "Ganti setelah tidur atau mati"), () => _settings.ChangeVideo, on => _settings.ChangeVideo = on),
            (Say.It("Motion", "Bergerak"), () => _settings.Motion, on => _settings.Motion = on),
            (Say.It("Edge light", "Cahaya tepi"), () => _settings.EdgeLight, on => _settings.EdgeLight = on),
            (Say.It("Desktop icons", "Ikon desktop"), () => _settings.DesktopIcons, on => _settings.DesktopIcons = on),
        };
        var options = new Grid();
        for (int i = 0; i < all.Length; i++)
        {
            var (name, get, set) = all[i];
            var sign = new SwitchMark(get());
            PanelButton? button = null;
            button = new PanelButton(name, Kit.Row(12, (0, Kit.Text(name)), (38, sign)), () =>
            {
                set(!get());
                (sign.On, button!.Checked) = (get(), get());
                _settings.Commit();
            }) { Height = 36, FillsWhenHot = false, Checked = get() };
            options.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (i < all.Length - 1) options.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(button, i * 2);
            options.Children.Add(button);
        }
        StackPanel content = Kit.Stack(_row, new Border
        {
            BorderBrush = Theme.Rule, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = options,
        });
        content.Margin = new Thickness(20, 18, 20, 12);
        return new Border { Width = 800, Child = content };
    }
}

/// <summary>Pictures next to each other: the chosen one three times as wide, the one under the mouse a little wider.</summary>
internal sealed class SwatchRow : Panel
{
    const double Gap = 6, Tall = 232, Whole = 371, Seconds = 0.5;
    readonly List<Swatch> _all = new();
    readonly double[] _from, _wide;
    readonly Stopwatch _clock = new();
    Action<string>? _choose;
    bool _moving;

    public int Chosen { get; private set; }

    /// <param name="scale">Pixels per device-independent unit.</param>
    public SwatchRow(List<(string Id, string? File, double Focus)> pictures, double scale)
    {
        foreach (var (id, file, focus) in pictures)
        {
            var swatch = new Swatch(id, file is null ? null : Picture(file, (int)Math.Ceiling(Whole * scale), (int)Math.Ceiling(Tall * scale)), focus);
            swatch.Invoked = () => Take(swatch);
            swatch.MouseLeftButtonUp += (_, e) => { e.Handled = true; Take(swatch); };
            swatch.MouseEnter += (_, _) => Start();
            swatch.MouseLeave += (_, _) => Start();
            swatch.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Right or Key.Left or Key.Enter or Key.Space)) return;
                e.Handled = true;
                int step = e.Key == Key.Right ? 1 : e.Key == Key.Left ? -1 : 0;
                Swatch to = _all[(_all.IndexOf(swatch) + step + _all.Count) % _all.Count];
                Take(to);
                to.Focus();
            };
            _all.Add(swatch);
            Children.Add(swatch);
        }
        (_from, _wide) = (new double[_all.Count], new double[_all.Count]);
        // New colours move the row into a new panel: Unloaded, then Loaded. What was still opening goes on.
        Unloaded += (_, _) => Stop();
        Loaded += (_, _) =>
        {
            if (_wide.Where((w, i) => Math.Abs(w - Goal(i)) > 0.001).Any()) Start();
        };
    }

    static ImageSource? Picture(string file, int width, int height)
    {
        try
        {
            BitmapFrame first = BitmapFrame.Create(new Uri(file), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(file);
            if (first.PixelWidth * height > first.PixelHeight * width) image.DecodePixelHeight = Math.Min(height, first.PixelHeight);
            else image.DecodePixelWidth = Math.Min(width, first.PixelWidth);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or FileFormatException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            Log.Write("Swatch: " + e.Message);
            return null;
        }
    }

    /// <summary>Show this one as chosen, in the colours of now.</summary>
    public void Show(string id, Action<string> choose)
    {
        _choose = choose;
        Chosen = Math.Max(0, _all.FindIndex(s => s.Id == id));
        for (int i = 0; i < _all.Count; i++) _all[i].Paint(i == Chosen);
        if (_wide[0] != 0) Start();
        else for (int i = 0; i < _all.Count; i++) _wide[i] = Goal(i);
    }

    void Take(Swatch swatch)
    {
        if (_all.IndexOf(swatch) == Chosen) return;
        Show(swatch.Id, _choose!);
        _choose!(swatch.Id);
    }

    double Goal(int i) => i == Chosen ? 3 : _all[i].IsMouseOver ? 1.35 : 1;

    void Start()
    {
        _wide.CopyTo(_from, 0);
        _clock.Restart();
        if (_moving) return;
        if (!Ui.Moves)
        {
            for (int i = 0; i < _all.Count; i++) _wide[i] = Goal(i);
            InvalidateArrange();
            return;
        }
        _moving = true;
        CompositionTarget.Rendering += Step;
    }

    void Stop()
    {
        _moving = false;
        CompositionTarget.Rendering -= Step;
    }

    void Step(object? sender, EventArgs e)
    {
        double t = Math.Min(1, _clock.Elapsed.TotalSeconds / Seconds), k = 1 - Math.Pow(1 - t, 5);
        for (int i = 0; i < _all.Count; i++) _wide[i] = _from[i] + (Goal(i) - _from[i]) * k;
        InvalidateArrange();
        if (t >= 1) Stop();
    }

    protected override Size MeasureOverride(Size room)
    {
        foreach (UIElement child in Children) child.Measure(new Size(Whole, double.PositiveInfinity));
        return new Size(room.Width, Children[0].DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double unit = (size.Width - Gap * (_all.Count - 1)) / _wide.Sum(), x = 0;
        for (int i = 0; i < _all.Count; i++)
        {
            _all[i].Arrange(new Rect(x, 0, _wide[i] * unit, size.Height));
            x += _wide[i] * unit + Gap;
        }
        return size;
    }

    sealed class Swatch : ClickTarget
    {
        readonly ImageSource? _picture;
        readonly double _focus;
        readonly TextBlock _name = Kit.Text("");
        public readonly string Id;
        bool _chosen;

        public Swatch(string id, ImageSource? picture, double focus)
        {
            (Id, _picture, _focus) = (id, picture, focus);
            Kind = AutomationControlType.RadioButton;
            Focusable = true;
            FocusVisualStyle = Kit.Focus;
            _name.Margin = new Thickness(0, Tall + 9, 0, 0);
            _name.TextTrimming = TextTrimming.None;
            Child = _name;
        }

        public void Paint(bool chosen)
        {
            (_chosen, Checked) = (chosen, chosen);
            _name.Text = AutomationName = Scene.For(Id.Length == 0 ? null : Id, false).Name;
            _name.Foreground = Theme.Ink;
            _name.FontWeight = chosen ? FontWeights.SemiBold : FontWeights.Normal;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            var frame = new Rect(0, 0, w, Tall);
            dc.DrawRoundedRectangle(Theme.Control, null, frame, 12, 12);
            if (_picture is not null)
            {
                // Narrow, the strip with the best part of the picture shows; open, all of it.
                double k = Math.Max(Whole / _picture.Width, Tall / _picture.Height), pw = _picture.Width * k, ph = _picture.Height * k;
                double left = Math.Min(0, Math.Max(w - Whole, w / 2 - _focus * Whole)) - (pw - Whole) / 2;
                dc.PushClip(new RectangleGeometry(frame, 12, 12));
                dc.DrawImage(_picture, new Rect(left, (Tall - ph) / 2, pw, ph));
                dc.Pop();
            }
            void Ring(Brush brush, double inset, double width)
            {
                var pen = new Pen(brush, width);
                pen.Freeze();
                double m = inset + width / 2;
                dc.DrawRoundedRectangle(null, pen, new Rect(m, m, Math.Max(0, w - 2 * m), Tall - 2 * m), 12 - m, 12 - m);
            }
            if (_chosen)
            {
                Ring(Theme.Ink, 0, 2);
                Ring(Theme.Of(Theme.Glass.Fill, 0.7), 2, 1);
            }
            else Ring(Theme.Track, 0, 1);
        }
    }
}
