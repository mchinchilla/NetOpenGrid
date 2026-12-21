using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

/// <summary>
/// What a call explorer asks of the EF Core source besides paging: ranges, text matching, value
/// lists that stay small, an export that streams, and a query built from the request itself.
/// </summary>
public sealed class CallExplorerTests : IDisposable
{
    private readonly CallDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private static GridQuery Filtered(params FilterDescriptor[] filters) => new(new PageRequest(1, 500), [], filters);

    private async Task<List<long>> IdsAsync(GridOptions<Call> options, GridQuery query)
    {
        var page = await _database.Source(options).LoadKeysetAsync(query);
        return page.Items.Select(static c => c.Id).Order().ToList();
    }

    private List<long> Expected(Func<Call, bool> predicate) =>
        _database.Rows.Where(predicate).Select(static c => c.Id).Order().ToList();

    // ---- ranges ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("2..5", 2, 5)]
    [InlineData("5..5", 5, 5)]
    [InlineData("3..", 3, int.MaxValue)]
    [InlineData("..3", int.MinValue, 3)]
    public async Task A_Number_Range_Includes_Both_Ends(string range, int from, int to)
    {
        var ids = await IdsAsync(CallGrid.Options(), Filtered(new FilterDescriptor("rings", FilterOperator.Between, range)));

        Assert.Equal(Expected(c => c.Rings >= from && c.Rings <= to), ids);
        Assert.NotEmpty(ids);
    }

    [Fact]
    public async Task A_Date_Range_Covers_The_Whole_Last_Day()
    {
        // Calls spread over three days; the range names the first two as plain dates.
        var calls = CallData.Create().Select((call, i) =>
        {
            call.StartedAt = CallData.Start.Date.AddHours(i % 72);
            return call;
        }).ToList();
        using var database = new CallDatabase(calls);

        var page = await database.Source(CallGrid.Options()).LoadKeysetAsync(
            Filtered(new FilterDescriptor("startedAt", FilterOperator.Between, "2026-03-01..2026-03-02")));

        var expected = calls.Where(c => c.StartedAt < CallData.Start.Date.AddDays(2)).Select(static c => c.Id).Order().ToList();
        Assert.Equal(expected, page.Items.Select(static c => c.Id).Order().ToList());
        Assert.Contains(page.Items, static c => c.StartedAt.Hour == 23 && c.StartedAt.Day == 2);
        Assert.DoesNotContain(page.Items, static c => c.StartedAt.Day == 3);
    }

    [Fact]
    public async Task A_Date_Range_Is_Read_In_The_Grids_Time_Zone()
    {
        // One call every hour over three UTC days; the grid's days start at 06:00 UTC (UTC-06).
        var calls = CallData.Create().Select((call, i) =>
        {
            call.StartedAt = CallData.Start.Date.AddHours(i % 72);
            return call;
        }).ToList();
        using var database = new CallDatabase(calls);
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC-06", TimeSpan.FromHours(-6), "UTC-06", "UTC-06");
        var options = CallGrid.Options(extra: b => b.WithTimeZone(zone));

        var page = await database.Source(options).LoadKeysetAsync(
            Filtered(new FilterDescriptor("startedAt", FilterOperator.Between, "2026-03-01..2026-03-01")));

        var from = CallData.Start.Date.AddHours(6);
        var expected = calls.Where(c => c.StartedAt >= from && c.StartedAt < from.AddDays(1)).Select(static c => c.Id).Order().ToList();
        Assert.Equal(expected, page.Items.Select(static c => c.Id).Order().ToList());
        Assert.NotEmpty(expected);
    }

    [Fact]
    public async Task A_Range_With_A_Time_Is_Taken_To_The_Instant()
    {
        var from = CallData.Start.AddMinutes(5);
        var to = CallData.Start.AddMinutes(9);
        var ids = await IdsAsync(
            CallGrid.Options(),
            Filtered(new FilterDescriptor("startedAt", FilterOperator.Between, "2026-03-01T08:05:00Z..2026-03-01T08:09:00Z")));

        Assert.Equal(Expected(c => c.StartedAt >= from && c.StartedAt <= to), ids);
        Assert.NotEmpty(ids);
    }

