using Microsoft.EntityFrameworkCore;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

/// <summary>
/// Keyset paging against a real database (SQLite): walking every page forward and back returns
/// each row exactly once and in the declared order, whatever the sort, with repeated values and
/// NULLs in the sort columns; and no cursor, however it was tampered with, breaks the request or
/// reaches a row the filters leave out.
/// </summary>
public sealed class KeysetPagingTests : IDisposable
{
    private readonly CallDatabase _database = new();

    public void Dispose() => _database.Dispose();

    // ---- scenarios --------------------------------------------------------------------------

    public sealed record Scenario(
        GridKeysetNulls Nulls,
        SortDescriptor[] Sorts,
        Func<ExpectedOrder, ExpectedOrder> Expected,
        Action<GridKeysetBuilder<Call>>? Keys = null);

    private static SortDescriptor Asc(string field) => new(field, SortDirection.Ascending);

    private static SortDescriptor Desc(string field) => new(field, SortDirection.Descending);

    /// <summary>The declared tiebreaker of the call grid: started desc, id desc.</summary>
    private static ExpectedOrder Tiebreak(ExpectedOrder order) =>
        order.By(c => c.StartedAt, descending: true).By(c => c.Id, descending: true);

    private static readonly Dictionary<string, Scenario> Scenarios = new(StringComparer.Ordinal)
    {
        ["declared order"] = new(GridKeysetNulls.Explicit, [], Tiebreak),
        ["nullable int asc, nulls last"] = new(GridKeysetNulls.Explicit, [Asc("duration")], o => Tiebreak(o.By(c => c.Duration))),
        ["nullable int desc, nulls last"] = new(GridKeysetNulls.Explicit, [Desc("duration")], o => Tiebreak(o.By(c => c.Duration, true))),
        ["nullable text asc, nulls last"] = new(GridKeysetNulls.Explicit, [Asc("note")], o => Tiebreak(o.By(c => c.Note))),
        ["nullable text desc, nulls last"] = new(GridKeysetNulls.Explicit, [Desc("note")], o => Tiebreak(o.By(c => c.Note, true))),
        ["nullable int asc, native nulls first"] = new(GridKeysetNulls.Smallest, [Asc("duration")], o => Tiebreak(o.By(c => c.Duration))),
        ["nullable int desc, native nulls last"] = new(GridKeysetNulls.Smallest, [Desc("duration")], o => Tiebreak(o.By(c => c.Duration, true))),
        ["nullable text asc, native nulls first"] = new(GridKeysetNulls.Smallest, [Asc("note")], o => Tiebreak(o.By(c => c.Note))),
        ["two nullable sorts"] = new(GridKeysetNulls.Smallest, [Desc("note"), Asc("duration")], o => Tiebreak(o.By(c => c.Note, true).By(c => c.Duration))),
        ["two nullable sorts, nulls last"] = new(GridKeysetNulls.Explicit, [Asc("note"), Desc("duration")], o => Tiebreak(o.By(c => c.Note).By(c => c.Duration, true))),
        ["bool asc"] = new(GridKeysetNulls.Explicit, [Asc("answered")], o => Tiebreak(o.By(c => c.Answered))),
        ["bool desc"] = new(GridKeysetNulls.Explicit, [Desc("answered")], o => Tiebreak(o.By(c => c.Answered, true))),
        ["enum desc"] = new(GridKeysetNulls.Explicit, [Desc("direction")], o => Tiebreak(o.By(c => (int)c.Direction, true))),
        ["text asc"] = new(GridKeysetNulls.Explicit, [Asc("destination")], o => Tiebreak(o.By(c => c.Destination))),
        ["text desc then bool"] = new(GridKeysetNulls.Explicit, [Desc("destination"), Asc("answered")], o => Tiebreak(o.By(c => c.Destination, true).By(c => c.Answered))),
        // The user sorts by a declared key: it is not repeated, the other key still breaks the ties.
        ["declared key turned around"] = new(GridKeysetNulls.Explicit, [Asc("startedAt")], o => o.By(c => c.StartedAt).By(c => c.Id, true)),
        ["unique key alone"] = new(GridKeysetNulls.Explicit, [Asc("id")], o => o.By(c => c.Id).By(c => c.StartedAt, true)),
        ["declared nullable key first"] = new(
            GridKeysetNulls.Explicit,
            [],
            o => o.By(c => c.Duration).By(c => c.Id),
            k => k.Ascending(c => c.Duration).Ascending(c => c.Id)),
        ["declared nullable key first, native"] = new(
            GridKeysetNulls.Smallest,
            [],
            o => o.By(c => c.Note, true).By(c => c.Id),
            k => k.Descending(c => c.Note).Ascending(c => c.Id)),
    };

