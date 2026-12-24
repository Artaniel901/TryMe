using System.Runtime.InteropServices;
using static TryMe.Native;

namespace TryMe;

/// <summary>
/// Takes the Windows taskbar (main and other monitors) off the screen while TryMe runs, and
/// keeps it off when Explorer tries to show it again. Show() puts every bar back.
/// The Start menu, Win-key shortcuts and notifications keep working; they do not live in the bar.
/// </summary>
internal sealed class TaskbarHider : IDisposable
{
    const uint EVENT_OBJECT_SHOW = 0x8002;
    const int SW_SHOWNA = 8;
    readonly WinEventProc _proc;
    IntPtr _hook;
    uint _hookPid;

    public bool Active { get; private set; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);

    public TaskbarHider() => _proc = OnShow;

    static List<IntPtr> Bars()
    {
        var bars = new List<IntPtr>();
        IntPtr main = FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) bars.Add(main);
        for (IntPtr w = IntPtr.Zero; (w = FindWindowEx(IntPtr.Zero, w, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero;) bars.Add(w);
        return bars;
    }

    public void Hide()
    {
        Active = true;
        var bars = Bars();
        foreach (IntPtr bar in bars) ShowWindowAsync(bar, SW_HIDE);
        // Explorer shows the bar again on some events: watch it and answer at once. Right after the
        // sign-in there is no bar yet; then every program is watched until one shows it (pid 0).
        uint pid = 0;
        if (bars.Count > 0)
        {
            GetWindowThreadProcessId(bars[0], out pid);
            StartLog.Mark("taskbar gone");
        }
        if (pid == _hookPid && _hook != IntPtr.Zero) return;
        Unhook();
        _hookPid = pid;
        _hook = SetWinEventHook(EVENT_OBJECT_SHOW, EVENT_OBJECT_SHOW, IntPtr.Zero, _proc, pid, 0, WINEVENT_OUTOFCONTEXT);
    }

    public void Show()
    {
        Active = false;
        Unhook();
        ShowAll();
    }

    /// <summary>Puts every taskbar back; also used by "TryMe.exe --quit" after a crash.</summary>
    public static void ShowAll()
    {
        foreach (IntPtr bar in Bars()) ShowWindow(bar, SW_SHOWNA);
    }

    void OnShow(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (!Active || idObject != 0 || hwnd == IntPtr.Zero) return;
        string cls = ClassName(hwnd);
        if (cls is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return;
        if (_hookPid == 0) Hide();
        else ShowWindowAsync(hwnd, SW_HIDE);
    }

    void Unhook()
    {
        if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        _hookPid = 0;
    }

    public void Dispose() => Unhook();
}
