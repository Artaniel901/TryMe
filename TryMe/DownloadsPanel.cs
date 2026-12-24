using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TryMe;

/// <summary>The newest downloads over their icon in the Dock: a click opens one.</summary>
internal sealed class DownloadsPanel : GlassPanel
{
    const int Across = 4, Most = 16;
    const double Cell = 104.5, High = 95, Gap = 2, Head = 52, Foot = 14;
    readonly DownloadsFolder _folder;
    readonly List<DownloadEntry> _all;
    readonly double _middle;
    PanelButton? _open;

    /// <param name="all">What is in the folder now.</param>
    /// <param name="middle">Where the middle of the icon in the Dock is, in screen units.</param>
    public DownloadsPanel(DownloadsFolder folder, List<DownloadEntry> all, double middle) : base("TryMe Downloads", fromTop: false) =>
        (_folder, _all, _middle) = (folder, all, middle);

    protected override Point Place(Size panel, Size screen) =>
        new(Math.Max(14, Math.Min(screen.Width - 14 - panel.Width, _middle - 260)), screen.Height - DockWindow.Above - panel.Height);

    protected override UIElement First => _open!;

    protected override UIElement Build()
    {
        // On a low screen a row less, as often as needed: never over the Menu Bar.
        double room = SystemParameters.PrimaryScreenHeight - DockWindow.Above - 42 - Head - Foot;
        int rows = Math.Clamp((int)((room + Gap) / (High + Gap)), 1, Most / Across);
        List<DownloadEntry> shown = Downloads.Newest(_all, rows * Across);

        TextBlock count = Kit.Text(Downloads.Newest(_all, int.MaxValue).Count.ToString(Say.Culture), soft: true);
        _open = Kit.Square(Say.It("Open in File Explorer", "Buka di File Explorer"), "out", () => Start(_folder.Path));
        Grid head = Kit.Row(0, (0, Kit.Text(Say.It("Downloads", "Unduhan"), 16, bold: true)), (9, null), (-1, count), (32, _open));
        head.Height = 36;
        // The words stand a little higher than the button.
        foreach (TextBlock word in head.Children.OfType<TextBlock>()) word.Margin = new Thickness(0, 0, 0, 6);
        _open.VerticalAlignment = VerticalAlignment.Bottom;
        head.Margin = new Thickness(8, 0, 2, 4);

        var grid = new Grid();
        for (int i = 0; i < 2 * Across - 1; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i % 2 == 0 ? Cell : Gap) });
        var cells = new List<PanelButton>();
        var pictures = new List<(string Path, Border Box)>();
        for (int i = 0; i < shown.Count; i++)
        {
            string path = shown[i].Path;
            var box = new Border { Width = 76, Height = 56 };
            TextBlock name = Kit.Text(Path.GetFileName(path), 12);
            (name.HorizontalAlignment, name.Margin) = (HorizontalAlignment.Center, new Thickness(6, 6, 6, 0));
            var cell = new PanelButton(Path.GetFileName(path), Kit.Stack(box, name), () => Start(path), 12) { Height = High, Padding = new Thickness(0, 10, 0, 0) };
            int at = i;
            cell.KeyDown += (_, e) =>
            {
                int to = e.Key switch { Key.Right => at + 1, Key.Left => at - 1, Key.Down => at + Across, Key.Up => at - Across, _ => -1 };
                if (to < 0 || to >= cells.Count) return;
                e.Handled = true;
                cells[to].Focus();
            };
            if (i % Across == 0) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(High + (i == 0 ? 0 : Gap)) });
            cell.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetRow(cell, i / Across);
            Grid.SetColumn(cell, i % Across * 2);
            grid.Children.Add(cell);
            cells.Add(cell);
            pictures.Add((path, box));
        }
        _ = Fill(pictures);
        StackPanel all = Kit.Stack(head, grid);
        all.Margin = new Thickness(14, 12, 14, Foot);
        return new Border { Width = 452, Child = all };
    }

    void Start(string path)
    {
        Dismiss(false);
        Ui.Open(path);
    }

    /// <summary>Windows' own thumbnails, one after the other and off the UI thread; for the rest the icon.</summary>
    async Task Fill(List<(string Path, Border Box)> pictures)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        BitmapSource? shadow = null;
        foreach (var (path, box) in pictures)
        {
            var (thumbnail, icon) = await Task.Run(() =>
            {
                ImageSource? small = Icons.Thumbnail(path, (int)Math.Round(128 * scale));
                return (small, small is null ? Icons.Get(path, (int)Math.Round(48 * scale)) : null);
            });
            if (Closing_) return;
            if (thumbnail is null)
            {
                box.Child = new Image { Source = icon, Width = 48, Height = 48 };
                continue;
            }
            shadow ??= SoftShadow.Picture(76, 52, 4, 4, 2, 0.30, scale);
            var brush = new ImageBrush(thumbnail) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            double room = SoftShadow.Room(4, scale);
            box.Child = new Grid
            {
                Children =
                {
                    new Image { Source = shadow, Stretch = Stretch.None, Margin = new Thickness(-room, 2 - room, -room, -room - 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top },
                    new Border { Width = 76, Height = 52, CornerRadius = new CornerRadius(4), Background = brush },
                },
            };
        }
    }
}
