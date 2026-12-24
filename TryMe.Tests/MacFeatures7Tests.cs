using System.Globalization;
using TryMe;

namespace TryMe.Tests;

public class UnitConvertTests
{
    [Theory]
    [InlineData("10 km ke mil", "6,21 mil")]
    [InlineData("10km to mi", "6,21 mil")]
    [InlineData("1,5 kg ke lb", "3,31 lb")]
    [InlineData("30 c ke f", "86 °F")]
    [InlineData("98,6 °F ke °C", "37 °C")]
    [InlineData("0 c ke k", "273,15 K")]
    [InlineData("6 kaki ke cm", "182,88 cm")]
    [InlineData("2 GB ke MB", "2.048 MB")]
    [InlineData("100 km/h ke mph", "62,14 mph")]
    [InlineData("1 gal ke l", "3,79 l")]
    [InlineData("12 inci dalam cm", "30,48 cm")]
    public void Converts_between_units_of_the_same_kind(string query, string expected)
    {
        Assert.True(UnitConvert.TryConvert(query, Indonesian, out string result));
        Assert.Equal(expected, result);
    }

    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US"), Indonesian = CultureInfo.GetCultureInfo("id-ID");

    [Theory]
    [InlineData("10 km to mi", "6.21 mi")]
    [InlineData("2 GB to MB", "2,048 MB")]
    [InlineData("30.48 cm to inch", "12 in")]
    [InlineData("1 m to feet", "3.28 ft")]
    public void Answers_in_English(string query, string expected)
    {
        Assert.True(UnitConvert.TryConvert(query, English, out string result));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("10 km ke kg")]      // different kinds
    [InlineData("km ke mil")]        // no number
    [InlineData("10 parsec ke km")]  // unknown unit
    [InlineData("2+3")]
    [InlineData("chrome")]
    [InlineData("")]
    public void Refuses_what_is_not_a_conversion(string query) => Assert.False(UnitConvert.TryConvert(query, English, out _));
}

public class MonthGridTests
{
    [Fact]
    public void November_2026_starting_Monday_has_six_rows_and_marks_the_month()
    {
        List<MonthCell> cells = MonthGrid.Build(2026, 11, DayOfWeek.Monday);
        Assert.Equal(42, cells.Count);
        // 1 November 2026 is a Sunday: six days of October come first.
        Assert.Equal(new DateOnly(2026, 10, 26), cells[0].Date);
        Assert.False(cells[0].InMonth);
        Assert.Equal(new DateOnly(2026, 11, 1), cells[6].Date);
        Assert.True(cells[6].InMonth);
        Assert.Equal(30, cells.Count(c => c.InMonth));
        Assert.Equal(new DateOnly(2026, 12, 6), cells[41].Date);
    }

    [Fact]
    public void Week_can_start_on_Sunday() =>
        Assert.Equal(new DateOnly(2026, 11, 1), MonthGrid.Build(2026, 11, DayOfWeek.Sunday)[0].Date);

    [Fact]
    public void Moving_a_month_crosses_the_year() =>
        Assert.Equal((2027, 1), MonthGrid.Shift(2026, 12, 1));
}

public class BounceTests
{
    [Fact]
    public void A_hop_starts_and_ends_on_the_Dock_and_peaks_halfway()
    {
        Assert.Equal(0, DockMath.BounceLift(0, 0.6), 6);
        Assert.Equal(1, DockMath.BounceLift(0.3, 0.6), 6);
        Assert.Equal(0, DockMath.BounceLift(0.6, 0.6), 6);
        Assert.InRange(DockMath.BounceLift(0.9, 0.6), 0.99, 1.0); // the second hop peaks too
    }

    [Fact]
    public void A_stop_waits_for_the_icon_to_land() =>
        Assert.Equal(1.2, DockMath.BounceEnd(0.75, 0.6), 6);

    [Fact]
    public void A_stop_exactly_on_landing_ends_there() =>
        Assert.Equal(0.6, DockMath.BounceEnd(0.6, 0.6), 6);
}
