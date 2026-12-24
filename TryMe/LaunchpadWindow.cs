using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>
/// Launchpad: every app in pages of a grid over the softened desktop. Type to filter, scroll or
/// use the arrow keys to change page, click an app to open it, Esc or a click on empty space closes.
/// </summary>
internal sealed class LaunchpadWindow : FullScreenOverlay
{
    const int Columns = 7, Rows = 5;
    const double Cell = 132, IconSize = 76;
    readonly TextBox _box = new();
    readonly TextBlock _hint = new() { Text = Say.It("Search", "Cari"), IsHitTestVisible = false, Foreground = Light(0.82), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(30, 0, 0, 0) };
    readonly UniformGrid _grid = new() { Columns = Columns, Rows = Rows };
    readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Dictionary<string, ImageSource?> _icons = new();
    List<CatalogApp> _shown = new();
    int _page;
    DateTime _lastWheel;

    public LaunchpadWindow() : base("Launchpad")
    {
        var root = new Grid { Background = Brushes.Transparent }; // so clicks on empty space reach it
        TextElement.SetForeground(root, Light());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(110) });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(70) });

        // ---- search field ----
        var field = new Grid { Width = 240, Height = 30, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22) };
        field.Children.Add(new Border { Background = Light(0.10), CornerRadius = new CornerRadius(8) });
        field.Children.Add(new TextBlock { Text = "", FontFamily = Ui.Glyphs, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = Light(0.82) });
        field.Children.Add(_hint);
        _box.Background = Brushes.Transparent;
        _box.BorderThickness = new Thickness(0);
        _box.Foreground = _box.CaretBrush = Light();
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.Margin = new Thickness(26, 0, 8, 0);
        _box.FocusVisualStyle = null;
        AutomationProperties.SetName(_box, Say.It("Search apps", "Cari aplikasi"));
        field.Children.Add(_box);
        root.Children.Add(field);

        // ---- the page ----
        _grid.Width = Columns * Cell;
        _grid.Height = Rows * (Cell + 8);
        _grid.VerticalAlignment = VerticalAlignment.Top;
        // Smaller screens get a smaller grid rather than a cut-off one.
        _snap.RenderTransformOrigin = new Point(0.5, 0.5);
        _snap.IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(_snap, BitmapScalingMode.Linear);
        var layer = new Grid { Children = { _grid, _snap } };
        var fit = new Viewbox { Child = layer, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top };
        var page = new Grid { Children = { fit } };
        Grid.SetRow(page, 1);
        root.Children.Add(page);
        Grid.SetRow(_dots, 2);
        root.Children.Add(_dots);
        Content = root;

        // A click on empty space closes, as on the Mac.
        root.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == root || e.OriginalSource == page || e.OriginalSource == _grid || e.OriginalSource == fit) Dismiss();
        };
        _box.TextChanged += (_, _) =>
        {
            _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _page = 0;
            Filter();
        };
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += (_, e) =>
        {
            if (DateTime.UtcNow - _lastWheel < TimeSpan.FromMilliseconds(350)) return; // one page per flick
            _lastWheel = DateTime.UtcNow;
            Turn(e.Delta < 0 ? 1 : -1);
        };
        ContentRendered += (_, _) =>
        {
            _box.Focus();
            Keyboard.Focus(_box);
        };

        AppCatalog.Prepare(Filter);
        _shown = AppCatalog.Current.ToList();
        Fill(animate: true);
        // The stored list is shown; the shell list is read again only after Launchpad has closed.
        Closed += (_, _) => AppCatalog.RefreshAfterUse();
    }

    // The page as one picture while it moves: on the CPU, drawing 35 icons and labels again for
    // every frame took 60-90 ms per frame (four frames for the whole zoom). Moving one picture is cheap.
    readonly Image _snap = new() { Visibility = Visibility.Collapsed };
    bool _opening;

    // Opening: drawn complete while hidden, then the whole window fades in on the graphics card.
    // Animating the icons themselves on the CPU managed only 4-6 frames of 50-90 ms each.
    protected override bool FadesIn => true;

    protected override void Revealed()
    {
        _opening = false;
        if (Log.Diagnosing) MeasureOpening();
    }

    protected override void Faded(string detail) => Log.Diag("launchpad fade: " + detail);

    /// <summary>Move the current page in as a picture, then put the live page back.</summary>
    void Glide(double scaleFrom, double shiftFrom, double opacityFrom, int ms)
    {
        _grid.UpdateLayout();
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(_grid.ActualWidth * dpi.DpiScaleX), h = (int)Math.Ceiling(_grid.ActualHeight * dpi.DpiScaleY);
        if (w <= 0 || h <= 0) { _grid.Opacity = 1; return; }
        _grid.Opacity = 1; // the picture is taken of the visible page
        var picture = new RenderTargetBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        picture.Render(_grid);
        picture.Freeze();
        _grid.Opacity = 0;
        _snap.Source = picture;
        _snap.Width = _grid.ActualWidth;
        _snap.Height = _grid.ActualHeight;
        _snap.Visibility = Visibility.Visible;

        var scale = new ScaleTransform(scaleFrom, scaleFrom);
        var shift = new TranslateTransform(shiftFrom, 0);
        _snap.RenderTransform = new TransformGroup { Children = { scale, shift } };
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var span = TimeSpan.FromMilliseconds(ms);
        var fade = new DoubleAnimation(opacityFrom, 1, span);
        fade.Completed += (_, _) =>
        {
            if (_snap.Source != picture) return; // a newer glide took over
            _grid.Opacity = 1;
            _snap.Visibility = Visibility.Collapsed;
            _snap.Source = null;
        };
        if (scaleFrom != 1)
        {
            var zoom = new DoubleAnimation(scaleFrom, 1, span) { EasingFunction = ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
        }
        if (shiftFrom != 0) shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(shiftFrom, 0, span) { EasingFunction = ease });
        _snap.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>TRYME_DIAG only: frame times of the opening animation (is it smooth?).</summary>
    void MeasureOpening()
    {
        var gaps = new List<double>();
        TimeSpan last = TimeSpan.Zero;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        EventHandler? tick = null;
        tick = (_, e) =>
        {
            TimeSpan now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last) return;
            if (last != TimeSpan.Zero) gaps.Add((now - last).TotalMilliseconds);
            last = now;
            if (clock.ElapsedMilliseconds < 700) return;
            CompositionTarget.Rendering -= tick;
            Log.Diag(gaps.Count == 0 ? "launchpad frames: none"
                : $"launchpad frames: {gaps.Count} in {clock.ElapsedMilliseconds} ms, avg {gaps.Average():0} ms, max {gaps.Max():0} ms, over 33 ms: {gaps.Count(g => g > 33)}; gaps {string.Join(",", gaps.Select(g => g.ToString("0")))}");
        };
        CompositionTarget.Rendering += tick;
    }

    void Filter()
    {
        string q = _box.Text.Trim();
        _shown = q.Length == 0
            ? AppCatalog.Current.ToList()
            : AppCatalog.Current.Select(a => (a, s: SearchMatch.Score(q, a.Name))).Where(x => x.s > 0)
                .OrderByDescending(x => x.s).ThenBy(x => x.a.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => x.a).ToList();
        Fill(animate: false);
    }

    void Turn(int step)
    {
        int per = LaunchPages.PerPage(Columns, Rows);
        int next = LaunchPages.Clamp(_page + step, _shown.Count, per);
        if (next == _page) return;
        _page = next;
        Fill(animate: false, from: step);
    }

    void Fill(bool animate, int from = 0)
    {
        int per = LaunchPages.PerPage(Columns, Rows);
        _page = LaunchPages.Clamp(_page, _shown.Count, per);
        _grid.Children.Clear();
        foreach (CatalogApp app in _shown.Skip(_page * per).Take(per)) _grid.Children.Add(Tile(app));

        _dots.Children.Clear();
        int pages = LaunchPages.Count(_shown.Count, per);
        for (int i = 0; pages > 1 && i < pages; i++)
        {
            int target = i;
            var dot = new ClickTarget
            {
                AutomationName = Say.It("Page ", "Halaman ") + (i + 1), Width = 18, Height = 18, Background = Brushes.Transparent,
                Child = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Light(i == _page ? 1 : 0.26) },
            };
            dot.MouseLeftButtonUp += (_, e) => { e.Handled = true; Turn(target - _page); };
            dot.Invoked = () => Turn(target - _page);
            _dots.Children.Add(dot);
        }

        // Opening zooms the icons in (once the window is on screen); turning a page slides them in.
        if (animate)
        {
            _grid.Opacity = 1;
            _opening = true;
        }
        else if (from != 0) Glide(scaleFrom: 1, shiftFrom: from * 120, opacityFrom: 0.2, ms: 200);
        else if (_snap.Visibility != Visibility.Visible && !_opening) _grid.Opacity = 1;
    }

    ImageSource? IconFor(string target)
    {
        if (!_icons.TryGetValue(target, out ImageSource? image)) _icons[target] = image = Icons.GetStored(target, 96);
        return image;
    }

    FrameworkElement Tile(CatalogApp app)
    {
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var picture = new Border { Width = IconSize + 12, Height = IconSize + 12, CornerRadius = new CornerRadius(18), Background = Brushes.Transparent };
        picture.Child = IconFor(app.Target) is { } image
            ? new Image { Source = image, Width = IconSize, Height = IconSize }
            : new TextBlock { Text = "", FontFamily = Ui.Glyphs, FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        stack.Children.Add(picture);
        stack.Children.Add(new TextBlock
        {
            Text = app.Name, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Cell - 14,
            Margin = new Thickness(0, 6, 0, 0), FontSize = 12.5,
        });
        var tile = new ClickTarget { AutomationName = app.Name, Child = stack, Background = Brushes.Transparent, Width = Cell, Height = Cell + 8 };
        tile.MouseEnter += (_, _) => picture.Background = Light(0.10);
        tile.MouseLeave += (_, _) => picture.Background = Brushes.Transparent;
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Dismiss(() => AppCatalog.Launch(app));
        };
        tile.Invoked = () => Dismiss(() => AppCatalog.Launch(app));
        return tile;
    }

    protected override bool EscapeCloses()
    {
        if (_box.Text.Length == 0) return true;
        _box.Clear();
        return false;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right when _box.Text.Length == 0:
            case Key.PageDown:
                Turn(1);
                e.Handled = true;
                break;
            case Key.Left when _box.Text.Length == 0:
            case Key.PageUp:
                Turn(-1);
                e.Handled = true;
                break;
            case Key.Enter when _shown.Count > 0:
                CatalogApp first = _shown[_page * LaunchPages.PerPage(Columns, Rows)];
                Dismiss(() => AppCatalog.Launch(first));
                e.Handled = true;
                break;
        }
    }
}
