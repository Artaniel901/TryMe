using TryMe;

public class DockMathTests
{
    const double Pitch = 57, Reach = 2.5 * Pitch, Gain = 0.6;

    static double[] Edges(int cells) => Enumerable.Range(0, cells + 1).Select(i => 3 + i * Pitch).ToArray();

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.6)]
    [InlineData(1.2)]
    public void Icons_never_overlap_or_swap_wherever_the_cursor_is(double gain)
    {
        double[] edges = Edges(14);
        for (double cursor = 0; cursor <= edges[^1]; cursor += 0.5)
        {
            double previous = double.NegativeInfinity;
            for (int i = 0; i < edges.Length; i++)
            {
                double x = DockMath.Map(edges[i], cursor, gain, Reach);
                if (i > 0) Assert.True(x - previous >= Pitch - 1e-9, $"cell {i - 1} shrank at cursor {cursor}");
                previous = x;
            }
        }
    }

    [Fact]
    public void The_point_under_the_cursor_stays_under_the_cursor()
    {
        for (double cursor = 0; cursor < 800; cursor += 7.3) Assert.Equal(cursor, DockMath.Map(cursor, cursor, Gain, Reach), 9);
    }

    [Fact]
    public void Peak_scale_is_under_the_cursor_and_fades_to_one_at_the_reach()
    {
        Assert.Equal(1 + Gain, DockMath.Scale(0, Gain, Reach), 9);
        Assert.Equal(1, DockMath.Scale(Reach, Gain, Reach), 9);
        Assert.Equal(1, DockMath.Scale(-Reach * 3, Gain, Reach), 9);
        for (double d = 0; d < Reach; d += 1) Assert.True(DockMath.Scale(d, Gain, Reach) >= DockMath.Scale(d + 1, Gain, Reach));
    }

    [Fact]
    public void Far_icons_are_only_pushed_aside_by_a_fixed_amount()
    {
        double far = DockMath.Displace(Reach * 2, Gain, Reach);
        Assert.Equal(Gain * Reach / 2, far, 9);
        Assert.Equal(far, DockMath.Displace(Reach * 5, Gain, Reach), 9);
        Assert.Equal(-far, DockMath.Displace(-Reach * 5, Gain, Reach), 9);
    }

    [Fact]
    public void A_slow_cursor_moves_every_icon_smoothly()
    {
        // Moving the cursor by a tenth of a unit must never move any edge by more than gain times that.
        double[] edges = Edges(14);
        for (double cursor = 0; cursor + 0.1 <= edges[^1]; cursor += 0.1)
            foreach (double edge in edges)
            {
                double step = Math.Abs(DockMath.Map(edge, cursor + 0.1, Gain, Reach) - DockMath.Map(edge, cursor, Gain, Reach));
                Assert.True(step <= Gain * 0.1 + 1e-9, $"jump of {step} at cursor {cursor}");
            }
    }

    [Fact]
    public void Cell_lookup_follows_the_magnified_edges()
    {
        double[] edges = Edges(6);
        double cursor = edges[3] + Pitch / 2;
        double[] mapped = edges.Select(e => DockMath.Map(e, cursor, Gain, Reach)).ToArray();
        Assert.Equal(3, DockMath.CellAt(mapped, cursor));
        Assert.Equal(-1, DockMath.CellAt(mapped, mapped[0] - 1));
        Assert.Equal(-1, DockMath.CellAt(mapped, mapped[^1] + 1));
    }

    [Fact]
    public void Easing_arrives_and_stops()
    {
        double value = 0;
        for (int i = 0; i < 200; i++) value = DockMath.Ease(value, 1, 1 / 60.0, 0.045);
        Assert.Equal(1, value);
        Assert.InRange(DockMath.Ease(0, 1, 1 / 60.0, 0.045), 0.2, 0.5);
    }
}

public class RamFormatTests
{
    const ulong GiB = 1024UL * 1024 * 1024;

    [Fact]
    public void Used_is_total_minus_available()
    {
        var r = new RamReading(16 * GiB, 6 * GiB);
        Assert.Equal(10 * GiB, r.Used);
        Assert.Equal(63, r.Percent); // 62.5 rounds to 63
        Assert.Equal("RAM 63%", RamFormat.Percent(r));
        Assert.Equal("10.0 / 16.0 GB", RamFormat.UsedOfTotal(r));
    }

