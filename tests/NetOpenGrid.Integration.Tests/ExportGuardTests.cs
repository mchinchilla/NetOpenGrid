using System.IO.Compression;
using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Infrastructure;
using NetOpenGrid.Infrastructure.Endpoints;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// 1.12: a grid can refuse an export it should not serve (<c>WithExportGuard</c>): say, a listing that only exports
/// a bounded period. The guard sees the parsed query (invalid filters already left out) and answers a message or
/// null. The export endpoint also answers a preflight (<c>check=1</c>): 204, or the 422 the export would give, so the
/// client can say why without leaving the page. And an xlsx date has no zone: with <c>WithTimeZone</c> it is written
/// in that zone.
/// </summary>
public class ExportGuardTests
{
    private sealed record Item(int Id, DateTime At);

    // 05:00 UTC on 1 Dec is 23:00 on 30 Nov at UTC-06.
    private static readonly Item[] Items = [.. Enumerable.Range(1, 6).Select(i => new Item(i, new DateTime(2026, 12, i, 5, 0, 0, DateTimeKind.Utc)))];

    private static readonly TimeZoneInfo Minus6 = TimeZoneInfo.CreateCustomTimeZone("m6", TimeSpan.FromHours(-6), "m6", "m6");

    internal const string Message = "Filter by a period first.";

    /// <summary>Exports only with a closed range on <c>at</c>.</summary>
    internal static string? NeedsRange(GridQuery query) =>
        query.Filters.Any(f => f.Field == "at" && f.Operator == FilterOperator.Between
            && FilterRange.TrySplit(f.Value, out var from, out var to) && from is not null && to is not null)
            ? null
            : Message;

    [Theory]
    [InlineData("csv")]
    [InlineData("xlsx")]
    public async Task A_Guarded_Export_Without_What_It_Needs_Is_Refused_With_The_Message(string format)
    {
        using var host = await BuildHostAsync();
        var client = host.GetTestClient();

        var refused = await client.GetAsync($"/netgrid/guarded/export?format={format}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(Message, await refused.Content.ReadAsStringAsync());

        var open = await client.GetAsync($"/netgrid/guarded/export?format={format}&filter=at:between:2026-12-01..");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, open.StatusCode);

        var allowed = await client.GetAsync($"/netgrid/guarded/export?format={format}&filter=at:between:2026-12-01..2026-12-03");
        allowed.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task An_Invalid_Filter_Does_Not_Satisfy_The_Guard()
    {
        using var host = await BuildHostAsync();

        var refused = await host.GetTestClient().GetAsync("/netgrid/guarded/export?filter=at:between:nope..never");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
    }

    [Fact]
    public async Task The_Guard_Runs_Before_The_Source_Is_Read()
    {
        var reads = 0;
        using var host = await BuildHostAsync(onRead: () => Interlocked.Increment(ref reads));

        await host.GetTestClient().GetAsync("/netgrid/guarded/export");

        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task The_Runtime_Refuses_Too()
    {
        using var host = await BuildHostAsync();
        using var scope = host.Services.CreateScope();
        var runtime = scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>("guarded");

        var export = await runtime.CreateExportAsync(GridRequestValues.Empty, Application.Options.GridExportFormats.Csv);

        Assert.Equal(Message, export.Refusal);
#pragma warning disable CS0618 // the buffered export must refuse too
        await Assert.ThrowsAsync<Domain.GridException>(async () => await runtime.RenderExportAsync(GridRequestValues.Empty));
#pragma warning restore CS0618
    }

    [Fact]
    public async Task The_Preflight_Says_Whether_The_Export_Would_Be_Served()
    {
        using var host = await BuildHostAsync();
        var client = host.GetTestClient();

        var refused = await client.GetAsync("/netgrid/guarded/export?check=1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(Message, await refused.Content.ReadAsStringAsync());

        var capped = await client.GetAsync("/netgrid/capped/export?check=1");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, capped.StatusCode);
        Assert.Contains("limit of 2", await capped.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var allowed = await client.GetAsync("/netgrid/guarded/export?check=1&format=xlsx&filter=at:between:2026-12-01..2026-12-03");
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Empty(await allowed.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task Without_A_Guard_Nothing_Changes()
    {
        using var host = await BuildHostAsync();

        var csv = await host.GetTestClient().GetStringAsync("/netgrid/plain/export");

        Assert.Equal(Items.Length + 1, csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task An_Xlsx_Date_Is_Written_In_The_Grid_Time_Zone()
    {
        using var host = await BuildHostAsync();
        var client = host.GetTestClient();

        Assert.Equal(new DateTime(2026, 11, 30, 23, 0, 0), await FirstDateAsync(client, "zoned"));
        Assert.Equal(new DateTime(2026, 12, 1, 5, 0, 0), await FirstDateAsync(client, "plain"));
    }

    private static async Task<DateTime> FirstDateAsync(HttpClient client, string grid)
    {
        XNamespace s = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var bytes = await client.GetByteArrayAsync($"/netgrid/{grid}/export?format=xlsx&sort=id");
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cell = XElement.Load(sheet).Descendants(s + "c").Single(c => (string?)c.Attribute("r") == "B2");
        return DateTime.FromOADate(double.Parse(cell.Element(s + "v")!.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    internal static async Task<IHost> BuildHostAsync(Action? onRead = null)
    {
        var builder = new HostBuilder()
            .ConfigureWebHost(webHost =>
            {
                webHost.UseTestServer();
                webHost.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddNetOpenGrid()
                        .AddGrid<Item>("guarded", o => Configure(o).WithExportGuard(NeedsRange), (_, opts) => Source(opts, onRead))
                        .AddGrid<Item>("capped", o => Configure(o).WithMaxExportRows(2), (_, opts) => Source(opts, onRead))
                        .AddGrid<Item>("zoned", o => Configure(o).WithTimeZone(Minus6), (_, opts) => Source(opts, onRead))
                        .AddGrid<Item>("plain", o => Configure(o), (_, opts) => Source(opts, onRead));
                });
                webHost.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapNetOpenGrid());
                });
            });

        return await builder.StartAsync();
    }

    private static InMemoryGridDataSource<Item> Source(Application.Options.GridOptions<Item> options, Action? onRead) =>
        new(options, _ => { onRead?.Invoke(); return ValueTask.FromResult<IReadOnlyList<Item>>(Items); });

    private static GridOptionsBuilder<Item> Configure(GridOptionsBuilder<Item> options) => options
        .WithMaxPageSize(3)
        .WithDefaultPageSize(3)
        .WithPageSizeChoices([3])
        .AddColumn("id", i => i.Id)
        .AddColumn("at", i => i.At, c => c.WithRangeFilter());
}
