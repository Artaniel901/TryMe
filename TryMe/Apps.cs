using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using static TryMe.Native;

namespace TryMe;

/// <summary>What an app is: a stable key, what to launch, and the name to show.</summary>
internal sealed record AppIdentity(string Key, string Target, string Name);

internal sealed class ActiveWindow
{
    public IntPtr Hwnd;
    public AppIdentity App = new("", "", "Desktop");
    public string ClassName = "";
    public bool IsDesktop;
}

internal sealed class RunningApp
{
    public AppIdentity App = null!;
    public List<IntPtr> Windows = new();
}

internal static class AppResolver
{
    public static readonly uint OwnPid = (uint)Environment.ProcessId;
    public static readonly string ExplorerPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
    public const string AppsFolder = @"shell:AppsFolder\";

    static readonly Dictionary<uint, AppIdentity?> ByPid = new();
    static readonly Dictionary<string, AppIdentity> ByAumid = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsExplorer(uint pid) =>
        ForProcess(pid) is { } id && id.Target.Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase);

    public static AppIdentity? Resolve(IntPtr hwnd, string cls, uint pid)
    {
        if (cls == "ApplicationFrameWindow")
            return WindowAumid(hwnd) is { Length: > 0 } aumid ? ForAumid(aumid, null) : null;
        var id = ForProcess(pid);
        // A script host (pythonw.exe, javaw.exe, node.exe) runs many different apps, so
        // its own icon and name say nothing. Such an app can name itself with an app id on its window
        // that matches its Start menu shortcut; use that when the shortcut exists.
        if (id is not null && ScriptHosts.Contains(Path.GetFileName(id.Target)) && ForWindowAumid(hwnd) is { } own)
            return own;
        return id;
    }

    static readonly HashSet<string> ScriptHosts = new(StringComparer.OrdinalIgnoreCase)
        { "python.exe", "pythonw.exe", "java.exe", "javaw.exe", "node.exe", "wscript.exe" };
    static readonly HashSet<string> NoShortcut = new(StringComparer.OrdinalIgnoreCase);

    static AppIdentity? ForWindowAumid(IntPtr hwnd)
    {
        if (WindowAumid(hwnd) is not { Length: > 0 } aumid || NoShortcut.Contains(aumid)) return null;
        if (ByAumid.TryGetValue(aumid, out var known)) return known;
        if (ShellName(AppsFolder + aumid) is { } name) return ForAumid(aumid, name);
        NoShortcut.Add(aumid);
        return null;
    }

    public static AppIdentity ForExe(string exe)
    {
        string name = exe.Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase) ? "File Explorer" : ExeName(exe);
        return new AppIdentity(exe.ToLowerInvariant(), exe, name);
    }

    public static AppIdentity ForAumid(string aumid, string? fallbackName)
    {
        if (ByAumid.TryGetValue(aumid, out var known)) return known;
        string target = AppsFolder + aumid;
        var id = new AppIdentity("aumid:" + aumid.ToLowerInvariant(), target, ShellName(target) ?? fallbackName ?? aumid);
        ByAumid[aumid] = id;
        return id;
    }

    /// <summary>Forget processes that no longer own a window, so a reused process id is looked up again.</summary>
    public static void Keep(HashSet<uint> livePids)
    {
        foreach (uint pid in ByPid.Keys.Where(p => !livePids.Contains(p)).ToList()) ByPid.Remove(pid);
    }

    public static AppIdentity? ForProcess(uint pid)
    {
        if (ByPid.TryGetValue(pid, out var cached)) return cached;
        AppIdentity? id = null;
        IntPtr process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process != IntPtr.Zero)
        {
            try
            {
                var path = new StringBuilder(1024);
                uint size = (uint)path.Capacity;
                string? exe = QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
                var aumid = new StringBuilder(256);
                uint length = (uint)aumid.Capacity;
                if (GetApplicationUserModelId(process, ref length, aumid) == 0 && aumid.Length > 0)
                    id = ForAumid(aumid.ToString(), exe is null ? null : ExeName(exe));
                else if (exe is not null)
                    id = ForExe(exe);
            }
            finally { CloseHandle(process); }
        }
        ByPid[pid] = id;
        return id;
    }

    static string ExeName(string exe)
    {
        try
        {
            string? text = FileVersionInfo.GetVersionInfo(exe).FileDescription;
            if (!string.IsNullOrWhiteSpace(text)) return text.Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.GetFileNameWithoutExtension(exe);
    }

    /// <summary>The name Explorer shows for a shell path, e.g. a packaged app.</summary>
    public static string? ShellName(string parsingName)
    {
        Guid iid = typeof(IShellItem).GUID;
        if (SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref iid, out object obj) != 0) return null;
        try
        {
            if (((IShellItem)obj).GetDisplayName(0, out IntPtr text) != 0) return null;
            string? name = Marshal.PtrToStringUni(text);
            CoTaskMemFree(text);
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        finally { Marshal.ReleaseComObject(obj); }
    }

    static string? WindowAumid(IntPtr hwnd)
    {
        Guid iid = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(hwnd, ref iid, out IPropertyStore store) != 0) return null;
        try
        {
            var key = new PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
            if (store.GetValue(ref key, out PROPVARIANT value) != 0) return null;
            string? text = value.vt == 31 ? Marshal.PtrToStringUni(value.p) : null; // VT_LPWSTR
            PropVariantClear(ref value);
            return text;
        }
        finally { Marshal.ReleaseComObject(store); }
    }
}

