using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The free corner at the top left of one Explorer window, with the round buttons and the three dots. It is a child of that window,
/// so Windows moves it along. That also ties its mouse and keyboard to Explorer's, so it has a thread of its own that never waits.
/// </summary>
internal sealed class ExplorerButtons
{
    const uint WM_DESTROY = 0x02, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_NCHITTEST = 0x84, WM_NCLBUTTONDOWN = 0xA1, WM_SYSCOMMAND = 0x112,
        WM_TIMER = 0x113, WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_CAPTURECHANGED = 0x215, WM_MOUSELEAVE = 0x2A3, Work = 0x8001;
    const int SC_CLOSE = 0xF060, SC_MINIMIZE = 0xF020, SC_MAXIMIZE = 0xF030, SC_RESTORE = 0xF120, HTCLIENT = 1, HTCAPTION = 2, MA_ACTIVATE = 1, MA_NOACTIVATE = 3;
    const int GWL_EXSTYLE = -20, WS_EX_LAYERED = 0x80000;
    const uint InFront = 0x13; // SWP_NOSIZE | NOMOVE | NOACTIVATE
    static readonly IntPtr Arrow = LoadCursorW(0, 32512);

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    static readonly WindowProc Shared = (h, m, w, l) => t_own?.Message(h, m, w, l) ?? DefWindowProcW(h, m, w, l);
    static readonly Lazy<bool> Registered = new(Register, LazyThreadSafetyMode.PublicationOnly); // tried again after it has failed
    [ThreadStatic] static ExplorerButtons? t_own; // every window on such a thread is one of its own

    readonly IntPtr _explorer;
    readonly Action<RECT?> _menu;
    readonly Action _gone;
    readonly ConcurrentQueue<Action> _work = new();
    readonly ManualResetEventSlim _made = new();
    readonly Dictionary<IntPtr, ExplorerSlider> _sliders = new(); // the scroll bars, by our window at each
    readonly Thread _thread;
    IntPtr _window, _cover;
    CornerLook _look = new(1, 1, 1, 0, 0, 0, false, true, false, -1, -1);
    CornerLook? _drawn;
    int _over = -1, _pressed = -1, _wide, _high;
    bool _wasOpen;
    volatile bool _menuOpen;

