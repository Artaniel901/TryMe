using TryMe;

namespace TryMe.Tests;

public class MacFeatures2Tests
{
    // ---- #6 Auto Appearance ------------------------------------------------

    [Theory]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    [InlineData(12, 30, false)]
    [InlineData(17, 59, false)]
    [InlineData(18, 0, true)]
    [InlineData(23, 45, true)]
    [InlineData(0, 15, true)]
    public void AutoAppearance_is_light_in_daytime_and_dark_at_night(int hour, int minute, bool expectedDark) =>
        Assert.Equal(expectedDark, AutoAppearance.IsDark(new TimeSpan(hour, minute, 0)));

    [Fact]
    public void AutoAppearance_next_switch_finds_exact_sunrise_or_sunset()
    {
        Assert.Equal(new DateTime(2026, 12, 26, 7, 0, 0), AutoAppearance.NextSwitch(new DateTime(2026, 12, 26, 5, 30, 0)));
        Assert.Equal(new DateTime(2026, 12, 26, 18, 0, 0), AutoAppearance.NextSwitch(new DateTime(2026, 12, 26, 12, 0, 0)));
        Assert.Equal(new DateTime(2026, 12, 27, 7, 0, 0), AutoAppearance.NextSwitch(new DateTime(2026, 12, 26, 20, 15, 0)));
    }

    // ---- #2 Window Tiling (macOS Sequoia) ----------------------------------

    [Fact]
    public void TileRect_splits_halves_quarters_fill_and_center_inside_work_area()
    {
        var work = new Box(0, 45, 2560, 1500);
        Box fill = WindowMotionPlan.TileRect(TileSlot.Fill, work, gap: 12);
        Assert.Equal(work, fill);

        Box left = WindowMotionPlan.TileRect(TileSlot.Left, work, gap: 12);
        Box right = WindowMotionPlan.TileRect(TileSlot.Right, work, gap: 12);
        Assert.True(left.Left >= work.Left && right.Right <= work.Right);
        Assert.Equal(12, right.Left - left.Right);
        Assert.Equal(left.Width, right.Width);

        Box tl = WindowMotionPlan.TileRect(TileSlot.TopLeft, work, gap: 12);
        Box br = WindowMotionPlan.TileRect(TileSlot.BottomRight, work, gap: 12);
        Assert.True(tl.Right < br.Left && tl.Bottom < br.Top);
        Assert.True(tl.Top >= work.Top && br.Bottom <= work.Bottom);

        Box center = WindowMotionPlan.TileRect(TileSlot.Center, work, gap: 12);
        Assert.True(center.Width < work.Width && center.Height < work.Height);
        Assert.InRange(Math.Abs((center.Left - work.Left) - (work.Right - center.Right)), 0, 1);
    }

    // ---- #3 Dock Scale Minimize / Restore ----------------------------------

    [Fact]
    public void ScaleFrame_interpolates_from_window_to_dock_icon_smoothly()
    {
        var win = new Box(200, 100, 1800, 1200);
        var icon = new Box(1200, 1480, 1272, 1552);

        Assert.Equal(win, WindowMotionPlan.ScaleFrame(win, icon, 0));
        Assert.Equal(icon, WindowMotionPlan.ScaleFrame(win, icon, 1));

        Box mid = WindowMotionPlan.ScaleFrame(win, icon, 0.5);
        Assert.InRange(mid.Width, icon.Width + 1, win.Width - 1);
        Assert.InRange(mid.Height, icon.Height + 1, win.Height - 1);
        Assert.InRange(mid.Left, win.Left + 1, icon.Left - 1);
        Assert.InRange(mid.Top, win.Top + 1, icon.Top - 1);
    }

    // ---- #1 Quick Look -----------------------------------------------------

    [Theory]
    [InlineData(@"C:\photo.png", PreviewKind.Image)]
    [InlineData(@"D:\shot.WEBP", PreviewKind.Image)]
    [InlineData(@"D:\app\Program.cs", PreviewKind.Text)]
    [InlineData(@"D:\notes.md", PreviewKind.Text)]
    [InlineData(@"D:\clip.mp4", PreviewKind.Media)]
    [InlineData(@"D:\song.mp3", PreviewKind.Media)]
    [InlineData(@"D:\release.zip", PreviewKind.Archive)]
    [InlineData(@"D:\paper.pdf", PreviewKind.Info)]
    [InlineData(@"D:\folder", PreviewKind.Info)]
    [InlineData("", PreviewKind.None)]
    public void QuickLook_classifies_file_extensions(string path, PreviewKind expected) =>
        Assert.Equal(expected, QuickLookPlan.Classify(path));

    [Fact]
    public void QuickLook_formats_sizes_and_truncates_large_text_safely()
    {
        Assert.Equal("512 B", QuickLookPlan.FormatSize(512));
        Assert.Equal("1.5 KB", QuickLookPlan.FormatSize(1536));
        Assert.Equal("2.5 MB", QuickLookPlan.FormatSize(2621440));
        Assert.Equal("1.5 GB", QuickLookPlan.FormatSize(1610612736L));

        string manyLines = string.Join("\n", Enumerable.Range(1, 500).Select(i => $"line {i}"));
        var (text, truncated) = QuickLookPlan.TruncateText(manyLines, maxChars: 16000, maxLines: 200);
        Assert.True(truncated);
        Assert.Equal(200, text.Split('\n').Length);

        var (shortText, shortTrunc) = QuickLookPlan.TruncateText("hello\nworld");
        Assert.False(shortTrunc);
        Assert.Equal("hello\nworld", shortText);
    }

    // ---- #5 Screenshot HUD -------------------------------------------------

    [Fact]
    public void ScreenshotPlan_normalizes_reversed_drag_rejects_tiny_and_formats_name()
    {
        Assert.Equal(new Box(100, 120, 500, 400), ScreenshotPlan.Normalize(500, 400, 100, 120));
        Assert.Null(ScreenshotPlan.Normalize(100, 100, 102, 103));
        Assert.Equal("Screenshot 2026-12-26 02-25-10.png", ScreenshotPlan.DefaultFileName(new DateTime(2026, 12, 26, 2, 25, 10)));

        var work = new Box(0, 45, 2560, 1480);
        Box thumb = ScreenshotPlan.ThumbnailBounds(work, 1.5);
        Assert.True(thumb.Right <= work.Right && thumb.Bottom <= work.Bottom);
        Assert.True(thumb.Left > work.Width / 2 && thumb.Top > work.Height / 2);
    }
}
