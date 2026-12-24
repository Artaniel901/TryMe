using System.Runtime;
using System.Windows.Threading;

namespace TryMe;

/// <summary>
/// After a menu, panel, overlay or the Settings window closes, or the Dock stops moving, the
/// objects it used are garbage. Once the app has been quiet for a few seconds, collect and compact
/// them and trim the working set, so the memory goes back to Windows instead of waiting in the
/// process. One release per quiet period, never during use.
/// </summary>
internal static class MemoryRelease
{
    static readonly DispatcherTimer Quiet = new() { Interval = TimeSpan.FromSeconds(4) };

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);

    static MemoryRelease() => Quiet.Tick += (_, _) =>
    {
        Quiet.Stop();
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        // Hand the pages TryMe is not using back to Windows. They move to Windows' standby list
        // (reused by other apps when needed) and come back on their own when TryMe draws again.
        SetProcessWorkingSetSize(System.Diagnostics.Process.GetCurrentProcess().Handle, -1, -1);
        Log.Diag($"memory released, managed heap {GC.GetTotalMemory(false) / 1048576.0:0.0} MB");
    };

    /// <summary>Something closed; restarts the quiet period.</summary>
    public static void Soon()
    {
        Quiet.Stop();
        Quiet.Start();
    }
}
