using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Application.Options;

public sealed record GridNavLink(string Label, string Href);

public sealed class GridOptions<T>
{
    public required string Id { get; init; }
    public required IReadOnlyList<GridColumn<T>> Columns { get; init; }
    public string Title { get; init; } = "Data grid";

    /// <summary>
    /// Heading level of the title in the toolbar (1–6, default 1). A host page that already has its own &lt;h1&gt; embeds the
    /// grid one level below it.
    /// </summary>
    public int HeadingLevel { get; init; } = 1;
    public string Subtitle { get; init; } = string.Empty;
    public int DefaultPageSize { get; init; } = PageRequest.DefaultPageSize;
    public int MaxPageSize { get; init; } = 500;
    public IReadOnlyList<int> PageSizeChoices { get; init; } = [10, 25, 50, 100];
    public int DebounceMilliseconds { get; init; } = 300;
    public string Theme { get; init; } = "grid";

    /// <summary>
    /// This grid's brand colour (the <c>brand-600</c> step; the theme mixes the rest of the scale
    /// from it). Overrides <c>NetOpenGridAssetOptions.BrandColor</c> in this grid's own document;
    /// null keeps the global value, or the theme's own palette when there is none.
    /// </summary>
    public string? BrandColor { get; init; }

    /// <summary>Stylesheets this grid's own document links after the theme (and after the global <c>ExtraStylesheets</c>).</summary>
    public IReadOnlyList<string> Stylesheets { get; init; } = [];

    /// <summary>Minimum table-card height (CSS value). Keeps the grid from collapsing
    /// when few rows match; default ≈ 25 rows. Empty string disables it.</summary>
    public string MinHeight { get; init; } = "64rem";

    /// <summary>Max distinct values returned by Excel-style value-count lists.</summary>
    public int FilterValuesLimit { get; init; } = 200;

    /// <summary>
    /// Max rows an expanded (deepest-level) group renders. The group header keeps the full count and
    /// a note says how many are shown, so a group of a million rows never lands in one response.
    /// </summary>
    public int MaxGroupRows { get; init; } = 500;

    /// <summary>Server-defined views every user sees in the views menu.</summary>
    public IReadOnlyList<GridSavedView> Views { get; init; } = [];

    /// <summary>Lets users save their own named views (kept in their browser).</summary>
    public bool EnableSavedViews { get; init; } = true;

    /// <summary>Formats offered by the export button and endpoint.</summary>
    public GridExportFormats ExportFormats { get; init; } = GridExportFormats.All;

    /// <summary>Row cap for the built-in CSV export; larger result sets are rejected up front.</summary>
    public int MaxExportRows { get; init; } = 100_000;

    /// <summary>
    /// Refuses an export the grid should not serve (1.12): gets the parsed query, invalid filters already left out,
    /// and answers the message to show, or null to serve it. Runs before the source is read. Null: no guard.
    /// </summary>
    public Func<GridQuery, string?>? ExportGuard { get; init; }

    /// <summary>Where aggregate rows are rendered; only columns with <c>Aggregate(...)</c> show values.</summary>
    public GridAggregateRows AggregateRows { get; init; } = GridAggregateRows.Footer | GridAggregateRows.GroupHeader;

    /// <summary>Virtual scrolling instead of paging (null: classic pager).</summary>
    public GridVirtualScroll? VirtualScroll { get; init; }

    /// <summary>
    /// Keyset (seek) paging: next / previous / first with an opaque cursor, no OFFSET and no exact
    /// count. Null (default) keeps page numbers. Needs a data source that implements
    /// <c>IGridKeysetSource</c>, such as <c>EFCoreGridDataSource</c>.
    /// </summary>
    public GridKeysetPaging<T>? Keyset { get; init; }

    /// <summary>
    /// Names of the values this grid takes from the route (<c>/c/{tenant}/…</c>, <c>/plans/{planId}/…</c>)
    /// and hands to its data source as <c>GridQuery.Context</c>. Never read from the query string.
    /// A request that lacks one of them is answered 404.
    /// </summary>
    public IReadOnlyList<string> ContextParameters { get; init; } = [];

    /// <summary>
    /// Max filtered rows a value list looks at (null: all of them). With a limit the list holds the
    /// values found in those rows and shows no counts.
    /// </summary>
    public int? FilterValuesScanLimit { get; init; }

    /// <summary>
    /// The zone a date-only end of a range filter is read in, on a date-and-time column (<see cref="DateTime"/> or
    /// <see cref="DateTimeOffset"/> values that are UTC instants): the day runs from that zone's midnight to its
    /// next one. Null (default): the days are UTC days.
    /// </summary>
    public TimeZoneInfo? TimeZone { get; init; }

    /// <summary>Drop zone above the table: drag a column header in to group by it, drag chips to reorder levels.</summary>
    public bool EnableGroupPanel { get; init; } = true;

    /// <summary>The search box of the toolbar (default: yes). Without it a <c>q</c> in the request is ignored.</summary>
    public bool EnableSearch { get; init; } = true;

    /// <summary>Toolbar menu to show/hide columns (choice persisted per browser and in the URL).</summary>
    public bool EnableColumnChooser { get; init; } = true;

    /// <summary>
    /// Light/dark button in the toolbar (it toggles <c>.dark</c> on the document). Off for a host that owns its theme: the
    /// grid then follows whatever <c>.dark</c> the host sets.
    /// </summary>
    public bool EnableThemeToggle { get; init; } = true;

    /// <summary>Drag handles on the column headers (widths persisted per browser).</summary>
    public bool EnableColumnResize { get; init; } = true;