    /// <param name="menu">The three dots were pressed; told where on the screen they are. Nothing means that an open menu has to go.</param>
    /// <param name="gone">The Explorer window was closed.</param>
    public ExplorerButtons(IntPtr explorer, Action<RECT?> menu, Action gone)
    {
        (_explorer, _menu, _gone) = (explorer, menu, gone);
        _thread = new Thread(Run, 256 * 1024) { IsBackground = true, Name = "Explorer buttons" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _made.Wait();
    }

    /// <summary>The window of the corner; zero if Windows would not make it.</summary>
    public IntPtr Window => _window;

    /// <summary>An unseen window in front of the whole Explorer window, for a picture of it. The pointer goes through it.</summary>
    public IntPtr Cover => _cover;

    static bool Register()
    {
        var c = new WNDCLASSEX { Size = Marshal.SizeOf<WNDCLASSEX>(), Style = 8 /* double clicks */, Proc = Marshal.GetFunctionPointerForDelegate(Shared), Cursor = Arrow, Name = "TryMe.Explorer" };
        const int AlreadyThere = 1410; // two windows at once
        return RegisterClassExW(ref c) != 0 || Marshal.GetLastWin32Error() == AlreadyThere ? true : throw new Win32Exception();
    }

    static IntPtr Child(IntPtr parent, string name)
    {
        const int WS_EX_NOPARENTNOTIFY = 4, WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000;
        return CreateWindowExW(WS_EX_LAYERED | WS_EX_NOPARENTNOTIFY, "TryMe.Explorer", name, WS_CHILD | WS_CLIPSIBLINGS, 0, 0, 1, 1, parent, 0, 0, 0);
    }

    void Run()
    {
        t_own = this;
        try
        {
            _ = Registered.Value;
            _window = Child(_explorer, Say.It("Window buttons", "Tombol jendela"));
            if (_window == 0) Log.Write(new Win32Exception());
            const int Unseen = WS_EX_LAYERED | LiveNative.WS_EX_TRANSPARENT | LiveNative.WS_EX_TOOLWINDOW | LiveNative.WS_EX_NOACTIVATE, WS_POPUP = unchecked((int)0x80000000);
            _cover = CreateWindowExW(Unseen, "TryMe.Explorer", "", WS_POPUP, 0, 0, 1, 1, _explorer, 0, 0, 0);
        }
        catch (Exception e) { Log.Write(e); }
        finally { _made.Set(); }
        if (_window == 0) return;
        while (GetMessageW(out LiveNative.MSG m, 0, 0, 0) > 0) LiveNative.DispatchMessageW(ref m);
    }

    // ---- told by the window's keeper, done on the own thread ---------------------------------------

    void Do(Action action)
    {
        if (_window == 0) return;
        _work.Enqueue(action);
        PostMessage(_window, Work, 0, 0);
    }

    /// <summary>Stand in the free corner, below the gap at the top, by which the window is made higher.</summary>
    public void Place(ExplorerPlan plan, double scale) => Do(() =>
    {
        int gap = plan.Gap, height = plan.CornerHeight - gap;
        _look = _look with { Width = plan.CornerWidth, Height = height, Scale = scale, Middle = plan.Middle - gap, BandTop = plan.BandTop - gap, BandBottom = plan.BandBottom - gap, Dots = plan.Dots };
        RECT now = PlaceIn(_window, _explorer);
        if ((now.Left, now.Top) != (0, gap) || GetWindow(_explorer, 5 /* the uppermost child */) != _window) SetWindowPos(_window, 0, 0, gap, 0, 0, 0x11 /* NOSIZE, NOACTIVATE */);
        Renew();
        if (!IsWindowVisible(_window)) ShowWindow(_window, 8 /* SW_SHOWNA */);
    });

    /// <summary>With F11 the window has nothing at the top.</summary>
    public void Hide() => Do(() => ShowWindow(_window, 0));

    /// <summary>Explorer has put something over the corner.</summary>
    public void Raise() => Do(() => SetWindowPos(_window, 0, 0, 0, 0, 0, InFront));

    /// <summary>Whether the Explorer window is the one in front.</summary>
    public void Front(bool front) => Do(() => { _look = _look with { Active = front }; Renew(); });

    /// <summary>As long as the menu is open, the three dots stay lit and the window keeps its colours.</summary>
    public bool MenuOpen
    {
        get => _menuOpen;
        set => Do(() => { _menuOpen = value; Renew(); });
    }

    /// <param name="milliseconds">So long is waited until nothing of it is at work any more.</param>
    public void Close(int milliseconds)
    {
        Do(() =>
        {
            foreach (IntPtr window in _sliders.Keys) DestroyWindow(window);
            DestroyWindow(_cover);
            DestroyWindow(_window);
        });
        _thread.Join(milliseconds);
    }

    /// <summary>A scroll bar without the solid ground behind its handle.</summary>
    /// <param name="ground">The colour of that ground.</param>
    public void Bar(IntPtr bar, uint ground) => Do(() =>
    {
        ExplorerSlider? slider = null;
        foreach (var (window, one) in _sliders.ToArray())
            if (one.Bar == bar) slider = one;
            else if (!IsWindow(one.Bar))
            {
                DestroyWindow(window);
                _sliders.Remove(window);
            }
        if (slider is null && IsWindow(bar))
        {
            IntPtr window = Child(GetParent(bar), "");
            if (window != 0) _sliders[window] = slider = new ExplorerSlider(bar, window, Do);
        }
        slider?.Fit(ground);
    });

    // ---- drawing -----------------------------------------------------------------------------------

    /// <summary>Look where the pointer really is: the window can also come and go under a pointer that rests.</summary>
    void Renew()
    {
        if (_pressed < 0) _over = GetCursorPos(out POINT p) && WindowFromPoint(p) == _window && GetWindowRect(_window, out RECT r) ? ExplorerCorner.At(_look, p.X - r.Left, p.Y - r.Top) : -1;
        Paint();
    }

    void Paint()
    {
        CornerLook now = _look with { Full = IsZoomed(_explorer), Active = _look.Active || _menuOpen, Over = _over, Pressed = _pressed };
        if (_menuOpen && _over is < 0 or > 2) now = now with { Over = 3, Pressed = 3 };
        if (now == _drawn) return;
        // Whenever its size changes, such a window is empty for one picture on the screen. So it is larger than the corner and hardly ever grows. What is left over is nothing, and the mouse goes through it.
        (_wide, _high) = (Math.Max(_wide, (now.Width + 255) / 256 * 256), Math.Max(_high, (now.Height + 255) / 256 * 256));
        using var picture = new GdiPicture(_wide, _high);
        uint[] corner = ExplorerCorner.Draw(now);
        Span<uint> pixels = picture.Pixels;
        for (int y = 0; y < now.Height; y++) corner.AsSpan(y * now.Width, now.Width).CopyTo(pixels[(y * _wide)..]);
        if (picture.ShowIn(_window)) _drawn = now;
    }

    // ---- the mouse ---------------------------------------------------------------------------------

    int At(IntPtr place) => ExplorerCorner.At(_look, (short)(place.ToInt64() & 0xFFFF), (short)(place.ToInt64() >> 16 & 0xFFFF));

    IntPtr? Message(IntPtr window, uint message, IntPtr w, IntPtr l)
    {
        try
        {
            if (window == _window) return Corner(message, w, l);
            if (message == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
            if (message == WM_MOUSEMOVE && _sliders.TryGetValue(window, out ExplorerSlider? slider)) slider.Use();
            return null;
        }
        catch (Exception e) { Log.Write(e); return null; }
    }

    IntPtr? Corner(uint message, IntPtr w, IntPtr l)
    {
        switch (message)
        {
            case Work:
                while (_work.TryDequeue(out Action? action)) action();
                return 0;
            case WM_NCHITTEST: return HTCLIENT;
            case WM_SETCURSOR: SetCursor(Arrow); return 1;
            case WM_MOUSEACTIVATE:
                // The round buttons also work on a window behind others without bringing it forward; everything else brings it.
                _wasOpen = _menuOpen; // it closes as soon as the window comes to the front
                GetCursorPos(out POINT p);
                GetWindowRect(_window, out RECT mine);
                return ExplorerCorner.At(_look, p.X - mine.Left, p.Y - mine.Top) is >= 0 and < 3 ? MA_NOACTIVATE : MA_ACTIVATE;
            case WM_TIMER when w == 7:
                KillTimer(_window, 7);
                if (_over == 2 && _pressed < 0 && GetWindowRect(_window, out RECT gr))
                {
                    var (gx, gy) = ExplorerCorner.Centre(_look, 2);
                    int gh = (int)Math.Round(10 * _look.Scale), rx = gr.Left + (int)gx, ry = gr.Top + (int)gy;
                    TilePopover.GreenHovered?.Invoke(_explorer, new RECT { Left = rx - gh, Top = ry - gh, Right = rx + gh, Bottom = ry + gh });
                }
                return 0;
            case WM_MOUSEMOVE:
                var leave = new TRACKMOUSEEVENT { Size = Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 2, Window = _window };
                TrackMouseEvent(ref leave);
                int prevOver = _over;
                _over = At(l);
                if (_over != prevOver)
                {
                    KillTimer(_window, 7);
                    if (_over == 2 && _pressed < 0) SetTimer(_window, 7, 420, 0);
                }
                Paint();
                return 0;
            case WM_MOUSELEAVE:
                KillTimer(_window, 7);
                _over = -1;
                Paint();
                return 0;
            case WM_LBUTTONDBLCLK when At(l) < 0:
                Command(IsZoomed(_explorer) ? SC_RESTORE : SC_MAXIMIZE);
                return 0;
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                KillTimer(_window, 7);
                _pressed = At(l);
                bool open = _menuOpen || _wasOpen;
                _wasOpen = false;
                if (open) _menu(null);
                if (_pressed == 3)
                {
                    _pressed = -1;
                    if (open) return 0; // the second press only closes it
                    _menuOpen = true;
                    Paint();
                    _menu(Dots());
                    return 0;
                }
                if (_pressed < 0)
                {
                    // The window is pulled by its glass, as if its title row had been taken there.
                    GetCursorPos(out POINT hold);
                    ReleaseCapture();
                    PostMessage(_explorer, WM_NCLBUTTONDOWN, HTCAPTION, hold.Y << 16 | hold.X & 0xFFFF);
                    return 0;
                }
                SetCapture(_window);
                Paint();
                return 0;
            case WM_LBUTTONUP:
                int released = _pressed == At(l) ? _pressed : -1;
                _pressed = -1;
                ReleaseCapture();
                Paint();
                Choose(released);
                return 0;
            case WM_CAPTURECHANGED:
                _pressed = -1;
                Paint();
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                _gone();
                return 0;
        }
        return null;
    }

    void Choose(int button)
    {
        if (button == 0)
        {
            GlassWindow.Leaving(_explorer);
            Command(SC_CLOSE);
        }
        else if (button == 1)
        {
            if (WindowScale.OnMinimize?.Invoke(_explorer, () => Command(SC_MINIMIZE)) != true) Command(SC_MINIMIZE);
        }
        else if (button == 2) Command(IsZoomed(_explorer) ? SC_RESTORE : SC_MAXIMIZE);
    }

    /// <summary>The place of the three dots on the screen.</summary>
    RECT Dots()
    {
        GetWindowRect(_window, out RECT corner);
        var (x, y) = ExplorerCorner.Centre(_look, 3);
        int half = (int)Math.Round(16 * _look.Scale), left = corner.Left + (int)x - half, top = corner.Top + (int)y - half;
        return new RECT { Left = left, Top = top, Right = left + 2 * half, Bottom = top + 2 * half };
    }

    void Command(int what) => PostMessage(_explorer, WM_SYSCOMMAND, what, 0);

    // ---- Windows -----------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] struct TRACKMOUSEEVENT { public int Size, Flags; public IntPtr Window; public int Time; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WNDCLASSEX { public int Size, Style; public IntPtr Proc; public int ClassExtra, WindowExtra; public IntPtr Instance, Icon, Cursor, Ground; public string? Menu; public string Name; public IntPtr Small; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern ushort RegisterClassExW(ref WNDCLASSEX c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr DefWindowProcW(IntPtr window, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern int GetMessageW(out LiveNative.MSG m, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT t);
    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr LoadCursorW(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT place);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr routine);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, IntPtr id);
}
