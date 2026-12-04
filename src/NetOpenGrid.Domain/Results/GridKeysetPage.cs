using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Domain.Results;

/// <summary>What <see cref="PageResult{T}.TotalCount"/> means on a keyset page.</summary>
public enum GridKeysetCount
{
    /// <summary>No count was run: <c>TotalCount</c> is just the number of rows on this page.</summary>
    Unknown = 0,

    /// <summary>The whole result fits on this page, so the number of rows on it is the exact total.</summary>
    Exact,

    /// <summary>
    /// A bounded count ran (<c>WithCountCap</c>): exact when <see cref="PageResult{T}.TotalCountIsCapped"/>
    /// is false, otherwise "more than the cap" (<c>TotalCount</c> is cap + 1).
    /// </summary>
    Bounded
}

/// <summary>
/// The position of a keyset page: whether there are rows before and after it, and the opaque
/// cursors that fetch them. A cursor holds the order it was made for and the key values of the
/// page's first or last row; it never carries filters, so it cannot widen what a request sees.
/// </summary>
/// <param name="HasPrevious">There are rows before this page.</param>
/// <param name="HasNext">There are rows after this page (the query asked for one row more than the page size).</param>
/// <param name="PreviousCursor">Cursor of the page before this one; null on the first page.</param>
/// <param name="NextCursor">Cursor of the page after this one; null on the last page.</param>
/// <param name="CountKind">What the page's <c>TotalCount</c> stands for.</param>
public sealed record GridKeysetPage(
    bool HasPrevious,
    bool HasNext,
    string? PreviousCursor,
    string? NextCursor,
    GridKeysetCount CountKind = GridKeysetCount.Unknown)
{
    /// <summary>The request carried a cursor that could not be used; the page is the first one.</summary>
    public bool CursorRejected { get; init; }
}

/// <summary>
/// Capability for sources that page by keyset (seek): no OFFSET and no exact count. The runtime
/// uses it instead of <c>IGridDataSource.LoadAsync</c> for a grid configured with <c>WithKeysetPaging</c>.
/// </summary>
public interface IGridKeysetSource<T>
{
    /// <summary>
    /// The page <see cref="GridQuery.Cursor"/> points at (the first one without a cursor), with
    /// <see cref="PageResult{T}.Keyset"/> filled in.
    /// </summary>
    ValueTask<PageResult<T>> LoadKeysetAsync(GridQuery query, CancellationToken cancellationToken = default);
}

/// <summary>
/// Capability for sources that can hand out the whole filtered and sorted set as a stream, without
/// paging it and without holding it in memory. Exports use it when the source has it.
/// </summary>
public interface IGridStreamingSource<T>
{
    /// <summary>Every row that matches the query, in its order. <see cref="GridQuery.Paging"/> and <see cref="GridQuery.Cursor"/> are ignored.</summary>
    IAsyncEnumerable<T> StreamAsync(GridQuery query, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many rows match, counting no further than <paramref name="limit"/> + 1: a result of
    /// <c>limit + 1</c> means "more than <paramref name="limit"/>".
    /// </summary>
    ValueTask<int> CountUpToAsync(GridQuery query, int limit, CancellationToken cancellationToken = default);
}
