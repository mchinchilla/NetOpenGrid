using NetOpenGrid.Domain.GridQuerying;
using System.Text.Json;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Columns;

namespace NetOpenGrid.Application.Json;

/// <summary>
/// Fluent builder for <see cref="GridOptions{JsonElement}"/> (JSON mode).
/// Mirrors <see cref="Builders.GridOptionsBuilder{T}"/> semantics without typed selectors.
/// </summary>
public sealed class JsonGridOptionsBuilder
{
    private readonly List<GridColumn<JsonElement>> _columns = [];
    private readonly HashSet<string> _fields = new(StringComparer.Ordinal);
    private string? _id;
    private string _title = "Data grid";
    private string _subtitle = string.Empty;
    private int _defaultPageSize = 25;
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
    private GridAggregateRows _aggregateRows = GridAggregateRows.Footer | GridAggregateRows.GroupHeader;
    private string _emptyMessage = "No records found.";
    private Func<JsonElement, string?>? _rowKey;
    private Func<JsonElement, string?>? _rowLink;
    private string? _rowLinkTarget;
    private string? _rowEvent;
    private Func<JsonElement, string?>? _rowDetail;
    private string? _rowDetailTarget;
    private GridUrlState? _urlState;
    private bool _deferredLoad;
    private IReadOnlyList<GridRowAction<JsonElement>> _rowActions = [];
    private string? _rowActionsHeader;
    private bool _rowActionsPinned;
    private ResponsiveBreakpoint _rowActionsHideBelow;
    private bool _enableRowSelection;
    private Func<GridRequestContext, bool>? _rowSelectionWhen;
    private bool _selectionExport = true;
    private GridSelectionScope _selectionScope = GridSelectionScope.All;
    private Func<JsonElement, bool>? _rowSelectable;
    private readonly List<GridBulkAction<JsonElement>> _bulkActions = [];
    private List<GridNavLink> _navLinks = [];

    public JsonGridOptionsBuilder WithId(string id) { _id = id; return this; }
    public JsonGridOptionsBuilder WithTitle(string title) { _title = title; return this; }
    public JsonGridOptionsBuilder WithSubtitle(string subtitle) { _subtitle = subtitle; return this; }
    public JsonGridOptionsBuilder WithDefaultPageSize(int pageSize) { _defaultPageSize = pageSize; return this; }
    public JsonGridOptionsBuilder WithMaxPageSize(int maxPageSize) { _maxPageSize = maxPageSize; return this; }
    public JsonGridOptionsBuilder WithPageSizeChoices(params int[] choices) { _pageSizeChoices = choices; return this; }
    public JsonGridOptionsBuilder WithDebounce(int milliseconds) { _debounceMilliseconds = milliseconds; return this; }
    public JsonGridOptionsBuilder WithTheme(string themeName) { _theme = themeName; return this; }
    /// <summary>Brand colour of this grid (see <c>GridOptionsBuilder.WithBrandColor</c>).</summary>
    public JsonGridOptionsBuilder WithBrandColor(string color) { _brandColor = GridCssColor.Validate(color); return this; }
    /// <summary>Stylesheet linked after the theme in this grid's document (see <c>GridOptionsBuilder.WithStylesheet</c>).</summary>
    public JsonGridOptionsBuilder WithStylesheet(string url) { _stylesheets.Add(GridUrl.ValidateStylesheet(url)); return this; }
    public JsonGridOptionsBuilder WithMinHeight(string minHeight) { _minHeight = minHeight?.Trim() ?? string.Empty; return this; }
    public JsonGridOptionsBuilder WithFilterValuesLimit(int limit) { _filterValuesLimit = Math.Max(limit, 1); return this; }
    public JsonGridOptionsBuilder WithMaxGroupRows(int limit) { _maxGroupRows = Math.Max(limit, 1); return this; }
    /// <summary>Virtual scrolling instead of paging (see <c>GridOptionsBuilder.WithVirtualScroll</c>).</summary>
    public JsonGridOptionsBuilder WithVirtualScroll(int blockSize = 100, string height = "70vh")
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

    public JsonGridOptionsBuilder WithGroupPanel(bool enabled = true) { _enableGroupPanel = enabled; return this; }
    public JsonGridOptionsBuilder WithColumnChooser(bool enabled = true) { _enableColumnChooser = enabled; return this; }

