using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>Direct calls into COM objects by their place in the method table. No wrappers, so nothing is left to the garbage collector.</summary>
internal static unsafe class Com
{
    public static void* Slot(IntPtr com, int index) => (*(void***)com)[index];

    public static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    public static void Release(ref IntPtr com)
    {
        if (com != 0) ((delegate* unmanaged<IntPtr, uint>)Slot(com, 2))(com);
        com = 0;
    }

    public static IntPtr Ask(IntPtr com, in Guid id)
    {
        IntPtr made;
        fixed (Guid* iid = &id)
            Check(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Slot(com, 0))(com, iid, &made));
        return made;
    }
}
