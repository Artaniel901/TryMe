using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace TryMe;

/// <summary>Volume and mute state of the default speaker, with change notifications from Windows.</summary>
internal sealed class AudioWatcher : IDisposable
{
    /// <summary>Raised on the UI thread after level, mute or the default device changed.</summary>
    public event Action? Changed;
    public bool Available { get; private set; }
    public float Level { get; private set; }
    public bool Muted { get; private set; }

    readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    readonly Listener _listener;
    IMMDeviceEnumerator? _enumerator;
    IAudioEndpointVolume? _volume;
    int _pending;      // 1 while a refresh is queued, so bursts of callbacks cost one refresh
    int _deviceChanged; // 1 when the default device must be looked up again

    public AudioWatcher()
    {
        _listener = new Listener(this);
        try
        {
            _enumerator = (IMMDeviceEnumerator)(object)new MMDeviceEnumerator();
            _enumerator.RegisterEndpointNotificationCallback(_listener);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write(e); }
        Attach();
        Read();
    }

    /// <summary>Right after the sign-in there may have been no speaker yet: look again.</summary>
    public void Look()
    {
        if (!Available) Queue(true);
    }

    void Attach()
    {
        Detach();
        if (_enumerator is null) return;
        const int Render = 0, Multimedia = 1, ClsCtxAll = 23;
        if (_enumerator.GetDefaultAudioEndpoint(Render, Multimedia, out IMMDevice? device) != 0 || device is null) return;
        try
        {
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out object obj) != 0) return;
            _volume = (IAudioEndpointVolume)obj;
            _volume.RegisterControlChangeNotify(_listener);
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    void Detach()
    {
        if (_volume is null) return;
        _volume.UnregisterControlChangeNotify(_listener);
        Marshal.ReleaseComObject(_volume);
        _volume = null;
    }

    void Read()
    {
        bool available = false, muted = false;
        float level = 0;
        if (_volume is not null && _volume.GetMasterVolumeLevelScalar(out level) == 0 && _volume.GetMute(out muted) == 0) available = true;
        if (available == Available && muted == Muted && Math.Abs(level - Level) < 0.005f) return;
        (Available, Level, Muted) = (available, level, muted);
        Changed?.Invoke();
    }

    /// <summary>Set the speaker volume (0..1); unmutes when the level is raised above zero.</summary>
    public void SetLevel(float level)
    {
        if (_volume is null) return;
        Guid context = Guid.Empty;
        _volume.SetMasterVolumeLevelScalar(Math.Clamp(level, 0f, 1f), ref context);
        if (level > 0.001f && Muted) _volume.SetMute(false, ref context);
        Read();
    }

    public void SetMuted(bool muted)
    {
        if (_volume is null) return;
        Guid context = Guid.Empty;
        _volume.SetMute(muted, ref context);
        Read();
    }

    /// <summary>Callbacks arrive on audio threads; they only queue work for the UI thread.</summary>
    void Queue(bool deviceChanged)
    {
        if (deviceChanged) Interlocked.Exchange(ref _deviceChanged, 1);
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        _dispatcher.BeginInvoke(() =>
        {
            Interlocked.Exchange(ref _pending, 0);
            try
            {
                if (Interlocked.Exchange(ref _deviceChanged, 0) == 1) Attach();
                Read();
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write(e); }
        });
    }

    public void Dispose()
    {
        try
        {
            Detach();
            _enumerator?.UnregisterEndpointNotificationCallback(_listener);
        }
        catch (Exception e) when (e is COMException or InvalidComObjectException) { }
        _enumerator = null;
    }

    sealed class Listener : IAudioEndpointVolumeCallback, IMMNotificationClient
    {
        readonly AudioWatcher _owner;
        public Listener(AudioWatcher owner) { _owner = owner; }
        public int OnNotify(IntPtr data) { _owner.Queue(false); return 0; }
        public int OnDeviceStateChanged(string id, int state) { _owner.Queue(true); return 0; }
        public int OnDeviceAdded(string id) => 0;
        public int OnDeviceRemoved(string id) { _owner.Queue(true); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string? id) { _owner.Queue(true); return 0; }
        public int OnPropertyValueChanged(string id, Native.PROPERTYKEY key) => 0;
    }

    // ---- Core Audio COM interfaces (only the methods up to the ones used) ----

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    sealed class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice? device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object obj);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr data);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string id, int state);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string id);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? id);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string id, Native.PROPERTYKEY key);
    }
}
