using System.Linq.Expressions;
using NetOpenGrid.Application.Keyset;

namespace NetOpenGrid.Persistence;

/// <summary>
/// Keyset (seek) paging as an IQueryable: the ORDER BY of a <see cref="GridKeysetPlan{T}"/> and the
/// predicate that starts a page right after (or before) the row a cursor points at.
/// <para>
/// For an order <c>(a, b, c)</c> the page after <c>(@a, @b, @c)</c> is
/// <c>a &gt; @a OR (a = @a AND b &gt; @b) OR (a = @a AND b = @b AND c &gt; @c)</c>, each comparison
/// turned around for a descending key. EF Core has no row-value comparison to write
/// <c>(a, b, c) &gt; (@a, @b, @c)</c> with, and that form cannot mix directions anyway.
/// </para>
/// <para>
/// A database does not use an OR like that as an index range: it walks the index from its start and
/// filters, which costs as much as the OFFSET this replaces. So the predicate also states the bound
/// of the first key on its own, <c>a &gt;= @a AND (…)</c>: redundant for the result, and the
/// condition an index on <c>(a, b, c)</c> starts the scan from.
/// </para>
/// <para>
/// NULLs are placed on purpose, the same way in the ORDER BY and in the predicate (see
/// <c>GridKeysetNulls</c>): a nullable key is either ordered by <c>key IS NULL</c> first, or trusted
/// to sort the way the database is declared to sort it. Comparing with NULL in SQL is never true, so
/// every branch spells out its <c>IS NULL</c> / <c>IS NOT NULL</c> case instead of relying on it.
/// </para>
/// <para>
/// When the first key is nullable, "everything past the cursor" can be two stretches of the index:
/// the values past it and then the NULLs, or the NULLs past it and then every value. Written as one
/// predicate that is <c>a &gt;= @a OR a IS NULL</c>, which no index starts from. So the page is read
/// as two <see cref="Segments">segments</see>, each a plain range (<c>a &gt;= @a</c>, <c>a IS NULL</c>,
/// <c>a IS NOT NULL</c>), the second only when the first did not fill the page.
/// </para>
/// </summary>
internal static class EFGridKeyset<T>
{
    /// <summary>
    /// The rows past the cursor as one or two ordered queries, to be read in turn until the page is
    /// full: every row of the first sorts before every row of the second. Neither is limited; the
    /// caller takes what the page still needs from each.
    /// </summary>
    /// <param name="filtered">The base query with every filter already applied.</param>
    /// <param name="plan">The total order of the request.</param>
    /// <param name="cursor">Key values of the row to continue from; null for the first page.</param>
    /// <param name="backward">Read toward the start: the rows before the cursor, nearest first.</param>
    public static IReadOnlyList<IQueryable<T>> Segments(IQueryable<T> filtered, GridKeysetPlan<T> plan, object?[]? cursor, bool backward)
    {
        if (cursor is null)
        {
            return [Order(filtered, plan, backward)];
        }

        var predicates = Seek(plan, cursor, backward);
        var segments = new IQueryable<T>[predicates.Length];
        for (var i = 0; i < predicates.Length; i++)
        {
            segments[i] = Order(filtered.Where(predicates[i]), plan, backward);
        }

        return segments;
    }

    /// <summary>The plan's ORDER BY; <paramref name="backward"/> turns every term around.</summary>
    public static IQueryable<T> Order(IQueryable<T> source, GridKeysetPlan<T> plan, bool backward)
    {
        var ordered = source;
        var thenBy = false;

        foreach (var part in plan.Parts)
        {
            var parameter = (ParameterExpression)part.Selector.Parameters[0];
            var body = part.Selector.Body;

            if (part.IsNullable && part.ExplicitNulls)
            {
                // NULLs last on the way forward: "key IS NULL" is false for a value and true for a NULL.
                var isNull = Expression.Equal(body, Expression.Constant(null, body.Type));
                ordered = EFGridExpressionTranslator.ApplySort(ordered, isNull, parameter, descending: backward, thenBy);
                thenBy = true;
            }

            ordered = EFGridExpressionTranslator.ApplySort(ordered, body, parameter, part.Descending != backward, thenBy);
            thenBy = true;
        }

        return ordered;
    }

