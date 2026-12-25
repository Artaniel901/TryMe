using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// The round buttons of File Explorer in the windows of all other programs (<see cref="ButtonCover"/>). This keeper only finds the
/// windows and asks where their own buttons are. A program that does not tell keeps what it has. Games, and programs that belong to
/// an administrator, are left alone altogether.
/// </summary>
/// <param name="other">Whether a window gets its buttons from somebody else, like those of File Explorer in glass.</param>
internal sealed class AppButtons(Func<IntPtr, bool> other) : IDisposable
{
    const uint Come = 0x8001, Again = 0x8002, Where = 0x8003, WM_QUIT = 0x12, WM_TIMER = 0x113, WM_NCHITTEST = 0x84, Shown = 0x8002, Uncloaked = 0x8018;
    const int Patience = 500, Answer = 100, Often = 2000;
    static readonly int[] Looks = [270, 330, 600, 1300, 2500]; // a new window is looked at when it has zoomed in, then again until its buttons are found

    enum May { Now, Later, Never }

    readonly ConcurrentDictionary<IntPtr, ButtonCover> _covers = new();
    readonly HashSet<IntPtr> _never = new();
    readonly Dictionary<IntPtr, (IntPtr Window, int Look)> _soon = new(); // by timer
    readonly Dictionary<string, bool> _games = new(StringComparer.OrdinalIgnoreCase);
    readonly List<IntPtr> _parts = new();
    IntPtr _front, _again, _late, _watch, _dwm;
    int _looks;
    uint _input;
    bool _glass, _silent, _refused;
    Thread? _keeper, _former;
    volatile uint _thread;

    /// <summary>Somebody makes a window fill the screen or go back, with the green button.</summary>
    public event Action<IntPtr>? Filled;

    // ---- on and off --------------------------------------------------------------------------------

    /// <param name="glass">Whether File Explorer is in glass and so has its own.</param>
    public void Set(bool on, bool glass)
    {
        on &= !System.Windows.SystemParameters.HighContrast;
        bool changed = glass != _glass;
        _glass = glass;
        if (on && _keeper is null) Start();
        else if (!on) Stop();
        else if (changed) Tell(Again, 0);
    }

    void Start()
    {
        _former?.Join(); // two at once would use the same lists
        using var ready = new ManualResetEventSlim();
        _keeper = new Thread(() => Keep(ready), 256 * 1024) { IsBackground = true, Name = "Round buttons of all" };
        _keeper.Start();
        ready.Wait();
    }

    public void Stop()
    {
        if (_keeper is null) return;
        PostThreadMessageW(_thread, WM_QUIT, 0, 0);
        _thread = 0;
        _keeper.Join(Patience);
        (_former, _keeper) = (_keeper, null);
        ButtonCover[] all = [.. _covers.Values];
        foreach (ButtonCover one in all) one.Close();
        long until = Environment.TickCount64 + Patience;
        foreach (ButtonCover one in all) one.Wait((int)Math.Max(0, until - Environment.TickCount64));
        _covers.Clear();
    }

    public void Dispose() => Stop();

    bool Off => _thread != GetCurrentThreadId();

    /// <summary>Windows has other colours.</summary>
    public void Renew() => Tell(Again, 1);

    /// <summary>The screen has another size or scaling now.</summary>
    public void Rescaled() => Tell(Again, 2);

    /// <summary>A window of any program was opened.</summary>
    public void OnCreated(IntPtr window) => Tell(Come, window);

    /// <summary>The buttons of this window may be somewhere else now.</summary>
    /// <param name="moved">The window is, so another one may be seen there now.</param>
    public void Ask(IntPtr window, bool moved = false) => Tell(Where, window, moved ? 1 : 0);

    public void Filling(IntPtr window) => Filled?.Invoke(window);

    /// <summary>TryMe itself is about to change this window, or to close it.</summary>
    public void Changing(IntPtr window, bool closes)
    {
        if (_covers.TryGetValue(window, out ButtonCover? cover)) cover.InOneStep(closes);
    }

    public void Gone(IntPtr window, ButtonCover cover) => _covers.TryRemove(new KeyValuePair<IntPtr, ButtonCover>(window, cover));

    void Tell(uint what, IntPtr window, IntPtr more = 0)
    {
        if (_thread is not 0 and var keeper) PostThreadMessageW(keeper, what, window, more);
    }

    // ---- finding the windows -------------------------------------------------------------------------

