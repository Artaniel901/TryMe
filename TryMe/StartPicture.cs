using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The picture of the Menu Bar, the Dock and the clock for the next sign-in, and the change from it
/// to the real ones. After a new start of the PC Windows checks each file of a program before it may
/// run; for TryMe, which loads 165, that took ten seconds (measured 22 Dec 2026). TryMeStart.exe
/// (Starter\Start.cpp) is one small file: it shows this picture at once, with the time and the
/// numbers of that moment, and opens TryMe behind it.
/// </summary>
internal static class StartPicture
{
    /// <summary>What carries a date is drawn for so many days ahead. After a longer pause the picture leaves the date out.</summary>
    const int DaysAhead = 10;

    public static IEnumerable<DateTime> Days => Enumerable.Range(0, DaysAhead).Select(i => DateTime.Today.AddDays(i));

    /// <summary>How many places within a pixel a text can begin at. The starter knows the same number.</summary>
    public const int Eighths = 8;

    public static int Number(DateTime day) => day.Year * 10000 + day.Month * 100 + day.Day;

    // ---- drawing it ---------------------------------------------------------

    /// <summary>Everything as it stands after the next sign-in: the next video, nothing running, no panel open.</summary>
    /// <returns>The rest of the work, which may be done on any thread: the clock takes a quarter of a second.</returns>
    public static Func<byte[]> Make(Settings settings, MenuBarWindow bar, DockWindow dock)
    {
        double scale = VisualTreeHelper.GetDpi(bar).DpiScaleX;
        RECT screen = PrimaryMonitor().monitor;
        Scene scene = Theme.Scene;
        var to = new StartSheet();
        to.Add(screen.Width, screen.Height, settings.HideTaskbar ? 1 : 0);
        Theme.Through(settings, LiveDesktop.NextVideo(settings), () =>
        {
            scene = Theme.Scene;
            bar.Rest(to, scale);
            dock.Rest(to);
        });
        return () =>
        {
            LiveDesktop.Rest(to, scene, scale);
            return to.Finish();
        };
    }

    static readonly object Gate = new();

    /// <summary>Keeps it for the next time. While the PC goes off there is no later; otherwise the long part is done beside the work for the screen.</summary>
    public static Task Save(Settings settings, MenuBarWindow bar, DockWindow dock, bool goingOff = false)
    {
        var done = new TaskCompletionSource();
        try
        {
            Func<byte[]> rest = Make(settings, bar, dock);
            if (goingOff)
            {
                Write(rest);
                return Task.CompletedTask;
            }
            new Thread(() =>
            {
                Write(rest);
                Dispatcher.CurrentDispatcher.InvokeShutdown(); // WPF gave this thread one of its own for the drawing
                done.SetResult();
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "start picture" }.Start();
            return done.Task;
        }
        catch (Exception e) { Log.Write(e); } // then the picture of before stays
        return Task.CompletedTask;
    }

    /// <summary>
    /// Into the registry, which is there with the sign-in. Files may be held back until the security
    /// service of Windows is ready: six seconds after the sign-in on 22 Dec 2026.
    /// </summary>
    static void Write(Func<byte[]> make)
    {
        try
        {
            lock (Gate)
            {
                using RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\TryMe");
                key.SetValue("Start picture", StartSheet.Pack(make()), RegistryValueKind.Binary);
            }
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>A part of the visual, given in pixels, without the empty space round what is drawn there.</summary>
    public static Cut Draw(Visual visual, Int32Rect part, double scale) =>
        Cut.From(Pixels(visual, part, scale), part.Width).Moved(part.X, part.Y);

    public static uint[] Pixels(Visual visual, Int32Rect part, double scale)
    {
        var frame = new ContainerVisual { Offset = new Vector(-part.X / scale, -part.Y / scale), Children = { visual } };
        var bitmap = new RenderTargetBitmap(part.Width, part.Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        frame.Children.Clear();
        var pixels = new uint[part.Width * part.Height];
        bitmap.CopyPixels(pixels, part.Width * 4, 0);
        return pixels;
    }

    // ---- the change to the real windows -------------------------------------

    const uint RealWindows = WM_APP + 1, RealDesktop = WM_APP + 2; // as in Start.cpp

    /// <summary>In place of Y: the click was in the Dock, and X is the number of the item in the picture.</summary>
    public const int InDock = 0xFFFF;

    static IntPtr[] _waiting = [];

    static IntPtr Standing => FindWindow("TryMe Start", null);

    /// <summary>While the picture stands, the real windows stay out of sight until they are drawn.</summary>
    public static void Wait(params IntPtr[] windows)
    {
        if (Standing == IntPtr.Zero) return;
        _waiting = windows;
        Cloak(1);
    }

    /// <summary>The real windows take the place of the picture between two frames of the screen.</summary>
    /// <param name="hideTaskbar">The user's choice of now. The picture may be older; then the starter gives the taskbar back.</param>
    /// <returns>Where the user meanwhile clicked on something that only TryMe opens: pixels, or <see cref="InDock"/>.</returns>
    public static async Task<POINT?> Swap(bool hideTaskbar)
    {
        if (_waiting.Length == 0) return null;
        // WPF draws on a thread of its own and begins a frame only when the one before is on the screen.
        // Without a screen there are no frames; then the time counts.
        await Task.WhenAny(Frames(4), Task.Delay(3000));
        DwmFlush();
        Cloak(0);
        _waiting = [];
        if (SendMessageTimeout(Standing, RealWindows, hideTaskbar ? 1 : 0, IntPtr.Zero, 2, 500, out IntPtr click) == IntPtr.Zero || click == IntPtr.Zero) return null;
        return new POINT { X = (int)(click.ToInt64() & 0xFFFF), Y = (int)(click.ToInt64() >> 16 & 0xFFFF) };
    }

    static async Task Frames(int count)
    {
        var done = new TaskCompletionSource();
        void Next(object? sender, EventArgs e)
        {
            if (count-- == 0) done.TrySetResult();
        }
        CompositionTarget.Rendering += Next;
        await done.Task;
        CompositionTarget.Rendering -= Next;
    }

    /// <summary>The same for the shade and the clock on the desktop. From any thread.</summary>
    public static void SwapDesktop(Action show)
    {
        IntPtr picture = Standing;
        if (picture != IntPtr.Zero)
        {
            DwmFlush();
            DwmFlush(); // by now Windows has what was drawn
        }
        show();
        if (picture != IntPtr.Zero) SendMessageTimeout(picture, RealDesktop, IntPtr.Zero, IntPtr.Zero, 2, 500, out _);
    }

    static void Cloak(int on)
    {
        foreach (IntPtr window in _waiting) LiveNative.DwmSetWindowAttribute(window, 13, ref on, sizeof(int));
    }

    /// <summary>Waits for the next frame of the screen. What is changed right after it is seen in one and the same frame.</summary>
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}
