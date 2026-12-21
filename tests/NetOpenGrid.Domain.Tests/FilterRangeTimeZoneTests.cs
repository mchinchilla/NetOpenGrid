using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Domain.Tests;

/// <summary>
/// A date-only end of a range on a date-and-time column, read in the grid's time zone: the day starts at
/// that zone's midnight, not at UTC's. Values are compared as UTC instants.
/// </summary>
public class FilterRangeTimeZoneTests
{
    private static readonly TimeZoneInfo Tegucigalpa = TimeZoneInfo.CreateCustomTimeZone("UTC-06", TimeSpan.FromHours(-6), "UTC-06", "UTC-06");

    [Fact]
    public void A_Date_Only_Lower_End_Is_The_Zones_Midnight()
    {
        var lower = FilterRange.LowerBound(new DateTime(2027, 3, 1), "2027-03-01", Tegucigalpa);

        Assert.Equal(new DateTime(2027, 3, 1, 6, 0, 0, DateTimeKind.Utc), lower);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)lower).Kind);
    }

    [Fact]
    public void A_Date_Only_Upper_End_Is_The_Next_Midnight_Of_The_Zone_Exclusive()
    {
        var upper = FilterRange.UpperBound(new DateTime(2027, 3, 31), "2027-03-31", Tegucigalpa, out var exclusive);

        Assert.True(exclusive);
        Assert.Equal(new DateTime(2027, 4, 1, 6, 0, 0, DateTimeKind.Utc), upper);
    }

    [Fact]
    public void A_DateTimeOffset_Value_Gets_The_Same_Instants()
    {
        var lower = FilterRange.LowerBound(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), "2027-03-01", Tegucigalpa);
        var upper = FilterRange.UpperBound(new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero), "2027-03-01", Tegucigalpa, out var exclusive);

        Assert.Equal(new DateTimeOffset(2027, 3, 1, 6, 0, 0, TimeSpan.Zero), lower);
        Assert.Equal(new DateTimeOffset(2027, 3, 2, 6, 0, 0, TimeSpan.Zero), upper);
        Assert.True(exclusive);
    }

    [Fact]
    public void An_End_With_A_Time_Is_Left_As_Parsed()
    {
        var parsed = new DateTime(2027, 3, 1, 10, 30, 0, DateTimeKind.Utc);

        Assert.Equal(parsed, FilterRange.LowerBound(parsed, "2027-03-01T10:30:00Z", Tegucigalpa));
        Assert.Equal(parsed, FilterRange.UpperBound(parsed, "2027-03-01T10:30:00Z", Tegucigalpa, out var exclusive));
        Assert.False(exclusive);
    }

    [Fact]
    public void Without_A_Zone_Nothing_Changes()
    {
        var parsed = new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal(parsed, FilterRange.LowerBound(parsed, "2027-03-01", null));
        Assert.Equal(parsed.AddDays(1), FilterRange.UpperBound(parsed, "2027-03-01", null, out var exclusive));
        Assert.True(exclusive);
    }

    [Fact]
    public void Other_Types_Are_Left_Alone()
    {
        Assert.Equal(new DateOnly(2027, 3, 1), FilterRange.LowerBound(new DateOnly(2027, 3, 1), "2027-03-01", Tegucigalpa));
        Assert.Equal(5m, FilterRange.UpperBound(5m, "5", Tegucigalpa, out var exclusive));
        Assert.False(exclusive);
    }

    [Fact]
    public void A_Day_Whose_Midnight_Does_Not_Exist_Starts_At_Its_First_Valid_Time()
    {
        // Chile moves its clocks at 24:00: on 6 Sep 2026 the day starts at 01:00 -03 (04:00 UTC).
        var santiago = TimeZoneInfo.FindSystemTimeZoneById("America/Santiago");

        var lower = FilterRange.LowerBound(new DateTime(2026, 9, 6), "2026-09-06", santiago);
        var upper = FilterRange.UpperBound(new DateTime(2026, 9, 5), "2026-09-05", santiago, out _);

        Assert.Equal(new DateTime(2026, 9, 6, 4, 0, 0, DateTimeKind.Utc), lower);
        Assert.Equal(lower, upper);
    }

    [Fact]
    public void A_Day_Whose_Midnight_Happens_Twice_Starts_At_The_First_One()
    {
        // The Azores go back at 01:00 on 25 Oct 2026: midnight is 00:00 UTC (as +00) and again 01:00 UTC (as -01).
        var azores = TimeZoneInfo.FindSystemTimeZoneById("Atlantic/Azores");

        var lower = FilterRange.LowerBound(new DateTime(2026, 10, 25), "2026-10-25", azores);

        Assert.Equal(new DateTime(2026, 10, 25, 0, 0, 0, DateTimeKind.Utc), lower);
    }
}
