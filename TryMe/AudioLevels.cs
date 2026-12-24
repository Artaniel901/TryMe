using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>
/// How loud each part of the music is right now, taken from what the speakers play (WASAPI
/// loopback). Sound is only measured, never stored. Call <see cref="Read"/> once per frame.
/// An open recording keeps a PC from going to sleep, so it is only opened while <see cref="Playing"/>
/// says that an app plays something, and <see cref="Rest"/> closes it again.
/// </summary>
/// <param name="failed">Told when Windows refuses something, once per kind: a refusal looks just like silence.</param>
internal sealed unsafe class AudioLevels(Action<Exception>? failed = null) : IDisposable
{
    public const int Bands = 12;
    const int Size = 1024;
    readonly float[] _ring = new float[Size];
    int _at;
    readonly Spectrum _spectrum = new(Size, Bands);
    IAudioClient? _client;
    IAudioCaptureClient? _capture;
    int _channels, _rate = 48000;
    bool _isFloat;
    long _retryAt;

    /// <summary>Levels 0..1 per band, bass first. Zero when nothing plays.</summary>
    public ReadOnlySpan<float> Read(float seconds)
    {
        bool heard = false;
        try
        {
            if (_client is null && Environment.TickCount64 >= _retryAt) Open();
            if (_capture is not null) heard = Drain();
        }
        catch (Exception e)
        {
            Tell(e);
            Close(); // the speaker was unplugged or changed: look again in two seconds
            _retryAt = Environment.TickCount64 + 2000;
        }
        if (!heard) Array.Clear(_ring); // loopback delivers nothing while no app plays sound
        return _spectrum.Update(_ring, _at, _rate, seconds);
    }

    bool Drain()
    {
        bool any = false;
        while (_capture!.GetNextPacketSize(out uint waiting) is var hr)
        {
            Marshal.ThrowExceptionForHR(hr);
            if (waiting == 0) return any || Environment.TickCount64 - _lastSound < 120;
            Marshal.ThrowExceptionForHR(_capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
            bool silent = (flags & 2) != 0;
            for (uint f = 0; f < frames; f++)
            {
                float sum = 0;
                if (!silent)
                    for (int c = 0; c < _channels; c++)
                        sum += _isFloat ? ((float*)data)[f * _channels + c] : ((short*)data)[f * _channels + c] / 32768f;
                _ring[_at] = sum / _channels;
                _at = _at + 1 & Size - 1;
            }
            Marshal.ThrowExceptionForHR(_capture.ReleaseBuffer(frames));
            any = true;
            _lastSound = Environment.TickCount64;
        }
        return any;
    }
    long _lastSound;

    void Open()
    {
        IMMDeviceEnumerator devices = Devices();
        int found = devices.GetDefaultAudioEndpoint(0, 1, out IMMDevice? device);
        if (found == NoSpeaker) { _retryAt = Environment.TickCount64 + 2000; return; }
        Marshal.ThrowExceptionForHR(found);
        Guid iid = typeof(IAudioClient).GUID;
        Marshal.ThrowExceptionForHR(device!.Activate(ref iid, 23, IntPtr.Zero, out object client));
        var audio = (IAudioClient)client;
        Marshal.ThrowExceptionForHR(audio.GetMixFormat(out IntPtr format));
        try
        {
            _channels = (ushort)Marshal.ReadInt16(format, 2);
            _rate = Marshal.ReadInt32(format, 4);
            _isFloat = Marshal.ReadInt16(format, 14) == 32;
            const int Loopback = 0x20000;
            Marshal.ThrowExceptionForHR(audio.Initialize(0, Loopback, 2_000_000, 0, format, IntPtr.Zero));
        }
        finally { Marshal.FreeCoTaskMem(format); }
        iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(audio.GetService(ref iid, out object capture));
        Marshal.ThrowExceptionForHR(audio.Start());
        (_client, _capture) = (audio, (IAudioCaptureClient)capture);
        Marshal.ReleaseComObject(device);
        Marshal.ReleaseComObject(devices);
    }

    void Close()
    {
        if (_client is not null) { _client.Stop(); Marshal.ReleaseComObject(_client); }
        if (_capture is not null) Marshal.ReleaseComObject(_capture);
        (_client, _capture) = (null, null);
    }

    /// <summary>Let go of the recording; <see cref="Read"/> opens it again.</summary>
    public void Rest()
    {
        if (_client is not null) Close();
    }

    public void Dispose()
    {
        Close();
        DropMeter();
    }

    // ---- is there any sound? Windows' own peak meter answers without a stream of ours ----

    const int NoSpeaker = unchecked((int)0x80070490);
    IAudioMeterInformation? _meter;
    long _meterAge = long.MinValue / 2;

    internal bool HasMeter => _meter is not null;
    internal bool Records => _capture is not null;

    /// <summary>Whether an app plays sound right now. Follows the default speaker with a delay of a few seconds.</summary>
    public bool Playing()
    {
        try
        {
            long now = Environment.TickCount64;
            if (now - _meterAge > (_meter is null ? 2000 : 5000))
            {
                DropMeter();
                _meterAge = now;
                IMMDeviceEnumerator devices = Devices();
                int found = devices.GetDefaultAudioEndpoint(0, 1, out IMMDevice? device);
                Marshal.ReleaseComObject(devices);
                if (found == NoSpeaker) return false;
                Marshal.ThrowExceptionForHR(found);
                Guid iid = typeof(IAudioMeterInformation).GUID;
                int made = device!.Activate(ref iid, 23, IntPtr.Zero, out object meter);
                Marshal.ReleaseComObject(device);
                Marshal.ThrowExceptionForHR(made);
                _meter = (IAudioMeterInformation)meter;
            }
            if (_meter is null) return false;
            Marshal.ThrowExceptionForHR(_meter.GetPeakValue(out float peak));
            return peak > 0.0005f;
        }
        catch (Exception e) { Tell(e); }
        DropMeter();
        return false;
    }

    readonly HashSet<int> _told = [];

    void Tell(Exception e)
    {
        if (_told.Add(e.HResult)) failed?.Invoke(e);
    }

    void DropMeter()
    {
        if (_meter is not null) Marshal.ReleaseComObject(_meter);
        _meter = null;
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation { [PreserveSig] int GetPeakValue(out float peak); }

    /// <summary>
    /// A device list of our own. With "new", .NET would hand out the object that the volume in the Menu
    /// Bar already has: of another class, and tied to the thread of the windows.
    /// </summary>
    static IMMDeviceEnumerator Devices()
    {
        Guid list = new("BCDE0395-E52F-467C-8E3D-C4579291692E"), iid = typeof(IMMDeviceEnumerator).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ref list, IntPtr.Zero, 23, ref iid, out IntPtr raw));
        try { return (IMMDeviceEnumerator)Marshal.GetUniqueObjectForIUnknown(raw); }
        finally { Marshal.Release(raw); }
    }

