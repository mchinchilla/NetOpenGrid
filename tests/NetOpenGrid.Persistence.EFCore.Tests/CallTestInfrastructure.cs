using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

public enum CallDirection
{
    Inbound = 0,
    Outbound = 1,
    Internal = 2
}

/// <summary>A call record: the shape of table keyset paging is for (many rows, newest first).</summary>
public sealed class Call
{
    public long Id { get; set; }
    public string Tenant { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string? Note { get; set; }
    public int? Duration { get; set; }
    public int Rings { get; set; }
    public bool Answered { get; set; }
    public CallDirection Direction { get; set; }
}

public sealed class CallDb(DbContextOptions<CallDb> options) : DbContext(options)
{
    public DbSet<Call> Calls => Set<Call>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // A name of its own: the PostgreSQL run creates and drops this table in whatever database it is given.
        modelBuilder.Entity<Call>().ToTable("nog_test_calls");
        modelBuilder.Entity<Call>().HasKey(c => c.Id);
        modelBuilder.Entity<Call>().Property(c => c.Id).ValueGeneratedNever();
    }
}

public static class CallData
{
    public static readonly DateTime Start = new(2026, 3, 1, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Rows stored in an order unrelated to any sort, with many repeated values in every sortable
    /// column and NULLs in the nullable ones. Only <see cref="Call.Id"/> is unique.
    /// </summary>
    public static IReadOnlyList<Call> Create(int count = 137)
    {
        var calls = new List<Call>(count);
        for (var i = 0; i < count; i++)
        {
            calls.Add(new Call
            {
                Id = ((i * 59) % count) + 1,
                Tenant = i % 2 == 0 ? "acme" : "globex",
                StartedAt = Start.AddMinutes((i * 37) % 23),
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
    /// <summary>The call grid, keyset-paged with the given keys (default: started desc, id desc).</summary>
    public static GridOptions<Call> Options(
        Action<GridKeysetBuilder<Call>>? keys = null,
        Action<GridOptionsBuilder<Call>>? extra = null)
    {
        var builder = Columns()
            .WithKeysetPaging(keys ?? (static k => k.Descending(c => c.StartedAt).Descending(c => c.Id)));

        extra?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>The same columns without keyset paging (page numbers, OFFSET).</summary>
    public static GridOptions<Call> PagedOptions(Action<GridOptionsBuilder<Call>>? extra = null)
    {
        var builder = Columns();
        extra?.Invoke(builder);
        return builder.Build();
    }

    private static GridOptionsBuilder<Call> Columns() =>
        new GridOptionsBuilder<Call>()
            .WithId("calls")
            .WithDefaultPageSize(10)
            .WithMaxPageSize(500)
            .AddColumn(c => c.Id, c => c.Filterable(false))
            .AddColumn(c => c.StartedAt, c => c.WithRangeFilter())
            .AddColumn(c => c.Destination, c => c.Searchable().FilterEditor(GridFilterEditor.Operators))
            .AddColumn(c => c.Note)
            .AddColumn(c => c.Duration)
            .AddColumn(c => c.Rings, c => c.WithRangeFilter())
            .AddColumn(c => c.Answered)
            .AddColumn(c => c.Direction);
}

/// <summary>An in-memory SQLite database with the calls loaded, and every SQL command it ran.</summary>
public sealed class CallDatabase : IDisposable
{
    private readonly SqliteConnection _connection;

    public CallDatabase(IReadOnlyList<Call>? calls = null)
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        // PostgreSQL's LIKE is case-sensitive; SQLite's is not unless told so. With this the tests
        // prove the translation ignores case by itself.
        using (var pragma = _connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA case_sensitive_like = ON;";
            pragma.ExecuteNonQuery();
        }

        Rows = calls ?? CallData.Create();
        Db = new CallDb(new DbContextOptionsBuilder<CallDb>()
            .UseSqlite(_connection)
            .AddInterceptors(new Recorder(Commands))
            .Options);
        Db.Database.EnsureCreated();
        Db.Calls.AddRange(Rows);
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        Commands.Clear();
    }

    public CallDb Db { get; }

    public IReadOnlyList<Call> Rows { get; }

    /// <summary>The text of every command run since the last <c>Clear()</c>.</summary>
    public List<string> Commands { get; } = [];

    public EFCoreGridDataSource<Call> Source(GridOptions<Call> options, Func<IQueryable<Call>, IQueryable<Call>>? scope = null) =>
        new(options, _ => ValueTask.FromResult(scope is null ? Db.Calls.AsNoTracking() : scope(Db.Calls.AsNoTracking())));

    public void Dispose()
    {
        Db.Dispose();
        _connection.Dispose();
    }

    private sealed class Recorder(List<string> commands) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result)
        {
            commands.Add(command.CommandText);
            return base.ReaderExecuting(command, eventData, result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            commands.Add(command.CommandText);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

/// <summary>
/// The order a keyset request must produce, worked out in memory with nothing shared with the
/// code under test: one comparison per key, with the NULL placement the mode declares.
/// </summary>
public sealed class ExpectedOrder
{
    private readonly List<(Func<Call, object?> Key, bool Descending)> _keys = [];
    private readonly GridKeysetNulls _nulls;

    public ExpectedOrder(GridKeysetNulls nulls) => _nulls = nulls;

    public ExpectedOrder By(Func<Call, object?> key, bool descending = false)
    {
        _keys.Add((key, descending));
        return this;
    }

    public List<long> Sort(IEnumerable<Call> calls)
    {
        var list = calls.ToList();
        list.Sort(Compare);
        return list.Select(static c => c.Id).ToList();
    }

    private int Compare(Call left, Call right)
    {
        foreach (var (key, descending) in _keys)
        {
            var a = key(left);
            var b = key(right);

            if (a is null || b is null)
            {
                if (a is null && b is null)
                {
                    continue;
                }

                // Where the NULLs go on the way forward, for this key's direction.
                var nullsFirst = _nulls switch
                {
                    GridKeysetNulls.Largest => descending,
                    GridKeysetNulls.Smallest => !descending,
                    _ => false
                };

                return (a is null) == nullsFirst ? -1 : 1;
            }

            var order = a is string text
                ? string.CompareOrdinal(text, (string)b)
                : System.Collections.Comparer.DefaultInvariant.Compare(a, b);

            if (order != 0)
            {
                return descending ? -order : order;
            }
        }

        return 0;
    }
}

/// <summary>
/// Runs only when <c>NOG_TEST_POSTGRES</c> holds a connection string to a PostgreSQL the test may
/// create a table in. Skipped anywhere else (CI has no server).
/// </summary>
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
