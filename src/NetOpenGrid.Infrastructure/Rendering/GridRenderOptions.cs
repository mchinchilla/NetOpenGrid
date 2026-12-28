using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.Results;

namespace NetOpenGrid.Infrastructure.Rendering;

/// <summary>What one render of a grid's fragment or shell may vary, besides the page of rows.</summary>
public sealed class GridRenderOptions<TItem>
{
    /// <summary>
    /// Column order the user chose. Null or empty keeps the configured order; visible columns
    /// missing from it go at the end.
    /// </summary>
    public IReadOnlyList<GridColumn<TItem>>? ColumnOrder { get; init; }

    /// <summary>Aggregates of the whole filtered set for the totals rows; null when the grid shows none.</summary>
    public GridAggregates? Totals { get; init; }

    /// <summary>Columns the user hid: the header keeps them with the <c>hidden</c> attribute, the body leaves them out.</summary>
    public IReadOnlySet<string>? HiddenFields { get; init; }

    /// <summary>Readable labels for the values of the active filters (field → raw value → label).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? FilterLabels { get; init; }

    /// <summary>Fields with a filter whose value does not parse (it matches nothing); their chips are marked.</summary>
    public IReadOnlyList<string>? InvalidFilters { get; init; }

    /// <summary>
    /// Prefix of the data endpoints this grid's client calls (<c>/c/acme/grids</c>), with any route
    /// parameter of the mount already filled in. Null or empty: the prefix of
    /// <c>NetOpenGridAssetOptions.RoutePrefix</c>.
    /// </summary>
    public string? RoutePrefix { get; init; }

    /// <summary>
    /// Where this grid keeps its state in the address of the page, as resolved for this render; the
    /// client is told in the state block when it is not <see cref="GridUrlState.Root"/>.
    /// </summary>
    public GridUrlState UrlState { get; init; } = GridUrlState.Root;

    /// <summary>
    /// The render did not see the address of the page the grid will be on (it is the detail of a
    /// row, asked for with a request of its own): the client applies what the address has for it.
    /// </summary>
    public bool Detached { get; init; }

    /// <summary>
    /// The grid loads its rows when it is first seen: the body is one "Loading..." row, whatever the
    /// page result has, and the client is told in the state block.
    /// </summary>
    public bool Deferred { get; init; }

    /// <summary>This render offers no way of exporting, whatever formats the grid has.</summary>
    public bool ExportHidden { get; init; }
}
