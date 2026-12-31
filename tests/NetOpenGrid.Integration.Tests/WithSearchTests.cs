using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Json;
using NetOpenGrid.Domain;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>1.17: <c>WithSearch(false)</c>, for a grid with nothing to look for by text: no search box, and a search in the address is not applied.</summary>
public class WithSearchTests
{
    private sealed record Item(int Id, string City);

    private const string Box = "<input type=\"search\" x-model=\"q\"";

    [Fact]
    public async Task Without_Search_The_Toolbar_Has_No_Box_And_Keeps_The_Rest()
    {
        await using var services = Build();

        var with = await PageAsync(services, "search");
        var without = await PageAsync(services, "nosearch");

        Assert.Contains(Box, with, StringComparison.Ordinal);
        Assert.DoesNotContain(Box, without, StringComparison.Ordinal);
        Assert.DoesNotContain("onSearch()", without, StringComparison.Ordinal);
        Assert.Contains("exportMenu", without, StringComparison.Ordinal);
        Assert.Contains("<div class=\"flex-1\"></div>", without, StringComparison.Ordinal); // the tools stay at the end
        Assert.DoesNotContain("<div class=\"flex-1\"></div>", with, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_Search_A_Search_In_The_Address_Hides_No_Row()
    {
        await using var services = Build();

        var with = await RowsAsync(services, "search");
        var without = await RowsAsync(services, "nosearch");

        Assert.DoesNotContain("Quito", with, StringComparison.Ordinal);
        Assert.Contains("Lima", without, StringComparison.Ordinal);
        Assert.Contains("Quito", without, StringComparison.Ordinal);
    }

    [Fact]
    public void The_Json_Grid_Has_It_Too()
    {
        static JsonGridOptionsBuilder Define() => new JsonGridOptionsBuilder().WithId("x").AddColumn("city");

        Assert.True(Define().Build().EnableSearch);
        Assert.False(Define().WithSearch(false).Build().EnableSearch);
    }

    private static async Task<string> PageAsync(ServiceProvider services, string grid)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>(grid)
            .RenderFragmentAsync(GridRequestValues.Empty.WithServices(scope.ServiceProvider));
    }

    private static async Task<string> RowsAsync(ServiceProvider services, string grid)
    {
        await using var scope = services.CreateAsyncScope();
        var values = new GridRequestValues([new("q", ["lima"])]).WithServices(scope.ServiceProvider);
        return (await scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>(grid).RenderRowsAsync(values)).Html;
    }

    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNetOpenGrid()
            .AddGrid<Item>("search", g => Define(g), Source)
            .AddGrid<Item>("nosearch", g => Define(g).WithSearch(false), Source);
        return services.BuildServiceProvider();
    }

    private static GridOptionsBuilder<Item> Define(GridOptionsBuilder<Item> g) => g.WithTitle("Items").AddColumn(i => i.City);

    private static InMemoryGridDataSource<Item> Source(IServiceProvider _, NetOpenGrid.Application.Options.GridOptions<Item> options) =>
        new(options, [new(1, "Lima"), new(2, "Quito")]);
}
