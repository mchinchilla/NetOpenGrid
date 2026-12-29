using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Endpoints;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// 1.16: whether a request may select rows (<c>RowSelectionWhen</c>), for a grid whose bulk actions belong to some users.
/// The rows the client asks for later answer the same as the page; and the selection bar fits a phone and may go without its export.
/// </summary>
public class RowSelectionWhenTests
{
    private sealed record Item(int Id, string City, decimal Amount);

    private sealed class User
    {
        public bool IsAdmin { get; set; }
    }

    private static readonly string[] Signs = ["data-id=", "__select", "selected.length > 0", "data-bulk-action", "togglePageAll"];

    [Fact]
    public async Task Without_It_The_Grid_Is_The_One_That_Never_Had_Selection()
    {
        await using var services = Build();
        var user = await PageAsync(services, "gated", admin: false);
        var admin = await PageAsync(services, "gated", admin: true);

        Assert.All(Signs, s => Assert.Contains(s, admin, StringComparison.Ordinal));
        Assert.All(Signs, s => Assert.DoesNotContain(s, user, StringComparison.Ordinal));
        Assert.Equal(await PageAsync(services, "plain", admin: false), user.Replace("gated", "plain", StringComparison.Ordinal));
        Assert.Contains("/items/1", user, StringComparison.Ordinal); // the row actions keep their key
    }

    [Theory]
    [InlineData("")]
    [InlineData("city")]
    public async Task The_Rows_Asked_For_Later_Answer_The_Same(string group)
    {
        await using var services = Build();

        var admin = await RowsAsync(services, "gated", admin: true, group);
        var user = await RowsAsync(services, "gated", admin: false, group);

        Assert.NotEqual(admin, user);
        Assert.Equal(group.Length > 0, user.Contains("toggleGroup", StringComparison.Ordinal));
        Assert.DoesNotContain("data-id=", user, StringComparison.Ordinal);
        Assert.Equal(await RowsAsync(services, "plain", admin: false, group), user);
    }

    [Fact]
    public async Task An_Empty_Page_And_One_Not_Asked_For_Yet_Span_The_Same_Columns()
    {
        await using var services = Build();
        foreach (var values in new[] { new GridRequestValues([new("search", ["nothing like it"])]), GridRequestValues.Empty.WithDeferredLoad() })
        {
            var user = await PageAsync(services, "gated", admin: false, values);
            Assert.Equal(await PageAsync(services, "plain", admin: false, values), user.Replace("gated", "plain", StringComparison.Ordinal));
            Assert.Contains("data-bulk-action", await PageAsync(services, "gated", admin: true, values), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_Rows_Endpoint_Decides_With_The_Services_Of_Its_Request()
    {
        using var host = await new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(s => { s.AddRouting(); Register(s); })
            .Configure(app =>
            {
                app.Use((context, next) =>
                {
                    context.RequestServices.GetRequiredService<User>().IsAdmin = context.Request.Headers.ContainsKey("X-Admin");
                    return next(context);
                });
                app.UseRouting();
                app.UseEndpoints(e => e.MapNetOpenGrid());
            })).StartAsync();
        var user = host.GetTestClient();
        var admin = host.GetTestClient();
        admin.DefaultRequestHeaders.Add("X-Admin", "1");

        foreach (var url in new[] { "/netgrid/gated/rows", "/netgrid/gated" })
        {
            Assert.Contains("data-id", await admin.GetStringAsync(url), StringComparison.Ordinal);
            Assert.DoesNotContain("data-id", await user.GetStringAsync(url), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void It_Needs_Row_Selection()
    {
        Assert.Throws<GridConfigurationException>(() => new GridOptionsBuilder<Item>().WithId("x").AddColumn(i => i.City).RowSelectionWhen(_ => true).Build());
        Assert.Throws<GridConfigurationException>(() => new GridOptionsBuilder<Item>().WithId("x").AddColumn(i => i.City).WithSelectionExport(false).Build());
    }

    [Fact]
    public async Task The_Selection_Bar_Goes_Without_Its_Export_And_The_Toolbar_Keeps_Its_Own()
    {
        await using var services = Build();

        Assert.Contains("+ '/export'", await PageAsync(services, "gated", admin: true), StringComparison.Ordinal);
        var html = await PageAsync(services, "noexport", admin: true);
        Assert.DoesNotContain("+ '/export'", html, StringComparison.Ordinal);
        Assert.DoesNotContain("+ '/export'", await PageAsync(services, "noexport", admin: true, GridRequestValues.Empty.WithoutExport()), StringComparison.Ordinal);
        Assert.Contains("clearSelection()", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Export", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task On_A_Phone_The_Selection_Bar_Takes_The_Width_And_Wraps()
    {
        await using var services = Build();
        var html = await PageAsync(services, "gated", admin: true);

        var bar = html[html.IndexOf("selected.length > 0", StringComparison.Ordinal)..];
        bar = bar[..bar.IndexOf('>', 30)];
        foreach (var name in new[] { "left-1/2", "-translate-x-1/2", "max-sm:inset-x-4", "max-sm:translate-x-0", "max-sm:flex-wrap", "max-sm:justify-center" })
        {
            Assert.Contains(name, bar, StringComparison.Ordinal);
        }
    }

    private static async Task<string> PageAsync(ServiceProvider services, string grid, bool admin, GridRequestValues? values = null)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<User>().IsAdmin = admin;
        return await scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>(grid)
            .RenderFragmentAsync((values ?? GridRequestValues.Empty).WithServices(scope.ServiceProvider));
    }

    private static async Task<string> RowsAsync(ServiceProvider services, string grid, bool admin, string group)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<User>().IsAdmin = admin;
        var values = new GridRequestValues([new("groupby", [group])]).WithServices(scope.ServiceProvider);
        return (await scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>(grid).RenderRowsAsync(values)).Html;
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        Register(services);
        return services.BuildServiceProvider();
    }

    private static void Register(IServiceCollection services)
    {
        services.AddScoped<User>();
        services.AddNetOpenGrid()
            .AddGrid<Item>("plain", g => Define(g), Source)
            .AddGrid<Item>("gated", g => Selecting(g).RowSelectionWhen(static c => c.Services.GetRequiredService<User>().IsAdmin), Source)
            .AddGrid<Item>("noexport", g => Selecting(g).WithSelectionExport(false), Source);
    }

    private static GridOptionsBuilder<Item> Define(GridOptionsBuilder<Item> g) => g
        .WithTitle("Items")
        .WithRowKey(i => i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .WithRowActions(a => a.Link("Edit", i => $"/items/{i.Id}"))
        .AddColumn(i => i.City)
        .AddColumn(i => i.Amount, c => c.Aggregate(NetOpenGrid.Domain.Columns.GridAggregate.Sum));

    private static GridOptionsBuilder<Item> Selecting(GridOptionsBuilder<Item> g) => Define(g)
        .EnableRowSelection(i => i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .RowSelectable(i => i.Id < 9)
        .AddBulkAction("review", a => a.Label("Review"));

    private static InMemoryGridDataSource<Item> Source(IServiceProvider _, NetOpenGrid.Application.Options.GridOptions<Item> options) =>
        new(options, [new(1, "Lima", 10), new(2, "Lima", 5), new(3, "Quito", 1)]);
}
