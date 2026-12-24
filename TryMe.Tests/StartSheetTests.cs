using System.Runtime.InteropServices;
using TryMe;

namespace TryMe.Tests;

public class StartSheetTests
{
    const uint Ink = 0xFF102030;

    static uint[] Picture(int width, int height, params (int X, int Y)[] ink)
    {
        var pixels = new uint[width * height];
        foreach (var (x, y) in ink) pixels[y * width + x] = Ink;
        return pixels;
    }

    static int[] Numbers(StartSheet sheet)
    {
        byte[] all = sheet.Finish();
        Assert.Equal(0, all.Length % 4);
        return MemoryMarshal.Cast<byte, int>(all).ToArray();
    }

    const int Head = 3;

    [Fact]
    public void A_cut_keeps_what_is_drawn_and_where_it_stands()
    {
        Cut cut = Cut.From(Picture(10, 6, (3, 2), (5, 4)), 10);
        Assert.Equal((3, 2, 3, 3), (cut.X, cut.Y, cut.Width, cut.Height));
        Assert.Equal(new[] { Ink, 0u, 0u, 0u, 0u, 0u, 0u, 0u, Ink }, cut.Pixels);
        Assert.Equal((-4, 7), (cut.Moved(-7, 5).X, cut.Moved(-7, 5).Y));
    }

    [Fact]
    public void A_cut_of_some_columns_leaves_the_neighbours_out()
    {
        Cut cut = Cut.From(Picture(12, 3, (1, 0), (6, 1), (7, 2), (10, 1)), 12, 5, 4);
        Assert.Equal((1, 1, 2, 2), (cut.X, cut.Y, cut.Width, cut.Height));
        Assert.Equal(new[] { Ink, 0u, 0u, Ink }, cut.Pixels);
    }

    [Theory]
    [InlineData(4, 4)]
    [InlineData(0, 0)]
    public void An_empty_picture_takes_no_room(int width, int height)
    {
        Cut cut = Cut.From(new uint[width * height], width);
        Assert.Equal((0, 0, 0, 0, 0), (cut.X, cut.Y, cut.Width, cut.Height, cut.Pixels.Length));
    }

    [Fact]
    public void The_sheet_begins_with_its_mark_its_size_and_a_sum()
    {
        var sheet = new StartSheet();
        sheet.Add(7, -8);
        sheet.AddReal(1.5);
        int[] all = Numbers(sheet);
        Assert.Equal(new[] { 0x3350424D, 24 }, all[..2]);
        Assert.Equal(new[] { 7, -8, BitConverter.SingleToInt32Bits(1.5f) }, all[Head..]);
        uint sum = 2166136261; // FNV-1a over whole numbers, as in Start.cpp
        foreach (int number in all[Head..]) sum = unchecked((sum ^ (uint)number) * 16777619);
        Assert.Equal((int)sum, all[2]);
    }

    [Fact]
    public void One_other_number_gives_another_sum()
    {
        int Sum(int last)
        {
            var sheet = new StartSheet();
            sheet.Add(1, 2, 3, last);
            return Numbers(sheet)[2];
        }
        Assert.NotEqual(Sum(4), Sum(5));
    }

    [Fact]
    public void A_picture_is_its_place_its_size_and_its_pixels()
    {
        var sheet = new StartSheet();
        sheet.Add(new Cut(-3, 4, 2, 1, [Ink, 0x01000000]));
        Assert.Equal(new[] { -3, 4, 2, 1, unchecked((int)Ink), 0x01000000 }, Numbers(sheet)[Head..]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData(@"D:\Q&A\é.exe")]
    public void Words_end_with_a_zero_on_whole_numbers(string words)
    {
        var sheet = new StartSheet();
        sheet.Add(words);
        sheet.Add(99);
        int[] all = Numbers(sheet)[Head..];
        Assert.Equal(words.Length, all[0]);
        Assert.Equal(words.Length / 2 + 3, all.Length); // the length, the letters, the 99
        string back = new(MemoryMarshal.Cast<int, char>(all.AsSpan(1, words.Length / 2 + 1)));
        Assert.Equal(words, back.TrimEnd('\0'));
        Assert.EndsWith("\0", back);
        Assert.Equal(99, all[^1]);
    }

    [Theory]
    [InlineData(12)]
    [InlineData(400)]
    [InlineData(300_000)]
    public void Packed_and_unpacked_it_is_the_same(int size)
    {
        var all = new byte[size];
        for (int i = 0; i < size; i++) all[i] = (byte)(i % 97 < 60 ? 0 : i * 31 >> 3); // half of it empty, like the pictures
        byte[] packed = StartSheet.Pack(all);
        Assert.Equal(size, BitConverter.ToInt32(packed));
        var back = new byte[size];
        Assert.Equal(0, RtlGetCompressionWorkSpaceSize(4, out uint one, out uint two));
        Assert.Equal(0, RtlDecompressBufferEx(4, back, size, packed[4..], packed.Length - 4, out int got, new byte[Math.Max(one, two)])); // as in Start.cpp
        Assert.Equal(size, got);
        Assert.Equal(all, back);
        if (size > 1000) Assert.True(packed.Length < size / 2, $"{packed.Length} of {size}");
    }

    [Fact]
    public void Noise_that_cannot_be_packed_still_comes_back()
    {
        var all = new byte[200_000];
        new Random(5).NextBytes(all);
        byte[] packed = StartSheet.Pack(all), back = new byte[all.Length];
        RtlGetCompressionWorkSpaceSize(4, out uint one, out uint two);
        Assert.Equal(0, RtlDecompressBufferEx(4, back, all.Length, packed[4..], packed.Length - 4, out _, new byte[Math.Max(one, two)]));
        Assert.Equal(all, back);
    }

    [DllImport("ntdll.dll")] static extern int RtlGetCompressionWorkSpaceSize(ushort how, out uint one, out uint two);
    [DllImport("ntdll.dll")] static extern int RtlDecompressBufferEx(ushort how, byte[] to, int room, byte[] from, int size, out int got, byte[] work);
}
