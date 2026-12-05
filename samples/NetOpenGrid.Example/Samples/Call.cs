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

    /// <summary>
    /// What kind of call it was, as the id of a <see cref="CallType"/>. The grid filters by this id
    /// (<c>filter=callTypeId:in:["&lt;guid&gt;"]</c>) and shows the type's name.
    /// </summary>
    public Guid CallTypeId { get; set; }

    public CallType? CallType { get; set; }
}

/// <summary>Catalog row behind <see cref="Call.CallTypeId"/>: the name is for people, the id is what gets filtered.</summary>
public sealed class CallType
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

public static class CallData
{
    public static readonly string[] Tenants = ["acme", "globex"];

    /// <summary>The call type catalog. "Internal" is last: internal calls always get it.</summary>
    public static readonly CallType[] Types =
    [
        new() { Id = Guid.Parse("7d2f1c1a-0001-4000-8000-000000000001"), Name = "Mobile" },
        new() { Id = Guid.Parse("7d2f1c1a-0002-4000-8000-000000000002"), Name = "Landline" },
        new() { Id = Guid.Parse("7d2f1c1a-0003-4000-8000-000000000003"), Name = "International" },
        new() { Id = Guid.Parse("7d2f1c1a-0004-4000-8000-000000000004"), Name = "Toll-free" },
        new() { Id = Guid.Parse("7d2f1c1a-0005-4000-8000-000000000005"), Name = "Internal" }
    ];

    public static string? TypeName(Guid id) => Array.Find(Types, t => t.Id == id)?.Name;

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
                Trunk = direction == "internal" ? null : trunks[random.Next(trunks.Length)],
                CallTypeId = (direction == "internal" ? Types[^1] : Types[random.Next(Types.Length - 1)]).Id
            };
        }
    }
}
