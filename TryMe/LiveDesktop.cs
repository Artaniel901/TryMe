using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TryMe;

/// <summary>
/// The desktop behind the windows: the video of the moment, the shade that keeps text on it
/// readable, the clock and the light on the edge of the screen. Decides which video comes next;
/// <see cref="LiveLayers"/> does the showing on its own thread.
/// </summary>
internal sealed class LiveDesktop : IDisposable
{
    readonly Settings _settings;
    readonly LiveLayers _layers = new();
    readonly PcWatch _pc = new();
    readonly DispatcherTimer _minute = new();
    (string Text, string Day, Scene Scene, double Scale) _clockFor;
    CornerPicture? _clock;

    /// <summary>The PC woke up: clocks are late now.</summary>
    public event Action? Woke;

    public LiveDesktop(Settings settings)
    {
        _settings = settings;
        _layers.Failed = Log.Write;
        _pc.Slept += () =>
        {
            if (Scene.IsBuiltIn(settings.LiveVideo)) return;
            Take(settings, new WallpaperTurn(settings.LiveVideo, settings.LiveSession).Slept(Scene.VideoNames, settings.ChangeVideo, Exists));
            Theme.Update(settings);
            Apply();
        };
        _pc.Woke += () => { Tick(); Woke?.Invoke(); };
        _pc.AwayChanged += () => _layers.Away = _pc.Away;
        _minute.Tick += (_, _) => Tick();
        _settings.Changed += Apply;
        Theme.Changed += Apply;
        Tick();
    }

    // ---- which video ----------------------------------------------------------

    public static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Wallpaper");

    public static string FileOf(string video, string extension = ".mp4") => Path.Combine(Folder, video + extension);

    static bool Exists(string video) => video.Length > 0 && File.Exists(FileOf(video)) && File.Exists(FileOf(video, ".jpg"));

    /// <summary>First thing at the start, before anything takes its colours from the wallpaper.</summary>
    public static void Start(Settings settings)
    {
        if (Scene.IsBuiltIn(settings.LiveVideo)) return;
        string session;
        try { session = PcSession.Current(); }
        catch (System.ComponentModel.Win32Exception e)
        {
            Log.Write(e);
            session = settings.LiveSession;
        }
        WallpaperTurn turn = new WallpaperTurn(settings.LiveVideo, settings.LiveSession).Started(session, Scene.VideoNames, settings.ChangeVideo, Exists);
        if (turn.Video is { } video && !Exists(video)) turn = turn with { Video = null }; // no videos beside the program
        Take(settings, turn);
    }

    /// <summary>The video or built-in theme of the next session; null = the user's own wallpaper.</summary>
    public static string? NextVideo(Settings settings) =>
        Scene.IsBuiltIn(settings.LiveVideo)
            ? settings.LiveVideo
            : new WallpaperTurn(settings.LiveVideo, settings.LiveSession).Started("the next", Scene.VideoNames, settings.ChangeVideo, Exists).Video;

    /// <summary>Its first picture (only for video wallpapers).</summary>
    public static string? NextStill(Settings settings) => NextVideo(settings) is { } video && Exists(video) ? FileOf(video, ".jpg") : null;

    static void Take(Settings settings, WallpaperTurn turn)
    {
        if (turn.Video == settings.LiveVideo && turn.Session == settings.LiveSession) return;
        (settings.LiveVideo, settings.LiveSession) = (turn.Video, turn.Session);
        settings.Save();
        Log.Diag($"wallpaper: {turn.Video ?? "own"} in {turn.Session}");
    }

    // ---- showing it ------------------------------------------------------------

    public bool FullScreen { set => _layers.FullScreen = value; }

    /// <summary>The screen has another size or scaling, or Explorer started again.</summary>
    public void Refresh()
    {
        Apply();
        _layers.Check();
    }

    /// <summary>A window came, went or moved: does the clock still have its place?</summary>
    public void Look() => _layers.Check();

    void Tick()
    {
        Apply();
        DateTime now = DateTime.Now;
        _minute.Interval = TimeSpan.FromSeconds(60.05 - now.Second - now.Millisecond / 1000.0);
        _minute.Start();
    }

    void Apply()
    {
        Scene scene = Theme.Scene;
        double scale = Scale();
        DateTime now = DateTime.Now;
        var wanted = (Say.Time(now), Say.LongDay(now), scene, scale);
        if (_clock is null || wanted != _clockFor)
        {
            (_clock, _clockFor) = (DrawClock(wanted.Item1, wanted.Item2, scene, scale), wanted);
            MemoryRelease.Soon(); // drawing it leaves 3 MB behind, and that every minute
        }
        string? videoPath = _settings.LiveVideo is { } video && Exists(video) ? FileOf(video) : null;
        _layers.Wish = new LiveWish(videoPath, _settings.Motion && Ui.Moves,
            Front(scene, _clock, scale), _settings.EdgeLight ? scene.Rim : null, scale);
    }

