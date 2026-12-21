using System.Linq.Expressions;
using System.Text.RegularExpressions;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Application.Strategies;

namespace NetOpenGrid.Application.Builders;

/// <summary>
/// Fluent builder for a single strongly-typed column. Selectors are captured as delegates
/// and strategies are compiled once at build time; the request path is reflection-free.
/// </summary>
public sealed class GridColumnBuilder<TSource, TKey>
{
    private readonly string _field;
    private Func<TSource, TKey> _selector;
    private Expression<Func<TSource, TKey>>? _selectorExpression;
    private string? _header;
    private string? _defaultHeader;
    private Func<TKey, string?>? _formatter;
    private IComparer<TKey>? _comparer;
    private GridValueParser<TKey>? _parser;
    private FilterOpSet _allowedOps = FilterOpSet.All;
    private bool? _sortable;
    private bool? _filterable;
    private bool? _searchable;
    private Func<TSource, string?, bool>? _searchMatcher;
    private Func<TSource, string?>? _rawCellHtml;
    private bool _visible = true;
    private bool _pinned;
    private bool _pinnedRight;
    private ColumnAlign _align = ColumnAlign.Start;
    private string? _widthCss;
    private ColumnDataType? _dataType;
    private ResponsiveBreakpoint _hideBelow = ResponsiveBreakpoint.None;
    private GridAggregate _aggregates = GridAggregate.None;
    private Func<GridAggregate, decimal, string?>? _aggregateFormat;
    private string? _excelFormat;
    private Func<TKey, string?>? _exportFormat;
    private GridFilterEditor _filterEditor = GridFilterEditor.Auto;
    private bool _rangeFilter;
    private GridFilterValueLabelResolver? _filterValueLabels;
    private string[]? _filterValues;

    internal GridColumnBuilder(string field, Func<TSource, TKey> selector) : this(field, selector, null)
    {
    }

    internal GridColumnBuilder(string field, Func<TSource, TKey> selector, Expression<Func<TSource, TKey>>? expression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        ArgumentNullException.ThrowIfNull(selector);
        if (field.Contains(':'))
        {
            throw new GridConfigurationException($"Field '{field}' cannot contain ':' because it is used in request serialization.");
        }

        _field = field;
        _selector = selector;
        _selectorExpression = expression;
    }

    public string Field => _field;