    public string EmptyMessage { get; init; } = "No records found.";
    public bool EnableRowSelection { get; init; }
    public Func<T, string?>? RowKey { get; init; }

    /// <summary>Whether the selection survives a change of page, sort, filters or search (default: it does).</summary>
    public GridSelectionScope SelectionScope { get; init; } = GridSelectionScope.All;

    /// <summary>
    /// Rows the user may select; null means every row. A row that fails it renders a disabled
    /// checkbox and is skipped by "select all".
    /// </summary>
    public Func<T, bool>? RowSelectable { get; init; }

    /// <summary>
    /// Whether the request may select rows; null means every one may. Without it the grid renders, page and rows alike, as one
    /// without row selection. It only shapes the page: the host still authorizes what its bulk actions call.
    /// </summary>
    public Func<GridRequestContext, bool>? RowSelectionWhen { get; init; }

    /// <summary>The selection bar offers to export the selected rows, with a <c>POST …/export</c> the host serves (default: yes).</summary>
    public bool SelectionExport { get; init; } = true;

    /// <summary>
    /// Host-defined buttons in the selection bar. Each one raises <c>netgrid:bulk-action</c> with the
    /// selected keys; nothing runs on the server.
    /// </summary>
    public IReadOnlyList<GridBulkAction<T>> BulkActions { get; init; } = [];

    /// <summary>Whole-row link: clicking the row (outside its controls) navigates here.</summary>
    public Func<T, string?>? RowLink { get; init; }

    /// <summary>Browsing context for <see cref="RowLink"/> (e.g. "_top" out of an iframe, "_blank").</summary>
    public string? RowLinkTarget { get; init; }

    /// <summary>
    /// Whole-row event: clicking the row (outside its controls) raises <c>netgrid:action</c> with
    /// this name and the row key, like an Event row action. Mutually exclusive with <see cref="RowLink"/>.
    /// </summary>
    public string? RowEvent { get; init; }

    /// <summary>
    /// Expandable row detail: URL of an HTML fragment fetched only when the row is expanded (and
    /// cached on the client). Rows for which it returns null get no expander.
    /// </summary>
    public Func<T, string?>? RowDetail { get; init; }

    /// <summary>
    /// CSS selector of the element of the host page that shows the detail (<c>"#order-lines"</c>).
    /// With it the detail of a row is not a row underneath: activating a row puts its fragment in
    /// that element, one row at a time (master and detail). Null: the detail expands under its row.
    /// </summary>
    public string? RowDetailTarget { get; init; }

    /// <summary>Links/buttons rendered in a trailing actions column.</summary>
    public IReadOnlyList<GridRowAction<T>> RowActions { get; init; } = [];

    /// <summary>Keeps the actions column stuck to the right edge during horizontal scroll.</summary>
    public bool RowActionsPinned { get; init; }

    /// <summary>The breakpoint below which the actions column is hidden; <c>None</c> always shows it.</summary>
    public ResponsiveBreakpoint RowActionsHideBelow { get; init; }

    /// <summary>Header of the actions column; null uses the localized "Actions".</summary>
    public string? RowActionsHeader { get; init; }

    public bool HasRowActions => RowActions.Count > 0;
    public bool HasRowDetail => RowDetail is not null;

    /// <summary>
    /// Where the grid keeps its state in the address of its page (see <see cref="GridUrlState"/>).
    /// Null, the default: the plain parameters on a page, nothing when it is rendered as the detail of
    /// a row. <c>GridRequestValues.WithUrlState</c> changes it for one render.
    /// </summary>
    public GridUrlState? UrlState { get; init; }

    /// <summary>
    /// The grid loads its rows when it is first seen, not with the page: its first paint asks the
    /// data source for nothing (see <c>WithDeferredLoad</c>).
    /// <c>GridRequestValues.WithDeferredLoad</c> changes it for one render.
    /// </summary>
    public bool DeferredLoad { get; init; }
    public IReadOnlyList<GridNavLink> NavLinks { get; init; } = [];

    private Dictionary<string, GridColumn<T>>? _columnIndex;
    private GridColumn<T>[]? _aggregateColumns;
    private GridColumn<T>[]? _displayColumns;

    /// <summary>
    /// Visible columns in their default display order: left-pinned first, then the rest, then
    /// right-pinned (each group keeps the configured order). Pinned columns must sit at their edge
    /// for CSS sticky to keep them in view.
    /// </summary>
    public IReadOnlyList<GridColumn<T>> DisplayColumns => _displayColumns ??=
    [
        .. Columns.Where(static c => c.IsVisible && c.IsPinned),
        .. Columns.Where(static c => c.IsVisible && !c.IsPinned && !c.IsPinnedRight),
        .. Columns.Where(static c => c.IsVisible && c.IsPinnedRight)
    ];

    /// <summary>Visible columns that declare at least one aggregate function.</summary>
    public IReadOnlyList<GridColumn<T>> AggregateColumns =>
        _aggregateColumns ??= Columns.Where(static c => c.IsVisible && c.HasAggregates).ToArray();

    public bool ShowsAggregates(GridAggregateRows rows) => (AggregateRows & rows) != 0 && AggregateColumns.Count > 0;

    public bool TryGetColumn(string? field, out GridColumn<T> column)
    {
        if (field is null)
        {
            column = null!;
            return false;
        }

        _columnIndex ??= Columns.ToDictionary(static c => c.Field, static c => c, StringComparer.Ordinal);
        return _columnIndex.TryGetValue(field, out column!);
    }
}
