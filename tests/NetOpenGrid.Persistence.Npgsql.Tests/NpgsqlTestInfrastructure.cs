using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using Npgsql;
using Xunit;

namespace NetOpenGrid.Persistence.Npgsql.Tests;

public enum CallDirection
{
    Inbound = 0,
    Outbound = 1,
    Internal = 2
}

/// <summary>
/// A call record read through <see cref="NpgsqlGridDataSource{TRow}"/>: a <c>timestamptz</c> as
/// <see cref="DateTime"/> (<see cref="StartedAt"/>) and as <see cref="DateTimeOffset"/>
/// (<see cref="EndedAt"/>), an enum stored as an integer, and nullable columns.
/// </summary>
public sealed class Call
{
    public long Id { get; set; }
    public string Tenant { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTimeOffset EndedAt { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string? Note { get; set; }
    public int? Duration { get; set; }
    public int Rings { get; set; }
    public bool Answered { get; set; }
    public CallDirection Direction { get; set; }
}

public static class CallData
{
    public static readonly DateTime Start = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// The same rows as the EF Core tests: stored in an order unrelated to any sort, many repeated
    /// values per column, NULLs in the nullable ones; only <see cref="Call.Id"/> is unique. Even rows
    /// belong to tenant "acme", odd rows to "globex".
    /// </summary>
    public static IReadOnlyList<Call> Create(int count = 137)
    {
        var calls = new List<Call>(count);
        for (var i = 0; i < count; i++)
        {
            var started = Start.AddMinutes((i * 37) % 23);
            calls.Add(new Call
            {
                Id = ((i * 59) % count) + 1,
                Tenant = i % 2 == 0 ? "acme" : "globex",
                StartedAt = started,
                EndedAt = new DateTimeOffset(started.AddSeconds((i * 17) % 13 * 10)),
                Destination = "+50255" + ((i * 31) % 17).ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
                Note = i % 4 == 0 ? null : "note " + ((i * 7) % 6),
                Duration = i % 5 == 0 ? null : (i * 13) % 11,
                Rings = (i * 5) % 9,
                Answered = i % 3 != 0,
                Direction = (CallDirection)(i % 3)
            });
        }

        return calls;
    }
}

public static class CallGrid
{
    public const string Projection =
        @"SELECT c.id AS ""Id"", c.tenant AS ""Tenant"", c.started_at AS ""StartedAt"", c.ended_at AS ""EndedAt"", "
        + @"c.destination AS ""Destination"", c.note AS ""Note"", c.duration AS ""Duration"", c.rings AS ""Rings"", "
        + @"c.answered AS ""Answered"", c.direction AS ""Direction"" FROM nog_npgsql_calls c";

    public static GridSqlMap Map(int? countCap = null) => new(
        Projection: Projection,
        BaseWhere: "TRUE",
        Columns: new Dictionary<string, GridSqlColumn>
        {
            ["id"] = new("c.id", typeof(long), "Id"),
            ["startedAt"] = new("c.started_at", typeof(DateTime), "StartedAt"),
            ["endedAt"] = new("c.ended_at", typeof(DateTimeOffset), "EndedAt"),
            ["destination"] = new("c.destination", typeof(string), "Destination", Searchable: true),
            ["note"] = new("c.note", typeof(string), "Note"),
            ["duration"] = new("c.duration", typeof(int), "Duration"),
            ["rings"] = new("c.rings", typeof(int), "Rings"),
            ["answered"] = new("c.answered", typeof(bool), "Answered"),
            ["direction"] = new("c.direction", typeof(int), "Direction"),
        },
        DefaultOrderBy: "c.id",
        CountCap: countCap);

    /// <summary>The call grid, keyset-paged with the given keys (default: started desc, id desc).</summary>
    public static GridOptions<Call> Options(Action<GridKeysetBuilder<Call>>? keys = null, Action<GridOptionsBuilder<Call>>? extra = null)
    {
        var builder = Columns().WithKeysetPaging(keys ?? (static k => k.Descending(c => c.StartedAt).Descending(c => c.Id)));
        extra?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>The same columns without keyset paging (page numbers, OFFSET).</summary>
    public static GridOptions<Call> PagedOptions() => Columns().Build();

    private static GridOptionsBuilder<Call> Columns() =>
        new GridOptionsBuilder<Call>()
            .WithId("calls")
            .WithDefaultPageSize(10)
            .WithMaxPageSize(500)
            .WithContextParameters("tenant")
            .AddColumn(c => c.Id, c => c.Filterable(false).Aggregate(GridAggregate.Count))
            .AddColumn(c => c.StartedAt, c => c.WithRangeFilter())
            .AddColumn(c => c.EndedAt)
            .AddColumn(c => c.Destination, c => c.Searchable())
            .AddColumn(c => c.Note)
            .AddColumn(c => c.Duration)
            .AddColumn(c => c.Rings, c => c.Aggregate(GridAggregate.Sum))
            .AddColumn(c => c.Answered)
            .AddColumn(c => c.Direction);
}

/// <summary>
/// One PostgreSQL for every test that needs one (<c>NOG_TEST_POSTGRES</c>, a superuser connection
/// string). It creates the table <c>nog_npgsql_calls</c> with row-level security forced on it and a
/// login role, <c>nog_npgsql_app</c>, that is neither superuser nor BYPASSRLS: a superuser skips
/// RLS altogether, so only a connection as that role proves anything about the scope. The policy
/// reads the tenant from the transaction setting <c>nog.tenant</c>.
/// </summary>
public sealed class CallDatabase : IAsyncLifetime
{
    public const string AppRole = "nog_npgsql_app";
    private const string AppPassword = "nog_npgsql_app_test";

    private NpgsqlDataSource? _admin;

    /// <summary>The application's pool: connects as <see cref="AppRole"/>. At most one connection, so a later call reuses it.</summary>
    public NpgsqlDataSource App { get; private set; } = null!;

    public bool Available => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable));

    public async Task InitializeAsync()
    {
        if (!Available)
        {
            return;
        }

        var adminConnection = Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable)!;
        _admin = NpgsqlDataSource.Create(adminConnection);

        await using (var cmd = _admin.CreateCommand(
            $"""
            DROP TABLE IF EXISTS nog_npgsql_calls;
            DO $$ BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{AppRole}') THEN
                    CREATE ROLE {AppRole} LOGIN PASSWORD '{AppPassword}' NOSUPERUSER NOBYPASSRLS;
                END IF;
            END $$;
            CREATE TABLE nog_npgsql_calls (
                id bigint PRIMARY KEY,
                tenant text NOT NULL,
                started_at timestamptz NOT NULL,
                ended_at timestamptz NOT NULL,
                destination text NOT NULL,
                note text,
                duration integer,
                rings integer NOT NULL,
                answered boolean NOT NULL,
                direction integer NOT NULL
            );
            ALTER TABLE nog_npgsql_calls ENABLE ROW LEVEL SECURITY;
            ALTER TABLE nog_npgsql_calls FORCE ROW LEVEL SECURITY;
            CREATE POLICY nog_tenant ON nog_npgsql_calls USING (tenant = current_setting('nog.tenant', true));
            GRANT SELECT ON nog_npgsql_calls TO {AppRole};
            """))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var batch = _admin.CreateBatch())
        {
            foreach (var c in CallData.Create())
            {
                batch.BatchCommands.Add(new NpgsqlBatchCommand(
                    "INSERT INTO nog_npgsql_calls VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)")
                {
                    Parameters =
                    {
                        new() { Value = c.Id }, new() { Value = c.Tenant }, new() { Value = c.StartedAt },
                        new() { Value = c.EndedAt }, new() { Value = c.Destination }, new() { Value = (object?)c.Note ?? DBNull.Value },
                        new() { Value = (object?)c.Duration ?? DBNull.Value }, new() { Value = c.Rings },
                        new() { Value = c.Answered }, new() { Value = (int)c.Direction },
                    }
                });
            }

            await batch.ExecuteNonQueryAsync();
        }

