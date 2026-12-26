using System.Numerics;
using System.Runtime.InteropServices;
using static TryMe.Com;

namespace TryMe;

/// <summary>
/// A small picture drawn by the CPU that Windows itself enlarges on the graphics card. The pixels
/// live in a hidden ("cloaked") window; <see cref="Stage"/> shows them at any size. This process
/// never opens Direct3D, whose driver alone would commit about 50 MB here.
/// </summary>
internal sealed unsafe class LiveSurface : IDisposable
{
    public int Width { get; }
    public int Height { get; }
    /// <summary>Premultiplied BGRA, top row first.</summary>
    public uint* Pixels { get; private set; }
    public IntPtr Handle { get; }
    IntPtr _dc, _bitmap, _previous;

    /// <param name="seen">The window itself is what the user sees, in front of the others, once the picture is presented.</param>
    public LiveSurface(int width, int height, bool seen = false)
    {
        (Width, Height) = (width, height);
        Handle = LiveNative.CreateWindow(LiveNative.WS_EX_LAYERED | LiveNative.WS_EX_TRANSPARENT | (seen ? LiveNative.WS_EX_TOPMOST : 0), "TryMe Live Pixels", 0, 0, width, height, IntPtr.Zero, child: false);
        int cloak = seen ? 0 : 1;
        LiveNative.DwmSetWindowAttribute(Handle, 13, ref cloak, sizeof(int)); // DWMWA_CLOAK
        IntPtr screen = LiveNative.GetDC(IntPtr.Zero);
        _dc = LiveNative.CreateCompatibleDC(screen);
        var info = new LiveNative.BITMAPINFOHEADER { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        _bitmap = LiveNative.CreateDIBSection(_dc, ref info, 0, out IntPtr bits, IntPtr.Zero, 0);
        _ = LiveNative.ReleaseDC(IntPtr.Zero, screen);
        if (_bitmap == IntPtr.Zero) throw new OutOfMemoryException("CreateDIBSection");
        _previous = LiveNative.SelectObject(_dc, _bitmap);
        Pixels = (uint*)bits;
        LiveNative.ShowWindow(Handle, 4); // SW_SHOWNOACTIVATE
    }

    /// <summary>Hand the finished picture to Windows.</summary>
    public bool Present(bool opaque = false)
    {
        var size = new LiveNative.SIZE { X = Width, Y = Height };
        var zero = new LiveNative.SIZE();
        var blend = new LiveNative.BLENDFUNCTION { Alpha = 255, Format = (byte)(opaque ? 0 : 1) };
        return LiveNative.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, _dc, ref zero, 0, ref blend, 2);
    }

    /// <summary>Copy a rectangle of the screen straight into this surface and hand it to Windows opaque.</summary>
    public bool CaptureScreen(int x, int y)
    {
        if (_dc == IntPtr.Zero) return false;
        IntPtr screen = LiveNative.GetDC(IntPtr.Zero);
        bool copied = screen != IntPtr.Zero && LiveNative.BitBlt(_dc, 0, 0, Width, Height, screen, x, y, LiveNative.SRCCOPY);
        if (screen != IntPtr.Zero) _ = LiveNative.ReleaseDC(IntPtr.Zero, screen);
        return copied && Present(opaque: true);
    }

    /// <summary>Copy a single window into this surface (via PrintWindow) and hand it to Windows opaque.</summary>
    public bool CaptureWindow(IntPtr window)
    {
        if (_dc == IntPtr.Zero || window == IntPtr.Zero) return false;
        return LiveNative.PrintWindow(window, _dc, 2 /* PW_RENDERFULLCONTENT */) && Present(opaque: true);
    }

    /// <summary>This picture stays as it is: Windows keeps its copy, ours can go.</summary>
    public void Finish()
    {
        if (_dc == IntPtr.Zero) return;
        LiveNative.SelectObject(_dc, _previous);
        LiveNative.DeleteObject(_bitmap);
        LiveNative.DeleteDC(_dc);
        _dc = _bitmap = IntPtr.Zero;
        Pixels = null;
    }

