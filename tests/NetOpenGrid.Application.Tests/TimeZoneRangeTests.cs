using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Application.Tests;

/// <summary><c>WithTimeZone</c>: the days of a date range on a date-and-time column start at that zone's midnight.</summary>
public class TimeZoneRangeTests
{
    public sealed record Sale(int Id, DateTime At);

    private static readonly TimeZoneInfo Tegucigalpa = TimeZoneInfo.CreateCustomTimeZone("UTC-06", TimeSpan.FromHours(-6), "UTC-06", "UTC-06");

    // UTC instants: the first two are 28 Feb in UTC-06, the last one is 2 Mar there.
    private static readonly Sale[] Sales =
    [
        new(1, new DateTime(2027, 3, 1, 0, 30, 0, DateTimeKind.Utc)),
        new(2, new DateTime(2027, 3, 1, 5, 59, 0, DateTimeKind.Utc)),
        new(3, new DateTime(2027, 3, 1, 6, 0, 0, DateTimeKind.Utc)),
        new(4, new DateTime(2027, 3, 2, 5, 59, 0, DateTimeKind.Utc)),
        new(5, new DateTime(2027, 3, 2, 6, 0, 0, DateTimeKind.Utc)),
    ];

    private static GridOptionsBuilder<Sale> Builder() => new GridOptionsBuilder<Sale>()
        .WithId("sales")
        .AddColumn("id", s => s.Id, c => c.Filterable(false))
        .AddColumn("at", s => s.At, c => c.WithRangeFilter());

    private static async Task<int[]> IdsAsync(GridOptionsBuilder<Sale> builder, string range)
    {
        var source = new InMemoryGridDataSource<Sale>(builder.Build(), Sales);
        var page = await source.LoadAsync(new GridQuery(new PageRequest(1, 50), [], [new FilterDescriptor("at", FilterOperator.Between, range)], null));
        return page.Items.Select(static s => s.Id).Order().ToArray();
    }

    [Fact]
    public void The_Option_Keeps_The_Zone()
    {
        Assert.Same(Tegucigalpa, Builder().WithTimeZone(Tegucigalpa).Build().TimeZone);
        Assert.Null(Builder().Build().TimeZone);
    }

    [Fact]
    public async Task A_Day_Of_The_Zone_Is_Its_Midnight_To_Its_Next_Midnight()
    {
        Assert.Equal(new[] { 3, 4 }, await IdsAsync(Builder().WithTimeZone(Tegucigalpa), "2027-03-01..2027-03-01"));
        Assert.Equal(new[] { 3, 4, 5 }, await IdsAsync(Builder().WithTimeZone(Tegucigalpa), "2027-03-01.."));
        Assert.Equal(new[] { 1, 2 }, await IdsAsync(Builder().WithTimeZone(Tegucigalpa), "..2027-02-28"));
    }

    [Fact]
    public async Task Without_A_Zone_The_Days_Are_Utc_As_Before()
    {
        Assert.Equal(new[] { 1, 2, 3 }, await IdsAsync(Builder(), "2027-03-01..2027-03-01"));
    }
}
