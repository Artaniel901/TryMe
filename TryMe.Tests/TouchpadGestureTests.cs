using TryMe;

namespace TryMe.Tests;

public class TouchpadGestureTests
{
    static SwipeKind FeedSequence(TouchpadGesture g, params (long ms, int count, double x, double y)[] frames)
    {
        SwipeKind fired = SwipeKind.None;
        foreach (var (ms, count, x, y) in frames)
        {
            SwipeKind k = g.Update(count, x, y, ms);
            if (k != SwipeKind.None)
            {
                Assert.Equal(SwipeKind.None, fired); // must fire at most once per touch
                fired = k;
            }
        }
        return fired;
    }

    [Fact]
    public void Three_finger_swipe_left_fires_next_once_until_lift()
    {
        var g = new TouchpadGesture();
        SwipeKind got = FeedSequence(g,
            (0, 1, 0.50, 0.50),
            (8, 2, 0.50, 0.50),
            (16, 3, 0.50, 0.50),
            (32, 3, 0.46, 0.50),
            (48, 3, 0.40, 0.50), // dx = -0.10 after 32ms -> Next
            (64, 3, 0.30, 0.50), // continuing drag must not double-fire
            (80, 2, 0.28, 0.50),
            (96, 0, 0.00, 0.00));
        Assert.Equal(SwipeKind.Next, got);
    }

    [Fact]
    public void Three_finger_swipe_right_fires_prev()
    {
        var g = new TouchpadGesture();
        SwipeKind got = FeedSequence(g,
            (0, 3, 0.35, 0.50),
            (20, 3, 0.41, 0.50),
            (40, 3, 0.46, 0.51),
            (60, 0, 0.00, 0.00));
        Assert.Equal(SwipeKind.Prev, got);
    }

    [Fact]
    public void Three_finger_swipe_up_and_down()
    {
        var g = new TouchpadGesture();
        Assert.Equal(SwipeKind.Up, FeedSequence(g,
            (0, 3, 0.50, 0.60),
            (20, 3, 0.50, 0.52),
            (45, 3, 0.51, 0.44),
            (70, 0, 0.00, 0.00)));

        Assert.Equal(SwipeKind.Down, FeedSequence(g,
            (200, 3, 0.50, 0.40),
            (220, 3, 0.50, 0.48),
            (245, 3, 0.49, 0.56),
            (270, 0, 0.00, 0.00)));
    }

    [Fact]
    public void Four_finger_swipe_never_triggers_three_finger_gesture()
    {
        var g = new TouchpadGesture();
        SwipeKind got = FeedSequence(g,
            (0, 3, 0.50, 0.50),
            (16, 4, 0.48, 0.50), // 4th finger lands before 30ms settle
            (40, 4, 0.35, 0.50),
            (64, 4, 0.20, 0.50),
            (80, 3, 0.18, 0.50), // lifting 4 -> 3 must stay locked
            (115, 3, 0.05, 0.50),
            (130, 0, 0.00, 0.00));
        Assert.Equal(SwipeKind.None, got);
    }

    [Fact]
    public void Two_finger_scroll_with_accidental_third_finger_is_ignored()
    {
        var g = new TouchpadGesture();
        SwipeKind got = FeedSequence(g,
            (0, 2, 0.50, 0.50),
            (20, 2, 0.50, 0.56), // 2-finger scroll moved > 0.04
            (40, 3, 0.50, 0.56), // accidental 3rd finger brushes pad
            (80, 3, 0.35, 0.56),
            (100, 0, 0.00, 0.00));
        Assert.Equal(SwipeKind.None, got);
    }

    [Fact]
    public void Three_finger_tap_and_ambiguous_diagonal_do_not_fire()
    {
        var g = new TouchpadGesture();
        // Tap: small movement
        Assert.Equal(SwipeKind.None, FeedSequence(g,
            (0, 3, 0.50, 0.50),
            (40, 3, 0.52, 0.51),
            (60, 0, 0.00, 0.00)));

        // Ambiguous 45-degree drag: neither axis dominates by 1.4x
        Assert.Equal(SwipeKind.None, FeedSequence(g,
            (300, 3, 0.50, 0.50),
            (340, 3, 0.59, 0.59),
            (370, 0, 0.00, 0.00)));
    }

    [Fact]
    public void Idle_gap_resets_stuck_touch_without_zero_packet()
    {
        var g = new TouchpadGesture();
        Assert.Equal(SwipeKind.Next, FeedSequence(g,
            (0, 3, 0.50, 0.50),
            (40, 3, 0.39, 0.50)));
        // No 0-contact packet arrived, then 300ms later a fresh swipe begins
        Assert.Equal(SwipeKind.Prev, FeedSequence(g,
            (350, 3, 0.40, 0.50),
            (390, 3, 0.52, 0.50)));
    }

    [Fact]
    public void Four_and_five_finger_pinch_in_fires_launchpad_once()
    {
        var g = new TouchpadGesture();
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.24, 0));
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.19, 30));
        Assert.Equal(SwipeKind.Pinch, g.Update(4, 0.51, 0.50, 0.15, 60));
        Assert.Equal(SwipeKind.None, g.Update(4, 0.51, 0.50, 0.10, 80)); // no double fire
        Assert.Equal(SwipeKind.None, g.Update(0, 0, 0, 0, 100));

        // 5-finger thumb+fingers pinch like MacBook
        Assert.Equal(SwipeKind.None, g.Update(5, 0.50, 0.50, 0.26, 200));
        Assert.Equal(SwipeKind.Pinch, g.Update(5, 0.49, 0.51, 0.16, 260));
    }

    [Fact]
    public void Four_finger_spread_out_fires_show_desktop()
    {
        var g = new TouchpadGesture();
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.12, 0));
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.14, 25));
        Assert.Equal(SwipeKind.Spread, g.Update(4, 0.50, 0.50, 0.18, 55));
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.22, 80));
    }

    [Fact]
    public void Four_finger_horizontal_swipe_does_not_trigger_pinch_or_spread()
    {
        var g = new TouchpadGesture();
        Assert.Equal(SwipeKind.None, g.Update(4, 0.60, 0.50, 0.20, 0));
        Assert.Equal(SwipeKind.None, g.Update(4, 0.50, 0.50, 0.13, 60)); // centroid shifted 0.10 -> desktop swipe, not pinch
        Assert.Equal(SwipeKind.None, g.Update(0, 0, 0, 0, 90));
    }
}
