using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;

namespace TryMe;

/// <summary>"Do not disturb", through the interface the Windows shell itself uses (undocumented).</summary>
internal static class DoNotDisturb
{
    const string Off = "Microsoft.QuietHoursProfile.Unrestricted", On = "Microsoft.QuietHoursProfile.PriorityOnly";

    /// <summary>Null when this Windows does not offer it.</summary>
    public static bool? Get()
    {
        try
        {
            Open().GetUserSelectedProfile(out IntPtr raw);
            string? profile = Marshal.PtrToStringUni(raw);
            Marshal.FreeCoTaskMem(raw);
            return profile is null ? null : profile != Off;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    public static bool Set(bool on)
    {
        try
        {
            Open().SetUserSelectedProfile(on ? On : Off);
            return Get() == on;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    static IQuietHoursSettings Open() => (IQuietHoursSettings)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("f53321fa-34f8-4b7f-b9a3-361877cb94cf"))!)!;

    [ComImport, Guid("6bff4732-81ec-4ffb-ae67-b6c1bc29631f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IQuietHoursSettings
    {
        void GetUserSelectedProfile(out IntPtr profile);
        void SetUserSelectedProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    }
}

/// <summary>"Night light": Windows watches this registry value and follows it at once.</summary>
internal static class NightLight
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    public static byte[]? Raw()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue("Data") as byte[];
    }

    /// <summary>Null when Night light was never set up here, or Windows keeps it in another shape.</summary>
    public static bool? Get() => Raw() is { } data ? NightLightState.IsOn(data) : null;

    public static bool Set(bool on)
    {
        if (Raw() is not { } data || NightLightState.With(data, on, DateTimeOffset.UtcNow.ToUnixTimeSeconds()) is not { } changed) return false;
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (key is null) return false;
        key.SetValue("Data", changed, RegistryValueKind.Binary);
        return Get() == on;
    }
}

/// <summary>Keeps the PC and the screen awake while it is on; Windows lets go by itself when this program ends.</summary>
internal sealed class KeepAwake : IDisposable
{
    IntPtr _request;

    public bool On => _request != 0;

    public bool Set(bool on)
    {
        if (on == On) return true;
        if (!on)
        {
            CloseHandle(_request); // ends both requests with it
            _request = 0;
            return true;
        }
        var reason = new REASON_CONTEXT { Flags = 1, Text = "TryMe" };
        IntPtr request = PowerCreateRequest(ref reason);
        if (request is 0 or -1) return false;
        if (!PowerSetRequest(request, 0) | !PowerSetRequest(request, 1)) // screen, then system
        {
            CloseHandle(request);
            return false;
        }
        _request = request;
        return true;
    }

    public void Dispose() => Set(false);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct REASON_CONTEXT { public uint Version, Flags; [MarshalAs(UnmanagedType.LPWStr)] public string Text; }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT context);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool PowerSetRequest(IntPtr request, int type);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}

/// <summary>Airplane mode, through the radio manager behind the Windows switch (undocumented).</summary>
internal static class Airplane
{
    /// <summary>Null when this PC has no radio manager.</summary>
    public static bool? Get()
    {
        try
        {
            return Open().GetSystemRadioState(out int radios, out _, out _) == 0 ? radios == 0 : null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return null; }
    }

    public static bool Set(bool on)
    {
        try { return Open().SetSystemRadioState(on ? 0 : 1) == 0; }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }

    static IRadioManager Open() => (IRadioManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"))!)!;

    [ComImport, Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRadioManager
    {
        [PreserveSig] int IsRMSupported(out uint state);
        [PreserveSig] int GetUIRadioInstances(out IntPtr instances);
        [PreserveSig] int GetSystemRadioState(out int radiosOn, out int second, out int reason);
        [PreserveSig] int SetSystemRadioState(int radiosOn);
    }
}

/// <summary>Mobile hotspot. Windows answers slowly (over a second), so everything here waits off the UI thread.</summary>
internal static class Hotspot
{
    /// <summary>Null when this connection cannot be shared.</summary>
    public static Task<bool?> Get() => Task.Run<bool?>(() => Manager() is { } m ? m.TetheringOperationalState == TetheringOperationalState.On : null);

    public static Task<bool> Set(bool on) => Task.Run(async () =>
    {
        if (Manager() is not { } m) return false;
        NetworkOperatorTetheringOperationResult result = on ? await m.StartTetheringAsync() : await m.StopTetheringAsync();
        return result.Status == TetheringOperationStatus.Success;
    });

    static NetworkOperatorTetheringManager? Manager()
    {
        try
        {
            ConnectionProfile? profile = NetworkInformation.GetInternetConnectionProfile();
            return profile is not null && NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled
                ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile) : null;
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidOperationException) { return null; }
    }
}