    private static Expression<Func<T, bool>>[] Seek(GridKeysetPlan<T> plan, object?[] cursor, bool backward)
    {
        var row = Expression.Parameter(typeof(T), "row");
        var count = plan.Parts.Count;
        var keys = new Expression[count];
        var values = new Expression?[count];

        for (var i = 0; i < count; i++)
        {
            var selector = plan.Parts[i].Selector;
            keys[i] = EFGridExpressionTranslator.RebindParameter(selector.Body, (ParameterExpression)selector.Parameters[0], row);
            // One parameter per key, reused by every branch that mentions it.
            values[i] = cursor[i] is null ? null : EFGridExpressionTranslator.Parameter(cursor[i], keys[i].Type);
        }

        Expression<Func<T, bool>> Where(Expression body) => Expression.Lambda<Func<T, bool>>(body, row);

        var first = plan.Parts[0];
        // Both as they are in the direction of travel.
        var firstDescending = first.Descending != backward;
        var firstNullsFirst = first.IsNullable && first.NullsFirst != backward;
        // Only built for a key that can be NULL: a value type has no NULL to compare with.
        Expression FirstIsNull() => Expression.Equal(keys[0], Expression.Constant(null, keys[0].Type));

        if (first.IsNullable && !firstNullsFirst && values[0] is not null)
        {
            // The cursor is at a value and the NULLs of the first key come after every value:
            // the values past the cursor (an ordinary range of the index), then all the NULLs.
            var valuesPast = Past(plan, keys, values, cursor, backward, from: 0, firstCanBeNull: false);
            if (valuesPast is null)
            {
                return [Where(FirstIsNull())];
            }

            if (count > 1 && Bound(keys[0], values[0]!, firstDescending) is { } bound)
            {
                valuesPast = Expression.AndAlso(bound, valuesPast);
            }

            return [Where(valuesPast), Where(FirstIsNull())];
        }

        if (firstNullsFirst && values[0] is null)
        {
            // The cursor is among the NULLs, which come first: the NULLs past it (placed by the other
            // keys), then every row with a value.
            var hasValue = Where(Expression.NotEqual(keys[0], Expression.Constant(null, keys[0].Type)));
            var nullsPast = Past(plan, keys, values, cursor, backward, from: 1, firstCanBeNull: true);

            return nullsPast is null
                ? [hasValue]
                : [Where(Expression.AndAlso(FirstIsNull(), nullsPast)), hasValue];
        }

        // One stretch: the first key cannot be NULL, or the cursor is at a value with the NULLs
        // behind it, or it is among trailing NULLs (only NULLs are left).
        // Every key equal and nothing past it is only possible when the last key is not unique: no rows.
        var any = Past(plan, keys, values, cursor, backward, from: 0, firstCanBeNull: first.IsNullable) ?? Expression.Constant(false);

        if (count > 1)
        {
            var leading = values[0] is null ? FirstIsNull() : Bound(keys[0], values[0]!, firstDescending);
            if (leading is not null)
            {
                any = Expression.AndAlso(leading, any);
            }
        }

        return [Where(any)];
    }

    /// <summary>
    /// "Sorts strictly past the cursor", looking at the keys from <paramref name="from"/> on: the
    /// OR of one branch per key, each requiring the keys before it (from <paramref name="from"/>) to
    /// equal the cursor's. Null when no row can.
    /// </summary>
    private static Expression? Past(
        GridKeysetPlan<T> plan,
        Expression[] keys,
        Expression?[] values,
        object?[] cursor,
        bool backward,
        int from,
        bool firstCanBeNull)
    {
        Expression? any = null;
        Expression? prefix = null;

        for (var i = from; i < plan.Parts.Count; i++)
        {
            var part = plan.Parts[i];
            var nullable = i == 0 ? firstCanBeNull : part.IsNullable;
            var past = PastKey(keys[i], values[i], cursor[i], part.Descending != backward, nullable, nullable && part.NullsFirst != backward);

            if (past is not null)
            {
                var branch = prefix is null ? past : Expression.AndAlso(prefix, past);
                any = any is null ? branch : Expression.OrElse(any, branch);
            }

            var same = values[i] is null
                ? Expression.Equal(keys[i], Expression.Constant(null, keys[i].Type))
                : Expression.Equal(keys[i], values[i]!);
            prefix = prefix is null ? same : Expression.AndAlso(prefix, same);
        }

        return any;
    }

    /// <summary>
    /// "This key sorts strictly past the cursor's". Null when no value can (the cursor holds the
    /// last possible position of the key), so the branch is left out.
    /// </summary>
    private static Expression? PastKey(Expression key, Expression? value, object? raw, bool descending, bool nullable, bool nullsFirst)
    {
        if (value is null)
        {
            // The cursor is at the NULLs. With NULLs first every real value comes after them; with
            // NULLs last nothing does.
            return nullsFirst ? Expression.NotEqual(key, Expression.Constant(null, key.Type)) : null;
        }

        var beyond = Beyond(key, value, raw, descending);
        if (!nullable || nullsFirst)
        {
            return beyond;
        }

        // NULLs last: they come after every value.
        var isNull = Expression.Equal(key, Expression.Constant(null, key.Type));
        return beyond is null ? isNull : Expression.OrElse(beyond, isNull);
    }

    private static Expression? Beyond(Expression key, Expression value, object? raw, bool descending)
    {
        if (IsBoolean(key))
        {
            // false < true, and no operator to say so: the only value past false is true (and the other way round).
            var cursorIsTrue = raw is true;
            return cursorIsTrue == descending
                ? Expression.Equal(key, Expression.Constant(!cursorIsTrue, key.Type))
                : null;
        }

        return EFGridExpressionTranslator.Compare(key, value, descending ? ExpressionType.LessThan : ExpressionType.GreaterThan);
    }

    /// <summary>
    /// The first key's own bound, the part of the predicate an index can start from:
    /// <c>key &gt;= @value</c> (or <c>&lt;=</c>). None for a boolean, which has no such operator.
    /// </summary>
    private static Expression? Bound(Expression key, Expression value, bool descending) =>
        IsBoolean(key)
            ? null
            : EFGridExpressionTranslator.Compare(key, value, descending ? ExpressionType.LessThanOrEqual : ExpressionType.GreaterThanOrEqual);

    private static bool IsBoolean(Expression key) => (Nullable.GetUnderlyingType(key.Type) ?? key.Type) == typeof(bool);
}
