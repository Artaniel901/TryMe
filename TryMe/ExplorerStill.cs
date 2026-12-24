using System.Diagnostics;
using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// A picture of an Explorer window that stands in front of it for a moment. When a tab is opened, changed or closed, Explorer puts
/// its rows and the page back into its own places, and is then too busy to let them be moved again. Until that is over, the window
/// shows as it was. Explorer is quicker with its first step than the screen can be copied, so the picture is made before.
/// </summary>
/// <param name="cover">An unseen window over the Explorer window, through which the pointer goes.</param>
internal sealed class ExplorerStill(IntPtr cover)
{
    const uint Shown = 0x50; // SWP_NOACTIVATE | SHOWWINDOW
    const uint Copy = 0x00CC0020; // SRCCOPY

    readonly StillTimes _times = new();
    RECT _place;
    long _gone;

    public bool Ready => _times.Ready;
    public bool Covers => _times.Covers;

    /// <summary>Until Explorer has arranged everything, nothing has to be moved.</summary>
    public bool Waits => _times.Waits(Now);

    static long Now => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000);

    /// <summary>A tab may be opened, changed or closed any moment.</summary>
    /// <param name="input">When somebody last pressed or moved something.</param>
    /// <param name="whole">Asked afterwards: whether Explorer had begun to change something in the meantime. Then the picture before is the better one.</param>
    public void Soon(RECT place, uint input, Func<bool> whole)
    {
        bool before = Ready;
        if (_times.Take(Now, input) && !Take(place, whole) && !before) _times.Old();
    }

    /// <summary>The window has another content now.</summary>
    public void Old()
    {
        if (!Covers) _times.Old();
    }

    /// <summary>The window has moved, or has another size.</summary>
    public void Fit(RECT place)
    {
        if ((Ready || Covers) && (place.Left, place.Top, place.Right, place.Bottom) != (_place.Left, _place.Top, _place.Right, _place.Bottom)) Drop();
    }

    /// <summary>In front of the window from now on. Without a picture that was made before, one is made now; that takes as long as three pictures on the screen.</summary>
    /// <param name="sure">A tab was opened, changed or closed, or there is only a first sign of it.</param>
    /// <param name="blind">Everything stands in Explorer's own places already.</param>
    public void Show(RECT place, bool sure, bool blind)
    {
        if (!Covers)
        {
            if (!_times.Ready)
            {
                if (!Take(place, null)) return;
                _ = DwmFlush(); // or it would show empty at first
            }
            Strength(255);
        }
        _times.Show(Now, sure, blind);
    }

    /// <summary>Explorer has arranged everything in its own way.</summary>
    public void Own() => _times.Own(Now);

    /// <param name="right">Everything is where it belongs, and painted.</param>
    public void Look(bool right)
    {
        if (!Covers || !_times.Done(Now, right)) return;
        _ = DwmFlush(); // what was painted last is on the screen by then
        Hide();
    }

    public void Hide()
    {
        if (!Covers) return;
        Strength(0);
        _times.Hide();
        _gone = Now;
    }

    /// <summary>A picture that nobody has needed is given up.</summary>
    public void Rest()
    {
        if (_times.GiveUp(Now)) Drop();
    }

    /// <summary>No picture any more, and its memory given back.</summary>
    public void Drop()
    {
        Hide();
        _times.Old();
        if (_place.Width == 0) return;
        _place = default;
        SetWindowPos(cover, 0, 0, 0, 1, 1, 0x90 /* NOACTIVATE | HIDEWINDOW */);
    }

    bool Take(RECT place, Func<bool>? whole)
    {
        if (cover == 0) return false;
        if (Now - _gone < 50) _ = DwmFlush(); // or the last one is still on the screen, and in this one
        IntPtr screen = GetDC(0), memory = CreateCompatibleDC(screen), map = CreateCompatibleBitmap(screen, place.Width, place.Height), none = SelectObject(memory, map);
        bool made = BitBlt(memory, 0, 0, place.Width, place.Height, screen, place.Left, place.Top, Copy) && whole?.Invoke() != false;
        if (made)
        {
            _place = place;
            Strength(0);
            SetWindowPos(cover, 0, place.Left, place.Top, place.Width, place.Height, Shown);
            IntPtr dc = GetDC(cover);
            made = BitBlt(dc, 0, 0, place.Width, place.Height, memory, 0, 0, Copy);
            _ = ReleaseDC(cover, dc);
        }
        SelectObject(memory, none);
        DeleteObject(map);
        DeleteDC(memory);
        _ = ReleaseDC(0, screen);
        return made;
    }

    void Strength(byte strength) => LiveNative.SetLayeredWindowAttributes(cover, 0, strength, 2);

    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int width, int height);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr thing);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}
