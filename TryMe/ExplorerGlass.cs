using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// File Explorer in dark glass, with three round buttons. It stays Explorer: its own windows are only put together differently, from
/// outside. Nothing is loaded into Explorer, as the guard of an online game would take that for cheating. Everything is taken back
/// when this is switched off or TryMe ends.
/// </summary>
internal sealed class ExplorerGlass(Action<IntPtr, ExplorerButtons, RECT?> menu) : IDisposable
{
    const uint Take = 0x8001, Again = 0x8002, WM_QUIT = 0x12;
    const int Patience = 1500;

    readonly ConcurrentDictionary<IntPtr, GlassWindow> _windows = new();
    readonly ConcurrentDictionary<IntPtr, bool> _plain = new(); // stay as Windows has them, like the old Control Panel
    readonly ConcurrentDictionary<IntPtr, byte> _light = new(); // Light-mode Explorer windows with whole-window translucency
    readonly Action<IntPtr, ExplorerButtons, RECT?> _menu = menu;
    Thread? _listener;
    uint _thread;
    volatile bool _lightOn;

    /// <summary>Which style is currently active for File Explorer windows.</summary>
    public ExplorerStyle Style => _listener is not null ? ExplorerStyle.DarkGlass : _lightOn ? ExplorerStyle.LightTranslucent : ExplorerStyle.None;

    /// <summary>Whether Explorer's own row with New, Sort and View shows.</summary>
    public bool Toolbar { get; private set; }

    /// <summary>The colour behind the handle of Explorer's scroll bars as it was seen last, for a bar that has not painted itself yet. 0 before that.</summary>
    public volatile uint BarGround;

    /// <summary>The rows of this Explorer have another height than the known ones, so all its windows stay as they are.</summary>
    public volatile bool Unknown;

    /// <summary>What Explorer calls its Home page, in the language of Windows.</summary>
    public static readonly Lazy<string?> HomeName = new(() => ShellName("shell:::{f874310e-b6b7-47dc-bc84-b9e6b38f5903}"));

    // ---- on and off --------------------------------------------------------------------------------

    /// <summary>Called at the start, after a change of the settings, and when light and dark or the contrast of Windows changed.</summary>
    public void Set(bool on, bool toolbar, bool lightTranslucent = true)
    {
        ExplorerStyle wanted = ExplorerPlan.ChooseStyle(on, lightTranslucent, ThemeSetting.WindowsIsDark(),
            Backdrop.TransparencyEffectsOn(), System.Windows.SystemParameters.HighContrast);
        bool other = toolbar != Toolbar;
        Toolbar = toolbar;

        if (wanted == ExplorerStyle.DarkGlass)
        {
            StopLight();
            if (_listener is null) Start();
            else if (other) Renew();
        }
        else if (wanted == ExplorerStyle.LightTranslucent)
        {
            if (_listener is not null) StopDark();
            _lightOn = true;
            ApplyLightAll();
        }
        else
        {
            StopLight();
            if (_listener is not null) StopDark();
            else Task.Run(Restore);
        }
    }

    /// <summary>Plain-language reason why glass File Explorer is currently inactive, or null when ready.</summary>
    public static string? BlockReason(bool lightTranslucent = true)
    {
        if (System.Windows.SystemParameters.HighContrast)
            return Say.It("Disabled while Windows High Contrast is on.", "Nonaktif saat mode Kontras Tinggi Windows menyala.");
        if (!Backdrop.TransparencyEffectsOn())
            return Say.It("Turn on Transparency effects in Windows Settings > Personalization > Colors.", "Aktifkan efek Transparansi di Pengaturan Windows > Personalisasi > Warna.");
        if (!ThemeSetting.WindowsIsDark() && !lightTranslucent)
            return Say.It("Windows is in Light mode. Turn on Light translucency below, or switch Mode to Dark.", "Windows sedang mode Terang. Aktifkan transparan ringan di bawah, atau pilih Mode Gelap.");
        return null;
    }

    void Start()
    {
        using var ready = new ManualResetEventSlim();
        _listener = new Thread(() => Listen(ready), 256 * 1024) { IsBackground = true, Name = "Explorer windows", Priority = ThreadPriority.AboveNormal };
        _listener.Start();
        ready.Wait();
    }

    /// <summary>Give every window back to Explorer. One that does not answer is not waited for.</summary>
    public void Stop()
    {
        StopLight();
        StopDark();
    }

    void StopDark()
    {
        if (_listener is null) return;
        PostThreadMessageW(_thread, WM_QUIT, 0, 0);
        _listener.Join(Patience);
        _listener = null;
        GlassWindow[] all = [.. _windows.Values];
        foreach (GlassWindow window in all) window.End();
        long until = Environment.TickCount64 + Patience;
        foreach (GlassWindow window in all) window.Wait((int)Math.Max(0, until - Environment.TickCount64));
        _windows.Clear();
        _plain.Clear();
    }

    public void Dispose() => Stop();

    /// <summary>Everything once more: Explorer was started anew, or Windows has other colours.</summary>
    public void Renew()
    {
        if (_listener is not null) PostThreadMessageW(_thread, Again, 0, 0);
        else if (_lightOn) ApplyLightAll();
    }

    /// <summary>A window of any program was opened. Most have been seen earlier, when they were made.</summary>
    public void OnCreated(IntPtr window)
    {
        if (_listener is not null) PostThreadMessageW(_thread, Take, window, 0);
        else if (_lightOn && IsExplorer(window)) ApplyLight(window);
    }

    void ApplyLightAll()
    {
        foreach (IntPtr old in _light.Keys) if (!IsWindow(old)) _light.TryRemove(old, out _);
        foreach (IntPtr window in Explorers()) ApplyLight(window);
    }

    void ApplyLight(IntPtr window)
    {
        try
        {
            if (window == 0 || !IsWindow(window) || IsOldControlPanel(window)) return;
            long ex = GetWindowLongPtr(window, GWL_EXSTYLE);
            if ((ex & LiveNative.WS_EX_LAYERED) == 0) SetWindowLongPtr(window, GWL_EXSTYLE, ex | LiveNative.WS_EX_LAYERED);
            LiveNative.SetLayeredWindowAttributes(window, 0, ExplorerPlan.LightOpacity, 2);
            int acrylic = 3; // DWMSBT_TRANSIENTWINDOW: frosted light acrylic in the top tab/title strip
            LiveNative.DwmSetWindowAttribute(window, 38, ref acrylic, sizeof(int));
            _light[window] = 1;
        }
        catch (Exception e) { Log.Write(e); }
    }

    void StopLight()
    {
        _lightOn = false;
        foreach (IntPtr window in _light.Keys.ToArray())
        {
            _light.TryRemove(window, out _);
            if (IsWindow(window)) UndressLight(window);
        }
    }

    static bool IsOldControlPanel(IntPtr window)
    {
        bool old = false;
        EnumChildWindows(window, (h, _) => !(old = ClassName(h) == "ReBarWindow32"), 0);
        return old;
    }

