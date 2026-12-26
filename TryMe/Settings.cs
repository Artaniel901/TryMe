using System.Text.Json;
using System.Text.Json.Serialization;

namespace TryMe;

public enum CornerAction { None, MissionControl, Launchpad, Desktop, Spotlight, Notifications }

public sealed class PinnedApp
{
    public string Key { get; set; } = "";
    public string Target { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>User preferences, stored as JSON in %AppData%\TryMe\settings.json.</summary>
public sealed class Settings
{
    public double IconSize { get; set; } = 48;
    public double Magnification { get; set; } = 1.6;
    public bool DockAutoHide { get; set; }
    /// <summary>The Windows taskbar is taken away while TryMe runs and comes back when it closes.</summary>
    public bool HideTaskbar { get; set; } = true;
    /// <summary>New app windows open at a comfortable size instead of filling the screen (games excluded).</summary>
    public bool WindowedApps { get; set; } = true;
    /// <summary>A fullscreen app goes to the Dock when the user switches to another app (Mac Spaces).</summary>
    public bool FullscreenSpaces { get; set; } = true;
    /// <summary>File Explorer in dark glass, with round window buttons.</summary>
    public bool GlassExplorer { get; set; } = true;
    /// <summary>Light translucency (~88% opacity + light acrylic title bar) in File Explorer while Windows is in Light mode.</summary>
    public bool LightExplorerGlass { get; set; } = true;
    /// <summary>In that look, Explorer's own row with New, Sort and View shows as well.</summary>
    public bool ExplorerToolbar { get; set; }
    /// <summary>The same round window buttons in the windows of other programs.</summary>
    public bool RoundButtons { get; set; } = true;
    /// <summary>Taskbar state from before we changed it; null while we are not holding a change.</summary>
    public int? TaskbarPrevState { get; set; }
    public RamDisplay RamDisplay { get; set; } = RamDisplay.Percent;

    // ---- desktop ----
    public Language Language { get; set; } = Language.English;
    /// <summary>The video behind the desktop (a <see cref="Scene"/>); null = the user's own Windows wallpaper, "" = not chosen yet.</summary>
    public string? LiveVideo { get; set; } = "";
    /// <summary>The start of the PC in which that video was chosen (<see cref="PcSession"/>).</summary>
    public string LiveSession { get; set; } = "";
    /// <summary>The next video comes after each sleep and each start of the PC.</summary>
    public bool ChangeVideo { get; set; } = true;
    /// <summary>Off: the wallpaper and the edge light stand still.</summary>
    public bool Motion { get; set; } = true;
    public bool EdgeLight { get; set; } = true;
    /// <summary>Off: the icons on the desktop are hidden while TryMe runs. Launchpad has them all.</summary>
    public bool DesktopIcons { get; set; }
    /// <summary>When the downloads were last looked at; what came later is on the badge.</summary>
    public DateTime DownloadsSeen { get; set; }

    // ---- Mac features ----
    /// <summary>Light or dark mode; "follow Windows" changes nothing in Windows.</summary>
    public ThemeChoice Appearance { get; set; } = ThemeChoice.FollowWindows;
    /// <summary>TryMe's own desktop picture (the user's picture comes back when this is turned off).</summary>
    public bool MacWallpaper { get; set; }
    /// <summary>TryMe's own mouse pointers.</summary>
    public bool MacCursors { get; set; }
    public bool HotCorners { get; set; } = true;
    public CornerAction CornerTopLeft { get; set; } = CornerAction.MissionControl;
    public CornerAction CornerTopRight { get; set; } = CornerAction.None;
    public CornerAction CornerBottomLeft { get; set; } = CornerAction.Launchpad;
    public CornerAction CornerBottomRight { get; set; } = CornerAction.Desktop;
    /// <summary>Alt+Tab shows TryMe's app switcher (one icon per app).</summary>
    public bool AppSwitcher { get; set; } = true;
    /// <summary>Horizontal slide animation when switching virtual desktops (Ctrl+Win+Left/Right).</summary>
    public bool SpaceSlide { get; set; } = true;
    /// <summary>3-finger touchpad swipe slides directly between open apps; 4-finger pinch/spread opens Launchpad or Desktop.</summary>
    public bool TouchpadSwipe { get; set; } = true;
    /// <summary>Pressing Space on a file in File Explorer opens a macOS-style Quick Look preview.</summary>
    public bool QuickLook { get; set; } = true;
    /// <summary>Hovering the green window button opens a macOS Sequoia-style window tiling menu.</summary>
    public bool WindowTiling { get; set; } = true;
    /// <summary>Smooth 165 Hz scale animation into and out of the Dock icon when minimizing or restoring windows.</summary>
    public bool DockScale { get; set; } = true;
    /// <summary>Alt+Space Spotlight, Ctrl+Alt+Up Mission Control, Ctrl+Alt+Down Launchpad, Ctrl+Shift+4 Screenshot.</summary>
    public bool Shortcuts { get; set; } = true;
    /// <summary>Spotlight also finds files in the user's own folders.</summary>
    public bool SpotlightFiles { get; set; } = true;
    /// <summary>Null until the first run has chosen the starting set.</summary>
    public List<PinnedApp>? Pinned { get; set; }

    public static readonly string Dir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TryMe");
    static string FilePath => Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Raised after a preference changed, on the UI thread.</summary>
    public event Action? Changed;

    public static Settings Load()
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = new Settings(); }
        s.Clamp();
        return s;
    }

    void Clamp()
    {
        IconSize = Math.Clamp(double.IsFinite(IconSize) ? IconSize : 48, 32, 80);
        Magnification = Math.Clamp(double.IsFinite(Magnification) ? Magnification : 1.6, 1.0, 2.2);
        if (!Enum.IsDefined(Language)) Language = Language.English;
        if (!Enum.IsDefined(Appearance)) Appearance = ThemeChoice.FollowWindows;
        if (DownloadsSeen == default) DownloadsSeen = DateTime.UtcNow;
        Pinned?.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Key) || string.IsNullOrWhiteSpace(p.Target));
    }

    /// <summary>Write to a temporary file first so a crash never leaves a half-written settings file.</summary>
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
    }

    public void Notify() { Clamp(); Changed?.Invoke(); }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Take over the preferences of a backup. State that belongs to this run (the held taskbar value, the start of the PC) is kept.</summary>
    public bool CopyFrom(string json)
    {
        Settings? other;
        try { other = JsonSerializer.Deserialize<Settings>(json, Json); }
        catch (JsonException) { return false; }
        if (other is null) return false;
        foreach (var p in typeof(Settings).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            if (p.CanWrite && p.CanRead && p.GetIndexParameters().Length == 0 && p.Name is not (nameof(TaskbarPrevState) or nameof(LiveSession) or nameof(DownloadsSeen)))
                p.SetValue(this, p.GetValue(other));
        Clamp();
        return true;
    }

    public void Commit() { Notify(); Save(); }
}

internal static class Log
{
    static readonly object Gate = new();

    public static void Write(Exception e) => Write(e.ToString());

    static readonly string? DiagPath = Environment.GetEnvironmentVariable("TRYME_DIAG");
    public static bool Diagnosing => DiagPath is not null;

    /// <summary>Test diagnostics: written only when the TRYME_DIAG environment variable names a file.</summary>
    public static void Diag(string text)
    {
        if (DiagPath is null) return;
        try { lock (Gate) File.AppendAllText(DiagPath, $"{DateTime.Now:HH:mm:ss.fff} {text}{Environment.NewLine}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Settings.Dir);
                string path = Path.Combine(Settings.Dir, "error.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.WriteAllText(path, "");
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
