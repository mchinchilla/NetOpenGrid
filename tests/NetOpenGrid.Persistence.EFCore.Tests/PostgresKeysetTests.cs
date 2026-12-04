using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

/// <summary>
/// The same walk as <see cref="KeysetPagingTests"/>, against a real PostgreSQL: the database whose
/// NULLs sort as the largest value, so the only one where <see cref="GridKeysetNulls.Largest"/>
/// (a bare ORDER BY on a nullable column) can be checked for real. Runs when
/// <c>NOG_TEST_POSTGRES</c> is set; it creates and drops the table <c>nog_test_calls</c>.
/// </summary>
public sealed class PostgresKeysetTests
{
    private static CallDb Open()
    {
        var db = new CallDb(new DbContextOptionsBuilder<CallDb>()
            .UseNpgsql(Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable))
            .Options);

        db.Database.ExecuteSqlRaw("DROP TABLE IF EXISTS nog_test_calls");
        db.GetService<IRelationalDatabaseCreator>().CreateTables();
        db.Calls.AddRange(CallData.Create());
        db.SaveChanges();
        db.ChangeTracker.Clear();
        return db;
    }

    private static SortDescriptor Asc(string field) => new(field, SortDirection.Ascending);

    private static SortDescriptor Desc(string field) => new(field, SortDirection.Descending);

    [PostgresFact]
    public async Task Walking_Forward_And_Back_Returns_Every_Row_Exactly_Once_On_PostgreSQL()
    {
        await using var db = Open();
        try
        {
            var rows = CallData.Create();
            SortDescriptor[][] sorts =
            [
                [],
                [Asc("duration")],
                [Desc("duration")],
                [Asc("note")],
                [Desc("note"), Asc("duration")],
                [Asc("destination")],
                [Desc("answered")],
                [Asc("direction"), Desc("note")],
                [Asc("startedAt")],
            ];

            foreach (var nulls in new[] { GridKeysetNulls.Largest, GridKeysetNulls.Explicit })
            {
                var options = CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(nulls));
                var source = new EFCoreGridDataSource<Call>(options, _ => ValueTask.FromResult<IQueryable<Call>>(db.Calls.AsNoTracking()));

                foreach (var sort in sorts)
                {
                    foreach (var size in new[] { 1, 7, 50 })
                    {
                        var query = new GridQuery(new PageRequest(1, size), sort, []);

                        // The database's own answer to the whole ORDER BY, in one go.
                        var whole = new List<long>();
                        await foreach (var call in source.StreamAsync(query))
                        {
                            whole.Add(call.Id);
                        }

                        Assert.Equal(rows.Count, whole.Count);

                        var forward = new List<List<long>>();
                        var page = await source.LoadKeysetAsync(query);
                        while (true)
                        {
                            forward.Add(page.Items.Select(static c => c.Id).ToList());
                            if (!page.Keyset!.HasNext)
                            {
                                break;
                            }

                            page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.NextCursor });
                            Assert.False(page.Keyset!.CursorRejected);
                        }

                        Assert.Equal(whole, forward.SelectMany(static p => p).ToList());

                        var backward = new List<List<long>> { forward[^1] };
                        while (page.Keyset!.HasPrevious)
                        {
                            page = await source.LoadKeysetAsync(query with { Cursor = page.Keyset.PreviousCursor });
                            backward.Add(page.Items.Select(static c => c.Id).ToList());
                        }

                        backward.Reverse();
                        Assert.Equal(forward, backward);
                    }
                }

                // Where the NULLs are, in the database's own words.
                var byDuration = new List<int?>();
                await foreach (var call in source.StreamAsync(new GridQuery(new PageRequest(1, 10), [Desc("duration")], [])))
                {
                    byDuration.Add(call.Duration);
                }

                Assert.Equal(nulls == GridKeysetNulls.Largest, byDuration[0] is null);
                Assert.Equal(nulls == GridKeysetNulls.Explicit, byDuration[^1] is null);
            }
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS nog_test_calls");
        }
    }

    /// <summary>
    /// The order a cursor is made for can be read inside the token, so a forger can keep it and change
    /// only the values, to ones of the right type that PostgreSQL will not take. SQLite binds anything;
    /// this has to be checked here.
    /// </summary>
    [PostgresFact]
    public async Task A_Forged_Cursor_The_Database_Refuses_Is_Answered_With_The_First_Page()
    {
        await using var db = Open();
        try
        {
            var options = CallGrid.Options();
            var source = new EFCoreGridDataSource<Call>(options, _ => ValueTask.FromResult<IQueryable<Call>>(db.Calls.AsNoTracking().Where(c => c.Tenant == "acme")));
            var row = CallData.Create()[5];

            async Task AssertFirstPageAsync(GridQuery query, params string?[] values)
            {
                var first = await source.LoadKeysetAsync(query);
                var plan = NetOpenGrid.Application.Keyset.GridKeysetPlan<Call>.Create(options, query)!;

                foreach (var backward in new[] { false, true })
                {
                    var forged = NetOpenGrid.Application.Keyset.GridKeysetCursor.Encode(backward, plan.Signature, values);
                    Assert.True(plan.TryReadCursor(forged, out _, out _), "the forged cursor must pass the type check to reach the database");

                    var page = await source.LoadKeysetAsync(query with { Cursor = forged });

                    Assert.True(page.Keyset!.CursorRejected);
                    Assert.False(page.Keyset.HasPrevious);
                    Assert.Equal(first.Items.Select(static c => c.Id), page.Items.Select(static c => c.Id));
                    Assert.All(page.Items, static c => Assert.Equal("acme", c.Tenant));
                }

                // The connection is still good for the next request.
                var again = await source.LoadKeysetAsync(query with { Cursor = first.Keyset!.NextCursor });
                Assert.False(again.Keyset!.CursorRejected);
                Assert.True(again.Keyset.HasPrevious);
            }

            var id = NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(row.Id);
            var utc = NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(row.StartedAt);
            Assert.Equal(DateTimeKind.Utc, row.StartedAt.Kind);

            // A timestamptz only takes UTC: the same instant marked as local or unspecified is refused.
            var byDefault = new GridQuery(new PageRequest(1, 10), [], []);
            await AssertFirstPageAsync(byDefault, NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(DateTime.SpecifyKind(row.StartedAt, DateTimeKind.Unspecified)), id);
            await AssertFirstPageAsync(byDefault, NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(DateTime.SpecifyKind(row.StartedAt, DateTimeKind.Local)), id);

            // PostgreSQL text cannot hold a NUL.
            var byDestination = new GridQuery(new PageRequest(1, 10), [Asc("destination")], []);
            await AssertFirstPageAsync(byDestination, "+502\05500", utc, id);
            await AssertFirstPageAsync(byDestination, "\0", utc, id);

            // Numbers at the edge of their type are just positions.
            var edge = await source.LoadKeysetAsync(byDefault with
            {
                Cursor = NetOpenGrid.Application.Keyset.GridKeysetCursor.Encode(
                    false,
                    NetOpenGrid.Application.Keyset.GridKeysetPlan<Call>.Create(options, byDefault)!.Signature,
                    [NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc)), NetOpenGrid.Application.Keyset.GridKeysetValueCodec.Format(long.MinValue)])
            });
            Assert.All(edge.Items, static c => Assert.Equal("acme", c.Tenant));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS nog_test_calls");
        }
    }

    [PostgresFact]
    public async Task ILike_And_Ranges_Run_On_PostgreSQL()
    {
        await using var db = Open();
        try
        {
            var rows = CallData.Create();
            var source = new EFCoreGridDataSource<Call>(CallGrid.Options(), _ => ValueTask.FromResult<IQueryable<Call>>(db.Calls.AsNoTracking()))
                .UseILike();

            var page = await source.LoadKeysetAsync(new GridQuery(
                new PageRequest(1, 500),
                [],
                [
                    new FilterDescriptor("note", FilterOperator.Contains, "NOTE 3"),
                    new FilterDescriptor("startedAt", FilterOperator.Between, "2026-03-01..2026-03-01"),
                    new FilterDescriptor("rings", FilterOperator.Between, "2..6"),
                    new FilterDescriptor("direction", FilterOperator.In, "[\"Inbound\",\"Outbound\"]"),
                ]));

            var expected = rows
                .Where(static c => c.Note == "note 3" && c.Rings is >= 2 and <= 6 && c.Direction != CallDirection.Internal)
                .Select(static c => c.Id).Order().ToList();

            Assert.NotEmpty(expected);
            Assert.Equal(expected, page.Items.Select(static c => c.Id).Order().ToList());

            var column = CallGrid.Options().Columns.Single(static c => c.Field == "destination");
            var values = await source.GetValuesAsync(column, GridQuery.Empty, new NetOpenGrid.Domain.Abstractions.GridValueListRequest("5516", 3));
            Assert.Equal("+5025516", Assert.Single(values.Values).Value);

            Assert.Equal(51, await source.CountUpToAsync(GridQuery.Empty, 50));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS nog_test_calls");
        }
    }
}
