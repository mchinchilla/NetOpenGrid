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

    /// <summary>
    /// The lower end to compare with. With a <paramref name="timeZone"/>, a date-only literal against a
    /// <see cref="DateTime"/> or <see cref="DateTimeOffset"/> value is the start of that day in the zone,
    /// as a UTC instant; anything else (and everything without a zone) stays as parsed.
    /// </summary>
    public static object LowerBound(object parsed, string raw, TimeZoneInfo? timeZone)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        if (timeZone is null || parsed is not (DateTime or DateTimeOffset) || !TryParseDate(raw, out var day))
        {
            return parsed;
        }

        return AsParsed(parsed, StartOfDay(day, timeZone));
    }

    /// <summary>
    /// The upper end to compare with, and whether it is exclusive. With a <paramref name="timeZone"/>, a
    /// date-only literal against a <see cref="DateTime"/> or <see cref="DateTimeOffset"/> value becomes the
    /// start of the next day in the zone (exclusive), as a UTC instant. Without one, as
    /// <see cref="UpperBound(object, string, out bool)"/>.
    /// </summary>
    public static object UpperBound(object parsed, string raw, TimeZoneInfo? timeZone, out bool exclusive)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        if (timeZone is null || parsed is not (DateTime or DateTimeOffset) || !TryParseDate(raw, out var day) || day == DateOnly.MaxValue)
        {
            return UpperBound(parsed, raw, out exclusive);
        }

        exclusive = true;
        return AsParsed(parsed, StartOfDay(day.AddDays(1), timeZone));
    }

    private static bool TryParseDate(string? raw, out DateOnly day)
    {
        day = default;
        return IsDateOnlyLiteral(raw) &&
            DateOnly.TryParseExact(raw, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out day);
    }

    private static object AsParsed(object parsed, DateTime utc) =>
        parsed is DateTimeOffset ? new DateTimeOffset(utc) : (object)utc;

    /// <summary>
    /// The first instant of <paramref name="day"/> in <paramref name="zone"/>, in UTC. A midnight the clocks skip
    /// (a zone that moves forward at 24:00) starts the day at its first valid time; a midnight that happens twice
    /// starts it at the first of the two.
    /// </summary>
    private static DateTime StartOfDay(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        if (zone.IsAmbiguousTime(local))
        {
            var latest = zone.GetAmbiguousTimeOffsets(local).Max();
            return DateTime.SpecifyKind(local - latest, DateTimeKind.Utc);
        }

        // A skipped hour is at most a few hours long; step until the clock exists again.
        for (var i = 0; i < 24 * 4 && zone.IsInvalidTime(local); i++)
        {
            local = local.AddMinutes(15);
        }

        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}
