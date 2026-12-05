using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Binding;
using NetOpenGrid.Infrastructure.Endpoints;
using NetOpenGrid.Infrastructure.Runtime;
using NetOpenGrid.Persistence;

namespace NetOpenGrid.Integration.Tests;

public sealed class LabelCall
{
    public long Id { get; set; }
    public DateTime StartedAt { get; set; }

    /// <summary>Few values (6): the whole list fits under the limit.</summary>
    public Guid CallType { get; set; }

    /// <summary>Many values (40): more than the list's limit, so its search goes to the server.</summary>
    public Guid Center { get; set; }

    /// <summary>A plain text column, no labels: the 1.7.0 list.</summary>
    public string Site { get; set; } = string.Empty;
}

public sealed class LabelCatalogEntry
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class LabelsDb(DbContextOptions<LabelsDb> options) : DbContext(options)
{
    public DbSet<LabelCall> Calls => Set<LabelCall>();

    public DbSet<LabelCatalogEntry> Catalog => Set<LabelCatalogEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LabelCall>().HasKey(c => c.Id);
        modelBuilder.Entity<LabelCall>().Property(c => c.Id).ValueGeneratedNever();
        modelBuilder.Entity<LabelCatalogEntry>().HasKey(c => c.Id);
        modelBuilder.Entity<LabelCatalogEntry>().Property(c => c.Id).ValueGeneratedNever();
    }
}

public sealed record LabelTicket(string Id, string Status, string Owner);

/// <summary>
/// A host whose grids filter by id and show a name: the call explorer of the spec in small.
/// <list type="bullet">
/// <item><c>calls</c>: EF Core over SQLite, keyset paging. <c>callType</c> and <c>center</c> are Guid
/// columns with <c>FilterValueLabels</c> (names from a catalog table, read with the request's own
/// DbContext); <c>site</c> is a text column without labels.</item>
/// <item><c>tickets</c>: in-memory source, <c>status</c> with a resolver, <c>owner</c> without.</item>
/// <item><c>custom</c>: a source of its own that returns the label next to each value and searches by
/// it; its column has no resolver.</item>
/// </list>
/// </summary>
public sealed class LabelsHost : IAsyncDisposable
{
    public const int ListLimit = 8;

    public static readonly (Guid Id, string Name)[] Types =
    [
        (Guid.Parse("7d2f1c1a-0001-4000-8000-000000000001"), "Celular"),
        (Guid.Parse("7d2f1c1a-0002-4000-8000-000000000002"), "Fijo"),
        (Guid.Parse("7d2f1c1a-0003-4000-8000-000000000003"), "Internacional"),
        (Guid.Parse("7d2f1c1a-0004-4000-8000-000000000004"), "Número gratuito"),
        (Guid.Parse("7d2f1c1a-0005-4000-8000-000000000005"), "Interno")
    ];

    /// <summary>40 cost centers; "Centro Norte 00" … "Centro Norte 03" are the only ones with "norte".</summary>
    public static readonly (Guid Id, string Name)[] Centers = Enumerable.Range(0, 40)
        .Select(static i => (
            Guid.Parse($"c0c0c0c0-{i:D4}-4000-8000-{i:D12}"),
            i < 4 ? $"Centro Norte {i:D2}" : $"Centro Sur {i:D2}"))
        .ToArray();

    public static readonly string[] Sites = ["Tegucigalpa", "San Pedro Sula", "La Ceiba"];

    /// <summary>The type of call 1: an id that is in no catalog (a record deleted since).</summary>
    public static readonly Guid OrphanType = Guid.Parse("7d2f1c1a-00ff-4000-8000-0000000000ff");

    private readonly IHost _host;
    private readonly SqliteConnection _connection;

    private LabelsHost(IHost host, SqliteConnection connection, Probe probe)
    {
        _host = host;
        _connection = connection;
        Seen = probe;
        Client = host.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _host.Services;

    public Probe Seen { get; }

    /// <summary>What the host observed, in the order it happened, and how its resolvers should behave.</summary>
    public sealed class Probe
    {
        /// <summary>"sql" for a database command, "labels:{field}" for a resolver call.</summary>
        public List<string> Timeline { get; } = [];

        public List<(string Field, string[] Values)> Resolved { get; } = [];

        public List<string> Sql { get; } = [];

        public List<string> Warnings { get; } = [];

        /// <summary>Requests the custom source got for its value list.</summary>
        public List<GridValueListRequest> CustomRequests { get; } = [];

        public Func<Exception>? Failure { get; set; }

        /// <summary>Appended to every label the catalog resolvers return.</summary>
        public string LabelSuffix { get; set; } = string.Empty;

        public void Clear()
        {
            lock (Timeline)
            {
                Timeline.Clear();
                Resolved.Clear();
                Sql.Clear();
                Warnings.Clear();
                CustomRequests.Clear();
            }
        }
    }

    public static List<LabelCall> SeedCalls()
    {
        var calls = new List<LabelCall>();
        for (var i = 0; i < 120; i++)
        {
            calls.Add(new LabelCall
            {
                Id = i + 1,
                StartedAt = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc).AddMinutes(i * 7),
                // Call 1 points at a type that is in no catalog.
                CallType = i == 0 ? OrphanType : Types[i % Types.Length].Id,
                Center = Centers[i % Centers.Length].Id,
                Site = Sites[i % Sites.Length]
            });
        }

        return calls;
    }