    public void Dispose()
    {
        Finish();
        LiveNative.DestroyWindow(Handle);
    }
}

/// <summary>Shows pieces of <see cref="LiveSurface"/>s in a window, each at its own place and size (DirectComposition).</summary>
internal sealed unsafe class Stage : IDisposable
{
    // Slots in the COM method tables. For overloaded setters the object version comes first.
    const int DeviceCommit = 3, DeviceCreateTarget = 6, DeviceCreateVisual = 7, DeviceSurfaceFromHwnd = 11;
    const int TargetSetRoot = 3;
    const int InFront = 0; // AddVisual without a neighbour: 0 puts it before all others, 1 behind them
    const int VisualSetMatrix = 8, VisualSetInterpolation = 11, VisualSetClipRect = 14, VisualSetContent = 15, VisualAdd = 16;

    static readonly Guid DeviceId = new("C37EA93A-E7AA-450D-B16F-9746CB0407F3");
    [DllImport("dcomp.dll")] static extern int DCompositionCreateDevice(IntPtr dxgiDevice, in Guid iid, out IntPtr device);

    IntPtr _device, _target;
    readonly IntPtr _root;
    readonly Dictionary<IntPtr, IntPtr> _contents = new();
    readonly List<IntPtr> _visuals = new();

    public Stage(IntPtr window)
    {
        Marshal.ThrowExceptionForHR(DCompositionCreateDevice(IntPtr.Zero, DeviceId, out _device));
        IntPtr target;
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr*, int>)Slot(_device, DeviceCreateTarget))(_device, window, 1, &target));
        _target = target;
        _root = NewVisual();
        Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Slot(_target, TargetSetRoot))(_target, _root));
    }

    IntPtr NewVisual()
    {
        IntPtr visual;
        Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Slot(_device, DeviceCreateVisual))(_device, &visual));
        _visuals.Add(visual);
        return visual;
    }

    IntPtr Surface(LiveSurface surface)
    {
        if (_contents.TryGetValue(surface.Handle, out IntPtr content)) return content;
        IntPtr made;
        Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr*, int>)Slot(_device, DeviceSurfaceFromHwnd))(_device, surface.Handle, &made));
        _contents[surface.Handle] = made;
        return made;
    }

    /// <summary>
    /// Show the part (sx, sy, sw, sh) of a surface at (x, y, w, h) of the window, in pixels.
    /// The outer half pixel of an enlarged part is left out so neighbours in the surface never bleed in.
    /// </summary>
    public void Add(LiveSurface surface, double sx, double sy, double sw, double sh, double x, double y, double w, double h)
    {
        IntPtr content = Surface(surface);
        // The clip belongs to an outer visual in window pixels, the enlargement to the one inside it.
        IntPtr frame = NewVisual(), picture = NewVisual();
        var clip = new Vector4((float)x, (float)y, (float)(x + w), (float)(y + h));
        Check(((delegate* unmanaged<IntPtr, Vector4*, int>)Slot(frame, VisualSetClipRect))(frame, &clip));
        double kx = w / sw, ky = h / sh;
        var matrix = new Matrix3x2((float)kx, 0, 0, (float)ky, (float)(x - sx * kx), (float)(y - sy * ky));
        Check(((delegate* unmanaged<IntPtr, Matrix3x2*, int>)Slot(picture, VisualSetMatrix))(picture, &matrix));
        Check(((delegate* unmanaged<IntPtr, int, int>)Slot(picture, VisualSetInterpolation))(picture, 1)); // linear
        Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Slot(picture, VisualSetContent))(picture, content));
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Slot(frame, VisualAdd))(frame, picture, 1, IntPtr.Zero));
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Slot(_root, VisualAdd))(_root, frame, InFront, IntPtr.Zero));
    }

    /// <summary>Show a whole surface at (x, y) and return its visual so it can slide or scale smoothly on the GPU.</summary>
    public IntPtr AddMovable(LiveSurface surface, double x, double y)
    {
        IntPtr picture = NewVisual();
        var matrix = Matrix3x2.CreateTranslation((float)x, (float)y);
        Check(((delegate* unmanaged<IntPtr, Matrix3x2*, int>)Slot(picture, VisualSetMatrix))(picture, &matrix));
        Check(((delegate* unmanaged<IntPtr, int, int>)Slot(picture, VisualSetInterpolation))(picture, 1)); // linear
        Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Slot(picture, VisualSetContent))(picture, Surface(surface)));
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Slot(_root, VisualAdd))(_root, picture, InFront, IntPtr.Zero));
        return picture;
    }

    /// <summary>Move a visual returned by <see cref="AddMovable"/> to (x, y) in window pixels.</summary>
    public void Move(IntPtr visual, double x, double y)
    {
        var matrix = Matrix3x2.CreateTranslation((float)x, (float)y);
        Check(((delegate* unmanaged<IntPtr, Matrix3x2*, int>)Slot(visual, VisualSetMatrix))(visual, &matrix));
    }

    /// <summary>Place and scale a visual returned by <see cref="AddMovable"/> in window pixels.</summary>
    public void Transform(IntPtr visual, double x, double y, double sx, double sy)
    {
        var matrix = new Matrix3x2((float)sx, 0, 0, (float)sy, (float)x, (float)y);
        Check(((delegate* unmanaged<IntPtr, Matrix3x2*, int>)Slot(visual, VisualSetMatrix))(visual, &matrix));
    }

    /// <summary>Show a swap chain at (x, y) of the window in its own size.</summary>
    public void Add(IntPtr swapChain, double x, double y)
    {
        IntPtr picture = NewVisual();
        var matrix = Matrix3x2.CreateTranslation((float)x, (float)y);
        Check(((delegate* unmanaged<IntPtr, Matrix3x2*, int>)Slot(picture, VisualSetMatrix))(picture, &matrix));
        Check(((delegate* unmanaged<IntPtr, IntPtr, int>)Slot(picture, VisualSetContent))(picture, swapChain));
        Check(((delegate* unmanaged<IntPtr, IntPtr, int, IntPtr, int>)Slot(_root, VisualAdd))(_root, picture, InFront, IntPtr.Zero));
    }

    public void Commit() => Check(((delegate* unmanaged<IntPtr, int>)Slot(_device, DeviceCommit))(_device));

    public void Dispose()
    {
        foreach (IntPtr made in _visuals.Concat(_contents.Values))
        {
            IntPtr com = made;
            Release(ref com);
        }
        _visuals.Clear();
        _contents.Clear();
        Release(ref _target);
        Release(ref _device);
    }
}

