using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// Gives newly opened app windows a window size instead of the full screen (see WindowFit).
/// Only windows that appear while TryMe runs are touched, each once and shortly after it
/// opens, so maximizing a window yourself later is never undone.
/// </summary>
internal sealed class WindowSizer
{
    const uint MONITOR_DEFAULTTONEAREST = 2;
    static readonly TimeSpan[] Checks = { TimeSpan.FromMilliseconds(350), TimeSpan.FromMilliseconds(1500) };
    readonly Settings _settings;
    readonly HashSet<IntPtr> _done = new(), _asked = new();

    public WindowSizer(Settings settings) => _settings = settings;

    /// <summary>A top-level window was created (shell hook). Apps often maximize a moment later.</summary>
    public void OnCreated(IntPtr hwnd)
    {
        if (!_settings.WindowedApps || hwnd == IntPtr.Zero) return;
        if (_done.Count > 500) _done.RemoveWhere(w => !IsWindow(w));
        if (!_done.Add(hwnd)) return;
        _asked.Remove(hwnd);
        bool grows = WindowFit.GrowsLater(ClassName(hwnd));
        if (!grows && IsZoomed(hwnd)) ShowWindowAsync(hwnd, SW_SHOWNOACTIVATE); // at once: nobody sees the window before TryMe has put its parts in place
        int step = 0;
        var timer = new DispatcherTimer { Interval = Checks[0] };
        timer.Tick += (_, _) =>
        {
            bool acted = _asked.Remove(hwnd) || !grows && IsZoomed(hwnd) || Fit(hwnd);
            if (acted || !grows || ++step >= Checks.Length) timer.Stop();
            else timer.Interval = Checks[step] - Checks[step - 1];
        };
        timer.Start();
    }

    /// <summary>Somebody has just made this window fill the screen, so it stays like that.</summary>
    public void Leave(IntPtr hwnd)
    {
        if (_asked.Count > 100) _asked.RemoveWhere(w => !IsWindow(w));
        _asked.Add(hwnd);
    }

    /// <summary>True once the window was given its size (or can never be).</summary>
    static bool Fit(IntPtr hwnd)
    {
        try
        {
            if (!IsWindow(hwnd)) return true;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return false;
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == AppResolver.OwnPid) return true;
            if (!WindowFit.Eligible(GetWindowLongPtr(hwnd, GWL_STYLE), ClassName(hwnd))) return true;

            bool zoomed = IsZoomed(hwnd);
            if (zoomed) ShowWindow(hwnd, SW_SHOWNOACTIVATE); // back to the app's own window size
            var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info);
            GetWindowRect(hwnd, out RECT r);
            RECT a = info.rcWork;
            if (WindowFit.Resize(new Box(r.Left, r.Top, r.Right, r.Bottom), new Box(a.Left, a.Top, a.Right, a.Bottom)) is { } b)
                SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Width, b.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            else if (!zoomed) return false; // a normal size now; look once more in case it maximizes late
            Log.Diag($"window sized: {ClassName(hwnd)} was {(zoomed ? "maximized" : "filling")} {r.Width}x{r.Height}");
            return true;
        }
        catch (Exception e)
        {
            Log.Write(e);
            return true;
        }
    }
}
