using System.Linq.Expressions;
using System.Text.RegularExpressions;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Application.Builders;

/// <summary>
/// Fluent builder producing an immutable <see cref="GridOptions{T}"/>.
/// Validation happens once at Build(); the request path never re-validates.
/// </summary>
public sealed class GridOptionsBuilder<T>
{
    private readonly List<GridColumn<T>> _columns = [];
    private readonly HashSet<string> _fields = new(StringComparer.Ordinal);
    private string? _id;
    private string _title = "Data grid";
    private string _subtitle = string.Empty;
    private int _defaultPageSize = PageRequest.DefaultPageSize;
    private int _maxPageSize = 500;
    private int[] _pageSizeChoices = [10, 25, 50, 100];
    private int _debounceMilliseconds = 300;
    private string _theme = "grid";
    private string? _brandColor;
    private readonly List<string> _stylesheets = [];
    private string _minHeight = "64rem";
    private int _filterValuesLimit = 200;
    private int _maxGroupRows = 500;
    private int _maxExportRows = 100_000;
    private Func<GridQuery, string?>? _exportGuard;
    private GridExportFormats _exportFormats = GridExportFormats.All;
    private readonly List<(string Name, string Query)> _views = [];
    private bool _enableSavedViews = true;
    private bool _enableColumnResize = true;
    private bool _enableColumnChooser = true;
    private bool _enableSearch = true;
    private bool _enableThemeToggle = true;
    private int _headingLevel = 1;
    private bool _enableGroupPanel = true;
    private GridVirtualScroll? _virtualScroll;
    private GridKeysetPaging<T>? _keyset;
    private string[] _contextParameters = [];
    private int? _filterValuesScanLimit;
    private TimeZoneInfo? _timeZone;
    private GridAggregateRows _aggregateRows = GridAggregateRows.Footer | GridAggregateRows.GroupHeader;
    private string _emptyMessage = "No records found.";
    private Func<T, string?>? _rowKey;
    private bool _enableRowSelection;
    private Func<GridRequestContext, bool>? _rowSelectionWhen;
    private bool _selectionExport = true;
    private GridSelectionScope _selectionScope = GridSelectionScope.All;
    private Func<T, bool>? _rowSelectable;
    private readonly List<GridBulkAction<T>> _bulkActions = [];
    private Func<T, string?>? _rowLink;
    private string? _rowLinkTarget;
    private string? _rowEvent;
    private Func<T, string?>? _rowDetail;
    private string? _rowDetailTarget;
    private GridUrlState? _urlState;
    private bool _deferredLoad;
    private IReadOnlyList<GridRowAction<T>> _rowActions = [];
    private string? _rowActionsHeader;
    private bool _rowActionsPinned;
    private ResponsiveBreakpoint _rowActionsHideBelow;
    private List<GridNavLink> _navLinks = [];

    public GridOptionsBuilder<T> WithId(string id)
    {
        _id = id;
        return this;
    }

    public GridOptionsBuilder<T> WithTitle(string title)
    {
        _title = title;
        return this;
    }

    public GridOptionsBuilder<T> WithSubtitle(string subtitle)
    {
        _subtitle = subtitle;
        return this;
    }

    public GridOptionsBuilder<T> WithDefaultPageSize(int pageSize)
    {
        _defaultPageSize = pageSize;
        return this;
    }

    public GridOptionsBuilder<T> WithMaxPageSize(int maxPageSize)
    {
        _maxPageSize = maxPageSize;
        return this;
    }

    public GridOptionsBuilder<T> WithPageSizeChoices(params int[] choices)
    {
        _pageSizeChoices = choices;
        return this;
    }

    public GridOptionsBuilder<T> WithDebounce(int milliseconds)
    {
        _debounceMilliseconds = milliseconds;
        return this;
    }

    public GridOptionsBuilder<T> WithTheme(string themeName)
    {
        _theme = themeName;
        return this;
    }

