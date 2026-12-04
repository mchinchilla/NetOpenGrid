using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace NetOpenGrid.Application.Keyset;

/// <summary>
/// The opaque cursor of keyset paging: base64url over a small JSON document holding the direction,
/// the order it was made for and the key values of the row it points past.
/// <para>
/// It comes back from the browser, so it is read as untrusted input: bounded in size, parsed without
/// ever throwing, and checked against the order and the key types of the grid before any value is
/// used (<see cref="GridKeysetPlan{T}.TryReadCursor"/>). It holds positions only, never filters.
/// </para>
/// </summary>
public static class GridKeysetCursor
{
    /// <summary>Longest cursor accepted from a request.</summary>
    public const int MaxLength = 4096;

    /// <summary>Most key values a cursor may carry.</summary>
    public const int MaxValues = 16;

    /// <summary>The cursor for the page after (<paramref name="backward"/> false) or before the row with these key values.</summary>
    public static string Encode(bool backward, string order, IReadOnlyList<string?> values)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(values);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("d", backward ? "p" : "n");
            writer.WriteString("o", order);
            writer.WriteStartArray("v");
            foreach (var value in values)
            {
                if (value is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(value);
                }
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Base64Url.EncodeToString(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    /// <summary>Reads a cursor's parts. False for anything that is not a cursor this class wrote.</summary>
    public static bool TryDecode(string? token, out bool backward, out string order, out IReadOnlyList<string?> values)
    {
        backward = false;
        order = string.Empty;
        values = [];

        if (string.IsNullOrEmpty(token) || token.Length > MaxLength)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(token);
        }
        catch (FormatException)
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("d", out var direction) || direction.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("o", out var orderElement) || orderElement.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("v", out var valuesElement) || valuesElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var directionText = direction.GetString();
            if (directionText is not ("n" or "p"))
            {
                return false;
            }

            var count = valuesElement.GetArrayLength();
            if (count is 0 or > MaxValues)
            {
                return false;
            }

            var read = new string?[count];
            var index = 0;
            foreach (var element in valuesElement.EnumerateArray())
            {
                switch (element.ValueKind)
                {
                    case JsonValueKind.Null:
                        read[index++] = null;
                        break;
                    case JsonValueKind.String:
                        read[index++] = element.GetString();
                        break;
                    default:
                        return false;
                }
            }

            backward = directionText == "p";
            order = orderElement.GetString() ?? string.Empty;
            values = read;
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or DecoderFallbackException)
        {
            return false;
        }
    }
}
