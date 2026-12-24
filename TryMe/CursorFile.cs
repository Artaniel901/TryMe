namespace TryMe;

/// <summary>One size of a cursor: square BGRA pixels, top row first, alpha not premultiplied.</summary>
public sealed record CursorImage(int Size, int HotX, int HotY, byte[] Bgra);

/// <summary>Writes a Windows .cur file holding several sizes, so Windows picks the sharpest one for the display scale.</summary>
public static class CursorFile
{
    public static byte[] Build(IReadOnlyList<CursorImage> images)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((short)0); w.Write((short)2); w.Write((short)images.Count); // ICONDIR, type 2 = cursor
        var blobs = images.Select(Dib).ToList();
        int offset = 6 + 16 * images.Count;
        for (int i = 0; i < images.Count; i++)
        {
            CursorImage img = images[i];
            w.Write((byte)(img.Size >= 256 ? 0 : img.Size));
            w.Write((byte)(img.Size >= 256 ? 0 : img.Size));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)img.HotX); w.Write((short)img.HotY);
            w.Write(blobs[i].Length); w.Write(offset);
            offset += blobs[i].Length;
        }
        foreach (byte[] blob in blobs) w.Write(blob);
        return ms.ToArray();
    }

    /// <summary>BITMAPINFOHEADER + 32-bit colour rows (bottom-up) + an empty 1-bit mask (alpha decides).</summary>
    static byte[] Dib(CursorImage img)
    {
        int n = img.Size, maskStride = ((n + 31) / 32) * 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32);
        w.Write(0); w.Write(n * n * 4 + maskStride * n); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        for (int y = n - 1; y >= 0; y--) w.Write(img.Bgra, y * n * 4, n * 4);
        w.Write(new byte[maskStride * n]);
        return ms.ToArray();
    }
}
