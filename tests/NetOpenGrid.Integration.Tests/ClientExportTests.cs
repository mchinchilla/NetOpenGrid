using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// 1.12, on the client: the export asks first (<c>check=1</c>). Refused, the grid says why, in its own notice, and
/// stays where it is; served, the browser goes to the export as before (a streamed download, never a blob in memory).
/// </summary>
public class ClientExportTests : IAsyncLifetime
{
    private IHost _host = null!;

    public async Task InitializeAsync() => _host = await ExportGuardTests.BuildHostAsync();

    public Task DisposeAsync()
    {
        _host.Dispose();
        return Task.CompletedTask;
    }

    private static string Href(ClientGrid grid) => grid.Run("return window.location.href;").GetString()!;

    [Fact]
    public async Task A_Refused_Export_Shows_The_Reason_And_Does_Not_Leave_The_Page()
    {
        using var grid = await ClientGrid.OpenAsync(_host.GetTestClient(), "/netgrid/guarded", "guarded");

        grid.Run("await grid.exportAs('xlsx');");

        Assert.Equal(ExportGuardTests.Message, grid.Run("return grid.exportError;").GetString());
        Assert.Equal("", Href(grid));
        Assert.Contains(grid.Requests(), r => r.Contains("/export?", StringComparison.Ordinal) && r.Contains("check=1", StringComparison.Ordinal));
        Assert.Empty(grid.ConsoleErrors());
    }

    [Fact]
    public async Task A_Served_Export_Navigates_To_The_File_And_Clears_The_Notice()
    {
        using var grid = await ClientGrid.OpenAsync(_host.GetTestClient(), "/netgrid/guarded?filter=at:between:2026-12-01..2026-12-03", "guarded");
        grid.Run("grid.exportError = 'old';");

        grid.Run("await grid.exportAs('xlsx');");

        var href = Href(grid);
        Assert.Contains("/netgrid/guarded/export?", href, StringComparison.Ordinal);
        Assert.Contains("format=xlsx", href, StringComparison.Ordinal);
        Assert.DoesNotContain("check=1", href, StringComparison.Ordinal);
        Assert.Equal("", grid.Run("return grid.exportError;").GetString());
    }

    [Fact]
    public async Task The_Shell_Has_A_Notice_For_The_Reason()
    {
        var html = await _host.GetTestClient().GetStringAsync("/netgrid/guarded");

        Assert.Contains("x-text=\"exportError\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Grid_Without_A_Guard_Exports_As_Before()
    {
        using var grid = await ClientGrid.OpenAsync(_host.GetTestClient(), "/netgrid/capped", "capped");

        grid.Run("await grid.exportAs('csv');");

        Assert.Contains("/netgrid/capped/export?", Href(grid), StringComparison.Ordinal);
        Assert.DoesNotContain(grid.Requests(), r => r.Contains("check=1", StringComparison.Ordinal));
        var html = await _host.GetTestClient().GetStringAsync("/netgrid/capped");
        Assert.DoesNotContain("exportError", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-export-check", html, StringComparison.Ordinal);
    }
}
