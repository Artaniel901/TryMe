using TryMe;

namespace TryMe.Tests;

public class SpaceSlideTests
{
    static byte[] Id(byte n) => Enumerable.Repeat(n, 16).ToArray();
    static readonly byte[] Three = [.. Id(1), .. Id(2), .. Id(3)];
    static readonly byte[] Two = [.. Id(1), .. Id(2)];

    // ---- Locate ------------------------------------------------------------

    [Fact]
    public void Locate_finds_each_desktop_index()
    {
        Assert.Equal((0, 3), SpaceSlidePlan.Locate(Id(1), Three));
        Assert.Equal((1, 3), SpaceSlidePlan.Locate(Id(2), Three));
        Assert.Equal((2, 3), SpaceSlidePlan.Locate(Id(3), Three));
    }

    [Fact]
    public void Locate_handles_single_or_missing_values()
    {
        Assert.Equal((-1, 0), SpaceSlidePlan.Locate(null, null));
        Assert.Equal((-1, 2), SpaceSlidePlan.Locate(null, Two));
        Assert.Equal((-1, 2), SpaceSlidePlan.Locate(Id(9), Two));
        Assert.Equal((-1, 2), SpaceSlidePlan.Locate([1, 2, 3], Two));
    }

    [Fact]
    public void Locate_ignores_trailing_incomplete_bytes()
    {
        byte[] ragged = [.. Two, 0xAA, 0xBB, 0xCC];
        Assert.Equal((1, 2), SpaceSlidePlan.Locate(Id(2), ragged));
    }

    // ---- Choose ------------------------------------------------------------

    [Fact]
    public void Choose_slides_when_neighbour_exists()
    {
        Assert.Equal(SpaceMove.Slide, SpaceSlidePlan.Choose(0, 2, +1));
        Assert.Equal(SpaceMove.Slide, SpaceSlidePlan.Choose(1, 2, -1));
        Assert.Equal(SpaceMove.Slide, SpaceSlidePlan.Choose(1, 3, +1));
        Assert.Equal(SpaceMove.Slide, SpaceSlidePlan.Choose(1, 3, -1));
    }

    [Fact]
    public void Choose_bounces_at_edges_with_multiple_desktops()
    {
        Assert.Equal(SpaceMove.Bounce, SpaceSlidePlan.Choose(0, 2, -1));
        Assert.Equal(SpaceMove.Bounce, SpaceSlidePlan.Choose(1, 2, +1));
        Assert.Equal(SpaceMove.Bounce, SpaceSlidePlan.Choose(2, 3, +1));
    }

    [Fact]
    public void Choose_does_nothing_on_single_desktop_or_invalid_state()
    {
        Assert.Equal(SpaceMove.None, SpaceSlidePlan.Choose(0, 1, +1));
        Assert.Equal(SpaceMove.None, SpaceSlidePlan.Choose(0, 1, -1));
        Assert.Equal(SpaceMove.None, SpaceSlidePlan.Choose(-1, 0, +1));
        Assert.Equal(SpaceMove.None, SpaceSlidePlan.Choose(-1, 2, +1));
        Assert.Equal(SpaceMove.None, SpaceSlidePlan.Choose(0, 2, 0));
    }

    // ---- EaseOut & Gap -----------------------------------------------------

    [Fact]
    public void EaseOut_clamps_endpoints_and_decelerates_monotonically()
    {
        Assert.Equal(0, SpaceSlidePlan.EaseOut(-0.5));
        Assert.Equal(0, SpaceSlidePlan.EaseOut(0));
        Assert.Equal(1, SpaceSlidePlan.EaseOut(1));
        Assert.Equal(1, SpaceSlidePlan.EaseOut(1.5));

        double prev = 0;
        for (int i = 1; i <= 20; i++)
        {
            double cur = SpaceSlidePlan.EaseOut(i / 20.0);
            Assert.True(cur > prev, $"EaseOut must increase at step {i}");
            prev = cur;
        }
        double mid = SpaceSlidePlan.EaseOut(0.5);
        Assert.InRange(mid, 0.75, 0.96);
    }

    [Fact]
    public void Gap_scales_with_dpi_and_clamps_bounds()
    {
        Assert.Equal(28, SpaceSlidePlan.Gap(1.0));
        Assert.Equal(42, SpaceSlidePlan.Gap(1.5));
        Assert.Equal(28, SpaceSlidePlan.Gap(0.0));
    }

    // ---- SlidePositions ----------------------------------------------------

    [Fact]
    public void SlidePositions_right_starts_ends_and_keeps_constant_gap()
    {
        const int w = 2560, gap = 42;
        Assert.Equal((0, w + gap), SpaceSlidePlan.SlidePositions(w, gap, +1, 0));
        Assert.Equal((-(w + gap), 0), SpaceSlidePlan.SlidePositions(w, gap, +1, 1));

        var (oldX, newX) = SpaceSlidePlan.SlidePositions(w, gap, +1, 0.5);
        Assert.True(oldX < 0 && newX > 0);
        Assert.Equal(gap, newX - (oldX + w), precision: 6);
    }

