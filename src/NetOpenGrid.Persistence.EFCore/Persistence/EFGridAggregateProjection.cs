using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.Results;

namespace NetOpenGrid.Persistence;

/// <summary>
/// Grand-total aggregates pushed down as a single query:
/// <c>source.GroupBy(x =&gt; 1).Select(g =&gt; new object[] { g.Sum(..), g.Average(..), .. })</c>,
/// i.e. one <c>SELECT SUM(..), AVG(..), MIN(..), MAX(..)</c>. The projection only depends on the
/// columns, so it is built once per data source and reused for every request.
/// <see cref="GridAggregate.Count"/> is one <c>COUNT(*)</c> in that same SELECT, shared by every column
/// that asks for it; it reads no column, so a column that only counts needs no expression selector.
/// Integral columns are widened to <c>long?</c> so a SUM cannot overflow the column's own type;
/// everything is nullable so an empty set yields NULLs instead of throwing.
/// </summary>
internal sealed class EFGridAggregateProjection<T>
{
    private readonly (string Field, GridAggregate Function)[] _slots;
    private readonly string[] _countFields;
    private readonly Expression<Func<IGrouping<int, T>, object?[]>> _projection;
    private readonly Expression<Func<T, int>> _constantKey = static _ => 1;

    private EFGridAggregateProjection(
        (string, GridAggregate)[] slots,
        string[] countFields,
        Expression<Func<IGrouping<int, T>, object?[]>> projection)
    {
        _slots = slots;
        _countFields = countFields;
        _projection = projection;
    }

    /// <summary>Null when no column asks for an aggregate this projection can compute.</summary>
    public static EFGridAggregateProjection<T>? TryCreate(IReadOnlyList<GridColumn<T>> columns)
    {
        var group = Expression.Parameter(typeof(IGrouping<int, T>), "g");
        var slots = new List<(string, GridAggregate)>();
        var values = new List<Expression>();
        var countFields = new List<string>();

        foreach (var column in columns)
        {
            if ((column.Aggregates & GridAggregate.Count) != 0)
            {
                countFields.Add(column.Field);
            }

            // Sum, Avg, Min and Max read the column; a column that only counts rows has nothing to convert.
            var valueFunctions = column.Aggregates & ~GridAggregate.Count;
            if (valueFunctions == GridAggregate.None || column.SelectorExpression is not { } selector)
            {
                continue;
            }

            var widened = WidenedType(selector.Body.Type);
            var parameter = selector.Parameters[0];
            var element = Expression.Lambda(Expression.Convert(selector.Body, widened), parameter);

            foreach (var function in valueFunctions.Functions())
            {
                var method = function switch
                {
                    GridAggregate.Sum => Enumerable(nameof(System.Linq.Enumerable.Sum), widened),
                    GridAggregate.Avg => Enumerable(nameof(System.Linq.Enumerable.Average), widened),
                    GridAggregate.Min => Enumerable(nameof(System.Linq.Enumerable.Min), widened),
                    _ => Enumerable(nameof(System.Linq.Enumerable.Max), widened)
                };

                values.Add(Expression.Convert(Expression.Call(method, group, element), typeof(object)));
                slots.Add((column.Field, function));
            }
        }

        if (countFields.Count > 0)
        {
            // The last value of the row: g.LongCount(), translated to COUNT(*).
            values.Add(Expression.Convert(Expression.Call(LongCount, group), typeof(object)));
        }

        if (values.Count == 0)
        {
            return null;
        }

        var projection = Expression.Lambda<Func<IGrouping<int, T>, object?[]>>(
            Expression.NewArrayInit(typeof(object), values), group);

        return new EFGridAggregateProjection<T>(slots.ToArray(), countFields.ToArray(), projection);
    }

    public async ValueTask<GridAggregates> ExecuteAsync(IQueryable<T> filtered, CancellationToken cancellationToken)
    {
        var row = await filtered
            .GroupBy(_constantKey)
            .Select(_projection)
            .FirstOrDefaultAsync(cancellationToken);

        var byField = new Dictionary<string, GridAggregateValues>(StringComparer.Ordinal);
        for (var i = 0; i < _slots.Length; i++)
        {
            var (field, function) = _slots[i];
            var value = ToDecimal(row?[i]);
            var current = byField.GetValueOrDefault(field) ?? NoValues;

            byField[field] = function switch
            {
                GridAggregate.Sum => current with { Sum = value },
                GridAggregate.Avg => current with { Avg = value },
                GridAggregate.Min => current with { Min = value },
                _ => current with { Max = value }
            };
        }

        if (_countFields.Length > 0)
        {
            // No row at all when the set is empty (GROUP BY a constant over nothing): no count, like the sums.
            long? count = ToDecimal(row?[^1]) is { } counted and > 0 ? (long)counted : null;
            foreach (var field in _countFields)
            {
                byField[field] = (byField.GetValueOrDefault(field) ?? NoValues) with { Count = count };
            }
        }

        return new GridAggregates(byField);
    }

    private static readonly GridAggregateValues NoValues = new(null, null, null, null);

    /// <summary><c>Enumerable.LongCount&lt;T&gt;(IEnumerable&lt;T&gt;)</c>: the rows of the group.</summary>
    private static readonly MethodInfo LongCount =
        typeof(System.Linq.Enumerable)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(static m => m.Name == nameof(System.Linq.Enumerable.LongCount) && m.GetParameters().Length == 1)
            .MakeGenericMethod(typeof(T));

    private static Type WidenedType(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return Type.GetTypeCode(underlying) switch
        {
            TypeCode.Decimal => typeof(decimal?),
            TypeCode.Double or TypeCode.Single => typeof(double?),
            _ => typeof(long?)
        };
    }

    /// <summary>The <c>Enumerable.X&lt;T&gt;(IEnumerable&lt;T&gt;, Func&lt;T, widened&gt;)</c> overload.</summary>
    private static MethodInfo Enumerable(string name, Type widened) =>
        typeof(System.Linq.Enumerable)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(m => m.Name == name &&
                         m.IsGenericMethodDefinition &&
                         m.GetGenericArguments().Length == 1 &&
                         m.GetParameters() is [_, var selector] &&
                         selector.ParameterType.IsGenericType &&
                         selector.ParameterType.GetGenericTypeDefinition() == typeof(Func<,>) &&
                         selector.ParameterType.GetGenericArguments()[1] == widened)
            .MakeGenericMethod(typeof(T));

    private static decimal? ToDecimal(object? value) => value switch
    {
        null => null,
        decimal d => d,
        long l => l,
        double d when double.IsFinite(d) && Math.Abs(d) < 7.9e28 => (decimal)d,
        double => null,
        _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture)
    };
}
