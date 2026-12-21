using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Engine;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;

namespace NetOpenGrid.Persistence;

/// <summary>
/// EF Core data source: composes Where/OrderBy/Skip/Take on the consumer's
/// IQueryable&lt;T&gt; (full SQL push-down) using the same column definitions,
/// operator whitelist and invariant parsing rules as the in-memory pipeline.
/// <para>
/// A grid configured with <c>WithKeysetPaging</c> is paged by keyset instead
/// (<see cref="LoadKeysetAsync"/>): no OFFSET, no exact count. Exports read the filtered set as one
/// stream (<see cref="StreamAsync"/>), and value lists are searched, ordered and limited in SQL.
/// </para>
/// </summary>
public sealed class EFCoreGridDataSource<T> :
    IGridDataSource<T>,
    IGridValueCountSource<T>,
    IGridValueSearchSource<T>,
    IGridGroupingSource<T>,
    IGridAggregateSource<T>,
    IGridKeysetSource<T>,
    IGridStreamingSource<T>
    where T : class
{
    private readonly GridOptions<T> _options;
    private readonly IServiceProvider? _serviceProvider;
    private readonly Func<IServiceProvider, IQueryable<T>>? _scopedQueryFactory;
    private readonly Func<CancellationToken, ValueTask<IQueryable<T>>>? _queryFactory;
    private readonly Func<GridRequestContext, IQueryable<T>>? _requestQueryFactory;
    private readonly EFGridAggregateProjection<T>? _aggregates;
    private EFGridTextMatch _textMatch = EFGridTextMatch.LowerLike;

    /// <summary>Scoped-friendly constructor: resolves DbContext per request from a new scope.</summary>
    public EFCoreGridDataSource(GridOptions<T> options, IServiceProvider serviceProvider, Func<IServiceProvider, IQueryable<T>> scopedQueryFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(scopedQueryFactory);
        _options = options;
        _serviceProvider = serviceProvider;
        _scopedQueryFactory = scopedQueryFactory;
        ValidateColumns(options);
        _aggregates = EFGridAggregateProjection<T>.TryCreate(options.AggregateColumns);
    }

    /// <summary>Direct constructor (tests, pre-built query providers).</summary>
    public EFCoreGridDataSource(GridOptions<T> options, Func<CancellationToken, ValueTask<IQueryable<T>>> queryFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(queryFactory);
        _options = options;
        _queryFactory = queryFactory;
        ValidateColumns(options);
        _aggregates = EFGridAggregateProjection<T>.TryCreate(options.AggregateColumns);
    }

    private EFCoreGridDataSource(GridOptions<T> options, Func<GridRequestContext, IQueryable<T>> requestQueryFactory)
    {
        _options = options;
        _requestQueryFactory = requestQueryFactory;
        ValidateColumns(options);
        _aggregates = EFGridAggregateProjection<T>.TryCreate(options.AggregateColumns);
    }

    /// <summary>
    /// A source whose query is built for each request from the request itself: its own services
    /// (<c>HttpContext.RequestServices</c>, so the host's scoped <c>DbContext</c> with whatever the
    /// request's middleware resolved, such as the tenant) and the grid's context parameters
    /// (<c>WithContextParameters</c>), which come from the route.
    /// <code>
    /// (_, opts) =&gt; EFCoreGridDataSource&lt;Rate&gt;.ForRequest(opts, ctx =&gt;
    ///     ctx.Services.GetRequiredService&lt;AppDb&gt;().Rates
    ///         .AsNoTracking()
    ///         .Where(r =&gt; r.PlanId == Guid.Parse(ctx["planId"])))
    /// </code>
    /// No scope is opened here: the queries run on the request's own <c>DbContext</c>, one after
    /// another. Calling the grid without a request (values with no services) is a configuration error.
    /// </summary>
    public static EFCoreGridDataSource<T> ForRequest(GridOptions<T> options, Func<GridRequestContext, IQueryable<T>> queryFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(queryFactory);
        return new EFCoreGridDataSource<T>(options, queryFactory);
    }

    /// <summary>
    /// Matches text with PostgreSQL's <c>column ILIKE @pattern ESCAPE '\'</c> instead of
    /// <c>lower(column) LIKE @pattern</c>: contains, starts-with, ends-with, equals, the quick search
    /// and the value list's search. Needs the Npgsql EF Core provider; throws right away without it.
    /// </summary>
    public EFCoreGridDataSource<T> UseILike()
    {
        EFGridExpressionTranslator.EnsureILikeAvailable();
        _textMatch = EFGridTextMatch.ILike;
        return this;
    }

    /// <summary>How text is matched (<see cref="UseILike"/> switches it).</summary>
    public EFGridTextMatch TextMatch => _textMatch;

    public async ValueTask<PageResult<T>> LoadAsync(GridQuery query, CancellationToken cancellationToken = default)
    {
        await using var lease = await OpenAsync(query, cancellationToken);
        return await ExecuteAsync(lease.Source, query, cancellationToken);
    }

    /// <summary>
    /// Keyset page: <c>WHERE &lt;filters&gt; AND &lt;rows past the cursor&gt; ORDER BY &lt;order&gt; LIMIT size + 1</c>.
    /// The extra row only tells whether there is a next page. No OFFSET; the only count is the
    /// bounded one of <c>WithCountCap</c>, when the grid asks for it.
    /// <para>
    /// The cursor is checked against the order of this request and the types of its keys. One that
    /// fails (tampered, cut, made for another sort) is dropped and the first page is returned, with
    /// <see cref="GridKeysetPage.CursorRejected"/> set; so is one whose values pass that check and the
    /// database then refuses. A cursor is only ever one more AND on top of the filtered query, so no
    /// cursor can reach a row the filters and the base query leave out.
    /// </para>
    /// </summary>
    public async ValueTask<PageResult<T>> LoadKeysetAsync(GridQuery query, CancellationToken cancellationToken = default)
    {
        var plan = GridKeysetPlan<T>.Create(_options, query)
            ?? throw new GridConfigurationException($"Grid '{_options.Id}' has no keyset paging. Call WithKeysetPaging(...) on its options.");

        await using var lease = await OpenAsync(query, cancellationToken);

        var size = NormalizePaging(query, _options).PageSize;
        var filtered = ApplyFilters(lease.Source, query);

        var hasCursor = plan.TryReadCursor(query.Cursor, out var backward, out var cursor);
        var rejected = !hasCursor && !string.IsNullOrEmpty(query.Cursor);

        List<T> rows;
        try
        {
            rows = await ReadKeysetAsync(filtered, plan, hasCursor ? cursor : null, backward, size + 1, cancellationToken);
        }
        catch (Exception ex) when (hasCursor && ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // The cursor's values had the right types and the database still would not take them: a
            // forged token keeps the signature and changes a value into one the column cannot hold (a
            // local time for a timestamptz, a NUL inside a text). Whatever the cursor holds must not
            // fail the request, so the page is read again without it. A fault that is not the
            // cursor's fails this second read too and is thrown from there.
            hasCursor = false;
            backward = false;
            rejected = true;
            rows = await ReadKeysetAsync(filtered, plan, null, false, size + 1, cancellationToken);
        }

        var more = rows.Count > size;
        if (more)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        bool hasPrevious;
        bool hasNext;

        if (hasCursor && (rows.Count == 0 || (backward && !more && rows.Count < size)))
        {
            // The rows this cursor pointed at are gone (deleted, or filtered out since), or going back
            // ran into the start with less than a page. Show the first page instead of a stub.
            rows = await ReadKeysetAsync(filtered, plan, null, false, size + 1, cancellationToken);
            hasNext = rows.Count > size;
            if (hasNext)
            {
                rows.RemoveAt(rows.Count - 1);
            }

            hasPrevious = false;
        }
        else if (hasCursor && backward)
        {
            rows.Reverse();
            hasPrevious = more;
            hasNext = true;     // the row the cursor came from
        }
        else
        {
            hasPrevious = hasCursor;
            hasNext = more;
        }

        var total = rows.Count;
        var capped = false;
        var countKind = hasPrevious || hasNext ? GridKeysetCount.Unknown : GridKeysetCount.Exact;

        if (_options.Keyset!.CountCap is { } cap && countKind != GridKeysetCount.Exact)
        {
            total = await filtered.Take(cap + 1).CountAsync(cancellationToken);
            capped = total > cap;
            countKind = GridKeysetCount.Bounded;
        }

        return new PageResult<T>(rows, total, PageRequest.FirstPage, size)
        {
            TotalCountIsCapped = capped,
            Keyset = new GridKeysetPage(
                hasPrevious,
                hasNext,
                hasPrevious && rows.Count > 0 ? plan.CreateCursor(rows[0], backward: true) : null,
                hasNext && rows.Count > 0 ? plan.CreateCursor(rows[^1], backward: false) : null,
                countKind)
            {
                CursorRejected = rejected
            }
        };
    }

    /// <summary>
    /// Up to <paramref name="take"/> rows past the cursor. One query; two when the first key is
    /// nullable and the page runs from its values into its NULLs (or the other way): each is then a
    /// range an index starts from, and the second only runs if the first did not fill the page.
    /// </summary>
    private static async ValueTask<List<T>> ReadKeysetAsync(
        IQueryable<T> filtered,
        GridKeysetPlan<T> plan,
        object?[]? cursor,
        bool backward,
        int take,
        CancellationToken cancellationToken)
    {
        var rows = new List<T>();

        foreach (var segment in EFGridKeyset<T>.Segments(filtered, plan, cursor, backward))
        {
            if (rows.Count >= take)
            {
                break;
            }

            rows.AddRange(await segment.Take(take - rows.Count).ToListAsync(cancellationToken));
        }

        return rows;
    }

    /// <summary>
    /// The whole filtered set in the request's order, read from the database as the rows are
    /// consumed (<c>AsAsyncEnumerable</c>): one query, no paging and nothing buffered here. The
    /// scope, when this source opens one, lives until the enumeration ends.
    /// </summary>
    public async IAsyncEnumerable<T> StreamAsync(GridQuery query, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await using var lease = await OpenAsync(query, cancellationToken);

        var filtered = ApplyFilters(lease.Source, query);
        var ordered = GridKeysetPlan<T>.Create(_options, query) is { } plan
            ? EFGridKeyset<T>.Order(filtered, plan, backward: false)
            : ApplySorts(filtered, query, _options);

        await foreach (var row in ordered.AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            yield return row;
        }
    }

    /// <summary><c>SELECT COUNT(*) FROM (… LIMIT limit + 1)</c>: never reads past the limit.</summary>
    public async ValueTask<int> CountUpToAsync(GridQuery query, int limit, CancellationToken cancellationToken = default)
    {
        await using var lease = await OpenAsync(query, cancellationToken);
        var bound = limit >= int.MaxValue ? int.MaxValue : Math.Max(limit, 0) + 1;
        return await ApplyFilters(lease.Source, query).Take(bound).CountAsync(cancellationToken);
    }

    /// <summary>Excel-style distinct counts: GROUP BY on the column selector, excluding the column's own filter.</summary>
    public async ValueTask<GridValueCounts> GetValuesAsync(GridColumn<T> column, GridQuery context, CancellationToken cancellationToken = default)
    {
        if (column.SelectorExpression is null || !column.IsFilterable)
        {
            return new GridValueCounts([], 0);
        }

        await using var lease = await OpenAsync(context, cancellationToken);
        return await GetValuesCoreAsync(lease.Source, column, context, cancellationToken);
    }

    /// <summary>
    /// The value list built in SQL: <c>GROUP BY</c> the column, ordered by it, limited to
    /// <see cref="GridValueListRequest.Limit"/> + 1 groups (the extra one says there are more), with
    /// the search as a <c>WHERE</c>. With a scan limit it is <c>SELECT DISTINCT</c> over the first N
    /// filtered rows instead, without counts.
    /// </summary>
    public async ValueTask<GridValueCounts> GetValuesAsync(
        GridColumn<T> column,
        GridQuery context,
        GridValueListRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        if (column.SelectorExpression is not { } lambda || !column.IsFilterable)
        {
            return new GridValueCounts([], 0);
        }

        await using var lease = await OpenAsync(context, cancellationToken);

        var filtered = ApplyFilters(lease.Source, context, excludeField: column.Field);
        if (!string.IsNullOrWhiteSpace(request.Search) &&
            EFGridExpressionTranslator.CreateContains(column, request.Search.Trim(), _textMatch) is { } search)
        {
            filtered = filtered.Where(search);
        }

        var limit = Math.Max(request.Limit, 1);
        var key = Expression.Lambda<Func<T, object?>>(
            Expression.Convert(lambda.Body, typeof(object)),
            (ParameterExpression)lambda.Parameters[0]);

        List<KeyValueCount> rows;
        var hasCounts = request.ScanLimit is null;

        if (request.ScanLimit is { } scan)
        {
            var keys = await filtered
                .Select(key)
                .Take(Math.Max(scan, 1))
                .Distinct()
                .OrderBy(static value => value)
                .Take(limit + 1)
                .ToListAsync(cancellationToken);
            rows = keys.ConvertAll(static value => new KeyValueCount(value, 0));
        }
        else
        {
            rows = await filtered
                .GroupBy(key, ElementSelector())
                .Select(KeyValueProjection.Build())
                .OrderBy(static value => value.Key)
                .Take(limit + 1)
                .ToListAsync(cancellationToken);
        }

        var hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var values = rows
            .Select(row => new GridValueCount(column.KeyFormatter?.Invoke(row.Key) ?? row.Key?.ToString() ?? string.Empty, row.Count))
            .OrderBy(static v => v.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new GridValueCounts(values, values.Count + (hasMore ? 1 : 0))
        {
            HasMore = hasMore,
            HasCounts = hasCounts
        };
    }

    /// <summary>
    /// Grouped load, pushed down to SQL (<see cref="EFGridGrouping{T}"/>): one <c>GROUP BY</c> per level
    /// for the headers, paged in the database, and rows only for the groups the URL expands. Group
    /// columns without an expression selector fall back to grouping the filtered rows in memory.
    /// </summary>
    public async ValueTask<GroupedPageResult<T>> LoadGroupedAsync(GridQuery query, CancellationToken cancellationToken = default)
    {
        await using var lease = await OpenAsync(query, cancellationToken);
        return await GroupAsync(lease.Source, query, cancellationToken);
    }

    private async ValueTask<GroupedPageResult<T>> GroupAsync(IQueryable<T> source, GridQuery query, CancellationToken cancellationToken)
    {
        var filtered = ApplyFilters(source, query);
        if (EFGridGrouping<T>.CanPushDown(query, _options))
        {
            return await EFGridGrouping<T>.LoadAsync(filtered, query, _options, rows => ApplySorts(rows, query, _options), _aggregates, cancellationToken);
        }

        var rows = await ApplySorts(filtered, query, _options).ToListAsync(cancellationToken);
        return GridGrouper<T>.Group(rows, query, _options);
    }

    /// <summary>Grand totals: one <c>SELECT SUM/AVG/MIN/MAX</c> over the filtered set.</summary>
    public async ValueTask<GridAggregates> GetAggregatesAsync(GridQuery query, CancellationToken cancellationToken = default)
    {
        if (_aggregates is null)
        {
            return GridAggregates.Empty;
        }

        await using var lease = await OpenAsync(query, cancellationToken);
        return await _aggregates.ExecuteAsync(ApplyFilters(lease.Source, query), cancellationToken);
    }

    /// <summary>
    /// The keyset page queries of a request, in the order they run, for tests that read their SQL
    /// (<c>ToQueryString</c>). One, or two when the page crosses between the values and the NULLs of a
    /// nullable first key.
    /// </summary>
    internal IReadOnlyList<IQueryable<T>> BuildKeysetQueries(IQueryable<T> source, GridQuery query)
    {
        var plan = GridKeysetPlan<T>.Create(_options, query)!;
        var hasCursor = plan.TryReadCursor(query.Cursor, out var backward, out var cursor);
        var take = NormalizePaging(query, _options).PageSize + 1;

        return EFGridKeyset<T>.Segments(ApplyFilters(source, query), plan, hasCursor ? cursor : null, backward)
            .Select(segment => segment.Take(take))
            .ToList();
    }

    /// <summary>The first (usually the only) keyset page query of a request.</summary>
    internal IQueryable<T> BuildKeysetQuery(IQueryable<T> source, GridQuery query) => BuildKeysetQueries(source, query)[0];

    /// <summary>The filtered query of a request, for tests that read its SQL.</summary>
    internal IQueryable<T> BuildFilteredQuery(IQueryable<T> source, GridQuery query) => ApplyFilters(source, query);

    /// <summary>
    /// The base query of a request and whatever has to live as long as it is used. A source built
    /// with <see cref="ForRequest"/> takes it from the request's own services; the scoped constructor
    /// opens a scope of its own, as it always did.
    /// </summary>
    private async ValueTask<SourceLease> OpenAsync(GridQuery query, CancellationToken cancellationToken)
    {
        if (_requestQueryFactory is not null)
        {
            if (!query.Context.HasRequestServices)
            {
                throw new GridConfigurationException(
                    $"Grid '{_options.Id}' builds its query from the request (EFCoreGridDataSource.ForRequest), but it was called without one. " +
                    "Render it with HttpRequest.ToGridRequestValues(), or bind the values to the request services with WithServices(...).");
            }

            return new SourceLease(_requestQueryFactory(query.Context), null);
        }

        if (_scopedQueryFactory is not null)
        {
            var scope = _serviceProvider!.CreateAsyncScope();
            try
            {
                return new SourceLease(_scopedQueryFactory(scope.ServiceProvider), scope);
            }
            catch
            {
                await scope.DisposeAsync();
                throw;
            }
        }

        return new SourceLease(await _queryFactory!(cancellationToken), null);
    }

    private readonly struct SourceLease(IQueryable<T> source, AsyncServiceScope? scope) : IAsyncDisposable
    {
        public IQueryable<T> Source { get; } = source;

        public ValueTask DisposeAsync() => scope?.DisposeAsync() ?? ValueTask.CompletedTask;
    }

    private async ValueTask<PageResult<T>> ExecuteAsync(
        IQueryable<T> source,
        GridQuery query,
        CancellationToken cancellationToken)
    {
        var paging = NormalizePaging(query, _options);
        var filtered = ApplyFilters(source, query);
        var totalCount = await filtered.CountAsync(cancellationToken);
        var sorted = ApplySorts(filtered, query, _options);

        var items = await sorted
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .ToListAsync(cancellationToken);

        return new PageResult<T>(items, totalCount, paging.Page, paging.PageSize);
    }

    private async ValueTask<GridValueCounts> GetValuesCoreAsync(
        IQueryable<T> source,
        GridColumn<T> column,
        GridQuery context,
        CancellationToken cancellationToken)
    {
        var filtered = ApplyFilters(source, context, excludeField: column.Field);

        var lambda = column.SelectorExpression!;
        var keyLambda = Expression.Lambda<Func<T, object?>>(
            Expression.Convert(lambda.Body, typeof(object)),
            (ParameterExpression)lambda.Parameters[0]);

        var rows = await filtered
            .GroupBy(keyLambda, ElementSelector())
            .Select(KeyValueProjection.Build())
            .ToListAsync(cancellationToken);

        var values = rows
            .Select(row => new GridValueCount(column.KeyFormatter?.Invoke(row.Key) ?? row.Key?.ToString() ?? string.Empty, row.Count))
            .OrderBy(static v => v.Value, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new GridValueCounts(
            values.Take(_options.FilterValuesLimit).ToList(),
            values.Count);
    }

    private static IQueryable<T> ApplySorts(IQueryable<T> source, GridQuery query, GridOptions<T> options)
    {
        var sorted = source;
        var thenBy = false;
        foreach (var sort in query.Sorts)
        {
            if (options.TryGetColumn(sort.Field, out var column) && column.SelectorExpression is not null)
            {
                sorted = EFGridExpressionTranslator.ApplySort(sorted, column, sort.Direction, thenBy);
                thenBy = true;
            }
        }

        return sorted;
    }

    private IQueryable<T> ApplyFilters(IQueryable<T> source, GridQuery query, string? excludeField = null)
    {
        var filtered = source;

        foreach (var filter in query.Filters)
        {
            if (excludeField is not null && string.Equals(filter.Field, excludeField, StringComparison.Ordinal))
            {
                continue;
            }

            if (!_options.TryGetColumn(filter.Field, out var column))
            {
                continue;
            }

            if (EFGridExpressionTranslator.CreateFilter(column, filter.Operator, filter.Value, _textMatch, _options.TimeZone) is { } predicate)
            {
                filtered = filtered.Where(predicate);
            }
        }

        if (!string.IsNullOrEmpty(query.Search) &&
            EFGridExpressionTranslator.CreateSearch(_options.Columns, query.Search, _textMatch) is { } searchPredicate)
        {
            filtered = filtered.Where(searchPredicate);
        }

        return filtered;
    }

    private static PageRequest NormalizePaging(GridQuery query, GridOptions<T> options)
    {
        var requested = query.Paging;
        var pageSize = requested.PageSize > 0 ? requested.PageSize : Math.Min(options.DefaultPageSize, options.MaxPageSize);
        return new PageRequest(requested.Page < 1 ? 1 : requested.Page, pageSize).Normalized(options.MaxPageSize);
    }

    /// <summary>Sum, Avg, Min and Max read the column in SQL; a count of rows (COUNT(*)) reads none.</summary>
    private static bool NeedsValue(GridColumn<T> column) =>
        column.HasAggregates && (column.Aggregates & ~GridAggregate.Count) != GridAggregate.None;

    private static void ValidateColumns(GridOptions<T> options)
    {
        var missing = options.Columns
            .Where(static c => (c.IsSortable || c.IsFilterable || c.IsSearchable || NeedsValue(c)) && c.SelectorExpression is null)
            .Select(static c => c.Field)
            .ToArray();

        if (missing.Length > 0)
        {
            throw new GridConfigurationException(
                "EFCoreGridDataSource requires expression selectors for sortable/filterable/searchable/aggregated columns. " +
                $"Use the AddColumn(e => e.Property, ...) expression overload for: {string.Join(", ", missing)}.");
        }
    }

    internal sealed record KeyValueCount(object? Key, int Count)
    {
        public static readonly ConstructorInfo Ctor =
            typeof(KeyValueCount).GetConstructor([typeof(object), typeof(int)])!;

        public static readonly MemberInfo[] Members =
        [
            typeof(KeyValueCount).GetProperty(nameof(Key))!,
            typeof(KeyValueCount).GetProperty(nameof(Count))!
        ];
    }

    private static Expression<Func<T, T>> ElementSelector()
    {
        var parameter = Expression.Parameter(typeof(T), "x");
        return Expression.Lambda<Func<T, T>>(parameter, parameter);
    }

    private static class KeyValueProjection
    {
        internal static Expression<Func<IGrouping<object?, T>, KeyValueCount>> Build()
        {
            var g = Expression.Parameter(typeof(IGrouping<object?, T>), "g");

            // With the members named, EF knows which column each property is, so the projection can
            // still be ordered and limited in SQL.
            var body = Expression.New(
                EFCoreGridDataSource<T>.KeyValueCount.Ctor,
                [
                    Expression.Property(g, nameof(IGrouping<object?, T>.Key)),
                    Expression.Call(typeof(Enumerable), nameof(Enumerable.Count), [typeof(T)], g)
                ],
                EFCoreGridDataSource<T>.KeyValueCount.Members);
            return Expression.Lambda<Func<IGrouping<object?, T>, KeyValueCount>>(body, g);
        }
    }
}
