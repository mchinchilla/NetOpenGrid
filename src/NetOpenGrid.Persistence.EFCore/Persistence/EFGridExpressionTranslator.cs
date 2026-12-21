using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Persistence;

/// <summary>How <see cref="EFCoreGridDataSource{T}"/> matches text without regard to case.</summary>
public enum EFGridTextMatch
{
    /// <summary><c>lower(column) LIKE @pattern</c>: works on every provider. Default.</summary>
    LowerLike = 0,

    /// <summary>
    /// <c>column ILIKE @pattern</c>: PostgreSQL only (Npgsql provider). The column is compared as it
    /// is, so a trigram index on it serves "contains" searches.
    /// </summary>
    ILike
}

/// <summary>
/// Translates grid columns (kept expressions + non-generic value parsers) into IQueryable
/// expression trees. Value literals are parsed once with the same invariant rules as the in-memory
/// pipeline and reach the database as parameters, never as text spliced into the SQL.
/// </summary>
internal static class EFGridExpressionTranslator
{
    private static readonly MethodInfo LikeMethod = typeof(DbFunctionsExtensions)
        .GetMethod(nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])
        ?? throw new InvalidOperationException("EF.Functions.Like(match, pattern, escape) was not found.");

    private static readonly MethodInfo ToLowerMethod = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)
        ?? throw new InvalidOperationException("string.ToLower() was not found.");

    private static readonly MethodInfo ContainsMethod = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .Single(static m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2);

    private static readonly Lazy<MethodInfo?> ILikeMethod = new(static () =>
        Type.GetType("Microsoft.EntityFrameworkCore.NpgsqlDbFunctionsExtensions, Npgsql.EntityFrameworkCore.PostgreSQL", throwOnError: false)
            ?.GetMethod("ILike", [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)]));

    private const string EscapeCharacter = "\\";

    /// <summary>Fails at configuration time when ILIKE was asked for and the Npgsql provider is not there.</summary>
    public static void EnsureILikeAvailable()
    {
        if (ILikeMethod.Value is null)
        {
            throw new GridConfigurationException(
                "UseILike() needs the Npgsql EF Core provider (Npgsql.EntityFrameworkCore.PostgreSQL): its EF.Functions.ILike was not found.");
        }
    }

    /// <summary>
    /// A value the database receives as a parameter. EF Core turns a bare constant into a literal
    /// in the SQL text; a value read off a captured object, the shape a C# closure has, becomes a
    /// parameter, which also lets the provider reuse one plan for every value.
    /// </summary>
    public static Expression Parameter(object? value, Type type) =>
        Expression.Convert(
            Expression.Property(Expression.Constant(new ParameterBox(value)), nameof(ParameterBox.Value)),
            type);

    public static Expression<Func<T, bool>>? CreateFilter<T>(
        GridColumn<T> column,
        FilterOperator op,
        string? rawValue,
        EFGridTextMatch textMatch = EFGridTextMatch.LowerLike) => CreateFilter(column, op, rawValue, textMatch, null);

    /// <summary>
    /// As <see cref="CreateFilter{T}(GridColumn{T}, FilterOperator, string?, EFGridTextMatch)"/>, with the date-only
    /// ends of a range read in <paramref name="timeZone"/> (the grid's <c>WithTimeZone</c>).
    /// </summary>
    public static Expression<Func<T, bool>>? CreateFilter<T>(
        GridColumn<T> column,
        FilterOperator op,
        string? rawValue,
        EFGridTextMatch textMatch,
        TimeZoneInfo? timeZone)
    {
        var lambda = column.SelectorExpression;
        if (lambda is null)
        {
            return null;
        }

        var parameter = (ParameterExpression)lambda.Parameters[0];
        var body = lambda.Body;
        var raw = rawValue ?? string.Empty;

        switch (op)
        {
            case FilterOperator.IsEmpty when !body.Type.IsValueType:
                return BuildLambda<T>(IsEmptyBody(body), parameter);
            case FilterOperator.IsNotEmpty when !body.Type.IsValueType:
                return BuildLambda<T>(Expression.Not(IsEmptyBody(body)), parameter);
            case FilterOperator.IsEmpty or FilterOperator.IsNotEmpty:
                return null;
        }

        if (body.Type == typeof(string))
        {
            var pattern = op switch
            {
                FilterOperator.Contains => $"%{EscapeLike(raw)}%",
                FilterOperator.StartsWith => $"{EscapeLike(raw)}%",
                FilterOperator.EndsWith => $"%{EscapeLike(raw)}",
                FilterOperator.Equals => EscapeLike(raw),
                FilterOperator.NotEquals => EscapeLike(raw),
                _ => null
            };

            if (pattern is not null)
            {
                var like = BuildLike(body, pattern, textMatch);
                return BuildLambda<T>(op == FilterOperator.NotEquals ? Expression.Not(like) : like, parameter);
            }
        }

        if (op == FilterOperator.In)
        {
            return CreateIn<T>(column, body, parameter, raw);
        }

        if (column.FilterValueParser is null)
        {
            return null;
        }

        if (op == FilterOperator.Between)
        {
            return CreateBetween<T>(column, body, parameter, raw, timeZone);
        }

        if (!column.FilterValueParser(raw, out var parsed) || parsed is null)
        {
            return BuildLambda<T>(Expression.Constant(false), parameter);
        }

        var value = Parameter(parsed, body.Type);
        Expression? comparison = op switch
        {
            FilterOperator.Equals => Expression.Equal(body, value),
            FilterOperator.NotEquals => Expression.NotEqual(body, value),
            FilterOperator.GreaterThan => Compare(body, value, ExpressionType.GreaterThan),
            FilterOperator.GreaterThanOrEqual => Compare(body, value, ExpressionType.GreaterThanOrEqual),
            FilterOperator.LessThan => Compare(body, value, ExpressionType.LessThan),
            FilterOperator.LessThanOrEqual => Compare(body, value, ExpressionType.LessThanOrEqual),
            _ => null
        };

        return comparison is null ? null : BuildLambda<T>(comparison, parameter);
    }

    /// <summary>
    /// <c>column &gt;= @from AND column &lt;= @to</c>, either end optional. A date-only upper end on a
    /// date-and-time column becomes <c>&lt; @nextDay</c>, so the range covers its last day whole.
    /// </summary>
    private static Expression<Func<T, bool>> CreateBetween<T>(
        GridColumn<T> column,
        Expression body,
        ParameterExpression parameter,
        string raw,
        TimeZoneInfo? timeZone)
    {
        var never = BuildLambda<T>(Expression.Constant(false), parameter);
        if (!FilterRange.TrySplit(raw, out var fromRaw, out var toRaw))
        {
            return never;
        }

        Expression? range = null;

        if (fromRaw is not null)
        {
            if (!column.FilterValueParser!(fromRaw, out var from) || from is null)
            {
                return never;
            }

            range = Compare(body, Parameter(FilterRange.LowerBound(from, fromRaw, timeZone), body.Type), ExpressionType.GreaterThanOrEqual);
        }

        if (toRaw is not null)
        {
            if (!column.FilterValueParser!(toRaw, out var to) || to is null)
            {
                return never;
            }

            var upper = FilterRange.UpperBound(to, toRaw, timeZone, out var exclusive);
            var below = Compare(body, Parameter(upper, body.Type), exclusive ? ExpressionType.LessThan : ExpressionType.LessThanOrEqual);
            range = range is null ? below : Expression.AndAlso(range, below);
        }

        return range is null ? never : BuildLambda<T>(range, parameter);
    }

    /// <summary>
    /// A real <c>IN</c> with the whole list as parameters (<c>= ANY(@p)</c> on PostgreSQL). Text
    /// compares without case, like every other engine: <c>lower(column) IN (lowered values)</c>.
    /// </summary>
    private static Expression<Func<T, bool>>? CreateIn<T>(
        GridColumn<T> column,
        Expression body,
        ParameterExpression parameter,
        string json)
    {
        List<string> literals;
        try
        {
            literals = JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            literals = [];
        }

        var never = BuildLambda<T>(Expression.Constant(false), parameter);
        if (literals.Count == 0)
        {
            return never;
        }

        if (body.Type == typeof(string))
        {
            var lowered = literals.Where(static l => l is not null).Select(static l => l.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
            return lowered.Length == 0
                ? never
                : BuildLambda<T>(ContainsCall(typeof(string), lowered, Expression.Call(body, ToLowerMethod)), parameter);
        }

        if (column.FilterValueParser is null)
        {
            return never;
        }

        var values = new List<object>();
        foreach (var literal in literals)
        {
            if (column.FilterValueParser(literal, out var parsed) && parsed is not null && !values.Contains(parsed))
            {
                values.Add(parsed);
            }
        }

        if (values.Count == 0)
        {
            return never;
        }

        var typed = Array.CreateInstance(body.Type, values.Count);
        for (var i = 0; i < values.Count; i++)
        {
            typed.SetValue(values[i], i);
        }

        return BuildLambda<T>(ContainsCall(body.Type, typed, body), parameter);
    }

    private static MethodCallExpression ContainsCall(Type elementType, Array values, Expression item) =>
        Expression.Call(
            ContainsMethod.MakeGenericMethod(elementType),
            Parameter(values, typeof(IEnumerable<>).MakeGenericType(elementType)),
            item);

    public static Expression<Func<T, bool>>? CreateSearch<T>(
        IReadOnlyList<GridColumn<T>> columns,
        string term,
        EFGridTextMatch textMatch = EFGridTextMatch.LowerLike)
    {
        ParameterExpression? parameter = null;
        Expression? combined = null;
        var pattern = $"%{EscapeLike(term)}%";

        foreach (var column in columns)
        {
            if (column.SearchStrategy is null || column.SelectorExpression is null)
            {
                continue;
            }

            if (column.SelectorExpression.ReturnType != typeof(string))
            {
                continue;
            }

            var lambda = column.SelectorExpression;
            var lambdaParameter = (ParameterExpression)lambda.Parameters[0];
            parameter ??= lambdaParameter;
            var body = RebindParameter(lambda.Body, lambdaParameter, parameter);
            var like = BuildLike(body, pattern, textMatch);
            combined = combined is null ? like : Expression.OrElse(combined, like);
        }

        return combined is null || parameter is null ? null : Expression.Lambda<Func<T, bool>>(combined, parameter);
    }

    /// <summary>"The column's text contains <paramref name="term"/>", for the value list's own search box.</summary>
    public static Expression<Func<T, bool>>? CreateContains<T>(GridColumn<T> column, string term, EFGridTextMatch textMatch)
    {
        if (column.SelectorExpression is not { } lambda || lambda.ReturnType != typeof(string))
        {
            return null;
        }

        return BuildLambda<T>(
            BuildLike(lambda.Body, $"%{EscapeLike(term)}%", textMatch),
            (ParameterExpression)lambda.Parameters[0]);
    }

    /// <summary>
    /// Keys are boxed to object (EF strips the Convert node when translating);
    /// this keeps the composition generic without reflection or dynamic dispatch.
    /// </summary>
    public static IQueryable<T> ApplySort<T>(IQueryable<T> source, GridColumn<T> column, SortDirection direction, bool thenBy) =>
        ApplySort(source, column.SelectorExpression!, direction == SortDirection.Descending, thenBy);

    public static IQueryable<T> ApplySort<T>(IQueryable<T> source, LambdaExpression selector, bool descending, bool thenBy) =>
        ApplySort(source, selector.Body, (ParameterExpression)selector.Parameters[0], descending, thenBy);

    public static IQueryable<T> ApplySort<T>(IQueryable<T> source, Expression body, ParameterExpression parameter, bool descending, bool thenBy)
    {
        var key = Expression.Lambda<Func<T, object?>>(Expression.Convert(body, typeof(object)), parameter);

        return (thenBy, descending) switch
        {
            (false, false) => source.OrderBy(key),
            (false, true) => source.OrderByDescending(key),
            (true, false) => ((IOrderedQueryable<T>)source).ThenBy(key),
            (true, true) => ((IOrderedQueryable<T>)source).ThenByDescending(key)
        };
    }

    /// <summary>
    /// An ordering comparison for any sortable type. Strings have no <c>&gt;</c> in an expression
    /// tree, so they go through <c>string.Compare</c>, which EF translates to the same SQL operator;
    /// enums compare by their underlying number, as the C# compiler writes it.
    /// </summary>
    public static Expression Compare(Expression left, Expression right, ExpressionType comparison)
    {
        if (left.Type == typeof(string))
        {
            var compare = Expression.Call(StringCompareMethod, left, right);
            return Expression.MakeBinary(comparison, compare, Expression.Constant(0));
        }

        var underlying = Nullable.GetUnderlyingType(left.Type);
        var core = underlying ?? left.Type;
        if (core.IsEnum)
        {
            var numeric = Enum.GetUnderlyingType(core);
            var target = underlying is null ? numeric : typeof(Nullable<>).MakeGenericType(numeric);
            return Expression.MakeBinary(comparison, Expression.Convert(left, target), Expression.Convert(right, target));
        }

        return Expression.MakeBinary(comparison, left, right);
    }

    private static readonly MethodInfo StringCompareMethod =
        typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])
        ?? throw new InvalidOperationException("string.Compare(string, string) was not found.");

    private static Expression IsEmptyBody(Expression body)
    {
        var nullCheck = Expression.Equal(body, Expression.Constant(null, body.Type));
        return body.Type == typeof(string)
            ? Expression.OrElse(nullCheck, Expression.Equal(body, Expression.Constant(string.Empty)))
            : nullCheck;
    }

    /// <summary>
    /// Case-insensitive match with the pattern as a parameter and <c>\</c> as the escape character
    /// (<see cref="EscapeLike"/> escapes <c>%</c>, <c>_</c> and <c>\</c> in what the user typed).
    /// <para>
    /// <see cref="EFGridTextMatch.LowerLike"/> is <c>lower(column) LIKE @pattern</c>: it works on every
    /// provider, like the in-memory pipeline (<c>OrdinalIgnoreCase</c>). A bare <c>LIKE</c> is
    /// case-sensitive on PostgreSQL, so "c435" missed "C435BE15"; SQLite hid it because its LIKE
    /// ignores ASCII case. <see cref="EFGridTextMatch.ILike"/> is PostgreSQL's <c>column ILIKE @pattern</c>.
    /// </para>
    /// </summary>
    private static MethodCallExpression BuildLike(Expression body, string pattern, EFGridTextMatch textMatch)
    {
        var functions = Expression.Property(null, typeof(EF).GetProperty(nameof(EF.Functions))!);
        var escape = Expression.Constant(EscapeCharacter, typeof(string));

        if (textMatch == EFGridTextMatch.ILike)
        {
            EnsureILikeAvailable();
            return Expression.Call(ILikeMethod.Value!, functions, body, Parameter(pattern, typeof(string)), escape);
        }

        return Expression.Call(
            LikeMethod,
            functions,
            Expression.Call(body, ToLowerMethod),
            Parameter(pattern.ToLowerInvariant(), typeof(string)),
            escape);
    }

    private static Expression<Func<T, bool>> BuildLambda<T>(Expression body, ParameterExpression parameter) =>
        Expression.Lambda<Func<T, bool>>(body, parameter);

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public static Expression RebindParameter(Expression body, ParameterExpression from, ParameterExpression to) =>
        from == to ? body : new ParameterReplacer(from, to).Visit(body);

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == from ? to : base.VisitParameter(node);
    }

    /// <summary>Holder a filter value is read from, so that EF Core sends it as a parameter.</summary>
    private sealed class ParameterBox(object? value)
    {
        public object? Value { get; } = value;
    }
}
