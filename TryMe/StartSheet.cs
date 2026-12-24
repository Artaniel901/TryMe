using System.Runtime.InteropServices;

namespace TryMe;

/// <summary>The part of a picture that is not empty. X and Y say where it stands in the whole. Premultiplied BGRA, top row first.</summary>
public readonly record struct Cut(int X, int Y, int Width, int Height, uint[] Pixels)
{
    public static Cut From(uint[] all, int width) => From(all, width, 0, width);

    /// <summary>From some of the columns only. X counts from the first of them.</summary>
    public static Cut From(uint[] all, int width, int first, int columns)
    {
        int height = width == 0 ? 0 : all.Length / width, left = columns, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < columns; x++)
                if (all[y * width + first + x] != 0)
                {
                    (left, right) = (Math.Min(left, x), Math.Max(right, x));
                    (top, bottom) = (Math.Min(top, y), y);
                }
        if (right < 0) return new Cut(0, 0, 0, 0, []);
        int w = right - left + 1, h = bottom - top + 1;
        var pixels = new uint[w * h];
        for (int y = 0; y < h; y++) Array.Copy(all, (top + y) * width + first + left, pixels, y * w, w);
        return new Cut(left, top, w, h, pixels);
    }

    public Cut Moved(int x, int y = 0) => this with { X = X + x, Y = Y + y };
}

/// <summary>
/// The picture for the next sign-in: numbers, words and pictures one after another, in
/// the order in which Starter\Start.cpp reads them. Everything stands on four bytes.
/// </summary>
public sealed class StartSheet
{
    const int Magic = 0x3350424D; // "MBP3"; another number whenever the order changes
    const int Head = 3; // the magic, the size of the whole and a sum over the rest, so that a broken one is never used

    readonly MemoryStream _bytes = new();
    readonly BinaryWriter _to;

    public StartSheet()
    {
        _to = new BinaryWriter(_bytes);
        Add(Magic, 0, 0);
    }

    public void Add(params int[] numbers)
    {
        foreach (int number in numbers) _to.Write(number);
    }

    public void AddReal(double number) => _to.Write((float)number);

    public void Add(uint[] pixels) => _to.Write(MemoryMarshal.AsBytes<uint>(pixels));

    public void Add(Cut picture)
    {
        Add(picture.X, picture.Y, picture.Width, picture.Height);
        Add(picture.Pixels);
    }

    /// <summary>Its length, its letters, and one or two zeros.</summary>
    public void Add(string words)
    {
        Add(words.Length);
        foreach (char c in words + (words.Length % 2 == 0 ? "\0\0" : "\0")) _to.Write((ushort)c);
    }

    public byte[] Finish()
    {
        byte[] all = _bytes.ToArray();
        Span<uint> numbers = MemoryMarshal.Cast<byte, uint>(all.AsSpan());
        numbers[1] = (uint)all.Length;
        numbers[2] = Sum(numbers[Head..]);
        return all;
    }

    /// <summary>The same in about a tenth of the room: the size it had, then what Windows packed (XPRESS with Huffman).</summary>
    public static byte[] Pack(byte[] all)
    {
        const ushort how = 4;
        Marshal.ThrowExceptionForHR(RtlGetCompressionWorkSpaceSize(how, out uint work, out _));
        var packed = new byte[4 + all.Length + all.Length / 8 + 4096]; // noise grows a little
        Marshal.ThrowExceptionForHR(RtlCompressBuffer(how, all, all.Length, ref packed[4], packed.Length - 4, 4096, out int size, new byte[work]));
        BitConverter.TryWriteBytes(packed, all.Length);
        return packed[..(4 + size)];
    }

    [DllImport("ntdll.dll")] static extern int RtlGetCompressionWorkSpaceSize(ushort how, out uint work, out uint fragment);
    [DllImport("ntdll.dll")] static extern int RtlCompressBuffer(ushort how, byte[] from, int size, ref byte to, int room, int chunk, out int used, byte[] work);

    static uint Sum(ReadOnlySpan<uint> numbers)
    {
        uint sum = 2166136261;
        foreach (uint number in numbers) sum = unchecked((sum ^ number) * 16777619);
        return sum;
    }
}
