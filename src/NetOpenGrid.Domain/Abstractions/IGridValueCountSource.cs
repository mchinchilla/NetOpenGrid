using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Domain.Abstractions;

public sealed record GridValueCount(string Value, int Count);

public sealed record GridValueCounts(IReadOnlyList<GridValueCount> Values, int TotalDistinct)
{
    /// <summary>
    /// There are more distinct values than the ones returned, and <see cref="TotalDistinct"/> is only
    /// a lower bound (returned + 1): the source stopped at its limit instead of listing them all.
    /// </summary>
    public bool HasMore { get; init; }

    /// <summary>
    /// False when <see cref="GridValueCount.Count"/> carries no meaning (always 0): the source only
    /// looked at a bounded sample of rows (<c>WithFilterValuesScanLimit</c>).
    /// </summary>
    public bool HasCounts { get; init; } = true;
}

/// <summary>What a value list asks for besides the query context.</summary>
/// <param name="Search">Text the listed values must contain (case-insensitive); null lists them all.</param>
/// <param name="Limit">Max values to return.</param>
/// <param name="ScanLimit">
/// Max filtered rows to look at; null looks at all of them. With a limit the list is whatever shows
/// up in those rows and carries no counts.
/// </param>
public sealed record GridValueListRequest(string? Search, int Limit, int? ScanLimit = null);

/// <summary>
/// Capability for sources that build a value list inside the database: the search, the order and
/// the limit run there, so listing the values of a column never loads every distinct value.
/// </summary>
public interface IGridValueSearchSource<T>
{
    ValueTask<GridValueCounts> GetValuesAsync(
        GridColumn<T> column,
        GridQuery context,
        GridValueListRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Excel-style value counts: distinct values of a column with row counts, computed under the
/// current query context EXCLUDING the column's own filter (classic Excel semantics).
/// </summary>
public interface IGridValueCountSource<T>
{
    ValueTask<GridValueCounts> GetValuesAsync(GridColumn<T> column, GridQuery context, CancellationToken cancellationToken = default);
}
