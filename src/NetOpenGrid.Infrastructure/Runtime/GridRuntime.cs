using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Engine;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;

namespace NetOpenGrid.Infrastructure.Runtime;

/// <summary>
/// Per-grid runtime: parse → execute (async) → render. All heavy work happens on
/// precompiled delegates; the only async boundary is the data source.
/// </summary>
public sealed class GridRuntime<TItem> : IGridRuntime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly GridOptions<TItem> _options;
    private readonly IGridDataSource<TItem> _dataSource;
    private readonly Rendering.GridHtmlRenderer<TItem> _renderer;
    private readonly Rendering.GridHtmlRenderer<TItem> _rendererWithoutSelection;
    private readonly NetOpenGridLocalizationOptions _locale;
    private readonly ILogger? _logger;
    private readonly GridColumn<TItem>[] _labelColumns;
    private readonly NetOpenGridAssetOptions _assetOptions;
    private readonly IGridKeysetSource<TItem>? _keysetSource;

    /// <summary>Rows handed to the export writers at a time when the source streams.</summary>
    private const int StreamBatchSize = 512;

    private const int MaxValueSearchLength = 100;

    public GridRuntime(
        GridOptions<TItem> options,
        IGridDataSource<TItem> dataSource,
        NetOpenGridAssetOptions assetOptions,
        NetOpenGridLocalizationOptions localizationOptions)
        : this(options, dataSource, assetOptions, localizationOptions, null)
    {
    }

    public GridRuntime(
        GridOptions<TItem> options,
        IGridDataSource<TItem> dataSource,
        NetOpenGridAssetOptions assetOptions,
        NetOpenGridLocalizationOptions localizationOptions,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(dataSource);
        ArgumentNullException.ThrowIfNull(assetOptions);
        ArgumentNullException.ThrowIfNull(localizationOptions);
        _options = options;
        _dataSource = dataSource;
        _locale = localizationOptions;
        _logger = logger;
        _assetOptions = assetOptions;

        if (options.Keyset is not null)
        {
            _keysetSource = dataSource as IGridKeysetSource<TItem>
                ?? throw new GridConfigurationException(
                    $"Grid '{options.Id}' uses keyset paging (WithKeysetPaging), which its data source ({dataSource.GetType().Name}) cannot do. " +
                    "Use EFCoreGridDataSource, or a source that implements IGridKeysetSource<T>.");
        }
        _labelColumns = options.Columns.Where(static c => c.FilterValueLabels is not null).ToArray();
        _renderer = new Rendering.GridHtmlRenderer<TItem>(options, assetOptions, localizationOptions);
        _rendererWithoutSelection = options.RowSelectionWhen is null
            ? _renderer
            : new Rendering.GridHtmlRenderer<TItem>(options, assetOptions, localizationOptions, selection: false);
    }

    /// <summary>The renderer of this request: without row selection when the grid gives it to others (<see cref="GridOptions{T}.RowSelectionWhen"/>).</summary>
    private Rendering.GridHtmlRenderer<TItem> RendererFor(GridQuery query) =>
        _options.RowSelectionWhen?.Invoke(query.Context) ?? true ? _renderer : _rendererWithoutSelection;

    public string Id => _options.Id;

    public GridExportFormats ExportFormats => _options.ExportFormats;

    public IReadOnlyList<string> ContextParameters => _options.ContextParameters;

    /// <summary>
    /// The request as a query, with what the data source may need besides it: the request's
    /// services and the grid's context parameters (<see cref="GridQuery.Context"/>).
    /// </summary>
    private GridQueryNormalization Parse(GridRequestValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var normalization = GridRequestParser.Parse(values, _options);
        return normalization with { Query = normalization.Query with { Context = BuildContext(values) } };
    }

    /// <summary>
    /// Only the parameters the grid declares, taken from <see cref="GridRequestValues.Context"/>:
    /// route values and values the host set in code. Nothing here is read from the query string.
    /// </summary>
    private GridRequestContext BuildContext(GridRequestValues values)
    {
        var declared = _options.ContextParameters;
        if (declared.Count == 0)
        {
            return values.Services is null ? GridRequestContext.Empty : new GridRequestContext(values.Services, null);
        }

        var parameters = new Dictionary<string, string>(declared.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var name in declared)
        {
            if (!values.Context.TryGetValue(name, out var value) || string.IsNullOrEmpty(value))
            {
                throw new GridConfigurationException(
                    $"Grid '{_options.Id}' needs the context parameter '{name}' and the request has no such route value. " +
                    $"Mount the grid under a route that has it (app.MapGroup(\"/x/{{{name}}}\").MapNetOpenGrid(...)) and render it with HttpRequest.ToGridRequestValues(), " +
                    $"or set it in code with GridRequestValues.WithContext(\"{name}\", value).");
            }

            parameters[name] = value;
        }

        return new GridRequestContext(values.Services, parameters);
    }

    /// <summary>
    /// The prefix of the data endpoints this render publishes to the client (<c>/c/acme/grids</c>).
    /// <list type="number">
    /// <item>The one the values state outright (<see cref="GridRequestValues.RoutePrefix"/>).</item>
    /// <item>A mount with route parameters, or made on a route group, whose parameters all have a
    /// value in <see cref="GridRequestValues.Context"/> and which has every context parameter of this
    /// grid in its route. With several, the one with most parameters; then the first mapped.</item>
    /// <item>The prefix of a plain <c>app.MapNetOpenGrid()</c>, as before.</item>
    /// </list>
    /// </summary>
    private string ResolveRoutePrefix(GridRequestValues values)
    {
        if (values.RoutePrefix is { } stated)
        {
            return stated;
        }

        var mounts = Endpoints.GridMountTable.For(values.Services);
        var declared = _options.ContextParameters;

        // Among the mounts this request can use (they carry every parameter the grid declares, and
        // the request has a value for each of theirs): the one closest to the page being rendered,
        // then the one with more parameters, then the one the options name (as in 1.6).
        string? best = null;
        var bestRank = (Shared: -1, Parameters: -1, Named: false);

        foreach (var mount in mounts)
        {
            if (!declared.All(mount.Provides) || !mount.TryResolve(values.Context, out var prefix))
            {
                continue;
            }

            var named = !mount.IsDiscovered && string.Equals(prefix, _assetOptions.RoutePrefix, StringComparison.OrdinalIgnoreCase);
            if (!mount.IsDiscovered && !named && values.RequestPath is null)
            {
                // Outside a request nothing tells two plain mounts apart: the options' one stands.
                continue;
            }

            var rank = (Shared: SharedSegments(prefix, values.RequestPath), Parameters: mount.Parameters.Count, Named: named);
            if (rank.CompareTo(bestRank) > 0)
            {
                best = prefix;
                bestRank = rank;
            }
        }

        if (best is not null)
        {
            return best;
        }

        if (declared.Count > 0 && mounts.Count > 0)
        {
            throw new GridConfigurationException(
                $"Grid '{_options.Id}' declares context parameters ({string.Join(", ", declared)}) and no MapNetOpenGrid mount has them all in its route, " +
                "so its data requests could not carry them. Mount it under a route with those parameters, for example " +
                $"app.MapGroup(\"/x/{{{declared[0]}}}\").MapNetOpenGrid(o => o.Prefix = \"/grids\"), or state the prefix with GridRequestValues.WithRoutePrefix(...).");
        }

        return _assetOptions.RoutePrefix;
    }

    /// <summary>How many leading path segments a mount's prefix and the request's path have in common.</summary>
    private static int SharedSegments(string prefix, string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return 0;
        }

        var a = prefix.AsSpan().Trim('/');
        var b = path.AsSpan().Trim('/');
        var shared = 0;

        while (!a.IsEmpty && !b.IsEmpty)
        {
            var endA = a.IndexOf('/');
            var endB = b.IndexOf('/');
            var segmentA = endA < 0 ? a : a[..endA];
            var segmentB = endB < 0 ? b : b[..endB];

            if (!Uri.UnescapeDataString(segmentA.ToString()).AsSpan().Equals(segmentB, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            shared++;
            a = endA < 0 ? [] : a[(endA + 1)..];
            b = endB < 0 ? [] : b[(endB + 1)..];
        }

        return shared;
    }

    /// <summary>
    /// Virtual scroll sizes its scroller (and the footer totals row) from the exact total, so a
    /// virtual grid never uses the data source's capped count.
    /// </summary>
    private GridQuery PageLoadQuery(GridQuery query) =>
        _options.VirtualScroll is not null ? query with { ExactCount = true } : query;

    public async ValueTask<GridRowsResponse> RenderRowsAsync(GridRequestValues values, CancellationToken cancellationToken = default)
    {
        var normalization = Parse(values);
        var columnOrder = ResolveColumnOrder(values);
        var hidden = ResolveHiddenFields(values);

        if (normalization.InvalidFilters.Count == 0 &&
            normalization.Query.GroupFields.Count > 0 &&
            _dataSource is IGridGroupingSource<TItem> groupingSource)
        {
            var grouped = await groupingSource.LoadGroupedAsync(normalization.Query, cancellationToken);
            var groupTotals = grouped.TotalGroups > 0 ? await LoadTotalsAsync(normalization.Query, cancellationToken) : null;
            var groupedHtml = await RendererFor(normalization.Query).RenderGroupedRowsAsync(grouped, columnOrder, cancellationToken, groupTotals, hidden);

            return new GridRowsResponse(
                groupedHtml,
                grouped.TotalGroups,
                grouped.Page,
                grouped.PageSize,
                Math.Max(grouped.TotalPages, 1))
            {
                FilterLabels = await ResolveRequestLabelsAsync(normalization.Query, values, cancellationToken),
                InvalidFilters = InvalidFields(normalization)
            };
        }

        var result = await LoadPageAsync(normalization, cancellationToken);
        var totals = await LoadTotalsAsync(result, cancellationToken);
        var html = await RendererFor(normalization.Query).RenderRowsAsync(result, columnOrder, cancellationToken, totals, hidden);

        return new GridRowsResponse(
            html,
            result.Page.TotalCount,
            result.Page.Page,
            result.Page.PageSize,
            Math.Max(result.Page.TotalPages, 1),
            result.Page.TotalCountIsCapped)
        {
            FilterLabels = await ResolveRequestLabelsAsync(normalization.Query, values, cancellationToken),
            InvalidFilters = InvalidFields(normalization),
            Keyset = result.Page.Keyset
        };
    }

    /// <summary>
    /// The page for a request. A filter whose value does not fit its column (see
    /// <see cref="GridQueryNormalization.InvalidFilters"/>) matches nothing, so the request gets an
    /// empty page and the data source is not asked at all: showing every row instead would let the
    /// totals and an export of the whole set pass for the filtered ones. The chip of that filter
    /// is marked, and removing it brings the rest of the view back.
    /// </summary>
    private async ValueTask<GridExecutionResult<TItem>> LoadPageAsync(GridQueryNormalization normalization, CancellationToken cancellationToken)
    {
        if (normalization.InvalidFilters.Count > 0)
        {
            return EmptyResult(normalization.Query);
        }

        // Keyset paging: the source seeks from the cursor; no page number, no OFFSET, no full count.
        if (_keysetSource is not null)
        {
            return new GridExecutionResult<TItem>(
                normalization.Query,
                await _keysetSource.LoadKeysetAsync(normalization.Query, cancellationToken));
        }

        return await new GridQueryEngine<TItem>(_dataSource).ExecuteAsync(PageLoadQuery(normalization.Query), cancellationToken);
    }

    private GridExecutionResult<TItem> EmptyResult(GridQuery query) =>
        new(query, new PageResult<TItem>([], 0, PageRequest.FirstPage, query.Paging.PageSize)
        {
            Keyset = _options.Keyset is null ? null : new GridKeysetPage(false, false, null, null, GridKeysetCount.Exact)
        });

    /// <summary>Fields with a filter that matches nothing because its value does not fit the column.</summary>
    private static string[] InvalidFields(GridQueryNormalization normalization) =>
        normalization.InvalidFilters.Count == 0
            ? []
            : normalization.InvalidFilters.Select(static f => f.Field).Distinct(StringComparer.Ordinal).ToArray();

    // ---- Filter value labels -------------------------------------------------------------------

    /// <summary>
    /// "labels=0" skips the resolvers: the client sends it with the blocks of a virtual scroll,
    /// which repeat the query whose labels it already has.
    /// </summary>
    private ValueTask<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ResolveRequestLabelsAsync(
        GridQuery query,
        GridRequestValues values,
        CancellationToken cancellationToken) =>
        values.Get("labels") == "0"
            ? ValueTask.FromResult(GridFilterLabels.None)
            : ResolveFilterLabelsAsync(query, values.Services ?? NoServices.Instance, cancellationToken);

    public ValueTask<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ResolveFilterLabelsAsync(
        GridRequestValues values,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        return ResolveFilterLabelsAsync(
            GridRequestParser.Parse(values, _options).Query,
            values.Services ?? NoServices.Instance,
            cancellationToken);
    }

    /// <summary>
    /// One call per column that has a resolver and an equals, not-equals or in filter, with all its
    /// values. The resolvers are awaited one after another, and the callers await this after the
    /// rows and the totals: a host that shares one database connection per request (Npgsql runs one
    /// command at a time on a connection) never sees two commands at once.
    /// </summary>
    public async ValueTask<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> ResolveFilterLabelsAsync(
        GridQuery query,
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(services);

        if (_labelColumns.Length == 0 || query.Filters.Count == 0)
        {
            return GridFilterLabels.None;
        }

        Dictionary<string, IReadOnlyDictionary<string, string>>? labels = null;

        foreach (var column in _labelColumns)
        {
            var values = FilterValues(query, column.Field);
            if (values.Count == 0)
            {
                continue;
            }

            var matched = await ResolveColumnLabelsAsync(column, values, services, "its filter chips show", cancellationToken);
            if (matched is not null)
            {
                (labels ??= new(StringComparer.Ordinal))[column.Field] = matched;
            }
        }

        return labels ?? GridFilterLabels.None;
    }

    /// <summary>
    /// One call to the column's resolver with these values: raw value → label for the ones it named,
    /// or null when it named none or failed.
    /// </summary>
    private async ValueTask<Dictionary<string, string>?> ResolveColumnLabelsAsync(
        GridColumn<TItem> column,
        List<string> values,
        IServiceProvider services,
        string fallback,
        CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string>? resolved;
        try
        {
            resolved = await column.FilterValueLabels!(
                new GridFilterValueLabelContext(column.Field, values, services),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The request itself was aborted: nobody is waiting for the response.
            throw;
        }
        catch (Exception ex)
        {
            // A label is decoration: a resolver that throws, times out or is cancelled on its own
            // never breaks the page, the rows or the value list. The raw value is shown.
            _logger?.LogWarning(
                ex,
                "NetOpenGrid '{Grid}': the filter value labels of column '{Field}' could not be resolved; {Fallback} the raw values.",
                _options.Id,
                column.Field,
                fallback);
            return null;
        }

        return MatchLabels(values, resolved);
    }

    /// <summary>Distinct raw values of the field's equals, not-equals and in filters, in request order.</summary>
    private static List<string> FilterValues(GridQuery query, string field)
    {
        var values = new List<string>();

        void Add(string? value)
        {
            if (!string.IsNullOrEmpty(value) && !values.Contains(value, StringComparer.Ordinal))
            {
                values.Add(value);
            }
        }

        foreach (var filter in query.Filters)
        {
            if (!string.Equals(filter.Field, field, StringComparison.Ordinal))
            {
                continue;
            }

            if (filter.Operator is FilterOperator.Equals or FilterOperator.NotEquals)
            {
                Add(filter.Value);
            }
            else if (filter.Operator == FilterOperator.In)
            {
                try
                {
                    foreach (var element in JsonSerializer.Deserialize<List<string?>>(filter.Value ?? "[]") ?? [])
                    {
                        Add(element);
                    }
                }
                catch (JsonException)
                {
                    // The request parser already dropped malformed lists; nothing to label.
                }
            }
        }

        return values;
    }

    /// <summary>
    /// Keeps the labels of the requested values, keyed by the value as the client sent it. A key
    /// that only differs in case still matches: a Guid arrives in whatever case the link had, and
    /// the host usually builds its keys with <c>Guid.ToString()</c>.
    /// </summary>
    private static Dictionary<string, string>? MatchLabels(List<string> values, IReadOnlyDictionary<string, string>? resolved)
    {
        if (resolved is null || resolved.Count == 0)
        {
            return null;
        }

        Dictionary<string, string>? matched = null;
        Dictionary<string, string>? ignoreCase = null;

        foreach (var value in values)
        {
            if (!resolved.TryGetValue(value, out var label))
            {
                ignoreCase ??= IgnoreCase(resolved);
                ignoreCase.TryGetValue(value, out label);
            }

            if (!string.IsNullOrWhiteSpace(label) && !string.Equals(label, value, StringComparison.Ordinal))
            {
                (matched ??= new(StringComparer.Ordinal))[value] = label;
            }
        }

        return matched;
    }

    private static Dictionary<string, string> IgnoreCase(IReadOnlyDictionary<string, string> source)
    {
        var map = new Dictionary<string, string>(source.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, label) in source)
        {
            map.TryAdd(key, label);
        }

        return map;
    }

    private sealed class NoServices : IServiceProvider
    {
        public static NoServices Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }

    /// <summary>
    /// Grand totals for the table header/footer rows, only when the grid shows them, the source
    /// can compute them and there is at least one row (an empty grid renders no totals row).
    /// </summary>
    private ValueTask<GridAggregates?> LoadTotalsAsync(GridExecutionResult<TItem> result, CancellationToken cancellationToken) =>
        result.Page.TotalCount > 0
            ? LoadTotalsAsync(result.Query, cancellationToken)
            : ValueTask.FromResult<GridAggregates?>(null);

    /// <summary>
    /// The totals of the filtered set: one aggregate query, the same for every page. With keyset paging the
    /// cursor says where the page starts and nothing about the set, so it is taken out before asking: a source
    /// never has to know to ignore it.
    /// </summary>
    private async ValueTask<GridAggregates?> LoadTotalsAsync(GridQuery query, CancellationToken cancellationToken) =>
        _options.ShowsAggregates(GridAggregateRows.Header | GridAggregateRows.Footer) &&
        _dataSource is IGridAggregateSource<TItem> source
            ? await source.GetAggregatesAsync(query.Cursor is null ? query : query with { Cursor = null }, cancellationToken)
            : null;

    /// <summary>
    /// Client-driven column order ("cols=field1,field2"). Unknown, hidden or duplicate
    /// fields are ignored; visible columns missing from the list keep their default order at the end.
    /// </summary>
    private IReadOnlyList<GridColumn<TItem>>? ResolveColumnOrder(GridRequestValues values)
    {
        var raw = values.Get("cols");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var ordered = new List<GridColumn<TItem>>();
        foreach (var field in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (_options.TryGetColumn(field, out var column) &&
                column.IsVisible &&
                !ordered.Contains(column))
            {
                ordered.Add(column);
            }
        }

        foreach (var column in _options.DisplayColumns)
        {
            if (column.IsVisible && !ordered.Contains(column))
            {
                ordered.Add(column);
            }
        }

        return ordered;
    }

    /// <summary>
    /// Columns the user hid ("hide=field1,field2"): only known visible fields count, and a request
    /// that would hide every column is ignored rather than rendering an empty table.
    /// </summary>
    private IReadOnlySet<string>? ResolveHiddenFields(GridRequestValues values)
    {
        var raw = values.Get("hide");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (_options.TryGetColumn(field, out var column) && column.IsVisible)
            {
                hidden.Add(field);
            }
        }

        var visibleCount = _options.Columns.Count(static c => c.IsVisible);
        return hidden.Count == 0 || hidden.Count >= visibleCount ? null : hidden;
    }

    /// <summary>Excel-style distinct value counts for one column, under the current query context.</summary>
    public async ValueTask<string> RenderValuesAsync(string field, GridRequestValues values, CancellationToken cancellationToken = default)
    {
        var normalization = Parse(values);

        if (!_options.TryGetColumn(field, out var column) || !column.IsFilterable)
        {
            return "{\"error\":\"unknown-field\"}";
        }

        if (column.FilterValueList is { } declared)
        {
            return await DeclaredValuesAsync(field, column, declared, values, cancellationToken);
        }

        if (_dataSource is not IGridValueCountSource<TItem> countingSource)
        {
            return "{\"values\":[],\"totalDistinct\":0,\"limit\":" +
                   _options.FilterValuesLimit.ToString(CultureInfo.InvariantCulture) + "}";
        }

        // An invalid filter on another column leaves nothing to count. One on this very column does
        // not: the list ignores the column's own filter, and it is where the user picks a valid value.
        if (normalization.InvalidFilters.Any(f => !string.Equals(f.Field, column.Field, StringComparison.Ordinal)))
        {
            return "{\"field\":" + JsonSerializer.Serialize(field) + ",\"values\":[],\"totalDistinct\":0,\"limit\":" +
                   _options.FilterValuesLimit.ToString(CultureInfo.InvariantCulture) + "}";
        }

        // A source that can search builds the list in the database: grouped, ordered, limited and
        // narrowed by what the user typed. Any other source returns its whole list, cut here.
        var searchSource = _dataSource as IGridValueSearchSource<TItem>;
        var search = searchSource is null ? null : NormalizeValueSearch(values.Get("search"));
        var limit = _options.FilterValuesLimit;

        // A column with a label resolver is searched by what the user reads, and the resolver only
        // goes from value to label: the source is asked for the first values of the column without
        // the search (GridFilterLabels.ListSearchWindow), and the search runs here once they have
        // their labels. Handing the text to the source would have it match the raw ids instead.
        // A source that says it searches its own labels gets the text as any other search does.
        var labelSearch = search is not null
            && column.FilterValueLabels is not null
            && !searchSource!.SearchesLabels(column);

        var counts = searchSource is not null
            ? await searchSource.GetValuesAsync(
                column,
                normalization.Query,
                labelSearch
                    ? new GridValueListRequest(null, Math.Max(limit, GridFilterLabels.ListSearchWindow), _options.FilterValuesScanLimit)
                    : new GridValueListRequest(search, limit, _options.FilterValuesScanLimit),
                cancellationToken)
            : await countingSource.GetValuesAsync(column, normalization.Query, cancellationToken);

        // After the source, never next to it: a host with one database connection per request.
        var list = await LabelListAsync(column, counts.Values, values.Services ?? NoServices.Instance, cancellationToken);
        var totalDistinct = counts.TotalDistinct;
        var hasMore = counts.HasMore || counts.TotalDistinct > counts.Values.Count;

        if (labelSearch)
        {
            var matches = list.Where(entry => entry.Text.Contains(search!, StringComparison.OrdinalIgnoreCase)).ToList();
            hasMore = hasMore || matches.Count > limit;
            list = matches.Count > limit ? matches.GetRange(0, limit) : matches;
            totalDistinct = list.Count + (hasMore ? 1 : 0);
        }

        var payload = JsonSerializer.Serialize(new
        {
            field,
            totalDistinct,
            limit,
            hasMore,
            hasCounts = counts.HasCounts,
            serverSearch = searchSource is not null,
            search = search ?? string.Empty,
            values = list
        }, JsonOptions);

        return payload;
    }

    /// <summary>
    /// One entry of the <c>/values</c> answer. <c>label</c> is only written when there is one, so the
    /// list of a column without labels is the same JSON it was in 1.7.0.
    /// </summary>
    private sealed record ValueListEntry(string Value, int Count)
    {
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Label { get; init; }

        /// <summary>What the checklist shows for the entry, and what its search looks at.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string Text => Label ?? Value;
    }

    /// <summary>
    /// The list as it goes out, each value with its label when it has one: the label the source gave
    /// it, else the one the column's <c>FilterValueLabels</c> resolves. The resolver gets every value
    /// the source left without a label in one call (the blank value is never sent), and is not called
    /// when there is none. A list with labels is ordered by them, since they are what is read; one
    /// without keeps the source's order.
    /// </summary>
    private async ValueTask<List<ValueListEntry>> LabelListAsync(
        GridColumn<TItem> column,
        IReadOnlyList<GridValueCount> source,
        IServiceProvider services,
        CancellationToken cancellationToken,
        bool sortByText = true)
    {
        Dictionary<string, string>? resolved = null;

        if (column.FilterValueLabels is not null)
        {
            var missing = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in source)
            {
                if (string.IsNullOrWhiteSpace(entry.Label) && !string.IsNullOrEmpty(entry.Value) && seen.Add(entry.Value))
                {
                    missing.Add(entry.Value);
                }
            }

            if (missing.Count > 0)
            {
                resolved = await ResolveColumnLabelsAsync(column, missing, services, "its value list shows", cancellationToken);
            }
        }

        var list = new List<ValueListEntry>(source.Count);
        var labelled = false;

        foreach (var entry in source)
        {
            var label = string.IsNullOrWhiteSpace(entry.Label) ? null : entry.Label;
            if (label is null)
            {
                resolved?.TryGetValue(entry.Value, out label);
            }

            // A label that says what the value already says is no label.
            if (string.Equals(label, entry.Value, StringComparison.Ordinal))
            {
                label = null;
            }

            labelled |= label is not null;
            list.Add(new ValueListEntry(entry.Value, entry.Count) { Label = label });
        }

        if (labelled && sortByText)
        {
            list.Sort(static (a, b) =>
            {
                var byText = StringComparer.InvariantCultureIgnoreCase.Compare(a.Text, b.Text);
                return byText != 0 ? byText : StringComparer.Ordinal.Compare(a.Value, b.Value);
            });
        }

        return list;
    }

    /// <summary>
    /// The list of a column that declares its values (<c>FilterValues</c>): those values, in their order, with their
    /// labels, narrowed by the search (on what is read or on the value). The data source is not asked.
    /// </summary>
    private async ValueTask<string> DeclaredValuesAsync(
        string field, GridColumn<TItem> column, IReadOnlyList<string> declared, GridRequestValues values, CancellationToken cancellationToken)
    {
        var entries = declared.Select(static v => new GridValueCount(v, 0)).ToList();
        var list = await LabelListAsync(column, entries, values.Services ?? NoServices.Instance, cancellationToken, sortByText: false);

        if (NormalizeValueSearch(values.Get("search")) is { } search)
        {
            list = list.Where(e => e.Text.Contains(search, StringComparison.OrdinalIgnoreCase) || e.Value.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        return JsonSerializer.Serialize(new
        {
            field,
            totalDistinct = list.Count,
            limit = _options.FilterValuesLimit,
            hasMore = false,
            hasCounts = false,
            serverSearch = false,
            search = string.Empty,
            values = list
        }, JsonOptions);
    }

    private static string? NormalizeValueSearch(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        return trimmed.Length > MaxValueSearchLength ? trimmed[..MaxValueSearchLength] : trimmed;
    }

    /// <summary>
    /// Server-side export (CSV or xlsx) of the FULL filtered+sorted dataset, in the requested column
    /// order and without the hidden columns. It never pages on screen terms: the cursor and the page
    /// of the request are ignored.
    /// <para>
    /// A source that streams (<see cref="IGridStreamingSource{T}"/>, as <c>EFCoreGridDataSource</c>)
    /// is read as one query while <see cref="GridExport.WriteToAsync"/> writes, a few hundred rows in
    /// memory at a time; before that a count bounded by the export limit decides whether the export
    /// is refused. Any other source is read page by page: only the first page is loaded here (to
    /// know the total) and memory stays bounded by <c>MaxPageSize</c> rows.
    /// </para>
    /// </summary>
    public async ValueTask<GridExport> CreateExportAsync(
        GridRequestValues values,
        GridExportFormats format = GridExportFormats.Csv,
        CancellationToken cancellationToken = default)
    {
        if (format is not (GridExportFormats.Csv or GridExportFormats.Xlsx))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "Pick a single export format.");
        }

        var normalization = Parse(values);
        normalization = normalization with { Query = normalization.Query with { Cursor = null } };

        // The guard first: a refused export neither counts nor reads.
        if (_options.ExportGuard?.Invoke(normalization.Query) is { } refusal)
        {
            var extension = format == GridExportFormats.Xlsx ? "xlsx" : "csv";
            return new GridExport(
                $"{_options.Id}.{extension}",
                format == GridExportFormats.Xlsx ? Export.GridXlsxWriter.ContentType : "text/csv; charset=utf-8",
                0,
                _options.MaxExportRows,
                static (_, _) => throw new InvalidOperationException("A refused export has nothing to write."))
            {
                Refusal = refusal
            };
        }

        var hidden = ResolveHiddenFields(values);
        IReadOnlyList<GridColumn<TItem>> columns = (ResolveColumnOrder(values)
            ?? _options.DisplayColumns)
            .Where(c => hidden is null || !hidden.Contains(c.Field))
            .ToArray();

        var engine = new GridQueryEngine<TItem>(_dataSource);
        var pageSize = Math.Max(_options.MaxPageSize, 1);
        var maxRows = format == GridExportFormats.Xlsx
            ? Math.Min(_options.MaxExportRows, Export.GridXlsxWriter.MaxDataRows)
            : _options.MaxExportRows;

        GridExport Build(int totalCount, bool capped, Func<CancellationToken, IAsyncEnumerable<IReadOnlyList<TItem>>> pages)
        {
            if (format == GridExportFormats.Xlsx)
            {
                return new GridExport(
                    $"{_options.Id}.xlsx",
                    Export.GridXlsxWriter.ContentType,
                    totalCount,
                    maxRows,
                    (output, token) => Export.GridXlsxWriter.WriteAsync(output, _locale.Text(_options.Title), columns, pages(token), token, _locale.Text, _options.TimeZone))
                {
                    TotalCountIsCapped = capped
                };
            }

            async Task WriteCsvAsync(Stream output, CancellationToken token)
            {
                await using var writer = new StreamWriter(output, Export.GridCsvExporter.Encoding, bufferSize: 16 * 1024, leaveOpen: true);
                var buffer = new StringWriter(CultureInfo.InvariantCulture);

                Export.GridCsvExporter.WriteHeader(buffer, columns, _locale.Text);
                await foreach (var items in pages(token))
                {
                    Export.GridCsvExporter.WriteRows(buffer, columns, items);
                    await writer.WriteAsync(buffer.GetStringBuilder(), token);
                    buffer.GetStringBuilder().Clear();
                }

                await writer.WriteAsync(buffer.GetStringBuilder(), token);   // header only, when nothing matched
                await writer.FlushAsync(token);
            }

            return new GridExport($"{_options.Id}.csv", "text/csv; charset=utf-8", totalCount, maxRows, WriteCsvAsync)
            {
                TotalCountIsCapped = capped
            };
        }

        if (_dataSource is IGridStreamingSource<TItem> streaming)
        {
            // An invalid filter matches nothing: the export is the header row alone.
            var nothing = normalization.InvalidFilters.Count > 0;
            var counted = nothing ? 0 : await streaming.CountUpToAsync(normalization.Query, maxRows, cancellationToken);

            async IAsyncEnumerable<IReadOnlyList<TItem>> Batches([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
            {
                if (nothing)
                {
                    yield break;
                }

                var batch = new List<TItem>(StreamBatchSize);
                var written = 0;

                await foreach (var row in streaming.StreamAsync(normalization.Query, token).WithCancellation(token))
                {
                    batch.Add(row);
                    if (++written >= maxRows)
                    {
                        break;
                    }

                    if (batch.Count == StreamBatchSize)
                    {
                        yield return batch;
                        batch = new List<TItem>(StreamBatchSize);
                    }
                }

                if (batch.Count > 0)
                {
                    yield return batch;
                }
            }

            return Build(counted, counted > maxRows, Batches);
        }

        GridQuery PageQuery(int page) => normalization.Query with { Paging = new PageRequest(page, pageSize), ExactCount = true };

        // An invalid filter matches nothing: the export is the header row alone.
        var first = normalization.InvalidFilters.Count > 0
            ? EmptyResult(PageQuery(1))
            : await engine.ExecuteAsync(PageQuery(1), cancellationToken);

        // Every page of the export, capped at maxRows. The total may increase between pages
        // (live source): the cap holds anyway.
        async IAsyncEnumerable<IReadOnlyList<TItem>> Pages([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            var result = first;
            var written = 0;
            var page = 1;

            while (true)
            {
                var items = result.Page.Items.Take(maxRows - written).ToArray();
                written += items.Length;
                if (items.Length > 0)
                {
                    yield return items;
                }

                if (items.Length == 0 || written >= maxRows || written >= result.Page.TotalCount)
                {
                    yield break;
                }

                token.ThrowIfCancellationRequested();
                result = await engine.ExecuteAsync(PageQuery(++page), token);
            }
        }

        return Build(first.Page.TotalCount, capped: false, Pages);
    }

    [Obsolete("Buffers the whole file in memory. Use CreateExportAsync and stream it instead.")]
    public async ValueTask<(string FileName, string Csv)> RenderExportAsync(GridRequestValues values, CancellationToken cancellationToken = default)
    {
        var export = await CreateExportAsync(values, GridExportFormats.Csv, cancellationToken);
        if (export.IsRefused)
        {
            throw new GridException(export.RefusalMessage);
        }

        using var stream = new MemoryStream();
        await export.WriteToAsync(stream, cancellationToken);
        stream.Position = 0;

        using var reader = new StreamReader(stream, Export.GridCsvExporter.Encoding, detectEncodingFromByteOrderMarks: true);
        return (export.FileName, await reader.ReadToEndAsync(cancellationToken));
    }

    /// <summary>The grid parameters a page's address carries, each under the grid's prefix when it has one.</summary>
    private static readonly string[] AddressParameters =
        ["page", "pageSize", "sort", "filter", "q", "groupby", "expand", "cols", "hide", "cursor"];

    /// <summary>What one render of the shell or the fragment works with (see <see cref="ForRender"/>).</summary>
    private readonly record struct RenderRequest(GridRequestValues Values, GridUrlState UrlState, bool Detached);

    /// <summary>
    /// The request as this grid reads it for a first paint, by where the grid keeps its state in the
    /// address: the render's own choice (<see cref="GridRequestValues.UrlState"/>), else the grid's
    /// (<see cref="GridOptions{T}.UrlState"/>), else the plain parameters on a page and nothing for
    /// the detail of a row.
    /// <list type="bullet">
    /// <item>Root: the values as they came.</item>
    /// <item>Prefixed: <c>tops.sort</c> becomes <c>sort</c>, and the plain parameters are another
    /// grid's (or the host's): they are dropped.</item>
    /// <item>None: no parameter of the request is the grid's.</item>
    /// </list>
    /// <c>embed</c> says how the page is shown, not the state of a grid: it is always read plain.
    /// Only the shell and the fragment come through here; the data endpoints take plain parameters.
    /// </summary>
    private RenderRequest ForRender(GridRequestValues values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var state = values.UrlState ?? _options.UrlState ?? (values.IsDetail ? GridUrlState.None : GridUrlState.Root);
        NoteUrlKey(values, state);

        if (state.Mode == GridUrlStateMode.Root)
        {
            return new RenderRequest(values, state, values.IsDetail);
        }

        var own = new List<KeyValuePair<string, IReadOnlyList<string>>>();
        if (values.GetAll("embed") is { Count: > 0 } embed)
        {
            own.Add(new("embed", embed));
        }

        if (state.Mode == GridUrlStateMode.Prefixed)
        {
            var prefix = state.Prefix + GridUrlState.Separator;
            foreach (var name in AddressParameters)
            {
                if (values.GetAll(prefix + name) is { Count: > 0 } all)
                {
                    own.Add(new(name, all));
                }
            }
        }

        // A detail asked for on its own request did not see the page's address; in None there is
        // nothing in it for this grid anyway.
        return new RenderRequest(values.WithValues(own), state, values.IsDetail && state.Mode != GridUrlStateMode.None);
    }

    /// <summary>
    /// Two grids rendered for one request that keep their state in the same parameters would
    /// overwrite each other's page, sort and filters in the address. It is reported, never thrown: the
    /// page still renders, as it did before this was checked. Without the request's bag
    /// (<see cref="GridRequestValues.Items"/>) nothing is noted.
    /// </summary>
    private void NoteUrlKey(GridRequestValues values, GridUrlState state)
    {
        if (values.Items is not { } items || state.Key is not { } key)
        {
            return;
        }

        if (!items.TryGetValue(GridUrlKeys.Item, out var noted) || noted is not Dictionary<string, string> keys)
        {
            keys = new Dictionary<string, string>(StringComparer.Ordinal);
            items[GridUrlKeys.Item] = keys;
        }

        if (!keys.TryGetValue(key, out var first))
        {
            keys[key] = _options.Id;
            return;
        }

        var where = key.Length == 0
            ? "the plain parameters (page, sort, filter...)"
            : $"the parameters under \"{key}\" ({key}.page, {key}.sort, {key}.filter...)";

        if (string.Equals(first, _options.Id, StringComparison.Ordinal))
        {
            _logger?.LogError(
                "Grid '{Grid}' is rendered twice for the same page: the two copies share one id, and both keep their state in {Parameters} " +
                "of its address. An id names one grid of a document: render it once, or register the second one under another id.",
                _options.Id,
                where);
            return;
        }

        _logger?.LogError(
            "Grids '{First}' and '{Second}' are rendered for the same page and both keep their state in {Parameters} of its address: " +
            "each overwrites the other's page, sort and filters. Give one of them a prefix of its own with " +
            "WithUrlState(GridUrlState.Prefixed(\"...\")) on its builder, or with GridRequestValues.WithUrlState(...) for this render; " +
            "GridUrlState.None keeps a grid out of the address.",
            first,
            _options.Id,
            where);
    }

    public async ValueTask<string> RenderShellAsync(GridRequestValues values, CancellationToken cancellationToken = default)
    {
        var paint = await FirstPaintAsync(values, cancellationToken);
        // ?embed=1 lo pone la página anfitriona en el src del iframe; abierto a pelo, el grid
        // sigue trayendo su propio cromo.
        var embedded = paint.Values.Get("embed") is "1" or "true";
        return await paint.Renderer.RenderShellAsync(paint.Result, paint.Options, embedded, cancellationToken);
    }

    public async ValueTask<string> RenderFragmentAsync(GridRequestValues values, CancellationToken cancellationToken = default)
    {
        var paint = await FirstPaintAsync(values, cancellationToken);
        return await paint.Renderer.RenderFragmentAsync(paint.Result, paint.Options, cancellationToken);
    }

    private readonly record struct FirstPaint(
        GridRequestValues Values,
        GridExecutionResult<TItem> Result,
        Rendering.GridRenderOptions<TItem> Options,
        Rendering.GridHtmlRenderer<TItem> Renderer);

    /// <summary>
    /// What the shell and the fragment paint first: the page of rows the request asks for, its totals
    /// and the labels of its filters. A grid that loads when it is first seen
    /// (<see cref="GridOptions{T}.DeferredLoad"/>, or <see cref="GridRequestValues.Deferred"/> for this
    /// render) asks its source for none of that: the client will, with the same parameters.
    /// </summary>
    private async ValueTask<FirstPaint> FirstPaintAsync(GridRequestValues values, CancellationToken cancellationToken)
    {
        var render = ForRender(values);
        values = render.Values;
        var normalization = Parse(values);
        var deferred = values.Deferred ?? _options.DeferredLoad;

        GridExecutionResult<TItem> result;
        GridAggregates? totals = null;
        var labels = GridFilterLabels.None;

        if (deferred)
        {
            result = DeferredResult(normalization.Query);
        }
        else
        {
            result = await LoadPageAsync(normalization, cancellationToken);
            totals = await LoadTotalsAsync(result, cancellationToken);
            labels = await ResolveRequestLabelsAsync(normalization.Query, values, cancellationToken);
        }

        return new FirstPaint(values, result, new Rendering.GridRenderOptions<TItem>
        {
            ColumnOrder = ResolveColumnOrder(values),
            Totals = totals,
            HiddenFields = ResolveHiddenFields(values),
            FilterLabels = labels,
            InvalidFilters = InvalidFields(normalization),
            RoutePrefix = ResolveRoutePrefix(values),
            UrlState = render.UrlState,
            Detached = render.Detached,
            Deferred = deferred,
            ExportHidden = values.ExportHidden
        }, RendererFor(normalization.Query));
    }

    /// <summary>The page of a grid whose rows were not asked for: nothing, and nothing known about how many there are.</summary>
    private GridExecutionResult<TItem> DeferredResult(GridQuery query) =>
        new(query, new PageResult<TItem>([], 0, PageRequest.FirstPage, query.Paging.PageSize)
        {
            Keyset = _options.Keyset is null ? null : new GridKeysetPage(false, false, null, null, GridKeysetCount.Unknown)
        });
}

/// <summary>Where the grids of one request note the part of the address each one uses (<c>HttpContext.Items</c>).</summary>
internal static class GridUrlKeys
{
    internal static readonly object Item = new();
}
