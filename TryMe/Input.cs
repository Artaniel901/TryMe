using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>What a key does to the tabs of most programs while Ctrl is held; Ctrl itself is only a sign that one may follow. The last one is Alt+F4.</summary>
internal enum TabKey { Ctrl, Open, Change, Close, CloseAll }

/// <summary>
/// Catches Alt+Tab and the volume keys on its own thread (so a busy UI never slows the keyboard)
/// and hands them to the app switcher and the volume panel. While something fills the whole
/// screen they go to Windows untouched. Elevated windows never send their keys here (Windows'
/// rule), so over those Windows' own switcher and volume display appear as usual.
/// </summary>
internal sealed class KeyHook : IDisposable
{
    public volatile bool AltTab, VolumeKeys, SpaceSlide, QuickLook, QuickLookOpen, Suspended;
    /// <summary>Raised on the UI thread: 1 louder, -1 softer, 0 sound on or off.</summary>
    public event Action<int>? Volume;
    /// <summary>Raised on the UI thread: a step (true = backwards), then Commit or Cancel.</summary>
    public event Action<bool>? Step;
    public event Action? Commit, Cancel;
    /// <summary>Raised on the UI thread when Space is pressed on a File Explorer list item (or to close Quick Look).</summary>
    public event Action<IntPtr>? QuickLookToggle;
    /// <summary>Called on the hook's own thread, where every key waits for it.</summary>
    public Action<TabKey>? Control;
    /// <summary>Called on the hook's own thread: -1 left, +1 right on Ctrl+Win+Arrow.</summary>
    public Action<int>? SpaceStep;

    const int WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104, WM_QUIT = 0x12;
    const uint LLKHF_INJECTED = 0x10, LLKHF_ALTDOWN = 0x20, KEYEVENTF_EXTENDEDKEY = 1;
    const int VK_TAB = 0x09, VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_ESCAPE = 0x1B, VK_SPACE = 0x20, VK_LEFT = 0x25, VK_RIGHT = 0x27,
        VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_F4 = 0x73, VK_LMENU = 0xA4, VK_RMENU = 0xA5, VK_RWIN = 0x5C, VK_VOLUME_MUTE = 0xAD, VK_VOLUME_DOWN = 0xAE, VK_VOLUME_UP = 0xAF, VK_UNASSIGNED = 0xE8;

    static readonly UIntPtr OwnMark = new(0x4D424152); // "MBAR" in dwExtraInfo
    readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    readonly HookProc _proc;
    readonly Thread _thread;
    uint _threadId;
    IntPtr _hook;
    bool _open; // touched only on the hook thread
    int _spaceSwallowed; // VK_LEFT or VK_RIGHT whose key-up must also be swallowed

    public KeyHook()
    {
        _proc = Callback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Key hook" };
        _thread.Start();
    }

