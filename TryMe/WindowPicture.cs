using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>A live picture of another window. Windows draws it (a DWM thumbnail), also while that window is minimized.</summary>
internal sealed class WindowPicture : IDisposable
{
    const uint RectDestination = 1, OpacityGiven = 4, VisibleGiven = 8, ClientAreaGiven = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    struct Properties
    {
        public uint Flags;
        public RECT Destination, Source;
        public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible, ClientAreaOnly;
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int Width, Height; }

    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dest, IntPtr src, out IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumb);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumb, ref Properties props);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr thumb, out SIZE size);

    readonly IntPtr _thumb;
    WindowPicture(IntPtr thumb) => _thumb = thumb;

    /// <summary>Null when Windows has no picture of that window.</summary>
    /// <param name="shownIn">A top-level window of this app; the picture lies on top of what it draws.</param>
    public static WindowPicture? Of(IntPtr window, IntPtr shownIn) =>
        DwmRegisterThumbnail(shownIn, window, out IntPtr thumb) == 0 ? new WindowPicture(thumb) : null;

    /// <summary>The window as it is seen, in pixels.</summary>
    public (int Width, int Height) Size => DwmQueryThumbnailSourceSize(_thumb, out SIZE size) == 0 ? (size.Width, size.Height) : (0, 0);

    /// <summary>Fill this rectangle of the window it is shown in, in pixels.</summary>
    public void Show(RECT place)
    {
        var props = new Properties { Flags = RectDestination | OpacityGiven | VisibleGiven | ClientAreaGiven, Destination = place, Opacity = 255, Visible = true };
        _ = DwmUpdateThumbnailProperties(_thumb, ref props);
    }

    public void Dispose() => _ = DwmUnregisterThumbnail(_thumb);
}