    static void UndressLight(IntPtr window)
    {
        try
        {
            long ex = GetWindowLongPtr(window, GWL_EXSTYLE);
            if ((ex & LiveNative.WS_EX_LAYERED) != 0)
            {
                LiveNative.SetLayeredWindowAttributes(window, 0, 255, 2);
                SetWindowLongPtr(window, GWL_EXSTYLE, ex & ~LiveNative.WS_EX_LAYERED);
            }
            int tabbed = 4; // Windows 11 File Explorer default Mica Alt backdrop
            LiveNative.DwmSetWindowAttribute(window, 38, ref tabbed, sizeof(int));
        }
        catch (Exception e) { Log.Write(e); }
    }

    static bool IsLightDressed(IntPtr window) =>
        (GetWindowLongPtr(window, GWL_EXSTYLE) & LiveNative.WS_EX_LAYERED) != 0
        && LiveNative.GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags)
        && (flags & 2) != 0 && alpha == ExplorerPlan.LightOpacity;

    /// <summary>Whether this window gets its look here, now or in a moment.</summary>
    public bool Has(IntPtr window) => _listener is not null && !Unknown && !_plain.ContainsKey(window) && IsExplorer(window);

    /// <summary>Tabs are often opened, changed and closed with Ctrl. Every key waits for this.</summary>
    public void Soon(TabKey key)
    {
        if (_windows.TryGetValue(GetForegroundWindow(), out GlassWindow? window)) window.Soon(key);
    }

    /// <summary>After a TryMe that could not take anything back, because it was killed.</summary>
    public static void Restore()
    {
        try
        {
            foreach (IntPtr window in Explorers())
            {
                if (GlassWindow.IsDressed(window)) GlassWindow.Undress(window);
                else if (IsLightDressed(window)) UndressLight(window);
            }
        }
        catch (Exception e) { Log.Write(e); }
    }

    static List<IntPtr> Explorers()
    {
        var all = new List<IntPtr>();
        EnumWindows((h, _) => { if (IsExplorer(h)) all.Add(h); return true; }, 0);
        return all;
    }

    static bool IsExplorer(IntPtr window) => ClassName(window) == "CabinetWClass";

    // ---- looking for windows -----------------------------------------------------------------------

    void Listen(ManualResetEventSlim ready)
    {
        IntPtr hook = 0;
        WinEventProc heard = (_, _, window, thing, child, _, _) => { if (thing == 0 && child == 0) Adopt(window); };
        try
        {
            _thread = GetCurrentThreadId();
            LiveNative.PeekMessageW(out _, 0, 0, 0, 0); // from now on it can be told something
            ready.Set();
            Look();
            while (GetMessageW(out LiveNative.MSG m, 0, 0, 0) > 0)
            {
                if (m.Message == Take) Adopt(m.W);
                else if (m.Message == Again) Look();
                else LiveNative.DispatchMessageW(ref m);
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally
        {
            ready.Set();
            if (hook != 0) UnhookWinEvent(hook);
            GC.KeepAlive(heard);
        }

        void Look()
        {
            if (hook != 0) UnhookWinEvent(hook);
            Unknown = false;
            // From the moment a window is made, a good while before it shows. Many a window has an Explorer process of its own, so every program is listened to.
            hook = SetWinEventHook(0x8000, 0x8000, 0, heard, 0, 0, WINEVENT_OUTOFCONTEXT);
            foreach (GlassWindow window in _windows.Values) window.Renew();
            foreach (IntPtr window in Explorers()) Adopt(window);
        }
    }

    void Adopt(IntPtr window)
    {
        try
        {
            if (window == 0 || Unknown || _windows.ContainsKey(window) || _plain.ContainsKey(window) || !IsExplorer(window)) return;
            foreach (IntPtr old in _plain.Keys) if (!IsWindow(old)) _plain.TryRemove(old, out _);
            var one = new GlassWindow(window, this, _menu, (self, plain) =>
            {
                if (plain) _plain[window] = true;
                _windows.TryRemove(new KeyValuePair<IntPtr, GlassWindow>(window, self));
            });
            _windows[window] = one;
            one.Start();
        }
        catch (Exception e) { Log.Write(e); }
    }

    static string? ShellName(string place)
    {
        IntPtr id = 0, name = 0;
        try { return SHParseDisplayName(place, 0, out id, 0, out _) == 0 && SHGetNameFromIDList(id, 0, out name) == 0 ? Marshal.PtrToStringUni(name) : null; }
        finally
        {
            CoTaskMemFree(id);
            CoTaskMemFree(name);
        }
    }

    [DllImport("user32.dll")] static extern int GetMessageW(out LiveNative.MSG m, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, EnumWindowsProc each, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHParseDisplayName(string name, IntPtr bind, out IntPtr id, uint ask, out uint told);
    [DllImport("shell32.dll")] static extern int SHGetNameFromIDList(IntPtr id, int kind, out IntPtr name);
}

/// <summary>
/// One window of File Explorer. Its thread only listens to it and puts things back where they belong: Explorer arranges its rows,
/// the left column and the files anew whenever something changes.
/// </summary>
internal sealed class GlassWindow
{
    public const long WS_SYSMENU = 0x80000;
    const uint Front = 0x03, PullStart = 0x0A, PullEnd = 0x0B, MinimizeStart = 0x16, MinimizeEnd = 0x17, Created = 0x8000, Destroyed = 0x8001, Hidden = 0x8003, Reordered = 0x8004, Focused = 0x8005, Moved = 0x800B, Named = 0x800C;
    const int Inside = -4, Pointer = -9; // OBJID_CLIENT, OBJID_CURSOR
    const uint WM_QUIT = 0x12, WM_TIMER = 0x113, Again = 0x8001, Ctrl = 0x8002, Quiet = 0x4014; // SWP_ASYNCWINDOWPOS | NOACTIVATE | NOZORDER
    const double Tint = 0.60; // on the darkest and the lightest wallpaper the writing keeps a contrast of 4.6 at least
    const byte HomeSolid = 153;
    const int Patience = 4000; // so long a window that shows may be without its rows
    const int Unseen = 400, FadeIn = 90, Kept = 3000; // the longest a new window waits until it is tidy; how long it takes to come up; after this one was made ahead for later
    const int Held = 80; // the longest a key waits for the picture; it takes 40 at most
    const double Breath = 0.12; // so much of a new window shows until Explorer has painted it
    const uint Copy = 0x00CC0020; // SRCCOPY
    const uint FilesGround = 0x191919; // the ground of the left column and the files
    static readonly IntPtr Ground = CreateSolidBrush(FilesGround);
    static readonly ConcurrentDictionary<IntPtr, long> Closing = new(); // since when

    enum Part : byte { Other, Rows, Pull, Page, Files, Tree, Between, Bar, Island, Old }

    readonly IntPtr _window;
    readonly ExplorerGlass _all;
    readonly Action<GlassWindow, bool> _ended;
    readonly Thread _keeper;
    readonly ManualResetEventSlim _seen = new();
    readonly Action<IntPtr, ExplorerButtons, RECT?> _menu;
    readonly WinEventProc _heard;
    readonly EnumWindowsProc _each;
    readonly Dictionary<IntPtr, Part> _parts = new();
    readonly List<IntPtr> _pages = new(), _bars = new(), _islands = new();
    readonly List<RECT> _strips = new(); // in the page
    readonly Dictionary<IntPtr, (int, int, uint)> _shapes = new(); // of the scroll bars: their size and their ground
    readonly Dictionary<IntPtr, byte> _solid = new();
    ExplorerButtons? _buttons;
    ExplorerStill? _still;
    ExplorerPlan _plan;
    IntPtr _rows, _pull, _files, _tree, _page, _above, _timer;
    volatile uint _thread;
    volatile bool _end;
    uint _pace;
    double _scale;
    (int From, int To)? _cut;
    int _pullAt = int.MinValue, _pullBy, _state, _moves, _top, _blank, _tabs;
    long _waiting, _second, _fast, _slow, _made, _shown, _rise, _wiped;
    double _strength;
    bool _front, _pulled, _sizing, _dressed, _gone, _plain, _old, _bare, _veiled, _kept, _moved, _tidy, _home, _column, _again, _down;
    RECT _before;
    (IntPtr Tree, int Room) _wide; // the left column when it was last right, and its place then

    /// <param name="ended">Nothing more is done to this window; told whether it is one that has to stay as it is.</param>
    public GlassWindow(IntPtr window, ExplorerGlass all, Action<IntPtr, ExplorerButtons, RECT?> menu, Action<GlassWindow, bool> ended)
    {
        (_window, _all, _menu, _ended, _heard, _each) = (window, all, menu, ended, Heard, Sort);
        _keeper = new Thread(Keep, 256 * 1024) { IsBackground = true, Name = "Explorer window", Priority = ThreadPriority.Highest };
    }

    public void Start() => _keeper.Start();
    public void Renew() => PostThreadMessageW(_thread, Again, 0, 0);

    public void Wait(int milliseconds) => _keeper.Join(milliseconds);

    /// <summary>The key only reaches Explorer when this returns. By then there is a picture of the window; later it would be too late.</summary>
    public void Soon(TabKey key)
    {
        if (key == TabKey.CloseAll || key == TabKey.Close && _tabs < 2)
        {
            Leaving(_window);
            return;
        }
        _seen.Reset();
        if (PostThreadMessageW(_thread, Ctrl, (int)key, 0) && key != TabKey.Ctrl) _seen.Wait(Held);
    }

    public void End()
    {
        _end = true; // it may not hear anything yet
        PostThreadMessageW(_thread, WM_QUIT, 0, 0);
    }

    void Keep()
    {
        var hooks = new List<IntPtr>();
        try
        {
            LiveNative.PeekMessageW(out _, 0, 0, 0, 0);
            _thread = GetCurrentThreadId();
            GetWindowThreadProcessId(_window, out uint process);
            void Listen(uint from, uint to, uint of) => hooks.Add(SetWinEventHook(from, to, 0, _heard, of, 0, WINEVENT_OUTOFCONTEXT));
            Listen(Front, Front, 0);
            Listen(PullStart, PullEnd, process);
            Listen(MinimizeStart, MinimizeEnd, process);
            Listen(Created, Focused, process);
            Listen(Moved, Named, process);
            if (!_end && IsWindow(_window)) Look(); // closed before now, nobody would tell
        }
        catch (Exception e) { Log.Write(e); }
        _thread = 0;
        try
        {
            foreach (IntPtr hook in hooks) UnhookWinEvent(hook);
            _still?.Drop();
            _buttons?.Close(500);
            if (_dressed && !_gone && IsWindow(_window)) Undress(_window);
            if (Closing.TryRemove(_window, out _) && !_gone) Attribute(_window, 3, 0);
        }
        catch (Exception e) { Log.Write(e); }
        _ended(this, _plain);

        void Look()
        {
            (_front, _state, _dressed) = (GetForegroundWindow() == _window, State(), true);
            Dress(_window);
            if (!IsWindowVisible(_window)) Veil();
            else Unveil(_window); // a TryMe that was killed may have left it unseen
            _buttons = new ExplorerButtons(_window, place => _menu(_window, _buttons!, place), End);
            if (_buttons.Window == 0) { LeaveAlone("no window for its buttons"); return; }
            _still = new ExplorerStill(_buttons.Cover);
            _buttons.Front(_front);
            Arrange();
            Settle();
            while (true)
            {
                LiveNative.MSG m;
                if (_rise == 0 && !_still.Covers && !_column) GetMessageW(out m, 0, 0, 0);
                else if (!LiveNative.PeekMessageW(out m, 0, 0, 0, 1 /* taken out */))
                {
                    if (_column)
                    {
                        Follow();
                        continue;
                    }
                    _ = DwmFlush(); // one step for each picture on the screen
                    if (_rise != 0) Rise();
                    if (_still.Covers) Uncover();
                    continue;
                }
                if (m.Message == WM_QUIT) return;
                if (m.Message == Again)
                {
                    if (!IsWindow(_window)) return;
                    Dress(_window);
                    _cut = null;
                    Arrange();
                    Settle();
                }
                else if (m.Message == WM_TIMER) Tick();
                else if (m.Message == Ctrl)
                {
                    if (m.W == (int)TabKey.Ctrl) Likely();
                    else if (_tabs > 1 || m.W == (int)TabKey.Open)
                    {
                        Likely(true);
                        if (_still.Ready) Cover(false);
                    }
                    _seen.Set();
                }
                else LiveNative.DispatchMessageW(ref m);
            }
        }
    }

    /// <summary>This window has to stay as Windows makes it.</summary>
    void LeaveAlone(string why)
    {
        Log.Diag("explorer window left alone: " + why);
        _plain = true;
        PostQuitMessage(0);
    }

    // ---- what Windows tells ------------------------------------------------------------------------

    void Heard(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time)
    {
        if (child != 0 || _gone || _plain) return;
        try
        {
            if (thing != 0)
            {
                if (thing == Pointer && what == Moved && OverTabs())
                {
                    Likely();
                    Pace(10); // a click on a tab has to be seen before Explorer answers it, and nothing tells of it
                }
                else if (thing == Inside && what == Reordered && window == _window) Arrange(); // another tab may have come to the front
                else if (thing == Inside && what == Focused && Of(window) == Part.Rows && OverTabs())
                {
                    // A tab is being pressed, and a chosen file looks different without the keyboard.
                    _still!.Old();
                    Likely();
                    if (_still.Ready) Cover(false);
                }
                return;
            }
            if (window == 0) return;
            if (what == Front)
            {
                if (window == _window || _front || _buttons!.MenuOpen) Settle();
                return;
            }
            if (what == Destroyed)
            {
                if (window == _window)
                {
                    _gone = true;
                    if (_buttons!.MenuOpen) _menu(_window, _buttons, null);
                    PostQuitMessage(0);
                }
                else if (_parts.Remove(window, out Part gone) && gone != Part.Other)
                {
                    if (_tabs > 1 && _still!.Ready) Cover(false); // the first sign that a tab is closed
                    Changed(true);
                }
                return;
            }
            if (window == _tree && what == Moved && !_sizing && !_still!.Waits)
            {
                Widen(); // before anything else: its scroll bar shows until then
                Later();
                return;
            }
            if (window != _window && GetAncestor(window, 2) != _window) return;
            // Pulled by its edge: Explorer puts everything back at every step, and moving it again each time flickers. So Explorer's own arrangement shows until the mouse lets go.
            if (_pulled && !_sizing && GetWindowRect(_window, out RECT now) && (now.Width, now.Height) != (_before.Width, _before.Height))
            {
                _sizing = true;
                Rest();
            }
            if (_buttons!.MenuOpen && window == _window && what is Moved or MinimizeStart) _menu(_window, _buttons, null); // its menu would stay behind
            if (window == _window) OnWindow(what);
            else if (what == Created) { _parts.Remove(window); if (Of(window) != Part.Other) Changed(true); }
            else if (Of(window) != Part.Other) Changed(false);
        }
        catch (Exception e) { Log.Write(e); }

        void Changed(bool rebuilt)
        {
            if (_sizing || _column && !rebuilt)
            {
                Widen();
                _again = true;
                return;
            }
            Arrange();
            if (!rebuilt) { Later(); return; }
            _still!.Old();
            Closely(); // another folder: Explorer paints everything anew
        }
    }

    /// <summary>Windows tells of a change before it is done, and also of windows that then do not come to the front after all. So it counts which one is there.</summary>
    void WhoIsInFront()
    {
        IntPtr now = GetForegroundWindow();
        if (now == _window != _front)
        {
            _front = !_front;
            bool stood = _still!.Covers;
            _still.Drop();
            if (stood) Arrange();
            _buttons!.Front(_front);
            Closely(); // Explorer draws its title anew
        }
        if (!_buttons!.MenuOpen || _front || now == 0) return;
        GetWindowThreadProcessId(now, out uint owner);
        if (owner != Environment.ProcessId) _menu(_window, _buttons, null); // the menu itself is in front, too
    }

    void OnWindow(uint what)
    {
        _still!.Fit(Place());
        switch (what)
        {
            case PullStart:
                _pulled = true;
                GetWindowRect(_window, out _before);
                break;
            case PullEnd:
                _pulled = false;
                if (!_sizing) break;
                _sizing = false;
                // Explorer needs a moment to put it all together again. Until then the window shows as it was let go.
                _still.Old();
                Cover(true);
                _still.Own();
                Arrange();
                Settle();
                break;
            case Created or Named: break;
            default:
                int state = State();
                if (what == Moved && state == _state) break;
                _state = state;
                Arrange();
                Settle();
                break;
        }
    }

    /// <summary>1 is minimised, 2 full; 3 is the whole screen with F11, where a window has no title.</summary>
    int State()
    {
        const long WS_CAPTION = 0xC00000;
        return IsIconic(_window) ? 1 : (GetWindowLongPtr(_window, GWL_STYLE) & WS_CAPTION) != WS_CAPTION ? 3 : IsZoomed(_window) ? 2 : 0;
    }

    // ---- a new window ------------------------------------------------------------------------------

    /// <summary>
    /// When a window opens, Explorer first puts everything in its own places and paints it there. So nobody sees the window until all
    /// is where it belongs. Windows shows an opening window without the blur, so it comes up here instead.
    /// </summary>
    void Veil()
    {
        (_veiled, _made) = (true, Environment.TickCount64);
        Attribute(_window, 3, 1); // DWMWA_TRANSITIONS_FORCEDISABLED
        SetWindowLongPtr(_window, GWL_EXSTYLE, GetWindowLongPtr(_window, GWL_EXSTYLE) | LiveNative.WS_EX_LAYERED);
        Strength(0);
    }

    void Strength(double part) => LiveNative.SetLayeredWindowAttributes(_window, 0, (byte)Math.Round(255 * (_strength = part)), 2);

    void Appear(long now)
    {
        if (!IsWindowVisible(_window))
        {
            // Made ahead and kept for later. If TryMe were gone by then, nobody else would let it be seen.
            if (_kept || now - _made <= Kept) return;
            _kept = true;
            Strength(1);
            return;
        }
        if (_shown == 0)
        {
            _shown = now;
            Strength(0);
        }
        _moved = false;
        Arrange();
        bool late = IsIconic(_window) || now - _shown > Unseen, placed = late || !_moved && (_cut is not null || _bare);
        _tidy = late || placed && _parts.All(p => p.Value is Part.Other or Part.Rows or Part.Pull || !GetUpdateRect(p.Key, 0, false));
        if (placed && _rise == 0) _rise = Stopwatch.GetTimestamp();
    }

    void Rise()
    {
        long now = Stopwatch.GetTimestamp();
        Strength(Math.Min(_tidy ? 1 : Breath, _strength + Stopwatch.GetElapsedTime(_rise, now).TotalMilliseconds / FadeIn));
        _rise = now;
        if (_strength < 1) return;
        (_rise, _veiled) = (0, false);
        Unveil(_window);
    }

    static void Unveil(IntPtr window)
    {
        if ((GetWindowLongPtr(window, GWL_EXSTYLE) & LiveNative.WS_EX_LAYERED) == 0) return;
        LiveNative.SetLayeredWindowAttributes(window, 0, 255, 2);
        SetWindowLongPtr(window, GWL_EXSTYLE, GetWindowLongPtr(window, GWL_EXSTYLE) & ~LiveNative.WS_EX_LAYERED);
        Attribute(window, 3, 0);
    }

    /// <summary>
    /// This window is about to be closed. Windows takes the blur away first and then lets the window fade, so for a moment all that is
    /// behind it would show sharp and bright. Without that it is gone at once.
    /// </summary>
    public static void Leaving(IntPtr window)
    {
        Changing?.Invoke(window, true); // the round buttons of the others
        if (ClassName(window) != "CabinetWClass" || !IsDressed(window)) return;
        Closing[window] = Environment.TickCount64;
        Attribute(window, 3, 1);
    }

    // ---- again a little later ----------------------------------------------------------------------

    /// <summary>Explorer answers a change a little later and then stretches its title down again, black. For a moment it is looked after closely.</summary>
    void Settle()
    {
        Closely();
        Tick();
    }

    void Closely()
    {
        long now = Environment.TickCount64;
        (_fast, _slow) = (now + 150, now + 1200);
        Pace(10);
    }

    void Later()
    {
        _slow = Environment.TickCount64 + 1200;
        if (_pace == 0) Pace(100);
    }

    void Tick()
    {
        WhoIsInFront();
        if (_sizing) return;
        long now = Environment.TickCount64;
        bool over = OverTabs(), down = LeftButtonDown();
        if (over && down && !_down)
        {
            Likely(true);
            if (_still!.Ready) Cover(false);
        }
        else if (MayChange()) Likely();
        _down = down;
        _still!.Rest();
        if (Closing.TryGetValue(_window, out long since) && now - since > 1000 && Closing.TryRemove(_window, out _)) Attribute(_window, 3, 0); // it has stayed after all
        bool waits = _cut is null && !_bare && IsWindowVisible(_window) && !IsIconic(_window);
        if (now >= _slow && !waits && !_veiled && !_still.Covers)
        {
            // All is done. Only the strips are still looked after, as long as somebody works in the window: the first arrow key makes Explorer paint them again, and nothing tells of it.
            _waiting = 0;
            if (now >= _wiped + 90)
            {
                _wiped = now;
                Wipe(false);
            }
            Pace(over ? 10u : _front ? 100u : 0);
            return;
        }
        Frame(_window);
        Widen(); // the column may have been let go
        Bars();
        Wipe(true);
        if (_veiled && !_tidy) Appear(now);
        if (_veiled) Pace(IsWindowVisible(_window) ? 10u : 250);
        else if (now >= _fast) Pace(over ? 10u : now >= _slow ? 250u : 100);
        if (!waits) _waiting = 0;
        else if (_waiting == 0) _waiting = now;
        else if (now - _waiting > Patience)
        {
            // Without them it has no title buttons at all.
            _all.Unknown |= _rows != 0;
            LeaveAlone("its rows were not found");
        }
    }

    void Pace(uint milliseconds)
    {
        if (milliseconds == _pace) return;
        if (_timer != 0) KillTimer(0, _timer);
        _pace = milliseconds;
        _timer = milliseconds == 0 ? 0 : SetTimer(0, 0, milliseconds, 0);
    }

    // ---- while a tab is opened, changed or closed ----------------------------------------------------

    /// <summary>Where the window shows on the screen.</summary>
    RECT Place()
    {
        POINT corner = default;
        ClientToScreen(_window, ref corner);
        GetClientRect(_window, out RECT r);
        r = new RECT { Left = corner.X, Top = corner.Y, Right = corner.X + r.Right, Bottom = corner.Y + r.Bottom };
        var screen = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (IsZoomed(_window) && GetMonitorInfo(MonitorFromWindow(_window, 2 /* the nearest */), ref screen)) // its edges lie outside
            r = new RECT { Left = Math.Max(r.Left, screen.rcMonitor.Left), Top = Math.Max(r.Top, screen.rcMonitor.Top), Right = Math.Min(r.Right, screen.rcMonitor.Right), Bottom = Math.Min(r.Bottom, screen.rcMonitor.Bottom) };
        return r;
    }

    bool OverTabs()
    {
        if (!_front || _tabs < 2 || _bare || !GetCursorPos(out POINT p)) return false;
        POINT corner = default;
        ClientToScreen(_window, ref corner);
        if (p.Y < corner.Y || p.Y >= corner.Y + _plan.BandTop || p.X < corner.X + _plan.RowsLeft || !GetWindowRect(_window, out RECT all) || p.X >= all.Right) return false;
        int end = PlaceIn(_pull, _window).Left; // right of the tabs the window is pulled
        return end <= _plan.RowsLeft || p.X < corner.X + end;
    }

    /// <summary>A tab may be changed any moment, so there has to be a picture of the window.</summary>
    /// <param name="settled">Everything is in its place, even if it was not a moment ago.</param>
    void Likely(bool settled = false)
    {
        if (!_front || _bare || _veiled || _sizing || _cut is null) return;
        if (!settled && Environment.TickCount64 < _fast || PlaceIn(_rows, _window).Left < _plan.RowsLeft) return; // it would show something half done
        var last = new LASTINPUTINFO { Size = Marshal.SizeOf<LASTINPUTINFO>(), Time = (uint)Environment.TickCount };
        if (!settled) GetLastInputInfo(ref last);
        _still!.Soon(Place(), last.Time, () =>
        {
            Find();
            return _pages.Count == _tabs && _tabs != 0 && _pages[0] == _above && PlaceIn(_rows, _window).Left >= _plan.RowsLeft;
        });
    }

    /// <summary>The picture stands in front until Explorer is done.</summary>
    /// <param name="sure">A tab was opened, changed or closed, or there is only a first sign of it.</param>
    void Cover(bool sure)
    {
        if (_veiled || _sizing || _bare || !IsWindowVisible(_window) || !InFront()) return;
        _home = PlaceIn(_rows, _window).Left >= _plan.RowsLeft;
        _still!.Show(Place(), sure, !_home);
        Closely();
    }

    bool InFront()
    {
        IntPtr now = GetForegroundWindow();
        if (now == _window) return true;
        GetWindowThreadProcessId(now, out uint owner);
        return owner == Environment.ProcessId; // its menu
    }

    void Uncover()
    {
        _moved = false;
        Arrange();
        _still!.Look(!_moved && _cut is not null && _pages.Count != 0 && Filled(_pages[0]) && Painted(_pages[0]));
        if (_still.Covers) return;
        Arrange(); // the pages behind, and whatever has waited
        Later();
        if (MayChange()) Likely(true); // the next one may come at once
    }

    /// <summary>The pointer is over the tabs, or the key is held with which they are changed.</summary>
    bool MayChange() => OverTabs() || _tabs > 1 && _front && GetAsyncKeyState(0x11 /* Ctrl */) < 0;

    /// <summary>A new page shows for a moment before its files and its left column are in it, and is white until then.</summary>
    bool Filled(IntPtr page) => _files != 0 && IsChild(page, _files) && PlaceIn(_files, _window).Width > 0 && (_tree == 0 || IsChild(page, _tree));

    /// <summary>Nothing of a page still has to be painted.</summary>
    static bool Painted(IntPtr page)
    {
        bool all = true;
        EnumChildWindows(page, (h, _) => all = !IsWindowVisible(h) || !GetUpdateRect(h, 0, false), 0);
        return all && !GetUpdateRect(page, 0, false);
    }

    // ---- the parts of the window -------------------------------------------------------------------

    Part Of(IntPtr window)
    {
        if (_parts.TryGetValue(window, out Part part)) return part;
        string name = ClassName(window);
        return _parts[window] = name switch
        {
            "ShellTabWindowClass" => Part.Page,
            "SHELLDLL_DefView" => Part.Files,
            "SysTreeView32" => Part.Tree,
            "NamespaceTreeControl" or "DUIViewWndClassName" or "CtrlNotifySink" => Part.Between,
            "ScrollBar" => Part.Bar,
            "FileExplorer_FolderViewIsland" => Part.Island,
            "TITLE_BAR_SCAFFOLDING_WINDOW_CLASS" => Part.Pull,
            "ReBarWindow32" => Part.Old,
            _ when name.EndsWith("DesktopChildSiteBridge", StringComparison.Ordinal) && GetParent(window) == _window => Part.Rows,
            _ => Part.Other,
        };
    }

    bool Sort(IntPtr window, IntPtr _)
    {
        switch (Of(window))
        {
            case Part.Page: _pages.Add(window); break;
            case Part.Files when _files == 0 && IsWindowVisible(window): _files = window; break;
            case Part.Tree when _tree == 0 && IsWindowVisible(window): _tree = window; break;
            case Part.Rows when _rows == 0: _rows = window; break;
            case Part.Pull: _pull = window; break;
            case Part.Bar: _bars.Add(window); break;
            case Part.Island: _islands.Add(window); break;
            case Part.Old: _old = true; break;
        }
        return true;
    }

    void Find()
    {
        _pages.Clear();
        _bars.Clear();
        _islands.Clear();
        _rows = _pull = _files = _tree = 0;
        EnumChildWindows(_window, _each, 0);
    }

    int Px(double units) => (int)Math.Round(units * _scale);

    // ---- everything in its place -------------------------------------------------------------------

    void Arrange()
    {
        if (_sizing || _plain || _gone || IsIconic(_window)) return;
        Find();
        if (_old) { LeaveAlone("Control Panel"); return; }
        if (_pages.Count == 0) return;
        if (_tabs != 0 && (_pages.Count != _tabs || _pages[0] != _above))
        {
            Cover(true); // before anything is moved
            if (_pages.Count < _tabs && _pages[0] == _above) _still!.Own(); // one behind was closed: Explorer has nothing to arrange
        }
        (_tabs, _above) = (_pages.Count, _pages[0]);
        double scale = GetDpiForWindow(_window) / 96.0;
        if (scale != _scale) (_scale, _cut, _pullAt) = (scale, null, int.MinValue);
        GetClientRect(_window, out RECT room);
        int top = PlaceIn(_pages[0], _window).Top;
        if (top > _top) Clean(room.Right, top);
        (_top, _bare) = (top, State() == 3);
        if (_bare) { Bare(room); return; }
        bool tabs = _pages.Count > 1;
        int column = _files != 0 ? PlaceIn(_files, _window).Left : _tree != 0 ? PlaceIn(GetParent(_tree), _window).Right + Px(4) : 0;
        int actualHeight = _rows == 0 ? 0 : PlaceIn(_rows, _window).Height;
        bool rowsOk = _rows != 0 && ExplorerPlan.MatchesRowsHeight(actualHeight, scale);
        ExplorerPlan plan = _plan = ExplorerPlan.Folded(scale, tabs, _all.Toolbar, column, IsZoomed(_window) ? Outside() : null, rowsOk ? actualHeight : null);
        if (!rowsOk)
        {
            // A new window gets its rows a moment later. The page already goes to its place, so that nothing jumps when they are there.
            if (_cut is null) Pages();
            Widen();
            return;
        }
        if (_still!.Covers)
        {
            bool home = PlaceIn(_rows, _window).Left >= plan.RowsLeft;
            if (!home && _home) _still.Own(); // from their place back into Explorer's: this belongs to the tab that has just changed
            _home = home;
            if (_still.Waits) return;
        }
        if (_cut != (plan.CutFrom, plan.CutTo)) Cut(plan);
        if (Put(_rows, plan.RowsLeft, plan.RowsTop, room.Right - plan.RowsLeft, actualHeight)) Count();
        Pages();
        Pull(tabs, plan.RowsLeft, room.Right);
        _buttons!.Place(plan, scale);
        if (GetWindow(_window, 5 /* the uppermost child */) != _buttons.Window) _buttons.Raise();
        Widen();
        Bars();
        Islands();
        Strips();
        Wipe(true);

        void Pages()
        {
            foreach (IntPtr page in _pages)
                if (page == _pages[0] || !_still!.Covers) // those behind can wait
                    Put(page, 0, plan.PageTop, room.Right, room.Bottom - plan.PageTop);
        }
    }

    /// <summary>With F11 Explorer folds its rows away and shows nothing but the page. So it stays, only in glass.</summary>
    void Bare(RECT room)
    {
        if (_cut is not null) SetWindowRgn(_rows, 0, true);
        _cut = null;
        if (_rows != 0) Put(_rows, 0, 0, room.Right, 0);
        foreach (IntPtr page in _pages) Put(page, 0, 0, room.Right, room.Bottom);
        _buttons!.Hide();
        Widen();
        Bars();
        Islands();
        Strips();
        Wipe(true);
    }

    /// <summary>Where the page has stood until now, its last picture stays in the window. Behind Explorer's own rows it is hidden, behind glass it is not.</summary>
    void Clean(int width, int height)
    {
        IntPtr dc = GetDCEx(_window, 0, 2 /* DCX_CACHE */);
        var strip = new RECT { Right = width, Bottom = height };
        FillRect(dc, ref strip, GetStockObject(4 /* BLACK_BRUSH: with no strength at all */));
        _ = ReleaseDC(_window, dc);
        // Explorer may have moved the page under the brush.
        foreach (IntPtr page in _pages) if (PlaceIn(page, _window).Top < height) RedrawWindow(page, 0, 0, 0x85); // RDW_INVALIDATE | ERASE | ALLCHILDREN
    }

    /// <summary>So much of a window in the whole screen lies above the place that Windows gives it, under the Menu Bar.</summary>
    int Outside()
    {
        POINT top = default;
        ClientToScreen(_window, ref top);
        var screen = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(MonitorFromWindow(_window, 2 /* the nearest */), ref screen) ? Math.Clamp(screen.rcWork.Top - top.Y, 0, Px(16)) : 0;
    }

    bool Put(IntPtr window, int x, int y, int width, int height)
    {
        RECT r = PlaceIn(window, _window);
        if ((r.Left, r.Top, r.Width, r.Height) == (x, y, width, height)) return false;
        _moved = true;
        return SetWindowPos(window, 0, x, y, width, height, Quiet);
    }

    /// <summary>An Explorer that always puts its rows back would never come to rest. Then it has its way.</summary>
    void Count()
    {
        long second = Environment.TickCount64 / 1000;
        if (second != _second) (_second, _moves) = (second, 0);
        if (++_moves > 250 && !LeftButtonDown()) LeaveAlone("it moves its rows back again and again");
    }

    /// <summary>Only the wanted rows stay. The cut is far wider than any window, so that it lasts when the width changes.</summary>
    void Cut(ExplorerPlan plan)
    {
        _cut = (plan.CutFrom, plan.CutTo);
        SetWindowRgn(_rows, CreateRectRgn(0, plan.CutFrom, 20000, plan.CutTo), true);
    }

    /// <summary>Explorer's own arrangement, only without the rows that are not wanted.</summary>
    void Rest()
    {
        if (_rows == 0 || _cut is null) return;
        ExplorerPlan plan = ExplorerPlan.Resizing(_scale, _pages.Count > 1, _all.Toolbar);
        if (_cut != (plan.CutFrom, plan.CutTo)) Cut(plan);
        _buttons!.Place(plan, _scale);
    }

    /// <summary>An unseen window over all others, by which the window is pulled beside its tabs. Without the tabs it would cover the address.</summary>
    void Pull(bool tabs, int left, int right)
    {
        if (_pull == 0) return;
        RECT r = PlaceIn(_pull, _window);
        if (!tabs)
        {
            if (r.Width != 0 || r.Height != 0) SetWindowPos(_pull, 0, 0, 0, 0, 0, Quiet);
            _pullAt = int.MinValue;
        }
        else if (r.Width > 0 && (r.Left != _pullAt || left != _pullBy))
        {
            int tabsEnd = r.Left == _pullAt ? _pullAt - _pullBy : r.Left; // Explorer has put it there, counted from the edge of the window
            (_pullAt, _pullBy) = (tabsEnd + left, left);
            SetWindowPos(_pull, 0, _pullAt, r.Top, Math.Max(0, right - _pullAt), r.Height, Quiet);
        }
    }

    /// <summary>The left column is made so much wider that its solid scroll bar lies outside. The wheel still scrolls it.</summary>
    void Widen()
    {
        if (_tree == 0) return;
        IntPtr parent = GetParent(_tree);
        GetClientRect(parent, out RECT room);
        RECT r = PlaceIn(_tree, parent);
        int width = room.Right + ((GetWindowLongPtr(_tree, GWL_STYLE) & 0x200000 /* WS_VSCROLL */) != 0 ? Px(17) : 0);
        if ((r.Width, r.Height) == (width, room.Bottom))
        {
            _wide = (_tree, room.Right);
            return;
        }
        _moved = true;
        if (width > room.Right)
        {
            // While something is being pulled, Explorer paints this bar at every step and is too busy to make the column wider in between.
            IntPtr dc = GetWindowDC(_tree);
            var bar = new RECT { Left = r.Width - Px(17), Right = r.Width, Bottom = r.Height };
            FillRect(dc, ref bar, Ground);
            _ = ReleaseDC(_tree, dc);
        }
        // It would be done a step too late, with a size that is no longer right, and beside or below the column there would be white.
        if (_sizing) return;
        _column = _wide.Tree == _tree && _wide.Room != room.Right && LeftButtonDown();
        if (_column) return;
        _wide = (_tree, room.Right);
        SetWindowPos(_tree, 0, 0, 0, width, room.Bottom, 0x0002 | Quiet);
    }

    /// <summary>As long as the left column is pulled wider or narrower: Explorer paints its scroll bar only after it has told of a step, so it is painted over again and again.</summary>
    void Follow()
    {
        if (!LeftButtonDown())
        {
            _column = false;
            Arrange();
            Settle();
            return;
        }
        if (_again) Arrange();
        _again = false;
        Widen();
        Thread.SpinWait(2000);
    }

    /// <summary>The strips by which the parts of the page are made wider: right of the left column, and left of the preview.</summary>
    void Strips()
    {
        _strips.Clear();
        _page = _files != 0 ? GetParent(GetParent(_files)) : _tree != 0 ? GetParent(GetParent(GetParent(_tree))) : 0;
        if (_page == 0) return;
        var parts = new List<RECT>();
        IntPtr part = GetWindow(_page, 5 /* the uppermost child */);
        for (int i = 0; part != 0 && i < 50; i++, part = GetWindow(part, 2 /* the one below */))
            if (Of(part) == Part.Between && IsWindowVisible(part) && PlaceIn(part, _page) is { Width: > 0 } place) parts.Add(place);
        _strips.AddRange(ExplorerPlan.Strips(parts, Px(12)));
    }

    /// <summary>They are solid grey. Painted over in the way of the column and the files they are glass like them, and can still be pulled.</summary>
    /// <param name="all">Also those that look right, for a part of them may have been painted anew.</param>
    void Wipe(bool all)
    {
        if (_strips.Count == 0 || !IsWindow(_page)) return;
        IntPtr dc = GetDC(_page);
        foreach (RECT strip in _strips)
        {
            int x = (strip.Left + strip.Right) / 2;
            bool Glass(int y) => GetPixel(dc, x, y) == FilesGround;
            if (!all && Glass(strip.Top + 2) && Glass((strip.Top + strip.Bottom) / 2) && Glass(strip.Bottom - 3)) continue;
            RECT whole = strip;
            FillRect(dc, ref whole, Ground); // GDI leaves the strength of a colour at nothing, so it only lights the glass up
        }
        ReleaseDC(_page, dc);
    }

    // ---- scroll bars, and the page called Home -------------------------------------------------------

    void Bars()
    {
        foreach (IntPtr bar in _bars)
        {
            if (!IsWindowVisible(bar)) continue;
            // Looked at each time: a bar that has not painted itself yet has the colour of the files there. When Explorer is busy, that can take a while.
            uint? seen = Beside(bar);
            if (seen == FilesGround)
            {
                if (_blank++ < 100) Later();
                seen = null;
            }
            uint ground = seen ?? _all.BarGround;
            if (ground == 0) continue;
            _all.BarGround = ground;
            if ((GetWindowLongPtr(bar, GWL_EXSTYLE) & LiveNative.WS_EX_LAYERED) != 0) Under(bar); // until then it would be painted over the bar itself
            GetClientRect(bar, out RECT r);
            var shape = (r.Right, r.Bottom, ground);
            if (_shapes.TryGetValue(bar, out var was) && was == shape) continue;
            _shapes[bar] = shape;
            _blank = 0;
            _buttons!.Bar(bar, ground);
            Closely();
        }
        foreach (IntPtr old in _shapes.Keys) if (!IsWindow(old)) _shapes.Remove(old);
    }

    /// <summary>The colour of a scroll bar beside its handle, the same at three places.</summary>
    static uint? Beside(IntPtr bar)
    {
        GetClientRect(bar, out RECT r);
        if (r.Right < 6 || r.Bottom < 6) return null;
        bool upright = r.Bottom > r.Right;
        int along = upright ? r.Bottom : r.Right;
        IntPtr dc = GetDC(bar);
        uint At(int place) => upright ? GetPixel(dc, 1, place) : GetPixel(dc, place, 1);
        uint a = At(along / 4), b = At(along / 2), c = At(along * 3 / 4);
        ReleaseDC(bar, dc);
        return a == b && b == c && a is not (0 or 0xFFFFFFFF) ? a : null;
    }

    /// <summary>
    /// What shows through a scroll bar without its ground. Explorer never paints there, so it is made like the files beside it, with the
    /// row that has the names of the columns going on to the edge of the window.
    /// </summary>
    void Under(IntPtr bar)
    {
        IntPtr room = GetParent(bar), files = GetParent(room);
        RECT r = PlaceIn(bar, room);
        int head = r.Height > r.Width ? Head(files, PlaceIn(bar, files)) : 0;
        IntPtr dc = GetDCEx(room, 0, 2 /* DCX_CACHE: without leaving out the bar */);
        FillRect(dc, ref r, Ground);
        if (head > 0)
        {
            // GDI has no strength for a colour, but it copies the one of a picture.
            using var one = new GdiPicture(1, 1);
            one.Pixels[0] = 0xFF191919;
            SetStretchBltMode(dc, 3 /* COLORONCOLOR */);
            StretchBlt(dc, r.Left, r.Top, r.Width, head, one.Dc, 0, 0, 1, 1, Copy);
        }
        _ = ReleaseDC(room, dc);
    }

    /// <summary>How high the row with the names of the columns is, beside this scroll bar. It is solid, also between the letters; the files have glass.</summary>
    static int Head(IntPtr files, RECT bar)
    {
        const int Wide = 32, High = 96;
        if (bar.Left < Wide) return 0;
        using var beside = new GdiPicture(Wide, High);
        IntPtr dc = GetDC(files);
        BitBlt(beside.Dc, 0, 0, Wide, High, dc, bar.Left - Wide, bar.Top, Copy);
        _ = ReleaseDC(files, dc);
        Span<uint> pixels = beside.Pixels;
        for (int y = 0; y < High; y++)
        {
            bool solid = false;
            foreach (uint pixel in pixels.Slice(y * Wide, Wide)) solid |= pixel >> 24 == 255;
            if (!solid) return y;
        }
        return 0;
    }

    /// <summary>Home is solid in Explorer, so it is made a little see-through as a whole. In the Gallery that would fade the photos.</summary>
    void Islands()
    {
        foreach (IntPtr island in _islands)
        {
            IntPtr page = island;
            while (page != 0 && Of(page) != Part.Page) page = GetParent(page);
            byte solid = page != 0 && ExplorerGlass.HomeName.Value is { } home && WindowTitle(page) == home ? HomeSolid : (byte)255;
            if (_solid.TryGetValue(island, out byte was) ? was == solid : solid == 255) continue;
            _solid[island] = solid;
            SetWindowLongPtr(island, GWL_EXSTYLE, GetWindowLongPtr(island, GWL_EXSTYLE) | LiveNative.WS_EX_LAYERED);
            LiveNative.SetLayeredWindowAttributes(island, 0, solid, 2);
        }
    }

    // ---- glass -------------------------------------------------------------------------------------

    /// <summary>One layer of dark glass under the whole window, and no title buttons of Windows.</summary>
    static void Dress(IntPtr window)
    {
        SetWindowLongPtr(window, GWL_STYLE, GetWindowLongPtr(window, GWL_STYLE) & ~WS_SYSMENU);
        Frame(window);
        if (IsWindowVisible(window)) _ = DwmFlush(); // the glass first, or all behind it would shine through for a moment
        Attribute(window, 38, 1); // no ground of Windows' own
        SeeThrough(window, true);
        Attribute(window, 34, 0x8C8480); // a soft light edge
        SetWindowPos(window, 0, 0, 0, 0, 0, 0x4037); // SWP_FRAMECHANGED: Windows looks at the title buttons again
        Frame(window);
    }

    /// <summary>What does not last. The glass is among it: put on before the window has shown for the first time, it is dark but not blurred.</summary>
    static void Frame(IntPtr window)
    {
        Accent(window, 4, (uint)Math.Round(Tint * 255) << 24 | 0x141012);
        long style = GetWindowLongPtr(window, GWL_STYLE);
        if ((style & WS_SYSMENU) != 0) SetWindowLongPtr(window, GWL_STYLE, style & ~WS_SYSMENU);
        var none = new MARGINS();
        DwmExtendFrameIntoClientArea(window, ref none);
    }

    /// <summary>Whether a TryMe that is gone has left its look on this window: no title buttons, or rows that are cut.</summary>
    public static bool IsDressed(IntPtr window)
    {
        if ((GetWindowLongPtr(window, GWL_STYLE) & WS_SYSMENU) == 0) return true;
        bool cut = false;
        EnumChildWindows(window, (h, _) => !(cut = IsRows(h, window) && GetWindowRgnBox(h, out RECT _) != 0), 0);
        return cut;
    }

    static bool IsRows(IntPtr child, IntPtr window) => ClassName(child).EndsWith("DesktopChildSiteBridge", StringComparison.Ordinal) && GetParent(child) == window;

    /// <summary>The window as Explorer makes it. This has to work without anything known about what was done to it.</summary>
    public static void Undress(IntPtr window)
    {
        Unveil(window);
        Accent(window, 0, 0);
        SeeThrough(window, false);
        Attribute(window, 38, 4);
        Attribute(window, 34, -1);
        SetWindowLongPtr(window, GWL_STYLE, GetWindowLongPtr(window, GWL_STYLE) | WS_SYSMENU);
        EnumChildWindows(window, (h, _) =>
        {
            if (IsRows(h, window)) SetWindowRgn(h, 0, true);
            else if (ClassName(h) is "ScrollBar" or "FileExplorer_FolderViewIsland" && (GetWindowLongPtr(h, GWL_EXSTYLE) & LiveNative.WS_EX_LAYERED) != 0)
            {
                LiveNative.SetLayeredWindowAttributes(h, 0, 255, 2);
                SetWindowLongPtr(h, GWL_EXSTYLE, GetWindowLongPtr(h, GWL_EXSTYLE) & ~LiveNative.WS_EX_LAYERED);
                InvalidateRect(h, 0, true);
            }
            return true;
        }, 0);
        SendMessageTimeout(window, 0x031E /* WM_DWMCOMPOSITIONCHANGED */, 0, 0, SMTO_ABORTIFHUNG, 500, out _);
        if (IsIconic(window)) return; // it arranges itself when it comes back up
        // Explorer arranges everything itself as soon as the size is another.
        GetWindowRect(window, out RECT r);
        SetWindowPos(window, 0, 0, 0, r.Width - 1, r.Height, 0x4036); // SWP_ASYNCWINDOWPOS | FRAMECHANGED | NOACTIVATE | NOZORDER | NOMOVE
        SetWindowPos(window, 0, 0, 0, r.Width, r.Height, 0x4036);
    }

    static void SeeThrough(IntPtr window, bool on)
    {
        IntPtr nowhere = on ? CreateRectRgn(0, 0, -1, -1) : 0;
        var blur = new DWM_BLURBEHIND { Flags = on ? 3 : 1, On = on ? 1 : 0, Region = nowhere };
        DwmEnableBlurBehindWindow(window, ref blur);
        if (nowhere != 0) DeleteObject(nowhere);
    }

    static void Attribute(IntPtr window, int which, int value) => LiveNative.DwmSetWindowAttribute(window, which, ref value, sizeof(int));

    static unsafe void Accent(IntPtr window, int state, uint colour)
    {
        var accent = new ACCENTPOLICY { State = state, Colour = colour };
        var data = new COMPOSITIONDATA { Attribute = 19, Data = &accent, Size = sizeof(ACCENTPOLICY) };
        SetWindowCompositionAttribute(window, ref data);
    }

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public int Size; public uint Time; }
    [StructLayout(LayoutKind.Sequential)] struct MARGINS { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct DWM_BLURBEHIND { public int Flags, On; public IntPtr Region; public int Maximized; }
    [StructLayout(LayoutKind.Sequential)] struct ACCENTPOLICY { public int State, Flags; public uint Colour; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] unsafe struct COMPOSITIONDATA { public int Attribute; public ACCENTPOLICY* Data; public nint Size; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO last);
    [DllImport("user32.dll")] static extern bool IsChild(IntPtr parent, IntPtr window);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr window, ref COMPOSITIONDATA data);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref MARGINS margins);
    [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr window, ref DWM_BLURBEHIND blur);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, EnumWindowsProc each, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out RECT r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref POINT p);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(IntPtr window, out RECT box);
    [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr window, IntPtr r, bool erase);
    [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr window, IntPtr r, bool erase);
    [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window, IntPtr r, IntPtr region, uint how);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dc, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, uint how);
    [DllImport("gdi32.dll")] static extern IntPtr CreateSolidBrush(uint colour);
    [DllImport("user32.dll")] static extern int FillRect(IntPtr dc, ref RECT r, IntPtr brush);
    [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int which);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dc, int x, int y, int width, int height, IntPtr from, int fromX, int fromY, int fromWidth, int fromHeight, uint how);
    [DllImport("user32.dll")] static extern IntPtr GetDCEx(IntPtr window, IntPtr region, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr window);
    [DllImport("user32.dll")] static extern int GetMessageW(out LiveNative.MSG m, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, IntPtr id);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}