    void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Write("Key hook not installed: " + Marshal.GetLastWin32Error());
        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
    }

    IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        // Keys TryMe sends itself are let through; keys sent by other tools (on-screen keyboard,
        // key remappers) count like typed ones.
        if ((k.flags & LLKHF_INJECTED) != 0 && k.extra == OwnMark) return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        bool down = (int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN;
        int vk = (int)k.vkCode;
        if (_spaceSwallowed != 0 && vk == _spaceSwallowed && !down)
        {
            _spaceSwallowed = 0;
            return 1;
        }
        if (VolumeKeys && !Suspended && vk is VK_VOLUME_MUTE or VK_VOLUME_DOWN or VK_VOLUME_UP)
        {
            if (down) _ui.BeginInvoke(() => Volume?.Invoke(vk == VK_VOLUME_UP ? 1 : vk == VK_VOLUME_DOWN ? -1 : 0));
            return 1; // Windows' own display stays away
        }
        bool shift = GetAsyncKeyState(VK_SHIFT) < 0;
        bool alt = (k.flags & LLKHF_ALTDOWN) != 0;
        bool win = GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0;
        bool ctrl = GetAsyncKeyState(VK_CONTROL) < 0;
        if (SpaceSlide && !Suspended && !_open && down && vk is VK_LEFT or VK_RIGHT && ctrl && win && !alt && !shift)
        {
            _spaceSwallowed = vk;
            Tap(); // prevents Start menu from opening if Win is released before the switch or on an edge bounce
            SpaceStep?.Invoke(vk == VK_RIGHT ? 1 : -1);
            return 1;
        }
        if (QuickLook && !Suspended && !_open && down && vk == VK_SPACE && !ctrl && !win && !alt && !shift)
        {
            if (QuickLookOpen)
            {
                _ui.BeginInvoke(() => QuickLookToggle?.Invoke(IntPtr.Zero));
                return 1;
            }
            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && ClassName(fg) is "CabinetWClass" or "ExploreWClass" && InExplorerList(fg))
            {
                _ui.BeginInvoke(() => QuickLookToggle?.Invoke(fg));
                return 1;
            }
        }
        if (down && !Suspended && !alt)
        {
            if (vk is VK_LCONTROL or VK_RCONTROL) Control?.Invoke(TabKey.Ctrl);
            else if (vk is VK_TAB or 'T' or 'W' or >= '1' and <= '9' && ctrl) Control?.Invoke(vk switch { 'T' => TabKey.Open, 'W' => TabKey.Close, _ => TabKey.Change });
        }
        else if (down && !Suspended && vk == VK_F4) Control?.Invoke(TabKey.CloseAll);
        if (!_open)
        {
            if (AltTab && !Suspended && down && vk == VK_TAB && alt && !win && !ctrl)
            {
                _open = true;
                _ui.BeginInvoke(() => Step?.Invoke(shift));
                return 1; // Windows' own switcher stays closed
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }
        switch (vk)
        {
            case VK_TAB:
                if (down) _ui.BeginInvoke(() => Step?.Invoke(shift));
                return 1;
            case VK_LEFT or VK_RIGHT:
                if (down) _ui.BeginInvoke(() => Step?.Invoke(vk == VK_LEFT));
                return 1;
            case VK_ESCAPE:
                if (down)
                {
                    _open = false;
                    Tap();
                    _ui.BeginInvoke(() => Cancel?.Invoke());
                }
                return 1;
            case VK_MENU or VK_LMENU or VK_RMENU when !down:
                _open = false;
                Tap(); // without a key between, the app would take the lone Alt as "open my menu bar"
                _ui.BeginInvoke(() => Commit?.Invoke());
                break;
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    static void Tap()
    {
        keybd_event(VK_UNASSIGNED, 0, 0, OwnMark);
        keybd_event(VK_UNASSIGNED, 0, KEYEVENTF_KEYUP, OwnMark);
    }

    /// <summary>Ask Windows itself to switch virtual desktops, preserving any modifier the user still holds.</summary>
    public static void SendDesktopSwitch(int direction)
    {
        byte arrow = direction > 0 ? (byte)VK_RIGHT : (byte)VK_LEFT;
        bool pressCtrl = GetAsyncKeyState(VK_CONTROL) >= 0;
        bool pressWin = GetAsyncKeyState(VK_LWIN) >= 0 && GetAsyncKeyState(VK_RWIN) >= 0;
        if (pressCtrl) keybd_event((byte)VK_LCONTROL, 0, 0, OwnMark);
        if (pressWin) keybd_event(VK_LWIN, 0, KEYEVENTF_EXTENDEDKEY, OwnMark);
        keybd_event(arrow, 0, KEYEVENTF_EXTENDEDKEY, OwnMark);
        keybd_event(arrow, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, OwnMark);
        if (pressWin) keybd_event(VK_LWIN, 0, KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP, OwnMark);
        if (pressCtrl) keybd_event((byte)VK_LCONTROL, 0, KEYEVENTF_KEYUP, OwnMark);
    }

    static bool InExplorerList(IntPtr explorer)
    {
        uint tid = GetWindowThreadProcessId(explorer, out _);
        var info = new GUITHREADINFO { Size = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(tid, ref info) || info.Focus == IntPtr.Zero) return false;
        return ClassName(info.Focus) is "DirectUIHWND" or "SysListView32";
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
    }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    struct GUITHREADINFO { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public RECT CaretRect; }

    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint threadId, ref GUITHREADINFO info);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
}

/// <summary>
/// The app switcher: one icon per running app, most recently used first. Holding Alt and
/// pressing Tab moves along; letting go of Alt switches to the chosen app. A quick Alt+Tab
/// goes straight back to the previous app without the panel flashing up.
/// </summary>
internal sealed class AppSwitcher
{
    readonly WindowTracker _tracker;
    readonly MruList<string> _mru = new();
    readonly Dictionary<string, IntPtr> _lastWindow = new();
    readonly DispatcherTimer _showDelay = new() { Interval = TimeSpan.FromMilliseconds(140) };
    List<RunningApp> _apps = new();
    int _index = -1;
    SwitcherPanel? _panel;

    public AppSwitcher(WindowTracker tracker)
    {
        _tracker = tracker;
        _tracker.ActiveChanged += () =>
        {
            if (_tracker.Active is not { IsDesktop: false } a || a.App.Key.Length == 0) return;
            _mru.Touch(a.App.Key);
            _lastWindow[a.App.Key] = a.Hwnd;
        };
        _showDelay.Tick += (_, _) =>
        {
            _showDelay.Stop();
            if (_index >= 0) ShowPanel();
        };
    }

    public bool IsOpen => _index >= 0;

    public void Step(bool back)
    {
        if (_index < 0)
        {
            var byKey = _tracker.Apps.Where(a => a.Windows.Count > 0).ToDictionary(a => a.App.Key);
            _apps = _mru.Order(byKey.Keys).Select(k => byKey[k]).ToList();
            if (_apps.Count == 0) return;
            _index = 0;
            _showDelay.Start();
        }
        _index = ((_index + (back ? -1 : 1)) % _apps.Count + _apps.Count) % _apps.Count;
        Highlight();
    }

    public void Commit()
    {
        _showDelay.Stop();
        if (_index < 0 || _index >= _apps.Count)
        {
            Close();
            return;
        }
        RunningApp app = _apps[_index];
        Close();
        IntPtr target = _lastWindow.TryGetValue(app.App.Key, out IntPtr last) && app.Windows.Contains(last) ? last : app.Windows[0];
        FocusWindow(target);
    }

