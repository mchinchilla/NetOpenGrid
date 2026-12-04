namespace NetOpenGrid.Domain.GridQuerying;

/// <summary>
/// Wire format of the <see cref="FilterOperator.Between"/> value: <c>from..to</c>, both ends
/// inclusive. Either end may be empty (<c>from..</c> is "from on", <c>..to</c> is "up to"), not both.
/// <para>
/// On a date-and-time column an upper end written as a plain date (<c>2026-03-31</c>) covers that
/// whole day: every engine turns it into "before the next day" (see <see cref="IsDateOnlyLiteral"/>),
/// so <c>2026-01-01..2026-03-31</c> is the first quarter, last day included.
/// </para>
/// </summary>
public static class FilterRange
{
    public const string Separator = "..";

    /// <summary>Splits <paramref name="raw"/> at the separator. False when there is none or both ends are empty.</summary>
    public static bool TrySplit(string? raw, out string? from, out string? to)
    {
        from = null;
        to = null;

        if (string.IsNullOrEmpty(raw))
        {
            return false;
        }

        var index = raw.IndexOf(Separator, StringComparison.Ordinal);
        if (index < 0)
        {
            return false;
        }

        var left = raw[..index].Trim();
        var right = raw[(index + Separator.Length)..].Trim();
        from = left.Length == 0 ? null : left;
        to = right.Length == 0 ? null : right;
        return from is not null || to is not null;
    }

    /// <summary>The value for a range: <c>from..to</c> with empty text for an open end.</summary>
    public static string Format(string? from, string? to) => $"{from}{Separator}{to}";

    /// <summary>A plain <c>yyyy-MM-dd</c> date, with no time of day.</summary>
    public static bool IsDateOnlyLiteral(string? raw) =>
        raw is { Length: 10 } &&
        raw[4] == '-' && raw[7] == '-' &&
        DateOnly.TryParseExact(raw, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);

    /// <summary>
    /// The upper end to compare with, and whether it is exclusive: a date-only literal against a
    /// <see cref="DateTime"/> or <see cref="DateTimeOffset"/> value becomes the start of the next day
    /// (exclusive); anything else stays as parsed (inclusive).
    /// </summary>
    public static object UpperBound(object parsed, string raw, out bool exclusive)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        exclusive = false;

        if (!IsDateOnlyLiteral(raw))
        {
            return parsed;
        }

        switch (parsed)
        {
            case DateTime dateTime when dateTime.Date <= DateTime.MaxValue.Date.AddDays(-1):
                exclusive = true;
                return dateTime.AddDays(1);
            case DateTimeOffset offset when offset.UtcDateTime.Date <= DateTime.MaxValue.Date.AddDays(-1):
                exclusive = true;
                return offset.AddDays(1);
            default:
                return parsed;
        }
    }
}
