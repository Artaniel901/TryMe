using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace TryMe;

/// <summary>
/// Registry values kept exactly, kind included: "sz:", "ex:" (with %variables% unexpanded) or
/// "dw:". A missing value is null, and writing null deletes the value again.
/// </summary>
internal static class RegValues
{
    public static Dictionary<string, string?> Read(string keyPath, IEnumerable<string> names)
    {
        var result = new Dictionary<string, string?>();
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(keyPath);
        foreach (string name in names)
        {
            object? value = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            result[name] = value switch
            {
                null => null,
                int i => "dw:" + i,
                string s when key!.GetValueKind(name) == RegistryValueKind.ExpandString => "ex:" + s,
                string s => "sz:" + s,
                _ => null, // other kinds are not ones we change
            };
        }
        return result;
    }

    public static void Write(string keyPath, Dictionary<string, string?> values)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath);
        foreach (var (name, value) in values)
        {
            if (value is null) key.DeleteValue(name, false);
            else if (value.StartsWith("dw:")) key.SetValue(name, int.Parse(value[3..]), RegistryValueKind.DWord);
            else if (value.StartsWith("ex:")) key.SetValue(name, value[3..], RegistryValueKind.ExpandString);
            else key.SetValue(name, value.StartsWith("sz:") ? value[3..] : value, RegistryValueKind.String);
        }
    }

    public static string? Text(string? value) => value is null ? null : value.Length > 3 && value[2] == ':' ? value[3..] : value;
}

internal static class SystemBroadcast
{
    const uint WM_SETTINGCHANGE = 0x1A, SMTO_ABORTIFHUNG = 2;
    public const uint SPIF_UPDATEINIFILE = 1, SPIF_SENDCHANGE = 2;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SystemParametersInfo(uint action, uint param, string? text, uint winIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool SystemParametersInfo(uint action, uint param, StringBuilder text, uint winIni);

    /// <summary>Tell every window that a setting changed (apps redraw in the new theme).</summary>
    public static void SettingChanged(string area) =>
        SendMessageTimeout(new IntPtr(0xFFFF), WM_SETTINGCHANGE, IntPtr.Zero, area, SMTO_ABORTIFHUNG, 3000, out _);
}

/// <summary>Light or dark mode for Windows and apps.</summary>
internal sealed class ThemeSetting : ISystemSetting
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    static readonly string[] Names = { "AppsUseLightTheme", "SystemUsesLightTheme" };
    public string Name => "theme";

    public Dictionary<string, string?> Read() => RegValues.Read(Key, Names);

    public void Write(Dictionary<string, string?> values)
    {
        RegValues.Write(Key, values);
        SystemBroadcast.SettingChanged("ImmersiveColorSet");
    }

    public static void Set(bool dark)
    {
        string v = dark ? "dw:0" : "dw:1";
        new ThemeSetting().Write(new() { ["AppsUseLightTheme"] = v, ["SystemUsesLightTheme"] = v });
    }

    /// <summary>Windows itself is in dark mode for apps.</summary>
    public static bool WindowsIsDark() => RegValues.Read(Key, Names)["AppsUseLightTheme"] == "dw:0";
}

/// <summary>The desktop picture and how it is fitted.</summary>
internal sealed class WallpaperSetting : ISystemSetting
{
    const string Desktop = @"Control Panel\Desktop", Kind = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Wallpapers",
        VirtualDesktops = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";
    const uint SPI_GETDESKWALLPAPER = 0x73, SPI_SETDESKWALLPAPER = 0x14;
    public string Name => "wallpaper";

    public Dictionary<string, string?> Read()
    {
        var values = RegValues.Read(Desktop, new[] { "WallpaperStyle", "TileWallpaper" });
        var path = new StringBuilder(520);
        values["Wallpaper"] = SystemBroadcast.SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)path.Capacity, path, 0) ? "sz:" + path : null;
        values["BackgroundType"] = RegValues.Read(Kind, new[] { "BackgroundType" })["BackgroundType"];
        values["VirtualDesktop"] = InFront().Now is { } now ? "sz:" + Convert.ToHexString(now) : null;
        return values;
    }

    public void Write(Dictionary<string, string?> values)
    {
        RegValues.Write(Desktop, new() { ["WallpaperStyle"] = values.GetValueOrDefault("WallpaperStyle"), ["TileWallpaper"] = values.GetValueOrDefault("TileWallpaper") });
        Apply(RegValues.Text(values.GetValueOrDefault("Wallpaper")) ?? "");
        if (values.TryGetValue("BackgroundType", out string? type)) RegValues.Write(Kind, new() { ["BackgroundType"] = type });
    }

    /// <summary>A slideshow cannot be put back exactly by these values, so TryMe does not replace it.</summary>
    public static bool IsSlideshow() => RegValues.Read(Kind, new[] { "BackgroundType" })["BackgroundType"] == "dw:2";

    /// <summary>
    /// Whether another picture can stand in for a while and the user's be put back exactly: only for a plain picture
    /// on a single monitor. Several monitors can have a picture each, and Windows names only one here.
    /// </summary>
    public static bool CanReturn() => LiveNative.GetSystemMetrics(80) <= 1 && RegValues.Read(Kind, new[] { "BackgroundType" })["BackgroundType"] is null or "dw:0";

    /// <summary>Whether the user is on the virtual desktop on which these values were read: Windows changes only the wallpaper of that one.</summary>
    public static bool IsHere(Dictionary<string, string?>? values)
    {
        var (now, all) = InFront();
        return VirtualDesktop.IsHere(RegValues.Text(values?.GetValueOrDefault("VirtualDesktop")), now, all);
    }

    static (byte[]? Now, byte[]? All) InFront()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(VirtualDesktops);
        return (key?.GetValue("CurrentVirtualDesktop") as byte[], key?.GetValue("VirtualDesktopIDs") as byte[]);
    }

    public static void SetPicture(string path)
    {
        RegValues.Write(Desktop, new() { ["WallpaperStyle"] = "sz:10", ["TileWallpaper"] = "sz:0" }); // fill
        Apply(path);
    }

    static void Apply(string path)
    {
        if (!SystemBroadcast.SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SystemBroadcast.SPIF_UPDATEINIFILE | SystemBroadcast.SPIF_SENDCHANGE))
            Log.Write("SPI_SETDESKWALLPAPER failed: " + Marshal.GetLastWin32Error() + " for " + path);
    }
}