/// <summary>Follows the foreground window and the set of apps that have a window open.</summary>
internal sealed class WindowTracker : IDisposable
{
    const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    static readonly HashSet<string> DesktopClasses = new() { "Progman", "WorkerW" };
    static readonly HashSet<string> ExplorerAppClasses = new() { "CabinetWClass", "ExploreWClass", "Progman", "WorkerW" };
    static readonly HashSet<string> NotAppClasses = new()
        { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

    /// <summary>The window our menus act on changed.</summary>
    public event Action? ActiveChanged;
    /// <summary>The set of running apps or their windows changed.</summary>
    public event Action? AppsChanged;
    /// <summary>The foreground window changed, moved or resized (used for the fullscreen check).</summary>
    public event Action? ForegroundMoved;
    /// <summary>A new top-level app window appeared.</summary>
    public event Action<IntPtr>? WindowCreated;

    public ActiveWindow? Active { get; private set; }
    public IReadOnlyList<RunningApp> Apps => _apps;
    public IntPtr RawForeground { get; private set; }

    List<RunningApp> _apps = new();
    readonly List<string> _order = new();
    readonly HashSet<IntPtr> _known = new();
    string _signature = "";
    readonly WinEventProc _proc;
    readonly EnumWindowsProc _enumProc;
    Dictionary<string, RunningApp> _found = new();
    readonly HashSet<uint> _pids = new();
    readonly List<IntPtr> _hooks = new();
    IntPtr _moveHook;
    uint _moveHookPid;
    readonly DispatcherTimer _refreshTimer, _moveTimer;

    public WindowTracker()
    {
        _proc = OnWinEvent;
        _enumProc = OnEnumWindow;
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _refreshTimer.Tick += (_, _) => { _refreshTimer.Stop(); Refresh(); };
        _moveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _moveTimer.Tick += (_, _) => { _moveTimer.Stop(); ForegroundMoved?.Invoke(); };
    }

    public void Start()
    {
        _hooks.Add(SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT));
        _hooks.Add(SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT));
        Refresh();
    }

    public void Dispose()
    {
        foreach (IntPtr hook in _hooks) UnhookWinEvent(hook);
        _hooks.Clear();
        if (_moveHook != IntPtr.Zero) UnhookWinEvent(_moveHook);
        _moveHook = IntPtr.Zero;
        _refreshTimer.Stop();
        _moveTimer.Stop();
    }

    public void ScheduleRefresh()
    {
        if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
    }

    /// <summary>Called for the shell hook message registered on the Menu Bar window.</summary>
    public void OnShellHook(int code, IntPtr hwnd)
    {
        switch (code)
        {
            case HSHELL_WINDOWCREATED:
                WindowCreated?.Invoke(hwnd);
                ScheduleRefresh();
                break;
            case HSHELL_WINDOWDESTROYED:
            case HSHELL_WINDOWACTIVATED:
            case HSHELL_RUDEAPPACTIVATED:
                ScheduleRefresh();
                break;
            case HSHELL_REDRAW:
                if (!_known.Contains(hwnd)) ScheduleRefresh(); // a window that only now got its title
                break;
        }
    }

    void OnWinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            if (evt == EVENT_SYSTEM_FOREGROUND) OnForeground(hwnd);
            else if (evt is EVENT_SYSTEM_MINIMIZESTART or EVENT_SYSTEM_MINIMIZEEND) { ScheduleRefresh(); ForegroundMoved?.Invoke(); }
            else if (evt == EVENT_OBJECT_LOCATIONCHANGE && idObject == 0 && hwnd == RawForeground && !_moveTimer.IsEnabled) _moveTimer.Start();
        }
        catch (Exception e) { Log.Write(e); }
    }

    void OnForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        GetWindowThreadProcessId(hwnd, out uint pid);
        bool changed = hwnd != RawForeground;
        RawForeground = hwnd;
        if (changed) WatchMoves(pid);
        ForegroundMoved?.Invoke();
        ScheduleRefresh();
        if (pid == AppResolver.OwnPid) return; // our own menus keep the previous window as the target

        string cls = ClassName(hwnd);
        // Start, Search, the task switcher and the tray are shell surfaces, not apps.
        if (cls == "Windows.UI.Core.CoreWindow") return;
        if (AppResolver.IsExplorer(pid) && !ExplorerAppClasses.Contains(cls)) return;
        if (Active?.Hwnd == hwnd) return;

        if (DesktopClasses.Contains(cls))
            Active = new ActiveWindow { Hwnd = hwnd, ClassName = cls, IsDesktop = true };
        else
            Active = new ActiveWindow
            {
                Hwnd = hwnd,
                ClassName = cls,
                App = AppResolver.Resolve(hwnd, cls, pid) ?? new AppIdentity("hwnd:" + hwnd, "", WindowTitle(hwnd)),
            };
        ActiveChanged?.Invoke();
    }

    /// <summary>Watch moves of the foreground app only, so entering fullscreen without a focus change is seen.</summary>
    void WatchMoves(uint pid)
    {
        if (pid == _moveHookPid) return;
        if (_moveHook != IntPtr.Zero) UnhookWinEvent(_moveHook);
        _moveHook = IntPtr.Zero;
        _moveHookPid = pid;
        if (pid != 0 && pid != AppResolver.OwnPid)
            _moveHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, _proc, pid, 0, WINEVENT_OUTOFCONTEXT);
    }

    bool OnEnumWindow(IntPtr hwnd, IntPtr lParam)
    {
        if (!IsWindowVisible(hwnd) || GetWindowTextLength(hwnd) == 0) return true;
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
        if (GetWindow(hwnd, GW_OWNER) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return true;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == AppResolver.OwnPid) return true;
        string cls = ClassName(hwnd);
        if (NotAppClasses.Contains(cls)) return true;
        if (AppResolver.Resolve(hwnd, cls, pid) is not { } id) return true;
        _pids.Add(pid);
        if (!_found.TryGetValue(id.Key, out var app)) _found[id.Key] = app = new RunningApp { App = id };
        app.Windows.Add(hwnd);
        return true;
    }

    public void Refresh()
    {
        try
        {
            IntPtr foreground = GetForegroundWindow();
            if (foreground != RawForeground) OnForeground(foreground);
            // The last window of an app closed and focus went to the taskbar: nothing is active any more.
            if (Active is { IsDesktop: false } gone && !IsWindow(gone.Hwnd))
            {
                Active = new ActiveWindow { IsDesktop = true };
                ActiveChanged?.Invoke();
            }

            _found = new Dictionary<string, RunningApp>();
            _pids.Clear();
            EnumWindows(_enumProc, IntPtr.Zero);
            AppResolver.Keep(_pids);

            _order.RemoveAll(k => !_found.ContainsKey(k));
            foreach (string key in _found.Keys) if (!_order.Contains(key)) _order.Add(key);
            var list = _order.Select(k => _found[k]).ToList();
            foreach (var app in list) app.Windows.Sort((a, b) => a.ToInt64().CompareTo(b.ToInt64()));

            string signature = string.Join("|", list.Select(a => a.App.Key + ":" + string.Join(",", a.Windows)));
            if (signature == _signature) return;
            _signature = signature;
            _apps = list;
            _known.Clear();
            foreach (var app in list) foreach (IntPtr w in app.Windows) _known.Add(w);
            AppsChanged?.Invoke();
        }
        catch (Exception e) { Log.Write(e); }
    }
}
