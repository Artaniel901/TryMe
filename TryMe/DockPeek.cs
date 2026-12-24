using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The windows of an app as small live pictures over its icon in the Dock. The plate is one finished
/// picture; every window has a small window of its own on it, because that is what Windows can round
/// the corners of. Nothing here takes a click, and all of it is gone when it closes.
/// </summary>
internal sealed class DockPeek
{
    const double Pad = 9, Apart = 9, Radius = 15, TitleHeight = 16.2, TitleGap = 7, Wide = 204, High = 127, Edge = 8;
    const double Height = Pad + TitleHeight + TitleGap + High + Pad;
    const int CornerPreference = 33, BorderColour = 34;
    static readonly Typeface Face = new(Ui.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    sealed record Shown(IntPtr Host, WindowPicture? Picture, int X, int Y, int Width, int Height);

    readonly List<Shown> _shown = new();
    LiveSurface? _plate;
    (int X, int Y) _at;
    int _width, _height, _room;
    double _scale;

    /// <summary>The app whose windows are showing.</summary>
    public DockItem? Item { get; private set; }

    /// <summary>Show the windows of an app, as many as fit the screen; false when there is none.</summary>
    /// <param name="middle">Over this place, in pixels of the screen.</param>
    /// <param name="bottom">Standing on this line, in pixels of the screen.</param>
    public bool Show(DockItem item, double middle, double bottom, double scale)
    {
        Hide();
        int most = (int)((PrimaryMonitor().monitor.Width / scale - 2 * Edge - 2 * Pad + Apart) / (Wide + Apart));
        List<IntPtr> windows = item.Windows.Where(w => IsWindow(w)).Take(most).ToList();
        if (windows.Count == 0) return false;

        int Px(double units) => (int)Math.Round(units * scale);
        double width = 2 * Pad + windows.Count * (Wide + Apart) - Apart;
        BitmapSource shadow = SoftShadow.Picture(width, Height, Radius, NameLabel.Blur, NameLabel.Down, NameLabel.Strength, scale);
        double room = NameLabel.Room(scale);
        (_scale, _width, _height, _room, Item) = (scale, Px(width), Px(Height), Px(room), item);
        _plate = new LiveSurface(shadow.PixelWidth, shadow.PixelHeight, seen: true);

        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            dc.DrawImage(shadow, new Rect(0, 0, shadow.Width, shadow.Height));
            NameLabel.Plate(dc, new Rect(room, room, width, Height), Radius);
            for (int i = 0; i < windows.Count; i++)
            {
                double left = Pad + i * (Wide + Apart), top = Pad + TitleHeight + TitleGap;
                string title = WindowTitle(windows[i]);
                var text = new FormattedText(title.Length > 0 ? title : item.Name, Say.Culture, FlowDirection.LeftToRight, Face, 12, Theme.Ink, scale)
                {
                    MaxTextWidth = Wide - 8, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
                };
                dc.DrawText(text, new Point(room + left + 4, room + Pad + (TitleHeight - text.Height) / 2));
                Shown one = Frame(windows[i], Px(left), Px(top), Px(Wide), Px(High));
                _shown.Add(one);
                // A window of another shape stands in the middle of its place.
                if (one.Width < Px(Wide) - 2 || one.Height < Px(High) - 2)
                    dc.DrawRoundedRectangle(Theme.Control, null, new Rect(room + left, room + top, Wide, High), 7, 7);
            }
        }
        var picture = new RenderTargetBitmap(shadow.PixelWidth, shadow.PixelHeight, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(visual);
        unsafe { picture.CopyPixels(Int32Rect.Empty, (IntPtr)_plate.Pixels, picture.PixelWidth * picture.PixelHeight * 4, picture.PixelWidth * 4); }

        _at = (int.MinValue, 0);
        Place(middle, bottom);
        _plate.Present();
        _plate.Finish();
        foreach (Shown one in _shown) ShowWindow(one.Host, SW_SHOWNOACTIVATE);
        return true;
    }

    /// <summary>A window on the plate that holds the picture of another window, whole and in its own proportions.</summary>
    Shown Frame(IntPtr window, int x, int y, int width, int height)
    {
        IntPtr host = LiveNative.CreateWindow(LiveNative.WS_EX_LAYERED | LiveNative.WS_EX_TRANSPARENT | LiveNative.WS_EX_TOPMOST | LiveNative.WS_EX_NOREDIRECTIONBITMAP,
            "TryMe Preview", 0, 0, width, height, _plate!.Handle, child: false);
        LiveNative.SetLayeredWindowAttributes(host, 0, 255, 2);
        int round = 2, none = unchecked((int)0xFFFFFFFE);
        _ = LiveNative.DwmSetWindowAttribute(host, CornerPreference, ref round, sizeof(int));
        _ = LiveNative.DwmSetWindowAttribute(host, BorderColour, ref none, sizeof(int));
        WindowPicture? picture = WindowPicture.Of(window, host);
        var (w, h) = picture?.Size ?? (0, 0);
        if (w <= 0 || h <= 0) (w, h) = (width, height);
        double fit = Math.Min((double)width / w, (double)height / h);
        (w, h) = (Math.Max(1, (int)Math.Round(w * fit)), Math.Max(1, (int)Math.Round(h * fit)));
        picture?.Show(new RECT { Right = w, Bottom = h });
        return new Shown(host, picture, x + (width - w) / 2, y + (height - h) / 2, w, h);
    }

    /// <summary>Follow the icon, but stay inside the screen.</summary>
    public void Place(double middle, double bottom)
    {
        if (_plate is null) return;
        RECT screen = PrimaryMonitor().monitor;
        int edge = (int)Math.Round(Edge * _scale), least = screen.Left + edge, most = Math.Max(least, screen.Right - edge - _width);
        (int X, int Y) at = (Math.Clamp((int)Math.Round(middle - _width / 2.0), least, most), (int)Math.Round(bottom) - _height);
        if (at == _at) return;
        _at = at;
        const uint keep = SWP_NOACTIVATE | SWP_NOZORDER;
        SetWindowPos(_plate.Handle, IntPtr.Zero, at.X - _room, at.Y - _room, _plate.Width, _plate.Height, keep);
        foreach (Shown one in _shown) SetWindowPos(one.Host, IntPtr.Zero, at.X + one.X, at.Y + one.Y, one.Width, one.Height, keep);
    }

    public void Hide()
    {
        if (_plate is null) return;
        foreach (Shown one in _shown)
        {
            one.Picture?.Dispose();
            LiveNative.DestroyWindow(one.Host);
        }
        _shown.Clear();
        _plate.Dispose();
        (_plate, Item) = (null, null);
    }
}
