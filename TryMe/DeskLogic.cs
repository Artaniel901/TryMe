namespace TryMe;

/// <summary>Arithmetic behind the meters in the control panel.</summary>
public static class Meters
{
    /// <summary>
    /// Processor load in percent between two readings of GetSystemTimes. Windows counts idle time
    /// as part of kernel time, so all time is kernel + user.
    /// </summary>
    public static double Load(long idle, long kernel, long user)
    {
        double all = kernel + user;
        return all <= 0 ? 0 : Math.Clamp(100 * (1 - idle / all), 0, 100);
    }
}

public readonly record struct DownloadEntry(string Path, DateTime ChangedUtc, bool Hidden);

/// <summary>What the Downloads stack shows: finished files, newest first.</summary>
public static class Downloads
{
    static readonly string[] Unfinished = { ".crdownload", ".part", ".partial", ".tmp", ".download", ".opdownload" };

    static bool Shown(DownloadEntry e) => !e.Hidden && !Unfinished.Contains(Path.GetExtension(e.Path), StringComparer.OrdinalIgnoreCase);

    public static List<DownloadEntry> Newest(IEnumerable<DownloadEntry> all, int count) => all.Where(Shown).OrderByDescending(e => e.ChangedUtc).Take(count).ToList();

    /// <summary>The number on the badge: files that arrived after the stack was last opened.</summary>
    public static int Fresh(IEnumerable<DownloadEntry> all, DateTime openedUtc) => all.Count(e => Shown(e) && e.ChangedUtc > openedUtc);
}

/// <summary>The volume keys: the same two-percent steps as Windows, always landing on an even step.</summary>
public static class VolumeStep
{
    public static double Next(double level, int direction) => Math.Clamp(Math.Round(level * 50) + Math.Sign(direction), 0, 50) / 50;
}

/// <summary>Every virtual desktop has a wallpaper of its own, and a program reaches only the one of the desktop in front.</summary>
public static class VirtualDesktop
{
    /// <param name="id">The desktop a wallpaper was changed on, as hexadecimal digits; null = not known.</param>
    /// <param name="now">Windows' value CurrentVirtualDesktop, null while the user has only one.</param>
    /// <param name="all">Windows' value VirtualDesktopIDs, 16 bytes for each.</param>
    /// <returns>Whether that desktop is in front, or is gone so that nothing waits for it.</returns>
    public static bool IsHere(string? id, byte[]? now, byte[]? all)
    {
        if (id is null || now is null || Convert.ToHexString(now) == id) return true;
        return all is not null && !all.Chunk(16).Any(one => Convert.ToHexString(one) == id);
    }
}
