using System.Diagnostics;
using System.Runtime.InteropServices;
using static TryMe.LiveNative;

namespace TryMe;

/// <summary>What the live layers should show. Null = that layer is off.</summary>
/// <param name="Motion">False: everything stands still, the video as its first picture.</param>
/// <param name="Edge">Colour of the edge light, 0xRRGGBB.</param>
/// <param name="Scale">Pixels per device-independent unit.</param>
internal sealed record LiveWish(string? Video, bool Motion, FrontWish? Front, uint? Edge, double Scale)
{
    public static readonly LiveWish Nothing = new(null, true, null, null, 1);
}

/// <summary>
/// The moving layers: a video behind the desktop icons with a shade and the clock in front of it,
/// and a light on the edge of the screen that follows the music. One thread of its own looks after
/// them, so a busy panel never makes them stutter and they never hold up the Menu Bar. It sleeps
/// while nothing changes.
/// </summary>
internal sealed class LiveLayers : IDisposable
{
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    volatile LiveWish _wish = LiveWish.Nothing;
    volatile bool _quit, _fullScreen, _away;

    /// <summary>Told on the live thread when a layer cannot be shown; the layer is then left off.</summary>
    public Action<string>? Failed;

    const double AskAgain = 0.2; // seconds, while Explorer has no desktop yet

    /// <summary>For the tests: whether the video runs and in which process, and how often the edge light was drawn.</summary>
    public volatile bool VideoRuns;
    public volatile int VideoProcess;
    public int EdgeFrames;

    public LiveLayers()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "Live layers" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public LiveWish Wish
    {
        get => _wish;
        set { _wish = value; _wake.Set(); }
    }

    public bool FullScreen
    {
        get => _fullScreen;
        set { if (_fullScreen != value) { _fullScreen = value; _wake.Set(); } }
    }

    public bool Away
    {
        get => _away;
        set { if (_away != value) { _away = value; _wake.Set(); } }
    }

