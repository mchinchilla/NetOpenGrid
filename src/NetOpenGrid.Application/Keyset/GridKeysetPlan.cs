using System.Linq.Expressions;
using System.Text;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Application.Keyset;

/// <summary>One column of the order a keyset request runs with.</summary>
/// <param name="Name">Name inside the order signature.</param>
/// <param name="Selector">The value as an expression over the row.</param>
/// <param name="ValueType">The selector's type.</param>
/// <param name="Descending">Direction on the way forward.</param>
/// <param name="NullsFirst">Where NULLs sit on the way forward. Meaningless when <paramref name="IsNullable"/> is false.</param>
/// <param name="IsNullable">The value may be NULL.</param>
/// <param name="ExplicitNulls">The ORDER BY states the NULL placement itself (<see cref="GridKeysetNulls.Explicit"/>).</param>
/// <param name="Accessor">Reads the value off a loaded row.</param>
public sealed record GridKeysetPart<T>(
    string Name,
    LambdaExpression Selector,
    Type ValueType,
    bool Descending,
    bool NullsFirst,
    bool IsNullable,
    bool ExplicitNulls,
    Func<T, object?> Accessor);

/// <summary>
/// The total order of one keyset request: the columns the user sorted by, then the grid's declared
/// keys as the tiebreaker (a declared key the user already sorts by is not repeated). Because the
/// declared order ends in a unique key, so does this one, whatever the user picked.
/// <para>
/// It also owns the cursor of that order: it writes one from a row and reads one back, refusing any
/// cursor that was not made for exactly this order or whose values do not parse to the key types.
/// </para>
/// </summary>
public sealed class GridKeysetPlan<T>
{
    private GridKeysetPlan(IReadOnlyList<GridKeysetPart<T>> parts, string signature)
    {
        Parts = parts;
        Signature = signature;
    }

    public IReadOnlyList<GridKeysetPart<T>> Parts { get; }

    /// <summary>
    /// What a cursor is bound to, as text: the order (<c>name:d,name:a</c>), the NULL placement and a
    /// digest of the request's filters and search. A cursor made under another sort or another filter
    /// does not match it, so changing either starts over at the first page, whoever sends the request.
    /// </summary>
    public string Signature { get; }

    /// <summary>Builds the order for a request. Null when the grid has no keyset paging.</summary>
    public static GridKeysetPlan<T>? Create(GridOptions<T> options, GridQuery query)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(query);
        var sorts = query.Sorts;

        if (options.Keyset is not { } keyset)
        {
            return null;
        }

        var parts = new List<GridKeysetPart<T>>(sorts.Count + keyset.Keys.Count);
        var paths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var sort in sorts)
        {
            if (!options.TryGetColumn(sort.Field, out var column) ||
                !column.IsSortable ||
                column.SelectorExpression is not { } selector ||
                column.RawValue is not { } accessor ||
                !GridKeysetValueCodec.IsSupported(selector.ReturnType))
            {
                continue;
            }

            // The same column twice adds nothing to an order.
            var path = MemberPath(selector) ?? "column:" + column.Field;
            if (!paths.Add(path))
            {
                continue;
            }

            parts.Add(Part("c." + column.Field, selector, sort.Direction == SortDirection.Descending, keyset.Nulls, accessor));
        }

        foreach (var key in keyset.Keys)
        {
            if (!paths.Add(MemberPath(key.Selector) ?? "key:" + key.Name))
            {
                continue;
            }

            parts.Add(Part("k." + key.Name, key.Selector, key.Descending, keyset.Nulls, key.Accessor));
        }

        var signature = new StringBuilder();
        foreach (var part in parts)
        {
            signature.Append(part.Name).Append(part.Descending ? ":d" : ":a").Append(',');
        }

        signature.Append((int)keyset.Nulls).Append(';').Append(FilterDigest(query));
        return new GridKeysetPlan<T>(parts, signature.ToString());
    }

    /// <summary>
    /// A short, stable digest of the filters and the search (SHA-256, first 8 bytes). It is not a
    /// secret and protects nothing: the filters are applied from the request every time. It only
    /// tells a cursor of this filtered set from a cursor of another one.
    /// </summary>
    private static string FilterDigest(GridQuery query)
    {
        if (query.Filters.Count == 0 && string.IsNullOrEmpty(query.Search))
        {
            return "-";
        }

        var text = new StringBuilder();
        foreach (var filter in query.Filters)
        {
            text.Append(filter.Field).Append('\u001f')
                .Append((int)filter.Operator).Append('\u001f')
                .Append(filter.Value).Append('\u001e');
        }

        text.Append('\u001d').Append(query.Search);

        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()));
        return Convert.ToHexString(hash, 0, 8);
    }

    private static GridKeysetPart<T> Part(string name, LambdaExpression selector, bool descending, GridKeysetNulls nulls, Func<T, object?> accessor)
    {
        var type = selector.ReturnType;
        var nullable = !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;
        var nullsFirst = nulls switch
        {
            GridKeysetNulls.Largest => descending,
            GridKeysetNulls.Smallest => !descending,
            _ => false
        };

        return new GridKeysetPart<T>(name, selector, type, descending, nullsFirst, nullable, nulls == GridKeysetNulls.Explicit, accessor);
    }

    /// <summary>The cursor that continues after (or, <paramref name="backward"/>, before) <paramref name="row"/>.</summary>
    public string CreateCursor(T row, bool backward)
    {
        var values = new string?[Parts.Count];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = GridKeysetValueCodec.Format(Parts[i].Accessor(row));
        }

        return GridKeysetCursor.Encode(backward, Signature, values);
    }

    /// <summary>
    /// Reads a cursor that came with a request. True only when it decodes, was made for this exact
    /// order, has one value per key and every value parses to its key's type.
    /// </summary>
    public bool TryReadCursor(string? token, out bool backward, out object?[] values)
    {
        values = [];

        if (!GridKeysetCursor.TryDecode(token, out backward, out var order, out var raw) ||
            !string.Equals(order, Signature, StringComparison.Ordinal) ||
            raw.Count != Parts.Count)
        {
            backward = false;
            return false;
        }

        var parsed = new object?[raw.Count];
        for (var i = 0; i < parsed.Length; i++)
        {
            if (!GridKeysetValueCodec.TryParse(raw[i], Parts[i].ValueType, out parsed[i]))
            {
                backward = false;
                return false;
            }
        }

        values = parsed;
        return true;
    }

    /// <summary>
    /// <c>Call.Customer.Name</c> for <c>c =&gt; c.Customer.Name</c>: lets a declared key and a sorted
    /// column over the same member count as one. Null for anything but a member chain on the parameter.
    /// </summary>
    internal static string? MemberPath(LambdaExpression selector)
    {
        var body = selector.Body;
        while (body is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } convert)
        {
            body = convert.Operand;
        }

        var names = new List<string>();
        while (body is MemberExpression member)
        {
            names.Add(member.Member.Name);
            body = member.Expression;
        }

        if (body is not ParameterExpression || names.Count == 0)
        {
            return null;
        }

        names.Reverse();
        return string.Join('.', names);
    }
}
