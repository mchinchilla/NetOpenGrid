using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.GridQuerying;
using Npgsql;
using Xunit;

namespace NetOpenGrid.Persistence.Npgsql.Tests;

/// <summary>
/// The SQL text of keyset paging, without a database (these run where PostgreSQL is not available):
/// the order spells out its NULLs, the default order is one index range with its bound, a nullable
/// first key reads in two segments, and every cursor value is a parameter.
/// </summary>
public sealed class NpgsqlKeysetSqlTests
{
    private static GridQuery Query(params SortDescriptor[] sorts) => new(new PageRequest(1, 10), sorts, []);

    private static (GridKeysetPlan<Call> Plan, IReadOnlyDictionary<string, string> Sql) Plan(GridOptions<Call> options, GridQuery query) =>
        (GridKeysetPlan<Call>.Create(options, query)!, NpgsqlGridKeyset.ResolveParts(CallGrid.Map(), options));

    private static GridOptions<Call> Options(GridKeysetNulls nulls = GridKeysetNulls.Explicit) =>
        CallGrid.Options(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).NullsSortAs(nulls));

    [Fact]
    public void The_Default_Order_Is_The_Declared_Keys_Without_Null_Clauses()
    {
        var (plan, sql) = Plan(Options(), Query());

        Assert.Equal("ORDER BY c.started_at DESC, c.id DESC", NpgsqlGridKeyset.OrderBy(plan, sql, backward: false));
        Assert.Equal("ORDER BY c.started_at ASC, c.id ASC", NpgsqlGridKeyset.OrderBy(plan, sql, backward: true));
    }

    [Theory]
    [InlineData(GridKeysetNulls.Explicit, "c.duration ASC NULLS LAST", "c.duration DESC NULLS FIRST")]
    [InlineData(GridKeysetNulls.Largest, "c.duration ASC NULLS LAST", "c.duration DESC NULLS FIRST")]
    [InlineData(GridKeysetNulls.Smallest, "c.duration ASC NULLS FIRST", "c.duration DESC NULLS LAST")]
    public void A_Nullable_Column_Spells_Out_Where_Its_Nulls_Go(GridKeysetNulls nulls, string forward, string backward)
    {
        var (plan, sql) = Plan(Options(nulls), Query(new SortDescriptor("duration")));

        Assert.StartsWith("ORDER BY " + forward + ",", NpgsqlGridKeyset.OrderBy(plan, sql, backward: false), StringComparison.Ordinal);
        Assert.StartsWith("ORDER BY " + backward + ",", NpgsqlGridKeyset.OrderBy(plan, sql, backward: true), StringComparison.Ordinal);
    }

    [Fact]
    public void The_Default_Order_Seeks_In_One_Bounded_Range()
    {
        var (plan, sql) = Plan(Options(), Query());
        var row = CallData.Create()[0];
        var parameters = new List<NpgsqlParameter>();

        var segments = NpgsqlGridKeyset.Seek(plan, sql, [row.StartedAt, row.Id], backward: false, parameters);

        var segment = Assert.Single(segments);
        // The loose bound first (where an index scan starts), then the exact position.
        Assert.Equal("(c.started_at <= @k0 AND (c.started_at < @k0 OR (c.started_at = @k0 AND c.id < @k1)))", segment);
        Assert.Equal(["@k0", "@k1"], parameters.Select(static p => p.ParameterName));
        Assert.Equal(row.StartedAt, parameters[0].Value);
    }

    [Fact]
    public void A_Nullable_First_Key_Reads_Its_Values_Then_Its_Nulls()
    {
        var (plan, sql) = Plan(Options(), Query(new SortDescriptor("duration")));
        var parameters = new List<NpgsqlParameter>();

        var segments = NpgsqlGridKeyset.Seek(plan, sql, [3, CallData.Start, 7L], backward: false, parameters);

        Assert.Equal(2, segments.Count);
        Assert.StartsWith("(c.duration >= @k0 AND ", segments[0], StringComparison.Ordinal);
        Assert.Equal("c.duration IS NULL", segments[1]);
    }

    [Fact]
    public void A_Cursor_Among_Trailing_Nulls_Stays_Among_Them()
    {
        var (plan, sql) = Plan(Options(), Query(new SortDescriptor("duration")));
        var parameters = new List<NpgsqlParameter>();

        var segment = Assert.Single(NpgsqlGridKeyset.Seek(plan, sql, [null, CallData.Start, 7L], backward: false, parameters));

        Assert.StartsWith("(c.duration IS NULL AND ", segment, StringComparison.Ordinal);
        Assert.Equal(["@k1", "@k2"], parameters.Select(static p => p.ParameterName));
    }

    [Fact]
    public void A_Boolean_Key_Is_Compared_By_Equality()
    {
        var (plan, sql) = Plan(Options(), Query(new SortDescriptor("answered")));
        var parameters = new List<NpgsqlParameter>();

        var segment = Assert.Single(NpgsqlGridKeyset.Seek(plan, sql, [false, CallData.Start, 7L], backward: false, parameters));

        // Past false there is only true; no bound on a boolean (false < true has no index range worth it).
        Assert.Equal(
            "((c.answered = TRUE OR (c.answered = @k0 AND c.started_at < @k1)) OR ((c.answered = @k0 AND c.started_at = @k1) AND c.id < @k2))",
            segment);
    }

    [Fact]
    public void An_Enum_Cursor_Value_Is_Bound_As_Its_Number()
    {
        var (plan, sql) = Plan(Options(), Query(new SortDescriptor("direction")));
        var parameters = new List<NpgsqlParameter>();

        NpgsqlGridKeyset.Seek(plan, sql, [CallDirection.Outbound, CallData.Start, 7L], backward: false, parameters);

        Assert.Equal(1, parameters[0].Value);
    }
}