    /// <summary>Names from the catalog table for the ids asked, read with the request's DbContext.</summary>
    private static GridFilterValueLabelResolver CatalogLabels(Probe probe, string kind) => async (ctx, ct) =>
    {
        lock (probe.Timeline)
        {
            probe.Timeline.Add("labels:" + ctx.Field);
            probe.Resolved.Add((ctx.Field, [.. ctx.Values]));
        }

        if (probe.Failure is { } failure)
        {
            throw failure();
        }

        var ids = ctx.Values.Select(Guid.Parse).ToArray();
        var db = ctx.Services.GetRequiredService<LabelsDb>();
        var names = await db.Catalog.AsNoTracking()
            .Where(c => c.Kind == kind && ids.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id.ToString(), c => c.Name, ct);

        return names.ToDictionary(n => n.Key, n => n.Value + probe.LabelSuffix);
    };

    public static async Task<LabelsHost> StartAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var probe = new Probe();

        var tickets = new List<LabelTicket>
        {
            new("T1", "open", "ana"),
            new("T2", "open", "luis"),
            new("T3", "closed", "ana"),
            new("T4", "", "eva")           // a blank status: nothing to label
        };

        var builder = new HostBuilder().ConfigureWebHost(webHost =>
        {
            webHost.UseTestServer();

            webHost.ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddLogging(logging => logging.ClearProviders().AddProvider(new CaptureLoggerProvider(probe)));
                services.AddDbContext<LabelsDb>(db => db.UseSqlite(connection).AddInterceptors(new Recorder(probe)));

                services.AddNetOpenGrid()
                    .AddGrid<LabelCall>("calls", grid => grid
                        .WithTitle("Calls")
                        .WithDefaultPageSize(10)
                        .WithPageSizeChoices([10, 20])
                        .WithFilterValuesLimit(ListLimit)
                        .WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id))
                        .AddColumn(c => c.Id, c => c.Filterable(false))
                        .AddColumn(c => c.StartedAt)
                        .AddColumn(c => c.CallType, c => c
                            .Header("Tipo")
                            .FilterEditor(GridFilterEditor.ValueList)
                            .FilterValueLabels(CatalogLabels(probe, "type")))
                        .AddColumn(c => c.Center, c => c
                            .Header("Centro de costo")
                            .FilterEditor(GridFilterEditor.ValueList)
                            .FilterValueLabels(CatalogLabels(probe, "center")))
                        .AddColumn(c => c.Site),
                        (_, options) => EFCoreGridDataSource<LabelCall>.ForRequest(options, request =>
                            request.Services.GetRequiredService<LabelsDb>().Calls.AsNoTracking()))

                    .AddGrid<LabelTicket>("tickets", grid => grid
                        .WithTitle("Tickets")
                        .AddColumn("id", t => t.Id)
                        .AddColumn("status", t => t.Status, c => c.FilterValueLabels((ctx, _) =>
                        {
                            lock (probe.Timeline)
                            {
                                probe.Timeline.Add("labels:" + ctx.Field);
                                probe.Resolved.Add((ctx.Field, [.. ctx.Values]));
                            }

                            return Task.FromResult<IReadOnlyDictionary<string, string>>(
                                new Dictionary<string, string> { ["open"] = "Abierto", ["closed"] = "Cerrado" });
                        }))
                        .AddColumn("owner", t => t.Owner),
                        (_, options) => new InMemoryGridDataSource<LabelTicket>(options, tickets))

                    .AddGrid<LabelTicket>("custom", grid => grid
                        .WithTitle("Custom")
                        .WithFilterValuesLimit(ListLimit)
                        .AddColumn("id", t => t.Id)
                        .AddColumn("status", t => t.Status)
                        .AddColumn("owner", t => t.Owner),
                        (_, options) => new LabellingSource(new InMemoryGridDataSource<LabelTicket>(options, tickets), probe))

