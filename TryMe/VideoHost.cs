using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using static TryMe.LiveNative;

namespace TryMe;

/// <summary>
/// The player process: <c>TryMe.exe --video file</c>. Shows the video behind the desktop icons until
/// its input ends. "hold" and "play" on the input stop and continue it.
/// </summary>
internal static class VideoHost
{
    public const string Switch = "--video", Title = "TryMe Video";
    static readonly AutoResetEvent Wake = new(false);
    static volatile bool _quit, _hold;

    /// <summary>0 = told to end, or the desktop changed and it should be started again; otherwise the error.</summary>
    public static int Run(string video)
    {
        KeepOverlaysOut();
        new Thread(Listen) { IsBackground = true, Name = "Input" }.Start();
        int code = 0;
        var thread = new Thread(() =>
        {
            try { Play(video); }
            catch (Exception e) { code = e.HResult; } // TryMe reads the code and decides
        }) { Name = "Video" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        thread.Join();
        return code;
    }

    /// <summary>
    /// From here on only modules that Microsoft made or tested may come in. The graphics driver is one,
    /// an overlay for games is not: NVIDIA's took this process for a game and put "Press Alt+Z" on the
    /// screen each time the desktop came into view.
    /// </summary>
    static void KeepOverlaysOut()
    {
        const int signature = 8;
        _ = SetErrorMode(1); // else Windows shows a box about the module it refused, and the video waits for a click
        uint only = 1; // signed by Microsoft; Windows itself adds what passed its hardware tests
        _ = SetProcessMitigationPolicy(signature, in only, sizeof(uint));
    }

    static void Listen()
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        while (input.ReadLine() is string word)
        {
            _hold = word == "hold";
            Wake.Set();
        }
        _quit = true;
        Wake.Set();
    }

    static void Play(string video)
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        IntPtr window = BehindIcons.Create(Title, w, h), timer = CreateWaitableTimerExW(IntPtr.Zero, null, 2, 0x1F0003); // high resolution
        IntPtr[] waits = [timer, Wake.SafeWaitHandle.DangerousGetHandle()];
        try
        {
            using var player = new VideoPlayer(video, w, h);
            using var stage = new Stage(window);
            stage.Add(player.SwapChain, 0, 0);
            double at = player.Next(out _), step = 1 / 60.0;
            player.Show();
            stage.Commit();
            SetLayeredWindowAttributes(window, 0, 255, 2);

            var clock = Stopwatch.StartNew();
            double start = -at; // the time on the clock at which the video began
            bool tidy = false;
            while (!_quit && IsWindow(window) && w == GetSystemMetrics(0) && h == GetSystemMetrics(1))
            {
                while (PeekMessageW(out MSG m, IntPtr.Zero, 0, 0, 1)) DispatchMessageW(ref m);
                if (!tidy && clock.Elapsed.TotalSeconds > 3)
                {
                    tidy = true;
                    SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1); // what only the start needed
                }
                if (_hold)
                {
                    Wake.WaitOne(500);
                    start = clock.Elapsed.TotalSeconds - at;
                    continue;
                }
                double next = player.Next(out bool again);
                if (again) start += at + step;
                else step = next - at;
                at = next;
                double wait = start + at - clock.Elapsed.TotalSeconds;
                if (wait < -0.5) start -= wait; // the PC was busy: go on from here instead of hurrying after it
                if (wait > 0)
                {
                    SetWaitableTimer(timer, -(long)(wait * 1e7), 0, IntPtr.Zero, IntPtr.Zero, false);
                    MsgWaitForMultipleObjectsEx(2, waits, 1000, 0, 0);
                }
                player.Show();
            }
        }
        finally
        {
            CloseHandle(timer);
            DestroyWindow(window);
        }
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32.dll")] static extern bool SetProcessMitigationPolicy(int policy, in uint flags, nint size);
}
