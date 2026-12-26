using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>What was found out about the title row of a window, all of it on the screen.</summary>
/// <param name="Window">The whole window, with the edges that do not show.</param>
/// <param name="Shown">The part of it that shows.</param>
/// <param name="Front">Whether the window was in front of all others. Behind them many have another title row.</param>
/// <param name="Light">Whether the title row was a light one. Nothing means that it could not be seen.</param>
internal sealed record TitleRow(TitleButtons Buttons, RECT Window, RECT Shown, double Scale, bool Full, bool Front, bool? Light);

/// <summary>
/// The round buttons over those of one window of another program. Nothing in that window is changed and nothing is loaded into the
/// program: two small windows stand above it. The first covers its signs with live pictures of the ground beside them, the second has
/// the round buttons. As both belong to the window, Windows keeps them right above it and below everything else. That also ties the
/// mouse of their thread to the program's, so each window has a thread of its own that never waits for the program.
/// </summary>
internal sealed class ButtonCover
{
    const uint WM_DESTROY = 0x02, WM_ACTIVATE = 0x06, WM_SETCURSOR = 0x20, WM_MOUSEACTIVATE = 0x21, WM_WINDOWPOSCHANGED = 0x47, WM_NCHITTEST = 0x84, WM_TIMER = 0x113,
        WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_LBUTTONDBLCLK = 0x203, WM_CAPTURECHANGED = 0x215, WM_MOUSELEAVE = 0x2A3, Work = 0x8001;
    const uint PullStart = 0x0A, PullEnd = 0x0B, Destroyed = 0x8001, Shown = 0x8002, Hidden = 0x8003, Changed = 0x800A, Moved = 0x800B;
    const int HTCLIENT = 1, HTCAPTION = 2, HTTRANSPARENT = -1, HTERROR = -2, SC_MOVE = 0xF010, WS_DISABLED = 0x08000000;
    const int Zoom = 270; // so long Windows zooms a window, in milliseconds
    const int OneStep = 3000, Leaving = 30_000; // so long it does not, after a click on a button of TryMe; one that is to be closed may ask something first
    const int Asks = 1500; // so long after that it is taken to do so if it is still there

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr w, IntPtr l);
    static readonly WindowProc Shared = (h, m, w, l) => t_own?.Message(h, m, w, l) ?? DefWindowProcW(h, m, w, l);
    static readonly IntPtr Arrow = LoadCursorW(0, 32512);
    static readonly Lazy<bool> Registered = new(Register, LazyThreadSafetyMode.PublicationOnly); // tried again after it has failed
    [ThreadStatic] static ButtonCover? t_own;

    /// <summary>All of ours is there; or nobody sees them, but their place still takes the mouse; or nothing is there.</summary>
    enum Here { All, Shield, Nothing }

    readonly IntPtr _window;
    readonly uint _process, _of;
    readonly AppButtons _all;
    readonly WinEventProc _heard;
    readonly ConcurrentQueue<Action> _work = new();
    readonly Thread _thread;
    readonly TitleRow?[] _rows = new TitleRow?[2]; // in a window and in the whole screen, as they were last
    readonly bool[] _none = new bool[2]; // it was looked at like this and had none
    readonly IntPtr[] _pictures = new IntPtr[RoundPlan.Most];
    readonly bool _store; // the frame that Windows puts around a program from the Store
    readonly bool?[] _light = new bool?[2]; // whether the title row is a light one, behind other windows and in front of them; unknown until it was seen
    readonly bool[] _sure = new bool[2]; // and whether that still counts
    volatile IntPtr _discs;
    IntPtr _patch, _guard;
    (int X, int Y) _patchAt, _discsAt; // from the upper right corner of the window
    TitleRow? _row; // the one that is covered now
    int _pieces; // so many pictures are seen
    CornerLook _look;
    CornerLook? _drawn;
    Here _here;
    RECT _last;
    Stand _stand;
    int _over = -1, _pressed = -1;
    POINT _hold; // where the title row beside the buttons was pressed
    bool _held, _hidden, _hangs, _zooming, _shuffled, _moves;
    bool _inside; // the pointer is
    long _jumped; // when the window was last at another place all at once
    long _step; // until then it gets there without a zoom
    long _sunk; // when it was minimised to be closed
    volatile bool _active, _pulled;
    volatile bool _told; // the program has to move its window with the mouse and has not begun yet

    /// <param name="process">Only what this process tells of its windows is listened to.</param>
    /// <param name="thread">Only this thread of it, or 0 for all.</param>
    public ButtonCover(IntPtr window, uint process, uint thread, TitleRow row, AppButtons all)
    {
        (_window, _process, _of, _all, _heard, _store) = (window, process, thread, all, Heard, ClassName(window) == "ApplicationFrameWindow");
        _thread = new Thread(() => Run(row), 256 * 1024) { IsBackground = true, Name = "Round buttons", Priority = ThreadPriority.Highest };
        _thread.SetApartmentState(ApartmentState.STA);
    }

    public void Start() => _thread.Start();

    static bool Register()
    {
        var c = new WNDCLASSEX { Size = Marshal.SizeOf<WNDCLASSEX>(), Style = 8 /* double clicks */, Proc = Marshal.GetFunctionPointerForDelegate(Shared), Cursor = Arrow, Name = "TryMe.Buttons" };
        const int AlreadyThere = 1410; // two windows at once
        return RegisterClassExW(ref c) != 0 || Marshal.GetLastWin32Error() == AlreadyThere ? true : throw new Win32Exception();
    }

    /// <summary>
    /// While a dialog locks a window, Windows gives a click into that window to the first window of its own that is not locked. So ours
    /// are locked too then (<see cref="Renew"/>), or the dialog would stay behind and nobody would get the keys.
    /// </summary>
    static IntPtr Popup(int ex, int style, string name, IntPtr owner)
    {
        IntPtr made = CreateWindowExW(ex | LiveNative.WS_EX_TOOLWINDOW | LiveNative.WS_EX_NOACTIVATE, "TryMe.Buttons", name, WS_POPUP | style, 0, 0, 1, 1, owner, 0, 0, 0);
        return made != 0 ? made : throw new Win32Exception();
    }

    void Run(TitleRow row)
    {
        t_own = this;
        var hooks = new List<IntPtr>();
        try
        {
            _ = Registered.Value;
            _patch = Popup(LiveNative.WS_EX_NOREDIRECTIONBITMAP /* beside the live pictures there is nothing in it, not even black */, WS_DISABLED, "", _window);
            _discs = Popup(LiveNative.WS_EX_LAYERED, WS_DISABLED, Say.It("Window buttons", "Tombol jendela"), _patch);
            foreach (IntPtr window in new[] { _patch, _discs }) Attribute(window, 3 /* it does not zoom itself */, 1);
            Be(Here.Nothing);
            foreach (ref IntPtr picture in _pictures.AsSpan())
                if (DwmRegisterThumbnail(_patch, _window, out picture) is not 0 and var refused) throw new Win32Exception(refused);
            void Listen(uint from, uint to) => hooks.Add(SetWinEventHook(from, to, 0, _heard, _process, _of, WINEVENT_OUTOFCONTEXT)); // 0 if it is refused
            Listen(PullStart, PullEnd);
            Listen(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
            Listen(Destroyed, Hidden);
            Listen(Changed, Moved);
            _hidden = !IsWindowVisible(_window); // before now, nobody would have told
            GetWindowRect(_window, out _last);
            _stand = StandNow(_last);
            Order();
            Found(row);
            while (_work.TryDequeue(out Action? early)) early();
            // Windows lets nobody listen to a program that is just ending, though its window is there for a moment longer.
            if (hooks.Contains(0) || !IsWindow(_window)) PostQuitMessage(0);
        }
        catch (Exception e)
        {
            Log.Write(e);
            PostQuitMessage(0);
        }
        while (GetMessageW(out LiveNative.MSG m, 0, 0, 0) > 0) LiveNative.DispatchMessageW(ref m);
        foreach (IntPtr hook in hooks) UnhookWinEvent(hook);
        foreach (IntPtr picture in _pictures) if (picture != 0) DwmUnregisterThumbnail(picture);
        if (Volatile.Read(ref _step) != 0) Attribute(_window, 3, 0);
        if (_guard != 0) DestroyWindow(_guard);
        DestroyWindow(_discs);
        DestroyWindow(_patch);
        _all.Gone(_window, this);
    }

    // ---- told by the keeper of all of them, done on the own thread -----------------------------------

    void Do(Action action)
    {
        _work.Enqueue(action);
        if (_discs != 0) PostMessage(_discs, Work, 0, 0);
    }

    /// <summary>Whether they look like those of the window in front.</summary>
    public bool Active => _active;

    /// <summary>The buttons of the program that are covered.</summary>
    public TitleButtons? Buttons => _row?.Buttons;

    /// <summary>Whether its title row has yet to be seen as it is now.</summary>
    public bool Unseen => !_sure[_active ? 1 : 0];

    /// <summary>Another window is in front now.</summary>
    public void Front() => Do(Renew);

    /// <summary>Its title row may not have been in its last colour when it was seen.</summary>
    public void Doubt() => Do(() => Array.Clear(_sure));

    /// <summary>Windows has other colours.</summary>
    public void Recolour() => Do(() =>
    {
        Array.Clear(_light);
        Array.Clear(_sure);
        Renew();
    });

    /// <summary>Some program hangs.</summary>
    public void Hung() => Do(() => { if (Hangs()) Be(Here.Nothing); });

    /// <summary>What its title row looks like now, or nothing if it has no buttons any more.</summary>
    public void Take(TitleRow? row) => Do(() => Found(row));

    public void Close()
    {
        if (Volatile.Read(ref _step) != 0) Attribute(_window, 3, 0); // while the program hangs, TryMe may end before the thread here does
        Do(() =>
        {
            Be(Here.Nothing); // while the program hangs, Windows does not let go of them at once
            DestroyWindow(_discs);
        });
    }

    public void Wait(int milliseconds) => _thread.Join(milliseconds);

    /// <summary>
    /// TryMe itself is about to change the window, or to close it. While Windows zooms a window it shows only the window's own
    /// picture, and with it the signs of the program. So this time it is where it goes in one step, and ours with it.
    /// </summary>
    public void InOneStep(bool closes)
    {
        long now = Environment.TickCount64, until = Math.Max(Volatile.Read(ref _step), now + (closes ? Leaving : OneStep));
        Volatile.Write(ref _step, until);
        Attribute(_window, 3 /* DWMWA_TRANSITIONS_FORCEDISABLED */, 1);
        Do(() => SetTimer(_discs, 4, (uint)(until - now), 0));
        if (closes) Sink(now);
        if (closes || !GetWindowRect(_window, out RECT before)) return;
        // A window from the Store tells of its new place only when its program has drawn itself there, some pictures later.
        ThreadPool.QueueUserWorkItem(_ =>
        {
            while (Environment.TickCount64 < now + 500 && GetWindowRect(_window, out RECT place) && RoundPlan.Same(before, place)) if (DwmFlush() != 0) Thread.Sleep(5);
            Do(Follow);
        });
    }

    /// <summary>
    /// A window from the Store fades when it is closed, whatever it was told, and shows the signs of the program all the while. One
    /// that is minimised has nothing to fade. This comes first, then it is closed.
    /// </summary>
    void Sink(long now)
    {
        if (!_store || IsIconic(_window) || now - Interlocked.Exchange(ref _sunk, now) < Asks) return;
        PostMessage(_window, WM_SYSCOMMAND, SC_MINIMIZE, 0);
        Do(() => SetTimer(_discs, 5, Asks, 0));
    }

    /// <summary>It is still there, so its program asks something first, and that has to be seen and answered.</summary>
    void Rise()
    {
        if (!IsIconic(_window) || !IsWindowVisible(_window) || Native.DwmGetWindowAttribute(_window, DWMWA_CLOAKED, out int gone, sizeof(int)) == 0 && gone != 0) return;
        ThreadPool.QueueUserWorkItem(_ => // it waits for the program
        {
            ShowWindow(_window, SW_RESTORE);
            if (Usable() is not 0 and var asks) FocusWindow(asks);
        });
    }

    void Zoomable()
    {
        if (Environment.TickCount64 > Volatile.Read(ref _step) - 100) Attribute(_window, 3, 0); // or it was put off just now
    }

    // ---- where they stand --------------------------------------------------------------------------

    Stand StandNow(RECT place)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(_window, MONITOR_DEFAULTTONEAREST), ref info);
        return RoundPlan.StandOf(GetWindowLongPtr(_window, GWL_STYLE), IsIconic(_window), IsZoomed(_window), place, info.rcMonitor);
    }

    void Heard(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time)
    {
        if (window != _window || thing != 0 || child != 0) return;
        try
        {
            switch (what)
            {
                case Destroyed: DestroyWindow(_discs); break;
                case Hidden:
                    _hidden = true;
                    Be(Here.Nothing);
                    break;
                case Shown:
                    _hidden = false;
                    Away();
                    break;
                case PullStart:
                    _pulled = true;
                    if (_told && !LeftButtonDown()) LetGo();
                    _told = false;
                    break;
                case PullEnd:
                    _pulled = false;
                    _all.Ask(_window, true);
                    break;
                case EVENT_SYSTEM_MINIMIZESTART:
                    Be(Here.Nothing);
                    Away();
                    break;
                case Changed: Renew(); break;
                default: Follow(); break;
            }
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <summary>
    /// The round ones, the patch and the window right below each other. So a dialog of the program that was open before stays above
    /// them. When a window begins to stay above all others, Windows mixes them up.
    /// </summary>
    void Order()
    {
        const uint Before = 3, OnlyThis = 0x200 /* SWP_NOOWNERZORDER */;
        _shuffled = true; // what is moved here is no news, or this would never end when the window is gone
        if (GetWindow(_window, Before) != _patch || GetWindow(_patch, Before) != _discs)
        {
            IntPtr above = _window;
            do above = GetWindow(above, Before);
            while (above != 0 && (above == _patch || above == _discs));
            foreach (IntPtr window in new[] { _patch, _discs }) SetWindowPos(window, above, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | OnlyThis);
        }
        _shuffled = false;
    }

    void Follow()
    {
        GetWindowRect(_window, out RECT now);
        Stand stand = StandNow(now);
        (RECT before, _last) = (_last, now);
        bool jumps = RoundPlan.Zooms(before, now, _pulled, _pulled && LeftButtonDown(), _row?.Scale ?? 1), again = Environment.TickCount64 - _jumped < 100;
        if (jumps) _jumped = Environment.TickCount64;
        if (stand != _stand)
        {
            _stand = stand;
            Away();
        }
        else if (_zooming || _here != Here.All || _row is null) return;
        else if (jumps && !again) Away();
        else if (_pulled && AppButtons.Scale(_window) != _row.Scale) Be(Here.Nothing); // to a screen with another scaling; when it is let go they are looked for there
        else
        {
            if (now.Width != before.Width || !_moves && !_row.Buttons.Single && !RoundPlan.Same(before, now)) Cover(true);
            Move(now);
            if (!_pulled) SetTimer(_discs, 3, 300, 0); // the program itself does that step by step, and Windows zooms none of it
        }
    }

    void Move(RECT window)
    {
        const uint Only = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE;
        IntPtr both = BeginDeferWindowPos(2);
        both = DeferWindowPos(both, _patch, 0, window.Right + _patchAt.X, window.Top + _patchAt.Y, 0, 0, Only);
        both = DeferWindowPos(both, _discs, 0, window.Right + _discsAt.X, window.Top + _discsAt.Y, 0, 0, Only);
        EndDeferWindowPos(both);
    }

    /// <summary>
    /// Windows zooms the window to another place. Only the window's own picture takes part in that, so nobody sees ours until it is
    /// there. The mouse still finds them where they were: the program's own X is below the green one, and the second of two quick
    /// clicks would close the program.
    /// </summary>
    void Away()
    {
        if (Volatile.Read(ref _step) > Environment.TickCount64 || !Zooming())
        {
            Back();
            return;
        }
        Be(IsIconic(_window) ? Here.Nothing : Here.Shield); // what is behind one that goes to the Dock can be clicked at once
        _zooming = true;
        SetTimer(_discs, 1, Zoom, 0);
        _all.Ask(_window); // the window itself is there already, so what is not known yet can be found out in the meantime
    }

    /// <summary>
    /// Cover the signs with the ground beside them (<see cref="RoundPlan.Pieces"/>). The live picture of a window begins with the
    /// edges that do not show, though Windows tells its size without them. When the window gets wider, the ground goes with its
    /// right edge.
    /// </summary>
    /// <param name="moves">The window does not rest.</param>
    void Cover(bool moves)
    {
        if (_row is not { } row) return;
        _moves = moves;
        static RECT Moved(RECT r, int x, int y) => new() { Left = r.Left + x, Top = r.Top + y, Right = r.Right + x, Bottom = r.Bottom + y };
        RECT patch = RoundPlan.Patch(row.Buttons, row.Scale);
        // measured from the right edge, the left one comes nearer when the window gets narrower
        Piece[] pieces = RoundPlan.Pieces(row.Buttons with { Edge = row.Buttons.Edge + row.Window.Width - _last.Width }, row.Scale, moves);
        for (int i = 0; i < Math.Max(pieces.Length, _pieces); i++)
        {
            var how = new THUMBNAIL { Flags = 8 }; // one that is not needed is not seen
            if (i < pieces.Length) how = new THUMBNAIL { Flags = 1 | 2 | 4 | 8, To = Moved(pieces[i].To, -patch.Left, -patch.Top), From = Moved(pieces[i].From, _last.Width - row.Window.Right, -row.Window.Top), Opacity = pieces[i].Opacity, Visible = 1 };
            DwmUpdateThumbnailProperties(_pictures[i], ref how);
        }
        _pieces = pieces.Length;
    }

    static bool Zooming()
    {
        var how = new ANIMATIONINFO { Size = 8, Zooms = 1 };
        SystemParametersInfoW(0x48 /* SPI_GETANIMATION */, 8, ref how, 0);
        return how.Zooms != 0;
    }

    void Back()
    {
        KillTimer(_discs, 1);
        _zooming = false;
        GetWindowRect(_window, out _last);
        _stand = StandNow(_last);
        if (Absent || Known() is not { } row) Be(Here.Nothing);
        else Stay(row); // it is looked at once more
        if (!Absent) _all.Ask(_window, true);
    }

    /// <summary>
    /// The title row as it was when the window last stood like this. If it never did, it is taken to be like the one before, unless
    /// Windows draws it and knows. The program is not asked here: it may have no time.
    /// </summary>
    TitleRow? Known()
    {
        double scale = AppButtons.Scale(_window);
        if (_rows[(int)_stand] is { } known && known.Scale == scale) return known;
        if (_none[(int)_stand] || _row is not { } last || last.Scale != scale || DwmGetWindowAttribute(_window, 9 /* what shows of it */, out RECT shown, 16) != 0) return null;
        bool full = _stand == Stand.Full;
        TitleButtons buttons = AppButtons.OfWindows(_window, _last, shown, scale, last.Buttons.Dead) ??
            RoundPlan.Moved(last.Buttons, _store ? RoundPlan.Seen(last.Window, last.Shown, last.Full) : last.Shown, _store ? RoundPlan.Seen(_last, shown, full) : shown, scale);
        return last with { Buttons = buttons, Window = _last, Shown = shown, Full = full, Light = null };
    }

    void Found(TitleRow? row)
    {
        if (row is not null) (_rows[row.Full ? 1 : 0], _none[row.Full ? 1 : 0]) = (row with { Light = null }, false); // its colour will be another one then
        if (_zooming || Absent) return; // until it is there, another window is seen at its place
        if (row is { Light: null }) _sure[row.Front ? 1 : 0] = false; // something stands before it
        if (row is null)
        {
            Be(Here.Nothing);
            _rows[(int)_stand] = _row = null;
            _none[(int)_stand] = true;
        }
        else if (row.Full == (_stand == Stand.Full)) Stay(row);
    }

    /// <summary>There are no buttons to stand over.</summary>
    bool Absent => _hidden || _hangs || _stand is Stand.Minimised or Stand.Bare;

    /// <summary>
    /// The program hangs. Windows then puts a stand-in in the place of its window, by which it can be ended, but only once the
    /// window itself is clicked. So ours are away as soon as the pointer comes to them, and when the stand-in is there, until
    /// the program is back.
    /// </summary>
    bool Hangs(bool pressed = false)
    {
        if (!_hangs && IsHungAppWindow(_window))
        {
            _hangs = true;
            Be(pressed ? Here.Shield : Here.Nothing); // a second quick click is not for the program's own button either
            SetTimer(_discs, 2, 500, 0);
        }
        return _hangs;
    }

    /// <summary>Stand over the buttons of this title row, wherever the window is now.</summary>
    void Stay(TitleRow row)
    {
        GetWindowRect(_window, out _last);
        if (row.Light is not null) (_light[row.Front ? 1 : 0], _sure[row.Front ? 1 : 0]) = (row.Light, true);
        _row = row;
        RECT patch = RoundPlan.Patch(row.Buttons, row.Scale), discs = RoundPlan.Discs(row.Buttons, row.Shown, row.Scale);
        _patchAt = (patch.Left - row.Window.Right, patch.Top - row.Window.Top);
        _discsAt = (discs.Left - row.Window.Right, discs.Top - row.Window.Top);
        Cover(_moves && _pulled);
        SetWindowPos(_patch, 0, _last.Right + _patchAt.X, _last.Top + _patchAt.Y, patch.Width, patch.Height, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        SetWindowPos(_discs, 0, _last.Right + _discsAt.X, _last.Top + _discsAt.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _look = new CornerLook(discs.Width, discs.Height, row.Scale, row.Buttons.Middle - discs.Top, 0, 0, false, true, false, -1, -1) { AtRight = true, Single = row.Buttons.Single };
        if (_here == Here.Shield) _here = Here.All; // at no moment does the mouse reach what is below
        Renew();
        Be(Here.All);
    }

    void Be(Here here)
    {
        if (here == _here || here == Here.Shield && _here == Here.Nothing) return;
        if (_held || _pressed >= 0) ReleaseCapture(); // what is pressed now is forgotten with it
        if (here == Here.Shield)
        {
            using var nothing = new GdiPicture(_look.Width, _look.Height);
            nothing.Pixels.Fill(ExplorerCorner.Glass);
            nothing.ShowIn(_discs);
            _drawn = null;
            SetWindowPos(_patch, 0, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE); // with it cloaked, the round ones would be so too, which belong to it
        }
        _here = here;
        foreach (IntPtr window in new[] { _patch, _discs }) Attribute(window, 13 /* there, but nobody sees it and the mouse goes through */, here == Here.Nothing ? 1 : 0);
    }

    static void Attribute(IntPtr window, int which, int value) => _ = LiveNative.DwmSetWindowAttribute(window, which, ref value, sizeof(int));

    // ---- drawing -----------------------------------------------------------------------------------

    /// <summary>Look where the pointer really is, as the window can also come and go under a pointer that rests, and whether a dialog locks it.</summary>
    void Renew()
    {
        EnableWindow(_discs, !Locked);
        if (_row is null) return;
        if (_pressed < 0) _over = GetCursorPos(out POINT p) && WindowFromPoint(p) == _discs && GetWindowRect(_discs, out RECT r) ? ExplorerCorner.At(_look, p.X - r.Left, p.Y - r.Top) : -1;
        if (_over >= 0) TellWhenItLeaves();
        Paint();
    }

    /// <summary>WM_MOUSELEAVE is to come when the pointer goes, and at once if it is gone already.</summary>
    void TellWhenItLeaves()
    {
        var leave = new TRACKMOUSEEVENT { Size = Marshal.SizeOf<TRACKMOUSEEVENT>(), Flags = 2, Window = _discs };
        TrackMouseEvent(ref leave);
    }

    void Paint()
    {
        if (_row is null || _here == Here.Shield) return;
        _active = GetForegroundWindow() == _window;
        bool light = _light[_active ? 1 : 0] ?? _light[_active ? 0 : 1] ?? !ThemeSetting.WindowsIsDark();
        CornerLook now = _look with { Active = _active, Full = _row.Full, Light = light, Dead = Locked ? 7 : _row.Buttons.Dead, Over = _over, Pressed = _pressed };
        if (now == _drawn) return;
        using var picture = new GdiPicture(now.Width, now.Height);
        ExplorerCorner.Draw(now).CopyTo(picture.Pixels);
        if (picture.ShowIn(_discs)) _drawn = now;
    }

    /// <summary>A dialog of the program is open that has to be answered first.</summary>
    bool Locked => !IsWindowEnabled(_window);

    /// <summary>The window itself, or the dialog that locks it.</summary>
    IntPtr Usable()
    {
        if (!Locked) return _window;
        IntPtr open = GetLastActivePopup(_window);
        if (Answers(open)) return open;
        open = 0; // Windows names one of ours if that was in front by mistake
        EnumWindows((h, _) =>
        {
            if (!Answers(h)) return true;
            IntPtr owner = GetWindow(h, GW_OWNER);
            while (owner != 0 && owner != _window) owner = GetWindow(owner, GW_OWNER);
            if (owner != 0) open = h;
            return open == 0;
        }, 0);
        return open;
    }

    /// <summary>Whether somebody can type into it. A small helper of a program cannot be meant.</summary>
    static bool Answers(IntPtr window) => IsWindowVisible(window) && IsWindowEnabled(window) && ClassName(window) != "TryMe.Buttons"
        && (GetWindowLongPtr(window, GWL_EXSTYLE) & (LiveNative.WS_EX_NOACTIVATE | LiveNative.WS_EX_TRANSPARENT)) == 0;

    // ---- the mouse ---------------------------------------------------------------------------------

    /// <summary>The button at this place if it does something, or -1.</summary>
    int At(int x, int y) => ExplorerCorner.At(_look, x, y) is >= 0 and var button && _row is { } row && (row.Buttons.Dead >> button & 1) == 0 && !Locked ? button : -1;

    static (int X, int Y) Place(IntPtr l) => ((short)(l.ToInt64() & 0xFFFF), (short)(l.ToInt64() >> 16 & 0xFFFF));

    IntPtr? Message(IntPtr window, uint message, IntPtr w, IntPtr l)
    {
        try
        {
            if (message == WM_WINDOWPOSCHANGED && !_shuffled && (Marshal.ReadInt32(l, 2 * IntPtr.Size + 16 /* its flags */) & SWP_NOZORDER) == 0)
            {
                _shuffled = true;
                Do(Order);
            }
            if (message == WM_ACTIVATE && (w.ToInt64() & 0xFFFF) != 0) ToFront(Usable()); // never one of ours
            if (window == _guard && _guard != 0) return Guarded(message);
            return window == _discs && _discs != 0 ? Discs(message, w, l) : message == WM_NCHITTEST ? HTTRANSPARENT : null;
        }
        catch (Exception e) { Log.Write(e); return null; }
    }

    IntPtr? Discs(uint message, IntPtr w, IntPtr l)
    {
        var (x, y) = Place(l);
        switch (message)
        {
            case Work:
                while (_work.TryDequeue(out Action? action)) action();
                return 0;
            case WM_TIMER when w == 2 && IsHungAppWindow(_window):
                Be(Here.Nothing);
                return 0;
            case WM_TIMER:
                KillTimer(_discs, w);
                if (w == 2) _hangs = false;
                if (w == 3) _all.Ask(_window, true);
                else if (w == 4) Zoomable();
                else if (w == 5) Rise();
                else if (w == 7) OfferTile();
                else Back();
                return 0;
            case WM_NCHITTEST: return HTCLIENT;
            case WM_SETCURSOR:
                SetCursor(Arrow);
                if (x == HTERROR && (uint)y == WM_LBUTTONDOWN) // all that is told of the mouse while they are locked
                {
                    Renew();
                    ToFront(Usable());
                }
                return 1;
            case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
            case WM_MOUSEMOVE or WM_LBUTTONDOWN or WM_LBUTTONDBLCLK when Hangs(message != WM_MOUSEMOVE): return 0;
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK when _here != Here.All: return 0;
            case WM_MOUSEMOVE:
                if (!_inside) _all.Ask(_window); // the program can have changed its title row without a word
                _inside = true;
                TellWhenItLeaves();
                Pull();
                int prevOver = _over;
                _over = _held ? -1 : ExplorerCorner.At(_look, x, y);
                if (_over != prevOver)
                {
                    KillTimer(_discs, 7);
                    if (_over == 2 && _pressed < 0 && _row is { } rr && !rr.Buttons.Single && (rr.Buttons.Dead & 4) == 0 && !Locked)
                        SetTimer(_discs, 7, 420, 0);
                }
                Paint();
                return 0;
            case WM_MOUSELEAVE:
                KillTimer(_discs, 7);
                _inside = false;
                _over = -1;
                Paint();
                return 0;
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK when Locked:
                ToFront(Usable());
                return 0;
            case WM_LBUTTONDBLCLK when ExplorerCorner.At(_look, x, y) < 0:
                Choose(2);
                return 0;
            case WM_LBUTTONDOWN when ExplorerCorner.At(_look, x, y) < 0:
                _held = GetCursorPos(out _hold);
                SetCapture(_discs);
                ToFront(_window);
                return 0;
            case WM_LBUTTONDOWN or WM_LBUTTONDBLCLK:
                KillTimer(_discs, 7);
                _pressed = At(x, y);
                if (_pressed >= 0) SetCapture(_discs);
                Paint();
                return 0;
            case WM_LBUTTONUP:
                int pressed = _pressed;
                ReleaseCapture(); // and then nothing is pressed any more, see below
                if (pressed >= 0 && pressed == At(x, y)) Choose(pressed);
                return 0;
            case WM_CAPTURECHANGED:
                _held = false;
                _pressed = -1;
                Paint();
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
        }
        return null;
    }

    /// <summary>
    /// The window is pulled by its title row. The program is told to move it, not that its title row is pressed: many would take
    /// that for a press on the button of their own that is at this place.
    /// </summary>
    void Pull()
    {
        if (!_held || !GetCursorPos(out POINT now)) return;
        if (Math.Abs(now.X - _hold.X) < LiveNative.GetSystemMetrics(68 /* so far it is still a click */) && Math.Abs(now.Y - _hold.Y) < LiveNative.GetSystemMetrics(69)) return;
        ReleaseCapture(); // as long as a window holds the mouse, Windows moves no other with it
        _told = true;
        PostMessage(_window, WM_SYSCOMMAND, SC_MOVE | HTCAPTION, _hold.Y << 16 | _hold.X & 0xFFFF);
        ThreadPool.QueueUserWorkItem(_ => Lead());
    }

    /// <summary>
    /// Tell the window that the mouse has moved, once for each picture on the screen. Programs like Paint hear of the mouse in a way
    /// of their own that Windows does not count while it moves a window: it would follow in jumps, and a full one not at all. Windows
    /// looks up itself where the mouse is. What is told is a place outside the window, as some programs hear it too: Chrome would
    /// light up its own button there until the mouse comes again.
    /// </summary>
    void Lead()
    {
        long begun = Environment.TickCount64;
        POINT last = default;
        while (LeftButtonDown() && GetCursorPos(out POINT now))
        {
            if ((_pulled || Environment.TickCount64 - begun < 1000) && (now.X != last.X || now.Y != last.Y))
            {
                last = now;
                PostMessage(_window, WM_MOUSEMOVE, 1 /* pressed */, -1);
            }
            if (DwmFlush() != 0) Thread.Sleep(10);
        }
        if (_told) LetGo();
    }

    /// <summary>The mouse button came up before the program has begun to move its window, which would then follow the mouse without end.</summary>
    void LetGo()
    {
        _told = false;
        PostMessage(_window, WM_LBUTTONUP, 0, -1);
    }

    /// <summary>Not on this thread, which shares its mouse with the program: here it would wait until the program has time for it.</summary>
    static void ToFront(IntPtr window) => ThreadPool.QueueUserWorkItem(_ => SetForegroundWindow(window));

    void OfferTile()
    {
        if (_over != 2 || _pressed >= 0 || Locked || !GetWindowRect(_discs, out RECT r)) return;
        var (cx, cy) = ExplorerCorner.Centre(_look, 2);
        int half = (int)Math.Round(10 * _look.Scale), x = r.Left + (int)cx, y = r.Top + (int)cy;
        TilePopover.GreenHovered?.Invoke(_window, new RECT { Left = x - half, Top = y - half, Right = x + half, Bottom = y + half });
    }

    void Choose(int button)
    {
        if (_row is not { } row || (row.Buttons.Dead >> button & 1) != 0 || button > 0 && row.Buttons.Single) return;
        if (button == 1 && WindowScale.OnMinimize?.Invoke(_window, () =>
        {
            InOneStep(false);
            PostMessage(_window, WM_SYSCOMMAND, SC_MINIMIZE, 0);
        }) == true) return;
        if (button == 2) _all.Filling(_window);
        InOneStep(button == 0);
        PostMessage(_window, WM_SYSCOMMAND, button switch { 0 => SC_CLOSE, 1 => SC_MINIMIZE, _ => IsZoomed(_window) ? SC_RESTORE : SC_MAXIMIZE }, 0);
        if (button == 2) Guard(); // ours are still where they were, as they are moved on this thread too
    }

    /// <summary>
    /// The second of two quick clicks on the green one is for nobody. The window is somewhere else by then, and at this place there
    /// may be the X of another one.
    /// </summary>
    void Guard()
    {
        if (_guard != 0 || !GetWindowRect(_discs, out RECT place)) return;
        _guard = Popup(LiveNative.WS_EX_LAYERED | (int)WS_EX_TOPMOST, 0, "", 0);
        using var nothing = new GdiPicture(place.Width, place.Height);
        nothing.Pixels.Fill(ExplorerCorner.Glass);
        nothing.ShowIn(_guard);
        SetWindowPos(_guard, 0, place.Left, place.Top, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        SetTimer(_guard, 1, Zoom, 0);
    }

    IntPtr? Guarded(uint message)
    {
        if (message == WM_MOUSEACTIVATE) return MA_NOACTIVATE;
        if (message != WM_TIMER) return null;
        DestroyWindow(_guard);
        _guard = 0;
        Renew(); // the pointer may rest on a round one that was below it
        return 0;
    }

    // ---- Windows -----------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] struct ANIMATIONINFO { public int Size, Zooms; }
    [StructLayout(LayoutKind.Sequential, Pack = 1 /* as in dwmapi.h */)] struct THUMBNAIL { public int Flags; public RECT To, From; public byte Opacity; public int Visible, ClientOnly; }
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
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT place);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr window, bool on);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr routine);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, IntPtr id);
    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint what, uint size, ref ANIMATIONINFO how, uint save);
    [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int count);
    [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr all, IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr all);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int which, out RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr shows, IntPtr window, out IntPtr picture);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr picture);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr picture, ref THUMBNAIL how);
}