/// <summary>The mouse pointer scheme.</summary>
internal sealed class CursorSetting : ISystemSetting
{
    const string Key = @"Control Panel\Cursors";
    const uint SPI_SETCURSORS = 0x57;
    public static readonly string[] Roles = { "Arrow", "IBeam", "Wait", "AppStarting" };
    public string Name => "cursors";

    public Dictionary<string, string?> Read() => RegValues.Read(Key, Roles.Prepend("").Append("Scheme Source"));

    public void Write(Dictionary<string, string?> values)
    {
        RegValues.Write(Key, values);
        Reload();
    }

    public static void Set(IReadOnlyDictionary<string, string> files)
    {
        var values = new Dictionary<string, string?> { [""] = "sz:TryMe", ["Scheme Source"] = "dw:1" };
        foreach (var (role, file) in files) values[role] = "sz:" + file;
        RegValues.Write(Key, values);
        Reload();
    }

    /// <summary>
    /// Load the pointers from the registry values just written. No "update ini / send change"
    /// flags: with them the call fails on Windows 11 (returns FALSE, error 0), and there is nothing
    /// to save because the registry is already written.
    /// </summary>
    static void Reload()
    {
        if (!SystemBroadcast.SystemParametersInfo(SPI_SETCURSORS, 0, (string?)null, 0))
            Log.Write("SPI_SETCURSORS failed: " + Marshal.GetLastWin32Error());
    }
}

/// <summary>
/// Windows 11 Precision Touchpad 3-finger slide setting. Disabled (0) while TryMe handles
/// direct 3-finger app swipes without Windows' Alt+Tab picker, and restored live on exit.
/// </summary>
internal sealed unsafe class TouchpadSetting : ISystemSetting
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad";
    const string ValueName = "ThreeFingerSlideEnabled";
    const uint SettingIdThreeFingerSlide = 0x11;
    const uint CLSCTX_LOCAL_SERVER = 4;

    static readonly Guid ClsidImmersiveShell = new("c2f03a33-21f5-47fa-b4bb-156362a2f239");
    static readonly Guid IidServiceProvider = new("6d5140c1-7436-11ce-8034-00aa006009fa");
    static readonly Guid SidTouchpadSettings = new("53660488-8855-460b-a9ab-5cfc6b5012ca");
    static readonly Guid IidTouchpadSettings = new("4214f6fa-eb36-4e2f-9ca2-23fdc1832df7");

    public string Name => "touchpad";

    public Dictionary<string, string?> Read() => RegValues.Read(Key, new[] { ValueName });

    public void Write(Dictionary<string, string?> values)
    {
        RegValues.Write(Key, values);
        NotifyShell();
    }

    public static void Set(int value) => new TouchpadSetting().Write(new() { [ValueName] = "dw:" + value });

    public static bool IsDisabled(Dictionary<string, string?> values) => values.GetValueOrDefault(ValueName) == "dw:0";

    public static bool IsDisabled() => IsDisabled(new TouchpadSetting().Read());

    /// <summary>Tell Windows 11's live Precision Touchpad service to reload ThreeFingerSlideEnabled without restarting Explorer.</summary>
    static void NotifyShell()
    {
        IntPtr sp = IntPtr.Zero, tp = IntPtr.Zero;
        try
        {
            Guid clsid = ClsidImmersiveShell, iidSp = IidServiceProvider, sid = SidTouchpadSettings, iidTp = IidTouchpadSettings;
            if (CoCreateInstance(in clsid, IntPtr.Zero, CLSCTX_LOCAL_SERVER, in iidSp, out sp) != 0 || sp == IntPtr.Zero) return;
            int hr = ((delegate* unmanaged<IntPtr, Guid*, Guid*, IntPtr*, int>)Com.Slot(sp, 3))(sp, &sid, &iidTp, &tp);
            if (hr != 0 || tp == IntPtr.Zero) return;
            _ = ((delegate* unmanaged<IntPtr, uint, int>)Com.Slot(tp, 3))(tp, SettingIdThreeFingerSlide);
        }
        catch (Exception e) { Log.Write(e); }
        finally
        {
            Com.Release(ref tp);
            Com.Release(ref sp);
        }
    }

    [DllImport("ole32.dll")]
    static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);
}
