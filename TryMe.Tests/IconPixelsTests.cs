using TryMe;

namespace TryMe.Tests;

public class IconPixelsTests
{
    [Fact]
    public void Plain_alpha_edge_pixels_are_scaled_by_their_alpha()
    {
        // An opaque yellow pixel and a half-transparent yellow edge pixel, plain (not premultiplied).
        byte[] px = { 0, 200, 250, 255, 0, 200, 250, 128 };
        Assert.True(IconPixels.EnsurePremultiplied(px));
        Assert.Equal(new byte[] { 0, 200, 250, 255 }, px[..4]);      // opaque: unchanged
        Assert.Equal(new byte[] { 0, 100, 125, 128 }, px[4..]);      // edge: colour <= alpha now
    }

    [Fact]
    public void Already_premultiplied_icons_are_left_alone()
    {
        byte[] px = { 0, 100, 125, 128, 10, 10, 10, 10, 0, 0, 0, 0 };
        byte[] copy = (byte[])px.Clone();
        Assert.False(IconPixels.EnsurePremultiplied(px));
        Assert.Equal(copy, px);
    }

    [Fact]
    public void Fully_transparent_plain_pixels_become_clear()
    {
        byte[] px = { 255, 255, 255, 0 };
        Assert.True(IconPixels.EnsurePremultiplied(px));
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, px);
    }

    /// <summary>A canvas of clear pixels; "alpha" says how dense the one at (x, y) is.</summary>
    static byte[] Canvas(int size, Func<int, int, int> alpha)
    {
        byte[] px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++) px[(y * size + x) * 4 + 3] = (byte)alpha(x, y);
        return px;
    }

    static int Edge(int size, int x, int y) => Math.Min(Math.Min(x, y), Math.Min(size - 1 - x, size - 1 - y));

    [Theory] // what Windows hands out for an icon of 48 when more is asked for: densities measured on 22 December 2026
    [InlineData(72)]
    [InlineData(96)]
    [InlineData(112)]
    public void The_frame_that_Windows_draws_round_a_small_icon_goes(int size)
    {
        int from = (size - 48) / 2;
        bool Icon(int x, int y) => x >= from && y >= from && x < from + 48 && y < from + 48;
        byte[] framed = Canvas(size, (x, y) => Icon(x, y) ? 255 : Edge(size, x, y) switch { 0 => 48, 1 => 36, _ => 0 });
        Assert.True(IconPixels.DropFrame(framed, size, size));
        Assert.Equal(Canvas(size, (x, y) => Icon(x, y) ? 255 : 0), framed);
    }

    [Fact]
    public void Icons_without_such_a_frame_stay_as_they_are()
    {
        const int size = 96;
        byte[][] icons =
        [
            Canvas(size, (_, _) => 255),                                            // fills the canvas
            Canvas(size, (x, y) => Edge(size, x, y) == 0 ? 255 : 0),                // a drawn line along the edge
            Canvas(size, (x, y) => Edge(size, x, y) switch { 0 => 40, 1 => 70, _ => 255 }), // a soft edge with the icon right behind it
            Canvas(size, (x, y) => Edge(size, x, y) == 0 && x > 0 ? 40 : 0),        // not all the way round
            Canvas(size, (_, _) => 0),
            Canvas(size, (_, _) => 40),
        ];
        foreach (byte[] icon in icons)
        {
            byte[] before = (byte[])icon.Clone();
            Assert.False(IconPixels.DropFrame(icon, size, size));
            Assert.Equal(before, icon);
        }
    }
}
