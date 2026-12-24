using System.Runtime.InteropServices;
using Microsoft.CSharp.RuntimeBinder;
using Windows.Devices.Radios;

namespace TryMe;

/// <summary>Wi-Fi and Bluetooth radios through the Windows radio API.</summary>
internal static class Radios
{
    public static async Task<Radio?> Find(RadioKind kind)
    {
        try
        {
            if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed) return null;
            return (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == kind);
        }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Write(e);
            return null;
        }
    }

    public static async Task<bool> Set(Radio radio, bool on)
    {
        try { return await radio.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed; }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { Log.Write(e); return false; }
    }
}

/// <summary>Built-in display brightness (laptops) through WMI; absent on external monitors.</summary>
internal static class Brightness
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static int s_pending = -1;

    public static Task<int?> Read() => Task.Run<int?>(() =>
    {
        try
        {
            dynamic wmi = Connect();
            dynamic set = wmi.ExecQuery("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=TRUE");
            if ((int)set.Count == 0) return null;
            // Through Properties_: .NET remembers where a property sits on the first object it saw, so
            // the direct ".CurrentBrightness" works once and then fails with "Unspecified error".
            return (int)set.ItemIndex(0).Properties_.Item("CurrentBrightness").Value;
        }
        catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidCastException)
        {
            const int notSupported = unchecked((int)0x8004100C); // no display with a brightness of its own
            if (e.HResult != notSupported) Log.Write("Brightness: " + e.Message);
            return null;
        }
    });

    /// <summary>Set the level; while one change is being written only the latest value waits, so a dragged slider never queues up.</summary>
    public static void Set(int percent)
    {
        Interlocked.Exchange(ref s_pending, Math.Clamp(percent, 0, 100));
        Kick();
    }

    /// <summary>
    /// One writer at a time, on its own STA thread: WMI scripting called from the thread pool
    /// failed on this PC ("Unspecified error"). A value that arrives while the writer is letting
    /// go is picked up by checking once more after the release, so the last value always lands.
    /// </summary>
    static void Kick()
    {
        if (!Gate.Wait(0)) return;
        var thread = new Thread(() =>
        {
            try
            {
                dynamic? target = null;
                int value;
                while ((value = Interlocked.Exchange(ref s_pending, -1)) >= 0)
                {
                    try
                    {
                        if (target is null)
                        {
                            dynamic set = Connect().ExecQuery("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=TRUE");
                            if ((int)set.Count == 0) return;
                            target = set.ItemIndex(0);
                        }
                        // Through ExecMethod_ with typed in-parameters: the direct call
                        // target.WmiSetBrightness(1, v) works once, then fails with
                        // "Unspecified error" on this PC; ExecMethod_ works every time.
                        dynamic args = target.Methods_.Item("WmiSetBrightness").InParameters.SpawnInstance_();
                        args.Properties_.Item("Timeout").Value = 1;
                        args.Properties_.Item("Brightness").Value = value;
                        target.ExecMethod_("WmiSetBrightness", args);
                    }
                    catch (Exception e) when (e is COMException or RuntimeBinderException or InvalidCastException)
                    {
                        Log.Write("Brightness " + value + "%: " + e.Message);
                        target = null; // connect again for the next value
                    }
                }
            }
            finally { Gate.Release(); }
            if (Volatile.Read(ref s_pending) >= 0) Kick();
        }) { IsBackground = true, Name = "Brightness" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    static dynamic Connect()
    {
        Type type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator") ?? throw new COMException("WMI scripting is not available");
        dynamic locator = Activator.CreateInstance(type)!;
        return locator.ConnectServer(".", @"root\wmi");
    }
}