    /// <summary>Explorer started again: look at once whether its desktop still holds the layers.</summary>
    public void Check() => _wake.Set();

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        _thread.Join(2000);
    }

    void Run()
    {
        SaveEnergy();
        for (int failures = 0; !_quit;)
        {
            long since = Environment.TickCount64;
            try { Look(); }
            catch (Exception e)
            {
                // Without this the whole Menu Bar would end with it. Begin again with fresh layers.
                Failed?.Invoke(e.ToString());
                failures = Environment.TickCount64 - since > 60_000 ? 1 : failures + 1;
                if (failures == 4) return; // the user's own wallpaper stays
                Thread.Sleep(1000 * failures);
            }
        }
    }

    void Look()
    {
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003); // high resolution
        IntPtr[] waits = [_wake.SafeWaitHandle.DangerousGetHandle(), timer];
        var clock = Stopwatch.StartNew();
        using var wall = new DesktopVideo(Environment.ProcessPath!) { Failed = text => Failed?.Invoke(text) };
        DeskFront? front = null;
        EdgeLayer? edge = null;
        LiveWish shown = LiveWish.Nothing;
        double look = 0, wallNext = 0, wallLast = 0, frontNext = 0, frontLast = 0, edgeNext = 0, retry = 0;
        const double frame = 1 / 60.0, never = double.MaxValue;
        var around = new Surroundings();
        try
        {
            while (!_quit)
            {
                while (PeekMessageW(out MSG m, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref m);
                double now = clock.Elapsed.TotalSeconds;
                LiveWish wish = _wish;
                if (!ReferenceEquals(wish, shown))
                {
                    if (edge is not null && (wish.Edge is null || !edge.Fits(wish.Scale))) Drop(ref edge);
                    else if (edge is not null) edge.Colour = wish.Edge!.Value;
                    if (front is not null && (wish.Front is null || !front.Fits(wish.Front.Scale))) Drop(ref front); // with another scaling the clock has another size
                    else if (!ReferenceEquals(wish.Front, shown.Front)) front?.Change(wish.Front!);
                    (shown, look, retry, wallNext, frontNext) = (wish, 0, 0, 0, 0);
                }
                if (now >= look)
                {
                    around = LookAround(wish.Scale);
                    (look, wallNext) = (now + (wish.Video is null && !around.ClockCut ? 5 : 0.5), 0); // only a video cares at once whether a window covers it, and a clock that waits to come back
                    if (wish.Video is not null) BehindIcons.Straighten();
                    if (edge is not null && !edge.Fits(wish.Scale)) Drop(ref edge); // the screen has another size
                    if (front is not null && (wish.Front is null || !front.Fits(wish.Front.Scale))) Drop(ref front);
                }
                around = around with { FullScreen = _fullScreen, Away = _away, Still = !wish.Motion };
                if (now >= retry && (front is null && wish.Front is not null || edge is null && wish.Edge is not null))
                {
                    retry = now + AskAgain;
                    try
                    {
                        if (front is null && wish.Front is not null)
                        {
                            front = new DeskFront(wish.Front);
                            StartPicture.SwapDesktop(front.Show);
                            StartLog.Mark("clock on the desktop");
                        }
                        if (edge is null && wish.Edge is not null) edge = new EdgeLayer(wish.Edge.Value, wish.Scale, wish.Motion);
                    }
                    catch (System.ComponentModel.Win32Exception) { } // Explorer is not ready yet
                    catch (Exception e) when (e is COMException or OutOfMemoryException) { Failed?.Invoke(e.Message); }
                }

                if (now >= wallNext)
                {
                    wallNext = wall.Step(now, (float)Math.Min(now - wallLast, 0.05), wish.Video, around);
                    (wallLast, VideoRuns, VideoProcess) = (now, wall.Playing, wall.PlayerId);
                }
                if (front is not null) front.ClockCut = around.ClockCut;
                if (front is { Moving: true } && now >= frontNext)
                {
                    front.Move((float)Math.Min(now - frontLast, 0.05));
                    (frontLast, frontNext) = (now, now + frame);
                }
                edge?.Show(!around.FullScreen && !around.Away);
                int edgePace = edge is null ? 0 : edge.Pace(now, around);
                if (edgePace > 0 && now >= edgeNext)
                {
                    edge!.Draw((float)Math.Min(now - edgeNext + 1.0 / edgePace, 0.25));
                    EdgeFrames++;
                    edgeNext = Math.Max(edgeNext + 1.0 / edgePace, now);
                }

                double due = Math.Min(look, wallNext);
                if (front is { Moving: true }) due = Math.Min(due, frontNext);
                if (front is null && wish.Front is not null || edge is null && wish.Edge is not null) due = Math.Min(due, retry);
                if (edgePace > 0) due = Math.Min(due, edgeNext);
                else if (edge is { Listens: true }) due = Math.Min(due, now + 0.1); // for the first beat
                bool idle = due == never || shown is { Video: null, Front: null, Edge: null } && wallNext == never;
                double wait = due - clock.Elapsed.TotalSeconds;
                if (!idle && wait <= 0) continue;
                if (!idle) SetWaitableTimer(timer, -(long)(wait * 1e7), 0, IntPtr.Zero, IntPtr.Zero, false);
                if (MsgWaitForMultipleObjectsEx(idle ? 1u : 2u, waits, uint.MaxValue, 0x04FF, 4) == 0) look = 0; // something changed
            }
        }
        finally
        {
            Drop(ref edge);
            Drop(ref front);
            CloseHandle(timer);
        }
    }

    static void Drop<T>(ref T? layer) where T : class, IDisposable
    {
        layer?.Dispose();
        layer = null;
    }

    /// <summary>Background pictures belong on the efficient cores at a low clock.</summary>
    static void SaveEnergy()
    {
        var state = new THREAD_POWER_THROTTLING_STATE { Version = 1, ControlMask = 1, StateMask = 1 };
        SetThreadInformation(GetCurrentThread(), 3, ref state, Marshal.SizeOf<THREAD_POWER_THROTTLING_STATE>());
    }

    static Surroundings LookAround(double scale)
    {
        GetSystemPowerStatus(out SYSTEM_POWER_STATUS power);
        var (covered, cut) = DesktopCovered(scale);
        return new Surroundings(false, covered, false, power.AC == 0, power.Saver == 1, ClockCut: cut);
    }

    /// <summary>Whether a maximised or screen-filling window on the main screen hides the desktop, and whether one leaves only a part of the clock.</summary>
    static (bool Covered, bool ClockCut) DesktopCovered(double scale)
    {
        bool covered = false, cut = false;
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1), floor = Native.PrimaryMonitor().work.Bottom, border = (int)(12 * scale);
        Box clock = LiveDesktop.ClockPlace(w, h, scale);
        EnumWindows((window, _) =>
        {
            if (!IsWindowVisible(window) || IsIconic(window)) return true;
            int style = GetWindowLongW(window, -20);
            if ((style & (WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT)) != 0) return true;
            if (window == GetShellWindow()) return true; // the desktop itself
            GetWindowRect(window, out RECT r);
            // Maximised, or as good as: the Menu Bar and the Dock may keep a strip each.
            bool fills = r.Left <= 8 && r.Right >= w - 8 && r.Top < h * 0.12 && r.Bottom > h * 0.86;
            bool cuts = LivePace.CutsClock(new Box(r.Left, r.Top, r.Right, r.Bottom), clock, floor, border);
            if (!fills && !cuts) return true;
            if (DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true; // on another desktop
            (covered, cut) = (covered || fills, cut || cuts);
            return !(covered && cut);
        }, IntPtr.Zero);
        return (covered, cut);
    }

    sealed class EdgeLayer : IDisposable
    {
        const double Hold = 1.2; // keeps moving this long after the last sound, so it fades out
        readonly int _w, _h;
        readonly double _scale;
        readonly IntPtr _host;
        readonly Stage _stage;
        readonly EdgeLight _light;
        readonly AudioLevels _audio = new(Log.Write);
        readonly float[] _levels = new float[AudioLevels.Bands];
        double _last = double.NegativeInfinity, _heard;
        bool _visible, _sound;

        /// <param name="scale">Pixels per device-independent unit.</param>
        public EdgeLayer(uint colour, double scale, bool motion)
        {
            (_w, _h, _scale) = (GetSystemMetrics(0), GetSystemMetrics(1), scale);
            _host = CreateWindow(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOREDIRECTIONBITMAP | WS_EX_TOPMOST, "TryMe Edge", 0, 0, _w, _h, IntPtr.Zero, child: false);
            SetLayeredWindowAttributes(_host, 0, 255, 2);
            _stage = new Stage(_host);
            _light = new EdgeLight(_w / scale, _h / scale, colour, comesUp: motion);
            _light.PutOn(_stage, _w, _h);
            _light.Draw(0, _levels, false);
            _stage.Commit();
        }

        public uint Colour { set => _light.Colour = value; }

        public bool Fits(double scale) => IsWindow(_host) && _w == GetSystemMetrics(0) && _h == GetSystemMetrics(1) && scale == _scale;

        /// <summary>Whether it waits for music now.</summary>
        public bool Listens { get; private set; }

        public void Show(bool visible)
        {
            if (visible == _visible) return;
            _visible = visible;
            if (visible) SetWindowPos(_host, new IntPtr(-1), 0, 0, _w, _h, 0x50);
            else ShowWindow(_host, 0);
        }

        /// <summary>Pictures per second it needs now: while music plays, while it dies away, and while the colour changes.</summary>
        public int Pace(double now, Surroundings around)
        {
            Listens = LivePace.Edge(around, sound: true) > 0;
            if (!Listens)
            {
                _audio.Rest();
                _last = double.NegativeInfinity;
            }
            else if (_audio.Playing()) _last = now;
            _sound = now - _last < Hold;
            if (_sound) _audio.Read((float)Math.Clamp(now - _heard, 0.001, 0.25)).CopyTo(_levels);
            else
            {
                _audio.Rest();
                Array.Clear(_levels);
            }
            _heard = now;
            return _sound || !_light.Settled ? 30 : 0;
        }

        public void Draw(float seconds) => _light.Draw(seconds, _levels, _sound);

        public void Dispose()
        {
            _audio.Dispose();
            _stage.Dispose();
            _light.Dispose();
            DestroyWindow(_host);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte AC, Flag, Percent, Saver; public uint Seconds, Full; }
    [StructLayout(LayoutKind.Sequential)] struct THREAD_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
    delegate bool EnumProc(IntPtr window, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr window, int index);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RECT rect);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] static extern bool SetThreadInformation(IntPtr thread, int kind, ref THREAD_POWER_THROTTLING_STATE state, int size);
}
