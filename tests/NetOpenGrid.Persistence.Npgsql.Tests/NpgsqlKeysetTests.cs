using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;
using Xunit;

namespace NetOpenGrid.Persistence.Npgsql.Tests;

/// <summary>
/// Keyset paging in <see cref="NpgsqlGridDataSource{TRow}"/>, the walk of the EF Core tests on a real
/// PostgreSQL: every sort, page size and NULL placement, forward and back, every row exactly once and
/// in the database's own order.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NpgsqlKeysetTests(CallDatabase db)
{
    private static readonly IReadOnlyList<Call> Acme = CallData.Create().Where(c => c.Tenant == "acme").ToList();

    private static SortDescriptor Asc(string field) => new(field, SortDirection.Ascending);

    private static SortDescriptor Desc(string field) => new(field, SortDirection.Descending);

    private static GridQuery Query(int size, params SortDescriptor[] sorts) =>
        new GridQuery(new PageRequest(1, size), sorts, [])
        {
            Context = new GridRequestContext(null, new Dictionary<string, string> { ["tenant"] = "acme" })
        };

    private NpgsqlGridDataSource<Call> Source(GridOptions<Call> options, int? countCap = null) =>
        new(db.App, CallGrid.Map(countCap), options, CallDatabase.ScopeToTenant);

    [PostgresFact]
    public async Task Walking_Forward_And_Back_Returns_Every_Row_Exactly_Once()
    {
        SortDescriptor[][] sorts =
        [
            [],
            [Asc("duration")],
            [Desc("duration")],
            [Asc("note")],
            [Desc("note"), Asc("duration")],
            [Asc("destination")],
            [Desc("answered")],
            [Asc("answered"), Desc("duration")],
            [Asc("direction"), Desc("note")],
            [Asc("startedAt")],
            [Desc("endedAt")],
        ];

        foreach (var nulls in new[] { GridKeysetNulls.Explicit, GridKeysetNulls.Largest, GridKeysetNulls.Smallest })
        {
            var source = Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(nulls)));

            foreach (var sort in sorts)
            {
                foreach (var size in new[] { 1, 7, 50 })
                {
                    var query = Query(size, sort);

                    // The database's own answer to the whole ORDER BY, in one go.
                    var whole = new List<long>();
                    await foreach (var call in source.StreamAsync(query))
                    {
                        whole.Add(call.Id);
                    }

                    Assert.Equal(Acme.Count, whole.Count);
                    Assert.Equal(Acme.Count, whole.Distinct().Count());

                    var forward = new List<List<long>>();
                    var page = await source.LoadKeysetAsync(query);
                    while (true)
                    {
                        Assert.False(page.Keyset!.CursorRejected);
                        forward.Add(page.Items.Select(static c => c.Id).ToList());
                        if (!page.Keyset.HasNext)
                        {
                            break;
                        }

                        page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.NextCursor });
                    }

                    Assert.Equal(whole, forward.SelectMany(static p => p).ToList());

                    var backward = new List<List<long>> { forward[^1] };
                    while (page.Keyset!.HasPrevious)
                    {
                        page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.PreviousCursor });
                        Assert.False(page.Keyset!.CursorRejected);
                        backward.Add(page.Items.Select(static c => c.Id).ToList());
                    }

                    backward.Reverse();
                    Assert.Equal(forward, backward);
                }
            }
        }
    }

    [PostgresFact]
    public async Task The_Nulls_Sit_Where_The_Grid_Says()
    {
        foreach (var nulls in new[] { GridKeysetNulls.Explicit, GridKeysetNulls.Largest, GridKeysetNulls.Smallest })
        {
            var source = Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(nulls)));

            foreach (var direction in new[] { Asc("duration"), Desc("duration") })
            {
                var durations = new List<int?>();
                await foreach (var call in source.StreamAsync(Query(10, direction)))
                {
                    durations.Add(call.Duration);
                }

                var descending = direction.Direction == SortDirection.Descending;
                var nullsFirst = nulls switch
                {
                    GridKeysetNulls.Largest => descending,
                    GridKeysetNulls.Smallest => !descending,
                    _ => false
                };

                Assert.Equal(nullsFirst, durations[0] is null);
                Assert.Equal(!nullsFirst, durations[^1] is null);

                var values = durations.Where(static d => d is not null).Select(static d => d!.Value).ToList();
                Assert.Equal(descending ? values.OrderDescending() : values.Order(), values);
            }
        }
    }

    [PostgresFact]
    public async Task The_Default_Order_Is_The_Declared_Keys()
    {
        var source = Source(CallGrid.Options());

        var page = await source.LoadKeysetAsync(Query(500));

        var expected = Acme.OrderByDescending(static c => c.StartedAt).ThenByDescending(static c => c.Id).Select(static c => c.Id);
        Assert.Equal(expected, page.Items.Select(static c => c.Id));
        Assert.Equal(GridKeysetCount.Exact, page.Keyset!.CountKind);
        Assert.Equal(Acme.Count, page.TotalCount);
    }

    [PostgresFact]
    public async Task The_Count_Cap_Gives_A_Bounded_Total()
    {
        var source = Source(CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).WithCountCap(30)));

        var page = await source.LoadKeysetAsync(Query(10));

        Assert.Equal(GridKeysetCount.Bounded, page.Keyset!.CountKind);
        Assert.True(page.TotalCountIsCapped);
        Assert.Equal(31, page.TotalCount);
        Assert.Equal(10, page.Items.Count);
    }

    [PostgresFact]
    public async Task Filters_And_Search_Narrow_A_Keyset_Walk()
    {
        var source = Source(CallGrid.Options());
        var query = Query(5, Asc("destination")) with
        {
            Filters = [new FilterDescriptor("answered", FilterOperator.Equals, "true")],
            Search = "55 0",
        };

        var seen = new List<Call>();
        var page = await source.LoadKeysetAsync(query);
        while (true)
        {
            seen.AddRange(page.Items);
            if (!page.Keyset!.HasNext)
            {
                break;
            }

            page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.NextCursor });
        }

        var expected = Acme.Where(static c => c.Answered && c.Destination.Contains("55 0", StringComparison.Ordinal)).ToList();
        Assert.Equal(expected.Count, seen.Count);
        Assert.All(seen, static c => Assert.True(c.Answered));
    }

    [PostgresFact]
    public async Task A_Garbage_Cursor_Is_Rejected_Without_Touching_The_Database()
    {
        var source = Source(CallGrid.Options());

        var page = await source.LoadKeysetAsync(Query(10) with { Cursor = "not-a-cursor" });

        Assert.True(page.Keyset!.CursorRejected);
        Assert.Equal(10, page.Items.Count);
    }

    [Fact]
    public void A_Key_The_Map_Cannot_Place_Is_A_Configuration_Error()
    {
        var options = CallGrid.Options(k => k.Descending(c => c.Tenant).Descending(c => c.Id));

        var error = Assert.Throws<GridConfigurationException>(() =>
            new NpgsqlGridDataSource<Call>(global::Npgsql.NpgsqlDataSource.Create("Host=unused"), CallGrid.Map(), options));

        Assert.Contains("Tenant", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Declared_Key_Column_Places_A_Key_The_Grid_Does_Not_Show()
    {
        var options = CallGrid.Options(k => k.Descending(c => c.Tenant).Descending(c => c.Id));
        var map = CallGrid.Map() with { KeyColumns = new Dictionary<string, string> { ["Tenant"] = "c.tenant" } };

        _ = new NpgsqlGridDataSource<Call>(global::Npgsql.NpgsqlDataSource.Create("Host=unused"), map, options);
    }
}