    static FrontWish Front(Scene scene, CornerPicture? clock, double scale) => new(scene.Shade, (float)scene.Top, (float)scene.Corner, clock, (float)scale);

    static double Scale()
    {
        GetDpiForMonitor(Native.MonitorFromPoint(default, Native.MONITOR_DEFAULTTOPRIMARY), 0, out uint dpi, out _);
        return dpi == 0 ? 1 : dpi / 96.0;
    }

    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

    // ---- the clock ----------------------------------------------------------------

    static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI Light, Segoe UI");
    const double Right = ClockWidth - 44, ClockWidth = 460, ClockHeight = 210, Big = 118, Tight = -0.035 * Big;

    /// <summary>Where the writing is on a screen of this size, in pixels.</summary>
    internal static Box ClockPlace(int width, int height, double scale)
    {
        int From(int edge, double units) => edge - (int)Math.Round(units * scale);
        return new Box(From(width, 360), From(height, 160), From(width, ClockWidth - Right), From(height, 22));
    }

    static FormattedText Letters(string s, double size, FontWeight weight, Brush ink, double scale) =>
        new(s, Say.Culture, FlowDirection.LeftToRight, new Typeface(Display, FontStyles.Normal, weight, FontStretches.Normal), size, ink, scale);

    /// <summary>One sign of the time, and how many pixels further the next one stands.</summary>
    static (FormattedText Text, int Step) Digit(char c, Brush ink, double scale)
    {
        FormattedText text = Letters(c.ToString(), Big, FontWeights.Light, ink, scale);
        return (text, (int)Math.Round((text.WidthIncludingTrailingWhitespace + Tight) * scale));
    }

    /// <summary>
    /// The time and the date for the bottom right corner, 44 units from the right and 22 from the
    /// bottom, with a faint halo in the colour of the shade.
    /// </summary>
    internal static CornerPicture DrawClock(string time, string day, Scene scene, double scale)
    {
        const double w = ClockWidth, h = ClockHeight, bigLine = h - 59.5, smallLine = h - 25.4;
        SolidColorBrush ink = Theme.Of(scene.WallInk);
        Color halo = Theme.Of(scene.Shade).Color;
        var text = new DrawingVisual { Effect = new DropShadowEffect { Color = halo, ShadowDepth = 1, Direction = 270, BlurRadius = 4, Opacity = 0.3 } };
        using (DrawingContext dc = text.RenderOpen())
        {
            // Letter by letter: WPF cannot set the digits closer together by itself.
            // By whole pixels, so that Starter\Start.cpp can put the same digits together to the same picture at any time.
            var digits = time.Select(c => Digit(c, ink, scale)).ToList();
            int x = (int)Math.Round(Right * scale) - digits.Sum(d => d.Step);
            foreach (var (sign, step) in digits)
            {
                dc.DrawText(sign, new Point(x / scale, bigLine - sign.Baseline));
                x += step;
            }
            FormattedText date = Letters(day, 18, FontWeights.Normal, ink, scale);
            dc.DrawText(date, new Point(Right - date.Width, smallLine - date.Baseline));
        }
        var all = new ContainerVisual { Effect = new DropShadowEffect { Color = halo, ShadowDepth = 0, BlurRadius = 30, Opacity = 0.45 } };
        all.Children.Add(text);
        int width = (int)Math.Round(w * scale), height = (int)Math.Round(h * scale);
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(all);
        var pixels = new uint[width * height];
        bitmap.CopyPixels(pixels, width * 4, 0);
        return new CornerPicture(width, height, pixels);
    }

    /// <summary>The shade and the clock for the picture of the next sign-in: the digits one by one, and the days to come. On any thread.</summary>
    public static void Rest(StartSheet to, Scene scene, double scale)
    {
        DeskFront.Rest(to, Front(scene, null, scale));
        Cut Alone(string time, string day)
        {
            CornerPicture whole = DrawClock(time, day, scene, scale);
            return Cut.From(whole.Pixels, whole.Width);
        }
        to.Add((int)Math.Round(ClockWidth * scale), (int)Math.Round(ClockHeight * scale), (int)Math.Round(Right * scale));
        foreach (char c in "0123456789:")
        {
            to.Add(Digit(c, Brushes.Black, scale).Step);
            to.Add(Alone(c.ToString(), ""));
        }
        to.Add(StartPicture.Days.Count());
        foreach (DateTime day in StartPicture.Days)
        {
            to.Add(StartPicture.Number(day));
            to.Add(Alone("", Say.LongDay(day)));
        }
    }

    /// <summary>Give the desktop back right now, from any thread: TryMe is about to end.</summary>
    public void LetGo() => _layers.Dispose();

    public void Dispose()
    {
        _minute.Stop();
        _settings.Changed -= Apply;
        Theme.Changed -= Apply;
        _pc.Dispose();
        _layers.Dispose();
    }
}
