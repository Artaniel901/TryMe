using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>Processor, memory, graphics card and battery for the control panel. Open only while the panel shows.</summary>
internal sealed unsafe class SystemMeters : IDisposable
{
    /// <param name="Gpu">Percent; not a number while Windows still opens the counter, null when it has none.</param>
    /// <param name="Battery">Percent; null on a PC without a battery.</param>
    /// <param name="Left">Time left on battery, once Windows has worked it out.</param>
    public readonly record struct Reading(double Cpu, double UsedGb, double AllGb, double? Gpu, int? Battery, bool PluggedIn, TimeSpan? Left);

    /// <summary>In the background: the first time in a program this takes Windows 0.15 to 0.5 seconds.</summary>
    readonly Task<(IntPtr Query, IntPtr Counter)> _graphics = Task.Run(OpenGraphics);
    long _idle, _kernel, _user;

    public SystemMeters() => GetSystemTimes(out _idle, out _kernel, out _user);

    static (IntPtr Query, IntPtr Counter) OpenGraphics()
    {
        if (PdhOpenQueryW(null, 0, out IntPtr query) != 0) return default;
        if (PdhAddEnglishCounterW(query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out IntPtr counter) != 0) return (query, 0);
        PdhCollectQueryData(query);
        return (query, counter);
    }

    /// <summary>The load since the previous call; call it about once a second.</summary>
    public Reading Read()
    {
        GetSystemTimes(out long idle, out long kernel, out long user);
        double cpu = Meters.Load(idle - _idle, kernel - _kernel, user - _user);
        (_idle, _kernel, _user) = (idle, kernel, user);
        var memory = new MEMORYSTATUSEX { Length = sizeof(MEMORYSTATUSEX) };
        GlobalMemoryStatusEx(ref memory);
        GetSystemPowerStatus(out SYSTEM_POWER_STATUS power);
        const double gb = 1024.0 * 1024 * 1024;
        return new Reading(cpu, (memory.TotalPhys - memory.AvailPhys) / gb, memory.TotalPhys / gb, Gpu(),
            (power.Flag & 128) != 0 || power.Percent > 100 ? null : power.Percent, power.AC == 1,
            power.Seconds == uint.MaxValue ? null : TimeSpan.FromSeconds(power.Seconds));
    }

    /// <summary>
    /// Windows counts per program and per engine. Programs on one engine add up; of several engines
    /// (two graphics cards) the busiest one is the answer, as in Task Manager.
    /// </summary>
    double? Gpu()
    {
        if (!_graphics.IsCompleted) return double.NaN;
        var (query, counter) = _graphics.Result;
        if (counter == 0 || PdhCollectQueryData(query) != 0) return null;
        uint size = 0, count = 0;
        PdhGetFormattedCounterArrayW(counter, 0x200, ref size, ref count, null);
        if (size == 0) return 0; // nothing draws at all
        void* buffer = NativeMemory.Alloc(size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, 0x200, ref size, ref count, buffer) != 0) return null;
            var engines = new Dictionary<int, double>();
            for (var item = (PDH_ITEM*)buffer; count > 0; count--, item++)
            {
                if (item->Status != 0) continue;
                // "pid_1234_luid_0x0_0xC5E1_phys_0_eng_0_engtype_3D": everything after the program is the engine.
                ReadOnlySpan<char> name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(item->Name);
                int at = name.IndexOf("luid");
                int engine = string.GetHashCode(at < 0 ? name : name[at..]);
                engines[engine] = engines.GetValueOrDefault(engine) + item->Value;
            }
            return engines.Count == 0 ? 0 : Math.Clamp(engines.Values.Max(), 0, 100);
        }
        finally { NativeMemory.Free(buffer); }
    }

    public void Dispose() => _graphics.ContinueWith(opened =>
    {
        if (opened.Result.Query != 0) PdhCloseQuery(opened.Result.Query);
    });

    [StructLayout(LayoutKind.Sequential)] struct PDH_ITEM { public char* Name; public int Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)] struct SYSTEM_POWER_STATUS { public byte AC, Flag, Percent, Saver; public uint Seconds, Full; }
    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public int Length; public uint Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, Extended; }

    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhOpenQueryW(string? source, nint user, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounterW(IntPtr query, string path, nint user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern int PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhCloseQuery(IntPtr query);
    [DllImport("pdh.dll")] static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, ref uint count, void* items);
}
