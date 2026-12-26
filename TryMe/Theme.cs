using System.Windows.Media;

namespace TryMe;

public enum ThemeChoice { FollowWindows, Light, Dark, Auto }

/// <summary>
/// The colours in use now: they come from the wallpaper (<see cref="TryMe.Scene"/>) and from light
/// or dark glass. Everything TryMe draws takes its brushes from here.
/// </summary>
internal static class Theme
{
    public static bool Dark { get; private set; } = true;
    public static Scene Scene { get; private set; } = Scene.Videos[0];
    /// <summary>Raised on the UI thread after the wallpaper or light and dark changed.</summary>
    public static event Action? Changed;

    // ---- glass ----
    public static Glass Glass => Dark ? Scene.Dark : Scene.Light;
    public static SolidColorBrush Sheet { get; private set; } = null!;
    /// <summary>The Dock's plate lets more of the picture through than a panel full of text.</summary>
    public static SolidColorBrush Plate { get; private set; } = null!;
    /// <summary>Where Windows gives no blur, and for menus: the same colour, nearly solid.</summary>
    public static SolidColorBrush Solid { get; private set; } = null!;
    public static SolidColorBrush Ink { get; private set; } = null!;
    /// <summary>Small and secondary text; still readable at 12 px.</summary>
    public static SolidColorBrush Soft { get; private set; } = null!;
    public static SolidColorBrush Faint { get; private set; } = null!;
    public static SolidColorBrush Rule { get; private set; } = null!;
    public static SolidColorBrush Control { get; private set; } = null!;
    public static SolidColorBrush ControlHot { get; private set; } = null!;
    /// <summary>The part of a meter or slider that is not lit.</summary>
    public static SolidColorBrush Unlit { get; private set; } = null!;
    /// <summary>The part of a song that is still to come, and the outline of a picture.</summary>
    public static SolidColorBrush Track { get; private set; } = null!;
    public static SolidColorBrush Lit { get; private set; } = null!;
    public static SolidColorBrush OnLit { get; private set; } = null!;

    // ---- straight on the wallpaper ----
    public static SolidColorBrush WallInk { get; private set; } = null!;
    public static SolidColorBrush WallHot { get; private set; } = null!;

    /// <summary>The name over a Dock icon and the window previews; there is no blur behind them.</summary>
    public static SolidColorBrush Label { get; private set; } = null!;

    static Theme() => Paint();

    /// <summary>A brush from 0xRRGGBB and an opacity.</summary>
    public static SolidColorBrush Of(uint rgb, double alpha = 1) =>
        Ui.Brush((byte)Math.Round(alpha * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    static void Paint()
    {
        Glass g = Glass;
        Sheet = Of(g.Fill, g.Alpha);
        Plate = Of(g.Fill, g.Alpha - g.Thinner);
        Solid = Of(g.Fill, 0.96);
        Label = Of(g.Fill, 0.90);
        Ink = Of(g.Ink);
        Soft = Of(g.Ink, Glass.Soft);
        Faint = Of(g.Ink, 0.50);
        Rule = Of(g.Ink, 0.16);
        Control = Of(g.Ink, 0.10);
        ControlHot = Of(g.Ink, 0.18);
        Unlit = Of(g.Ink, 0.26);
        Track = Of(g.Ink, 0.28);
        Lit = Of(g.Lit);
        OnLit = Of(g.OnLit);
        WallInk = Of(Scene.WallInk);
        WallHot = Of(Scene.WallInk, 0.15);
    }

    /// <summary>
    /// Work out the look. Light or dark chosen by the user stays when the wallpaper changes;
    /// without a choice each wallpaper has the glass that suits it.
    /// </summary>
    public static void Update(Settings settings)
    {
        var look = Look(settings, settings.LiveVideo);
        if (look == (Dark, Scene)) return;
        (Dark, Scene) = look;
        Paint();
        Changed?.Invoke();
    }

    static (bool Dark, Scene Scene) Look(Settings settings, string? video)
    {
        Scene scene = Scene.For(video, video is null && Wallpaper.IsDark());
        return (settings.Appearance switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            ThemeChoice.Auto => AutoAppearance.IsDark(DateTime.Now.TimeOfDay),
            _ => scene.PrefersDark,
        }, scene);
    }

    /// <summary>Draw something as it will look with another video. Nothing on the screen changes.</summary>
    public static void Through(Settings settings, string? video, Action draw)
    {
        var now = (Dark, Scene);
        (Dark, Scene) = Look(settings, video);
        Paint();
        try { draw(); }
        finally
        {
            (Dark, Scene) = now;
            Paint();
        }
    }
}
