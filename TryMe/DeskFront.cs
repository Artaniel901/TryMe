using static TryMe.LiveNative;

namespace TryMe;

/// <summary>A finished picture for the bottom right corner of the screen (premultiplied BGRA, in pixels).</summary>
internal sealed record CornerPicture(int Width, int Height, uint[] Pixels);

/// <summary>What stands in front of the wallpaper: the shade that keeps text readable, and the clock.</summary>
/// <param name="Scale">Pixels per device-independent unit.</param>
internal sealed record FrontWish(uint Shade, float Top, float Corner, CornerPicture? Clock, float Scale);

/// <summary>
/// The still things between the wallpaper and the desktop icons: a soft shade behind the Menu Bar
/// and the clock, and the clock itself. They cost nothing while they stand still.
/// </summary>
internal sealed unsafe class DeskFront : IDisposable
{
    public const string Title = "TryMe Front";
    const float FadeSeconds = 0.7f;
    const int Coarse = 8; // the corner is drawn this many times smaller
    // The shade in device-independent units from the top of the screen, and as a part of the corner's reach.
    static readonly (float At, float Part)[] TopFall = [(24, 1), (44, 0.82f), (70, 0.48f), (98, 0.17f), (TopHeight, 0)];
    static readonly (float At, float Part)[] CornerFall = [(0.30f, 1), (0.55f, 0.8f), (0.76f, 0.38f), (1, 0)];
    const float CornerWidth = 760, CornerHeight = 470, TopHeight = 130;

    readonly int _w = GetSystemMetrics(0), _h = GetSystemMetrics(1);
    readonly float _scale;
    readonly IntPtr _window;
    readonly Stage _stage;
    readonly LiveSurface _top, _corner;
    LiveSurface? _clock;
    CornerPicture? _shown;
    FrontWish _from, _to;
    float _step = 1;
    bool _cut;

    public DeskFront(FrontWish wish)
    {
        (_from, _to, _scale) = (wish, wish, wish.Scale);
        _window = BehindIcons.Create(Title, _w, _h, front: true);
        _stage = new Stage(_window);
        int high = Top(wish).Length;
        _top = new LiveSurface(8, high);
        _stage.Add(_top, 1, 0, 6, high, 0, 0, _w, high); // the outer columns stay out: enlarged, they would fade at the screen edge
        var (columns, rows, _) = Corner(wish);
        _corner = new LiveSurface(columns + 1, rows + 1);
        _stage.Add(_corner, 0, 0, columns, rows, _w - columns * Coarse, _h - rows * Coarse, columns * Coarse, rows * Coarse);
        Draw();
        ShowClock(wish.Clock);
        _stage.Commit();
    }

    /// <summary>Until now it is drawn but not seen.</summary>
    public void Show() => SetLayeredWindowAttributes(_window, 0, 255, 2);

    /// <summary>False once Explorer took the window away or the screen has another size.</summary>
    public bool Fits(float scale) => IsWindow(_window) && _w == GetSystemMetrics(0) && _h == GetSystemMetrics(1) && scale == _scale;

    public bool Moving => _step < 1;

    /// <summary>A window hides a part of the clock: then the rest of it goes as well.</summary>
    public bool ClockCut
    {
        set
        {
            if (value == _cut) return;
            _cut = value;
            ShowClock(Clock);
        }
    }

    CornerPicture? Clock => _cut ? null : (_step < 0.5f ? _from : _to).Clock;

    /// <summary>A new minute shows at once; a new wallpaper brings its shade in while the pictures cross.</summary>
    public void Change(FrontWish wish)
    {
        bool sameShade = wish.Shade == _to.Shade && wish.Top == _to.Top && wish.Corner == _to.Corner;
        if (sameShade && !Moving)
        {
            _to = wish;
            ShowClock(Clock);
            return;
        }
        if (!sameShade) (_from, _step) = (Now(), 0);
        _to = wish;
    }

    public void Move(float seconds)
    {
        if (!Moving) return;
        _step = Math.Min(1, _step + seconds / FadeSeconds);
        Draw();
        ShowClock(Clock);
    }

