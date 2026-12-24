namespace TryMe;

/// <summary>
/// Which video is the wallpaper and since which start of the PC. After a sleep and after a new start
/// comes the next one. No video = his own Windows wallpaper, which is never replaced.
/// </summary>
public sealed record WallpaperTurn(string? Video, string Session)
{
    /// <summary>Before the program ran for the first time.</summary>
    public static readonly WallpaperTurn New = new("", "");

    /// <summary>The program starts. <paramref name="session"/> names this start of the PC.</summary>
    public WallpaperTurn Started(string session, IReadOnlyList<string> videos, bool change, Func<string, bool> exists)
    {
        bool fresh = session != Session && Session != "";
        bool usable = Video is null || At(videos) >= 0 && exists(Video);
        if (!usable || fresh && change) return Next(videos, exists) with { Session = session };
        return session == Session ? this : this with { Session = session };
    }

    /// <summary>The PC went to sleep.</summary>
    public WallpaperTurn Slept(IReadOnlyList<string> videos, bool change, Func<string, bool> exists) => change ? Next(videos, exists) : this;

    WallpaperTurn Next(IReadOnlyList<string> videos, Func<string, bool> exists)
    {
        if (Video is null) return this;
        int at = At(videos);
        for (int step = 1; step <= videos.Count; step++)
        {
            string video = videos[(at + step) % videos.Count];
            if (exists(video)) return this with { Video = video };
        }
        return this;
    }

    int At(IReadOnlyList<string> videos)
    {
        for (int i = 0; i < videos.Count; i++)
            if (videos[i] == Video) return i;
        return -1;
    }
}

/// <summary>Counts each sleep once from Windows' power messages (WM_POWERBROADCAST).</summary>
public sealed class SleepWatch
{
    bool _asleep;

    /// <summary>True when this message means: a sleep that was not counted yet.</summary>
    public bool Hear(int message)
    {
        const int suspend = 4, resume = 0x12;
        if (message == suspend)
        {
            _asleep = true;
            return true;
        }
        if (message != resume) return false;
        bool missed = !_asleep;
        _asleep = false;
        return missed;
    }
}
