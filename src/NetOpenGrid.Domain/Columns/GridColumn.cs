using System.Linq.Expressions;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Domain.Columns;

/// <summary>
/// Immutable column definition. All accessors are precompiled delegates captured at
/// options-build time; the request pipeline never uses reflection.
/// </summary>
public sealed class GridColumn<T>
{
    public required string Field { get; init; }

    /// <summary>
    /// Text shown in the <c>&lt;th&gt;</c>. May be empty on purpose: a column that only holds a
    /// row action or an icon has nothing to title, and a blank heading reads better than a label
    /// invented for it.
    /// </summary>
    public required string Header { get; init; }

    private readonly string? _label;

    /// <summary>
    /// How the column is named where it has to be picked or read aloud: the group-by list, the
    /// filter and pin aria-labels, the CSV export. Never blank, because an empty entry in a menu
    /// cannot be chosen and an empty aria-label tells a screen reader nothing.
    /// Falls back to <see cref="Header"/>, then to <see cref="Field"/>.
    /// </summary>
    public string Label
    {
        get => !string.IsNullOrWhiteSpace(_label) ? _label
            : !string.IsNullOrWhiteSpace(Header) ? Header
            : Field;
        init => _label = value;
    }
    public required Func<T, string?> Format { get; init; }

    /// <summary>When set, its output is emitted as trusted raw HTML (server-controlled only).</summary>
    public Func<T, string?>? RawCellHtml { get; init; }

    /// <summary>
    /// The original selector expression (kept when defined via the Expression overloads).
    /// Required by SQL push-down sources such as <c>EFCoreGridDataSource&lt;T&gt;</c>.
    /// </summary>
    public LambdaExpression? SelectorExpression { get; init; }

    /// <summary>
    /// Non-generic filter-literal parser (built once, TKey known at build time).
    /// Used by SQL push-down sources to embed parsed constants into expression trees.
    /// </summary>
    public GridFilterValueParser? FilterValueParser { get; init; }

    /// <summary>Raw (parseable-back) display of the column key for value-count lists; in-memory grouping.</summary>
    public Func<T, string?>? RawKeyFormat { get; init; }

    /// <summary>Grouped key (boxed) → raw display string; EF value-count lists.</summary>
    public Func<object?, string?>? KeyFormatter { get; init; }

    /// <summary>
    /// Grouped key (boxed) → the same raw, parseable string as <see cref="RawKeyFormat"/>, ignoring the
    /// column's custom format. SQL grouping uses it for the group path, so a group computed in the
    /// database carries the same key as one built in memory.
    /// </summary>
    public Func<object?, string?>? RawKeyFormatter { get; init; }

    /// <summary>Pinned columns stay visible during horizontal scroll (CSS sticky, left edge).</summary>
    public bool IsPinned { get; init; }

    /// <summary>Pinned columns on the right edge stay visible during horizontal scroll (CSS sticky, right edge).</summary>
    public bool IsPinnedRight { get; init; }

    public ISortStrategy<T>? SortStrategy { get; init; }
    public IFilterStrategyFactory<T>? FilterFactory { get; init; }
    public ISearchStrategy<T>? SearchStrategy { get; init; }

    public FilterOpSet AllowedOps { get; init; } = FilterOpSet.None;
    public bool IsSortable { get; init; }
    public bool IsFilterable => FilterFactory is not null && AllowedOps != FilterOpSet.None;
    public bool IsSearchable { get; init; }
    public bool IsVisible { get; init; } = true;

    /// <summary>
    /// Resolves raw values of this column into readable labels (an id into its number or name): for
    /// the filter chips, the values of its active <c>equals</c>, <c>not-equals</c> and <c>in</c>
    /// filters; for the value checklist (<c>/values</c>), the values of the list. Called at most once
    /// per request, with every value, and never with none. Works on hidden columns too.
    /// </summary>
    public GridFilterValueLabelResolver? FilterValueLabels { get; init; }

    /// <summary>
    /// The values this column can take, declared up front (<c>FilterValues</c>): its checklist offers exactly these, in
    /// this order, without reading the data. Null: the list comes from the data, as always.
    /// </summary>
    public IReadOnlyList<string>? FilterValueList { get; init; }

    public ColumnDataType DataType { get; init; } = ColumnDataType.Unknown;
    public ColumnAlign Align { get; init; } = ColumnAlign.Start;
    public string? WidthCss { get; init; }

    /// <summary>
    /// The cell's typed value, boxed (number, date, bool, string, ...). Used by exports that keep
    /// types, such as xlsx; the grid itself always renders <see cref="Format"/>.
    /// </summary>
    public Func<T, object?>? RawValue { get; init; }

    /// <summary>Excel number format for this column in xlsx exports (e.g. <c>"$"#,##0.00</c>).</summary>
    public string? ExcelFormat { get; init; }

    /// <summary>
    /// Text of this column in exports (CSV and xlsx) when it differs from the screen, such as a masked
    /// number. When set, exports write it as text and never the typed <see cref="RawValue"/>, so the
    /// unmasked value cannot reach the file. Null keeps <see cref="Format"/> / <see cref="RawValue"/>.
    /// </summary>
    public Func<T, string?>? ExportFormat { get; init; }

    /// <summary>The cell's text in an export: <see cref="ExportFormat"/> when set, else <see cref="Format"/>.</summary>
    public string? ExportText(T item) => ExportFormat is { } export ? export(item) : Format(item);

    /// <summary>Editor of the filter popover; <see cref="GridFilterEditor.Auto"/> picks it from <see cref="DataType"/>.</summary>
    public GridFilterEditor FilterEditor { get; init; } = GridFilterEditor.Auto;

    /// <summary>True when the filter popover is the value checklist.</summary>
    public bool UsesValueList => FilterEditor switch
    {
        GridFilterEditor.ValueList => true,
        GridFilterEditor.Operators => false,
        _ => DataType is ColumnDataType.Text or ColumnDataType.Enum or ColumnDataType.Boolean
    };

    /// <summary>Aggregate functions shown in aggregate rows (numeric columns only).</summary>
    public GridAggregate Aggregates { get; init; } = GridAggregate.None;

    /// <summary>Numeric value fed to in-memory aggregation; null values are skipped.</summary>
    public Func<T, decimal?>? AggregateValue { get; init; }

    /// <summary>
    /// Formats an aggregate result for display (defaults to the column's own formatter). A null result
    /// leaves the value to the renderer, which is what the default does with <see cref="GridAggregate.Count"/>:
    /// a count is a number of rows, not a value of the column.
    /// </summary>
    public Func<GridAggregate, decimal, string?>? AggregateFormat { get; init; }

    /// <summary>
    /// Whether the column shows something in the aggregate rows. A column that only counts rows
    /// (<see cref="GridAggregate.Count"/>) needs no numeric value, so it has no <see cref="AggregateValue"/>.
    /// </summary>
    public bool HasAggregates =>
        Aggregates != GridAggregate.None &&
        (AggregateValue is not null || (Aggregates & GridAggregate.Count) != 0);

    /// <summary>Breakpoint below which this column is hidden (both header and cell). Default: never hidden.</summary>
    public ResponsiveBreakpoint HideBelow { get; init; } = ResponsiveBreakpoint.None;
}
