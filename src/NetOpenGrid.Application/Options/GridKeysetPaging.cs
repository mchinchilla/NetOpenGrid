using System.Linq.Expressions;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Domain;

namespace NetOpenGrid.Application.Options;

/// <summary>Where a nullable sort key puts its NULLs, in the ORDER BY and in the seek predicate alike.</summary>
public enum GridKeysetNulls
{
    /// <summary>
    /// The order states it itself: NULLs always come last, whatever the direction
    /// (<c>ORDER BY col IS NULL, col</c>). Works the same on every database. Default.
    /// </summary>
    Explicit = 0,

    /// <summary>
    /// The database sorts NULL as the largest value (PostgreSQL, Oracle): last ascending, first
    /// descending. The order is then a bare <c>ORDER BY col</c>, which a plain index on the column
    /// serves. Only set it for a database that really sorts this way.
    /// </summary>
    Largest,

    /// <summary>
    /// The database sorts NULL as the smallest value (SQL Server, SQLite, MySQL): first ascending,
    /// last descending. Bare <c>ORDER BY col</c>, like <see cref="Largest"/>.
    /// </summary>
    Smallest
}

/// <summary>One column of a keyset order: its selector, its direction and how to read it off a row.</summary>
public sealed class GridKeysetKey<T>
{
    internal GridKeysetKey(string name, LambdaExpression selector, bool descending, Func<T, object?> accessor)
    {
        Name = name;
        Selector = selector;
        Descending = descending;
        Accessor = accessor;
        ValueType = selector.ReturnType;
        IsNullable = !ValueType.IsValueType || Nullable.GetUnderlyingType(ValueType) is not null;
    }

    /// <summary>Stable name of the key inside a cursor's order signature (the member name, or the column field).</summary>
    public string Name { get; }

    /// <summary>The key as an expression over the row, translated to SQL by the data source.</summary>
    public LambdaExpression Selector { get; }

    public Type ValueType { get; }

    public bool Descending { get; }

    /// <summary>True for reference types and <see cref="Nullable{T}"/>: the key may be NULL in the database.</summary>
    public bool IsNullable { get; }

    /// <summary>Reads the key's value off a loaded row (compiled once).</summary>
    public Func<T, object?> Accessor { get; }
}

/// <summary>
/// Keyset (seek) paging for one grid: a total order that ends in a unique key. Pages are reached
/// with "next", "previous" and "first"; the SQL has no OFFSET and no exact count.
/// </summary>
public sealed class GridKeysetPaging<T>
{
    internal GridKeysetPaging(IReadOnlyList<GridKeysetKey<T>> keys, int? countCap, GridKeysetNulls nulls)
    {
        Keys = keys;
        CountCap = countCap;
        Nulls = nulls;
    }

    /// <summary>The declared order. It is the default order of the grid and the tiebreaker of any order the user picks.</summary>
    public IReadOnlyList<GridKeysetKey<T>> Keys { get; }

    /// <summary>
    /// Null (default): no count at all. Otherwise a bounded count runs with each page: exact up to
    /// the cap, "more than cap" above it.
    /// </summary>
    public int? CountCap { get; }

    public GridKeysetNulls Nulls { get; }
}

/// <summary>Declares a grid's keyset order (<c>WithKeysetPaging</c>).</summary>
public sealed class GridKeysetBuilder<T>
{
    private readonly List<GridKeysetKey<T>> _keys = [];
    private int? _countCap;
    private GridKeysetNulls _nulls = GridKeysetNulls.Explicit;

    /// <summary>Adds an ascending key. Call order is the sort order; the last key must be unique per row.</summary>
    public GridKeysetBuilder<T> Ascending<TKey>(Expression<Func<T, TKey>> key) => Add(key, descending: false);

    /// <summary>Adds a descending key. Call order is the sort order; the last key must be unique per row.</summary>
    public GridKeysetBuilder<T> Descending<TKey>(Expression<Func<T, TKey>> key) => Add(key, descending: true);

    /// <summary>
    /// Runs a bounded count with each page, so the grid can say "1,234 records" or "more than 10,000
    /// records". It reads at most <paramref name="cap"/> + 1 rows. Without it nothing is counted.
    /// </summary>
    public GridKeysetBuilder<T> WithCountCap(int cap)
    {
        if (cap < 1)
        {
            throw new GridConfigurationException("The keyset count cap must be at least 1.");
        }

        _countCap = cap;
        return this;
    }

    /// <summary>
    /// How nullable sort keys order their NULLs (default <see cref="GridKeysetNulls.Explicit"/>).
    /// Keys that cannot be NULL (non-nullable value types) are not affected.
    /// </summary>
    public GridKeysetBuilder<T> NullsSortAs(GridKeysetNulls nulls)
    {
        _nulls = nulls;
        return this;
    }

    private GridKeysetBuilder<T> Add<TKey>(Expression<Func<T, TKey>> key, bool descending)
    {
        ArgumentNullException.ThrowIfNull(key);

        if (!GridKeysetValueCodec.IsSupported(typeof(TKey)))
        {
            throw new GridConfigurationException(
                $"Keyset key '{key}' is {typeof(TKey).Name}, which a cursor cannot carry. " +
                "Use a number, date, Guid, string, bool or enum.");
        }

        var name = GridKeysetPlan<T>.MemberPath(key) ?? key.Body.ToString();
        if (_keys.Any(k => string.Equals(k.Name, name, StringComparison.Ordinal)))
        {
            throw new GridConfigurationException($"Keyset key '{name}' is declared twice.");
        }

        var compiled = key.Compile();
        _keys.Add(new GridKeysetKey<T>(name, key, descending, row => compiled(row)));
        return this;
    }

    internal GridKeysetPaging<T> Build()
    {
        if (_keys.Count == 0)
        {
            throw new GridConfigurationException(
                "Keyset paging needs its order: WithKeysetPaging(k => k.Descending(x => x.StartedAt).Descending(x => x.Id)). " +
                "The last key must be unique per row.");
        }

        return new GridKeysetPaging<T>(_keys.ToArray(), _countCap, _nulls);
    }
}
