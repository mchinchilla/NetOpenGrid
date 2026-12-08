using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Engine;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// Totals of a keyset grid: one aggregate query over the filtered set, whatever page the cursor points at.
/// The source here is a custom one, so what the runtime asks it is visible: the page query carries the
/// cursor, the aggregate query never does.
/// </summary>
public class KeysetTotalsTests
{
    private sealed record Entry(int Id, string Kind, decimal Amount);

    private static readonly Entry[] Entries = Enumerable.Range(1, 30)
        .Select(static i => new Entry(i, i % 3 == 0 ? "a" : "b", i))
        .ToArray();

    [Fact]
    public async Task Aggregates_Are_Asked_Without_The_Cursor()
    {
        var (runtime, source) = Build();

        var rows = await runtime.RenderRowsAsync(Values(("cursor", "any-cursor"), ("pageSize", "5")));

        Assert.Equal("any-cursor", Assert.Single(source.PageQueries).Cursor);
        var aggregate = Assert.Single(source.AggregateQueries);
        Assert.Null(aggregate.Cursor);
        Assert.Equal(Assert.Single(source.PageQueries).Filters, aggregate.Filters);

        // The footer is the whole set (30 rows, sum 465), not the five rows of the page.
        var footer = Regex.Matches(rows.Html, "<tr.*?</tr>", RegexOptions.Singleline)[^1].Value;
        Assert.Contains("agg-total-footer", footer);
        Assert.Contains(">465<", footer);
        Assert.Contains(">30<", footer);
    }

    [Fact]
    public async Task Totals_Follow_The_Filter_On_A_Page_Reached_By_Cursor()
    {
        var (runtime, source) = Build();

        var rows = await runtime.RenderRowsAsync(Values(("cursor", "any-cursor"), ("filter", "kind:equals:a")));

        Assert.Null(Assert.Single(source.AggregateQueries).Cursor);
        var footer = Regex.Matches(rows.Html, "<tr.*?</tr>", RegexOptions.Singleline)[^1].Value;
        Assert.Contains(">10<", footer);                         // the ten "a" entries
        Assert.Contains(">165<", footer);                        // 3 + 6 + ... + 30
    }

    [Fact]
    public async Task The_First_Render_Of_The_Page_Has_The_Totals_Too()
    {
        var (runtime, source) = Build();

        var html = await runtime.RenderFragmentAsync(Values(("cursor", "any-cursor")));

        Assert.Null(Assert.Single(source.AggregateQueries).Cursor);
        Assert.Contains("agg-total-footer", html);
        Assert.Contains(">465<", html);
    }

    [Fact]
    public async Task Keyset_With_An_Invalid_Filter_Renders_No_Totals()
    {
        var (runtime, source) = Build();

        var rows = await runtime.RenderRowsAsync(Values(("filter", "id:equals:not-a-number")));

        Assert.Empty(source.PageQueries);                        // matches nothing: the source is not asked
        Assert.Empty(source.AggregateQueries);
        Assert.DoesNotContain("agg-row", rows.Html);
        Assert.Equal(["id"], rows.InvalidFilters);
    }

    [Fact]
    public async Task Keyset_With_Nothing_Matching_Renders_No_Totals()
    {
        var (runtime, source) = Build();

        var rows = await runtime.RenderRowsAsync(Values(("filter", "kind:equals:zzz")));

        Assert.Single(source.PageQueries);
        Assert.Empty(source.AggregateQueries);
        Assert.DoesNotContain("agg-row", rows.Html);
    }

    private static (IGridRuntime Runtime, RecordingSource Source) Build()
    {
        RecordingSource? source = null;
        var services = new ServiceCollection();
        services.AddNetOpenGrid().AddGrid<Entry>(
            "entries",
            options => options
                .WithKeysetPaging(k => k.Ascending(e => e.Id))
                .WithAggregateRows(GridAggregateRows.Footer)
                .AddColumn(e => e.Id)
                .AddColumn(e => e.Kind, c => c.Aggregate(GridAggregate.Count))
                .AddColumn(e => e.Amount, c => c.Aggregate(GridAggregate.Sum)),
            (_, options) => source = new RecordingSource(options));
        var runtime = services.BuildServiceProvider().GetRequiredKeyedService<IGridRuntime>("entries");
        return (runtime, source!);
    }

    private static GridRequestValues Values(params (string Key, string Value)[] pairs) =>
        new(pairs.Select(static p => new KeyValuePair<string, IReadOnlyList<string>>(p.Key, [p.Value])));

    /// <summary>A keyset source of its own: it pages by cursor however it likes and records what it was asked.</summary>
    private sealed class RecordingSource(GridOptions<Entry> options)
        : IGridDataSource<Entry>, IGridKeysetSource<Entry>, IGridAggregateSource<Entry>
    {
        public List<GridQuery> PageQueries { get; } = [];

        public List<GridQuery> AggregateQueries { get; } = [];

        public ValueTask<PageResult<Entry>> LoadAsync(GridQuery query, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("A keyset grid never pages by number.");

        public ValueTask<PageResult<Entry>> LoadKeysetAsync(GridQuery query, CancellationToken cancellationToken = default)
        {
            PageQueries.Add(query);
            var page = Filtered(query).Skip(query.Cursor is null ? 0 : 5).Take(query.Paging.PageSize).ToArray();
            return ValueTask.FromResult(new PageResult<Entry>(page, page.Length, 1, query.Paging.PageSize)
            {
                Keyset = new GridKeysetPage(query.Cursor is not null, page.Length > 0, "prev", "next")
            });
        }

        public ValueTask<GridAggregates> GetAggregatesAsync(GridQuery query, CancellationToken cancellationToken = default)
        {
            AggregateQueries.Add(query);
            return ValueTask.FromResult(GridAggregator.Compute(Filtered(query), options.AggregateColumns));
        }

        private static IEnumerable<Entry> Filtered(GridQuery query) =>
            query.Filters.Aggregate(Entries.AsEnumerable(), static (rows, f) => f.Field == "kind" ? rows.Where(e => e.Kind == f.Value) : rows);
    }
}
