namespace TryMe;

/// <summary>What a virtual-desktop switch key should animate on screen.</summary>
public enum SpaceMove { None, Slide, Bounce }

/// <summary>Pure geometry and timing behind the horizontal macOS-style Space slide.</summary>
public static class SpaceSlidePlan
{
    const int GuidBytes = 16;
    const double BaseGap = 28;
    const double MaxBouncePx = 110;
    const double BounceRatio = 0.045;

    /// <summary>Index of the active virtual desktop and total desktop count from Windows' registry blobs.</summary>
    public static (int Index, int Count) Locate(byte[]? current, byte[]? all)
    {
        int count = all is null ? 0 : all.Length / GuidBytes;
        if (count == 0 || current is null || current.Length != GuidBytes) return (-1, count);
        ReadOnlySpan<byte> cur = current;
        ReadOnlySpan<byte> list = all;
        for (int i = 0; i < count; i++)
            if (list.Slice(i * GuidBytes, GuidBytes).SequenceEqual(cur)) return (i, count);
        return (-1, count);
    }

    /// <summary>Slide to a neighbouring desktop, rubber-band bounce at either edge, or do nothing.</summary>
    public static SpaceMove Choose(int index, int count, int direction)
    {
        int dir = Math.Sign(direction);
        if (dir == 0 || count <= 1 || index < 0 || index >= count) return SpaceMove.None;
        int target = index + dir;
        return target < 0 || target >= count ? SpaceMove.Bounce : SpaceMove.Slide;
    }

    /// <summary>Cubic ease-out curve: brisk start, soft settle into place.</summary>
    public static double EaseOut(double progress)
    {
        double t = Math.Clamp(progress, 0, 1);
        double u = 1 - t;
        return 1 - u * u * u;
    }

    /// <summary>Dark divider gap between two sliding Spaces, scaled for display DPI.</summary>
    public static int Gap(double scale) => (int)Math.Round(BaseGap * Math.Clamp(double.IsFinite(scale) ? scale : 1.0, 1.0, 4.0));

    /// <summary>Horizontal pixel offsets for the departing and arriving desktop surfaces.</summary>
    public static (double OldX, double NewX) SlidePositions(int width, int gap, int direction, double progress)
    {
        int dir = Math.Sign(direction);
        if (dir == 0 || width <= 0) return (0, 0);
        double stride = width + Math.Max(0, gap);
        double e = EaseOut(progress);
        return (-dir * stride * e, dir * stride * (1 - e));
    }

    /// <summary>Horizontal rubber-band offset when pressing past the first or last Space.</summary>
    public static double BounceOffset(int width, int direction, double progress)
    {
        int dir = Math.Sign(direction);
        if (dir == 0 || width <= 0 || progress <= 0 || progress >= 1) return 0;
        double peak = Math.Min(width * BounceRatio, MaxBouncePx);
        double curve = Math.Sin(Math.PI * Math.Pow(progress, 0.72));
        return -dir * peak * curve;
    }

    /// <summary>Stage rectangle in screen pixels, leaving the Menu Bar pinned at the top when visible.</summary>
    public static (int X, int Y, int Width, int Height) StageBounds(int monLeft, int monTop, int monWidth, int monHeight, int barBottom, bool barVisible)
    {
        int w = Math.Max(0, monWidth);
        int h = Math.Max(0, monHeight);
        int bottom = monTop + h;
        int top = barVisible ? Math.Clamp(barBottom, monTop, bottom) : monTop;
        return (monLeft, top, w, bottom - top);
    }

    /// <summary>Choose the neighbouring open window in a stable left-to-right strip, or bounce at either edge.</summary>
    public static (SpaceMove Move, IntPtr Target) ChooseApp(IReadOnlyList<IntPtr> windows, IntPtr active, int direction)
    {
        int dir = Math.Sign(direction);
        if (dir == 0 || windows.Count == 0) return (SpaceMove.None, IntPtr.Zero);
        int index = -1;
        for (int i = 0; i < windows.Count; i++)
            if (windows[i] == active) { index = i; break; }
        if (index < 0) return (SpaceMove.Slide, dir > 0 ? windows[0] : windows[^1]);
        if (windows.Count == 1) return (SpaceMove.Bounce, IntPtr.Zero);
        int next = index + dir;
        if (next < 0 || next >= windows.Count) return (SpaceMove.Bounce, IntPtr.Zero);
        return (SpaceMove.Slide, windows[next]);
    }
}
