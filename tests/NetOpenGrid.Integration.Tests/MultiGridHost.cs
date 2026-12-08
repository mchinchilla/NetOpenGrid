using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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
using Xunit;

namespace NetOpenGrid.Integration.Tests;

public sealed class MultiOrder
{
    public long Id { get; set; }
    public string Customer { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int Total { get; set; }
}

public sealed class MultiLine
{
    public long Id { get; set; }
    public int CustomerId { get; set; }
    public string Product { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public int Amount { get; set; }
}

public sealed record MultiCustomer(int Id, string Name, string City);

public sealed class MultiDb(DbContextOptions<MultiDb> options) : DbContext(options)
{
    public DbSet<MultiOrder> Orders => Set<MultiOrder>();

    public DbSet<MultiLine> Lines => Set<MultiLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MultiOrder>().HasKey(o => o.Id);
        modelBuilder.Entity<MultiOrder>().Property(o => o.Id).ValueGeneratedNever();
        modelBuilder.Entity<MultiLine>().HasKey(l => l.Id);
        modelBuilder.Entity<MultiLine>().Property(l => l.Id).ValueGeneratedNever();
    }
}

/// <summary>
/// A host whose pages put several grids in one document, over made-up data in SQLite.
/// <list type="bullet">
/// <item><c>/multi</c>: <c>orders</c> in the address as always, <c>tops</c> under the prefix <c>tops</c>, and
/// <c>late</c> (prefix <c>late</c>), which loads its rows when it is first seen.</item>
/// <item><c>/twins</c>: both without a prefix; <c>/twins-prefixed</c>: both under <c>a</c>; <c>/quiet</c>: both out
/// of the address.</item>
/// <item><c>/mixed</c>: <c>orders</c> (pages by number) with <c>feed</c> (keyset) under <c>feed</c>.</item>
/// <item><c>/fragment/{grid}</c> and <c>/shell/{grid}</c>: one grid, as the request says (<c>?defer=1</c> or
/// <c>?defer=0</c> states for that render whether it waits to be seen).</item>
/// <item><c>/customers/{customerId}/lines</c>: the lines of one customer, a grid that needs its parent from the
/// route and keeps its state under <c>lines</c>. A fragment, as a host serves the detail of a row.</item>
/// <item><c>/summary</c>: <c>customers</c>, whose rows open those lines in the element <c>#customer-lines</c> of the
/// page; <c>/summary-prefixed</c>: the same with the master under <c>c</c>; <c>/summary-missing</c>: the page forgot
/// the element. The last customer's detail is a URL that answers 404.</item>
/// <item><c>/inline</c>: <c>inline</c>, the same customers with the detail in a row underneath, as before.</item>
/// </list>
/// </summary>
public sealed partial class MultiGridHost : IAsyncDisposable
{
    public const int PageSize = 5;

    public static readonly string[] Customers = ["Ana", "Luis", "Eva", "Omar"];

    private readonly IHost _host;
    private readonly SqliteConnection _connection;

    private MultiGridHost(IHost host, SqliteConnection connection, List<string> log, Counters seen)
    {
        _host = host;
        _connection = connection;
        Log = log;
        Seen = seen;
        Client = host.GetTestClient();
    }

    public HttpClient Client { get; }

    /// <summary>Every error the host logged.</summary>
    public List<string> Log { get; }

    /// <summary>What the grids asked their sources for since the host started.</summary>
    public Counters Seen { get; }

    public sealed class Counters
    {
        /// <summary>Every command sent to the database: rows, counts, totals, value lists.</summary>
        public List<string> Sql { get; } = [];

        /// <summary>Calls to the label resolver of <c>late</c>'s status column.</summary>
        public int Labels;

        /// <summary>How many of the next <c>/netgrid/late/rows</c> requests answer 500.</summary>
        public int FailRows;
    }

    public static List<MultiOrder> SeedOrders() => Enumerable.Range(1, 23)
        .Select(static i => new MultiOrder
        {
            Id = i,
            Customer = Customers[i % Customers.Length],
            Status = i % 3 == 0 ? "closed" : "open",
            Total = ((i * 37) % 500) + 10              // all different: an order by total has no ties
        })
        .ToList();