    /// <summary>
    /// Brand colour of this grid (the <c>brand-600</c> step: primary buttons, links, focus rings);
    /// the theme mixes the lighter and darker steps from it. Overrides
    /// <c>NetOpenGridAssetOptions.BrandColor</c> in this grid's own document. Accepts <c>#rrggbb</c>,
    /// a named colour or one colour function (<c>oklch(0.6 0.118 185)</c>); anything else throws.
    /// </summary>
    public GridOptionsBuilder<T> WithBrandColor(string color)
    {
        _brandColor = GridCssColor.Validate(color);
        return this;
    }

    /// <summary>
    /// Links a stylesheet in this grid's own document, after the theme and the global
    /// <c>ExtraStylesheets</c>, so small overrides win. Relative or http(s) URLs only; call it
    /// again to add more.
    /// </summary>
    public GridOptionsBuilder<T> WithStylesheet(string url)
    {
        _stylesheets.Add(GridUrl.ValidateStylesheet(url));
        return this;
    }

    /// <summary>Minimum table-card height (CSS value, default ≈25 rows). Pass "" to disable.</summary>
    public GridOptionsBuilder<T> WithMinHeight(string minHeight)
    {
        _minHeight = minHeight?.Trim() ?? string.Empty;
        return this;
    }

    /// <summary>Max distinct values returned by Excel-style value-count lists.</summary>
    public GridOptionsBuilder<T> WithFilterValuesLimit(int limit)
    {
        _filterValuesLimit = Math.Max(limit, 1);
        return this;
    }

    /// <summary>
    /// Bounds the work of a value list: it only looks at the first <paramref name="rows"/> filtered
    /// rows (whichever the database reads first) and shows the values found there, without counts.
    /// For tables where grouping every filtered row to count each value costs too much.
    /// </summary>
    public GridOptionsBuilder<T> WithFilterValuesScanLimit(int rows)
    {
        if (rows < 1)
        {
            throw new GridConfigurationException("The filter values scan limit must be at least 1.");
        }

        _filterValuesScanLimit = rows;
        return this;
    }

    /// <summary>
    /// Reads the date-only ends of range filters in <paramref name="timeZone"/>: on a date-and-time column whose
    /// values are UTC instants (a PostgreSQL <c>timestamptz</c>, say), <c>2026-03-01..2026-03-31</c> runs from
    /// midnight of 1 March in that zone to midnight of 1 April there. Ends with a time of day are not changed.
    /// Without it the days are UTC days.
    /// </summary>
    public GridOptionsBuilder<T> WithTimeZone(TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        _timeZone = timeZone;
        return this;
    }

    /// <summary>
    /// Pages by keyset (seek) instead of OFFSET: the grid offers next, previous and first, the SQL
    /// has no OFFSET and nothing counts the whole result. Declare the total order, ending in a key
    /// that is unique per row:
    /// <code>
    /// .WithKeysetPaging(k =&gt; k.Descending(c =&gt; c.StartedAt).Descending(c =&gt; c.Id))
    /// </code>
    /// That order is the grid's default. When the user sorts by a column, the column goes first and
    /// the declared keys break the ties, so the order stays total. Every sortable column therefore
    /// needs an expression selector (<c>AddColumn(x =&gt; x.Prop)</c>). "Last page", "go to page N",
    /// grouping and virtual scroll are not available in this mode.
    /// </summary>
    public GridOptionsBuilder<T> WithKeysetPaging(Action<GridKeysetBuilder<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new GridKeysetBuilder<T>();
        configure(builder);
        _keyset = builder.Build();
        return this;
    }

