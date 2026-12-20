using System.Text;
using Npgsql;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;

namespace NetOpenGrid.Persistence.Npgsql;

/// <summary>
/// Keyset (seek) paging in SQL for <see cref="NpgsqlGridDataSource{TRow}"/>: the ORDER BY of a
/// <see cref="GridKeysetPlan{T}"/> and the predicates that start right after a cursor. The same
/// logic as the EF Core source's seek, written as SQL text: the order spells out where the NULLs go
/// (PostgreSQL alone puts them last ascending and first descending), and a nullable first key whose
/// NULLs come after the cursor's value reads in two segments, the values then the NULLs, so each one
/// is an ordinary range of an index.
/// </summary>
internal static class NpgsqlGridKeyset
{
    /// <summary>The SQL expression of every part a plan of this grid can hold, resolved once.</summary>
    public static IReadOnlyDictionary<string, string> ResolveParts<TRow>(GridSqlMap map, GridOptions<TRow> options)
    {
        var parts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (options.Keyset is not { } keyset)
        {
            return parts;
        }

        foreach (var column in options.Columns)
        {
            if (!column.IsSortable ||
                column.SelectorExpression is not { } selector ||
                column.RawValue is null ||
                !GridKeysetValueCodec.IsSupported(selector.ReturnType))
            {
                continue;
            }

            if (!map.Columns.TryGetValue(column.Field, out var sql))
            {
                throw new GridConfigurationException(
                    $"Grid '{options.Id}' pages by keyset and column '{column.Field}' can be sorted, but the " +
                    "GridSqlMap has no column for it. Add it to Columns, or make the column not sortable.");
            }

            parts["c." + column.Field] = sql.SqlExpression;
        }

        foreach (var key in keyset.Keys)
        {
            parts["k." + key.Name] = ResolveKey(map, options.Id, key.Name);
        }

        return parts;
    }

    private static string ResolveKey(GridSqlMap map, string gridId, string name)
    {
        if (map.KeyColumns is { } keys && keys.TryGetValue(name, out var declared))
        {
            return declared;
        }

        // A key that is also a column of the map: by its output alias (the property it fills), then by field.
        foreach (var column in map.Columns.Values)
        {
            if (string.Equals(column.OutputAlias, name, StringComparison.Ordinal))
            {
                return column.SqlExpression;
            }
        }

        foreach (var (field, column) in map.Columns)
        {
            if (string.Equals(field, name, StringComparison.OrdinalIgnoreCase))
            {
                return column.SqlExpression;
            }
        }

        throw new GridConfigurationException(
            $"Grid '{gridId}' pages by keyset on '{name}', and the GridSqlMap has no SQL for it. " +
            $"Map a column whose OutputAlias is \"{name}\", or set KeyColumns[\"{name}\"] to its SQL expression.");
    }