    public static readonly MultiCustomer[] CustomerList =
    [
        new(1, "Ana", "Lima"),
        new(2, "Luis", "Quito"),
        new(3, "Eva", "Lima"),
        new(4, "Omar", "Cusco"),
        new(5, "Iris", "Quito")           // no lines: her detail URL does not exist
    ];

    public const string PanelId = "customer-lines";

    /// <summary>The customer whose row cannot be selected in the "customers" grid (it carries no data-id).</summary>
    public const int UnselectableCustomer = 4;

    private static string? DetailUrl(MultiCustomer customer) =>
        customer.Id == 5 ? "/customers/5/broken" : $"/customers/{customer.Id.ToString(CultureInfo.InvariantCulture)}/lines";

    private static GridOptionsBuilder<MultiCustomer> CustomerColumns(GridOptionsBuilder<MultiCustomer> grid) => grid
        .WithTitle("Customers")
        .WithExportFormats(GridExportFormats.Csv)
        .AddColumn("id", c => c.Id, c => c.Filterable(false))
        .AddColumn("name", c => c.Name)
        .AddColumn("city", c => c.City, c => c.FilterEditor(GridFilterEditor.ValueList));

    public static List<MultiLine> SeedLines() => Enumerable.Range(1, 40)
        .Select(static i => new MultiLine
        {
            Id = i,
            CustomerId = (i % 4) + 1,
            Product = "Item " + ((i % 6) + 1).ToString(CultureInfo.InvariantCulture),
            Quantity = (i % 5) + 1,
            Amount = ((i * 13) % 90) + 5
        })
        .ToList();

    private static void Orders(GridOptionsBuilder<MultiOrder> grid) => grid
        .WithDefaultPageSize(PageSize)
        .WithPageSizeChoices([PageSize, 10])
        .WithExportFormats(GridExportFormats.Csv)
        .AddColumn(o => o.Id, c => c.Filterable(false))
        .AddColumn(o => o.Customer, c => c.FilterEditor(GridFilterEditor.ValueList))
        .AddColumn(o => o.Status, c => c.FilterEditor(GridFilterEditor.ValueList))
        .AddColumn(o => o.Total);

    private static EFCoreGridDataSource<MultiOrder> OrderSource(GridOptions<MultiOrder> options) =>
        EFCoreGridDataSource<MultiOrder>.ForRequest(options, request =>
            request.Services.GetRequiredService<MultiDb>().Orders.AsNoTracking());

    /// <param name="culture">The language of the grids' own texts.</param>
    public static async Task<MultiGridHost> StartAsync(string culture = "en")
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var log = new List<string>();
        var seen = new Counters();

