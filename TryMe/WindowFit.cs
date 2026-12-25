namespace TryMe;

/// <summary>A screen rectangle in physical pixels.</summary>
public readonly record struct Box(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
}

/// <summary>
/// The Mac habit for new windows: an app opens in a window of its own size, not filling the
/// screen. Games and players that take the whole screen are left alone, as are fixed-size
/// dialogs. Pure logic, so it can be tested.
/// </summary>
public static class WindowFit
{
    const long WS_CAPTION = 0xC00000, WS_THICKFRAME = 0x40000, WS_CHILD = 0x40000000;
    public const double WidthShare = 0.72, HeightShare = 0.8, FillShare = 0.92;

    /// <summary>Window classes of game engines; their windows are never resized.</summary>
    static readonly HashSet<string> GameClasses = new(StringComparer.OrdinalIgnoreCase)
        { "UnityWndClass", "UnrealWindow", "SDL_app", "GLFW30", "Engine", "Valve001", "CryENGINE", "LWJGL", "GameWindowClass" };

    public static bool IsGame(string windowClass) => GameClasses.Contains(windowClass);

    /// <summary>Whether a new window is an ordinary resizable app window we may size.</summary>
    public static bool Eligible(long style, string windowClass) =>
        (style & WS_CAPTION) == WS_CAPTION && (style & WS_THICKFRAME) != 0 && (style & WS_CHILD) == 0
        && !IsGame(windowClass);

    /// <summary>
    /// Whether this app may fill the screen by itself a moment after its window has opened. File Explorer does not: it opens
    /// the way its last window was closed, so whatever comes after that was asked for.
    /// </summary>
    public static bool GrowsLater(string windowClass) => windowClass != "CabinetWClass";

    /// <summary>
    /// The size a window that (nearly) fills the work area should take instead: centred, about
    /// three quarters of the space. Null when the window already has a window size of its own.
    /// </summary>
    public static Box? Resize(Box window, Box work)
    {
        if (work.Width <= 0 || work.Height <= 0) return null;
        bool fills = window.Width >= work.Width * FillShare && window.Height >= work.Height * FillShare;
        if (!fills) return null;
        int w = (int)Math.Round(work.Width * WidthShare), h = (int)Math.Round(work.Height * HeightShare);
        int left = work.Left + (work.Width - w) / 2, top = work.Top + (work.Height - h) / 2;
        return new Box(left, top, left + w, top + h);
    }
}
