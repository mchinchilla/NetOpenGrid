using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Endpoints;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

public class AggregateRenderingTests
{
    private sealed record Sale(int Id, string Region, decimal Amount, int Units);

    private static readonly Sale[] Sales =
    [
        new(1, "North", 100m, 3),
        new(2, "North", 50m, 1),
        new(3, "South", 200m, 5),
        new(4, "South", 10m, 2),
        new(5, "West", 40m, 4)
    ];

    [Fact]
    public async Task Rows_Render_Header_And_Footer_Totals_Over_All_Pages()
    {
        using var host = await BuildHostAsync();
        var response = await host.GetTestClient().GetAsync("/netgrid/sales/rows?pageSize=2&sort=id");
        var html = await response.Content.ReadAsStringAsync();

        var rows = Rows(html);
        Assert.Contains("agg-total-header", rows[0]);
        Assert.Contains("agg-total-footer", rows[^1]);
        Assert.Equal(4, rows.Length);                                          // header + 2 data rows + footer

        Assert.Contains("$400.00", rows[^1]);                                   // Sum over the 5 rows, not the page
        Assert.Contains("$80.00", rows[^1]);                                    // Avg
        Assert.Contains(">15<", rows[^1]);                                      // Units sum
        Assert.Contains(">Total<", rows[^1]);
        Assert.Equal("5", response.Headers.GetValues("X-Grid-Total").Single()); // meta counts data rows only
    }

    [Fact]
    public async Task Totals_Follow_The_Filter()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/sales/rows?filter=region:equals:South");