    [Theory]
    [InlineData("abc..5")]
    [InlineData("5")]
    [InlineData("..")]
    [InlineData("")]
    public void A_Range_That_Does_Not_Parse_Is_An_Invalid_Filter(string range)
    {
        var options = CallGrid.Options();
        var values = new GridRequestValues([new("filter", [$"rings:between:{range}"])]);

        var normalization = GridRequestParser.Parse(values, options);

        Assert.Empty(normalization.Query.Filters);
        if (range.Length > 0)
        {
            Assert.Single(normalization.InvalidFilters);
        }
    }

    [Fact]
    public void The_Range_Operator_Is_Asked_For_Per_Column()
    {
        var options = CallGrid.Options();

        Assert.True(options.TryGetColumn("rings", out var rings));
        Assert.True(rings.AllowedOps.HasFlag(FilterOpSet.Between));

        // Not asked for: a numeric column keeps exactly the operators it had.
        Assert.True(options.TryGetColumn("id", out _));
        var plain = EfTestGrid.Options();
        Assert.True(plain.TryGetColumn("stock", out var stock));
        Assert.False(stock.AllowedOps.HasFlag(FilterOpSet.Between));
        Assert.Equal(FilterOpSet.Numeric | FilterOpSet.In, stock.AllowedOps);

        var parsed = GridRequestParser.Parse(new GridRequestValues([new("filter", ["stock:between:1..5"])]), plain);
        Assert.Empty(parsed.Query.Filters);
    }

    [Fact]
    public void A_Range_Filter_On_A_Text_Column_Is_A_Configuration_Error()
    {
        Assert.Throws<GridConfigurationException>(() => CallGrid.Options(extra: b => b.AddColumn("tenant", c => c.Tenant, c => c.WithRangeFilter())));
    }

    // ---- text ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(FilterOperator.Contains, "NOTE 3")]
    [InlineData(FilterOperator.StartsWith, "Note")]
    [InlineData(FilterOperator.EndsWith, "E 5")]
    public async Task Text_Matching_Ignores_Case(FilterOperator op, string value)
    {
        var options = CallGrid.Options(extra: null);
        var ids = await IdsAsync(options, Filtered(new FilterDescriptor("note", op, value)));

        Func<string, bool> match = op switch
        {
            FilterOperator.Contains => note => note.Contains(value, StringComparison.OrdinalIgnoreCase),
            FilterOperator.StartsWith => note => note.StartsWith(value, StringComparison.OrdinalIgnoreCase),
            _ => note => note.EndsWith(value, StringComparison.OrdinalIgnoreCase)
        };

        Assert.Equal(Expected(c => c.Note is not null && match(c.Note)), ids);
        Assert.NotEmpty(ids);
    }

    [Fact]
    public async Task Wildcards_In_What_The_User_Types_Are_Plain_Characters()
    {
        var calls = CallData.Create().ToList();
        calls[0].Note = "100% sure";
        calls[1].Note = "under_score";
        calls[2].Note = "back\\slash";
        using var database = new CallDatabase(calls);
        var source = database.Source(CallGrid.Options());

        async Task<List<string?>> NotesAsync(string typed) =>
            (await source.LoadKeysetAsync(Filtered(new FilterDescriptor("note", FilterOperator.Contains, typed))))
            .Items.Select(static c => c.Note).ToList();

        Assert.Equal(["100% sure"], await NotesAsync("%"));
        Assert.Equal(["under_score"], await NotesAsync("_"));
        Assert.Equal(["back\\slash"], await NotesAsync("\\"));
        Assert.Empty(await NotesAsync("n_te"));
    }

    [Fact]
    public async Task A_Multi_Select_Matches_Any_Of_The_Values()
    {
        var ids = await IdsAsync(
            CallGrid.Options(),
            Filtered(
                new FilterDescriptor("direction", FilterOperator.In, "[\"Inbound\",\"Internal\"]"),
                new FilterDescriptor("note", FilterOperator.In, "[\"NOTE 2\",\"note 5\"]")));

        Assert.Equal(
            Expected(c => c.Direction != CallDirection.Outbound && (c.Note == "note 2" || c.Note == "note 5")),
            ids);
        Assert.NotEmpty(ids);
    }

