using System.Runtime.InteropServices;
using static TryMe.Com;

namespace TryMe;

/// <summary>Reads a picture file straight into a <see cref="LiveSurface"/> (Windows' own image decoder).</summary>
internal static unsafe class Picture
{
    static readonly Guid Factory = new("cacaf262-9370-4615-a13b-9f5539da4c0a"), FactoryId = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), Bgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910");
    [DllImport("ole32.dll")] static extern int CoCreateInstance(in Guid type, IntPtr outer, uint context, in Guid iid, out IntPtr made);

    public static LiveSurface Load(string path)
    {
        IntPtr factory = 0, decoder = 0, frame = 0, converter = 0;
        try
        {
            Check(CoCreateInstance(Factory, 0, 1, FactoryId, out factory));
            fixed (char* file = path)
                Check(((delegate* unmanaged<IntPtr, char*, Guid*, uint, int, IntPtr*, int>)Slot(factory, 3))(factory, file, null, 0x80000000, 0, &decoder));
            Check(((delegate* unmanaged<IntPtr, uint, IntPtr*, int>)Slot(decoder, 13))(decoder, 0, &frame));
            Check(((delegate* unmanaged<IntPtr, IntPtr*, int>)Slot(factory, 10))(factory, &converter));
            Guid format = Bgra;
            Check(((delegate* unmanaged<IntPtr, IntPtr, Guid*, int, IntPtr, double, int, int>)Slot(converter, 8))(converter, frame, &format, 0, 0, 0, 0));
            uint w, h;
            Check(((delegate* unmanaged<IntPtr, uint*, uint*, int>)Slot(converter, 3))(converter, &w, &h));
            var surface = new LiveSurface((int)w, (int)h);
            int result = ((delegate* unmanaged<IntPtr, void*, uint, uint, byte*, int>)Slot(converter, 7))(converter, null, w * 4, w * h * 4, (byte*)surface.Pixels);
            if (result < 0)
            {
                surface.Dispose();
                Check(result);
            }
            return surface;
        }
        finally
        {
            Release(ref converter);
            Release(ref frame);
            Release(ref decoder);
            Release(ref factory);
        }
    }
}
