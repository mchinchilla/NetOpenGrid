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
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Binding;
using NetOpenGrid.Infrastructure.Endpoints;
using NetOpenGrid.Infrastructure.Runtime;
using NetOpenGrid.Persistence;

namespace NetOpenGrid.Integration.Tests;

public enum Mounts
{
    AdminThenTenant,
    TenantThenAdmin,
    TenantOnly,
    AdminOnly
}

public sealed class PortalCall
{
    public long Id { get; set; }
    public string Tenant { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public string Destination { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public int Rings { get; set; }
}

public sealed class PortalDb(DbContextOptions<PortalDb> options) : DbContext(options)
{
    public DbSet<PortalCall> Calls => Set<PortalCall>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PortalCall>().HasKey(c => c.Id);
        modelBuilder.Entity<PortalCall>().Property(c => c.Id).ValueGeneratedNever();
    }
}

public sealed record PortalProduct(string Sku, string Name, int Stock);

/// <summary>
/// A small multi-tenant host: an admin area (<c>/admin/grids</c>, the mount a 1.6 host already
/// has) and a customer portal under <c>/c/{tenant}</c> whose "calls" grid pages by keyset over an
/// EF Core query built from the request (its DbContext and the tenant of its route).
/// </summary>
public sealed class Portal : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly SqliteConnection _connection;

    private Portal(IHost host, SqliteConnection connection, List<string> commands, IReadOnlyList<PortalCall> calls)
    {
        _host = host;
        _connection = connection;
        Commands = commands;
        Calls = calls;
        Client = host.GetTestClient();
    }

    public HttpClient Client { get; }

    public IServiceProvider Services => _host.Services;

    /// <summary>SQL run against the database since the host started (or the last Clear()).</summary>
    public List<string> Commands { get; }

    public IReadOnlyList<PortalCall> Calls { get; }

    public GridOptions<PortalCall> CallOptions { get; private init; } = null!;

    public string TenantOf(long id) => Calls.Single(c => c.Id == id).Tenant;

    public List<long> IdsOf(string tenant) => Calls.Where(c => c.Tenant == tenant).Select(static c => c.Id).Order().ToList();

    /// <summary>The order of <c>sort=destination:asc</c>: destination, then the declared keys (started desc, id desc).</summary>
    public List<long> OrderedByDestination(string tenant) => Calls
        .Where(c => c.Tenant == tenant)
        .OrderBy(static c => c.Destination, StringComparer.Ordinal)
        .ThenByDescending(static c => c.StartedAt)
        .ThenByDescending(static c => c.Id)
        .Select(static c => c.Id)
        .ToList();

    private static List<PortalCall> Seed()
    {
        var calls = new List<PortalCall>();
        for (var i = 0; i < 105; i++)
        {
            var tenant = i % 7 < 4 ? "acme" : "globex";
            calls.Add(new PortalCall
            {
                Id = ((i * 59) % 105) + 1,
                Tenant = tenant,
                StartedAt = new DateTime(2026, 3, 1, 9, 0, 0).AddHours((i * 11) % 90),
                Destination = "+5025500" + ((i * 31) % 13).ToString("D2", CultureInfo.InvariantCulture) + (tenant == "acme" ? "11" : "22"),
                Note = tenant + " note",
                Rings = (i * 5) % 4
            });
        }

        return calls;
    }

