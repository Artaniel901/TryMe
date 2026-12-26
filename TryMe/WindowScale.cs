using System.Diagnostics;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// macOS-style 165 Hz GPU minimize/restore scale animation directly into and out of a window's Dock
/// icon via DirectComposition (<see cref="Stage"/> + <see cref="LiveSurface"/>). Zero Direct3D and
/// zero retained memory when idle.
/// </summary>
internal sealed unsafe class WindowScale : IDisposable
{
    const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    const double DurationMs = 200;
    const int HardCapMs = 420;

    /// <summary>Optional process-wide hook called by round yellow buttons before posting SC_MINIMIZE.</summary>
    public static Func<IntPtr, Action, bool>? OnMinimize;

    readonly IntPtr _barHandle;
    readonly IntPtr[] _dockHandles;
    readonly Func<IntPtr, Box?> _iconBox;
    volatile bool _enabled, _disposed;
    int _busy;

    public WindowScale(IntPtr barHandle, IntPtr[] dockHandles, Func<IntPtr, Box?> iconBox)
    {
        (_barHandle, _dockHandles, _iconBox) = (barHandle, dockHandles, iconBox);
    }

    public bool Enabled { get => _enabled; set => _enabled = value; }

    public void Dispose() => _disposed = true;

    /// <summary>Captures the window, commits minimize invisibly, and shrinks it smoothly into its Dock icon.</summary>
    public bool Minimize(IntPtr window, Action commitMinimize)
    {
        if (!_enabled || _disposed || window == IntPtr.Zero || !IsWindow(window) || IsIconic(window)) return false;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { RunMinimize(window, commitMinimize); }
            catch (Exception e) { Log.Write(e); try { commitMinimize(); } catch { } }
            finally { Volatile.Write(ref _busy, 0); }
        });
        return true;
    }

    /// <summary>Restores an iconic window and smoothly scales it up from its Dock icon to its full place.</summary>
    public bool Restore(IntPtr window, Box iconBox)
    {
        if (!_enabled || _disposed || window == IntPtr.Zero || !IsWindow(window) || !IsIconic(window)) return false;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return false;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try { RunRestore(window, iconBox); }
            catch (Exception e) { Log.Write(e); FocusWindow(window); }
            finally { Volatile.Write(ref _busy, 0); }
        });
        return true;
    }

    (int X, int Y, int W, int H) StageArea()
    {
        RECT mon = PrimaryMonitor().monitor;
        RECT barRect = default;
        bool barVisible = _barHandle != IntPtr.Zero && LiveNative.IsWindowVisible(_barHandle)
            && GetWindowRect(_barHandle, out barRect) && barRect.Height > 0;
        return SpaceSlidePlan.StageBounds(mon.Left, mon.Top, mon.Width, mon.Height,
            barVisible ? barRect.Bottom : mon.Top, barVisible);
    }

    void RunMinimize(IntPtr window, Action commitMinimize)
    {
        if (!GetWindowRect(window, out RECT whole) || whole.Width < 40 || whole.Height < 40)
        {
            commitMinimize();
            return;
        }
        var (sx, sy, sw, sh) = StageArea();
        if (sw < 100 || sh < 100) { commitMinimize(); return; }
        Box from = new(whole.Left, whole.Top, whole.Right, whole.Bottom);
        Box to = _iconBox(window) ?? FallbackIcon(sx, sy, sw, sh);

        IntPtr stageHwnd = IntPtr.Zero;
        Stage? stage = null;
        LiveSurface? snap = null;
        int off = 0, on = 1;
        bool suppressed = false;
        try
        {
            snap = new LiveSurface(whole.Width, whole.Height);
            if (!snap.CaptureWindow(window))
            {
                commitMinimize();
                return;
            }
            snap.Finish();

            stageHwnd = CreateStage(sx, sy, sw, sh, out stage);
            IntPtr visual = stage.AddMovable(snap, from.Left - sx, from.Top - sy);
            stage.Commit();
            Flush();

            // Suppress Windows' built-in zoom while minimizing behind our GPU Stage.
            suppressed = LiveNative.DwmSetWindowAttribute(window, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, sizeof(int)) == 0;
            commitMinimize();

            Animate(stage, visual, sx, sy, from, to, whole.Width, whole.Height);
        }
        finally
        {
            if (suppressed && IsWindow(window))
                LiveNative.DwmSetWindowAttribute(window, DWMWA_TRANSITIONS_FORCEDISABLED, ref off, sizeof(int));
            stage?.Dispose();
            if (stageHwnd != IntPtr.Zero) LiveNative.DestroyWindow(stageHwnd);
            snap?.Dispose();
        }
    }

    void RunRestore(IntPtr window, Box iconBox)
    {
        var (sx, sy, sw, sh) = StageArea();
        if (sw < 100 || sh < 100) { FocusWindow(window); return; }

        IntPtr stageHwnd = IntPtr.Zero;
        Stage? stage = null;
        LiveSurface? bg = null, snap = null;
        bool dockExcluded = false;
        int on = 1, off = 0;
        bool suppressed = false;
        try
        {
            // Freeze the desktop behind the Stage first so the real window restores silently underneath (zero flash).
            dockExcluded = SetDockExcluded(true);
            if (dockExcluded) { Flush(); Flush(); }
            bg = new LiveSurface(sw, sh);
            bool hasBg = bg.CaptureScreen(sx, sy);
            bg.Finish();
            if (dockExcluded) { SetDockExcluded(false); dockExcluded = false; }

            if (hasBg)
            {
                stageHwnd = CreateStage(sx, sy, sw, sh, out stage);
                stage.AddMovable(bg, 0, 0);
                stage.Commit();
                Flush();
            }

            suppressed = LiveNative.DwmSetWindowAttribute(window, DWMWA_TRANSITIONS_FORCEDISABLED, ref on, sizeof(int)) == 0;
            FocusWindow(window);
            var wait = Stopwatch.StartNew();
            while (!_disposed && wait.ElapsedMilliseconds < 160 && (IsIconic(window) || wait.ElapsedMilliseconds < 28))
                Flush();
            if (_disposed || !IsWindow(window) || IsIconic(window)) return;
            if (!GetWindowRect(window, out RECT whole) || whole.Width < 40 || whole.Height < 40) return;

            snap = new LiveSurface(whole.Width, whole.Height);
            if (!snap.CaptureWindow(window)) return;
            snap.Finish();

            if (stage is null) stageHwnd = CreateStage(sx, sy, sw, sh, out stage);
            Box to = new(whole.Left, whole.Top, whole.Right, whole.Bottom);
            IntPtr visual = stage.AddMovable(snap, iconBox.Left - sx, iconBox.Top - sy);
            stage.Transform(visual, iconBox.Left - sx, iconBox.Top - sy,
                Math.Max(0.02, iconBox.Width / (double)whole.Width),
                Math.Max(0.02, iconBox.Height / (double)whole.Height));
            stage.Commit();
            Flush();

            Animate(stage, visual, sx, sy, iconBox, to, whole.Width, whole.Height);
        }
        finally
        {
            if (dockExcluded) SetDockExcluded(false);
            if (suppressed && IsWindow(window))
                LiveNative.DwmSetWindowAttribute(window, DWMWA_TRANSITIONS_FORCEDISABLED, ref off, sizeof(int));
            stage?.Dispose();
            if (stageHwnd != IntPtr.Zero) LiveNative.DestroyWindow(stageHwnd);
            snap?.Dispose();
            bg?.Dispose();
        }
    }

    IntPtr CreateStage(int x, int y, int w, int h, out Stage stage)
    {
        IntPtr hwnd = LiveNative.CreateWindow(
            LiveNative.WS_EX_NOREDIRECTIONBITMAP | LiveNative.WS_EX_TRANSPARENT | LiveNative.WS_EX_TOPMOST,
            "TryMe Window Scale", x, y, w, h, IntPtr.Zero, child: false);
        LiveNative.SetWindowDisplayAffinity(hwnd, LiveNative.WDA_EXCLUDEFROMCAPTURE);
        stage = new Stage(hwnd);
        IntPtr insertAfter = _dockHandles.Length > 0 && LiveNative.IsWindowVisible(_dockHandles[0])
            ? _dockHandles[0] : HWND_TOPMOST;
        LiveNative.SetWindowPos(hwnd, insertAfter, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        return hwnd;
    }

    bool SetDockExcluded(bool exclude)
    {
        bool any = false;
        uint flag = exclude ? LiveNative.WDA_EXCLUDEFROMCAPTURE : LiveNative.WDA_NONE;
        foreach (IntPtr h in _dockHandles)
            if (h != IntPtr.Zero && LiveNative.IsWindow(h))
                any |= LiveNative.SetWindowDisplayAffinity(h, flag);
        return any;
    }

    void Animate(Stage stage, IntPtr visual, int sx, int sy, Box from, Box to, int srcW, int srcH)
    {
        var sw = Stopwatch.StartNew();
        while (!_disposed)
        {
            while (LiveNative.PeekMessageW(out LiveNative.MSG m, IntPtr.Zero, 0, 0, 1))
                LiveNative.DispatchMessageW(ref m);
            double t = sw.Elapsed.TotalMilliseconds / DurationMs;
            Box cur = WindowMotionPlan.ScaleFrame(from, to, t);
            stage.Transform(visual, cur.Left - sx, cur.Top - sy,
                Math.Max(0.01, cur.Width / (double)srcW),
                Math.Max(0.01, cur.Height / (double)srcH));
            stage.Commit();
            Flush();
            if (t >= 1.0 || sw.ElapsedMilliseconds > HardCapMs) break;
        }
    }

    static Box FallbackIcon(int x, int y, int w, int h)
    {
        int cx = x + w / 2, bottom = y + h;
        return new Box(cx - 28, bottom - 72, cx + 28, bottom - 16);
    }

    static void Flush()
    {
        if (LiveNative.DwmFlush() != 0) Thread.Sleep(8);
    }
}
