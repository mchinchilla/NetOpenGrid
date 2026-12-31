using System.Text.Json;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;

namespace NetOpenGrid.Application.Binding;

public sealed record GridQueryNormalization(GridQuery Query, IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// Filters on a known, filterable column whose value does not parse to the column's type
    /// ("abc" against a number, a broken Guid from an old link). They are left out of
    /// <see cref="Query"/>, so no data source ever sees them, and listed here so the grid can show
    /// their chip marked as invalid. The runtime answers such a request with no rows: an invalid
    /// filter matches nothing, in every engine, without failing the request.
    /// </summary>
    public IReadOnlyList<FilterDescriptor> InvalidFilters { get; init; } = [];
}

/// <summary>
/// Parses and normalizes raw request values into a safe <see cref="GridQuery"/>.
/// Unknown fields/operators are dropped (never trusted) with a warning; paging is clamped.
/// </summary>
public static class GridRequestParser
{
    private const string PageParam = "page";
    private const string PageSizeParam = "pageSize";
    private const string SortParam = "sort";
    private const string FilterParam = "filter";
    private const string SearchParam = "q";
    private const string CursorParam = "cursor";
    private const int MaxSearchLength = 200;

    public static GridQueryNormalization Parse<T>(GridRequestValues values, GridOptions<T> options)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(options);

        var warnings = new List<string>();

        // Keyset paging has no page numbers: the position travels in the cursor.
        var keyset = options.Keyset is not null;
        var page = keyset ? PageRequest.FirstPage : Math.Max(ParseIntOr(values.Get(PageParam), 1), PageRequest.FirstPage);
        var requestedPageSize = ParseIntOr(values.Get(PageSizeParam), options.DefaultPageSize);
        var pageSize = Math.Clamp(requestedPageSize, 1, options.MaxPageSize);

        if (requestedPageSize > options.MaxPageSize)
        {
            warnings.Add($"pageSize '{requestedPageSize}' clamped to {options.MaxPageSize}.");
        }

        var sorts = ParseSorts(values.GetAll(SortParam), options, warnings);
        var invalidFilters = new List<FilterDescriptor>();
        var filters = ParseFilters(values.GetAll(FilterParam), options, warnings, invalidFilters);
        var search = ParseSearch(values.Get(SearchParam), options.EnableSearch, warnings);
        var groupBy = keyset ? IgnoreGroupBy(values, warnings) : ParseGroupBy(values, options, warnings);
        var expanded = keyset ? [] : ParseExpanded(values, warnings);

        var query = new GridQuery(
            new PageRequest(page, pageSize),
            sorts,
            filters,
            search,
            groupBy,
            expanded)
        {
            Cursor = keyset ? ParseCursor(values.Get(CursorParam), warnings) : null
        };