    [Fact]
    public void SlidePositions_left_starts_ends_and_keeps_constant_gap()
    {
        const int w = 2560, gap = 42;
        Assert.Equal((0, -(w + gap)), SpaceSlidePlan.SlidePositions(w, gap, -1, 0));
        Assert.Equal((w + gap, 0), SpaceSlidePlan.SlidePositions(w, gap, -1, 1));

        var (oldX, newX) = SpaceSlidePlan.SlidePositions(w, gap, -1, 0.5);
        Assert.True(oldX > 0 && newX < 0);
        Assert.Equal(gap, oldX - (newX + w), precision: 6);
    }

    [Fact]
    public void SlidePositions_returns_zero_for_invalid_inputs()
    {
        Assert.Equal((0, 0), SpaceSlidePlan.SlidePositions(2560, 42, 0, 0.5));
        Assert.Equal((0, 0), SpaceSlidePlan.SlidePositions(0, 42, +1, 0.5));
    }

    // ---- BounceOffset ------------------------------------------------------

    [Fact]
    public void BounceOffset_nudges_against_edge_and_returns_to_zero()
    {
        Assert.Equal(0, SpaceSlidePlan.BounceOffset(2560, +1, 0));
        Assert.Equal(0, SpaceSlidePlan.BounceOffset(2560, +1, 1));
        Assert.Equal(0, SpaceSlidePlan.BounceOffset(2560, 0, 0.4));

        double rightPeak = SpaceSlidePlan.BounceOffset(2560, +1, 0.38);
        double leftPeak = SpaceSlidePlan.BounceOffset(2560, -1, 0.38);
        Assert.InRange(rightPeak, -115, -20);
        Assert.Equal(-rightPeak, leftPeak, precision: 6);
    }

    // ---- StageBounds -------------------------------------------------------

    [Fact]
    public void StageBounds_leaves_menu_bar_pinned_when_visible()
    {
        Assert.Equal((0, 45, 2560, 1555), SpaceSlidePlan.StageBounds(0, 0, 2560, 1600, 45, barVisible: true));
        Assert.Equal((0, 0, 2560, 1600), SpaceSlidePlan.StageBounds(0, 0, 2560, 1600, 45, barVisible: false));
        Assert.Equal((100, 145, 1920, 1035), SpaceSlidePlan.StageBounds(100, 100, 1920, 1080, 145, barVisible: true));
        Assert.Equal((0, 0, 2560, 1600), SpaceSlidePlan.StageBounds(0, 0, 2560, 1600, -10, barVisible: true));
    }

    // ---- ChooseApp ---------------------------------------------------------

    [Fact]
    public void ChooseApp_slides_to_neighbour_and_bounces_at_edges()
    {
        IntPtr a = new(10), b = new(20), c = new(30);
        IntPtr[] strip = [a, b, c];

        Assert.Equal((SpaceMove.Slide, b), SpaceSlidePlan.ChooseApp(strip, a, +1));
        Assert.Equal((SpaceMove.Slide, c), SpaceSlidePlan.ChooseApp(strip, b, +1));
        Assert.Equal((SpaceMove.Slide, a), SpaceSlidePlan.ChooseApp(strip, b, -1));
        Assert.Equal((SpaceMove.Bounce, IntPtr.Zero), SpaceSlidePlan.ChooseApp(strip, a, -1));
        Assert.Equal((SpaceMove.Bounce, IntPtr.Zero), SpaceSlidePlan.ChooseApp(strip, c, +1));
    }

    [Fact]
    public void ChooseApp_handles_single_empty_and_desktop_focus()
    {
        IntPtr a = new(10), b = new(20);
        Assert.Equal((SpaceMove.None, IntPtr.Zero), SpaceSlidePlan.ChooseApp([], IntPtr.Zero, +1));
        Assert.Equal((SpaceMove.None, IntPtr.Zero), SpaceSlidePlan.ChooseApp([a, b], a, 0));
        Assert.Equal((SpaceMove.Bounce, IntPtr.Zero), SpaceSlidePlan.ChooseApp([a], a, +1));
        Assert.Equal((SpaceMove.Bounce, IntPtr.Zero), SpaceSlidePlan.ChooseApp([a], a, -1));
        // From Desktop (active not in strip): slide straight into the first or last open app.
        Assert.Equal((SpaceMove.Slide, a), SpaceSlidePlan.ChooseApp([a, b], IntPtr.Zero, +1));
        Assert.Equal((SpaceMove.Slide, b), SpaceSlidePlan.ChooseApp([a, b], IntPtr.Zero, -1));
    }
}
