using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Domain.Abstractions;

/// <summary>One entry of a column's value list.</summary>
/// <param name="Value">The raw value: what an <c>equals</c> or <c>in</c> filter on the column sends.</param>
/// <param name="Count">Rows that have it under the current query (see <see cref="GridValueCounts.HasCounts"/>).</param>
public sealed record GridValueCount(string Value, int Count)
{
    /// <summary>
    /// The text a person reads for <see cref="Value"/> (the name behind an id). The checklist, its
    /// search box and the filter chip show it; the filter still sends <see cref="Value"/>. Null shows
    /// the raw value, as every list did before 1.7.1. Plain text, never HTML.
    /// <para>
    /// A source of your own may set it. For the entries a source leaves without one, the runtime asks
    /// the column's <c>FilterValueLabels</c>, when it has one, once per request with all of them.
    /// </para>
    /// </summary>
    public string? Label { get; init; }
}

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
/// <param name="Search">
/// Text the listed values must contain (case-insensitive); null lists them all. A source that returns
/// labels (<see cref="GridValueCount.Label"/>) should look for it in the label, which is what the user
/// reads. For a column with <c>FilterValueLabels</c> the runtime does that search itself and asks the
/// source with no search (see <c>GridFilterLabels.ListSearchWindow</c>), unless the source says it
/// searches the labels of that column (<see cref="IGridValueSearchSource{T}.SearchesLabels"/>).
/// </param>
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

    /// <summary>
    /// True when this source returns the labels of <paramref name="column"/> itself
    /// (<see cref="GridValueCount.Label"/>) and looks for <see cref="GridValueListRequest.Search"/>
    /// in them, in its database. The runtime then hands it the search text as it is, also when the
    /// column has <c>FilterValueLabels</c> (kept for the chips of a filter that came in a link).
    /// False, the default, is what every source answered before 1.7.1: for a column with
    /// <c>FilterValueLabels</c> the runtime searches the labels itself, over a bounded window of
    /// values (<c>GridFilterLabels.ListSearchWindow</c>).
    /// </summary>
    bool SearchesLabels(GridColumn<T> column) => false;
}

/// <summary>
/// Excel-style value counts: distinct values of a column with row counts, computed under the
/// current query context EXCLUDING the column's own filter (classic Excel semantics).
/// </summary>
public interface IGridValueCountSource<T>
{
    ValueTask<GridValueCounts> GetValuesAsync(GridColumn<T> column, GridQuery context, CancellationToken cancellationToken = default);
}
