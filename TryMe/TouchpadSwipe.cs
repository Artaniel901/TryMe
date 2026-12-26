using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace TryMe;

/// <summary>
/// Reads Precision Touchpad (HID UsagePage 0x0D / Usage 0x05) raw multi-finger contacts through
/// WM_INPUT and raises MacBook-style 3-finger swipe events (left/right direct app slide, up Mission
/// Control, down Show Desktop). Zero allocations per HID packet; works with normal user privileges.
/// </summary>
internal sealed unsafe class TouchpadSwipe : IDisposable
{
    const int WM_INPUT = 0x00FF;
    const uint RIM_TYPEHID = 2, RID_INPUT = 0x10000003, RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICEINFO = 0x2000000B;
    const uint RIDEV_REMOVE = 0x00000001, RIDEV_INPUTSINK = 0x00000100;
    const ushort PageGeneric = 0x01, PageDigitizer = 0x0D;
    const ushort UsageTouchpad = 0x05, UsageFinger = 0x22, UsageX = 0x30, UsageY = 0x31,
        UsageTip = 0x42, UsageConfidence = 0x47, UsageContactCount = 0x54;
    const int HidP_Input = 0, HIDP_STATUS_SUCCESS = 0x00110000;

    static bool? _available;
    /// <summary>True when this PC has a Windows Precision Touchpad exposing raw HID contacts.</summary>
    public static bool Available => _available ??= DetectPrecisionTouchpad();

    public event Action<SwipeKind>? Swiped;

    readonly HwndSource _window;
    readonly TouchpadGesture _gesture = new();
    readonly Dictionary<IntPtr, TouchpadDevice> _devices = new();
    byte[] _raw = new byte[128];
    bool _registered, _disposed;

    // Hybrid-mode multi-packet frame accumulator (parallel touchpads complete in a single report).
    int _expectedContacts, _seenSlots, _activeContacts;
    readonly double[] _xs = new double[8], _ys = new double[8];

