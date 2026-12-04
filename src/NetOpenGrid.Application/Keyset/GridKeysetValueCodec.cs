using System.Globalization;

namespace NetOpenGrid.Application.Keyset;

/// <summary>
/// Writes a sort key's value into a cursor and reads it back, exactly: a page boundary that came
/// back rounded (a date without its ticks, a double without its last digit) would skip or repeat
/// rows. Everything is culture-invariant; a value that does not parse to the key's type is refused.
/// </summary>
public static class GridKeysetValueCodec
{
    /// <summary>Whether a key of this type (or its <see cref="Nullable{T}"/>) can travel in a cursor.</summary>
    public static bool IsSupported(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var target = Nullable.GetUnderlyingType(type) ?? type;

        return target.IsEnum
            || target == typeof(string)
            || target == typeof(bool)
            || target == typeof(byte) || target == typeof(sbyte)
            || target == typeof(short) || target == typeof(ushort)
            || target == typeof(int) || target == typeof(uint)
            || target == typeof(long) || target == typeof(ulong)
            || target == typeof(float) || target == typeof(double) || target == typeof(decimal)
            || target == typeof(DateTime) || target == typeof(DateTimeOffset)
            || target == typeof(DateOnly) || target == typeof(TimeOnly) || target == typeof(TimeSpan)
            || target == typeof(Guid);
    }

    /// <summary>The value as invariant, round-trippable text; null stays null.</summary>
    public static string? Format(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? "1" : "0",
        Enum enumeration => Convert.ToInt64(enumeration, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        // Ticks and Kind: an ISO string would do for the ticks, but Kind has to survive too, because a
        // provider binds Utc and Unspecified values to different column types (Npgsql: timestamptz / timestamp).
        DateTime dateTime => dateTime.Ticks.ToString(CultureInfo.InvariantCulture) + ":" + ((int)dateTime.Kind).ToString(CultureInfo.InvariantCulture),
        DateTimeOffset offset => offset.Ticks.ToString(CultureInfo.InvariantCulture) + ":" + offset.Offset.Ticks.ToString(CultureInfo.InvariantCulture),
        DateOnly date => date.DayNumber.ToString(CultureInfo.InvariantCulture),
        TimeOnly time => time.Ticks.ToString(CultureInfo.InvariantCulture),
        TimeSpan span => span.Ticks.ToString(CultureInfo.InvariantCulture),
        Guid guid => guid.ToString("N"),
        float single => single.ToString("R", CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    /// <summary>
    /// Reads <paramref name="raw"/> as a value of <paramref name="type"/>. Null is only accepted for a
    /// type that can hold it. Never throws on bad input.
    /// </summary>
    public static bool TryParse(string? raw, Type type, out object? value)
    {
        ArgumentNullException.ThrowIfNull(type);
        value = null;

        var underlying = Nullable.GetUnderlyingType(type);
        if (raw is null)
        {
            return underlying is not null || !type.IsValueType;
        }

        var target = underlying ?? type;
        const NumberStyles Integer = NumberStyles.AllowLeadingSign;

        if (target == typeof(string))
        {
            value = raw;
            return true;
        }

        if (target.IsEnum)
        {
            if (!long.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            try
            {
                value = Enum.ToObject(target, number);
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException)
            {
                return false;
            }
        }

        if (target == typeof(bool))
        {
            value = raw == "1";
            return raw is "1" or "0";
        }

        if (target == typeof(DateTime))
        {
            return TryTicksPair(raw, out var ticks, out var kind)
                && ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks
                && kind is >= 0 and <= 2
                && Assign(new DateTime(ticks, (DateTimeKind)kind), out value);
        }

        if (target == typeof(DateTimeOffset))
        {
            if (!TryTicksPair(raw, out var ticks, out var offsetTicks))
            {
                return false;
            }

            try
            {
                value = new DateTimeOffset(ticks, new TimeSpan(offsetTicks));
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        if (target == typeof(DateOnly))
        {
            return int.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var day)
                && day >= DateOnly.MinValue.DayNumber && day <= DateOnly.MaxValue.DayNumber
                && Assign(DateOnly.FromDayNumber(day), out value);
        }

        if (target == typeof(TimeOnly))
        {
            return long.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var ticks)
                && ticks >= TimeOnly.MinValue.Ticks && ticks <= TimeOnly.MaxValue.Ticks
                && Assign(new TimeOnly(ticks), out value);
        }

        if (target == typeof(TimeSpan))
        {
            return long.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var ticks) && Assign(new TimeSpan(ticks), out value);
        }

        if (target == typeof(Guid))
        {
            return Guid.TryParseExact(raw, "N", out var guid) && Assign(guid, out value);
        }

        if (target == typeof(int)) return int.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(long)) return long.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(short)) return short.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(byte)) return byte.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(sbyte)) return sbyte.TryParse(raw, Integer, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(ushort)) return ushort.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(uint)) return uint.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(ulong)) return ulong.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(decimal)) return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(double)) return double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);
        if (target == typeof(float)) return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && Assign(v, out value);

        return false;
    }

    private static bool Assign(object boxed, out object? value)
    {
        value = boxed;
        return true;
    }

    private static bool TryTicksPair(string raw, out long first, out long second)
    {
        first = 0;
        second = 0;
        var separator = raw.IndexOf(':');
        return separator > 0
            && long.TryParse(raw.AsSpan(0, separator), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out first)
            && long.TryParse(raw.AsSpan(separator + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out second);
    }
}
