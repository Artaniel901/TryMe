using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TryMe;

/// <summary>Hears from Windows when the PC sleeps and wakes, is locked, or turns its screen off.</summary>
internal sealed class PcWatch : IDisposable
{
    /// <summary>The PC goes to sleep, or just woke from a sleep it had not announced. Once per sleep.</summary>
    public event Action? Slept;
    public event Action? Woke;
    /// <summary><see cref="Away"/> changed.</summary>
    public event Action? AwayChanged;

    /// <summary>Nobody can see the desktop: the PC is locked or its screen is off.</summary>
    public bool Away => _locked || _dark;

    readonly HwndSource _window; // not shown; Windows sends these messages to top-level windows only
    readonly SleepWatch _sleep = new();
    readonly IntPtr _screen;
    bool _locked, _dark;

    public PcWatch()
    {
        _window = new HwndSource(new HwndSourceParameters("TryMe power") { WindowStyle = Native.WS_POPUP, ExtendedWindowStyle = (int)Native.WS_EX_TOOLWINDOW, Width = 0, Height = 0 });
        _window.AddHook(Hear);
        WTSRegisterSessionNotification(_window.Handle, 0);
        Guid screen = ScreenState;
        _screen = RegisterPowerSettingNotification(_window.Handle, ref screen, 0);
    }

    static readonly Guid ScreenState = new("6FE69556-704A-47A0-8F24-C28D936FDA47"); // GUID_CONSOLE_DISPLAY_STATE

    IntPtr Hear(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int sessionChange = 0x2B1, powerSetting = 0x8013, resumed = 0x12;
        if (message == sessionChange && (int)wParam is 7 or 8) Set(ref _locked, (int)wParam == 7);
        if (message != Native.WM_POWERBROADCAST) return IntPtr.Zero;
        if ((int)wParam == powerSetting)
        {
            // POWERBROADCAST_SETTING: which one, how long, then the value: 0 = off, 1 = on, 2 = dimmed.
            if (Marshal.PtrToStructure<Guid>(lParam) == ScreenState) Set(ref _dark, Marshal.ReadInt32(lParam, 20) == 0);
            return IntPtr.Zero;
        }
        if (_sleep.Hear((int)wParam)) Slept?.Invoke();
        if ((int)wParam == resumed) Woke?.Invoke();
        return IntPtr.Zero;
    }

    void Set(ref bool state, bool value)
    {
        if (state == value) return;
        bool before = Away;
        state = value;
        if (Away != before) AwayChanged?.Invoke();
    }

    public void Dispose()
    {
        WTSUnRegisterSessionNotification(_window.Handle);
        if (_screen != IntPtr.Zero) UnregisterPowerSettingNotification(_screen);
        _window.Dispose();
    }

    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(IntPtr window, int flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr RegisterPowerSettingNotification(IntPtr window, ref Guid setting, int flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(IntPtr handle);
}
