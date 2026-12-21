using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Infrastructure.Runtime;
using Npgsql;
using Xunit;

namespace NetOpenGrid.Persistence.Npgsql.Tests;

/// <summary>
/// The scoped Npgsql source behind the grid's own runtime, as a host serves it: rows, the next
/// keyset page, the value list and the export, each with the tenant the scope takes from the
/// request's services (where a host keeps the signed-in user), not from anything in the URL.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class NpgsqlRuntimeTests(CallDatabase db)
{
    private static readonly int AcmeCount = CallData.Create().Count(c => c.Tenant == "acme");

    /// <summary>What a host would resolve from the request: the signed-in user's tenant.</summary>
    private sealed record SignedIn(string Tenant);

    private sealed class RequestServices(string tenant) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(SignedIn) ? new SignedIn(tenant) : null;
    }

    private static async ValueTask FromServices(NpgsqlConnection connection, NpgsqlTransaction transaction, GridQuery query, CancellationToken ct)
    {
        Assert.True(query.Context.HasRequestServices, "the runtime must hand the source the request's services");
        var tenant = ((SignedIn)query.Context.Services.GetService(typeof(SignedIn))!).Tenant;
        await CallDatabase.SetTenantAsync(connection, transaction, tenant, ct);
    }

    private GridRuntime<Call> Runtime(GridOptions<Call> options) =>
        new(options, new NpgsqlGridDataSource<Call>(db.App, CallGrid.Map(), options, FromServices), new NetOpenGridAssetOptions(), new NetOpenGridLocalizationOptions());

    private static GridRequestValues Request(params (string Key, string Value)[] query) =>
        new GridRequestValues(query.Select(static q => new KeyValuePair<string, IReadOnlyList<string>>(q.Key, [q.Value])))
            .WithServices(new RequestServices("acme"))
            .WithContext("tenant", "acme");

    private static async Task<string[]> CsvLinesAsync(GridExport export)
    {
        using var output = new MemoryStream();
        await export.WriteToAsync(output);
        return System.Text.Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    [PostgresFact]
    public async Task A_Paged_Grid_Serves_Rows_Values_And_Export_Of_The_Signed_In_Tenant()
    {
        var runtime = Runtime(CallGrid.PagedOptions());

        var rows = await runtime.RenderRowsAsync(Request());
        Assert.Equal(AcmeCount, rows.TotalCount);

        var values = await runtime.RenderValuesAsync("direction", Request());
        Assert.False(string.IsNullOrWhiteSpace(values));

        var export = await runtime.CreateExportAsync(Request(), GridExportFormats.Csv);
        Assert.Equal(AcmeCount + 1, (await CsvLinesAsync(export)).Length);   // header + rows
    }

    [PostgresFact]
    public async Task A_Keyset_Grid_Serves_Its_Pages_And_Export_Of_The_Signed_In_Tenant()
    {
        var runtime = Runtime(CallGrid.Options());

        var first = await runtime.RenderRowsAsync(Request());
        Assert.NotNull(first.Keyset);
        Assert.True(first.Keyset!.HasNext);

        var second = await runtime.RenderRowsAsync(Request(("cursor", first.Keyset.NextCursor!)));
        Assert.False(second.Keyset!.CursorRejected);
        Assert.True(second.Keyset.HasPrevious);

        var export = await runtime.CreateExportAsync(Request(), GridExportFormats.Csv);
        Assert.Equal(AcmeCount + 1, (await CsvLinesAsync(export)).Length);
    }

    [PostgresFact]
    public async Task A_Date_Range_Is_Read_In_The_Grids_Time_Zone()
    {
        // Every call starts on 1 Mar 2026 between 08:00 and 08:22 UTC: still 28 Feb in UTC-10.
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC-10", TimeSpan.FromHours(-10), "UTC-10", "UTC-10");
        var inZone = Runtime(CallGrid.Options(extra: b => b.WithTimeZone(zone)));
        var inUtc = Runtime(CallGrid.Options());
        var range = ("filter", "startedAt:between:2026-02-28..2026-02-28");

        var export = await inZone.CreateExportAsync(Request(range), GridExportFormats.Csv);
        Assert.Equal(AcmeCount + 1, (await CsvLinesAsync(export)).Length);

        var utc = await inUtc.CreateExportAsync(Request(range), GridExportFormats.Csv);
        Assert.Single(await CsvLinesAsync(utc));   // header only
    }

    [PostgresFact]
    public async Task A_Scan_Limit_Bounds_The_Value_List_And_Drops_The_Counts()
    {
        var full = Runtime(CallGrid.Options());
        var bounded = Runtime(CallGrid.Options(extra: static b => b.WithFilterValuesScanLimit(1)));

        using var all = System.Text.Json.JsonDocument.Parse(await full.RenderValuesAsync("direction", Request()));
        Assert.Equal(3, all.RootElement.GetProperty("values").GetArrayLength());
        Assert.True(all.RootElement.GetProperty("hasCounts").GetBoolean());

        // One row looked at: one value, and no count that would pretend to be the whole set's.
        using var one = System.Text.Json.JsonDocument.Parse(await bounded.RenderValuesAsync("direction", Request()));
        Assert.Equal(1, one.RootElement.GetProperty("values").GetArrayLength());
        Assert.False(one.RootElement.GetProperty("hasCounts").GetBoolean());
    }
}