    /// <summary>
    /// False takes the search box out of the toolbar, for a grid with nothing to look for by text (default: on). A search that comes
    /// in the address (<c>q</c>) is ignored then: rows are never hidden by a search nobody can see.
    /// </summary>
    public JsonGridOptionsBuilder WithSearch(bool enabled = true) { _enableSearch = enabled; return this; }

    /// <summary>Heading level of the toolbar title (1–6, default 1): 2 when the host page already has its own &lt;h1&gt;.</summary>
    public JsonGridOptionsBuilder WithHeadingLevel(int level)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, 6);
        _headingLevel = level;
        return this;
    }

    /// <summary>Light/dark button in the toolbar (on by default). Turn it off when the host page owns the theme.</summary>
    public JsonGridOptionsBuilder WithThemeToggle(bool enabled = true) { _enableThemeToggle = enabled; return this; }
    public JsonGridOptionsBuilder WithColumnResize(bool enabled = true) { _enableColumnResize = enabled; return this; }
    public JsonGridOptionsBuilder WithAggregateRows(GridAggregateRows rows) { _aggregateRows = rows; return this; }
    /// <summary>
    /// A predefined view every user sees, as the grid's own query string
    /// (e.g. <c>"filter=status:equals:delivered&amp;sort=total:desc"</c>). Validated at Build().
    /// </summary>
    public JsonGridOptionsBuilder AddView(string name, string query)
    {
        _views.Add((name, query));
        return this;
    }

    /// <summary>Lets users save their own views in the browser (on by default).</summary>
    public JsonGridOptionsBuilder WithSavedViews(bool enabled = true)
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

    public JsonGridOptionsBuilder WithExportFormats(GridExportFormats formats) { _exportFormats = formats; return this; }
    public JsonGridOptionsBuilder WithMaxExportRows(int maxRows) { _maxExportRows = Math.Max(maxRows, 1); return this; }

    /// <summary>Refuses an export the grid should not serve; see <c>GridOptionsBuilder.WithExportGuard</c>.</summary>
    public JsonGridOptionsBuilder WithExportGuard(Func<GridQuery, string?> guard) { _exportGuard = guard ?? throw new ArgumentNullException(nameof(guard)); return this; }
    public JsonGridOptionsBuilder WithEmptyMessage(string message) { _emptyMessage = message; return this; }
    public JsonGridOptionsBuilder WithNavLinks(params GridNavLink[] links) { _navLinks = [.. links]; return this; }

    /// <summary>Stable, unique key per row (used by row actions; EnableRowSelection sets it too).</summary>
    public JsonGridOptionsBuilder WithRowKey(Func<JsonElement, string?> rowKey)
    {
        ArgumentNullException.ThrowIfNull(rowKey);
        _rowKey = rowKey;
        return this;
    }

    /// <summary>
    /// Makes the whole row clickable. Clicks on the row's own controls, text selection and
    /// unsafe URL schemes are ignored; Ctrl/Cmd+click and middle click open a new tab.
    /// </summary>
    public JsonGridOptionsBuilder WithRowLink(Func<JsonElement, string?> href, string? target = null)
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
    public JsonGridOptionsBuilder WithRowEvent(string name)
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
    public JsonGridOptionsBuilder WithRowDetail(Func<JsonElement, string?> url)
    {
        ArgumentNullException.ThrowIfNull(url);
        _rowDetail = url;
        _rowDetailTarget = null;
        return this;
    }

    /// <summary>
    /// Master and detail: activating a row fetches the HTML fragment at <paramref name="url"/> and
    /// puts it in the element of the host page that <paramref name="target"/> selects
    /// (<c>"#order-lines"</c>), not in a row underneath. One row is active at a time; it is kept in
    /// the address as <c>detail</c> and raises <c>netgrid:detail</c> on the grid.
    /// </summary>
    public JsonGridOptionsBuilder WithRowDetail(Func<JsonElement, string?> url, string target)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        _rowDetail = url;
        _rowDetailTarget = target.Trim();
        return this;
    }

    /// <summary>
    /// Where the grid keeps its state in the address of its page: the plain parameters
    /// (<c>GridUrlState.Root</c>), parameters of its own (<c>GridUrlState.Prefixed("tops")</c> →
    /// <c>tops.page</c>, <c>tops.sort</c>…) or nowhere (<c>GridUrlState.None</c>). A page with several
    /// grids gives each one but the first a prefix; <c>GridRequestValues.WithUrlState(...)</c> sets it
    /// for one render.
    /// </summary>
    public JsonGridOptionsBuilder WithUrlState(GridUrlState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _urlState = state;
        return this;
    }

    /// <summary>
    /// The grid loads its rows when it is first seen, not with the page: its first paint asks the
    /// data source for nothing and shows one "Loading..." row, and the client asks for the rows the
    /// first time the grid is on screen or when the host page sends <c>netgrid:activate</c>.
    /// <c>GridRequestValues.WithDeferredLoad(...)</c> sets it for one render.
    /// </summary>
    public JsonGridOptionsBuilder WithDeferredLoad(bool deferred = true)
    {
        _deferredLoad = deferred;
        return this;
    }

    /// <summary>Trailing column of per-row links and event buttons.</summary>
    public JsonGridOptionsBuilder WithRowActions(Action<GridRowActionsBuilder<JsonElement>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new GridRowActionsBuilder<JsonElement>();
        configure(builder);
        _rowActions = builder.Build();
        _rowActionsHeader = builder.HeaderText;
        _rowActionsPinned = builder.IsPinned;
        _rowActionsHideBelow = builder.HiddenBelow;
        return this;
    }

    public JsonGridOptionsBuilder EnableRowSelection(Func<JsonElement, string?> rowKey)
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
    public JsonGridOptionsBuilder WithSelectionScope(GridSelectionScope scope)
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
    public JsonGridOptionsBuilder RowSelectionWhen(Func<GridRequestContext, bool> condition)
    {
        ArgumentNullException.ThrowIfNull(condition);
        _rowSelectionWhen = condition;
        return this;
    }

    /// <summary>
    /// False takes "Export" out of the selection bar, for a host that does not serve its <c>POST …/export</c>. The toolbar's export
    /// (<see cref="WithExportFormats"/>) does not change. Needs <c>EnableRowSelection</c>.
    /// </summary>
    public JsonGridOptionsBuilder WithSelectionExport(bool enabled = true)
    {
        _selectionExport = enabled;
        return this;
    }

    /// <summary>
    /// Limits which rows can be selected: a row that fails <paramref name="predicate"/> gets a
    /// disabled checkbox and "select all" skips it. Needs <c>EnableRowSelection</c>.
    /// </summary>
    public JsonGridOptionsBuilder RowSelectable(Func<JsonElement, bool> predicate)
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
    public JsonGridOptionsBuilder AddBulkAction(string name, Action<GridBulkActionBuilder<JsonElement>>? configure = null)
    {
        _bulkActions.Add(GridBulkActionRules.Create(name, configure, _bulkActions));
        return this;
    }

    public JsonGridOptionsBuilder AddColumn(string field, Action<JsonColumnBuilder>? configure = null)
    {
        var columnBuilder = new JsonColumnBuilder(field);
        configure?.Invoke(columnBuilder);

        if (!_fields.Add(columnBuilder.Field))
        {
            throw new GridConfigurationException($"Duplicate grid column field '{columnBuilder.Field}'.");
        }

        _columns.Add(columnBuilder.Build());
        return this;
    }

    public GridOptions<JsonElement> Build()
    {
        if (string.IsNullOrWhiteSpace(_id))
        {
            throw new GridConfigurationException("Grid id is required. Call WithId().");
        }

        if (_columns.Count == 0)
        {
            throw new GridConfigurationException("At least one column is required.");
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

        if (_pageSizeChoices.Length == 0 || _pageSizeChoices.Any(static c => c is < 1))
        {
            throw new GridConfigurationException("Invalid page size choices.");
        }

        return new GridOptions<JsonElement>
        {
            Id = _id,
            Title = _title,
            Subtitle = _subtitle,
            Columns = _columns.ToArray(),
            DefaultPageSize = Math.Clamp(_defaultPageSize, 1, Math.Max(_maxPageSize, 1)),
            MaxPageSize = Math.Max(_maxPageSize, 1),
            PageSizeChoices = _pageSizeChoices.Distinct().Order().ToArray(),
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
            EnableGroupPanel = _enableGroupPanel,
            VirtualScroll = _virtualScroll,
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
}