        return new GridQueryNormalization(query, warnings) { InvalidFilters = invalidFilters };
    }

    private const int MaxGroupLevels = 3;
    private const int MaxExpandedPaths = 100;

    /// <summary>
    /// The cursor as it came, when it is short enough to be one. Its content is checked by the data
    /// source against the order of the request; here it is only kept from being arbitrarily large.
    /// </summary>
    private static string? ParseCursor(string? raw, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (raw.Length > Keyset.GridKeysetCursor.MaxLength)
        {
            warnings.Add("Ignored oversized cursor.");
            return null;
        }

        return raw;
    }

    private static List<string> IgnoreGroupBy(GridRequestValues values, List<string> warnings)
    {
        if (values.GetAll("groupby").Count > 0)
        {
            warnings.Add("Ignored 'groupby': a grid with keyset paging does not group.");
        }

        return [];
    }

    private static List<string> ParseGroupBy<T>(
        GridRequestValues values,
        GridOptions<T> options,
        List<string> warnings)
    {
        var fields = new List<string>();

        foreach (var raw in values.GetAll("groupby"))
        {
            foreach (var field in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (!options.TryGetColumn(field, out var column))
                {
                    warnings.Add($"Ignored unknown group field '{field}'.");
                    continue;
                }

                if (fields.Contains(column.Field, StringComparer.Ordinal))
                {
                    continue;
                }

                if (fields.Count >= MaxGroupLevels)
                {
                    warnings.Add($"Grouping limited to {MaxGroupLevels} levels; ignored '{field}'.");
                    continue;
                }

                fields.Add(column.Field);
            }
        }

        return fields;
    }

    private static List<string> ParseExpanded(GridRequestValues values, List<string> warnings)
    {
        var paths = new List<string>();

        foreach (var raw in values.GetAll("expand"))
        {
            foreach (var path in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (path.Length > 500)
                {
                    warnings.Add("Ignored oversized expand path.");
                    continue;
                }

                if (paths.Contains(path, StringComparer.Ordinal))
                {
                    continue;
                }

                if (paths.Count >= MaxExpandedPaths)
                {
                    return paths;
                }

                paths.Add(path);
            }
        }

        return paths;
    }

    private static List<SortDescriptor> ParseSorts<T>(
        IReadOnlyList<string> rawValues,
        GridOptions<T> options,
        List<string> warnings)
    {
        var sorts = new List<SortDescriptor>();

        foreach (var raw in rawValues)
        {
            foreach (var token in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var separatorIndex = token.LastIndexOf(':');
                var field = separatorIndex < 0 ? token : token[..separatorIndex];
                var directionToken = separatorIndex < 0 ? null : token[(separatorIndex + 1)..];

                SortDirection direction;
                if (string.IsNullOrEmpty(directionToken) || directionToken.Equals("asc", StringComparison.OrdinalIgnoreCase))
                {
                    direction = SortDirection.Ascending;
                }
                else if (directionToken!.Equals("desc", StringComparison.OrdinalIgnoreCase))
                {
                    direction = SortDirection.Descending;
                }
                else
                {
                    warnings.Add($"Ignored sort direction '{directionToken}' for field '{field}'.");
                    direction = SortDirection.Ascending;
                }

                if (!options.TryGetColumn(field, out var column))
                {
                    warnings.Add($"Ignored unknown sort field '{field}'.");
                    continue;
                }

                if (!column.IsSortable)
                {
                    warnings.Add($"Ignored sort on non-sortable field '{field}'.");
                    continue;
                }

                sorts.Add(new SortDescriptor(column.Field, direction));
            }
        }

        return sorts;
    }

    private static List<FilterDescriptor> ParseFilters<T>(
        IReadOnlyList<string> rawValues,
        GridOptions<T> options,
        List<string> warnings,
        List<FilterDescriptor> invalid)
    {
        var filters = new List<FilterDescriptor>();

        foreach (var raw in rawValues)
        {
            foreach (var token in SplitFilterTokens(raw))
            {
                var parts = token.Split(':', 3);
                if (parts.Length is not (2 or 3))
                {
                    warnings.Add($"Ignored malformed filter '{token}'.");
                    continue;
                }

                var field = parts[0];

                // Compact form "field:>=100" (operator symbol glued to the value).
                if (parts.Length == 2 && FilterOperatorMapper.TryParseLeadingSymbol(parts[1], out var symbolOp, out var symbolValue))
                {
                    parts = [field, FilterOperatorMapper.ToToken(symbolOp), symbolValue];
                }

                if (!FilterOperatorMapper.TryParse(parts[1], out var op))
                {
                    warnings.Add($"Ignored filter operator '{parts[1]}' for field '{field}'.");
                    continue;
                }

                var value = parts.Length == 3 ? parts[2] : string.Empty;
                var isEmptyOp = op is FilterOperator.IsEmpty or FilterOperator.IsNotEmpty;

                if (parts.Length == 2 && !isEmptyOp)
                {
                    warnings.Add($"Ignored filter '{token}': missing value.");
                    continue;
                }

                if (!options.TryGetColumn(field, out var column))
                {
                    warnings.Add($"Ignored unknown filter field '{field}'.");
                    continue;
                }

                if (!column.IsFilterable || !column.AllowedOps.HasFlag(FilterOperatorMapper.ToSet(op)))
                {
                    warnings.Add($"Ignored disallowed operator '{op}' for field '{field}'.");
                    continue;
                }

                if (op == FilterOperator.In && !IsValidInPayload(value))
                {
                    warnings.Add($"Ignored filter '{token}': 'in' requires a non-empty JSON string array.");
                    continue;
                }

                if (!IsParsable(column, op, value))
                {
                    warnings.Add($"Ignored filter '{token}': the value is not valid for field '{field}'.");
                    invalid.Add(new FilterDescriptor(column.Field, op, value));
                    continue;
                }

                filters.Add(new FilterDescriptor(column.Field, op, isEmptyOp ? null : value));
            }
        }

        return filters;
    }

    /// <summary>
    /// Whether a comparison value parses to the column's type, by the column's own
    /// <see cref="GridColumn{T}.FilterValueParser"/> (the parser every engine filters with). Text
    /// operators, the empty checks and columns without a typed parser (strings, JSON) take anything.
    /// For <c>in</c>, every non-empty element must parse; an empty element stands for "no value".
    /// </summary>
    private static bool IsParsable<T>(GridColumn<T> column, FilterOperator op, string value)
    {
        if (column.FilterValueParser is not { } parser)
        {
            return true;
        }

        switch (op)
        {
            case FilterOperator.Equals:
            case FilterOperator.NotEquals:
            case FilterOperator.GreaterThan:
            case FilterOperator.GreaterThanOrEqual:
            case FilterOperator.LessThan:
            case FilterOperator.LessThanOrEqual:
                return parser(value, out _);

            case FilterOperator.Between:
                return FilterRange.TrySplit(value, out var from, out var to)
                    && (from is null || parser(from, out _))
                    && (to is null || parser(to, out _));

            case FilterOperator.In:
                foreach (var element in JsonSerializer.Deserialize<List<string?>>(value) ?? [])
                {
                    if (!string.IsNullOrEmpty(element) && !parser(element, out _))
                    {
                        return false;
                    }
                }

                return true;

            default:
                return true;
        }
    }

    private static bool IsValidInPayload(string value)
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(value) is { Count: > 0 };
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Comma-splits filter tokens, but commas inside [ ... ] (the In operator's JSON payload) stay intact.
    /// </summary>
    private static IEnumerable<string> SplitFilterTokens(string raw)
    {
        if (!raw.Contains('['))
        {
            return raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        var tokens = new List<string>();
        var depth = 0;
        var start = 0;

        for (var i = 0; i < raw.Length; i++)
        {
            switch (raw[i])
            {
                case '[':
                    depth++;
                    break;
                case ']':
                    depth--;
                    break;
                case ',' when depth == 0:
                    tokens.Add(raw[start..i].Trim());
                    start = i + 1;
                    break;
            }
        }

        tokens.Add(raw[start..].Trim());
        return tokens.Where(static t => t.Length > 0);
    }

    private static string? ParseSearch(string? raw, bool enabled, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!enabled)
        {
            warnings.Add("Ignored the search: the grid has none.");
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxSearchLength)
        {
            warnings.Add($"Search term truncated to {MaxSearchLength} characters.");
            trimmed = trimmed[..MaxSearchLength];
        }

        return trimmed;
    }

    private static int ParseIntOr(string? raw, int fallback) =>
        int.TryParse(raw, out var parsed) ? parsed : fallback;
}