    [DllImport("ole32.dll")] static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int context, ref Guid iid, out IntPtr instance);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance); }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, int flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

/// <summary>Sound samples to smoothed loudness per band. No Windows calls, so it can be tested alone.</summary>
internal sealed class Spectrum
{
    readonly int _size;
    readonly float[] _re, _im, _window, _levels;
    float _loudest = 0.05f;

    public Spectrum(int size, int bands)
    {
        _size = size;
        (_re, _im, _window, _levels) = (new float[size], new float[size], new float[size], new float[bands]);
        for (int i = 0; i < size; i++) _window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / (size - 1));
    }

    /// <param name="ring">The last samples; <paramref name="start"/> is the oldest one.</param>
    public ReadOnlySpan<float> Update(float[] ring, int start, int rate, float seconds)
    {
        for (int i = 0; i < _size; i++)
        {
            _re[i] = ring[start + i & _size - 1] * _window[i];
            _im[i] = 0;
        }
        Transform(_re, _im);
        // Bands get wider towards the treble, as hearing does: 40 Hz to 14 kHz.
        float peak = 0;
        Span<float> now = stackalloc float[_levels.Length];
        for (int b = 0; b < now.Length; b++)
        {
            float from = 40 * MathF.Pow(350, b / (float)now.Length), to = 40 * MathF.Pow(350, (b + 1f) / now.Length);
            int lo = Math.Max(1, (int)(from * _size / rate)), hi = Math.Clamp((int)(to * _size / rate), lo + 1, _size / 2);
            float sum = 0;
            for (int k = lo; k < hi; k++) sum = Math.Max(sum, MathF.Sqrt(_re[k] * _re[k] + _im[k] * _im[k]));
            now[b] = sum * (1 + b * 0.35f) * 4 / _size; // treble carries less energy than bass
            peak = Math.Max(peak, now[b]);
        }
        // Follow the overall loudness slowly, so quiet and loud songs both use the whole range.
        _loudest = Math.Max(0.02f, Math.Max(peak, _loudest * MathF.Exp(-seconds / 6)));
        for (int b = 0; b < now.Length; b++)
        {
            float target = Math.Clamp(now[b] / _loudest, 0, 1);
            target *= target > 0 ? MathF.Sqrt(target) : 0;
            float speed = target > _levels[b] ? 28 : 5.5f; // quick to rise, slow to fall
            _levels[b] += (target - _levels[b]) * (1 - MathF.Exp(-seconds * speed));
            if (_levels[b] < 0.001f) _levels[b] = 0;
        }
        return _levels;
    }

    /// <summary>In-place radix-2 Fourier transform.</summary>
    static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            float angle = -2 * MathF.PI / len, wr = MathF.Cos(angle), wi = MathF.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                float cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    float xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    (re[b], im[b]) = (re[a] - xr, im[a] - xi);
                    (re[a], im[a]) = (re[a] + xr, im[a] + xi);
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}
