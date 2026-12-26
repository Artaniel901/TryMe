using System.Globalization;

namespace TryMe;

/// <summary>Auto Light/Dark schedule: light during daylight hours (07:00–18:00), dark at night.</summary>
public static class AutoAppearance
{
    public const int DefaultLightHour = 7, DefaultDarkHour = 18;

    public static bool IsDark(TimeSpan localTime, int lightHour = DefaultLightHour, int darkHour = DefaultDarkHour) =>
        localTime < TimeSpan.FromHours(lightHour) || localTime >= TimeSpan.FromHours(darkHour);

    public static DateTime NextSwitch(DateTime localNow, int lightHour = DefaultLightHour, int darkHour = DefaultDarkHour)
    {
        DateTime todayLight = localNow.Date.AddHours(lightHour);
        DateTime todayDark = localNow.Date.AddHours(darkHour);
        if (localNow < todayLight) return todayLight;
        if (localNow < todayDark) return todayDark;
        return todayLight.AddDays(1);
    }
}

/// <summary>macOS Sequoia-style window tiling slots shown on green-button hover.</summary>
public enum TileSlot { Fill, Left, Right, Center, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>Pure geometry behind green-button tiling and Dock minimize/restore scaling.</summary>
public static class WindowMotionPlan
{
    public static Box TileRect(TileSlot slot, Box work, int gap = 8)
    {
        int g = Math.Max(0, gap);
        int halfW = Math.Max(1, (work.Width - g) / 2);
        int halfH = Math.Max(1, (work.Height - g) / 2);
        int rightLeft = work.Left + halfW + g;
        int bottomTop = work.Top + halfH + g;
        return slot switch
        {
            TileSlot.Fill => work,
            TileSlot.Left => new Box(work.Left, work.Top, work.Left + halfW, work.Bottom),
            TileSlot.Right => new Box(rightLeft, work.Top, rightLeft + halfW, work.Bottom),
            TileSlot.TopLeft => new Box(work.Left, work.Top, work.Left + halfW, work.Top + halfH),
            TileSlot.TopRight => new Box(rightLeft, work.Top, rightLeft + halfW, work.Top + halfH),
            TileSlot.BottomLeft => new Box(work.Left, bottomTop, work.Left + halfW, work.Bottom),
            TileSlot.BottomRight => new Box(rightLeft, bottomTop, rightLeft + halfW, work.Bottom),
            TileSlot.Center => Centered(work),
            _ => work,
        };
    }

    static Box Centered(Box work)
    {
        int w = (int)Math.Round(work.Width * 0.72);
        int h = (int)Math.Round(work.Height * 0.82);
        int left = work.Left + (work.Width - w) / 2;
        int top = work.Top + (work.Height - h) / 2;
        return new Box(left, top, left + w, top + h);
    }

    /// <summary>Interpolated pixel rectangle between a window and its Dock icon using cubic ease-out.</summary>
    public static Box ScaleFrame(Box from, Box to, double progress)
    {
        double e = SpaceSlidePlan.EaseOut(progress);
        int Lerp(int a, int b) => (int)Math.Round(a + (b - a) * e);
        int l = Lerp(from.Left, to.Left), t = Lerp(from.Top, to.Top);
        int r = Math.Max(l + 1, Lerp(from.Right, to.Right)), b = Math.Max(t + 1, Lerp(from.Bottom, to.Bottom));
        return new Box(l, t, r, b);
    }
}

/// <summary>How Quick Look renders a selected file.</summary>
public enum PreviewKind { None, Image, Text, Media, Archive, Info }

/// <summary>Pure classification, formatting, and safe truncation for Quick Look.</summary>
public static class QuickLookPlan
{
    static readonly HashSet<string> Images = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".ico", ".tif", ".tiff" };
    static readonly HashSet<string> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".cs", ".py", ".js", ".ts", ".tsx", ".jsx", ".json", ".xml", ".yaml", ".yml",
        ".toml", ".ini", ".cfg", ".log", ".csv", ".html", ".htm", ".css", ".sql", ".ps1", ".sh",
        ".bat", ".cmd", ".c", ".cpp", ".cc", ".h", ".hpp", ".rs", ".go", ".java", ".kt", ".csproj", ".sln",
    };
    static readonly HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".mkv", ".webm", ".mov", ".avi", ".wmv", ".mp3", ".wav", ".flac", ".m4a", ".ogg", ".aac" };

    public static PreviewKind Classify(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return PreviewKind.None;
        string ext = Path.GetExtension(path);
        if (Images.Contains(ext)) return PreviewKind.Image;
        if (Texts.Contains(ext)) return PreviewKind.Text;
        if (Media.Contains(ext)) return PreviewKind.Media;
        if (ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return PreviewKind.Archive;
        return PreviewKind.Info;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) bytes = 0;
        if (bytes < 1024) return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        string[] units = ["KB", "MB", "GB", "TB"];
        double v = bytes;
        int u = -1;
        while (v >= 1024 && u < units.Length - 1) { v /= 1024; u++; }
        return v.ToString("0.#", CultureInfo.InvariantCulture) + " " + units[u];
    }

    public static (string Text, bool Truncated) TruncateText(string content, int maxChars = 16000, int maxLines = 250)
    {
        if (string.IsNullOrEmpty(content)) return ("", false);
        string norm = content.Replace("\r\n", "\n").Replace('\r', '\n');
        bool truncated = false;
        if (norm.Length > maxChars)
        {
            norm = norm[..maxChars];
            truncated = true;
        }
        int lines = 0;
        for (int i = 0; i < norm.Length; i++)
        {
            if (norm[i] == '\n' && ++lines >= maxLines)
            {
                norm = norm[..i];
                truncated = true;
                break;
            }
        }
        return (norm, truncated);
    }
}

/// <summary>Pure geometry and filename rules for the macOS-style Screenshot HUD.</summary>
public static class ScreenshotPlan
{
    public const int MinSide = 4;

    public static Box? Normalize(int x1, int y1, int x2, int y2)
    {
        int l = Math.Min(x1, x2), r = Math.Max(x1, x2), t = Math.Min(y1, y2), b = Math.Max(y1, y2);
        return r - l < MinSide || b - t < MinSide ? null : new Box(l, t, r, b);
    }

    public static string DefaultFileName(DateTime localNow) =>
        $"Screenshot {localNow:yyyy-MM-dd HH-mm-ss}.png";

    public static Box ThumbnailBounds(Box work, double scale)
    {
        double s = Math.Clamp(double.IsFinite(scale) ? scale : 1.0, 1.0, 4.0);
        int w = (int)Math.Round(240 * s), h = (int)Math.Round(170 * s), margin = (int)Math.Round(18 * s);
        int right = work.Right - margin, bottom = work.Bottom - margin;
        int left = Math.Max(work.Left, right - w), top = Math.Max(work.Top, bottom - h);
        return new Box(left, top, right, bottom);
    }
}
