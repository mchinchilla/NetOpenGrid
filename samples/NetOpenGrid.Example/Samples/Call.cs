namespace NetOpenGrid.Example.Samples;

/// <summary>
/// EF Core entity behind the "calls" grid: one row per phone call of a tenant. The table is the
/// kind that grows by millions of rows, which is why its grid pages by keyset.
/// </summary>
public sealed class Call
{
    public long Id { get; set; }

    /// <summary>Owner of the call. The grid never filters by it: the query it is given already has.</summary>
    public string Tenant { get; set; } = string.Empty;

    public DateTime StartedAt { get; set; }

    public string Extension { get; set; } = string.Empty;

    public string Destination { get; set; } = string.Empty;

    /// <summary>inbound · outbound · internal.</summary>
    public string Direction { get; set; } = string.Empty;

    public int DurationSeconds { get; set; }

    /// <summary>Trunk the call left through; NULL for internal calls.</summary>
    public string? Trunk { get; set; }
}

public static class CallData
{
    public static readonly string[] Tenants = ["acme", "globex"];

    public static IEnumerable<Call> Create(int count)
    {
        string[] directions = ["outbound", "outbound", "inbound", "inbound", "inbound", "internal"];
        string[] trunks = ["SIP-North", "SIP-South", "PRI-1"];

        var random = new Random(7);
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < count; i++)
        {
            var direction = directions[random.Next(directions.Length)];

            yield return new Call
            {
                Id = i + 1,
                Tenant = i % 4 == 0 ? "globex" : "acme",
                // Whole seconds, a few calls per second at times: the timestamp alone is not unique.
                StartedAt = start.AddSeconds(i * 130L + random.Next(120)),
                Extension = (1000 + random.Next(400)).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Destination = direction == "internal"
                    ? (1000 + random.Next(400)).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : $"+504{random.Next(2200_0000, 9999_9999)}",
                Direction = direction,
                DurationSeconds = random.Next(4) == 0 ? 0 : random.Next(5, 1800),
                Trunk = direction == "internal" ? null : trunks[random.Next(trunks.Length)]
            };
        }
    }
}