    public TouchpadSwipe()
    {
        _window = new HwndSource(new HwndSourceParameters("TryMe touchpad") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });
        _window.AddHook(WndProc);
    }

    public void Set(bool on)
    {
        if (_disposed || on == _registered) return;
        if (on && !Available) return;
        var rid = new RAWINPUTDEVICE
        {
            UsagePage = PageDigitizer,
            Usage = UsageTouchpad,
            Flags = on ? RIDEV_INPUTSINK : RIDEV_REMOVE,
            Target = on ? _window.Handle : IntPtr.Zero,
        };
        if (RegisterRawInputDevices(ref rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            _registered = on;
            _gesture.Reset();
            ResetFrame();
        }
        else if (on) Log.Write("RegisterRawInputDevices(touchpad) failed: " + Marshal.GetLastWin32Error());
    }

    public void Dispose()
    {
        if (_disposed) return;
        Set(false);
        _disposed = true;
        _devices.Clear();
        _window.Dispose();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT && _registered) ReadPacket(lParam);
        return IntPtr.Zero;
    }

    void ReadPacket(IntPtr rawHandle)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        if (GetRawInputData(rawHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize) != 0 || size < headerSize + 8) return;
        if (size > _raw.Length) _raw = new byte[size];

        fixed (byte* p = _raw)
        {
            if (GetRawInputData(rawHandle, RID_INPUT, (IntPtr)p, ref size, headerSize) != size) return;
            RAWINPUTHEADER* header = (RAWINPUTHEADER*)p;
            if (header->Type != RIM_TYPEHID) return;

            TouchpadDevice? dev = GetDevice(header->Device);
            if (dev is null || dev.Slots.Length == 0) return;

            uint hidSize = *(uint*)(p + headerSize);
            uint hidCount = *(uint*)(p + headerSize + 4);
            if (hidSize == 0 || hidCount == 0 || headerSize + 8 + (ulong)hidSize * hidCount > size) return;

            byte* reports = p + headerSize + 8;
            long nowMs = Environment.TickCount64;
            fixed (byte* preparsed = dev.Preparsed)
            {
                for (uint i = 0; i < hidCount; i++)
                    ProcessReport(dev, preparsed, reports + i * hidSize, hidSize, nowMs);
            }
        }
    }

    void ProcessReport(TouchpadDevice dev, byte* preparsed, byte* report, uint reportLen, long nowMs)
    {
        if (HidP_GetUsageValue(HidP_Input, PageDigitizer, 0, UsageContactCount, out uint count, (IntPtr)preparsed, (IntPtr)report, reportLen) != HIDP_STATUS_SUCCESS)
            return;

        if (count > 0)
        {
            _expectedContacts = (int)count;
            _seenSlots = 0;
            _activeContacts = 0;
        }
        else if (_expectedContacts <= 0) return;

        ushort* usages = stackalloc ushort[16];
        foreach (ContactSlot slot in dev.Slots)
        {
            uint usageLen = 16;
            if (HidP_GetUsages(HidP_Input, PageDigitizer, slot.Link, usages, ref usageLen, (IntPtr)preparsed, (IntPtr)report, reportLen) == HIDP_STATUS_SUCCESS)
            {
                bool tip = false, confident = !slot.HasConfidence;
                for (uint u = 0; u < usageLen; u++)
                {
                    if (usages[u] == UsageTip) tip = true;
                    else if (usages[u] == UsageConfidence) confident = true;
                }
                if (tip && confident
                    && HidP_GetUsageValue(HidP_Input, PageGeneric, slot.Link, UsageX, out uint rawX, (IntPtr)preparsed, (IntPtr)report, reportLen) == HIDP_STATUS_SUCCESS
                    && HidP_GetUsageValue(HidP_Input, PageGeneric, slot.Link, UsageY, out uint rawY, (IntPtr)preparsed, (IntPtr)report, reportLen) == HIDP_STATUS_SUCCESS)
                {
                    double nx = Math.Clamp((rawX - slot.MinX) / slot.SpanX, 0, 1);
                    double ny = Math.Clamp((rawY - slot.MinY) / slot.SpanY, 0, 1);
                    if (_activeContacts < _xs.Length)
                    {
                        _xs[_activeContacts] = nx;
                        _ys[_activeContacts] = ny;
                    }
                    _activeContacts++;
                }
            }
            _seenSlots++;
        }

        if (_seenSlots < _expectedContacts) return;

        int n = Math.Min(_activeContacts, _xs.Length);
        double avgX = 0, avgY = 0, spread = 0;
        if (n > 0)
        {
            for (int i = 0; i < n; i++) { avgX += _xs[i]; avgY += _ys[i]; }
            avgX /= n;
            avgY /= n;
            if (n >= 2)
            {
                for (int i = 0; i < n; i++) spread += double.Hypot(_xs[i] - avgX, _ys[i] - avgY);
                spread /= n;
            }
        }
        SwipeKind kind = _gesture.Update(_activeContacts, avgX, avgY, spread, nowMs);
        ResetFrame();
        if (kind != SwipeKind.None) Swiped?.Invoke(kind);
    }

    void ResetFrame() => (_expectedContacts, _seenSlots, _activeContacts) = (0, 0, 0);

    TouchpadDevice? GetDevice(IntPtr handle)
    {
        if (_devices.TryGetValue(handle, out TouchpadDevice? cached)) return cached;
        TouchpadDevice? parsed = ParseDevice(handle);
        if (parsed is not null) _devices[handle] = parsed;
        return parsed;
    }

    static TouchpadDevice? ParseDevice(IntPtr handle)
    {
        uint size = 0;
        if (GetRawInputDeviceInfoW(handle, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size) != 0 || size == 0) return null;
        byte[] preparsed = new byte[size];
        fixed (byte* p = preparsed)
        {
            if (GetRawInputDeviceInfoW(handle, RIDI_PREPARSEDDATA, (IntPtr)p, ref size) == unchecked((uint)-1)) return null;
            if (HidP_GetCaps((IntPtr)p, out HIDP_CAPS caps) != HIDP_STATUS_SUCCESS) return null;
            if (caps.UsagePage != PageDigitizer || caps.Usage != UsageTouchpad) return null;

            ushort valLen = caps.NumberInputValueCaps;
            var vals = new HIDP_VALUE_CAPS[valLen];
            if (valLen == 0 || HidP_GetValueCaps(HidP_Input, vals, ref valLen, (IntPtr)p) != HIDP_STATUS_SUCCESS) return null;

            ushort btnLen = caps.NumberInputButtonCaps;
            var btns = new HIDP_BUTTON_CAPS[btnLen];
            if (btnLen > 0) HidP_GetButtonCaps(HidP_Input, btns, ref btnLen, (IntPtr)p);

            var tips = new HashSet<ushort>();
            var confs = new HashSet<ushort>();
            for (int i = 0; i < btnLen; i++)
            {
                if (btns[i].UsagePage != PageDigitizer || btns[i].LinkUsagePage != PageDigitizer || btns[i].LinkUsage != UsageFinger) continue;
                if (btns[i].UsageMin <= UsageTip && UsageTip <= btns[i].UsageMax) tips.Add(btns[i].LinkCollection);
                if (btns[i].UsageMin <= UsageConfidence && UsageConfidence <= btns[i].UsageMax) confs.Add(btns[i].LinkCollection);
            }

            var xs = new Dictionary<ushort, (int Min, int Max)>();
            var ys = new Dictionary<ushort, (int Min, int Max)>();
            for (int i = 0; i < valLen; i++)
            {
                ref HIDP_VALUE_CAPS v = ref vals[i];
                if (v.LinkUsagePage != PageDigitizer || v.LinkUsage != UsageFinger || v.UsagePage != PageGeneric) continue;
                if (v.LogicalMax <= v.LogicalMin) continue;
                if (v.UsageMin == UsageX) xs[v.LinkCollection] = (v.LogicalMin, v.LogicalMax);
                else if (v.UsageMin == UsageY) ys[v.LinkCollection] = (v.LogicalMin, v.LogicalMax);
            }

            var slots = new List<ContactSlot>();
            foreach (ushort link in xs.Keys.Intersect(ys.Keys).Intersect(tips).OrderBy(l => l))
            {
                var (minX, maxX) = xs[link];
                var (minY, maxY) = ys[link];
                slots.Add(new ContactSlot(link, minX, maxX - minX, minY, maxY - minY, confs.Contains(link)));
            }
            return slots.Count == 0 ? null : new TouchpadDevice(preparsed, slots.ToArray());
        }
    }

    static bool DetectPrecisionTouchpad()
    {
        uint count = 0;
        uint itemSize = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        if (GetRawInputDeviceList(null, ref count, itemSize) != 0 || count == 0) return false;
        var list = new RAWINPUTDEVICELIST[count];
        if (GetRawInputDeviceList(list, ref count, itemSize) == unchecked((uint)-1)) return false;
        uint infoSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO>();
        for (int i = 0; i < count; i++)
        {
            if (list[i].Type != RIM_TYPEHID) continue;
            var info = new RID_DEVICE_INFO { Size = infoSize };
            uint sz = infoSize;
            if (GetRawInputDeviceInfoW(list[i].Device, RIDI_DEVICEINFO, ref info, ref sz) != unchecked((uint)-1)
                && info.Hid.UsagePage == PageDigitizer && info.Hid.Usage == UsageTouchpad)
                return true;
        }
        return false;
    }

    readonly record struct ContactSlot(ushort Link, int MinX, double SpanX, int MinY, double SpanY, bool HasConfidence);
    sealed record TouchpadDevice(byte[] Preparsed, ContactSlot[] Slots);

    // ---- Win32 / HID structs & imports -------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint Type, Size; public IntPtr Device, WParam; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }

    [StructLayout(LayoutKind.Sequential)]
    struct RID_DEVICE_INFO_HID { public uint VendorId, ProductId, VersionNumber; public ushort UsagePage, Usage; }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    struct RID_DEVICE_INFO
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(4)] public uint Type;
        [FieldOffset(8)] public RID_DEVICE_INFO_HID Hid;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices;
        public ushort NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_VALUE_CAPS
    {
        public ushort UsagePage;
        public byte ReportId, IsAlias;
        public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute, HasNull, Reserved;
        public ushort BitSize, ReportCount;
        public fixed ushort Reserved2[5];
        public uint UnitsExp, Units;
        public int LogicalMin, LogicalMax, PhysicalMin, PhysicalMax;
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HIDP_BUTTON_CAPS
    {
        public ushort UsagePage;
        public byte ReportId, IsAlias;
        public ushort BitField, LinkCollection, LinkUsage, LinkUsagePage;
        public byte IsRange, IsStringRange, IsDesignatorRange, IsAbsolute;
        public fixed uint Reserved[10];
        public ushort UsageMin, UsageMax, StringMin, StringMax, DesignatorMin, DesignatorMax, DataIndexMin, DataIndexMax;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(ref RAWINPUTDEVICE device, uint count, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll")]
    static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[]? list, ref uint count, uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, ref RID_DEVICE_INFO data, ref uint size);
    [DllImport("hid.dll")]
    static extern int HidP_GetCaps(IntPtr preparsed, out HIDP_CAPS caps);
    [DllImport("hid.dll")]
    static extern int HidP_GetValueCaps(int reportType, [Out] HIDP_VALUE_CAPS[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")]
    static extern int HidP_GetButtonCaps(int reportType, [Out] HIDP_BUTTON_CAPS[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")]
    static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint reportLen);
    [DllImport("hid.dll")]
    static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usages, ref uint usageLen, IntPtr preparsed, IntPtr report, uint reportLen);
}
