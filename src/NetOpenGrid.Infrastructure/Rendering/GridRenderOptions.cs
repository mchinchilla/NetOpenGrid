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
}
