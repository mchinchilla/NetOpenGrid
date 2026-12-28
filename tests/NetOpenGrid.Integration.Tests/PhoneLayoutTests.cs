using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Endpoints;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>On a phone the grid must not be wider than the screen, nor offer what a finger cannot do.</summary>
public class PhoneLayoutTests
{
    private sealed record Item(int Id, string City);

    [Fact]
    public async Task The_Search_Box_Takes_The_Whole_Width_Below_Sm()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/items");

        Assert.Contains("<div class=\"relative w-full sm:ml-auto sm:w-64\">", html);
    }

    [Fact]
    public async Task The_Pager_Wraps_Instead_Of_Widening_The_Page()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/items");

        Assert.Contains("<div class=\"flex flex-wrap items-center justify-between gap-x-4 gap-y-2 text-sm\"", html);
        Assert.Contains("<div class=\"flex flex-wrap items-center gap-2\"><select x-model.number=\"pageSize\"", html);
    }

    [Fact]
    public async Task The_Empty_Group_Drop_Zone_Is_Hidden_Below_Md()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/items");

        // Headers are not draggable with a finger; the "Group by" select stays, and so do the chips once grouped.
        Assert.Contains("groupBy.length ? '' : 'max-md:hidden'", html);
    }

    [Theory]
    [InlineData("actions")]
    [InlineData("actions-pinned")]
    public async Task The_Actions_Column_Can_Be_Hidden_Below_A_Breakpoint(string grid)
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync($"/netgrid/{grid}");

        var cells = html.Split("data-actions").Skip(1).Select(static s => s[..s.IndexOf('>', StringComparison.Ordinal)]).ToList();
        Assert.Equal(3, cells.Count); // the header and two rows
        Assert.All(cells, static c => Assert.Contains("class=\"hidden md:table-cell ", c));
    }

    [Fact]
    public async Task Without_HideBelow_The_Actions_Column_Does_Not_Change()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/items");

        Assert.Contains("<td data-actions class=\"whitespace-nowrap px-4", html);
    }

    private static async Task<IHost> BuildHostAsync()
    {
        return await new HostBuilder()
            .ConfigureWebHost(web => web
                .UseTestServer()
                .ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddNetOpenGrid()
                        .AddGrid<Item>("items", g => g.AddColumn(x => x.City).WithRowActions(a => a.Link("Edit", x => $"/items/{x.Id}")), (_, o) => new InMemoryGridDataSource<Item>(o, [new(1, "Berlin"), new(2, "Lima")]))
                        .AddGrid<Item>("actions", g => g.AddColumn(x => x.City)
                            .WithRowActions(a => a.HideBelow(ResponsiveBreakpoint.Md).Link("Edit", x => $"/items/{x.Id}")), (_, o) => new InMemoryGridDataSource<Item>(o, [new(1, "Berlin"), new(2, "Lima")]))
                        .AddGrid<Item>("actions-pinned", g => g.AddColumn(x => x.City)
                            .WithRowActions(a => a.Pinned().HideBelow(ResponsiveBreakpoint.Md).Link("Edit", x => $"/items/{x.Id}")), (_, o) => new InMemoryGridDataSource<Item>(o, [new(1, "Berlin"), new(2, "Lima")]));
                })
                .Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(e => e.MapNetOpenGrid());
                }))
            .StartAsync();
    }
}
