using TryMe;

namespace TryMe.Tests;

public class DockPressTests
{
    sealed class Icon { }

    [Fact]
    public void Window_moving_under_a_still_cursor_is_not_a_drag()
    {
        // The Dock grows when an app opens; the cursor stays on the same screen spot.
        var press = new DockPress<Icon>();
        press.Down(new Icon(), 500, 1400);
        Assert.False(press.Move(500, 1400, canDrag: true));
        Assert.False(press.Move(503, 1398, canDrag: true));
        var (item, dragged) = press.Up();
        Assert.NotNull(item);
        Assert.False(dragged);
    }

    [Fact]
    public void Moving_further_than_six_units_starts_a_drag_that_stays_on()
    {
        var press = new DockPress<Icon>();
        press.Down(new Icon(), 500, 1400);
        Assert.True(press.Move(507, 1400, canDrag: true));
        Assert.True(press.Move(500, 1400, canDrag: true)); // back near the start: still dragging
        Assert.True(press.Up().Dragged);
        Assert.Null(press.Item);
        Assert.False(press.Dragging);
    }

    [Fact]
    public void Trash_never_drags()
    {
        var press = new DockPress<Icon>();
        press.Down(new Icon(), 0, 0);
        Assert.False(press.Move(100, 0, canDrag: false));
        Assert.False(press.Dragging);
    }

    [Fact]
    public void Lost_release_ends_the_press_after_the_grace_time()
    {
        var press = new DockPress<Icon>();
        press.Down(new Icon(), 0, 0);
        press.Move(50, 0, canDrag: true);
        Assert.False(press.Stale(buttonDown: false, 0.2));
        Assert.True(press.Stale(buttonDown: false, 0.15)); // 0.35 s with the button up
    }

    [Fact]
    public void Queued_release_within_the_grace_time_is_kept()
    {
        var press = new DockPress<Icon>();
        press.Down(new Icon(), 0, 0);
        Assert.False(press.Stale(buttonDown: false, 0.25));
        Assert.False(press.Stale(buttonDown: true, 0.1)); // button seen down again: timer resets
        Assert.False(press.Stale(buttonDown: false, 0.25));
        Assert.NotNull(press.Up().Item);
    }

    [Fact]
    public void No_press_is_never_stale_and_move_without_press_does_nothing()
    {
        var press = new DockPress<Icon>();
        Assert.False(press.Stale(false, 5));
        Assert.False(press.Move(100, 100, true));
        Assert.Equal((null, false), press.Up());
    }
}

public class WindowFitTests
{
    const long Caption = 0xC00000, Frame = 0x40000, Popup = 0x80000000, Normal = Caption | Frame;
    static readonly Box Work = new(0, 24, 2560, 1360);

    [Fact]
    public void Ordinary_app_window_is_eligible()
    {
        Assert.True(WindowFit.Eligible(Normal, "Chrome_WidgetWin_1"));
        Assert.True(WindowFit.Eligible(Normal | 0x1000000 /* WS_MAXIMIZE */, "CabinetWClass"));
    }

    [Theory]
    [InlineData(Popup, "Chrome_WidgetWin_1")]        // borderless fullscreen game or player
    [InlineData(Caption, "#32770")]                   // fixed-size dialog
    [InlineData(Normal, "UnityWndClass")]             // windowed game
    [InlineData(Normal, "UnrealWindow")]
    public void Games_fullscreen_and_dialogs_are_left_alone(long style, string cls) =>
        Assert.False(WindowFit.Eligible(style, cls));

    [Fact]
    public void Window_filling_the_work_area_is_centred_at_three_quarters()
    {
        var b = WindowFit.Resize(new Box(-8, 16, 2568, 1368), Work)!.Value;
        Assert.Equal((int)Math.Round(2560 * WindowFit.WidthShare), b.Width);
        Assert.Equal((int)Math.Round(1336 * WindowFit.HeightShare), b.Height);
        Assert.Equal(Work.Left + (Work.Width - b.Width) / 2, b.Left);
        Assert.Equal(Work.Top + (Work.Height - b.Height) / 2, b.Top);
    }

    [Theory]
    [InlineData("Chrome_WidgetWin_1", true)]
    [InlineData("CabinetWClass", false)] // a full File Explorer window that has been open for a moment was made so by hand
    public void Only_some_apps_fill_the_screen_a_moment_later(string cls, bool may) =>
        Assert.Equal(may, WindowFit.GrowsLater(cls));

    [Fact]
    public void Window_with_its_own_size_is_kept() =>
        Assert.Null(WindowFit.Resize(new Box(200, 200, 1400, 1000), Work));

    [Fact]
    public void Wide_but_short_window_is_kept() =>
        Assert.Null(WindowFit.Resize(new Box(0, 24, 2560, 600), Work));
}