                    // The same source, on a column that also has a resolver (for the chip of a filter in a link).
                    .AddGrid<LabelTicket>("both", grid => grid
                        .WithTitle("Both")
                        .WithFilterValuesLimit(ListLimit)
                        .AddColumn("id", t => t.Id)
                        .AddColumn("status", t => t.Status, c => c.FilterValueLabels((ctx, _) =>
                        {
                            lock (probe.Timeline)
                            {
                                probe.Resolved.Add((ctx.Field, [.. ctx.Values]));
                            }

                            return Task.FromResult<IReadOnlyDictionary<string, string>>(
                                new Dictionary<string, string> { ["open"] = "Abierto", ["closed"] = "Cerrado" });
                        }))
                        .AddColumn("owner", t => t.Owner),
                        (_, options) => new LabellingSource(new InMemoryGridDataSource<LabelTicket>(options, tickets), probe));
            });

            webHost.Configure(app =>
            {
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapNetOpenGrid();

                    // The host's own page: the grid as a fragment, with whatever else the host keeps in the URL.
                    endpoints.MapGet("/page/{grid}", async (string grid, HttpContext http) =>
                    {
                        var runtime = http.RequestServices.GetRequiredKeyedService<IGridRuntime>(grid);
                        var html = await runtime.RenderFragmentAsync(http.Request.ToGridRequestValues(), http.RequestAborted);
                        http.Response.ContentType = "text/html; charset=utf-8";
                        await http.Response.WriteAsync($"<!doctype html><html><body>{html}</body></html>", http.RequestAborted);
                    });
                });
            });
        });

        var host = await builder.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LabelsDb>();
            await db.Database.EnsureCreatedAsync();
            db.Calls.AddRange(SeedCalls());
            db.Catalog.AddRange(Types.Select(static t => new LabelCatalogEntry { Id = t.Id, Kind = "type", Name = t.Name }));
            db.Catalog.AddRange(Centers.Select(static c => new LabelCatalogEntry { Id = c.Id, Kind = "center", Name = c.Name }));
            await db.SaveChangesAsync();
        }

        probe.Clear();
        return new LabelsHost(host, connection, probe);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
        await _connection.DisposeAsync();
    }

    /// <summary>
    /// A source of the host's own: it knows the name of each status, returns it next to the value and
    /// looks for the search text in the name. Everything else is the in-memory source.
    /// </summary>
    private sealed class LabellingSource(InMemoryGridDataSource<LabelTicket> inner, Probe probe)
        : IGridDataSource<LabelTicket>, IGridValueCountSource<LabelTicket>, IGridValueSearchSource<LabelTicket>
    {
        private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
        {
            ["open"] = "Abierto",
            ["closed"] = "Cerrado"
        };

        public ValueTask<PageResult<LabelTicket>> LoadAsync(GridQuery query, CancellationToken cancellationToken = default) =>
            inner.LoadAsync(query, cancellationToken);

        public ValueTask<GridValueCounts> GetValuesAsync(GridColumn<LabelTicket> column, GridQuery context, CancellationToken cancellationToken = default) =>
            inner.GetValuesAsync(column, context, cancellationToken);

        public async ValueTask<GridValueCounts> GetValuesAsync(
            GridColumn<LabelTicket> column,
            GridQuery context,
            GridValueListRequest request,
            CancellationToken cancellationToken = default)
        {
            lock (probe.Timeline)
            {
                probe.CustomRequests.Add(request);
            }

            var all = await inner.GetValuesAsync(column, context, cancellationToken);
            var values = all.Values
                .Select(v => column.Field == "status" && Names.TryGetValue(v.Value, out var name) ? v with { Label = name } : v)
                .Where(v => request.Search is null || (v.Label ?? v.Value).Contains(request.Search, StringComparison.OrdinalIgnoreCase))
                .Take(request.Limit)
                .ToList();

            return new GridValueCounts(values, values.Count);
        }

        // The labels of "status" are this source's, and so is their search.
        public bool SearchesLabels(GridColumn<LabelTicket> column) => column.Field == "status";
    }

    private sealed class CaptureLoggerProvider(Probe probe) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                lock (probe.Timeline)
                {
                    probe.Warnings.Add(formatter(state, exception));
                }
            }
        }
    }

    private sealed class Recorder(Probe probe) : DbCommandInterceptor
    {
        private void Record(DbCommand command)
        {
            lock (probe.Timeline)
            {
                probe.Timeline.Add("sql");
                probe.Sql.Add(command.CommandText);
            }
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Record(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    public static string Encode(string value) => Uri.EscapeDataString(value);

    public static string InFilter(string field, params Guid[] ids) =>
        Encode(field + ":in:" + System.Text.Json.JsonSerializer.Serialize(ids.Select(static id => id.ToString())));

    public static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}