    public void Cancel()
    {
        _showDelay.Stop();
        Close();
    }

    void Close()
    {
        _index = -1;
        SwitcherPanel? panel = _panel;
        _panel = null;
        panel?.Dismiss(false);
    }

    void ShowPanel()
    {
        var panel = _panel = new SwitcherPanel(_apps);
        panel.Leaving += () => { if (_panel == panel) _panel = null; };
        panel.Present();
        Highlight();
    }

    void Highlight()
    {
        if (_index >= 0) _panel?.Choose(_index);
    }
}

/// <summary>The row of app icons in the middle of the screen while Alt is held down.</summary>
internal sealed class SwitcherPanel(IReadOnlyList<RunningApp> apps) : GlassPanel("App switcher", fromTop: true, takesFocus: false)
{
    readonly List<Border> _cells = new();
    TextBlock? _name;
    int _chosen;

    protected override bool Moves => false; // it is gone again in a moment

    protected override Point Place(Size panel, Size screen) => new((screen.Width - panel.Width) / 2, (screen.Height - panel.Height) / 2);

    protected override UIElement Build()
    {
        // As large as they fit, all in one row.
        double cell = Math.Min(92, (SystemParameters.PrimaryScreenWidth - 104) / apps.Count), icon = Math.Max(16, cell - 28);
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _cells.Clear();
        foreach (RunningApp app in apps)
        {
            var box = new Border { Width = cell, Height = cell, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2) };
            box.Child = Icons.Get(app.App.Target, 96) is { } image ? new Image { Source = image, Width = icon, Height = icon } : Kit.Text(app.App.Name[..1], icon / 2);
            ((FrameworkElement)box.Child).HorizontalAlignment = HorizontalAlignment.Center;
            RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.HighQuality);
            _cells.Add(box);
            row.Children.Add(box);
        }
        _name = Kit.Text("", bold: true);
        (_name.HorizontalAlignment, _name.Margin) = (HorizontalAlignment.Center, new Thickness(0, 8, 0, 2));
        Choose(_chosen);
        return new Border { Padding = new Thickness(12), IsHitTestVisible = false, Child = Kit.Stack(row, _name) };
    }

    public void Choose(int index)
    {
        _chosen = index;
        if (_name is null) return;
        for (int i = 0; i < _cells.Count; i++)
            (_cells[i].Background, _cells[i].BorderBrush) = i == index ? (Theme.Control, Theme.Ink) : ((Brush)Brushes.Transparent, (Brush)Brushes.Transparent);
        _name.Text = apps[index].App.Name;
    }
}

/// <summary>System-wide shortcuts registered with Windows; ones another app already owns are reported, not taken.</summary>
internal sealed class Hotkeys : IDisposable
{
    public enum Id { Spotlight = 1, MissionControl = 2, Launchpad = 3, Screenshot = 4 }
    public event Action<Id>? Pressed;
    readonly List<Id> _taken = new();
    /// <summary>The shortcuts another app already owns, as they are written in the language of now.</summary>
    public IEnumerable<string> Taken => _taken.Select(Keys);
    public static string Keys(Id id) => id switch
    {
        Id.Spotlight => Say.It("Alt+Space", "Alt+Spasi"),
        Id.MissionControl => Say.It("Ctrl+Alt+Up", "Ctrl+Alt+Atas"),
        Id.Launchpad => Say.It("Ctrl+Alt+Down", "Ctrl+Alt+Bawah"),
        _ => "Ctrl+Shift+4",
    };

    const int WM_HOTKEY = 0x312;
    const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000, VK_SPACE = 0x20, VK_UP = 0x26, VK_DOWN = 0x28, VK_4 = 0x34;
    readonly HwndSource _window;
    bool _registered;

    public Hotkeys()
    {
        _window = new HwndSource(new HwndSourceParameters("TryMe hotkeys") { ParentWindow = new IntPtr(-3), WindowStyle = 0 }); // message-only
        _window.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WM_HOTKEY) Pressed?.Invoke((Id)(int)wParam);
            return IntPtr.Zero;
        });
    }

    public void Set(bool on)
    {
        if (on == _registered) return;
        _registered = on;
        _taken.Clear();
        foreach (var (id, mods, vk) in new[]
                 {
                     (Id.Spotlight, MOD_ALT, VK_SPACE),
                     (Id.MissionControl, MOD_CONTROL | MOD_ALT, VK_UP),
                     (Id.Launchpad, MOD_CONTROL | MOD_ALT, VK_DOWN),
                     (Id.Screenshot, MOD_CONTROL | MOD_SHIFT, VK_4),
                 })
        {
            if (!on) UnregisterHotKey(_window.Handle, (int)id);
            else if (!RegisterHotKey(_window.Handle, (int)id, mods | MOD_NOREPEAT, vk))
            {
                _taken.Add(id);
                Log.Diag("hotkey taken by another app: " + id);
            }
        }
    }

    public void Dispose()
    {
        Set(false);
        _window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
