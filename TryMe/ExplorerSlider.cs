using System.ComponentModel;
using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// One scroll bar of Explorer without the solid ground behind its handle. That colour is left out of the bar; a window of our own that
/// nobody sees takes the mouse there. As soon as the pointer is on it, the bar has to get the mouse itself, everywhere: then the bar is
/// whole but hardly there, and our window behind it shows its picture without the ground. Nobody is told when Explorer scrolls, so at
/// all other times only the bar itself can show where its handle is.
/// </summary>
internal sealed class ExplorerSlider(IntPtr bar, IntPtr window, Action<Action> later)
{
    const int GWL_EXSTYLE = -20, WS_EX_LAYERED = 0x80000, Without = 1 /* LWA_COLORKEY */, Hardly = 2 /* LWA_ALPHA */;
    const uint Unseen = 0x01000000; // hardly there, but it takes the mouse
    const int Settled = 1000; // so long after the pointer has left, the handle is thin again
    (int, int) _size;
    volatile uint _ground;
    volatile bool _used;

    public IntPtr Bar => bar;

    /// <summary>The bar is new, or has another size or ground. While it is used, its picture is made in the right size anyway.</summary>
    public void Fit(uint ground)
    {
        if (ground != _ground) _size = default;
        _ground = ground;
        GetClientRect(bar, out RECT r);
        if (_used || _size == (r.Right, r.Bottom) || r.Right <= 0 || r.Bottom <= 0) return;
        _size = (r.Right, r.Bottom);
        Rest();
    }

    void Rest()
    {
        SetWindowLongPtr(bar, GWL_EXSTYLE, GetWindowLongPtr(bar, GWL_EXSTYLE) | WS_EX_LAYERED);
        LiveNative.SetLayeredWindowAttributes(bar, _ground, 255, Without);
        Stand(0 /* HWND_TOP */);
        using var nothing = new GdiPicture(_size.Item1, _size.Item2);
        nothing.Pixels.Fill(Unseen);
        nothing.ShowIn(window);
    }

    void Stand(IntPtr where)
    {
        RECT r = PlaceIn(bar, GetParent(bar));
        SetWindowPos(window, where, r.Left, r.Top, 0, 0, 0x51); // SWP_NOSIZE | NOACTIVATE | SHOWWINDOW
    }

    /// <summary>The mouse reached our window, so the pointer has come to the bar.</summary>
    public void Use()
    {
        if (_used) return;
        _used = true;
        new Thread(Follow, 256 * 1024) { IsBackground = true, Name = "Explorer scroll bar" }.Start();
    }

    /// <summary>Show what the bar shows, picture by picture, until it was left alone for a while.</summary>
    void Follow()
    {
        GdiPicture? picture = null;
        uint[] before = [];
        try
        {
            long left = 0, changed = 0;
            for (bool first = true; IsWindow(bar) && IsWindow(window); first = false)
            {
                long now = Environment.TickCount64;
                GetClientRect(bar, out RECT r);
                if (r.Right <= 0 || r.Bottom <= 0) break;
                if (picture is null || (picture.Width, picture.Height) != (r.Right, r.Bottom))
                {
                    picture?.Dispose();
                    picture = new GdiPicture(r.Right, r.Bottom);
                    before = [];
                }
                IntPtr dc = GetDC(bar);
                BitBlt(picture.Dc, 0, 0, r.Right, r.Bottom, dc, 0, 0, 0x00CC0020 /* SRCCOPY */);
                _ = ReleaseDC(bar, dc);
                if (!picture.Pixels.SequenceEqual(before))
                {
                    before = picture.Pixels.ToArray();
                    ExplorerCorner.WithoutGround(picture.Pixels, _ground);
                    picture.ShowIn(window);
                    changed = now;
                }
                if (first)
                    later(() =>
                    {
                        LiveNative.SetLayeredWindowAttributes(bar, 0, 1, Hardly);
                        Stand(1 /* HWND_BOTTOM */);
                    });
                GetCursorPos(out POINT p);
                GetWindowRect(bar, out RECT place);
                bool pulled = LeftButtonDown();
                if (pulled || p.X >= place.Left && p.X < place.Right && p.Y >= place.Top && p.Y < place.Bottom) left = 0;
                else if (left == 0) left = now;
                else if (now - left > Settled && now - changed > Settled / 4) break;
                if (DwmFlush() != 0 || now - changed > Settled && !pulled) Thread.Sleep(30); // the pointer only rests on it
            }
        }
        catch (Exception e) { Log.Write(e); }
        picture?.Dispose();
        later(() =>
        {
            _used = false;
            _size = default;
            if (IsWindow(bar) && IsWindow(window)) Fit(_ground);
        });
    }

    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr to, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint how);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
}

/// <summary>A picture in memory that Windows can copy to and from: premultiplied BGRA, the top row first.</summary>
internal sealed unsafe class GdiPicture : IDisposable
{
    public readonly int Width, Height;
    public readonly IntPtr Dc;
    readonly IntPtr _bitmap, _before;
    readonly uint* _pixels;

    public GdiPicture(int width, int height)
    {
        (Width, Height) = (width, height);
        var info = new LiveNative.BITMAPINFOHEADER { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        Dc = LiveNative.CreateCompatibleDC(0);
        _bitmap = LiveNative.CreateDIBSection(Dc, ref info, 0, out IntPtr pixels, 0, 0);
        if (_bitmap == 0)
        {
            LiveNative.DeleteDC(Dc);
            throw new Win32Exception($"no picture of {width} x {height}");
        }
        _pixels = (uint*)pixels;
        _before = LiveNative.SelectObject(Dc, _bitmap);
    }

    public Span<uint> Pixels
    {
        get
        {
            GdiFlush(); // what was copied into it may still be on its way
            return new Span<uint>(_pixels, Width * Height);
        }
    }

    /// <summary>A layered window shows it from now on and gets its size.</summary>
    public bool ShowIn(IntPtr window)
    {
        var size = new LiveNative.SIZE { X = Width, Y = Height };
        var start = new LiveNative.SIZE();
        var blend = new LiveNative.BLENDFUNCTION { Alpha = 255, Format = 1 };
        return LiveNative.UpdateLayeredWindow(window, 0, 0, ref size, Dc, ref start, 0, ref blend, 2);
    }

    public void Dispose()
    {
        LiveNative.SelectObject(Dc, _before);
        DeleteObject(_bitmap);
        LiveNative.DeleteDC(Dc);
    }

    [DllImport("gdi32.dll")] static extern bool GdiFlush();
}