    FrontWish Now()
    {
        float k = _step * _step * (3 - 2 * _step);
        uint Mix(int shift) => (uint)((_from.Shade >> shift & 255) * (1 - k) + (_to.Shade >> shift & 255) * k) << shift;
        return _to with { Shade = Mix(16) | Mix(8) | Mix(0), Top = _from.Top + (_to.Top - _from.Top) * k, Corner = _from.Corner + (_to.Corner - _from.Corner) * k };
    }

    static float Fall((float At, float Part)[] stops, float at)
    {
        if (at <= stops[0].At) return stops[0].Part;
        for (int i = 1; i < stops.Length; i++)
            if (at < stops[i].At) return stops[i - 1].Part + (stops[i].Part - stops[i - 1].Part) * (at - stops[i - 1].At) / (stops[i].At - stops[i - 1].At);
        return 0;
    }

    static uint Shaded(uint rgb, float a)
    {
        uint Part(int shift) => (uint)((rgb >> shift & 255) * a + 0.5f) << shift;
        return (uint)(a * 255 + 0.5f) << 24 | Part(16) | Part(8) | Part(0);
    }

    /// <summary>The shade behind the Menu Bar: the colour of each row of the screen, from its top.</summary>
    static uint[] Top(FrontWish wish)
    {
        var rows = new uint[(int)Math.Ceiling(TopHeight * wish.Scale)];
        for (int y = 0; y < rows.Length; y++) rows[y] = Shaded(wish.Shade, wish.Top * Fall(TopFall, (y + 0.5f) / wish.Scale));
        return rows;
    }

    /// <summary>The shade behind the clock, <see cref="Coarse"/> times smaller, with one more column and row than it shows.</summary>
    static (int Columns, int Rows, uint[] Pixels) Corner(FrontWish wish)
    {
        int columns = (int)Math.Ceiling(CornerWidth * wish.Scale / Coarse), rows = (int)Math.Ceiling(CornerHeight * wish.Scale / Coarse);
        var pixels = new uint[(columns + 1) * (rows + 1)];
        for (int y = 0; y <= rows; y++)
            for (int x = 0; x <= columns; x++)
            {
                float dx = Math.Max(0, columns - x - 0.5f) * Coarse / (CornerWidth * wish.Scale), dy = Math.Max(0, rows - y - 0.5f) * Coarse / (CornerHeight * wish.Scale);
                pixels[y * (columns + 1) + x] = Shaded(wish.Shade, wish.Corner * Fall(CornerFall, MathF.Sqrt(dx * dx + dy * dy)));
            }
        return (columns, rows, pixels);
    }

    /// <summary>Both shades for the picture of the next sign-in.</summary>
    public static void Rest(StartSheet to, FrontWish wish)
    {
        uint[] top = Top(wish);
        to.Add(top.Length);
        to.Add(top);
        var (columns, rows, pixels) = Corner(wish);
        to.Add(Coarse, columns, rows);
        to.Add(pixels);
    }

    void Draw()
    {
        FrontWish now = Now();
        uint[] rows = Top(now);
        for (int y = 0; y < _top.Height; y++) new Span<uint>(_top.Pixels + y * _top.Width, _top.Width).Fill(rows[y]);
        _top.Present();
        Corner(now).Pixels.CopyTo(new Span<uint>(_corner.Pixels, _corner.Width * _corner.Height));
        _corner.Present();
    }

    void ShowClock(CornerPicture? picture)
    {
        if (ReferenceEquals(picture, _shown)) return;
        _shown = picture;
        if (picture is null)
        {
            if (_clock is null) return;
            new Span<uint>(_clock.Pixels, _clock.Width * _clock.Height).Clear();
            _clock.Present();
            return;
        }
        if (_clock is null)
        {
            _clock = new LiveSurface(picture.Width, picture.Height);
            _stage.Add(_clock, 0, 0, picture.Width, picture.Height, _w - picture.Width, _h - picture.Height, picture.Width, picture.Height);
            _stage.Commit();
        }
        picture.Pixels.CopyTo(new Span<uint>(_clock.Pixels, _clock.Width * _clock.Height)); // its size only follows the scaling, and then this layer is built again
        _clock.Present();
    }

    public void Dispose()
    {
        _stage.Dispose();
        _top.Dispose();
        _corner.Dispose();
        _clock?.Dispose();
        DestroyWindow(_window);
    }
}
