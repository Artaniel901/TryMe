using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TryMe;

/// <summary>
/// Hides and shows the icons on the desktop with Explorer's own switch (right-click on the desktop,
/// View, Show desktop icons). No file is touched, and Explorer remembers it, so after a new start
/// of the PC the icons never show up for a moment.
/// </summary>
internal static class DesktopIcons
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const int WM_COMMAND = 0x111, ShowDesktopIcons = 0x7402;

    /// <summary>False while Explorer has no desktop, at the sign-in or while it starts again.</summary>
    public static bool Ready => Desktop() != IntPtr.Zero;

    /// <summary>
    /// Explorer has one command that turns it round. SHGetSetSettings would name the state, but the
    /// desktop that is open does not follow it and later draws its icons no more (tried 22 Dec 2026).
    /// </summary>
    public static bool Shown
    {
        get => Registry.GetValue(Key, "HideIcons", 0) is not 1 || IsWindowVisible(LiveNative.FindWindowExW(Desktop(), IntPtr.Zero, "SysListView32", null));
        set
        {
            if (!Ready) Registry.SetValue(Key, "HideIcons", value ? 0 : 1, RegistryValueKind.DWord); // Explorer reads it when it starts
            // Where another program had only told Windows, the first turn brings the desktop in line and the second does it.
            else for (int turn = 0; turn < 2 && value != Shown; turn++)
            {
                LiveNative.SendMessageTimeoutW(Desktop(), WM_COMMAND, ShowDesktopIcons, 0, 2, 3000, out _);
                SpinWait.SpinUntil(() => value == Shown, 200);
            }
        }
    }

    static IntPtr Desktop()
    {
        IntPtr view = LiveNative.FindWindowExW(LiveNative.FindWindowW("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        // While a slide show changes pictures, some versions of Windows keep the icons in another window.
        for (IntPtr other = 0; view == IntPtr.Zero && (other = LiveNative.FindWindowExW(IntPtr.Zero, other, "WorkerW", null)) != IntPtr.Zero;)
            view = LiveNative.FindWindowExW(other, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view;
    }

    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
}

/// <summary>The icons as one of the Windows settings that TryMe puts back when it closes.</summary>
internal sealed class DesktopIconsSetting : ISystemSetting
{
    public string Name => "icons";

    public Dictionary<string, string?> Read() => new() { ["Shown"] = DesktopIcons.Shown ? "sz:yes" : "sz:no" };

    public void Write(Dictionary<string, string?> values)
    {
        if (RegValues.Text(values.GetValueOrDefault("Shown")) is { } shown) DesktopIcons.Shown = shown == "yes";
    }
}
