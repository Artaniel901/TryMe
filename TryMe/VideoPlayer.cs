using System.Runtime.InteropServices;
using static TryMe.Com;

namespace TryMe;

/// <summary>
/// One video without sound and without end, as a swap chain for a <see cref="Stage"/>. The graphics
/// card decodes, scales and converts it; this process only passes the pictures along.
/// </summary>
internal sealed unsafe class VideoPlayer : IDisposable
{
    const uint VideoStream = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE;

    readonly List<IntPtr> _owned = new();
    readonly Dictionary<(IntPtr Texture, uint Slice), IntPtr> _views = new();
    readonly IntPtr _reader, _videoDevice, _videoContext, _enumerator, _processor, _output;
    IntPtr _sample;
    readonly bool _started;

    public IntPtr SwapChain { get; }
    public int VideoWidth { get; }
    public int VideoHeight { get; }

    /// <summary>Opens the video for a screen of this size; what sticks out on either side is cut off.</summary>
    public VideoPlayer(string path, int width, int height)
    {
        try
        {
            Check(MFStartup(0x00020070, 1)); // without network
            _started = true;
            const uint video = 0x800, bgra = 0x20;
            Check(D3D11CreateDevice(0, 1, 0, video | bgra, null, 0, 7, out IntPtr device, out _, out IntPtr context));
            Own(device);
            Own(context);
            IntPtr guard = Own(Ask(device, new("9B7E4E00-342C-4106-A19F-4F2704F689F0"))); // ID3D10Multithread
            ((delegate* unmanaged<IntPtr, int, int>)Slot(guard, 5))(guard, 1);

            Check(MFCreateDXGIDeviceManager(out uint token, out IntPtr manager));
            Own(manager);
            Check(((delegate* unmanaged<IntPtr, IntPtr, uint, int>)Slot(manager, 7))(manager, device, token));
            Check(MFCreateAttributes(out IntPtr options, 4));
            Own(options);
            Set(options, "ec822da2-e1e9-4b29-a0d8-563c719f5269", manager); // MF_SOURCE_READER_D3D_MANAGER
            Set(options, "a634a91c-822b-41b9-a494-4de4643612b0", 1u);      // hardware decoders
            Set(options, "9c27891a-ed7a-40e1-88e8-b22727a024ee", 1u);      // no pictures in reserve: saves half the memory
            Check(MFCreateSourceReaderFromURL(path, options, out _reader));
            Own(_reader);
            var select = (delegate* unmanaged<IntPtr, uint, int, int>)Slot(_reader, 4);
            Check(select(_reader, AllStreams, 0)); // no sound
            Check(select(_reader, VideoStream, 1));

            Check(MFCreateMediaType(out IntPtr wanted));
            Own(wanted);
            Set(wanted, "48eba18e-f8c9-4687-bf11-0a74c9f96a8f", new Guid("73646976-0000-0010-8000-00AA00389B71")); // video
            Set(wanted, "f7e34c9a-42e8-4714-b74b-cb29d72c35e5", new Guid("3231564E-0000-0010-8000-00AA00389B71")); // NV12
            Check(((delegate* unmanaged<IntPtr, uint, uint*, IntPtr, int>)Slot(_reader, 7))(_reader, VideoStream, null, wanted));
            IntPtr type;
            Check(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(_reader, 6))(_reader, VideoStream, &type));
            Own(type);
            Guid sizeKey = new("1652c33d-d6b2-4012-b834-72030849a37d");
            ulong size;
            Check(((delegate* unmanaged<IntPtr, Guid*, ulong*, int>)Slot(type, 8))(type, &sizeKey, &size));
            (VideoWidth, VideoHeight) = ((int)(size >> 32), (int)(uint)size);

            Guid factoryId = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
            Check(CreateDXGIFactory2(0, factoryId, out IntPtr factory));
            Own(factory);
            var chain = new SwapChainDescription { Width = (uint)width, Height = (uint)height, Format = 87, Samples = 1, Usage = 0x20, Buffers = 2, Effect = 4, Alpha = 3 };
            IntPtr made;
            Check(((delegate* unmanaged<IntPtr, IntPtr, SwapChainDescription*, IntPtr, IntPtr*, int>)Slot(factory, 24))(factory, device, &chain, 0, &made));
            SwapChain = Own(made);

            _videoDevice = Own(Ask(device, new("10EC4D5B-975A-4689-B9E4-D0AAC30FE333")));
            _videoContext = Own(Ask(context, new("61F21C45-3C0E-4A74-9CEA-67100D9AD5E4")));
            var content = new VideoContent { InRate = 60, InRateBase = 1, InWidth = (uint)VideoWidth, InHeight = (uint)VideoHeight, OutRate = 60, OutRateBase = 1, OutWidth = (uint)width, OutHeight = (uint)height };
            Check(((delegate* unmanaged<IntPtr, VideoContent*, IntPtr*, int>)Slot(_videoDevice, 10))(_videoDevice, &content, &made));
            _enumerator = Own(made);
            Check(((delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr*, int>)Slot(_videoDevice, 4))(_videoDevice, _enumerator, 0, &made));
            _processor = Own(made);
            Guid textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            Check(((delegate* unmanaged<IntPtr, uint, Guid*, IntPtr*, int>)Slot(SwapChain, 9))(SwapChain, 0, &textureId, &made));
            IntPtr back = Own(made);
            var outView = new OutputView { Dimension = 1 };
            Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, OutputView*, IntPtr*, int>)Slot(_videoDevice, 9))(_videoDevice, back, _enumerator, &outView, &made));
            _output = Own(made);

            // Fill the screen, keep the proportions, cut the rest off evenly.
            double scale = Math.Max(width / (double)VideoWidth, height / (double)VideoHeight);
            int w = (int)Math.Round(width / scale) & ~1, h = (int)Math.Round(height / scale) & ~1, x = (VideoWidth - w) / 2 & ~1, y = (VideoHeight - h) / 2 & ~1;
            var part = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
            var full = new RECT { Right = width, Bottom = height };
            ((delegate* unmanaged<IntPtr, IntPtr, uint, int, RECT*, void>)Slot(_videoContext, 30))(_videoContext, _processor, 0, 1, &part);
            ((delegate* unmanaged<IntPtr, IntPtr, uint, int, RECT*, void>)Slot(_videoContext, 31))(_videoContext, _processor, 0, 1, &full);
            ((delegate* unmanaged<IntPtr, IntPtr, uint, int, void>)Slot(_videoContext, 37))(_videoContext, _processor, 0, 0); // no driver "enhancements"
            uint bt709 = 0x14, screen = 0x20; // limited range BT.709 in, full range RGB out
            ((delegate* unmanaged<IntPtr, IntPtr, uint, uint*, void>)Slot(_videoContext, 28))(_videoContext, _processor, 0, &bt709);
            ((delegate* unmanaged<IntPtr, IntPtr, uint*, void>)Slot(_videoContext, 15))(_videoContext, _processor, &screen);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Decode the next picture; after the last one comes the first again. Returns its place in the video in seconds.</summary>
    public double Next(out bool again)
    {
        again = false;
        Release(ref _sample);
        while (true)
        {
            uint stream, flags;
            long time;
            IntPtr sample;
            Check(((delegate* unmanaged<IntPtr, uint, uint, uint*, uint*, long*, IntPtr*, int>)Slot(_reader, 9))(_reader, VideoStream, 0, &stream, &flags, &time, &sample));
            if (sample != 0)
            {
                _sample = sample;
                return time / 1e7;
            }
            if ((flags & 2) == 0) continue;            // only a change of format
            if (again) throw new InvalidDataException("The video has no pictures");
            again = true;
            Guid hundredNanoseconds = default;
            var start = new PropVariant { Type = 20 }; // VT_I8, 0
            Check(((delegate* unmanaged<IntPtr, Guid*, PropVariant*, int>)Slot(_reader, 8))(_reader, &hundredNanoseconds, &start));
        }
    }

    /// <summary>Put the decoded picture on the screen.</summary>
    public void Show()
    {
        if (_sample == 0) return;
        IntPtr buffer, texture;
        uint slice;
        Check(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(_sample, 40))(_sample, 0, &buffer));
        IntPtr surface = 0;
        try
        {
            surface = Ask(buffer, new("e7174cfa-1c9e-48b1-8866-626226bfc258")); // IMFDXGIBuffer
            Guid textureId = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
            Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Slot(surface, 3))(surface, &textureId, &texture));
            Check(((delegate* unmanaged<IntPtr, uint*, int>)Slot(surface, 4))(surface, &slice));
        }
        finally
        {
            Release(ref surface);
            Release(ref buffer);
        }
        if (_views.TryGetValue((texture, slice), out IntPtr view)) Release(ref texture);
        else
        {
            var input = new InputView { Dimension = 1, Slice = slice };
            Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, InputView*, IntPtr*, int>)Slot(_videoDevice, 8))(_videoDevice, texture, _enumerator, &input, &view));
            _views[(texture, slice)] = view;
            Own(texture);
            Own(view);
        }
        var stream = new VideoStreamData { Enable = 1, Surface = view };
        Check(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, uint, uint, VideoStreamData*, int>)Slot(_videoContext, 53))(_videoContext, _processor, _output, 0, 1, &stream));
        Check(((delegate* unmanaged<IntPtr, uint, uint, int>)Slot(SwapChain, 8))(SwapChain, 0, 0));
    }

    /// <summary>How many different pictures the decoder keeps on the graphics card (for the measurements).</summary>
    public int Pool => _views.Count;

    public void Dispose()
    {
        Release(ref _sample);
        for (int i = _owned.Count - 1; i >= 0; i--)
        {
            IntPtr com = _owned[i];
            Release(ref com);
        }
        _owned.Clear();
        _views.Clear();
        if (_started) _ = MFShutdown();
    }

    IntPtr Own(IntPtr com) { _owned.Add(com); return com; }

    static void Set(IntPtr attributes, string key, uint value) { Guid k = new(key); Check(((delegate* unmanaged<IntPtr, Guid*, uint, int>)Slot(attributes, 21))(attributes, &k, value)); }
    static void Set(IntPtr attributes, string key, Guid value) { Guid k = new(key); Check(((delegate* unmanaged<IntPtr, Guid*, Guid*, int>)Slot(attributes, 24))(attributes, &k, &value)); }
    static void Set(IntPtr attributes, string key, IntPtr value) { Guid k = new(key); Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr, int>)Slot(attributes, 27))(attributes, &k, value)); }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, R1, R2, R3; public long Value; public long More; }
    [StructLayout(LayoutKind.Sequential)] struct SwapChainDescription { public uint Width, Height, Format; public int Stereo; public uint Samples, Quality, Usage, Buffers, Scaling, Effect, Alpha, Flags; }
    [StructLayout(LayoutKind.Sequential)] struct VideoContent { public uint FrameFormat, InRate, InRateBase, InWidth, InHeight, OutRate, OutRateBase, OutWidth, OutHeight, Use; }
    [StructLayout(LayoutKind.Sequential)] struct InputView { public uint FourCC, Dimension, Mip, Slice; }
    [StructLayout(LayoutKind.Sequential)] struct OutputView { public uint Dimension, Mip, FirstSlice, Slices; }
    [StructLayout(LayoutKind.Sequential)] struct VideoStreamData { public int Enable; public uint Output, Picture, Past, Future; public IntPtr PastSurfaces, Surface, FutureSurfaces, PastRight, SurfaceRight, FutureRight; }

    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateAttributes(out IntPtr attributes, uint size);
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out IntPtr type);
    [DllImport("mfplat.dll")] static extern int MFCreateDXGIDeviceManager(out uint token, out IntPtr manager);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);
    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int driver, IntPtr software, uint flags, uint* levels, uint count, uint sdk, out IntPtr device, out uint level, out IntPtr context);
    [DllImport("dxgi.dll")] static extern int CreateDXGIFactory2(uint flags, in Guid iid, out IntPtr factory);
}
