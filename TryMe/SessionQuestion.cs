using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>
/// Before a session ends Windows asks every program whether it may. WPF closes the program at that
/// question already, so TryMe was gone even when another program said no and the PC stayed on.
/// This says yes in its place; the end itself reaches the Menu Bar as WM_ENDSESSION.
/// </summary>
internal static class SessionQuestion
{
    const uint WM_QUERYENDSESSION = 0x11;

    static readonly WindowProc Answer = (window, message, w, l, _, _) => message == WM_QUERYENDSESSION ? 1 : DefSubclassProc(window, message, w, l);

    /// <summary>Call on the UI thread while WPF's own hidden window is the only one.</summary>
    public static void TakeOver() => EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
    {
        if (Native.ClassName(window).StartsWith("HwndWrapper[", StringComparison.Ordinal)) SetWindowSubclass(window, Answer, 1, 0);
        return true;
    }, 0);

    delegate nint WindowProc(IntPtr window, uint message, nint w, nint l, nuint id, nuint data);
    delegate bool EnumProc(IntPtr window, nint data);
    [DllImport("comctl32.dll")] static extern bool SetWindowSubclass(IntPtr window, WindowProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] static extern nint DefSubclassProc(IntPtr window, uint message, nint w, nint l);
    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, EnumProc proc, nint data);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