    private static void ConfigureCalls(GridOptionsBuilder<PortalCall> grid) => grid
        .WithTitle("Calls")
        .WithDefaultPageSize(10)
        .WithMaxPageSize(200)
        .WithPageSizeChoices([5, 7, 10, 200])
        .WithFilterValuesLimit(5)
        .WithExportFormats(GridExportFormats.All)
        .WithContextParameters("tenant")
        .WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id))
        .EnableRowSelection(c => c.Id.ToString(CultureInfo.InvariantCulture))
        .AddColumn(c => c.Id, c => c.Filterable(false))
        .AddColumn(c => c.StartedAt, c => c.WithRangeFilter())
        .AddColumn(c => c.Destination, c => c
            .FilterEditor(GridFilterEditor.Operators)
            .ExportFormat(number => number[..4] + "****" + number[^2..]))
        .AddColumn(c => c.Note)
        .AddColumn(c => c.Rings, c => c.ExportFormat(rings => "r#" + rings.ToString(CultureInfo.InvariantCulture)));

    // The source is built from the request: its own DbContext, and the tenant of its route.
    private static EFCoreGridDataSource<PortalCall> CallSource(GridOptions<PortalCall> options) =>
        EFCoreGridDataSource<PortalCall>.ForRequest(options, context =>
        {
            var tenant = context["tenant"];
            return context.Services.GetRequiredService<PortalDb>().Calls.AsNoTracking().Where(c => c.Tenant == tenant);
        });

    private static async Task Fragment(HttpContext http, string grid, GridRequestValues? values = null)
    {
        var runtime = http.RequestServices.GetRequiredKeyedService<IGridRuntime>(grid);
        var html = await runtime.RenderFragmentAsync(values ?? http.Request.ToGridRequestValues(), http.RequestAborted);
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync($"<!doctype html><html><body>{html}</body></html>", http.RequestAborted);
    }

    public static async Task<Portal> StartAsync(Mounts mounts = Mounts.AdminThenTenant)
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var commands = new List<string>();
        var calls = Seed();
        GridOptions<PortalCall>? callOptions = null;

        var builder = new HostBuilder().ConfigureWebHost(webHost =>
        {
            webHost.UseTestServer();

            webHost.ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddDbContext<PortalDb>(db => db.UseSqlite(connection).AddInterceptors(new Recorder(commands)));

                services.AddNetOpenGrid()
                    .AddGrid<PortalCall>("calls", ConfigureCalls, (_, options) =>
                    {
                        callOptions = options;
                        return CallSource(options);
                    })
                    .AddGrid<PortalCall>("capped", grid =>
                    {
                        ConfigureCalls(grid);
                        grid.WithMaxExportRows(30)
                            .WithKeysetPaging(k => k.Descending(c => c.StartedAt).Descending(c => c.Id).WithCountCap(20));
                    }, (_, options) => CallSource(options))
                    .AddGrid<PortalProduct>("products", grid => grid
                        .WithTitle("Products")
                        .WithDefaultPageSize(5)
                        .WithPageSizeChoices([5, 10])
                        .AddColumn("sku", p => p.Sku)
                        .AddColumn("name", p => p.Name)
                        .AddColumn("stock", p => p.Stock),
                        (_, options) => new InMemoryGridDataSource<PortalProduct>(
                            options,
                            Enumerable.Range(1, 12).Select(static i => new PortalProduct($"SKU-{i:D2}", $"Product {i}", i * 3)).ToList()));
            });

            webHost.Configure(app =>
            {
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    void Admin() => endpoints.MapNetOpenGrid(o => o.Prefix = "/admin/grids");
                    void Tenant() => endpoints.MapGroup("/c/{tenant}").MapNetOpenGrid(o => o.Prefix = "/grids");

                    switch (mounts)
                    {
                        case Mounts.AdminThenTenant:
                            Admin();
                            Tenant();
                            break;
                        case Mounts.TenantThenAdmin:
                            Tenant();
                            Admin();
                            break;
                        case Mounts.TenantOnly:
                            Tenant();
                            endpoints.MapNetOpenGridAssets();
                            break;
                        default:
                            Admin();
                            break;
                    }

                    // The host's own pages: the grid as a fragment inside them.
                    endpoints.MapGet("/c/{tenant}/calls", (HttpContext http) => Fragment(http, "calls"));
                    endpoints.MapGet("/c/{tenant}/products", (HttpContext http) => Fragment(http, "products"));
                    endpoints.MapGet("/admin/products", (HttpContext http) => Fragment(http, "products"));
                    endpoints.MapGet("/admin/tenants/{tenant}/products", (HttpContext http) => Fragment(http, "products"));
                    endpoints.MapGet("/admin/tenants/{tenant}/calls", (HttpContext http) => Fragment(http, "calls"));
                    endpoints.MapGet("/me/calls", (HttpContext http) =>
                        Fragment(http, "calls", http.Request.ToGridRequestValues().WithContext("tenant", "globex")));
                });
            });
        });

        var host = await builder.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PortalDb>();
            await db.Database.EnsureCreatedAsync();
            db.Calls.AddRange(calls);
            await db.SaveChangesAsync();
        }

        // The runtime (and with it the options) is built on first use.
        _ = host.Services.GetRequiredKeyedService<IGridRuntime>("calls");
        commands.Clear();

        return new Portal(host, connection, commands, calls) { CallOptions = callOptions! };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
        await _connection.DisposeAsync();
    }

    private sealed class Recorder(List<string> commands) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            lock (commands)
            {
                commands.Add(command.CommandText);
            }

            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            lock (commands)
            {
                commands.Add(command.CommandText);
            }

            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