        var app = new NpgsqlConnectionStringBuilder(adminConnection)
        {
            Username = AppRole,
            Password = AppPassword,
            MaxPoolSize = 1,
        };
        App = NpgsqlDataSource.Create(app.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_admin is null)
        {
            return;
        }

        await App.DisposeAsync();
        // The table first (its grant goes with it), then the role: nothing of this run stays behind.
        await using (var cmd = _admin.CreateCommand($"DROP TABLE IF EXISTS nog_npgsql_calls; DROP ROLE IF EXISTS {AppRole}"))
        {
            await cmd.ExecuteNonQueryAsync();
        }

        await _admin.DisposeAsync();
    }

    /// <summary>The scope a host would write: the tenant from the request's context parameter, for this transaction only.</summary>
    public static ValueTask ScopeToTenant(NpgsqlConnection connection, NpgsqlTransaction transaction, Domain.GridQuerying.GridQuery query, CancellationToken cancellationToken) =>
        SetTenantAsync(connection, transaction, query.Context["tenant"], cancellationToken);

    public static async ValueTask SetTenantAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string tenant, CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT set_config('nog.tenant', $1, true)", connection, transaction)
        {
            Parameters = { new() { Value = tenant } }
        };
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<CallDatabase>
{
    public const string Name = "postgres";
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public const string Variable = "NOG_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
        {
            Skip = $"Set {Variable} to a PostgreSQL connection string to run this test.";
        }
    }
}