    [Fact]
    public void Indicator_follows_the_chosen_display()
    {
        var r = new RamReading((ulong)(15.8 * GiB), (ulong)(6.0 * GiB));
        Assert.Equal("RAM 62%", RamFormat.Indicator(r, RamDisplay.Percent));
        Assert.Equal("9.8 / 15.8 GB", RamFormat.Indicator(r, RamDisplay.Gb));
    }

    [Fact]
    public void Odd_readings_do_not_break_the_text()
    {
        Assert.Equal("RAM 0%", RamFormat.Percent(new RamReading(0, 0)));
        Assert.Equal(0UL, new RamReading(4 * GiB, 5 * GiB).Used);
        Assert.Equal("512.0 MB", RamFormat.Mb(512UL * 1024 * 1024));
        Assert.Equal("1.5 GB", RamFormat.Gb(3 * GiB / 2));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(128)]
    public void Widest_text_is_at_least_as_long_as_any_reading(int totalGb)
    {
        ulong total = (ulong)totalGb * GiB;
        string widest = RamFormat.WidestIndicator(total, RamDisplay.Gb);
        for (int tenth = 0; tenth <= 10; tenth++)
        {
            var r = new RamReading(total, total / 10 * (ulong)tenth);
            Assert.True(RamFormat.UsedOfTotal(r).Length <= widest.Length);
        }
        Assert.Equal("RAM 100%", RamFormat.WidestIndicator(total, RamDisplay.Percent));
    }
}

public class TaskbarAutoHideTests
{
    [Fact]
    public void Enabling_saves_the_old_state_and_restoring_puts_it_back()
    {
        int state = 2; // always-on-top, no auto-hide
        var taskbar = new TaskbarAutoHide(() => state, s => state = s, null);
        taskbar.Enable();
        Assert.Equal(3, state);
        Assert.Equal(2, taskbar.Previous);
        taskbar.Restore();
        Assert.Equal(2, state);
        Assert.Null(taskbar.Previous);
    }

    [Fact]
    public void The_first_saved_state_is_never_overwritten()
    {
        int state = 0;
        var taskbar = new TaskbarAutoHide(() => state, s => state = s, null);
        taskbar.Enable();
        taskbar.Enable(); // would read "auto-hide on" if it looked again
        taskbar.Restore();
        Assert.Equal(0, state);
    }

    [Fact]
    public void A_state_saved_before_a_crash_is_still_restored()
    {
        int state = 1; // our own change, left behind by a crash
        var taskbar = new TaskbarAutoHide(() => state, s => state = s, savedPrevious: 0);
        taskbar.Enable();
        Assert.Equal(0, taskbar.Previous);
        taskbar.Restore();
        Assert.Equal(0, state);
    }

    [Fact]
    public void Restoring_without_a_change_touches_nothing()
    {
        int writes = 0;
        var taskbar = new TaskbarAutoHide(() => 0, _ => writes++, null);
        taskbar.Restore();
        Assert.Equal(0, writes);
    }

    [Fact]
    public void Without_a_taskbar_the_old_state_waits_for_the_next_one()
    {
        int state = 1;
        nint window = 0; // Explorer is gone
        var taskbar = new TaskbarAutoHide(() => state, s => state = s, savedPrevious: 0, () => window);
        taskbar.Restore();
        Assert.Equal((1, 0), (state, taskbar.Previous));
        window = 5;
        taskbar.Restore();
        Assert.Equal((0, null), (state, taskbar.Previous));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)] // the one of a new Explorer
    public void A_taskbar_that_goes_before_it_answers_has_not_heard_it(int next)
    {
        nint window = 5;
        var taskbar = new TaskbarAutoHide(() => 1, _ => window = next, savedPrevious: 0, () => window);
        taskbar.Restore();
        Assert.Equal(0, taskbar.Previous);
    }

    [Fact]
    public void A_taskbar_that_already_hid_itself_stays_that_way_after_restore()
    {
        int state = 1; // the user's own choice
        var taskbar = new TaskbarAutoHide(() => state, s => state = s, null);
        taskbar.Enable();
        taskbar.Restore();
        Assert.Equal(1, state);
    }
}