    void Keep(ManualResetEventSlim ready)
    {
        var hooks = new List<IntPtr>();
        WinEventProc heard = (_, what, window, thing, child, _, _) =>
        {
            try
            {
                if (what == EVENT_SYSTEM_FOREGROUND)
                {
                    // Windows tells of a change before it is done, and also of windows that then do not come to the front after all
                    Front();
                    if (_again == 0) _again = SetTimer(0, 0, 50, 0);
                    _looks = 6;
                }
                else if (thing != 0 || child != 0) return;
                else if (what == Shown) foreach (ButtonCover cover in _covers.Values) cover.Hung();
                else if (Suits(window)) Soon(window, 0); // on this desktop again, or a program from the Store has started
            }
            catch (Exception e) { Log.Write(e); }
        };
        try
        {
            LiveNative.PeekMessageW(out _, 0, 0, 0, 0); // from now on it can be told something
            _thread = GetCurrentThreadId();
            ready.Set();
            hooks.Add(SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, heard, 0, 0, WINEVENT_OUTOFCONTEXT));
            hooks.Add(SetWinEventHook(Uncloaked, Uncloaked, 0, heard, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS));
            Dwm(heard, hooks);
            _front = GetForegroundWindow();
            _watch = SetTimer(0, 0, Often, 0);
            All();
            while (GetMessageW(out LiveNative.MSG m, 0, 0, 0) > 0)
                switch (m.Message)
                {
                    case Come:
                        _never.Remove(m.W); // an old number can come back
                        Soon(m.W, 0);
                        break;
                    case Again:
                        _never.Clear();
                        All();
                        if (m.W == 0) break;
                        foreach (var (window, cover) in _covers)
                        {
                            if (m.W == 1) cover.Recolour(); // what was seen just now may still be the old colour
                            Soon(window, 2); // a program needs a moment to paint itself in another one, or in another size
                        }
                        KillTimer(0, _late);
                        _late = SetTimer(0, 0, 3000, 0); // and some need longer
                        break;
                    case Where:
                        Look(m.W, 0);
                        if (m.L != 0) foreach (var (window, cover) in _covers) if (cover.Unseen) Soon(window, 0);
                        break;
                    case WM_TIMER when m.W == _again:
                        Front();
                        if (--_looks > 0) break;
                        KillTimer(0, _again);
                        _again = 0;
                        break;
                    case WM_TIMER when m.W == _late:
                        KillTimer(0, _late);
                        _late = 0;
                        foreach (var (window, cover) in _covers)
                        {
                            cover.Doubt(); // if another window lies over it now, it is looked at when that is gone
                            Look(window, 0);
                        }
                        break;
                    case WM_TIMER when m.W == _watch: Watch(heard, hooks); break;
                    case WM_TIMER when _soon.Remove(m.W, out var soon):
                        KillTimer(0, m.W);
                        Look(soon.Window, soon.Look);
                        break;
                    default: LiveNative.DispatchMessageW(ref m); break;
                }
        }
        catch (Exception e) { Log.Write(e); }
        finally
        {
            ready.Set();
            foreach (IntPtr hook in hooks) UnhookWinEvent(hook);
            foreach (IntPtr timer in _soon.Keys.Append(_again).Append(_late).Append(_watch)) KillTimer(0, timer);
            _soon.Clear();
            _again = _late = _watch = _dwm = 0;
            GC.KeepAlive(heard);
        }
    }

    void All()
    {
        var all = new List<IntPtr>();
        EnumWindows((h, _) => { if (IsWindowVisible(h) && Suits(h)) all.Add(h); return true; }, 0);
        foreach (IntPtr window in all) if (!Off) Look(window, 0);
    }

    static bool Suits(IntPtr window) => RoundPlan.Suits(GetWindowLongPtr(window, GWL_STYLE), GetWindowLongPtr(window, GWL_EXSTYLE), ClassName(window));

    void Front()
    {
        IntPtr now = GetForegroundWindow();
        if (now == _front) return;
        foreach (IntPtr window in new[] { _front, now }) Soon(window, 0); // a dialog is not told of when it opens; and in front the title row can have another colour
        _front = now;
        foreach (var (window, cover) in _covers)
        {
            if (!IsWindow(window)) cover.Close();
            else if (cover.Active != (window == now)) cover.Front();
            if (cover.Unseen) Soon(window, 0); // perhaps what stood before it is gone
        }
    }

    /// <summary>
    /// A program can change its title row while its window stays as it is, and Windows tells nobody: an editor whose text is made
    /// larger, or one that installs something and cannot be closed until that is done. So the window in front is looked at now and
    /// then, as long as somebody is there.
    /// </summary>
    void Watch(WinEventProc heard, List<IntPtr> hooks)
    {
        var last = new LASTINPUTINFO { Size = Marshal.SizeOf<LASTINPUTINFO>() };
        GetLastInputInfo(ref last);
        if (last.Time == _input) return;
        _input = last.Time;
        Dwm(heard, hooks);
        if (_covers.ContainsKey(_front)) Look(_front, 0);
    }

    /// <summary>
    /// Dwm.exe shows everything on the screen. The only windows of its own that it shows are the stand-ins for those whose programs
    /// hang; what happens to such a window itself is told when its program is back. When Windows had to start it again, it knows
    /// nothing of our live pictures any more, so all is made anew.
    /// </summary>
    void Dwm(WinEventProc heard, List<IntPtr> hooks)
    {
        if (IsWindow(_dwm)) return;
        _dwm = FindWindowExW(0, 0, "Dwm", null);
        if (_dwm == 0) return; // not yet
        GetWindowThreadProcessId(_dwm, out uint process);
        hooks.Add(SetWinEventHook(Shown, Shown, 0, heard, process, 0, WINEVENT_OUTOFCONTEXT));
        foreach (var (window, cover) in _covers)
        {
            cover.Close();
            Soon(window, 1);
        }
    }

    /// <summary>Look at a window in a moment.</summary>
    void Soon(IntPtr window, int look)
    {
        if (window == 0 || _never.Contains(window) || _soon.Values.Any(s => s.Window == window)) return;
        IntPtr timer = SetTimer(0, 0, (uint)Looks[look], 0);
        if (timer != 0) _soon[timer] = (window, look);
    }

    void Look(IntPtr window, int look)
    {
        try
        {
            _silent = _refused = false;
            if (Off || !IsWindow(window) || _never.Contains(window) || IsIconic(window)) return;
            bool covered = _covers.TryGetValue(window, out ButtonCover? cover);
            if (covered && other(window))
            {
                cover!.Close();
                Soon(window, 1); // the other one may still leave it alone
                return;
            }
            TitleRow? row = null;
            uint process = 0, thread = 0;
            May may = covered ? May.Now : Allowed(window, out process, out thread);
            if (may == May.Now) row = Row(window, cover?.Buttons);
            if (Off) return; // in the meantime
            if (_refused || may == May.Never)
            {
                if (_never.Count > 500) _never.RemoveWhere(w => !IsWindow(w));
                _never.Add(window);
                cover?.Close();
            }
            else if (covered)
            {
                if (row is not null || !_silent && look > 0) cover!.Take(row); // one that suddenly has none is asked once more before that counts
                if (row is null && look + 1 < Looks.Length) Soon(window, look + 1);
            }
            else if (row is not null)
            {
                cover = new ButtonCover(window, process, thread, row, this);
                _covers[window] = cover;
                cover.Start();
            }
            else if (look + 1 < Looks.Length && IsWindowVisible(window) && Suits(window)) Soon(window, look + 1);
        }
        catch (Exception e) { Log.Write(e); }
    }

    /// <param name="process">The one that tells of the window, and its <paramref name="thread"/>; 0 means all of them.</param>
    May Allowed(IntPtr window, out uint process, out uint thread)
    {
        thread = GetWindowThreadProcessId(window, out process);
        if (!IsWindowVisible(window) || !Suits(window) || other(window) || DwmGetWindowAttribute(window, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return May.Later;
        if (Program(process) is not { } program) return May.Never;
        if (!_games.TryGetValue(program, out bool game)) _games[program] = game = RoundPlan.IsGame(program, KnownGames());
        if (game) return May.Never;
        // A console names the program that runs in it, but it is another one that tells of its window.
        if (ClassName(window) == "ConsoleWindowClass") (process, thread) = (ConsoleHost(process), 0);
        return process == 0 ? May.Never : May.Now;
    }

    /// <summary>The path of a program, or nothing if Windows keeps it to itself.</summary>
    static string? Program(uint process)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process);
        if (handle == 0) return null;
        var path = new StringBuilder(1024);
        uint size = (uint)path.Capacity;
        bool told = QueryFullProcessImageName(handle, 0, path, ref size);
        CloseHandle(handle);
        return told ? path.ToString() : null;
    }

    static uint ConsoleHost(uint process)
    {
        IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, process);
        if (handle == 0) return 0;
        int failed = NtQueryInformationProcess(handle, 49 /* ProcessConsoleHostProcess */, out IntPtr host, IntPtr.Size, 0);
        CloseHandle(handle);
        return failed == 0 ? (uint)(host & ~3) : 0;
    }

    /// <summary>What Windows itself takes for games, of all that ever ran on this PC.</summary>
    static HashSet<string> KnownGames()
    {
        var all = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using RegistryKey? games = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
        foreach (string name in games?.GetSubKeyNames() ?? [])
        {
            using RegistryKey? game = games!.OpenSubKey(name);
            if (game?.GetValue("MatchedExeFullPath") is string path) all.Add(path);
        }
        return all;
    }

    // ---- where its buttons are ---------------------------------------------------------------------

    /// <summary>The title row of a window; nothing if it has no buttons, or if it does not say so just now (<see cref="_silent"/>).</summary>
    /// <param name="known">Where its buttons were when it was last looked at.</param>
    TitleRow? Row(IntPtr window, TitleButtons? known)
    {
        if (!GetWindowRect(window, out RECT whole) || DwmGetWindowAttribute(window, 9 /* what shows of it */, out RECT shown, 16) != 0) return null;
        bool full = IsZoomed(window);
        double scale = Scale(window);
        TitleButtons? buttons;
        if (ByItself(window, shown, scale))
        {
            var (dx, dy) = RenderShift(window, scale);
            TitleButtons? baseKnown = known is { } k && (dx != 0 || dy != 0) ? RoundPlan.Shifted(k, -dx, -dy) : known;
            buttons = RoundPlan.OfProgram((x, y) => Told(window, x, y), shown, scale, baseKnown, out bool sure);
            if (buttons is { } shifted && (dx != 0 || dy != 0)) buttons = RoundPlan.Shifted(shifted, dx, dy);
            if (!sure) _silent = true;
            else if (buttons is null && !_silent && !_refused) buttons = FromPicture(window, whole, shown, scale);
        }
        else
        {
            Told(window, shown.Right - 20, shown.Top + 20); // this only shows whether the program can be told anything at all
            buttons = OfWindows(window, whole, shown, scale, Dead(window));
        }
        if (!GetWindowRect(window, out RECT now) || !RoundPlan.Same(whole, now)) _silent = true; // it is being moved, so what it told is not true any more
        if (buttons is not { } b || _silent) return null;
        RECT painted = shown with { Right = Math.Min(shown.Right, b.Right) };
        return new TitleRow(b, whole, shown, scale, full, GetForegroundWindow() == window, Light(window, RoundPlan.Free(RoundPlan.Patch(b, scale), painted), b.Middle));
    }

    /// <summary>Offset of a Chromium D3D child surface relative to the client origin (non-zero in themed maximised Chrome).</summary>
    static (int X, int Y) RenderShift(IntPtr window, double scale)
    {
        IntPtr d3d = FindWindowExW(window, 0, "Intermediate D3D Window", null);
        if (d3d == 0 || !IsWindowVisible(d3d) || !GetWindowRect(d3d, out RECT child)) return (0, 0);
        POINT origin = default;
        ClientToScreen(window, ref origin);
        int dx = child.Left - origin.X, dy = child.Top - origin.Y, limit = (int)Math.Ceiling(24 * scale);
        return Math.Abs(dx) <= limit && Math.Abs(dy) <= limit ? (dx, dy) : (0, 0);
    }

    /// <summary>Fallback for custom title bars (such as Electron/VS Code) that paint standard buttons without reporting them to WM_NCHITTEST.</summary>
    static TitleButtons? FromPicture(IntPtr window, RECT whole, RECT shown, double scale)
    {
        int stripW = Math.Min(shown.Width, (int)Math.Ceiling(240 * scale)), stripH = Math.Min(shown.Height, (int)Math.Ceiling(76 * scale));
        if (stripW < (int)(120 * scale) || stripH < (int)(28 * scale) || whole.Width <= 0 || whole.Width > 16384 || whole.Height <= 0) return null;
        int originX = shown.Right - stripW, originY = shown.Top;
        int offX = originX - whole.Left, offY = originY - whole.Top, capH = Math.Min(whole.Height, offY + stripH);
        if (offX < 0 || offY < 0 || offX + stripW > whole.Width || offY + stripH > capH) return null;
        using var full = new GdiPicture(whole.Width, capH);
        if (!PrintWindow(window, full.Dc, 2 /* PW_RENDERFULLCONTENT */)) return null;
        uint[] strip = new uint[stripW * stripH];
        Span<uint> src = full.Pixels;
        for (int y = 0; y < stripH; y++)
            src.Slice((offY + y) * whole.Width + offX, stripW).CopyTo(strip.AsSpan(y * stripW, stripW));
        return RoundPlan.OfPicture(strip, stripW, stripH, originX, originY, shown, scale);
    }

    /// <summary>Whether the program draws its title row itself, so that what is its own begins at the top.</summary>
    static bool ByItself(IntPtr window, RECT shown, double scale)
    {
        POINT inside = default;
        ClientToScreen(window, ref inside);
        return inside.Y - shown.Top < 13 * scale;
    }

    /// <summary>The buttons of a window if Windows draws them. Its program is not asked for that.</summary>
    public static TitleButtons? OfWindows(IntPtr window, RECT whole, RECT shown, double scale, int dead) =>
        !ByItself(window, shown, scale) && DwmGetWindowAttribute(window, 5 /* the place of its buttons */, out RECT told, 16) == 0 ? RoundPlan.OfWindows(whole, shown, told, scale, dead) : null;

    /// <summary>How much larger everything is on the screen that the window is on.</summary>
    public static double Scale(IntPtr window)
    {
        _ = GetDpiForMonitor(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST), 0, out uint dpi, out _);
        return dpi / 96.0;
    }

    /// <summary>What the window says is at a place of the screen. As Windows does it, the innermost part is asked first, and one that lets the mouse through passes it on.</summary>
    int Told(IntPtr window, int x, int y)
    {
        if (_silent || Off) return 0;
        _parts.Clear();
        for (IntPtr part = window; part != 0;)
        {
            _parts.Add(part);
            var place = new POINT { X = x, Y = y };
            ScreenToClient(part, ref place);
            IntPtr inner = ChildWindowFromPointEx(part, place, 7 /* not the unseen, the locked and the see-through ones */);
            part = inner == part ? 0 : inner;
        }
        for (int i = _parts.Count - 1; i >= 0; i--)
        {
            if (SendMessageTimeoutW(_parts[i], WM_NCHITTEST, 0, y << 16 | x & 0xFFFF, SMTO_ABORTIFHUNG, Answer, out IntPtr told) == 0)
            {
                _silent = true;
                _refused = Marshal.GetLastWin32Error() == 5; // it belongs to an administrator
                return 0;
            }
            if ((int)told != -1) return (int)told;
        }
        return 0;
    }

    /// <summary>Which of the buttons that Windows draws are grey.</summary>
    static int Dead(IntPtr window)
    {
        var bar = new TITLEBARINFO { Size = Marshal.SizeOf<TITLEBARINFO>() };
        if (!GetTitleBarInfo(window, ref bar)) return 0;
        const int Unavailable = 1;
        return ((bar.Close & Unavailable) != 0 ? RoundPlan.Closes : 0) | ((bar.Minimise & Unavailable) != 0 ? RoundPlan.Minimises : 0) | ((bar.Maximise & Unavailable) != 0 ? RoundPlan.Fills : 0);
    }

    /// <summary>Whether the title row is a light one; unknown while something else is in front of it.</summary>
    static bool? Light(IntPtr window, int x, int y)
    {
        IntPtr seen = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2 /* the whole window */);
        while (seen != 0 && ClassName(seen) == "TryMe.Buttons") seen = GetWindow(seen, GW_OWNER); // ours lets it through as good as unchanged
        if (seen != window) return null;
        IntPtr screen = GetDC(0);
        uint colour = GetPixel(screen, x, y);
        ReleaseDC(0, screen);
        return colour == 0xFFFFFFFF ? null : (colour & 255) * 0.30 + (colour >> 8 & 255) * 0.59 + (colour >> 16 & 255) * 0.11 > 140;
    }

    // ---- Windows -----------------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] struct TITLEBARINFO { public int Size; public RECT Place; public int Self, Reserved, Minimise, Maximise, Help, Close; }
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public int Size; public uint Time; }

    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO last);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern int GetMessageW(out LiveNative.MSG m, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint message, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr routine);
    [DllImport("user32.dll")] static extern bool KillTimer(IntPtr window, IntPtr id);
    [DllImport("user32.dll")] static extern bool GetTitleBarInfo(IntPtr window, ref TITLEBARINFO bar);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref POINT place);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref POINT place);
    [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr window, POINT place, uint without);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT place);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint which);
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SendMessageTimeoutW(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc, int x, int y);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int which, out RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int which, out int value, int size);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int what, out IntPtr value, int size, IntPtr told);
}