    /// <summary>Sets the fallback header; explicit Header() still wins.</summary>
    internal void SetDefaultHeader(string header)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(header);
        // Kept apart from _header so that an explicit Header("") still has a readable name to
        // fall back on for menus and aria-labels.
        _defaultHeader ??= header;
        _header ??= header;
    }

    /// <summary>
    /// Sets the heading. An empty string is allowed and renders a blank <c>&lt;th&gt;</c>, for
    /// columns that only carry a row action or an icon; menus and aria-labels then fall back to
    /// the humanized field name, so nothing ends up nameless.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> Header(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        _header = header;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Selector(Func<TSource, TKey> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        _selector = selector;
        return this;
    }

    /// <summary>Convenience overload; the expression is compiled once here (never per request).</summary>
    public GridColumnBuilder<TSource, TKey> Selector(Expression<Func<TSource, TKey>> expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        _selectorExpression = expression;
        _selector = expression.Compile();
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Format(Func<TKey, string?> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _formatter = formatter;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Comparer(IComparer<TKey> comparer)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _comparer = comparer;
        return this;
    }

    /// <summary>Custom value parser for filters. Defaults are built-in for common scalar types.</summary>
    public GridColumnBuilder<TSource, TKey> Parser(GridValueParser<TKey> parser)
    {
        ArgumentNullException.ThrowIfNull(parser);
        _parser = parser;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> AllowedOps(FilterOpSet ops)
    {
        _allowedOps = ops;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Sortable(bool sortable = true)
    {
        _sortable = sortable;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Filterable(bool filterable = true)
    {
        _filterable = filterable;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Searchable(bool searchable = true)
    {
        _searchable = searchable;
        return this;
    }

    /// <summary>Custom global-search matcher; enables search for non-text keys too.</summary>
    public GridColumnBuilder<TSource, TKey> SearchMatch(Func<TSource, string?, bool> matcher)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        _searchMatcher = matcher;
        return this;
    }

    /// <summary>Trusted raw HTML cell renderer (server-controlled only).</summary>
    public GridColumnBuilder<TSource, TKey> RawCellHtml(Func<TSource, string?> renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        _rawCellHtml = renderer;
        return this;
    }

    /// <summary>
    /// Readable labels for raw values of this column (an id as its number or name), shown in the
    /// filter chips and in the value checklist; the filter always sends the raw value. The runtime
    /// calls it at most once per request, never with nothing to label: with every value of the
    /// column's <c>equals</c>, <c>not-equals</c> and <c>in</c> filters when it loads rows, and with
    /// the values of the column's list when it answers <c>/values</c>. It runs after the data source,
    /// never at the same time, so it may share the request's database connection. A value missing
    /// from the result, or a resolver that throws, leaves the raw value on screen. Works on hidden
    /// columns too.
    /// <code>
    /// .FilterValueLabels(async (ctx, ct) =&gt;
    /// {
    ///     var db = ctx.Services.GetRequiredService&lt;AppDbContext&gt;();
    ///     var ids = ctx.Values.Select(Guid.Parse).ToArray();
    ///     return await db.Sessions.Where(s =&gt; ids.Contains(s.Id))
    ///         .ToDictionaryAsync(s =&gt; s.Id.ToString(), s =&gt; s.Number, ct);
    /// })
    /// </code>
    /// </summary>
    public GridColumnBuilder<TSource, TKey> FilterValueLabels(GridFilterValueLabelResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        _filterValueLabels = resolver;
        return this;
    }

    /// <summary>
    /// Declares the values this column can take (a status, a type), as the raw text a filter sends. Its filter becomes a
    /// checklist of exactly these, in this order, with their labels (<see cref="FilterValueLabels"/>), and <c>/values</c>
    /// answers them without reading the data: the list is complete however many rows there are, and costs nothing.
    /// Without counts.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> FilterValues(params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _filterValues = values;
        _filterEditor = GridFilterEditor.ValueList;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> Visible(bool visible = true)
    {
        _visible = visible;
        return this;
    }

    /// <summary>Pins the column to the left edge (stays visible during horizontal scroll).</summary>
    public GridColumnBuilder<TSource, TKey> Pinned(bool pinned = true)
    {
        _pinned = pinned;
        if (pinned)
        {
            _pinnedRight = false;
        }

        return this;
    }

    /// <summary>Pins the column to the right edge; right-pinned columns are shown last.</summary>
    public GridColumnBuilder<TSource, TKey> PinnedRight(bool pinned = true)
    {
        _pinnedRight = pinned;
        if (pinned)
        {
            _pinned = false;
        }

        return this;
    }

    public GridColumnBuilder<TSource, TKey> Align(ColumnAlign align)
    {
        _align = align;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> WidthCss(string css)
    {
        _widthCss = css;
        return this;
    }

    public GridColumnBuilder<TSource, TKey> DataType(ColumnDataType dataType)
    {
        _dataType = dataType;
        return this;
    }

    /// <summary>Hides this column below the given viewport breakpoint (header and cell together).</summary>
    public GridColumnBuilder<TSource, TKey> HideBelow(ResponsiveBreakpoint breakpoint)
    {
        _hideBelow = breakpoint;
        return this;
    }

    /// <summary>
    /// Aggregate functions shown for this column in the grid's aggregate rows
    /// (see <c>WithAggregateRows</c>). Computed over the whole filtered set, not just the page.
    /// Sum, Avg, Min and Max need a numeric column; <see cref="GridAggregate.Count"/> (the rows of
    /// the set) works on any.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> Aggregate(GridAggregate functions)
    {
        _aggregates = functions;
        return this;
    }

    /// <summary>
    /// Custom display for aggregate results; defaults to the column's <see cref="Format"/>, and for
    /// <see cref="GridAggregate.Count"/> to a whole number with the thousands separator of the grid's language.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> AggregateFormat(Func<GridAggregate, decimal, string?> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _aggregateFormat = formatter;
        return this;
    }

    /// <summary>Excel number format for xlsx exports, e.g. <c>"\"$\"#,##0.00"</c> or <c>"0.0%"</c>.</summary>
    public GridColumnBuilder<TSource, TKey> ExcelFormat(string numberFormat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(numberFormat);
        _excelFormat = numberFormat;
        return this;
    }

    /// <summary>
    /// Text of this column in exports (CSV and xlsx) when it must differ from the screen: a number
    /// with its middle digits masked, an id shortened. The file gets this text and nothing else of
    /// the value: xlsx writes it as a text cell instead of the typed number or date.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> ExportFormat(Func<TKey, string?> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _exportFormat = formatter;
        return this;
    }

    /// <summary>
    /// Adds the "between" operator to this numeric or date column: a range with both ends
    /// inclusive and either one optional (<c>filter=started:between:2026-01-01..2026-01-31</c>).
    /// On a date-and-time column an upper end written as a plain date covers that whole day.
    /// The built-in sources (in memory, EF Core, Npgsql) translate it to
    /// <c>col &gt;= @from AND col &lt;= @to</c> with parameters; a data source of your own has to
    /// handle <c>FilterOperator.Between</c> (see <c>FilterRange</c>) before a column asks for it.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> WithRangeFilter()
    {
        _rangeFilter = true;
        return this;
    }

    /// <summary>
    /// Picks the filter popover of this column. By default text, enum and boolean columns get the
    /// value checklist and the rest get operator + value; <see cref="GridFilterEditor.Operators"/>
    /// gives a text column "contains / starts with / ends with" instead of the checklist, which is
    /// what a column with as many values as rows (a phone number, a name) needs.
    /// </summary>
    public GridColumnBuilder<TSource, TKey> FilterEditor(GridFilterEditor editor)
    {
        _filterEditor = editor;
        return this;
    }

    internal GridColumn<TSource> Build()
    {
        var numeric = AggregateSupport<TSource, TKey>.IsNumeric;
        if ((_aggregates & ~GridAggregate.Count) != GridAggregate.None && !numeric)
        {
            throw new GridConfigurationException(
                $"Column '{_field}' is {typeof(TKey).Name}; Sum, Avg, Min and Max need a numeric column. " +
                "Only GridAggregate.Count works on any column.");
        }

        var dataType = _dataType ?? InferDataType();
        var sortable = _sortable ?? true;
        var filterable = _filterable ?? true;

        ISortStrategy<TSource>? sortStrategy = null;
        if (sortable)
        {
            sortStrategy = new KeySortStrategy<TSource, TKey>(_selector, ResolveComparer());
        }

        if (_filterValues is { Length: 0 })
        {
            throw new GridConfigurationException($"Column '{_field}' declares an empty list of filter values: FilterValues needs at least one.");
        }

        IFilterStrategyFactory<TSource>? filterFactory = null;
        var allowedOps = FilterOpSet.None;
        if (filterable)
        {
            var preset = FilterPresets.For(dataType);

            // "between" is asked for with WithRangeFilter(), never implied: a data source written
            // before the operator existed must not start receiving it.
            var requested = _allowedOps & preset & ~FilterOpSet.Between;
            if (_rangeFilter)
            {
                requested |= preset & FilterOpSet.Between;
            }

            (filterFactory, allowedOps) = ResolveFilterFactory(requested);
            if (allowedOps == FilterOpSet.None)
            {
                filterFactory = null;
            }

            if (_rangeFilter && !allowedOps.HasFlag(FilterOpSet.Between))
            {
                throw new GridConfigurationException(
                    $"Column '{_field}' cannot have a range filter: WithRangeFilter() needs a filterable numeric or date column " +
                    "(a nullable one, such as int? or DateTime?, needs DataType(...) and a value parser to be filterable at all).");
            }
        }

        var searchStrategy = ResolveSearch();

        return new GridColumn<TSource>
        {
            Field = _field,
            Header = _header ?? HumanizeFieldName(_field),
            Label = !string.IsNullOrWhiteSpace(_header) ? _header : _defaultHeader ?? HumanizeFieldName(_field),
            Format = ResolveFormatter(),
            RawCellHtml = _rawCellHtml,
            SortStrategy = sortStrategy,
            FilterFactory = filterFactory,
            SearchStrategy = searchStrategy,
            SelectorExpression = _selectorExpression,
            FilterValueParser = BuildFilterValueParser(),
            RawKeyFormat = BuildRawKeyFormat(),
            KeyFormatter = BuildKeyFormatter(),
            RawKeyFormatter = static boxed => boxed is TKey key ? DefaultValueFormatter<TKey>.Format(key) : null,
            AllowedOps = allowedOps,
            IsSortable = sortStrategy is not null,
            IsSearchable = searchStrategy is not null,
            IsVisible = _visible,
            FilterValueLabels = filterFactory is null ? null : _filterValueLabels,
            FilterValueList = filterFactory is null ? null : _filterValues?.Distinct(StringComparer.Ordinal).ToArray(),
            IsPinned = _pinned,
            IsPinnedRight = _pinnedRight,
            DataType = dataType,
            Align = _align,
            WidthCss = _widthCss,
            HideBelow = _hideBelow,
            RawValue = BuildRawValue(),
            ExcelFormat = _excelFormat,
            ExportFormat = BuildExportFormat(),
            FilterEditor = _filterEditor,
            Aggregates = _aggregates,
            AggregateValue = _aggregates == GridAggregate.None || !numeric ? null : AggregateSupport<TSource, TKey>.ValueSelector(_selector),
            AggregateFormat = _aggregates == GridAggregate.None
                ? null
                : _aggregateFormat ?? (numeric ? AggregateSupport<TSource, TKey>.Formatter(_formatter ?? DefaultValueFormatter<TKey>.Format) : null)
        };
    }

    private Func<TSource, string?>? BuildExportFormat()
    {
        if (_exportFormat is not { } formatter)
        {
            return null;
        }

        var selector = _selector;
        return item => formatter(selector(item));
    }

    private Func<TSource, object?> BuildRawValue()
    {
        var selector = _selector;
        return item => selector(item);
    }

    private IComparer<TKey> ResolveComparer() =>
        _comparer ??
        (typeof(TKey) == typeof(string)
            ? (IComparer<TKey>)(object)StringComparer.Ordinal
            : Comparer<TKey>.Default);

    /// <summary>
    /// Non-generic literal parser for SQL push-down sources: resolved once per column
    /// (TKey known at build time) from the custom parser or the built-in tables.
    /// </summary>
    private GridFilterValueParser? BuildFilterValueParser()
    {
        if (_parser is not null)
        {
            return Wrap(_parser);
        }

        if (typeof(TKey) == typeof(string))
        {
            return static (string raw, out object? parsed) =>
            {
                parsed = raw;
                return true;
            };
        }

        var scalar = DefaultValueParsers<TKey>.TryGet();
        if (scalar is not null)
        {
            return Wrap(scalar);
        }

        var enumParser = DefaultValueParsers<TKey>.TryGetEnum();
        if (enumParser is not null)
        {
            return Wrap(enumParser);
        }

        if (typeof(TKey) == typeof(bool))
        {
            return static (string raw, out object? parsed) =>
            {
                var ok = bool.TryParse(raw, out var value);
                parsed = value;
                return ok;
            };
        }

        return null;
    }

    private static GridFilterValueParser Wrap(GridValueParser<TKey> parser) =>
        (string raw, out object? parsed) =>
        {
            var ok = parser(raw, out var typed);
            parsed = typed;
            return ok;
        };

    /// <summary>Raw, parseable-back key display (ignores custom cell formatting on purpose).</summary>
    private Func<TSource, string?> BuildRawKeyFormat()
    {
        var selector = _selector;
        return item => DefaultValueFormatter<TKey>.Format(selector(item));
    }

    private Func<object?, string?>? BuildKeyFormatter()
    {
        var formatter = _formatter;
        return formatter is not null
            ? boxed => boxed is TKey key ? formatter(key) : null
            : static boxed => boxed is TKey key ? DefaultValueFormatter<TKey>.Format(key) : null;
    }

    private Func<TSource, string?> ResolveFormatter()
    {
        var formatter = _formatter;
        var selector = _selector;

        return formatter is not null
            ? item => formatter(selector(item))
            : item => DefaultValueFormatter<TKey>.Format(selector(item));
    }

    private (IFilterStrategyFactory<TSource>? Factory, FilterOpSet Ops) ResolveFilterFactory(FilterOpSet requested)
    {
        if (requested == FilterOpSet.None)
        {
            return (null, FilterOpSet.None);
        }

        if (typeof(TKey) == typeof(string))
        {
            var ops = requested & (FilterOpSet.Text | FilterOpSet.Numeric);
            var stringSelector = (Func<TSource, string?>)(object)_selector;
            return ops == FilterOpSet.None
                ? (null, FilterOpSet.None)
                : (new StringFilterStrategy<TSource>(stringSelector), ops);
        }

        var parsable = ParsableFilterStrategy<TSource, TKey>.TryCreateDefault(_selector, _parser);
        if (parsable is not null)
        {
            var ops = requested & parsable.SupportedOps;
            return ops == FilterOpSet.None
                ? (null, FilterOpSet.None)
                : (parsable, ops);
        }

        if (typeof(TKey).IsEnum)
        {
            return ResolveEnumFactory(requested);
        }

        if (typeof(TKey) == typeof(bool))
        {
            var boolOps = requested & (FilterOpSet.Equals | FilterOpSet.NotEquals | FilterOpSet.In);
            if (boolOps == FilterOpSet.None)
            {
                return (null, FilterOpSet.None);
            }

            var boolSelector = (Func<TSource, bool>)(object)_selector;
            return (new BoolFilterStrategy<TSource>(boolSelector), boolOps);
        }

        if (typeof(TKey).IsValueType)
        {
            return (null, FilterOpSet.None);
        }

        var equality = new EqualityFilterStrategy<TSource, TKey>(_selector);
        var eqOps = requested & equality.SupportedOps;
        return eqOps == FilterOpSet.None
            ? (null, FilterOpSet.None)
            : (equality, eqOps);
    }

    private (IFilterStrategyFactory<TSource>? Factory, FilterOpSet Ops) ResolveEnumFactory(FilterOpSet requested)
    {
        var parser = DefaultValueParsers<TKey>.TryGetEnum();
        if (parser is null)
        {
            return (null, FilterOpSet.None);
        }

        var ops = requested & (FilterOpSet.Equals | FilterOpSet.NotEquals | FilterOpSet.In);
        return ops == FilterOpSet.None
            ? (null, FilterOpSet.None)
            : (new ParsableFilterStrategy<TSource, TKey>(_selector, parser), ops);
    }

    private ISearchStrategy<TSource>? ResolveSearch()
    {
        if (_searchMatcher is not null)
        {
            return new CustomSearchStrategy<TSource>(_searchMatcher);
        }

        if (_searchable.HasValue && !_searchable.Value)
        {
            return null;
        }

        if (_searchable == true || typeof(TKey) == typeof(string))
        {
            return CreateDefaultSearch();
        }

        return null;
    }

    private ISearchStrategy<TSource>? CreateDefaultSearch()
    {
        if (typeof(TKey) == typeof(string))
        {
            var stringSelector = (Func<TSource, string?>)(object)_selector;
            return new StringSearchStrategy<TSource>(stringSelector);
        }

        return null;
    }

    private ColumnDataType InferDataType()
    {
        if (typeof(TKey) == typeof(string))
        {
            return ColumnDataType.Text;
        }

        if (typeof(TKey).IsEnum)
        {
            return ColumnDataType.Enum;
        }

        return typeof(TKey) switch
        {
            Type t when t == typeof(bool) => ColumnDataType.Boolean,
            Type t when t == typeof(DateOnly) || t == typeof(DateTime) || t == typeof(DateTimeOffset) => ColumnDataType.Date,
            Type t when t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort) ||
                        t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong) ||
                        t == typeof(float) || t == typeof(double) || t == typeof(decimal) => ColumnDataType.Numeric,
            _ => ColumnDataType.Unknown
        };
    }

    internal static string HumanizeFieldName(string field) => ColumnNameHumanizer.Humanize(field);
}

internal static class FilterPresets
{
    public static FilterOpSet For(ColumnDataType dataType) => dataType switch
    {
        ColumnDataType.Text => FilterOpSet.Text,
        ColumnDataType.Numeric or ColumnDataType.Date => FilterOpSet.Numeric | FilterOpSet.Between,
        ColumnDataType.Boolean or ColumnDataType.Enum or ColumnDataType.Unknown => FilterOpSet.EqualityOnly,
        _ => FilterOpSet.EqualityOnly
    };
}
