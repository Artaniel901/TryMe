using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// macOS-style horizontal GPU slide for virtual desktops (Ctrl+Win+Left/Right) and direct app
/// switching (3-finger touchpad swipe). Keeps the Menu Bar and Dock stationary while the old and
/// new screens slide smoothly past a dark gap at the monitor's native refresh rate via DirectComposition.
/// </summary>
internal sealed unsafe class SpaceSlide : IDisposable
{
    const string DesktopsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    const uint REG_NOTIFY_CHANGE_LAST_SET = 0x00000004;
    const double SlideMs = 260, BounceMs = 190;
    const int SwitchTimeoutMs = 380, RetrySwitchMs = 110, FocusTimeoutMs = 130, SettleMinMs = 28, MaxSlideMs = 550, MaxBounceMs = 400;

    sealed record Request(bool ForApp, int Dir, SpaceMove AppMove, IntPtr AppTarget);

    readonly IntPtr _barHandle;
    readonly IntPtr[] _dockHandles;
    readonly AutoResetEvent _wake = new(false);
    readonly Thread _thread;
    volatile bool _enabled, _disposed;
    int _busy;
    Request? _pending;

    public SpaceSlide(IntPtr barHandle, IntPtr[] dockHandles)
    {
        (_barHandle, _dockHandles) = (barHandle, dockHandles);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Space slide" };
        _thread.Start();
    }

    public bool Enabled { get => _enabled; set => _enabled = value; }

    /// <summary>Virtual desktop switch (Ctrl+Win+Arrow); called on the keyboard hook thread, returns at once.</summary>
    public void Step(int direction)
    {
        if (!_enabled || _disposed || direction == 0) return;
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        Volatile.Write(ref _pending, new Request(false, Math.Sign(direction), SpaceMove.None, IntPtr.Zero));
        _wake.Set();
    }

    /// <summary>Direct app switch (3-finger touchpad swipe): slides straight to the neighbouring open app.</summary>
    public void SlideApp(int direction, IReadOnlyList<IntPtr> windows, IntPtr activeWindow, bool animate)
    {
        if (_disposed || direction == 0) return;
        int dir = Math.Sign(direction);
        var (move, target) = SpaceSlidePlan.ChooseApp(windows, activeWindow, dir);
        if (move == SpaceMove.None) return;
        if (!animate)
        {
            if (move == SpaceMove.Slide && target != IntPtr.Zero) FocusWindow(target);
            return;
        }
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
        Volatile.Write(ref _pending, new Request(true, dir, move, target));
        _wake.Set();
    }

    public void Stop() => _enabled = false;

    public void Dispose()
    {
        _enabled = false;
        _disposed = true;
        _wake.Set();
        _thread.Join(1200);
        _wake.Dispose();
    }