    public static TheoryData<string, int> Walks()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Scenarios.Keys)
        {
            foreach (var size in new[] { 1, 7, 10, 137, 200 })
            {
                data.Add(name, size);
            }
        }

        return data;
    }

    private static GridOptions<Call> OptionsFor(Scenario scenario) =>
        CallGrid.Options(k =>
        {
            (scenario.Keys ?? (static b => b.Descending(c => c.StartedAt).Descending(c => c.Id)))(k);
            k.NullsSortAs(scenario.Nulls);
        });

    // ---- (b) every row exactly once, forward and back ------------------------------------------

    [Theory]
    [MemberData(nameof(Walks))]
    public async Task Walking_Forward_And_Back_Returns_Every_Row_Exactly_Once(string name, int pageSize)
    {
        var scenario = Scenarios[name];
        var source = _database.Source(OptionsFor(scenario));
        var query = new GridQuery(new PageRequest(1, pageSize), scenario.Sorts, []);

        var expected = scenario.Expected(new ExpectedOrder(scenario.Nulls)).Sort(_database.Rows);
        var (forward, backward) = await WalkAsync(source, query, pageSize);

        var seen = forward.SelectMany(static p => p).ToList();
        Assert.Equal(expected.Count, seen.Count);
        Assert.Equal(expected.Count, seen.Distinct().Count());
        Assert.Equal(expected, seen);

        // Going back from the last page retraces the same pages.
        backward.Reverse();
        Assert.Equal(forward.Count, backward.Count);
        for (var i = 0; i < forward.Count; i++)
        {
            Assert.Equal(forward[i], backward[i]);
        }
    }

    [Fact]
    public async Task Walking_A_Filtered_And_Searched_Set_Stays_Inside_It()
    {
        var source = _database.Source(CallGrid.Options(), calls => calls.Where(c => c.Tenant == "acme"));
        var query = new GridQuery(
            new PageRequest(1, 4),
            [Asc("duration")],
            [new FilterDescriptor("answered", FilterOperator.Equals, "true")],
            Search: "+502550");

        var expected = Tiebreak(new ExpectedOrder(GridKeysetNulls.Explicit).By(c => c.Duration))
            .Sort(_database.Rows.Where(c => c.Tenant == "acme" && c.Answered && c.Destination.Contains("+502550", StringComparison.Ordinal)));
        Assert.True(expected.Count > 8, "the scenario needs several pages");

        var (forward, backward) = await WalkAsync(source, query, 4);

        Assert.Equal(expected, forward.SelectMany(static p => p).ToList());
        backward.Reverse();
        Assert.Equal(forward, backward);
    }

    [Fact]
    public async Task Going_Back_And_Forth_Lands_On_The_Same_Pages()
    {
        var source = _database.Source(CallGrid.Options());
        var query = new GridQuery(new PageRequest(1, 10), [Desc("note")], []);

        var first = await source.LoadKeysetAsync(query);
        var second = await source.LoadKeysetAsync(query with { Cursor = first.Keyset!.NextCursor });
        var third = await source.LoadKeysetAsync(query with { Cursor = second.Keyset!.NextCursor });

        var back = await source.LoadKeysetAsync(query with { Cursor = third.Keyset!.PreviousCursor });
        Assert.Equal(Ids(second), Ids(back));
        Assert.True(back.Keyset!.HasPrevious);
        Assert.True(back.Keyset.HasNext);

        var again = await source.LoadKeysetAsync(query with { Cursor = back.Keyset.NextCursor });
        Assert.Equal(Ids(third), Ids(again));

        var start = await source.LoadKeysetAsync(query with { Cursor = back.Keyset.PreviousCursor });
        Assert.Equal(Ids(first), Ids(start));
        Assert.False(start.Keyset!.HasPrevious);
        Assert.Null(start.Keyset.PreviousCursor);
    }

    [Fact]
    public async Task Going_Back_Into_A_Start_That_Shrank_Shows_The_First_Page()
    {
        var source = _database.Source(CallGrid.Options());
        var query = new GridQuery(new PageRequest(1, 10), [], []);

        var first = await source.LoadKeysetAsync(query);
        var second = await source.LoadKeysetAsync(query with { Cursor = first.Keyset!.NextCursor });

        // Six of the ten rows before page two disappear: going back finds four, less than a page.
        var gone = Ids(first).Take(6).ToArray();
        await _database.Db.Calls.Where(c => gone.Contains(c.Id)).ExecuteDeleteAsync();

        var back = await source.LoadKeysetAsync(query with { Cursor = second.Keyset!.PreviousCursor });

        Assert.False(back.Keyset!.HasPrevious);
        Assert.True(back.Keyset.HasNext);
        Assert.Equal(10, back.Items.Count);
        Assert.Equal(Ids(first).Skip(6), Ids(back).Take(4));
        Assert.Equal(Ids(second).Take(6), Ids(back).Skip(4));
    }

    [Fact]
    public async Task A_Cursor_Past_The_Last_Row_Shows_The_First_Page()
    {
        var source = _database.Source(CallGrid.Options());
        var query = new GridQuery(new PageRequest(1, 100), [], []);

        var first = await source.LoadKeysetAsync(query);
        var next = first.Keyset!.NextCursor;
        var keep = Ids(first).ToArray();
        await _database.Db.Calls.Where(c => !keep.Contains(c.Id)).ExecuteDeleteAsync();

        var page = await source.LoadKeysetAsync(query with { Cursor = next });

        Assert.Equal(keep, Ids(page));
        Assert.False(page.Keyset!.HasPrevious);
        Assert.False(page.Keyset.HasNext);
    }

    // ---- no OFFSET, no full COUNT ----------------------------------------------------------------

    [Fact]
    public async Task A_Keyset_Page_Is_One_Query_Without_Offset_Or_Count()
    {
        var source = _database.Source(CallGrid.Options());
        var query = new GridQuery(new PageRequest(1, 10), [Asc("duration")], [new FilterDescriptor("answered", FilterOperator.Equals, "true")]);

        var first = await source.LoadKeysetAsync(query);
        _database.Commands.Clear();
        var second = await source.LoadKeysetAsync(query with { Cursor = first.Keyset!.NextCursor });

        var sql = Assert.Single(_database.Commands);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("COUNT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase);

        // size + 1 rows are read to know there is more; the page holds size.
        Assert.Equal(10, second.Items.Count);
        Assert.Equal(GridKeysetCount.Unknown, second.Keyset!.CountKind);
        Assert.Equal(10, second.TotalCount);
        Assert.False(second.TotalCountIsCapped);
    }

    [Fact]
    public async Task The_Classic_Pager_Still_Counts_And_Skips()
    {
        var source = _database.Source(CallGrid.PagedOptions());

        var page = await source.LoadAsync(new GridQuery(new PageRequest(3, 10), [Asc("duration")], []));

        Assert.Equal(137, page.TotalCount);
        Assert.Equal(3, page.Page);
        Assert.Null(page.Keyset);
        Assert.Contains(_database.Commands, static sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(_database.Commands, static sql => sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_Count_Cap_Counts_No_Further_Than_The_Cap()
    {
        var source = _database.Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).WithCountCap(50)));

        var page = await source.LoadKeysetAsync(new GridQuery(new PageRequest(1, 10), [], []));

        Assert.Equal(51, page.TotalCount);
        Assert.True(page.TotalCountIsCapped);
        Assert.Equal(GridKeysetCount.Bounded, page.Keyset!.CountKind);

        Assert.Equal(2, _database.Commands.Count);
        var count = _database.Commands[1];
        Assert.Contains("COUNT", count, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LIMIT", count, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OFFSET", count, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Under_The_Cap_The_Count_Is_Exact()
    {
        var source = _database.Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).WithCountCap(1000)));
        var filters = new[] { new FilterDescriptor("direction", FilterOperator.Equals, "Outbound") };

        var page = await source.LoadKeysetAsync(new GridQuery(new PageRequest(1, 10), [], filters));

        Assert.Equal(_database.Rows.Count(static c => c.Direction == CallDirection.Outbound), page.TotalCount);
        Assert.False(page.TotalCountIsCapped);
        Assert.Equal(GridKeysetCount.Bounded, page.Keyset!.CountKind);
    }

    [Fact]
    public async Task A_Single_Page_Knows_Its_Count_Without_Counting()
    {
        var source = _database.Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).WithCountCap(1000)));

        var page = await source.LoadKeysetAsync(new GridQuery(new PageRequest(1, 200), [], []));

        Assert.Equal(137, page.TotalCount);
        Assert.Equal(GridKeysetCount.Exact, page.Keyset!.CountKind);
        Assert.False(page.Keyset.HasNext);
        Assert.False(page.Keyset.HasPrevious);
        Assert.Single(_database.Commands);
    }

    // ---- (c) tampered cursors --------------------------------------------------------------------

    public static TheoryData<string> BrokenCursors() => new()
    {
        "garbage",
        "!!!not-base64!!!",
        "AAAA",
        Convert.ToBase64String("[1,2,3]"u8.ToArray()).TrimEnd('='),
        Convert.ToBase64String("{\"d\":\"n\"}"u8.ToArray()).TrimEnd('='),
        Convert.ToBase64String("{\"d\":\"x\",\"o\":\"\",\"v\":[\"1\"]}"u8.ToArray()).TrimEnd('='),
        Convert.ToBase64String("{\"d\":\"n\",\"o\":\"\",\"v\":[{\"a\":1}]}"u8.ToArray()).TrimEnd('='),
        Convert.ToBase64String("{\"d\":\"n\",\"o\":\"\",\"v\":[]}"u8.ToArray()).TrimEnd('='),
        new string('A', GridKeysetCursor.MaxLength + 1),
        "' OR 1=1 --",
    };

    [Theory]
    [MemberData(nameof(BrokenCursors))]
    public async Task A_Cursor_That_Is_Not_One_Gives_The_First_Page(string cursor)
    {
        var source = _database.Source(CallGrid.Options());
        var query = new GridQuery(new PageRequest(1, 10), [Asc("duration")], []);
        var first = await source.LoadKeysetAsync(query);

        var page = await source.LoadKeysetAsync(query with { Cursor = cursor });

        Assert.Equal(Ids(first), Ids(page));
        Assert.True(page.Keyset!.CursorRejected);
        Assert.False(page.Keyset.HasPrevious);
    }

    public static TheoryData<string?[]> WrongValues() => new()
    {
        // one value short, one too many
        new string?[] { "3", "1" },
        new string?[] { "3", "639079200000000000:1", "5", "9" },
        // the right count, the wrong types: text for a number, a number for a date, text for the id
        new string?[] { "abc", "639079200000000000:1", "5" },
        new string?[] { "3", "yesterday", "5" },
        new string?[] { "3", "639079200000000000:1", "five" },
        new string?[] { "3", "639079200000000000:9", "5" },
        new string?[] { "99999999999999999999", "639079200000000000:1", "5" },
        // NULL where the key cannot be NULL
        new string?[] { "3", null, "5" },
        new string?[] { "3", "639079200000000000:1", null },
    };

    [Theory]
    [MemberData(nameof(WrongValues))]
    public async Task A_Cursor_With_The_Wrong_Values_Gives_The_First_Page(string?[] values)
    {
        var options = CallGrid.Options();
        var source = _database.Source(options);
        var query = new GridQuery(new PageRequest(1, 10), [Asc("duration")], []);
        var plan = GridKeysetPlan<Call>.Create(options, query)!;
        var first = await source.LoadKeysetAsync(query);

        // Signed for the right order, so only the values are at fault.
        var cursor = GridKeysetCursor.Encode(backward: false, plan.Signature, values);
        var page = await source.LoadKeysetAsync(query with { Cursor = cursor });

        Assert.Equal(Ids(first), Ids(page));
        Assert.True(page.Keyset!.CursorRejected);
    }

    [Fact]
    public async Task A_Cursor_Made_For_Another_Sort_Or_Filter_Gives_The_First_Page()
    {
        var source = _database.Source(CallGrid.Options());
        var byDuration = new GridQuery(new PageRequest(1, 10), [Asc("duration")], []);
        var cursor = (await source.LoadKeysetAsync(byDuration)).Keyset!.NextCursor;

        // Same keys in the other direction; another column; no sort at all; the same sort under a filter.
        GridQuery[] others =
        [
            byDuration with { Sorts = [Desc("duration")] },
            byDuration with { Sorts = [Asc("note")] },
            byDuration with { Sorts = [] },
            byDuration with { Filters = [new FilterDescriptor("answered", FilterOperator.Equals, "true")] },
            byDuration with { Search = "+50255" },
        ];

        foreach (var other in others)
        {
            var first = await source.LoadKeysetAsync(other);
            var page = await source.LoadKeysetAsync(other with { Cursor = cursor });

            Assert.Equal(Ids(first), Ids(page));
            Assert.True(page.Keyset!.CursorRejected);
        }

        // Under the query it was made for it is followed.
        var followed = await source.LoadKeysetAsync(byDuration with { Cursor = cursor });
        Assert.False(followed.Keyset!.CursorRejected);
        Assert.True(followed.Keyset.HasPrevious);
    }

    /// <summary>
    /// A cursor is not secret and not signed: anyone can write one that parses. So it must be
    /// worth nothing beyond a position: whatever values it carries, the rows come out of the
    /// filtered query of the request and of the base query of the source, and nowhere else.
    /// </summary>
    [Fact]
    public async Task A_Forged_Cursor_Never_Reaches_Rows_Outside_The_Filters_Or_The_Base_Query()
    {
        var options = CallGrid.Options();
        var source = _database.Source(options, calls => calls.Where(c => c.Tenant == "acme"));
        var query = new GridQuery(
            new PageRequest(1, 500),
            [Asc("note")],
            [new FilterDescriptor("answered", FilterOperator.Equals, "true")]);
        var plan = GridKeysetPlan<Call>.Create(options, query)!;

        var allowed = _database.Rows.Where(static c => c.Tenant == "acme" && c.Answered).Select(static c => c.Id).ToHashSet();
        Assert.NotEmpty(allowed);

        string?[][] positions =
        [
            [null, Stamp(DateTime.MinValue), "0"],
            [null, Stamp(DateTime.MaxValue), long.MaxValue.ToString()],
            ["", Stamp(DateTime.MinValue), long.MinValue.ToString()],
            ["zzzz", Stamp(DateTime.MaxValue), long.MaxValue.ToString()],
            ["note 3", Stamp(CallData.Start.AddMinutes(5)), "40"],
            ["' OR ''='", Stamp(CallData.Start), "1"],
            ["%", Stamp(CallData.Start), "-1"],
        ];

        var reached = new HashSet<long>();
        foreach (var position in positions)
        {
            foreach (var backward in new[] { false, true })
            {
                var cursor = GridKeysetCursor.Encode(backward, plan.Signature, position);
                var page = await source.LoadKeysetAsync(query with { Cursor = cursor });

                Assert.All(page.Items, row =>
                {
                    Assert.Equal("acme", row.Tenant);
                    Assert.True(row.Answered);
                });
                reached.UnionWith(Ids(page));
            }
        }

        Assert.Subset(allowed, reached);
    }

    [Fact]
    public async Task Cursor_Values_Travel_As_Parameters()
    {
        var options = CallGrid.Options();
        var source = _database.Source(options);
        var query = new GridQuery(new PageRequest(1, 10), [Asc("note")], []);
        var plan = GridKeysetPlan<Call>.Create(options, query)!;

        var cursor = GridKeysetCursor.Encode(false, plan.Signature, ["x' OR '1'='1", Stamp(CallData.Start), "1"]);
        await source.LoadKeysetAsync(query with { Cursor = cursor });

        Assert.All(_database.Commands, static sql => Assert.DoesNotContain("OR '1'='1", sql, StringComparison.Ordinal));
    }

    // ---- configuration ---------------------------------------------------------------------------

    [Fact]
    public void Keyset_Paging_Needs_Its_Order()
    {
        var error = Assert.Throws<GridConfigurationException>(() => CallGrid.Options(static _ => { }));
        Assert.Contains("WithKeysetPaging", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Keyset_Paging_And_Virtual_Scroll_Do_Not_Combine()
    {
        Assert.Throws<GridConfigurationException>(() => CallGrid.Options(extra: static b => b.WithVirtualScroll()));
    }

    [Fact]
    public void A_Sortable_Column_Without_An_Expression_Is_Refused_With_Keyset_Paging()
    {
        var error = Assert.Throws<GridConfigurationException>(() => new GridOptionsBuilder<Call>()
            .WithId("calls")
            .AddColumn("id", c => c.Id)
            .AddColumn("label", c => c.Destination + "!")
            .WithKeysetPaging(static k => k.Descending(c => c.Id))
            .Build());

        Assert.Contains("label", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Keyset_Paging_Turns_Grouping_Off()
    {
        Assert.False(CallGrid.Options().EnableGroupPanel);
    }

    // ---- helpers ---------------------------------------------------------------------------------

    private static string Stamp(DateTime value) => GridKeysetValueCodec.Format(value)!;

    private static List<long> Ids(PageResult<Call> page) => page.Items.Select(static c => c.Id).ToList();

    private static async Task<(List<List<long>> Forward, List<List<long>> Backward)> WalkAsync(
        EFCoreGridDataSource<Call> source,
        GridQuery query,
        int pageSize)
    {
        var forward = new List<List<long>>();
        var page = await source.LoadKeysetAsync(query);
        Assert.NotNull(page.Keyset);
        Assert.False(page.Keyset.HasPrevious);

        for (var guard = 0; ; guard++)
        {
            Assert.True(guard < 2000, "the walk does not end");
            Assert.True(page.Items.Count <= pageSize);
            Assert.False(page.Keyset!.CursorRejected);
            forward.Add(Ids(page));

            if (!page.Keyset.HasNext)
            {
                Assert.Null(page.Keyset.NextCursor);
                break;
            }

            Assert.Equal(pageSize, page.Items.Count);
            page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.NextCursor });
            Assert.True(page.Keyset!.HasPrevious);
            Assert.NotEmpty(page.Items);
        }

        var backward = new List<List<long>> { forward[^1] };
        for (var guard = 0; page.Keyset!.HasPrevious; guard++)
        {
            Assert.True(guard < 2000, "the walk back does not end");
            page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.PreviousCursor });
            Assert.False(page.Keyset!.CursorRejected);
            Assert.True(page.Keyset.HasNext);
            backward.Add(Ids(page));
        }

        return (forward, backward);
    }

    // ---- totals with keyset paging -------------------------------------------------------------

    private static GridOptions<Call> Totalled() =>
        new GridOptionsBuilder<Call>()
            .WithId("calls-totals")
            .WithDefaultPageSize(10)
            .WithKeysetPaging(static k => k.Descending(c => c.StartedAt).Descending(c => c.Id))
            .WithAggregateRows(NetOpenGrid.Domain.Columns.GridAggregateRows.Footer)
            .AddColumn(c => c.Id, c => c.Filterable(false))
            .AddColumn(c => c.StartedAt)
            .AddColumn(c => c.Destination, c => c.Aggregate(NetOpenGrid.Domain.Columns.GridAggregate.Count))
            .AddColumn(c => c.Rings, c => c
                .WithRangeFilter()
                .Aggregate(NetOpenGrid.Domain.Columns.GridAggregate.Sum | NetOpenGrid.Domain.Columns.GridAggregate.Count))
            .Build();

    /// <summary>
    /// The totals of a keyset grid are those of the filtered set: the same on every page, whatever the
    /// cursor, and never the totals of the page.
    /// </summary>
    [Fact]
    public async Task Totals_Are_The_Filtered_Set_On_Every_Page()
    {
        var source = _database.Source(Totalled());
        var query = new GridQuery(
            new PageRequest(1, 10), [], [new FilterDescriptor("rings", FilterOperator.GreaterThanOrEqual, "2")]);
        var expected = _database.Rows.Where(c => c.Rings >= 2).ToArray();

        var first = await source.LoadKeysetAsync(query);
        var onSecond = query with { Cursor = first.Keyset!.NextCursor };
        var second = await source.LoadKeysetAsync(onSecond);
        var onFirstAgain = onSecond with { Cursor = second.Keyset!.PreviousCursor };

        foreach (var q in new[] { query, onSecond, onFirstAgain })
        {
            var totals = (await source.GetAggregatesAsync(q)).For("rings")!;
            Assert.Equal(expected.Sum(c => c.Rings), totals.Sum);
            Assert.Equal(expected.Length, totals.Count);
            Assert.Equal(expected.Length, (await source.GetAggregatesAsync(q)).For("destination")!.Count);
        }

        Assert.NotEqual(second.Items.Sum(c => c.Rings), expected.Sum(c => c.Rings));   // not the page's
        Assert.True(expected.Length > second.Items.Count);
    }

    [Fact]
    public async Task Aggregate_Query_Has_No_Cursor_Predicate()
    {
        var source = _database.Source(Totalled());
        var query = new GridQuery(new PageRequest(1, 10), [], []);
        var next = (await source.LoadKeysetAsync(query)).Keyset!.NextCursor;

        _database.Commands.Clear();
        await source.GetAggregatesAsync(query);
        var withoutCursor = Assert.Single(_database.Commands);

        _database.Commands.Clear();
        await source.GetAggregatesAsync(query with { Cursor = next });
        var withCursor = Assert.Single(_database.Commands);

        Assert.Equal(withoutCursor, withCursor);                 // one aggregate query, the cursor nowhere in it
        Assert.DoesNotContain("ORDER BY", withCursor, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("COUNT(*)", withCursor, StringComparison.OrdinalIgnoreCase);
    }
}