        Assert.Contains("$210.00", Rows(html)[^1]);
    }

    [Fact]
    public async Task No_Totals_When_Nothing_Matches()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/sales/rows?filter=region:equals:Nowhere");

        Assert.DoesNotContain("agg-row", html);
    }

    [Fact]
    public async Task Group_Header_Carries_Subtotals_Inline_And_Expanded_Group_Gets_A_Footer()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync(
            "/netgrid/sales/rows?groupby=region&expand=" + Uri.EscapeDataString("region=South"));

        var rows = Rows(html);
        var southHeader = rows.Single(r => r.Contains("data-group-path=\"region=South\""));
        Assert.Contains("toggleGroup(", southHeader);                           // label and values share the row
        Assert.Contains("$210.00", southHeader);

        var northHeader = rows.Single(r => r.Contains("data-group-path=\"region=North\""));
        Assert.Contains("$150.00", northHeader);                                // collapsed groups show them too
        Assert.DoesNotContain(rows, r => r.Contains("data-group-footer=\"region=North\""));

        var southFooter = rows.Single(r => r.Contains("data-group-footer=\"region=South\""));
        Assert.Contains("Subtotal South", southFooter);
        Assert.Contains("$210.00", southFooter);

        Assert.Contains("$400.00", rows[^1]);                                   // grand total still at the bottom
    }

    [Fact]
    public async Task Aggregate_Cells_Line_Up_With_Their_Columns()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/sales/rows?cols=region,units,id,amount");
        var footer = Rows(html)[^1];

        // Leading non-aggregated column (region) becomes the label cell; then one cell per column.
        Assert.Matches("<td colspan=\"1\"[^>]*>.*Total.*</td><td data-field=\"units\".*<td data-field=\"id\".*<td data-field=\"amount\"", footer);
    }

    [Fact]
    public async Task Shell_First_Render_Includes_The_Totals()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/sales");

        Assert.Contains("agg-total-footer", html);
        Assert.Contains("$400.00", html);
    }

    [Fact]
    public async Task Rows_Without_Aggregate_Rows_Configured_Render_None()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/plain/rows?groupby=region");

        Assert.DoesNotContain("agg-row", html);
        Assert.DoesNotContain("data-agg", html);
    }

    // ---- Count ------------------------------------------------------------------------------

    [Fact]
    public async Task Footer_Shows_The_Count_With_Its_Label()
    {
        using var host = await BuildHostAsync();
        var footer = Rows(await host.GetTestClient().GetStringAsync("/netgrid/counted/rows?pageSize=2"))[^1];

        var region = Cell(footer, "region");
        Assert.Matches("data-agg=\"count\"><span[^>]*>Count</span><span[^>]*>1,234</span>", region);

        // After the other functions of the column, never before.
        var amount = Cell(footer, "amount");
        Assert.True(amount.IndexOf("data-agg=\"sum\"", StringComparison.Ordinal) < amount.IndexOf("data-agg=\"count\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Count_Does_Not_Use_The_Column_Format()
    {
        using var host = await BuildHostAsync();
        var amount = Cell(Rows(await host.GetTestClient().GetStringAsync("/netgrid/counted/rows?pageSize=2"))[^1], "amount");

        Assert.Contains("$", Aggregate(amount, "sum"));         // the money format of the column
        Assert.Equal("1,234", Aggregate(amount, "count"));      // a number of rows: no currency, no decimals
    }

    [Fact]
    public async Task AggregateFormat_Receives_Count()
    {
        using var host = await BuildHostAsync();
        var units = Cell(Rows(await host.GetTestClient().GetStringAsync("/netgrid/counted/rows?pageSize=2"))[^1], "units");

        Assert.Equal("Count:1234", Aggregate(units, "count"));
    }

    [Fact]
    public async Task Count_Follows_The_Filter_And_The_Group()
    {
        using var host = await BuildHostAsync();
        var client = host.GetTestClient();

        var filtered = Rows(await client.GetStringAsync("/netgrid/counted/rows?pageSize=2&filter=region:equals:South"))[^1];
        Assert.Equal("617", Aggregate(Cell(filtered, "region"), "count"));

        var grouped = Rows(await client.GetStringAsync("/netgrid/counted/rows?groupby=region"));
        var north = grouped.Single(r => r.Contains("data-group-path=\"region=North\""));
        Assert.Equal("617", Aggregate(north, "count", "amount"));
    }

    [Fact]
    public async Task Count_Uses_The_Thousands_Separator_Of_The_Grids_Language()
    {
        using var host = await BuildHostAsync(locale => locale.UseCulture("es"));
        var footer = Rows(await host.GetTestClient().GetStringAsync("/netgrid/counted/rows?pageSize=2"))[^1];

        Assert.Matches("<span[^>]*>Conteo</span><span[^>]*>1\\.234</span>", Cell(footer, "region"));
    }

    [Fact]
    public async Task No_Totals_When_Nothing_Matches_A_Counted_Grid()
    {
        using var host = await BuildHostAsync();
        var html = await host.GetTestClient().GetStringAsync("/netgrid/counted/rows?filter=region:equals:Nowhere");

        Assert.DoesNotContain("agg-row", html);
    }

    private static string Cell(string row, string field) =>
        Regex.Match(row, $"<td data-field=\"{field}\".*?</td>", RegexOptions.Singleline).Value;

    /// <summary>The value an aggregate cell shows for a function (of a column, in a group header row).</summary>
    private static string Aggregate(string html, string function, string? field = null)
    {
        if (field is not null)
        {
            html = Regex.Match(html, $"data-field=\"{field}\".*?(?=data-field=|$)", RegexOptions.Singleline).Value;
        }

        return Regex.Match(html, $"data-agg=\"{function}\"><span[^>]*>[^<]*</span><span[^>]*>(?<v>[^<]*)</span>").Groups["v"].Value;
    }

    private static string[] Rows(string html) =>
        Regex.Matches(html, "<tr.*?</tr>", RegexOptions.Singleline).Select(m => m.Value).ToArray();

    /// <summary>1234 rows, half of them (617) in each region.</summary>
    private static readonly Sale[] Many = Enumerable.Range(1, 1234)
        .Select(static i => new Sale(i, i % 2 == 0 ? "North" : "South", i, 1))
        .ToArray();

    private static async Task<IHost> BuildHostAsync(Action<NetOpenGrid.Infrastructure.Runtime.NetOpenGridLocalizationOptions>? localize = null)
    {
        var builder = new HostBuilder()
            .ConfigureWebHost(webHost =>
            {
                webHost.UseTestServer();

                webHost.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddNetOpenGrid(_ => { }, localize ?? (_ => { }))
                        .AddGrid<Sale>("sales", options => Configure(options).WithAggregateRows(GridAggregateRows.All),
                            (_, opts) => new InMemoryGridDataSource<Sale>(opts, Sales))
                        .AddGrid<Sale>("plain", options => Configure(options).WithAggregateRows(GridAggregateRows.None),
                            (_, opts) => new InMemoryGridDataSource<Sale>(opts, Sales))
                        .AddGrid<Sale>("counted", options => options
                                .WithAggregateRows(GridAggregateRows.All)
                                .AddColumn("id", s => s.Id)
                                .AddColumn("region", s => s.Region, c => c.Aggregate(GridAggregate.Count))
                                .AddColumn("amount", s => s.Amount, c => c
                                    .Aggregate(GridAggregate.Sum | GridAggregate.Count)
                                    .Format(v => v.ToString("C2", CultureInfo.GetCultureInfo("en-US"))))
                                .AddColumn("units", s => s.Units, c => c
                                    .Aggregate(GridAggregate.Count)
                                    .AggregateFormat((function, value) => $"{function}:{value}")),
                            (_, opts) => new InMemoryGridDataSource<Sale>(opts, Many));
                });

                webHost.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapNetOpenGrid());
                });
            });

        return await builder.StartAsync();
    }

    private static GridOptionsBuilder<Sale> Configure(GridOptionsBuilder<Sale> options) => options
        .AddColumn("id", s => s.Id)
        .AddColumn("region", s => s.Region)
        .AddColumn("amount", s => s.Amount, c => c
            .Aggregate(GridAggregate.Sum | GridAggregate.Avg)
            .Format(v => v.ToString("C2", CultureInfo.GetCultureInfo("en-US"))))
        .AddColumn("units", s => s.Units, c => c.Aggregate(GridAggregate.Sum));
}
