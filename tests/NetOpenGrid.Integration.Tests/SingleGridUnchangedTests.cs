using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// A grid that uses none of the 1.8.0 options renders, answers and behaves as it did in 1.7.1: the same HTML, state
/// block, headers and JSON, the same requests, address bar and events. Each case compares against a reference file
/// captured from 1.7.1 (see <see cref="Golden"/>). The one admitted difference is <c>urlPrefix: null</c> in the
/// detail of <c>netgrid:state</c>.
/// </summary>
public partial class SingleGridUnchangedTests : IAsyncLifetime
{
    private LabelsHost _host = null!;

    public async Task InitializeAsync() => _host = await LabelsHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Theory]
    [InlineData("fragment-calls", "/page/calls")]
    [InlineData("fragment-calls-deep-link", "/page/calls?sort=site:asc&filter=site:equals:La%20Ceiba&q=ceiba")]
    [InlineData("fragment-tickets", "/page/tickets")]
    [InlineData("fragment-tickets-grouped", "/page/tickets?groupby=status&hide=id")]
    [InlineData("shell-tickets", "/netgrid/tickets")]
    [InlineData("shell-tickets-embedded", "/netgrid/tickets?embed=1&page=2")]
    public async Task Page_Html(string name, string url)
    {
        Golden.Check(name, Normalize(await _host.Client.GetStringAsync(url)));
    }

    [Theory]
    [InlineData("rows-tickets", "/netgrid/tickets/rows?page=2&pageSize=10&sort=status:desc")]
    [InlineData("rows-tickets-grouped", "/netgrid/tickets/rows?groupby=status&expand=open")]
    [InlineData("rows-calls-keyset", "/netgrid/calls/rows?pageSize=10&sort=site:asc")]
    [InlineData("values-calls-site", "/netgrid/calls/values?field=site")]
    [InlineData("values-tickets-status", "/netgrid/tickets/values?field=status")]
    public async Task Data_Response(string name, string url)
    {
        using var response = await _host.Client.GetAsync(url);
        var text = new StringBuilder();
        text.Append((int)response.StatusCode).Append('\n');
        foreach (var header in response.Headers.Concat(response.Content.Headers).OrderBy(static h => h.Key, StringComparer.Ordinal))
        {
            text.Append(header.Key).Append(": ").Append(string.Join(",", header.Value)).Append('\n');
        }

        text.Append('\n').Append(await response.Content.ReadAsStringAsync());
        Golden.Check(name, Normalize(text.ToString()));
    }

    /// <summary>Totals and group subtotals, in memory: the aggregate cells as 1.7.1 wrote them.</summary>
    [Fact]
    public async Task Aggregate_Rows()
    {
        var usd = CultureInfo.GetCultureInfo("en-US");
        var services = new ServiceCollection();
        services.AddNetOpenGrid().AddGrid<Sale>(
            "sales",
            options => options
                .WithAggregateRows(GridAggregateRows.All)
                .AddColumn("region", s => s.Region)
                .AddColumn("amount", s => s.Amount, c => c.Format(v => v.ToString("C2", usd)).Aggregate(GridAggregate.Sum | GridAggregate.Avg))
                .AddColumn("units", s => s.Units, c => c.Aggregate(GridAggregate.Sum | GridAggregate.Min | GridAggregate.Max)),
            (_, options) => new InMemoryGridDataSource<Sale>(options, Enumerable.Range(1, 23)
                .Select(static i => new Sale(i % 3 == 0 ? "North" : "South", i * 10.5m, i))
                .ToArray()));
        await using var provider = services.BuildServiceProvider();
        var runtime = provider.GetRequiredKeyedService<IGridRuntime>("sales");

        var flat = await runtime.RenderRowsAsync(Values(("pageSize", "5")));
        var grouped = await runtime.RenderRowsAsync(Values(("groupby", "region"), ("expand", "North")));
        var fragment = await runtime.RenderFragmentAsync(GridRequestValues.Empty);

        Golden.Check("aggregates", Normalize(flat.Html + "\n\n" + grouped.Html + "\n\n" + fragment));
    }

    /// <summary>What a user does on a keyset grid, and everything the grid did in answer.</summary>
    [Fact]
    public async Task Client_Session_Keyset()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls?tab=open", "calls");
        grid.Run("await grid.sortBy('site');");
        grid.Run("grid.openFilter('site');");
        grid.Run("grid.listItems.site.find((i) => i.value === 'La Ceiba').checked = true; await grid.applyFilter();");
        grid.Run("grid.q = 'ceiba'; await grid.onSearch();");
        grid.Run("await grid.go(1);");
        grid.Run("grid.pageSize = 20; await grid.onPageSize();");
        grid.Run("await grid.clearFilter('site');");
        grid.Run("grid.viewName = 'mine'; grid.saveCurrentView();");
        grid.Run("grid.exportAs('xlsx');");
        grid.RunTimers();

        Golden.Check("client-calls", Session(grid));
    }

    /// <summary>The same on a grid paged by number, with grouping and a selection.</summary>
    [Fact]
    public async Task Client_Session_Paged()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/tickets?embed=1&page=2", "tickets");
        grid.Run("await grid.go(1);");
        grid.Run("await grid.sortBy('status', { shiftKey: false });");
        grid.Run("await grid.addGroupBy('status');");
        grid.Run("await grid.toggleGroup('open');");
        grid.Run("await grid.removeGroupBy('status');");
        grid.Run("grid.openFilter('status');");
        grid.Run("grid.editingOp = 'contains'; grid.editingValue = 'op'; await grid.applyFilter();");
        grid.Run("grid.exportCsv();");
        grid.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'tickets' } }));");
        grid.RunTimers();

        Golden.Check("client-tickets", Session(grid));
    }

    private static string Session(ClientGrid grid)
    {
        var session = grid.Run(
            "return { requests: __requests, address: window.location.search, exportedTo: window.location.href, " +
            "events: __events.map((e) => ({ type: e.type, detail: e.detail })), stored: __store, errors: __errors };");
        return JsonSerializer.Serialize(session, new JsonSerializerOptions { WriteIndented = true });
    }

    private static GridRequestValues Values(params (string Key, string Value)[] pairs) =>
        new(pairs.Select(static p => new KeyValuePair<string, IReadOnlyList<string>>(p.Key, [p.Value])));

    /// <summary>The asset versions are hashes of files this release changes; nothing else is normalized.</summary>
    private static string Normalize(string text) => AssetVersion().Replace(text, "?v=X");

    [GeneratedRegex(@"\?v=[0-9A-Za-z_-]+")]
    private static partial Regex AssetVersion();

    private sealed record Sale(string Region, decimal Amount, int Units);
}