    [Fact]
    public void A_Text_Column_Can_Ask_For_Operators_Instead_Of_The_Checklist()
    {
        var options = CallGrid.Options();

        Assert.True(options.TryGetColumn("destination", out var destination));
        Assert.False(destination.UsesValueList);
        Assert.True(destination.AllowedOps.HasFlag(FilterOpSet.Contains | FilterOpSet.StartsWith | FilterOpSet.EndsWith));

        Assert.True(options.TryGetColumn("note", out var note));
        Assert.True(note.UsesValueList);
    }

    // ---- value lists -----------------------------------------------------------------------------

    private static GridValueListRequest List(int limit, string? search = null, int? scan = null) => new(search, limit, scan);

    [Fact]
    public async Task A_Value_List_Is_Grouped_Ordered_And_Limited_In_The_Database()
    {
        var options = CallGrid.Options();
        Assert.True(options.TryGetColumn("destination", out var column));

        var counts = await _database.Source(options).GetValuesAsync(column, GridQuery.Empty, List(5));

        var all = _database.Rows.GroupBy(static c => c.Destination).OrderBy(static g => g.Key, StringComparer.Ordinal).ToList();
        Assert.Equal(17, all.Count);
        Assert.Equal(all.Take(5).Select(static g => g.Key), counts.Values.Select(static v => v.Value));
        Assert.Equal(all.Take(5).Select(static g => g.Count()), counts.Values.Select(static v => v.Count));
        Assert.True(counts.HasMore);
        Assert.True(counts.HasCounts);

        var sql = Assert.Single(_database.Commands);
        Assert.Contains("GROUP BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_Value_List_Search_Reaches_Values_Past_The_Limit()
    {
        var options = CallGrid.Options();
        Assert.True(options.TryGetColumn("destination", out var column));
        var source = _database.Source(options);

        // "+5025516" is the last of 17 values: a list of 3 never shows it, a search finds it.
        var first = await source.GetValuesAsync(column, GridQuery.Empty, List(3));
        Assert.DoesNotContain(first.Values, static v => v.Value == "+5025516");

        _database.Commands.Clear();
        var found = await source.GetValuesAsync(column, GridQuery.Empty, List(3, search: "5516"));

        var only = Assert.Single(found.Values);
        Assert.Equal("+5025516", only.Value);
        Assert.Equal(_database.Rows.Count(static c => c.Destination == "+5025516"), only.Count);
        Assert.False(found.HasMore);
        Assert.Contains("LIKE", Assert.Single(_database.Commands), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_Value_List_Follows_The_Other_Filters_But_Not_Its_Own()
    {
        var options = CallGrid.Options();
        Assert.True(options.TryGetColumn("note", out var column));
        var query = Filtered(
            new FilterDescriptor("note", FilterOperator.In, "[\"note 1\"]"),
            new FilterDescriptor("answered", FilterOperator.Equals, "true"));

        var counts = await _database.Source(options, calls => calls.Where(c => c.Tenant == "acme")).GetValuesAsync(column, query, List(100));

        var expected = _database.Rows
            .Where(static c => c.Tenant == "acme" && c.Answered)
            .GroupBy(static c => c.Note ?? string.Empty)
            .ToDictionary(static g => g.Key, static g => g.Count());

        Assert.Equal(expected.Count, counts.Values.Count);
        Assert.All(counts.Values, value => Assert.Equal(expected[value.Value], value.Count));
        Assert.False(counts.HasMore);
    }

    [Fact]
    public async Task A_Scan_Limit_Looks_At_A_Bounded_Number_Of_Rows_And_Shows_No_Counts()
    {
        var options = CallGrid.Options(extra: b => b.WithFilterValuesScanLimit(20));
        Assert.Equal(20, options.FilterValuesScanLimit);
        Assert.True(options.TryGetColumn("destination", out var column));

        var counts = await _database.Source(options).GetValuesAsync(column, GridQuery.Empty, List(100, scan: 20));

        Assert.False(counts.HasCounts);
        Assert.InRange(counts.Values.Count, 1, 17);
        Assert.All(counts.Values, value => Assert.Contains(_database.Rows, c => c.Destination == value.Value));

        var sql = Assert.Single(_database.Commands);
        Assert.Contains("DISTINCT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("GROUP BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("COUNT", sql, StringComparison.OrdinalIgnoreCase);
    }

    // ---- export: one stream ----------------------------------------------------------------------

    [Fact]
    public async Task The_Export_Stream_Is_One_Query_In_The_Grid_Order()
    {
        var options = CallGrid.Options();
        var source = _database.Source(options);
        var query = new GridQuery(new PageRequest(1, 10), [new SortDescriptor("note", SortDirection.Ascending)], []);

        var streamed = new List<long>();
        await foreach (var call in source.StreamAsync(query))
        {
            streamed.Add(call.Id);
        }

        var expected = new ExpectedOrder(GridKeysetNulls.Explicit)
            .By(c => c.Note).By(c => c.StartedAt, true).By(c => c.Id, true)
            .Sort(_database.Rows);
        Assert.Equal(expected, streamed);

        var sql = Assert.Single(_database.Commands);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LIMIT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("COUNT", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_Export_Stream_Of_A_Paged_Grid_Does_Not_Page_Either()
    {
        var source = _database.Source(CallGrid.PagedOptions());
        var query = new GridQuery(
            new PageRequest(4, 10),
            [new SortDescriptor("id", SortDirection.Descending)],
            [new FilterDescriptor("answered", FilterOperator.Equals, "true")]);

        var streamed = new List<long>();
        await foreach (var call in source.StreamAsync(query))
        {
            streamed.Add(call.Id);
        }

        Assert.Equal(_database.Rows.Where(static c => c.Answered).Select(static c => c.Id).OrderDescending(), streamed);
        Assert.DoesNotContain("OFFSET", Assert.Single(_database.Commands), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_Export_Count_Stops_At_Its_Limit()
    {
        var source = _database.Source(CallGrid.Options());

        Assert.Equal(51, await source.CountUpToAsync(GridQuery.Empty, 50));
        Assert.Equal(137, await source.CountUpToAsync(GridQuery.Empty, 500));
        Assert.Equal(1, await source.CountUpToAsync(GridQuery.Empty, 0));

        Assert.All(_database.Commands, static sql => Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase));
    }

    // ---- the query, built from the request ---------------------------------------------------------

    private sealed class TenantAccessor
    {
        public string Tenant { get; set; } = string.Empty;
    }

    [Fact]
    public async Task ForRequest_Builds_The_Query_From_The_Request_Services_And_The_Context()
    {
        var options = CallGrid.Options(extra: b => b.WithContextParameters("direction"));
        var services = new ServiceCollection()
            .AddSingleton(_database.Db)
            .AddScoped<TenantAccessor>()
            .BuildServiceProvider();

        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantAccessor>().Tenant = "globex";

        var source = EFCoreGridDataSource<Call>.ForRequest(options, context =>
        {
            // Both come from the request: its own scoped services and the route's parameters.
            var tenant = context.Services.GetRequiredService<TenantAccessor>().Tenant;
            var direction = Enum.Parse<CallDirection>(context["direction"]);
            return context.Services.GetRequiredService<CallDb>().Calls.AsNoTracking()
                .Where(c => c.Tenant == tenant && c.Direction == direction);
        });

        var query = new GridQuery(new PageRequest(1, 500), [], [])
        {
            Context = new GridRequestContext(scope.ServiceProvider, new Dictionary<string, string> { ["direction"] = "Outbound" })
        };

        var page = await source.LoadKeysetAsync(query);

        Assert.NotEmpty(page.Items);
        Assert.All(page.Items, static c =>
        {
            Assert.Equal("globex", c.Tenant);
            Assert.Equal(CallDirection.Outbound, c.Direction);
        });
        Assert.Equal(_database.Rows.Count(static c => c.Tenant == "globex" && c.Direction == CallDirection.Outbound), page.Items.Count);
    }

    [Fact]
    public async Task ForRequest_Without_A_Request_Says_So()
    {
        var source = EFCoreGridDataSource<Call>.ForRequest(CallGrid.Options(), _ => _database.Db.Calls);

        var error = await Assert.ThrowsAsync<GridConfigurationException>(async () =>
            await source.LoadKeysetAsync(new GridQuery(new PageRequest(1, 10), [], [])));

        Assert.Contains("ForRequest", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("gridId")]
    [InlineData("has space")]
    [InlineData("")]
    [InlineData("9lives")]
    public void A_Context_Parameter_Is_Named_Like_A_Route_Parameter(string name)
    {
        Assert.Throws<GridConfigurationException>(() => CallGrid.Options(extra: b => b.WithContextParameters(name)));
    }
}