    /// <summary>
    /// Declares the values this grid takes from the route, by name: the tenant of
    /// <c>/c/{tenant}/grids/…</c>, the parent of <c>/plans/{planId}/grids/…</c>. The data source gets
    /// them in <c>GridQuery.Context</c>, next to the request's services. They are read from the route
    /// values (or set by the host in code), never from the query string, and a request without one
    /// of them gets a 404.
    /// </summary>
    public GridOptionsBuilder<T> WithContextParameters(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name) || !ContextParameterPattern.IsMatch(name))
            {
                throw new GridConfigurationException(
                    $"Context parameter '{name}' is invalid. Use the name of a route parameter: letters, digits or '_', starting with a letter.");
            }

            if (string.Equals(name, "gridId", StringComparison.OrdinalIgnoreCase))
            {
                throw new GridConfigurationException("'gridId' is the grid's own route parameter and cannot be a context parameter.");
            }
        }

        _contextParameters = names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return this;
    }

    /// <summary>Max rows an expanded group renders (default 500); the header keeps the full count.</summary>
    public GridOptionsBuilder<T> WithMaxGroupRows(int limit)
    {
        _maxGroupRows = Math.Max(limit, 1);
        return this;
    }

    /// <summary>
    /// Replaces the pager with virtual scrolling: a viewport of <paramref name="height"/> (CSS) that
    /// loads rows in blocks of <paramref name="blockSize"/> while scrolling. The page size becomes the
    /// block size (and MaxPageSize grows to fit it). Grouped views keep paging.
    /// </summary>
    public GridOptionsBuilder<T> WithVirtualScroll(int blockSize = 100, string height = "70vh")
    {
        if (blockSize is < 20 or > 1000)
        {
            throw new GridConfigurationException("Virtual scroll blockSize must be between 20 and 1000.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(height);
        _virtualScroll = new GridVirtualScroll(blockSize, height.Trim());
        _maxPageSize = Math.Max(_maxPageSize, blockSize);
        _defaultPageSize = blockSize;
        _pageSizeChoices = [blockSize];
        return this;
    }

    /// <summary>Group panel above the table (on by default); off falls back to plain group chips.</summary>
    public GridOptionsBuilder<T> WithGroupPanel(bool enabled = true)
    {
        _enableGroupPanel = enabled;
        return this;
    }

    /// <summary>
    /// False takes the search box out of the toolbar, for a grid with nothing to look for by text (default: on). A search that comes
    /// in the address (<c>q</c>) is ignored then: rows are never hidden by a search nobody can see.
    /// </summary>
    public GridOptionsBuilder<T> WithSearch(bool enabled = true)
    {
        _enableSearch = enabled;
        return this;
    }

    /// <summary>Toolbar menu to show/hide columns (on by default).</summary>
    public GridOptionsBuilder<T> WithColumnChooser(bool enabled = true)
    {
        _enableColumnChooser = enabled;
        return this;
    }

    /// <summary>Heading level of the toolbar title (1–6, default 1): 2 when the host page already has its own &lt;h1&gt;.</summary>
    public GridOptionsBuilder<T> WithHeadingLevel(int level)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, 6);
        _headingLevel = level;
        return this;
    }

    /// <summary>Light/dark button in the toolbar (on by default). Turn it off when the host page owns the theme.</summary>
    public GridOptionsBuilder<T> WithThemeToggle(bool enabled = true)
    {
        _enableThemeToggle = enabled;
        return this;
    }

    /// <summary>Column resizing from the header edge (on by default; widths persist per browser).</summary>
    public GridOptionsBuilder<T> WithColumnResize(bool enabled = true)
    {
        _enableColumnResize = enabled;
        return this;
    }

    /// <summary>Where aggregate rows are rendered (default: table footer + group headers).</summary>
    public GridOptionsBuilder<T> WithAggregateRows(GridAggregateRows rows)
    {
        _aggregateRows = rows;
        return this;
    }

    /// <summary>
    /// A predefined view every user sees, as the grid's own query string
    /// (e.g. <c>"filter=status:equals:delivered&amp;sort=total:desc"</c>). Validated at Build().
    /// </summary>
    public GridOptionsBuilder<T> AddView(string name, string query)
    {
        _views.Add((name, query));
        return this;
    }

    /// <summary>Lets users save their own views in the browser (on by default).</summary>
    public GridOptionsBuilder<T> WithSavedViews(bool enabled = true)
    {
        _enableSavedViews = enabled;
        return this;
    }

    private IReadOnlyList<GridSavedView> BuildViews()
    {
        var fields = new HashSet<string>(_columns.Select(static c => c.Field), StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return _views.Select(v => GridSavedViewValidator.Validate(v.Name, v.Query, fields, names)).ToArray();
    }

    /// <summary>Export formats offered (default CSV and xlsx); <see cref="GridExportFormats.None"/> removes the export.</summary>
    public GridOptionsBuilder<T> WithExportFormats(GridExportFormats formats)
    {
        _exportFormats = formats;
        return this;
    }

    /// <summary>
    /// Refuses an export the grid should not serve, such as one without a bounded period: <paramref name="guard"/>
    /// gets the parsed query (invalid filters left out) and answers the message to show, or null to serve it. It runs
    /// before the source is read; the endpoint answers 422 with the message, and the client shows it in the grid.
    /// </summary>
    public GridOptionsBuilder<T> WithExportGuard(Func<GridQuery, string?> guard)
    {
        _exportGuard = guard ?? throw new ArgumentNullException(nameof(guard));
        return this;
    }

    /// <summary>Row cap for the built-in CSV export; larger result sets are rejected up front.</summary>
    public GridOptionsBuilder<T> WithMaxExportRows(int maxRows)
    {
        _maxExportRows = Math.Max(maxRows, 1);
        return this;
    }

    public GridOptionsBuilder<T> WithEmptyMessage(string message)
    {
        _emptyMessage = message;
        return this;
    }

    /// <summary>Stable, unique key per row (used by row actions; EnableRowSelection sets it too).</summary>
    public GridOptionsBuilder<T> WithRowKey(Func<T, string?> rowKey)
    {
        ArgumentNullException.ThrowIfNull(rowKey);
        _rowKey = rowKey;
        return this;
    }

    /// <summary>
    /// Makes the whole row clickable. Clicks on the row's own controls, text selection and
    /// unsafe URL schemes are ignored; Ctrl/Cmd+click and middle click open a new tab.
    /// </summary>
    public GridOptionsBuilder<T> WithRowLink(Func<T, string?> href, string? target = null)
    {
        ArgumentNullException.ThrowIfNull(href);
        _rowLink = href;
        _rowLinkTarget = string.IsNullOrWhiteSpace(target) ? null : target;
        return this;
    }

    /// <summary>
    /// Makes the whole row raise <c>netgrid:action</c> with <paramref name="name"/> and the row key
    /// when clicked (or on Enter), for the host page to open a panel or a dialog. Needs a row key;
    /// a row is a link or an event, not both.
    /// </summary>
    public GridOptionsBuilder<T> WithRowEvent(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _rowEvent = name;
        return this;
    }

    /// <summary>
    /// Adds a leading expander column: expanding a row fetches the HTML fragment at
    /// <paramref name="url"/> and shows it in a full-width row underneath. Nothing is rendered or
    /// requested until a row is expanded, and each fragment is fetched once and cached on the
    /// client. Rows for which <paramref name="url"/> returns null (or an unsafe URL) get no expander.
    /// </summary>
    public GridOptionsBuilder<T> WithRowDetail(Func<T, string?> url)
    {
        ArgumentNullException.ThrowIfNull(url);
        _rowDetail = url;
        _rowDetailTarget = null;
        return this;
    }

    /// <summary>
    /// Master and detail: activating a row (its expander, a click on it, Enter) fetches the HTML
    /// fragment at <paramref name="url"/> and puts it in the element of the host page that
    /// <paramref name="target"/> selects (<c>"#order-lines"</c>), not in a row underneath. One row is
    /// active at a time: activating another replaces the panel, activating the same one empties it.
    /// The fragment is usually another grid, rendered by a host endpoint with
    /// <c>runtime.RenderFragmentAsync(Request.ToGridRequestValues())</c>; a grid in it that the panel
    /// replaces is torn down first. The active row is kept in the address as <c>detail</c> and raises
    /// <c>netgrid:detail</c> on the grid.
    /// </summary>
    public GridOptionsBuilder<T> WithRowDetail(Func<T, string?> url, string target)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        _rowDetail = url;
        _rowDetailTarget = target.Trim();
        return this;
    }

    /// <summary>
    /// Where the grid keeps its state (page, sort, filters, search, grouping, columns) in the address
    /// of its page. A page with several grids gives each one but the first a prefix
    /// (<c>GridUrlState.Prefixed("tops")</c> → <c>tops.page</c>, <c>tops.sort</c>…) or keeps it out of
    /// the address (<c>GridUrlState.None</c>); two grids with the same key on one page overwrite each
    /// other's parameters, which is logged as an error. Without this call the grid uses the plain
    /// parameters on a page and nothing when it is the detail of a row. A page that composes grids it
    /// does not own sets it per render instead: <c>GridRequestValues.WithUrlState(...)</c>.
    /// </summary>
    public GridOptionsBuilder<T> WithUrlState(GridUrlState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _urlState = state;
        return this;
    }

    /// <summary>
    /// The grid loads its rows when it is first seen, not with the page: for a grid in a tab that is
    /// not shown, in a closed section or far down the page. Its first paint asks the data source for
    /// nothing (no rows, count, totals or labels) and shows one "Loading..." row; the client asks for
    /// the rows, with whatever the address and the saved columns say, the first time the grid is on
    /// screen, or when the host page sends <c>netgrid:activate</c>. Until then <c>netgrid:refresh</c>
    /// does not load it. <c>GridRequestValues.WithDeferredLoad(...)</c> sets it for one render.
    /// </summary>
    public GridOptionsBuilder<T> WithDeferredLoad(bool deferred = true)
    {
        _deferredLoad = deferred;
        return this;
    }

    /// <summary>Trailing column of per-row links and event buttons.</summary>
    public GridOptionsBuilder<T> WithRowActions(Action<GridRowActionsBuilder<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new GridRowActionsBuilder<T>();
        configure(builder);
        _rowActions = builder.Build();
        _rowActionsHeader = builder.HeaderText;
        _rowActionsPinned = builder.IsPinned;
        _rowActionsHideBelow = builder.HiddenBelow;
        return this;
    }

    /// <summary>Enables client-side row selection. Keys must be stable and unique.</summary>
    public GridOptionsBuilder<T> EnableRowSelection(Func<T, string?> rowKey)
    {
        ArgumentNullException.ThrowIfNull(rowKey);
        _enableRowSelection = true;
        _rowKey = rowKey;
        return this;
    }

    /// <summary>
    /// How long a row stays selected. <see cref="GridSelectionScope.All"/> (default) keeps the selection
    /// across pages, sorts, filters and searches; <see cref="GridSelectionScope.Page"/> empties it on any
    /// of those, so bulk actions only ever receive rows the user is looking at.
    /// </summary>
    public GridOptionsBuilder<T> WithSelectionScope(GridSelectionScope scope)
    {
        _selectionScope = scope;
        return this;
    }

    /// <summary>
    /// Row selection only for the requests that pass <paramref name="condition"/>, for a grid whose bulk actions belong to some
    /// users: it gets the request's services and the grid's context parameters. The others get the grid as if it had no selection,
    /// in the page and in every rows request. It only shapes the page: authorize the endpoints your bulk actions call.
    /// Needs <c>EnableRowSelection</c>.
    /// </summary>
    public GridOptionsBuilder<T> RowSelectionWhen(Func<GridRequestContext, bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _rowSelectionWhen = condition;
        return this;
    }

    /// <summary>
    /// False takes "Export" out of the selection bar, for a host that does not serve its <c>POST …/export</c>. The toolbar's export
    /// (<see cref="WithExportFormats"/>) does not change. Needs <c>EnableRowSelection</c>.
    /// </summary>
    public GridOptionsBuilder<T> WithSelectionExport(bool enabled = true)
    {
        _selectionExport = enabled;
        return this;
    }

    /// <summary>
    /// Limits which rows can be selected: a row that fails <paramref name="predicate"/> gets a
    /// disabled checkbox and "select all" skips it. Needs <c>EnableRowSelection</c>.
    /// </summary>
    public GridOptionsBuilder<T> RowSelectable(Func<T, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        _rowSelectable = predicate;
        return this;
    }

    /// <summary>
    /// Adds a button to the selection bar. Clicking it raises <c>netgrid:bulk-action</c> with
    /// <c>{ grid, action, keys, count }</c> on the grid root (and posts the same payload to a
    /// same-origin parent when the grid lives in an iframe); the host page does the work.
    /// Needs <c>EnableRowSelection</c>.
    /// </summary>
    public GridOptionsBuilder<T> AddBulkAction(string name, Action<GridBulkActionBuilder<T>>? configure = null)
    {
        _bulkActions.Add(GridBulkActionRules.Create(name, configure, _bulkActions));
        return this;
    }

    public GridOptionsBuilder<T> WithNavLinks(params GridNavLink[] links)
    {
        _navLinks = [.. links];
        return this;
    }

    public GridOptionsBuilder<T> AddColumn<TKey>(
        string field,
        Func<T, TKey> selector,
        Action<GridColumnBuilder<T, TKey>>? configure = null)
    {
        var columnBuilder = new GridColumnBuilder<T, TKey>(field, selector);
        configure?.Invoke(columnBuilder);

        if (!_fields.Add(columnBuilder.Field))
        {
            throw new GridConfigurationException($"Duplicate grid column field '{columnBuilder.Field}'.");
        }

        _columns.Add(columnBuilder.Build());
        return this;
    }

    /// <summary>Adds a column deriving the field name from the member expression (startup-time sugar).</summary>
    public GridOptionsBuilder<T> AddColumn<TKey>(
        Expression<Func<T, TKey>> selector,
        Action<GridColumnBuilder<T, TKey>>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(selector);

        var rawName = ExtractMemberName(selector);
        var columnBuilder = new GridColumnBuilder<T, TKey>(Camelize(rawName), selector.Compile(), selector);
        columnBuilder.SetDefaultHeader(ColumnNameHumanizer.Humanize(rawName));
        configure?.Invoke(columnBuilder);

        if (!_fields.Add(columnBuilder.Field))
        {
            throw new GridConfigurationException($"Duplicate grid column field '{columnBuilder.Field}'.");
        }

        _columns.Add(columnBuilder.Build());
        return this;
    }

    public GridOptions<T> Build()
    {
        ValidateId();
        ValidatePaging();
        ValidateColumns();
        ValidateKeyset();

        return new GridOptions<T>
        {
            Id = _id!,
            Title = _title,
            Subtitle = _subtitle,
            Columns = _columns.ToArray(),
            DefaultPageSize = _defaultPageSize,
            MaxPageSize = _maxPageSize,
            PageSizeChoices = _pageSizeChoices,
            DebounceMilliseconds = _debounceMilliseconds,
            Theme = _theme,
            BrandColor = _brandColor,
            Stylesheets = _stylesheets.ToArray(),
            MinHeight = _minHeight,
            FilterValuesLimit = _filterValuesLimit,
            MaxGroupRows = _maxGroupRows,
            MaxExportRows = _maxExportRows,
            ExportGuard = _exportGuard,
            ExportFormats = _exportFormats,
            Views = BuildViews(),
            EnableSavedViews = _enableSavedViews,
            EnableColumnResize = _enableColumnResize,
            EnableColumnChooser = _enableColumnChooser,
            EnableSearch = _enableSearch,
            EnableThemeToggle = _enableThemeToggle,
            HeadingLevel = _headingLevel,
            // Keyset paging has no grouping (a group count is the very scan this mode avoids).
            EnableGroupPanel = _enableGroupPanel && _keyset is null,
            VirtualScroll = _virtualScroll,
            Keyset = _keyset,
            ContextParameters = _contextParameters,
            FilterValuesScanLimit = _filterValuesScanLimit,
            TimeZone = _timeZone,
            AggregateRows = _aggregateRows,
            EmptyMessage = _emptyMessage,
            EnableRowSelection = _enableRowSelection,
            RowKey = _rowKey,
            RowSelectable = _rowSelectable,
            RowSelectionWhen = _rowSelectionWhen,
            SelectionExport = _selectionExport,
            SelectionScope = _selectionScope,
            BulkActions = _bulkActions.ToArray(),
            RowLink = _rowLink,
            RowLinkTarget = _rowLinkTarget,
            RowEvent = _rowEvent,
            RowDetail = _rowDetail,
            RowDetailTarget = _rowDetailTarget,
            UrlState = _urlState,
            DeferredLoad = _deferredLoad,
            RowActions = _rowActions,
            RowActionsHeader = _rowActionsHeader,
            RowActionsPinned = _rowActionsPinned,
            RowActionsHideBelow = _rowActionsHideBelow,
            NavLinks = _navLinks.ToArray()
        };
    }

    private void ValidateId()
    {
        if (string.IsNullOrWhiteSpace(_id))
        {
            throw new GridConfigurationException("Grid id is required. Call WithId().");
        }

        if (!IdPattern.IsMatch(_id))
        {
            throw new GridConfigurationException(
                $"Grid id '{_id}' is invalid. Use 1-64 chars: letters, digits, '-' or '_'.");
        }
    }

    private void ValidatePaging()
    {
        if (_maxPageSize < 1)
        {
            throw new GridConfigurationException("MaxPageSize must be >= 1.");
        }

        if (_defaultPageSize is < 1 || _defaultPageSize > _maxPageSize)
        {
            throw new GridConfigurationException(
                $"DefaultPageSize ({_defaultPageSize}) must be between 1 and MaxPageSize ({_maxPageSize}).");
        }

        if (_pageSizeChoices.Length == 0)
        {
            throw new GridConfigurationException("At least one page size choice is required.");
        }

        if (_pageSizeChoices.Any(c => c is < 1 || c > _maxPageSize))
        {
            throw new GridConfigurationException($"All page size choices must be between 1 and MaxPageSize ({_maxPageSize}).");
        }

        _pageSizeChoices = _pageSizeChoices.Distinct().Order().ToArray();
    }

    private void ValidateColumns()
    {
        if (_columns.Count == 0)
        {
            throw new GridConfigurationException("At least one column is required.");
        }

        if (_columns.All(static c => !c.IsVisible))
        {
            throw new GridConfigurationException("At least one visible column is required.");
        }

        if (_enableRowSelection && _rowKey is null)
        {
            throw new GridConfigurationException("EnableRowSelection requires a RowKey function.");
        }

        GridBulkActionRules.Validate(_enableRowSelection, _bulkActions.Count > 0, _rowSelectable is not null);
        if (!_enableRowSelection && (_rowSelectionWhen is not null || !_selectionExport))
        {
            throw new GridConfigurationException("RowSelectionWhen and WithSelectionExport need row selection: call EnableRowSelection(...).");
        }

        if (_rowActions.Any(static a => a.Kind == RowActionKind.Event) && _rowKey is null)
        {
            throw new GridConfigurationException(
                "Row actions of kind Event need a row key: call WithRowKey(...) or EnableRowSelection(...).");
        }

        if (_rowEvent is not null && _rowKey is null)
        {
            throw new GridConfigurationException(
                "A row event needs a row key: call WithRowKey(...) or EnableRowSelection(...).");
        }

        if (_rowEvent is not null && _rowLink is not null)
        {
            throw new GridConfigurationException("A row is either a link or an event: use WithRowLink(...) or WithRowEvent(...), not both.");
        }
    }

    private void ValidateKeyset()
    {
        if (_keyset is null)
        {
            return;
        }

        if (_virtualScroll is not null)
        {
            throw new GridConfigurationException(
                "Keyset paging and virtual scroll cannot be combined: virtual scroll sizes its scroller from the exact total, which keyset paging never computes.");
        }

        var unsortable = _columns
            .Where(static c => c.IsSortable &&
                               (c.SelectorExpression is null || !Keyset.GridKeysetValueCodec.IsSupported(c.SelectorExpression.ReturnType)))
            .Select(static c => c.Field)
            .ToArray();

        if (unsortable.Length > 0)
        {
            throw new GridConfigurationException(
                "With keyset paging a sortable column needs an expression selector (AddColumn(x => x.Prop, ...)) of a type a cursor can carry " +
                $"(number, date, Guid, string, bool or enum). Fix or mark Sortable(false): {string.Join(", ", unsortable)}.");
        }
    }

    private static readonly Regex ContextParameterPattern = new("^[A-Za-z][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    private static string ExtractMemberName<TKey>(Expression<Func<T, TKey>> selector)
    {
        var body = selector.Body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary
            ? unary.Operand
            : selector.Body;

        return body is MemberExpression member
            ? member.Member.Name
            : throw new GridConfigurationException(
                "Expression selectors must be simple member access (e.g. e => e.Name). " +
                "Use the (field, selector) overload for computed columns.");
    }

    private static string Camelize(string name) =>
        name.Length > 0 && char.IsUpper(name[0])
            ? char.ToLowerInvariant(name[0]) + name[1..]
            : name;

    private static readonly Regex IdPattern = new("^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);
}
