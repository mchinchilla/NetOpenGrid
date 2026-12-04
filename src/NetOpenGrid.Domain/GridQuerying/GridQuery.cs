namespace NetOpenGrid.Domain.GridQuerying;

public sealed record GridQuery(
    PageRequest Paging,
    IReadOnlyList<SortDescriptor> Sorts,
    IReadOnlyList<FilterDescriptor> Filters,
    string? Search = null,
    IReadOnlyList<string>? GroupBy = null,
    IReadOnlyList<string>? ExpandedGroups = null,
    bool ExactCount = false)
{
    // ExactCount: ask the data source for the exact total even if it normally caps the count
    // (GridSqlMap.CountCap). Set by exports, which decide completeness and the row limit from it.
    public IReadOnlyList<string> GroupFields => GroupBy ?? [];

    public IReadOnlyList<string> Expanded => ExpandedGroups ?? [];

    /// <summary>
    /// Keyset paging only: the opaque cursor the browser sent back (<c>cursor=</c>), exactly as it
    /// arrived. Null asks for the first page. The data source validates it; one it cannot use
    /// (tampered, cut, made for another sort) is treated as no cursor at all.
    /// </summary>
    public string? Cursor { get; init; }

    /// <summary>The request's services and the grid's context parameters. Never null.</summary>
    public GridRequestContext Context { get; init; } = GridRequestContext.Empty;

    public static GridQuery Empty { get; } = new(
        new PageRequest(PageRequest.FirstPage, PageRequest.DefaultPageSize),
        [],
        [],
        null);
}