        var builder = new HostBuilder().ConfigureWebHost(webHost =>
        {
            webHost.UseTestServer();

            webHost.ConfigureServices(services =>
            {
                services.AddRouting();
                services.AddLogging(logging => logging.ClearProviders().AddProvider(new ErrorLog(log)));
                services.AddDbContext<MultiDb>(db => db.UseSqlite(connection).AddInterceptors(new SqlRecorder(seen)));

                services.AddNetOpenGrid(_ => { }, localization => localization.UseCulture(culture))
                    .AddGrid<MultiOrder>("orders", grid => Orders(grid.WithTitle("Orders")), (_, options) => OrderSource(options))
                    .AddGrid<MultiOrder>("tops", grid => Orders(grid.WithTitle("Top orders")), (_, options) => OrderSource(options))
                    // Waits to be seen. It has everything a first paint would otherwise ask the source for: rows, a
                    // count, totals and the labels of a filter.
                    .AddGrid<MultiOrder>("late", grid => grid
                        .WithTitle("Late")
                        .WithDeferredLoad()
                        .WithDefaultPageSize(PageSize)
                        .WithAggregateRows(GridAggregateRows.Footer)
                        .AddColumn(o => o.Id, c => c.Filterable(false))
                        .AddColumn(o => o.Customer)
                        .AddColumn(o => o.Status, c => c.FilterValueLabels((ctx, _) =>
                        {
                            Interlocked.Increment(ref seen.Labels);
                            return Task.FromResult<IReadOnlyDictionary<string, string>>(
                                new Dictionary<string, string> { ["open"] = "Abierto", ["closed"] = "Cerrado" });
                        }))
                        .AddColumn(o => o.Total, c => c.Aggregate(GridAggregate.Sum)),
                        (_, options) => OrderSource(options))
                    .AddGrid<MultiOrder>("feed", grid => grid
                        .WithTitle("Feed")
                        .WithDefaultPageSize(PageSize)
                        .WithKeysetPaging(k => k.Descending(o => o.Id))
                        .AddColumn(o => o.Id, c => c.Filterable(false))
                        .AddColumn(o => o.Customer)
                        .AddColumn(o => o.Total),
                        (_, options) => OrderSource(options))
                    .AddGrid<MultiCustomer>("customers", grid => CustomerColumns(grid)
                        .EnableRowSelection(c => c.Id.ToString(CultureInfo.InvariantCulture))
                        .RowSelectable(c => c.Id != UnselectableCustomer)
                        .WithRowDetail(DetailUrl, "#" + PanelId),
                        (_, options) => new InMemoryGridDataSource<MultiCustomer>(options, CustomerList))
                    .AddGrid<MultiCustomer>("inline", grid => CustomerColumns(grid).WithRowDetail(DetailUrl),
                        (_, options) => new InMemoryGridDataSource<MultiCustomer>(options, CustomerList))
                    .AddGrid<MultiLine>("lines", grid => grid
                        .WithTitle("Lines")
                        .WithMinHeight("")
                        .WithDefaultPageSize(3)
                        .WithPageSizeChoices([3, 10])
                        .WithContextParameters("customerId")
                        .WithUrlState(GridUrlState.Prefixed("lines"))
                        .WithKeysetPaging(k => k.Ascending(l => l.Id))
                        .WithAggregateRows(GridAggregateRows.Footer)
                        .AddColumn(l => l.Id, c => c.Filterable(false))
                        .AddColumn(l => l.Product, c => c.Aggregate(GridAggregate.Count))
                        .AddColumn(l => l.Quantity)
                        .AddColumn(l => l.Amount, c => c.Aggregate(GridAggregate.Sum)),
                        (_, options) => EFCoreGridDataSource<MultiLine>.ForRequest(options, request =>
                        {
                            var customer = int.Parse(request["customerId"], CultureInfo.InvariantCulture);
                            return request.Services.GetRequiredService<MultiDb>().Lines.AsNoTracking().Where(l => l.CustomerId == customer);
                        }));
            });

            webHost.Configure(app =>
            {
                app.Use(async (http, next) =>
                {
                    if (http.Request.Path == "/netgrid/late/rows" && seen.FailRows > 0)
                    {
                        seen.FailRows--;
                        http.Response.StatusCode = StatusCodes.Status500InternalServerError;
                        return;
                    }

                    await next();
                });
                app.UseRouting();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapNetOpenGrid();
                    endpoints.MapGroup("/customers/{customerId}").MapNetOpenGrid(o => o.Prefix = "/grids");

                    var prefixed = GridUrlState.Prefixed("a");

                    endpoints.MapGet("/multi", http => Page(http,
                        ("orders", null), ("tops", GridUrlState.Prefixed("tops")), ("late", GridUrlState.Prefixed("late"))));
                    endpoints.MapGet("/twins", http => Page(http, ("orders", null), ("tops", null)));
                    endpoints.MapGet("/double", http => Page(http, ("orders", null), ("orders", null)));
                    endpoints.MapGet("/twins-prefixed", http => Page(http, ("orders", prefixed), ("tops", prefixed)));
                    endpoints.MapGet("/quiet", http => Page(http, ("orders", GridUrlState.None), ("tops", GridUrlState.None)));
                    endpoints.MapGet("/mixed", http => Page(http, ("orders", null), ("feed", GridUrlState.Prefixed("feed"))));

                    endpoints.MapGet("/fragment/{grid}", (string grid, HttpContext http) => Page(http, (grid, null)));
                    endpoints.MapGet("/customers/{customerId}/lines", async http =>
                    {
                        var runtime = http.RequestServices.GetRequiredKeyedService<IGridRuntime>("lines");
                        http.Response.ContentType = "text/html; charset=utf-8";
                        await http.Response.WriteAsync(
                            await runtime.RenderFragmentAsync(http.Request.ToGridRequestValues(), http.RequestAborted),
                            http.RequestAborted);
                    });

                    const string panel = "<div id=\"" + PanelId + "\"></div>";
                    endpoints.MapGet("/summary", http => Page(http, panel, ("customers", null)));
                    endpoints.MapGet("/summary-prefixed", http => Page(http, panel, ("customers", GridUrlState.Prefixed("c"))));
                    endpoints.MapGet("/summary-missing", http => Page(http, ("customers", null)));
                    endpoints.MapGet("/inline", http => Page(http, ("inline", null)));

                    endpoints.MapGet("/shell/{grid}", async (string grid, HttpContext http) =>
                    {
                        var runtime = http.RequestServices.GetRequiredKeyedService<IGridRuntime>(grid);
                        var values = http.Request.ToGridRequestValues();
                        if (http.Request.Query["under"].FirstOrDefault() is { Length: > 0 } under)
                        {
                            values = values.WithUrlState(GridUrlState.Prefixed(under));
                        }

                        http.Response.ContentType = "text/html; charset=utf-8";
                        await http.Response.WriteAsync(await runtime.RenderShellAsync(values, http.RequestAborted), http.RequestAborted);
                    });
                });
            });
        });

        var host = await builder.StartAsync();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MultiDb>();
            await db.Database.EnsureCreatedAsync();
            db.Orders.AddRange(SeedOrders());
            db.Lines.AddRange(SeedLines());
            await db.SaveChangesAsync();
        }

        lock (seen.Sql)
        {
            seen.Sql.Clear();
        }

        return new MultiGridHost(host, connection, log, seen);
    }

    /// <summary>A page of the host: each grid as a fragment, one after another, with the state mode the page gives it.</summary>
    private static Task Page(HttpContext http, params (string Grid, GridUrlState? State)[] grids) => Page(http, string.Empty, grids);

    /// <summary>The same, with some markup of the host's own after the grids.</summary>
    private static async Task Page(HttpContext http, string extra, params (string Grid, GridUrlState? State)[] grids)
    {
        var html = new StringBuilder("<!doctype html><html><body>");
        var request = http.Request.ToGridRequestValues();

        foreach (var (grid, state) in grids)
        {
            var runtime = http.RequestServices.GetRequiredKeyedService<IGridRuntime>(grid);
            var values = state is null ? request : request.WithUrlState(state);
            if (http.Request.Query["defer"].FirstOrDefault() is { Length: > 0 } defer)
            {
                values = values.WithDeferredLoad(defer == "1");
            }

            html.Append(await runtime.RenderFragmentAsync(values, http.RequestAborted));
        }

        html.Append(extra).Append("</body></html>");
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync(html.ToString(), http.RequestAborted);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _host.StopAsync();
        _host.Dispose();
        await _connection.DisposeAsync();
    }

    /// <summary>The text of one column in the rows a grid has on the page, top to bottom.</summary>
    public static List<string> Column(string html, string gridId, string field)
    {
        var body = Regex.Match(html, $"<tbody id=\"{Regex.Escape(gridId)}-body\"[^>]*>(?<rows>.*?)</tbody>", RegexOptions.Singleline);
        Assert.True(body.Success, $"no rows of grid '{gridId}' in the page");
        return Regex.Matches(body.Groups["rows"].Value, $"<td data-field=\"{Regex.Escape(field)}\"[^>]*>(?<text>[^<]*)</td>")
            .Select(static m => System.Net.WebUtility.HtmlDecode(m.Groups["text"].Value))
            .ToList();
    }

    public static List<long> Ids(string html, string gridId) =>
        Column(html, gridId, "id").Select(static id => long.Parse(id, CultureInfo.InvariantCulture)).ToList();

    private sealed class SqlRecorder(Counters seen) : DbCommandInterceptor
    {
        private void Record(DbCommand command)
        {
            lock (seen.Sql)
            {
                seen.Sql.Add(command.CommandText);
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

    private sealed class ErrorLog(List<string> log) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                lock (log)
                {
                    log.Add(formatter(state, exception));
                }
            }
        }
    }
}