/// <summary>Win32 calls used only by the live layers.</summary>
internal static class LiveNative
{
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOREDIRECTIONBITMAP = 0x200000, WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 8;
    public const uint SRCCOPY = 0x00CC0020, WDA_NONE = 0, WDA_EXCLUDEFROMCAPTURE = 0x11;
    const int WS_POPUP = unchecked((int)0x80000000), WS_CHILD = 0x40000000;

    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Color; }
    [StructLayout(LayoutKind.Sequential)] public struct MSG { public IntPtr Window; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int height, uint flags);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr position, ref SIZE size, IntPtr dc, ref SIZE source, uint key, ref BLENDFUNCTION blend, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowW(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool SetWindowDisplayAffinity(IntPtr h, uint affinity);
    [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out int process);
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] public static extern bool PeekMessageW(out MSG msg, IntPtr h, uint min, uint max, uint remove);
    [DllImport("user32.dll")] public static extern IntPtr DispatchMessageW(ref MSG msg);
    [DllImport("user32.dll")] public static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[] handles, uint milliseconds, uint mask, uint flags);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr CreateWaitableTimerExW(IntPtr security, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")] public static extern bool SetWaitableTimer(IntPtr timer, in long due, int period, IntPtr routine, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);

    /// <summary>A window that never takes focus or clicks and has no taskbar button.</summary>
    public static IntPtr CreateWindow(int ex, string title, int x, int y, int w, int h, IntPtr parent, bool child)
    {
        IntPtr made = CreateWindowExW(ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, "Static", title, child ? WS_CHILD : WS_POPUP, x, y, w, h, parent, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (made == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        return made;
    }
}
