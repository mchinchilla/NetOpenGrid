using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

/// <summary>
/// The SQL the Npgsql provider writes for the grid's queries, read with <c>ToQueryString()</c>:
/// no server is contacted. This is what PostgreSQL would run for a host on EF Core + Npgsql.
/// </summary>
public sealed class NpgsqlSqlShapeTests : IDisposable
{
    private readonly CallDb _db = new(new DbContextOptionsBuilder<CallDb>()
        .UseNpgsql("Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none")
        .Options);

    public void Dispose() => _db.Dispose();

    private static readonly Call Row = new()
    {
        Id = 4242,
        Tenant = "acme",
        StartedAt = new DateTime(2026, 3, 1, 8, 30, 0, DateTimeKind.Utc),
        Destination = "+50255001122",
        Note = "callback",
        Duration = 61,
        Rings = 3,
        Answered = true,
        Direction = CallDirection.Outbound
    };

    private IQueryable<Call> Calls => _db.Calls.AsNoTracking().Where(c => c.Tenant == "acme");

    private static EFCoreGridDataSource<Call> Source(GridOptions<Call> options) =>
        new(options, static _ => throw new InvalidOperationException("These tests only read SQL."));

    /// <summary>The statement without the parameter comments ToQueryString puts in front of it.</summary>
    private static string Statement(string sql) =>
        string.Join('\n', sql.Split('\n').Where(static line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal)));

    private static string OneLine(string sql) => Regex.Replace(Statement(sql), @"\s+", " ").Trim();

    private static string Cursor(GridOptions<Call> options, GridQuery query, bool backward) =>
        GridKeysetPlan<Call>.Create(options, query)!.CreateCursor(Row, backward);

    // ---- (a) keyset: seek predicate, no OFFSET, no COUNT -----------------------------------------

    [Fact]
    public void First_Page_Is_Ordered_And_Limited_Only()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], []);

        var sql = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());

        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("count(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"WHERE n\.""Tenant"" = 'acme' ORDER BY n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$", sql);
    }

    [Fact]
    public void Next_Page_Seeks_With_An_Index_Friendly_Predicate()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], []);
        query = query with { Cursor = Cursor(options, query, backward: false) };

        var raw = Source(options).BuildKeysetQuery(Calls, query).ToQueryString();
        var sql = OneLine(raw);

        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("count(", sql, StringComparison.OrdinalIgnoreCase);

        // The bound on the first key alone is what lets an index on (StartedAt DESC, Id DESC) start
        // the scan at the cursor; the OR that follows is the exact position.
        Assert.Matches(
            @"WHERE n\.""Tenant"" = 'acme' AND n\.""StartedAt"" <= (@\w+) AND \(n\.""StartedAt"" < \1 OR \(n\.""StartedAt"" = \1 AND n\.""Id"" < (@\w+)\)\) " +
            @"ORDER BY n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$",
            sql);

        // The cursor's values are parameters, never text in the statement.
        Assert.DoesNotContain("4242", Statement(raw), StringComparison.Ordinal);
        Assert.DoesNotContain("2026", Statement(raw), StringComparison.Ordinal);
    }

    [Fact]
    public void Previous_Page_Seeks_The_Other_Way_And_Reads_In_Reverse()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], []);
        query = query with { Cursor = Cursor(options, query, backward: true) };

        var sql = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());

        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(
            @"n\.""StartedAt"" >= (@\w+) AND \(n\.""StartedAt"" > \1 OR \(n\.""StartedAt"" = \1 AND n\.""Id"" > (@\w+)\)\) " +
            @"ORDER BY n\.""StartedAt"", n\.""Id"" LIMIT @\w+$",
            sql);
    }

    [Fact]
    public void Filters_And_Search_Stay_In_Front_Of_The_Seek()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(
            new PageRequest(1, 50),
            [],
            [new FilterDescriptor("answered", FilterOperator.Equals, "true")],
            Search: "5500");
        query = query with { Cursor = Cursor(options, query, backward: false) };

        var sql = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());

        Assert.Matches(
            @"WHERE n\.""Tenant"" = 'acme' AND n\.""Answered"" = @\w+ AND \(lower\(n\.""Destination""\) LIKE @\w+ ESCAPE '\\' OR lower\(n\.""Note""\) LIKE @\w+ ESCAPE '\\'\) AND n\.""StartedAt"" <= @\w+ AND \(",
            sql);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_User_Sort_Goes_First_And_The_Declared_Keys_Break_The_Ties()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [new SortDescriptor("destination", SortDirection.Ascending)], []);
        query = query with { Cursor = Cursor(options, query, backward: false) };

        var sql = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());

        Assert.Matches(
            @"n\.""Destination"" >= (@\w+) AND \(n\.""Destination"" > \1 OR \(n\.""Destination"" = \1 AND n\.""StartedAt"" < (@\w+)\) OR " +
            @"\(n\.""Destination"" = \1 AND n\.""StartedAt"" = \2 AND n\.""Id"" < @\w+\)\) " +
            @"ORDER BY \(SELECT 1\), n\.""Destination"", n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$",
            sql);

        // A string key may be NULL as far as the grid can tell, so in the default (Explicit) mode it
        // asks for "Destination IS NULL" first. The model says the column is required: EF Core drops
        // the IS NULL branches of the predicate and folds the order term to a constant, which Npgsql
        // writes as (SELECT 1). PostgreSQL discards a constant sort key and walks the index on
        // (tenant, destination, started_at DESC, id DESC) with no Sort node (checked with EXPLAIN).
        Assert.DoesNotContain("IS NULL", sql, StringComparison.Ordinal);

        // Declared as the database sorts them, nothing is asked about NULLs at all.
        var native = CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(GridKeysetNulls.Largest));
        var plain = OneLine(Source(native).BuildKeysetQuery(Calls, new GridQuery(new PageRequest(1, 50), [new SortDescriptor("destination", SortDirection.Ascending)], [])).ToQueryString());
        Assert.Matches(@"ORDER BY n\.""Destination"", n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$", plain);

        // In either mode a text key ascending is read as values and then NULLs: the grid cannot see
        // that the column is required, so a page that runs out of values asks once for NULLs.
        var byDestination = new GridQuery(new PageRequest(1, 50), [new SortDescriptor("destination", SortDirection.Ascending)], []);
        Assert.Equal(2, Source(native).BuildKeysetQueries(Calls, byDestination with { Cursor = Cursor(native, byDestination, false) }).Count);
        Assert.Equal(2, Source(options).BuildKeysetQueries(Calls, byDestination with { Cursor = Cursor(options, byDestination, false) }).Count);
    }

    [Fact]
    public void Explicit_Nulls_Order_By_The_Null_Flag_First()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [new SortDescriptor("duration", SortDirection.Descending)], []);

        var first = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());
        Assert.Matches(@"ORDER BY n\.""Duration"" IS NULL, n\.""Duration"" DESC, n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT", first);

        // Past a value: the smaller values, and then the NULLs (they are last). Two stretches of the
        // index, so two queries, each a plain range: no "OR ... IS NULL" for the planner to give up on.
        var next = Source(options).BuildKeysetQueries(Calls, query with { Cursor = Cursor(options, query, false) })
            .Select(static q => OneLine(q.ToQueryString()))
            .ToList();

        Assert.Equal(2, next.Count);
        Assert.Matches(
            @"AND n\.""Duration"" <= (@\w+) AND \(n\.""Duration"" < \1 OR \(n\.""Duration"" = \1 AND n\.""StartedAt"" < (@\w+)\) OR " +
            @"\(n\.""Duration"" = \1 AND n\.""StartedAt"" = \2 AND n\.""Id"" < @\w+\)\) ORDER BY",
            next[0]);
        Assert.DoesNotMatch(@"WHERE.*IS NULL.*ORDER BY", next[0]);
        Assert.Matches(@"WHERE n\.""Tenant"" = 'acme' AND n\.""Duration"" IS NULL ORDER BY n\.""Duration"" IS NULL, n\.""Duration"" DESC, n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$", next[1]);

        // Past a NULL only NULLs are left: one query, the position among them decided by the other keys.
        var atNull = new Call { Id = 7, StartedAt = Row.StartedAt, Duration = null };
        var cursor = GridKeysetPlan<Call>.Create(options, query)!.CreateCursor(atNull, backward: false);
        var afterNull = Source(options).BuildKeysetQueries(Calls, query with { Cursor = cursor });
        Assert.Matches(
            @"AND n\.""Duration"" IS NULL AND \(\(n\.""Duration"" IS NULL AND n\.""StartedAt"" < (@\w+)\) OR \(n\.""Duration"" IS NULL AND n\.""StartedAt"" = \1 AND n\.""Id"" < @\w+\)\)",
            OneLine(Assert.Single(afterNull).ToQueryString()));

        // Going back from a NULL the NULLs come first: those before the cursor, then every value.
        var back = GridKeysetPlan<Call>.Create(options, query)!.CreateCursor(atNull, backward: true);
        var beforeNull = Source(options).BuildKeysetQueries(Calls, query with { Cursor = back })
            .Select(static q => OneLine(q.ToQueryString()))
            .ToList();
        Assert.Equal(2, beforeNull.Count);
        Assert.Matches(@"AND n\.""Duration"" IS NULL AND \(n\.""StartedAt"" > (@\w+) OR \(n\.""StartedAt"" = \1 AND n\.""Id"" > @\w+\)\) ORDER BY", beforeNull[0]);
        Assert.Matches(@"WHERE n\.""Tenant"" = 'acme' AND n\.""Duration"" IS NOT NULL ORDER BY n\.""Duration"" IS NULL DESC, n\.""Duration"", n\.""StartedAt"", n\.""Id"" LIMIT @\w+$", beforeNull[1]);
    }

    [Fact]
    public void Native_Nulls_Order_By_The_Column_Alone()
    {
        // PostgreSQL sorts NULL as the largest value: declared so, the ORDER BY is the bare column
        // and a plain index on it serves the page.
        var options = CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(GridKeysetNulls.Largest));
        var query = new GridQuery(new PageRequest(1, 50), [new SortDescriptor("duration", SortDirection.Ascending)], []);

        var first = OneLine(Source(options).BuildKeysetQuery(Calls, query).ToQueryString());
        Assert.Matches(@"ORDER BY n\.""Duration"", n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT", first);
        Assert.DoesNotContain("IS NULL", first, StringComparison.Ordinal);

        // Ascending with NULLs last: past a value come the larger values (a range of the index), and
        // only if they do not fill the page, the NULLs.
        var next = Source(options).BuildKeysetQueries(Calls, query with { Cursor = Cursor(options, query, false) })
            .Select(static q => OneLine(q.ToQueryString()))
            .ToList();

        Assert.Equal(2, next.Count);
        Assert.Matches(@"AND n\.""Duration"" >= (@\w+) AND \(n\.""Duration"" > \1 OR \(n\.""Duration"" = \1 AND", next[0]);
        Assert.DoesNotContain("IS NULL", next[0], StringComparison.Ordinal);
        Assert.Matches(@"WHERE n\.""Tenant"" = 'acme' AND n\.""Duration"" IS NULL ORDER BY n\.""Duration"", n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$", next[1]);

        // Descending, NULLs come first: past a value only smaller values remain. One query.
        var descending = query with { Sorts = [new SortDescriptor("duration", SortDirection.Descending)] };
        var after = Source(options).BuildKeysetQueries(Calls, descending with { Cursor = Cursor(options, descending, false) });
        var only = OneLine(Assert.Single(after).ToQueryString());
        Assert.Matches(@"n\.""Duration"" <= (@\w+) AND \(n\.""Duration"" < \1 OR \(n\.""Duration"" = \1 AND", only);
        Assert.DoesNotContain("IS NULL", only, StringComparison.Ordinal);
    }

    /// <summary>What a host usually hands the grid: not the entity, a row projected from it.</summary>
    private sealed class CallRow
    {
        public long Id { get; init; }
        public DateTime Started { get; init; }
        public string Number { get; init; } = string.Empty;
        public int? Seconds { get; init; }
        public bool Billable { get; init; }
    }

    [Fact]
    public void A_Projected_Query_Seeks_On_The_Base_Columns_Without_A_Subquery()
    {
        var options = new NetOpenGrid.Application.Builders.GridOptionsBuilder<CallRow>()
            .WithId("rows")
            .WithKeysetPaging(k => k.Descending(r => r.Started).Descending(r => r.Id))
            .AddColumn(r => r.Id, c => c.Filterable(false))
            .AddColumn(r => r.Started, c => c.WithRangeFilter())
            .AddColumn(r => r.Number, c => c.Searchable())
            .AddColumn(r => r.Seconds)
            .AddColumn(r => r.Billable)
            .Build();

        var projected = _db.Calls.AsNoTracking()
            .Where(c => c.Tenant == "acme")
            .Select(c => new CallRow { Id = c.Id, Started = c.StartedAt, Number = c.Destination, Seconds = c.Duration, Billable = c.Answered && c.Rings > 0 });

        var source = new EFCoreGridDataSource<CallRow>(options, static _ => throw new InvalidOperationException("These tests only read SQL."));
        var query = new GridQuery(
            new PageRequest(1, 50),
            [],
            [new FilterDescriptor("started", FilterOperator.Between, "2026-03-01..2026-03-31")],
            Search: "5500");
        var plan = GridKeysetPlan<CallRow>.Create(options, query)!;
        var cursor = plan.CreateCursor(new CallRow { Id = 4242, Started = Row.StartedAt }, backward: false);

        var sql = OneLine(source.BuildKeysetQuery(projected, query with { Cursor = cursor }).ToQueryString());

        // One SELECT over the table: the projection is not wrapped, and every predicate is on its columns.
        Assert.Single(Regex.Matches(sql, @"\bSELECT\b"));
        Assert.Single(Regex.Matches(sql, @"\bFROM\b"));
        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("count(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(
            @"WHERE n\.""Tenant"" = 'acme' AND n\.""StartedAt"" >= @\w+ AND n\.""StartedAt"" < @\w+ AND lower\(n\.""Destination""\) LIKE @\w+ ESCAPE '\\' " +
            @"AND n\.""StartedAt"" <= (@\w+) AND \(n\.""StartedAt"" < \1 OR \(n\.""StartedAt"" = \1 AND n\.""Id"" < @\w+\)\) " +
            @"ORDER BY n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$",
            sql);

        // Sorted by a projected, computed column: still the table's own expression, no client evaluation.
        var bySeconds = new GridQuery(new PageRequest(1, 50), [new SortDescriptor("seconds", SortDirection.Ascending)], []);
        var sorted = OneLine(source.BuildKeysetQuery(projected, bySeconds).ToQueryString());
        Assert.Matches(@"ORDER BY n\.""Duration"" IS NULL, n\.""Duration"", n\.""StartedAt"" DESC, n\.""Id"" DESC LIMIT @\w+$", sorted);
        Assert.Single(Regex.Matches(sorted, @"\bFROM\b"));
    }

    // ---- filters ---------------------------------------------------------------------------------

    [Fact]
    public void Text_Filters_Use_Lower_Like_With_The_Pattern_As_A_Parameter()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], [new FilterDescriptor("destination", FilterOperator.Contains, "50%_x\\")]);

        var raw = Source(options).BuildFilteredQuery(Calls, query).ToQueryString();

        Assert.Contains(@"lower(n.""Destination"") LIKE @", OneLine(raw), StringComparison.Ordinal);
        Assert.Contains(@"ESCAPE '\'", OneLine(raw), StringComparison.Ordinal);
        Assert.DoesNotContain("50", Statement(raw), StringComparison.Ordinal);

        // What the user typed is data: % _ and \ are escaped inside the pattern.
        Assert.Contains(@"%50\%\_x\\%", raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FilterOperator.Contains, @"%Ab\%c%")]
    [InlineData(FilterOperator.StartsWith, @"Ab\%c%")]
    [InlineData(FilterOperator.EndsWith, @"%Ab\%c")]
    public void ILike_Compares_The_Column_As_It_Is(FilterOperator op, string pattern)
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], [new FilterDescriptor("destination", op, "Ab%c")], Search: "X_y");

        var raw = Source(options).UseILike().BuildFilteredQuery(Calls, query).ToQueryString();
        var sql = OneLine(raw);

        Assert.Matches(@"n\.""Destination"" ILIKE @\w+ ESCAPE '\\' AND \(n\.""Destination"" ILIKE @\w+ ESCAPE '\\' OR n\.""Note"" ILIKE @\w+ ESCAPE '\\'\)", sql);
        Assert.DoesNotContain("lower(", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("Ab", Statement(raw), StringComparison.Ordinal);
        Assert.Contains(pattern, raw, StringComparison.Ordinal);
        Assert.Contains(@"%X\_y%", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Date_Range_Is_Two_Parameters_And_Covers_Its_Last_Day()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(new PageRequest(1, 50), [], [new FilterDescriptor("startedAt", FilterOperator.Between, "2026-03-01..2026-03-31")]);

        var raw = Source(options).BuildFilteredQuery(Calls, query).ToQueryString();

        // The upper end is a plain date on a date-and-time column: "before the next day".
        Assert.Matches(@"n\.""StartedAt"" >= @\w+ AND n\.""StartedAt"" < @\w+", OneLine(raw));
        Assert.DoesNotContain("2026", Statement(raw), StringComparison.Ordinal);
        Assert.Contains("2026-03-01T00:00:00", raw, StringComparison.Ordinal);
        Assert.Contains("2026-04-01T00:00:00", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void A_Number_Range_Is_Inclusive_And_May_Be_Open()
    {
        var options = CallGrid.Options();
        var source = Source(options);

        var both = OneLine(source.BuildFilteredQuery(Calls, Filtered("rings", "2..5")).ToQueryString());
        Assert.Matches(@"n\.""Rings"" >= @\w+ AND n\.""Rings"" <= @\w+", both);

        var from = OneLine(source.BuildFilteredQuery(Calls, Filtered("rings", "2..")).ToQueryString());
        Assert.Matches(@"n\.""Rings"" >= @\w+$", from);

        var to = OneLine(source.BuildFilteredQuery(Calls, Filtered("rings", "..5")).ToQueryString());
        Assert.Matches(@"n\.""Rings"" <= @\w+$", to);

        static GridQuery Filtered(string field, string range) =>
            new(new PageRequest(1, 50), [], [new FilterDescriptor(field, FilterOperator.Between, range)]);
    }

    [Fact]
    public void A_Multi_Select_Is_One_Array_Parameter()
    {
        var options = CallGrid.Options();
        var query = new GridQuery(
            new PageRequest(1, 50),
            [],
            [
                new FilterDescriptor("direction", FilterOperator.In, "[\"Inbound\",\"Internal\"]"),
                new FilterDescriptor("note", FilterOperator.In, "[\"Callback\",\"VIP\"]"),
            ]);

        var raw = Source(options).BuildFilteredQuery(Calls, query).ToQueryString();
        var sql = OneLine(raw);

        Assert.Matches(@"n\.""Direction"" = ANY \(@\w+\)", sql);
        Assert.Matches(@"lower\(n\.""Note""\) = ANY \(@\w+\)", sql);
        Assert.DoesNotContain("callback", Statement(raw), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UseILike_Without_The_Npgsql_Provider_Would_Fail_At_Startup_Not_At_The_First_Search()
    {
        // The provider is referenced here, so the call succeeds; what matters is that it is checked
        // when the source is configured.
        var source = Source(CallGrid.Options()).UseILike();
        Assert.Equal(EFGridTextMatch.ILike, source.TextMatch);
    }
}
