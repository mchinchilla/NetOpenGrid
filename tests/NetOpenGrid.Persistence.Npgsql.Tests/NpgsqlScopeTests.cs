using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Domain.GridQuerying;
using Npgsql;
using Xunit;

namespace NetOpenGrid.Persistence.Npgsql.Tests;

/// <summary>
/// The scope of <see cref="NpgsqlGridDataSource{TRow}"/>: every call runs inside one transaction
/// that starts with the host's hook, so a database with forced row-level security (the tenant in a
/// <c>SET LOCAL</c>-style setting) shows each request only its own rows, and nothing outlives the call.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NpgsqlScopeTests(CallDatabase db)
{
    private static readonly IReadOnlyList<Call> Rows = CallData.Create();

    private static GridQuery For(string tenant, int size = 500, params SortDescriptor[] sorts) =>
        new GridQuery(new PageRequest(1, size), sorts, [])
        {
            Context = new GridRequestContext(null, new Dictionary<string, string> { ["tenant"] = tenant })
        };

    private NpgsqlGridDataSource<Call> Scoped(bool keyset = false, NpgsqlGridScope? scope = null) =>
        new(db.App, CallGrid.Map(), keyset ? CallGrid.Options() : CallGrid.PagedOptions(), scope ?? CallDatabase.ScopeToTenant);

    private static int CountOf(string tenant) => Rows.Count(r => r.Tenant == tenant);

    [PostgresFact]
    public async Task Without_A_Scope_Forced_Row_Level_Security_Shows_No_Rows()
    {
        var source = new NpgsqlGridDataSource<Call>(db.App, CallGrid.Map(), CallGrid.PagedOptions());

        var page = await source.LoadAsync(For("acme"));

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
    }

    [PostgresFact]
    public async Task A_Scoped_Page_Holds_Only_The_Rows_Of_Its_Tenant()
    {
        foreach (var tenant in new[] { "acme", "globex" })
        {
            var page = await Scoped().LoadAsync(For(tenant));

            Assert.Equal(CountOf(tenant), page.TotalCount);
            Assert.Equal(CountOf(tenant), page.Items.Count);
            Assert.All(page.Items, c => Assert.Equal(tenant, c.Tenant));
        }
    }

    [PostgresFact]
    public async Task Values_Groups_And_Aggregates_Are_Scoped_Too()
    {
        var source = Scoped();
        var options = CallGrid.PagedOptions();
        Assert.True(options.TryGetColumn("direction", out var direction));

        var values = await source.GetValuesAsync(direction!, For("acme"));
        Assert.Equal(CountOf("acme"), values.Values.Sum(v => v.Count));

        var grouped = await source.LoadGroupedAsync(For("acme") with { GroupBy = ["direction"] });
        Assert.Equal(CountOf("acme"), grouped.Groups.Sum(g => g.Count));

        var totals = await source.GetAggregatesAsync(For("globex"));
        Assert.Equal(CountOf("globex"), totals.For("id")!.Count);
        Assert.Equal(Rows.Where(r => r.Tenant == "globex").Sum(r => r.Rings), totals.For("rings")!.Sum);
    }

    [PostgresFact]
    public async Task Keyset_Pages_Streams_And_Counts_Are_Scoped_Too()
    {
        var source = Scoped(keyset: true);

        var seen = new List<long>();
        var page = await source.LoadKeysetAsync(For("acme", size: 20));
        while (true)
        {
            Assert.All(page.Items, c => Assert.Equal("acme", c.Tenant));
            seen.AddRange(page.Items.Select(c => c.Id));
            if (!page.Keyset!.HasNext)
            {
                break;
            }

            page = await source.LoadKeysetAsync(For("acme", size: 20) with { Cursor = page.Keyset.NextCursor });
        }

        Assert.Equal(CountOf("acme"), seen.Distinct().Count());

        var streamed = new List<Call>();
        await foreach (var call in source.StreamAsync(For("globex")))
        {
            streamed.Add(call);
        }

        Assert.Equal(CountOf("globex"), streamed.Count);
        Assert.All(streamed, c => Assert.Equal("globex", c.Tenant));
        Assert.Equal(CountOf("globex"), await source.CountUpToAsync(For("globex"), 1_000));
    }

    [PostgresFact]
    public async Task A_Scope_That_Sets_No_Tenant_Sees_Nothing()
    {
        var source = Scoped(scope: static (_, _, _, _) => ValueTask.CompletedTask);

        Assert.Empty((await source.LoadAsync(For("acme"))).Items);
        Assert.Equal(0, (await source.GetAggregatesAsync(For("acme"))).For("id")?.Count ?? 0);
    }

    [PostgresFact]
    public async Task The_Tenant_Does_Not_Outlive_The_Call()
    {
        await Scoped().LoadAsync(For("acme"));

        // The pool holds a single connection: this is the one the call above used.
        await using var connection = await db.App.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("SELECT coalesce(current_setting('nog.tenant', true), '')", connection);
        Assert.Equal(string.Empty, await cmd.ExecuteScalarAsync());

        await using var count = new NpgsqlCommand("SELECT count(*) FROM nog_npgsql_calls", connection);
        Assert.Equal(0L, await count.ExecuteScalarAsync());
    }

    [PostgresFact]
    public async Task A_Scope_That_Fails_Fails_The_Call_Without_Reading_Anything()
    {
        var source = Scoped(scope: static (_, _, _, _) => throw new InvalidOperationException("no tenant"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.LoadAsync(For("acme")));
        Assert.Equal("no tenant", error.Message);

        // The connection went back to the pool clean.
        Assert.Equal(CountOf("acme"), (await Scoped().LoadAsync(For("acme"))).TotalCount);
    }

    [PostgresFact]
    public async Task A_Cursor_The_Database_Refuses_Inside_A_Scope_Is_Answered_With_The_First_Page()
    {
        var source = Scoped(keyset: true);
        var options = CallGrid.Options();
        var query = For("acme", size: 10, new SortDescriptor("destination", SortDirection.Ascending));
        var first = await source.LoadKeysetAsync(query);
        var plan = GridKeysetPlan<Call>.Create(options, query)!;
        var row = Rows.First(r => r.Tenant == "acme");

        // PostgreSQL text cannot hold a NUL: the statement fails on the server, which aborts the
        // transaction the scope opened. The page must still come back, read again inside it.
        var forged = GridKeysetCursor.Encode(false, plan.Signature,
            ["+502\0", GridKeysetValueCodec.Format(row.StartedAt), GridKeysetValueCodec.Format(row.Id)]);
        Assert.True(plan.TryReadCursor(forged, out _, out _));

        var page = await source.LoadKeysetAsync(query with { Cursor = forged });

        Assert.True(page.Keyset!.CursorRejected);
        Assert.False(page.Keyset.HasPrevious);
        Assert.Equal(first.Items.Select(c => c.Id), page.Items.Select(c => c.Id));
        Assert.All(page.Items, c => Assert.Equal("acme", c.Tenant));

        var next = await source.LoadKeysetAsync(query with { Cursor = first.Keyset!.NextCursor });
        Assert.False(next.Keyset!.CursorRejected);
        Assert.True(next.Keyset.HasPrevious);
    }

    /// <summary>
    /// Values of the right type that Npgsql or PostgreSQL may refuse or read some other way: a
    /// <c>timestamptz</c> marked local or unspecified, an offset that is not zero. Whatever happens
    /// to them, the call answers with a page of the tenant's own rows, inside its scope.
    /// </summary>
    [PostgresFact]
    public async Task Odd_Date_Values_In_A_Cursor_Never_Fail_The_Call_Or_Leave_The_Scope()
    {
        var source = Scoped(keyset: true);
        var options = CallGrid.Options();
        var row = Rows.First(r => r.Tenant == "acme");
        var id = GridKeysetValueCodec.Format(row.Id);

        var byDefault = For("acme", size: 10);
        var startedPlan = GridKeysetPlan<Call>.Create(options, byDefault)!;
        var byEnded = For("acme", size: 10, new SortDescriptor("endedAt"));
        var endedPlan = GridKeysetPlan<Call>.Create(options, byEnded)!;
        var started = GridKeysetValueCodec.Format(row.StartedAt);

        var cursors = new (GridQuery Query, string Cursor)[]
        {
            (byDefault, GridKeysetCursor.Encode(false, startedPlan.Signature, [GridKeysetValueCodec.Format(DateTime.SpecifyKind(row.StartedAt, DateTimeKind.Unspecified)), id])),
            (byDefault, GridKeysetCursor.Encode(false, startedPlan.Signature, [GridKeysetValueCodec.Format(DateTime.SpecifyKind(row.StartedAt, DateTimeKind.Local)), id])),
            (byEnded, GridKeysetCursor.Encode(false, endedPlan.Signature, [GridKeysetValueCodec.Format(row.EndedAt.ToOffset(TimeSpan.FromHours(-6))), started, id])),
        };

        foreach (var (query, cursor) in cursors)
        {
            var page = await source.LoadKeysetAsync(query with { Cursor = cursor });

            Assert.NotEmpty(page.Items);
            Assert.All(page.Items, c => Assert.Equal("acme", c.Tenant));
        }

        // The pooled connection is still good, and still clean.
        Assert.Equal(CountOf("acme"), (await Scoped().LoadAsync(For("acme"))).TotalCount);
    }

    // ---- One database per tenant (NpgsqlGridDatabase) ----

    [PostgresFact]
    public async Task Every_Call_Reads_The_Database_Chosen_For_Its_Query()
    {
        // "acme" has a database of its own; the others share one that cannot be reached, so a call
        // that ignored the choice would fail.
        await using var unreachable = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=x;Timeout=1");
        var asked = new List<string>();
        ValueTask<NpgsqlDataSource> Choose(GridQuery query, CancellationToken ct)
        {
            var tenant = query.Context["tenant"]!;
            asked.Add(tenant);
            return ValueTask.FromResult(tenant == "acme" ? db.App : unreachable);
        }

        var paged = new NpgsqlGridDataSource<Call>(Choose, CallGrid.Map(), CallGrid.PagedOptions(), CallDatabase.ScopeToTenant);
        var keyset = new NpgsqlGridDataSource<Call>(Choose, CallGrid.Map(), CallGrid.Options(), CallDatabase.ScopeToTenant);
        Assert.True(CallGrid.PagedOptions().TryGetColumn("direction", out var direction));

        Assert.Equal(CountOf("acme"), (await paged.LoadAsync(For("acme"))).TotalCount);
        Assert.Equal(CountOf("acme"), (await paged.GetValuesAsync(direction!, For("acme"))).Values.Sum(v => v.Count));
        Assert.Equal(CountOf("acme"), (await paged.LoadGroupedAsync(For("acme") with { GroupBy = ["direction"] })).Groups.Sum(g => g.Count));
        Assert.Equal(CountOf("acme"), (await paged.GetAggregatesAsync(For("acme"))).For("id")!.Count);
        Assert.Equal(20, (await keyset.LoadKeysetAsync(For("acme", size: 20))).Items.Count);
        Assert.Equal(CountOf("acme"), await keyset.CountUpToAsync(For("acme"), 1_000));
        var streamed = 0;
        await foreach (var _ in keyset.StreamAsync(For("acme")))
        {
            streamed++;
        }

        Assert.Equal(CountOf("acme"), streamed);
        Assert.Equal(Enumerable.Repeat("acme", 7), asked);
        await Assert.ThrowsAnyAsync<NpgsqlException>(async () => await paged.LoadAsync(For("globex")));
    }

    [PostgresFact]
    public async Task A_Choice_That_Fails_Fails_The_Call()
    {
        var source = new NpgsqlGridDataSource<Call>(
            static (_, _) => throw new InvalidOperationException("moving"), CallGrid.Map(), CallGrid.PagedOptions(), CallDatabase.ScopeToTenant);

        Assert.Equal("moving", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.LoadAsync(For("acme")))).Message);
    }

    [Fact]
    public void The_Database_Choice_Is_Required() =>
        Assert.Throws<ArgumentNullException>(() => new NpgsqlGridDataSource<Call>((NpgsqlGridDatabase)null!, CallGrid.Map(), CallGrid.PagedOptions()));
}