    /// <summary>The ORDER BY of the plan, in the direction of travel.</summary>
    public static string OrderBy<T>(GridKeysetPlan<T> plan, IReadOnlyDictionary<string, string> sql, bool backward)
    {
        var text = new StringBuilder("ORDER BY ");
        for (var i = 0; i < plan.Parts.Count; i++)
        {
            var part = plan.Parts[i];
            if (i > 0)
            {
                text.Append(", ");
            }

            text.Append(sql[part.Name]).Append(part.Descending != backward ? " DESC" : " ASC");
            if (part.IsNullable)
            {
                text.Append(part.NullsFirst != backward ? " NULLS FIRST" : " NULLS LAST");
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// The predicates of the rows past the cursor, one per segment, read in this order. The cursor's
    /// values are added to <paramref name="parameters"/> as <c>@k0</c>, <c>@k1</c>…, once each.
    /// </summary>
    public static IReadOnlyList<string> Seek<T>(
        GridKeysetPlan<T> plan,
        IReadOnlyDictionary<string, string> sql,
        object?[] cursor,
        bool backward,
        List<NpgsqlParameter> parameters)
    {
        var count = plan.Parts.Count;
        var keys = new string[count];
        var values = new string?[count];

        for (var i = 0; i < count; i++)
        {
            keys[i] = sql[plan.Parts[i].Name];
            if (cursor[i] is { } value)
            {
                values[i] = "@k" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
                parameters.Add(new NpgsqlParameter(values[i], ToDatabase(value)));
            }
        }

        var first = plan.Parts[0];
        var firstDescending = first.Descending != backward;
        var firstNullsFirst = first.IsNullable && first.NullsFirst != backward;
        var firstIsNull = $"{keys[0]} IS NULL";

        if (first.IsNullable && !firstNullsFirst && values[0] is not null)
        {
            // The cursor is at a value and the NULLs of the first key come after every value:
            // the values past the cursor, then all the NULLs.
            var valuesPast = Past(plan, keys, values, cursor, backward, from: 0, firstCanBeNull: false);
            if (valuesPast is null)
            {
                return [firstIsNull];
            }

            if (count > 1 && Bound(keys[0], values[0]!, cursor[0], firstDescending) is { } bound)
            {
                valuesPast = And(bound, valuesPast);
            }

            return [valuesPast, firstIsNull];
        }

        if (firstNullsFirst && values[0] is null)
        {
            // The cursor is among the NULLs, which come first: the NULLs past it (placed by the other
            // keys), then every row with a value.
            var hasValue = $"{keys[0]} IS NOT NULL";
            var nullsPast = Past(plan, keys, values, cursor, backward, from: 1, firstCanBeNull: true);

            return nullsPast is null ? [hasValue] : [And(firstIsNull, nullsPast), hasValue];
        }

        // One stretch. Every key equal and nothing past it only happens when the last key is not unique: no rows.
        var any = Past(plan, keys, values, cursor, backward, from: 0, firstCanBeNull: first.IsNullable) ?? "FALSE";

        if (count > 1)
        {
            var leading = values[0] is null ? firstIsNull : Bound(keys[0], values[0]!, cursor[0], firstDescending);
            if (leading is not null)
            {
                any = And(leading, any);
            }
        }

        return [any];
    }

    private static string? Past<T>(
        GridKeysetPlan<T> plan,
        string[] keys,
        string?[] values,
        object?[] cursor,
        bool backward,
        int from,
        bool firstCanBeNull)
    {
        string? any = null;
        string? prefix = null;

        for (var i = from; i < plan.Parts.Count; i++)
        {
            var part = plan.Parts[i];
            var nullable = i == 0 ? firstCanBeNull : part.IsNullable;
            var past = PastKey(keys[i], values[i], cursor[i], part.Descending != backward, nullable, nullable && part.NullsFirst != backward);

            if (past is not null)
            {
                var branch = prefix is null ? past : And(prefix, past);
                any = any is null ? branch : $"({any} OR {branch})";
            }

            var same = values[i] is null ? $"{keys[i]} IS NULL" : $"{keys[i]} = {values[i]}";
            prefix = prefix is null ? same : And(prefix, same);
        }

        return any;
    }

    private static string? PastKey(string key, string? value, object? raw, bool descending, bool nullable, bool nullsFirst)
    {
        if (value is null)
        {
            // The cursor is at the NULLs. With NULLs first every real value comes after them; with
            // NULLs last nothing does.
            return nullsFirst ? $"{key} IS NOT NULL" : null;
        }

        var beyond = Beyond(key, value, raw, descending);
        if (!nullable || nullsFirst)
        {
            return beyond;
        }

        // NULLs last: they come after every value.
        return beyond is null ? $"{key} IS NULL" : $"({beyond} OR {key} IS NULL)";
    }

    private static string? Beyond(string key, string value, object? raw, bool descending)
    {
        if (raw is bool cursorIsTrue)
        {
            // Only one value lies past false (true) and past true (false), as the EF Core source
            // reads it: an equality the planner can match against a partial or boolean index.
            return cursorIsTrue == descending ? $"{key} = {(cursorIsTrue ? "FALSE" : "TRUE")}" : null;
        }

        return $"{key} {(descending ? "<" : ">")} {value}";
    }

    private static string? Bound(string key, string value, object? raw, bool descending) =>
        raw is bool ? null : $"{key} {(descending ? "<=" : ">=")} {value}";

    private static string And(string left, string right) => $"({left} AND {right})";

    /// <summary>An enum goes to the database as the number it is stored as.</summary>
    private static object ToDatabase(object value) =>
        value is Enum e ? Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()), System.Globalization.CultureInfo.InvariantCulture) : value;
}