    void Loop()
    {
        while (!_disposed)
        {
            _wake.WaitOne();
            if (_disposed) break;
            Request? req = Interlocked.Exchange(ref _pending, null);
            try
            {
                if (req is { ForApp: true } app) RunSlide(app.Dir, app.AppMove, () => FocusAndWait(app.AppTarget), "app");
                else if (req is { ForApp: false } desk && _enabled) RunDesktop(desk.Dir);
            }
            catch (Exception e)
            {
                Log.Write(e);
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }
    }

    void RunDesktop(int dir)
    {
        var (before, all) = ReadDesktops();
        var (index, count) = SpaceSlidePlan.Locate(before, all);
        SpaceMove move = SpaceSlidePlan.Choose(index, count, dir);
        if (move == SpaceMove.None) return;
        RunSlide(dir, move, () => SwitchAndWait(dir, before!), $"desktop {index}/{count}");
    }

    void RunSlide(int dir, SpaceMove move, Func<bool> performSwitch, string label)
    {
        if (move == SpaceMove.None) return;

        RECT mon = PrimaryMonitor().monitor;
        RECT barRect = default;
        bool barVisible = _barHandle != IntPtr.Zero && LiveNative.IsWindowVisible(_barHandle)
            && GetWindowRect(_barHandle, out barRect) && barRect.Height > 0;
        var (x, y, w, h) = SpaceSlidePlan.StageBounds(mon.Left, mon.Top, mon.Width, mon.Height,
            barVisible ? barRect.Bottom : mon.Top, barVisible);
        if (w < 100 || h < 100) return;

        int gap = SpaceSlidePlan.Gap(PrimaryScale());
        bool dockExcluded = false;
        IntPtr stageHwnd = IntPtr.Zero;
        Stage? stage = null;
        LiveSurface? dark = null, oldFrame = null, newFrame = null;

        try
        {
            // Keep the Dock pinned above the sliding Spaces: hide it only from BitBlt, never from the screen.
            dockExcluded = SetDockExcluded(true);
            if (dockExcluded) { Flush(); Flush(); }

            oldFrame = new LiveSurface(w, h);
            if (!oldFrame.CaptureScreen(x, y)) return;
            oldFrame.Finish(); // release the CPU DIB before allocating anything else

            stageHwnd = LiveNative.CreateWindow(
                LiveNative.WS_EX_NOREDIRECTIONBITMAP | LiveNative.WS_EX_TRANSPARENT | LiveNative.WS_EX_TOPMOST,
                "TryMe Space Slide", x, y, w, h, IntPtr.Zero, child: false);
            // Exclude the stage from capture so BitBlt sees straight through oldFrame to the new desktop behind it.
            LiveNative.SetWindowDisplayAffinity(stageHwnd, LiveNative.WDA_EXCLUDEFROMCAPTURE);

            stage = new Stage(stageHwnd);
            dark = new LiveSurface(1, 1);
            dark.Pixels[0] = 0xFF000000u;
            dark.Present();
            dark.Finish();
            stage.Add(dark, 0, 0, 1, 1, 0, 0, w, h);
            IntPtr oldVisual = stage.AddMovable(oldFrame, 0, 0);
            stage.Commit();

            IntPtr insertAfter = _dockHandles.Length > 0 && LiveNative.IsWindowVisible(_dockHandles[0])
                ? _dockHandles[0] : HWND_TOPMOST;
            LiveNative.SetWindowPos(stageHwnd, insertAfter, x, y, w, h, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            Flush();

            if (move == SpaceMove.Bounce)
            {
                if (dockExcluded) { SetDockExcluded(false); dockExcluded = false; }
                AnimateBounce(stage, oldVisual, w, dir);
                Log.Diag($"space bounce ({label}) dir={dir}");
                return;
            }

            if (!performSwitch())
            {
                Log.Diag($"space slide: switch unchanged ({label}) dir={dir}");
                return;
            }

            // Let DWM finish compositing the newly raised desktop or app window before capturing.
            var settle = Stopwatch.StartNew();
            for (int flushes = 0; !_disposed && (flushes < 3 || settle.ElapsedMilliseconds < SettleMinMs); flushes++)
            {
                Pump();
                Flush();
            }
            if (_disposed) return;

            newFrame = new LiveSurface(w, h);
            if (!newFrame.CaptureScreen(x, y)) return;
            if (dockExcluded) { SetDockExcluded(false); dockExcluded = false; }
            newFrame.Finish();

            IntPtr newVisual = stage.AddMovable(newFrame, dir * (w + gap), 0);
            stage.Commit();

            AnimateSlide(stage, oldVisual, newVisual, w, gap, dir);
            Log.Diag($"space slide ({label}) dir={dir} gap={gap}");
        }
        finally
        {
            if (dockExcluded) SetDockExcluded(false);
            stage?.Dispose();
            if (stageHwnd != IntPtr.Zero) LiveNative.DestroyWindow(stageHwnd);
            newFrame?.Dispose();
            oldFrame?.Dispose();
            dark?.Dispose();
        }
    }

    void AnimateBounce(Stage stage, IntPtr oldVisual, int width, int dir)
    {
        var sw = Stopwatch.StartNew();
        while (!_disposed)
        {
            Pump();
            double t = sw.Elapsed.TotalMilliseconds / BounceMs;
            stage.Move(oldVisual, SpaceSlidePlan.BounceOffset(width, dir, t), 0);
            stage.Commit();
            Flush();
            if (t >= 1.0 || sw.ElapsedMilliseconds > MaxBounceMs) break;
        }
        stage.Move(oldVisual, 0, 0);
        stage.Commit();
        Flush();
    }

    void AnimateSlide(Stage stage, IntPtr oldVisual, IntPtr newVisual, int width, int gap, int dir)
    {
        var sw = Stopwatch.StartNew();
        while (!_disposed)
        {
            Pump();
            double t = sw.Elapsed.TotalMilliseconds / SlideMs;
            var (oldX, newX) = SpaceSlidePlan.SlidePositions(width, gap, dir, t);
            stage.Move(oldVisual, oldX, 0);
            stage.Move(newVisual, newX, 0);
            stage.Commit();
            Flush();
            if (t >= 1.0 || sw.ElapsedMilliseconds > MaxSlideMs) break;
        }
        var (endOld, endNew) = SpaceSlidePlan.SlidePositions(width, gap, dir, 1.0);
        stage.Move(oldVisual, endOld, 0);
        stage.Move(newVisual, endNew, 0);
        stage.Commit();
        Flush();
    }

    /// <summary>Brings the target app window to front behind the frozen Stage and waits briefly for focus.</summary>
    bool FocusAndWait(IntPtr target)
    {
        if (target == IntPtr.Zero || !IsWindow(target)) return false;
        FocusWindow(target);
        var sw = Stopwatch.StartNew();
        while (!_disposed && sw.ElapsedMilliseconds < FocusTimeoutMs)
        {
            Pump();
            if (GetForegroundWindow() == target) return true;
            Flush();
        }
        return GetForegroundWindow() == target || IsWindow(target);
    }

    /// <summary>Triggers Windows' native desktop switch and waits via registry notification for CurrentVirtualDesktop to change.</summary>
    bool SwitchAndWait(int dir, byte[] before)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(DesktopsKey);
        using var changed = new AutoResetEvent(false);
        bool watching = key is not null && ArmRegistryWatch(key, changed);

        KeyHook.SendDesktopSwitch(dir);
        var sw = Stopwatch.StartNew();
        bool retried = false;

        while (!_disposed && sw.ElapsedMilliseconds < SwitchTimeoutMs)
        {
            Pump();
            int remaining = SwitchTimeoutMs - (int)sw.ElapsedMilliseconds;
            if (remaining <= 0) break;

            int slice = !retried && sw.ElapsedMilliseconds < RetrySwitchMs
                ? Math.Min(remaining, RetrySwitchMs - (int)sw.ElapsedMilliseconds)
                : Math.Min(remaining, 30);

            if (watching) changed.WaitOne(slice);
            else Thread.Sleep(Math.Min(slice, 8));

            byte[]? now = ReadCurrent(key);
            if (now is not null && !before.AsSpan().SequenceEqual(now)) return true;

            if (watching && key is not null) watching = ArmRegistryWatch(key, changed);

            if (!retried && sw.ElapsedMilliseconds >= RetrySwitchMs)
            {
                retried = true;
                KeyHook.SendDesktopSwitch(dir);
            }
        }
        return false;
    }

    bool SetDockExcluded(bool exclude)
    {
        bool any = false;
        uint flag = exclude ? LiveNative.WDA_EXCLUDEFROMCAPTURE : LiveNative.WDA_NONE;
        foreach (IntPtr h in _dockHandles)
            if (h != IntPtr.Zero && LiveNative.IsWindow(h) && (!exclude || LiveNative.IsWindowVisible(h)))
                any |= LiveNative.SetWindowDisplayAffinity(h, flag);
        return any;
    }

    static bool ArmRegistryWatch(RegistryKey key, AutoResetEvent signal) =>
        RegNotifyChangeKeyValue(key.Handle.DangerousGetHandle(), false, REG_NOTIFY_CHANGE_LAST_SET,
            signal.SafeWaitHandle.DangerousGetHandle(), true) == 0;

    static (byte[]? Current, byte[]? All) ReadDesktops()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(DesktopsKey);
        return (key?.GetValue("CurrentVirtualDesktop") as byte[], key?.GetValue("VirtualDesktopIDs") as byte[]);
    }

    static byte[]? ReadCurrent(RegistryKey? key)
    {
        if (key is not null) return key.GetValue("CurrentVirtualDesktop") as byte[];
        using RegistryKey? fresh = Registry.CurrentUser.OpenSubKey(DesktopsKey);
        return fresh?.GetValue("CurrentVirtualDesktop") as byte[];
    }

    static double PrimaryScale()
    {
        GetDpiForMonitor(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY), 0, out uint dpi, out _);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }

    static void Flush()
    {
        if (LiveNative.DwmFlush() != 0) Thread.Sleep(8);
    }

    static void Pump()
    {
        while (LiveNative.PeekMessageW(out LiveNative.MSG m, IntPtr.Zero, 0, 0, 1))
            LiveNative.DispatchMessageW(ref m);
    }

    [DllImport("advapi32.dll")]
    static extern int RegNotifyChangeKeyValue(IntPtr hKey, bool watchSubtree, uint notifyFilter, IntPtr hEvent, bool async);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
}
