using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// 1.14: a page can render a grid without its export (<c>GridRequestValues.WithoutExport</c>), for a user who may read
/// but not download. It takes away every way the grid offers it; serving <c>…/export</c> or not stays with the host.
/// </summary>
public class WithoutExportTests
{
    private sealed record Item(int Id, string Name);

    [Theory]
    [InlineData(GridExportFormats.All)]
    [InlineData(GridExportFormats.Csv)]
    [InlineData(GridExportFormats.Xlsx)]
    public async Task The_Render_Offers_No_Export_And_The_Next_One_Does(GridExportFormats formats)
    {
        await using var services = Build(formats);
        await using var scope = services.CreateAsyncScope();
        var grid = scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>("items");

        var usual = await grid.RenderFragmentAsync(GridRequestValues.Empty);
        Assert.Contains("aria-label=\"Export", usual, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("+ '/export'", usual, StringComparison.Ordinal);
        Assert.Contains("data-export-check", usual, StringComparison.Ordinal);
        Assert.Contains("exportError", usual, StringComparison.Ordinal);

        var without = await grid.RenderFragmentAsync(GridRequestValues.Empty.WithoutExport());
        // The client's texts still name it; nothing on the page uses them.
        foreach (var way in new[] { "exportAs(", "exportMenu", "exportFromMenu(", "exportError", "data-export-check", "aria-label=\"Export", "+ '/export'" })
        {
            Assert.DoesNotContain(way, without, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("clearSelection()", without, StringComparison.Ordinal); // the rest of the selection bar stays

        Assert.Equal(usual, await grid.RenderFragmentAsync(GridRequestValues.Empty));
    }

    [Fact]
    public void Every_Other_With_Keeps_It()
    {
        Assert.False(GridRequestValues.Empty.ExportHidden);
        var values = GridRequestValues.Empty.WithoutExport().WithRoutePrefix("/x").WithContext("tenant", "acme").AsDetail();
        Assert.True(values.ExportHidden);
        Assert.False(values.WithoutExport(false).ExportHidden);
    }

    private static ServiceProvider Build(GridExportFormats formats)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNetOpenGrid().AddGrid<Item>("items", g => g
            .EnableRowSelection(i => i.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .WithExportFormats(formats)
            .WithExportGuard(_ => null)
            .AddColumn("name", i => i.Name),
            (_, options) => new InMemoryGridDataSource<Item>(options, _ => ValueTask.FromResult<IReadOnlyList<Item>>([new(1, "One"), new(2, "Two")])));
        return services.BuildServiceProvider();
    }
}
