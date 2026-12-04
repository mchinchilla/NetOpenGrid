using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// The two things a multi-tenant portal needs from the grid, together and through HTTP: a mount
/// under a route with parameters (<c>/c/{tenant}/grids</c>) whose parameters reach the data
/// source, next to the mount that was already there (<c>/admin/grids</c>), and keyset paging on
/// the EF Core source behind it. The host is <see cref="Portal"/>.
/// </summary>
public sealed class TenantMountTests
{
    // ---- the mount -------------------------------------------------------------------------------

    [Theory]
    [InlineData(Mounts.AdminThenTenant)]
    [InlineData(Mounts.TenantThenAdmin)]
    [InlineData(Mounts.TenantOnly)]
    public async Task A_Page_Under_A_Tenant_Publishes_That_Tenant_In_Its_Data_Urls(Mounts mounts)
    {
        await using var portal = await Portal.StartAsync(mounts);

        var acme = await portal.Client.GetStringAsync("/c/acme/calls");
        Assert.Equal("/c/acme/grids", GridState.Of(acme, "calls").GetProperty("prefix").GetString());
        Assert.Contains(":action=\"'/c/acme/grids' + '/' + id + '/export'\"", acme, StringComparison.Ordinal);

        var globex = await portal.Client.GetStringAsync("/c/globex/calls");
        Assert.Equal("/c/globex/grids", GridState.Of(globex, "calls").GetProperty("prefix").GetString());

        // The first paint already holds that tenant's rows only.
        Assert.NotEmpty(RowIds(acme));
        Assert.All(RowIds(acme), id => Assert.Equal("acme", portal.TenantOf(id)));
        Assert.All(RowIds(globex), id => Assert.Equal("globex", portal.TenantOf(id)));
    }

    [Fact]
    public async Task The_Context_Parameter_Reaches_The_Source_On_Every_Data_Endpoint()
    {
        await using var portal = await Portal.StartAsync();

        var rows = await portal.Client.GetStringAsync("/c/globex/grids/calls/rows?pageSize=200");
        Assert.Equal(portal.IdsOf("globex"), RowIds(rows).Order());

        using var values = JsonDocument.Parse(await portal.Client.GetStringAsync("/c/globex/grids/calls/values?field=note"));
        var listed = values.RootElement.GetProperty("values").EnumerateArray().Select(static v => v.GetProperty("value").GetString()).ToList();
        Assert.Equal(["globex note"], listed);

        var csv = await portal.Client.GetStringAsync("/c/globex/grids/calls/export");
        Assert.Equal(portal.IdsOf("globex").Count, CsvLines(csv).Count - 1);
        Assert.DoesNotContain("acme note", csv, StringComparison.Ordinal);

        var shell = await portal.Client.GetStringAsync("/c/globex/grids/calls");
        Assert.Equal("/c/globex/grids", GridState.Of(shell, "calls").GetProperty("prefix").GetString());
        Assert.NotEmpty(RowIds(shell));
        Assert.All(RowIds(shell), id => Assert.Equal("globex", portal.TenantOf(id)));
    }

    [Theory]
    [InlineData("/c/acme/grids/calls/rows?tenant=globex&pageSize=200")]
    [InlineData("/c/acme/grids/calls/rows?tenant=globex&tenant=globex&pageSize=200")]
    [InlineData("/c/acme/grids/calls/rows?Tenant=globex&pageSize=200")]
    public async Task A_Tenant_In_The_Query_String_Changes_Nothing(string url)
    {
        await using var portal = await Portal.StartAsync();

        var rows = await portal.Client.GetStringAsync(url);

        Assert.Equal(portal.IdsOf("acme"), RowIds(rows).Order());
    }

    [Theory]
    [InlineData("/admin/grids/calls/rows")]
    [InlineData("/admin/grids/calls/rows?tenant=acme")]
    [InlineData("/admin/grids/calls/values?field=note&tenant=acme")]
    [InlineData("/admin/grids/calls/export?tenant=acme")]
    [InlineData("/admin/grids/calls?tenant=acme")]
    public async Task Through_A_Mount_Without_The_Parameter_The_Grid_Is_Not_There(string url)
    {
        await using var portal = await Portal.StartAsync();

        var response = await portal.Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(portal.Commands);
    }

    [Theory]
    [InlineData(Mounts.AdminThenTenant)]
    [InlineData(Mounts.TenantThenAdmin)]
    [InlineData(Mounts.AdminOnly)]
    public async Task The_Mount_That_Was_Already_There_Works_As_Before(Mounts mounts)
    {
        await using var portal = await Portal.StartAsync(mounts);

        var page = await portal.Client.GetStringAsync("/admin/products");
        Assert.Equal("/admin/grids", GridState.Of(page, "products").GetProperty("prefix").GetString());
        Assert.False(GridState.Of(page, "products").GetProperty("initial").TryGetProperty("keyset", out _));
        Assert.DoesNotContain("data-netgrid-pager", page, StringComparison.Ordinal);

        var rows = await portal.Client.GetAsync("/admin/grids/products/rows?page=2&pageSize=5");
        Assert.Equal(HttpStatusCode.OK, rows.StatusCode);
        Assert.Equal("2", Header(rows, "X-Grid-Page"));
        Assert.Equal("12", Header(rows, "X-Grid-Total"));
        Assert.Null(Header(rows, "X-Grid-Paging"));
        Assert.Null(Header(rows, "X-Grid-Next-Cursor"));

        var shell = await portal.Client.GetStringAsync("/admin/grids/products");
        Assert.Equal("/admin/grids", GridState.Of(shell, "products").GetProperty("prefix").GetString());

        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/admin/grids/products/export")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await portal.Client.GetAsync("/netgrid/products/rows")).StatusCode);
    }

    [Theory]
    [InlineData(Mounts.AdminThenTenant)]
    [InlineData(Mounts.TenantThenAdmin)]
    [InlineData(Mounts.TenantOnly)]
    [InlineData(Mounts.AdminOnly)]
    public async Task The_Assets_Are_Served_Once_Whatever_The_Mounts(Mounts mounts)
    {
        await using var portal = await Portal.StartAsync(mounts);

        // Mapped twice, every asset request would be an ambiguous match (a 500).
        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/_netgrid/netopengrid.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/_netgrid/css/netopengrid-grid.css")).StatusCode);

        // Never under the tenant's route, where they would take its parameters and its authorization.
        Assert.Equal(HttpStatusCode.NotFound, (await portal.Client.GetAsync("/c/acme/_netgrid/netopengrid.js")).StatusCode);
    }

    [Fact]
    public async Task A_Grid_Without_Context_Parameters_Follows_The_Mount_Of_The_Page_It_Is_In()
    {
        await using var portal = await Portal.StartAsync();

        // The same grid, rendered in the tenant's pages and in the admin's.
        var tenantPage = await portal.Client.GetStringAsync("/c/acme/products");
        Assert.Equal("/c/acme/grids", GridState.Of(tenantPage, "products").GetProperty("prefix").GetString());
        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/c/acme/grids/products/rows")).StatusCode);

        var adminPage = await portal.Client.GetStringAsync("/admin/products");
        Assert.Equal("/admin/grids", GridState.Of(adminPage, "products").GetProperty("prefix").GetString());
    }

    [Theory]
    [InlineData(Mounts.AdminThenTenant)]
    [InlineData(Mounts.TenantThenAdmin)]
    public async Task An_Admin_Page_That_Happens_To_Have_The_Parameter_Keeps_Its_Own_Mount(Mounts mounts)
    {
        await using var portal = await Portal.StartAsync(mounts);

        // /admin/tenants/acme/products has a {tenant} too, and both mounts could serve this grid:
        // the one the page is under wins, so the admin's grid stays behind the admin's endpoints.
        var page = await portal.Client.GetStringAsync("/admin/tenants/acme/products");
        Assert.Equal("/admin/grids", GridState.Of(page, "products").GetProperty("prefix").GetString());

        // A grid that needs the tenant can only talk to the mount that carries it.
        var calls = await portal.Client.GetStringAsync("/admin/tenants/acme/calls");
        Assert.Equal("/c/acme/grids", GridState.Of(calls, "calls").GetProperty("prefix").GetString());

        // And the host can always say which one, whatever the page.
        var runtime = portal.Services.GetRequiredKeyedService<IGridRuntime>("products");
        await using var scope = portal.Services.CreateAsyncScope();
        var stated = await runtime.RenderFragmentAsync(GridRequestValues.Empty
            .WithServices(scope.ServiceProvider)
            .WithRequestPath("/c/acme/products")
            .WithContext("tenant", "acme")
            .WithRoutePrefix("/admin/grids/"));
        Assert.Equal("/admin/grids", GridState.Of(stated, "products").GetProperty("prefix").GetString());
    }

    [Fact]
    public async Task The_Host_Can_Set_A_Context_Parameter_In_Code()
    {
        await using var portal = await Portal.StartAsync();

        // This page has no {tenant} in its route: the host names the tenant itself.
        var page = await portal.Client.GetStringAsync("/me/calls");

        Assert.Equal("/c/globex/grids", GridState.Of(page, "calls").GetProperty("prefix").GetString());
        Assert.NotEmpty(RowIds(page));
        Assert.All(RowIds(page), id => Assert.Equal("globex", portal.TenantOf(id)));

        // Even here the query string names nothing.
        var forged = await portal.Client.GetStringAsync("/me/calls?tenant=acme");
        Assert.All(RowIds(forged), id => Assert.Equal("globex", portal.TenantOf(id)));
    }

    [Fact]
    public async Task A_Grid_That_Needs_A_Parameter_No_Mount_Has_Fails_With_A_Clear_Message()
    {
        await using var portal = await Portal.StartAsync(Mounts.AdminOnly);
        var runtime = portal.Services.GetRequiredKeyedService<IGridRuntime>("calls");

        await using var scope = portal.Services.CreateAsyncScope();

        // Without the parameter, the message names it.
        var missing = await Assert.ThrowsAsync<GridConfigurationException>(async () =>
            await runtime.RenderRowsAsync(GridRequestValues.Empty.WithServices(scope.ServiceProvider)));
        Assert.Contains("tenant", missing.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Tenant_Value_Is_Escaped_Into_The_Published_Prefix()
    {
        await using var portal = await Portal.StartAsync();

        var page = await portal.Client.GetStringAsync("/c/a%20b%27%22%3Cx/calls");

        Assert.Equal("/c/a%20b%27%22%3Cx/grids", GridState.Of(page, "calls").GetProperty("prefix").GetString());
        Assert.DoesNotContain("a b'\"<x", page, StringComparison.Ordinal);
    }

    // ---- keyset over HTTP ------------------------------------------------------------------------

    [Fact]
    public async Task The_Fragment_Has_A_Keyset_Pager_And_No_Page_Numbers()
    {
        await using var portal = await Portal.StartAsync();

        var page = await portal.Client.GetStringAsync("/c/acme/calls");
        var keyset = GridState.Of(page, "calls").GetProperty("initial").GetProperty("keyset");

        Assert.False(keyset.GetProperty("hasPrev").GetBoolean());
        Assert.True(keyset.GetProperty("hasNext").GetBoolean());
        Assert.NotEqual(string.Empty, keyset.GetProperty("next").GetString());
        Assert.Equal(string.Empty, keyset.GetProperty("prev").GetString());
        Assert.Equal("unknown", keyset.GetProperty("count").GetString());

        Assert.Contains("data-netgrid-pager=\"keyset\"", page, StringComparison.Ordinal);
        Assert.Contains(":disabled=\"!hasPrevPage\" @click=\"goFirst()\"", page, StringComparison.Ordinal);
        Assert.Contains(":disabled=\"!hasPrevPage\" @click=\"go(-1)\"", page, StringComparison.Ordinal);
        Assert.Contains(":disabled=\"!hasNextPage\" @click=\"go(1)\"", page, StringComparison.Ordinal);
        Assert.Contains("x-model.number=\"pageSize\"", page, StringComparison.Ordinal);
        Assert.DoesNotContain("totalPages", page, StringComparison.Ordinal);
        Assert.DoesNotContain("pickGroupBy", page, StringComparison.Ordinal);
        Assert.DoesNotContain("data-group-panel", page, StringComparison.Ordinal);

        // What 1.6 already guarantees still holds: no inline script or style, state in a template.
        Assert.DoesNotContain("<script", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" style=", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<template data-netgrid-state=\"calls\"", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Walking_The_Rows_Endpoint_With_Its_Cursors_Visits_Every_Row_Once()
    {
        await using var portal = await Portal.StartAsync();
        const string Url = "/c/acme/grids/calls/rows?pageSize=7&sort=destination:asc";

        var forward = new List<List<long>>();
        string? cursor = null;
        HttpResponseMessage response;

        while (true)
        {
            response = await portal.Client.GetAsync(Url + (cursor is null ? string.Empty : "&cursor=" + cursor));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("keyset", Header(response, "X-Grid-Paging"));
            Assert.Equal(cursor is null ? "0" : "1", Header(response, "X-Grid-Has-Prev"));
            Assert.Null(Header(response, "X-Grid-Cursor-Rejected"));
            forward.Add(RowIds(await response.Content.ReadAsStringAsync()));

            if (Header(response, "X-Grid-Has-Next") != "1")
            {
                Assert.Null(Header(response, "X-Grid-Next-Cursor"));
                break;
            }

            cursor = Header(response, "X-Grid-Next-Cursor");
            Assert.NotNull(cursor);
            Assert.True(forward.Count < 100);
        }

        var seen = forward.SelectMany(static p => p).ToList();
        Assert.Equal(portal.OrderedByDestination("acme"), seen);
        Assert.Equal(seen.Count, seen.Distinct().Count());

        // And back.
        var backward = new List<List<long>> { forward[^1] };
        while (Header(response, "X-Grid-Has-Prev") == "1")
        {
            response = await portal.Client.GetAsync(Url + "&cursor=" + Header(response, "X-Grid-Prev-Cursor"));
            backward.Add(RowIds(await response.Content.ReadAsStringAsync()));
            Assert.True(backward.Count < 100);
        }

        backward.Reverse();
        Assert.Equal(forward, backward);

        // None of it used OFFSET or counted the table. One query per page, and one more on the last
        // page forward: a text key may hold NULLs as far as the grid can tell, they sort last, and
        // the page that runs out of values goes on to read them as a second range.
        Assert.Equal(forward.Count + backward.Count - 1 + 1, portal.Commands.Count);
        Assert.All(portal.Commands, static sql =>
        {
            Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("COUNT", sql, StringComparison.OrdinalIgnoreCase);
        });
    }

    public static TheoryData<string> HostileCursors() => new()
    {
        "garbage",
        "%00%00%00",
        "..%2F..%2Fetc",
        "eyJkIjoibiJ9",
        "'%20OR%201%3D1%20--",
        new string('A', 9000),
        "eyJkIjoibiIsIm8iOiJ4IiwidiI6WyIxIiwiMiJdfQ",
    };

    [Theory]
    [MemberData(nameof(HostileCursors))]
    public async Task A_Tampered_Cursor_Is_Answered_With_The_First_Page_Never_An_Error(string cursor)
    {
        await using var portal = await Portal.StartAsync();
        var first = RowIds(await portal.Client.GetStringAsync("/c/acme/grids/calls/rows?filter=rings:gte:1"));
        Assert.NotEmpty(first);

        var response = await portal.Client.GetAsync("/c/acme/grids/calls/rows?filter=rings:gte:1&cursor=" + cursor);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(first, RowIds(await response.Content.ReadAsStringAsync()));
        Assert.Equal("0", Header(response, "X-Grid-Has-Prev"));

        // The same cursor on the page itself and on the export: neither fails.
        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/c/acme/calls?cursor=" + cursor)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await portal.Client.GetAsync("/c/acme/grids/calls/export?cursor=" + cursor)).StatusCode);
    }

    [Fact]
    public async Task A_Forged_Cursor_Cannot_Leave_The_Tenant_Or_The_Filters()
    {
        await using var portal = await Portal.StartAsync();
        var query = new GridQuery(new PageRequest(1, 200), [], [new FilterDescriptor("rings", FilterOperator.GreaterThanOrEqual, "1")]);
        var plan = GridKeysetPlan<PortalCall>.Create(portal.CallOptions, query)!;
        var allowed = portal.Calls.Where(static c => c.Tenant == "acme" && c.Rings >= 1).Select(static c => c.Id).ToHashSet();

        // Written by hand for the right order and filters: before the first row, after the last
        // one, and at a row of another tenant.
        var other = portal.Calls.First(static c => c.Tenant == "globex");
        string?[][] positions =
        [
            [GridKeysetValueCodec.Format(DateTime.MaxValue), GridKeysetValueCodec.Format(long.MaxValue)],
            [GridKeysetValueCodec.Format(DateTime.MinValue), GridKeysetValueCodec.Format(0L)],
            [GridKeysetValueCodec.Format(other.StartedAt), GridKeysetValueCodec.Format(other.Id)],
        ];

        var answered = 0;
        foreach (var position in positions)
        {
            foreach (var backward in new[] { false, true })
            {
                var cursor = GridKeysetCursor.Encode(backward, plan.Signature, position);
                var response = await portal.Client.GetAsync("/c/acme/grids/calls/rows?pageSize=200&filter=rings:gte:1&cursor=" + cursor);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var ids = RowIds(await response.Content.ReadAsStringAsync());
                Assert.All(ids, id => Assert.Contains(id, allowed));
                answered += ids.Count;
            }
        }

        Assert.True(answered > 0);
    }

    [Fact]
    public async Task Page_Numbers_And_Grouping_Are_Ignored_By_A_Keyset_Grid()
    {
        await using var portal = await Portal.StartAsync();
        var first = RowIds(await portal.Client.GetStringAsync("/c/acme/grids/calls/rows"));

        var response = await portal.Client.GetAsync("/c/acme/grids/calls/rows?page=4&groupby=note");

        Assert.Equal(first, RowIds(await response.Content.ReadAsStringAsync()));
        Assert.Equal("1", Header(response, "X-Grid-Page"));
    }

    [Fact]
    public async Task A_Bounded_Count_Says_More_Than_The_Cap()
    {
        await using var portal = await Portal.StartAsync();

        var response = await portal.Client.GetAsync("/c/acme/grids/capped/rows");

        Assert.Equal("bounded", Header(response, "X-Grid-Count"));
        Assert.Equal("1", Header(response, "X-Grid-Total-Capped"));

        var exact = portal.Calls.Count(static c => c.Tenant == "acme" && c.Rings == 0);
        Assert.InRange(exact, 1, 20);
        var few = await portal.Client.GetAsync("/c/acme/grids/capped/rows?filter=rings:equals:0");
        Assert.Null(Header(few, "X-Grid-Total-Capped"));
        Assert.Equal(exact.ToString(CultureInfo.InvariantCulture), Header(few, "X-Grid-Total"));

        // The counts are bounded too.
        var counts = portal.Commands.Where(static sql => sql.Contains("COUNT", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(counts);
        Assert.All(counts, static sql => Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase));
    }

    // ---- export ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_Export_Is_One_Streamed_Query_Of_The_Whole_Filtered_Set()
    {
        await using var portal = await Portal.StartAsync();
        var second = await portal.Client.GetAsync("/c/acme/grids/calls/rows?pageSize=5&sort=destination:asc");
        var cursor = Header(second, "X-Grid-Next-Cursor");
        Assert.NotNull(cursor);
        portal.Commands.Clear();

        // The cursor and the page size of the screen mean nothing to an export.
        var csv = await portal.Client.GetStringAsync($"/c/acme/grids/calls/export?pageSize=5&cursor={cursor}&sort=destination:asc");

        var lines = CsvLines(csv);
        Assert.Equal(portal.IdsOf("acme").Count, lines.Count - 1);
        Assert.Equal(
            portal.OrderedByDestination("acme"),
            lines.Skip(1).Select(static line => long.Parse(line.Split(',')[0], CultureInfo.InvariantCulture)).ToList());

        // A bounded count (to refuse an export that is too large before it starts), then one stream.
        Assert.Equal(2, portal.Commands.Count);
        Assert.Contains("COUNT", portal.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LIMIT", portal.Commands[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OFFSET", portal.Commands[1], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LIMIT", portal.Commands[1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_Column_Can_Be_Written_Differently_In_The_File_Than_On_Screen()
    {
        await using var portal = await Portal.StartAsync();
        var call = portal.Calls.First(static c => c.Tenant == "acme");
        var masked = call.Destination[..4] + "****" + call.Destination[^2..];

        var screen = WebUtility.HtmlDecode(await portal.Client.GetStringAsync("/c/acme/grids/calls/rows?pageSize=200"));
        Assert.Contains(call.Destination, screen, StringComparison.Ordinal);
        Assert.DoesNotContain("****", screen, StringComparison.Ordinal);

        var csv = await portal.Client.GetStringAsync("/c/acme/grids/calls/export");
        Assert.Contains(masked, csv, StringComparison.Ordinal);
        Assert.DoesNotContain(call.Destination, csv, StringComparison.Ordinal);
        Assert.Contains("r#" + call.Rings.ToString(CultureInfo.InvariantCulture), csv, StringComparison.Ordinal);

        var xlsx = await portal.Client.GetByteArrayAsync("/c/acme/grids/calls/export?format=xlsx");
        using var archive = new ZipArchive(new MemoryStream(xlsx));
        using var sheet = new StreamReader(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
        var xml = await sheet.ReadToEndAsync();
        Assert.Contains(masked, xml, StringComparison.Ordinal);
        Assert.DoesNotContain(call.Destination, xml, StringComparison.Ordinal);

        // "rings" is a number on screen; with an export format it is text in the sheet.
        Assert.Contains(">r#", xml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_Export_Over_The_Limit_Is_Refused_Before_It_Starts()
    {
        await using var portal = await Portal.StartAsync();

        var response = await portal.Client.GetAsync("/c/acme/grids/capped/export");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("more than 30 rows", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.NotEmpty(portal.Commands);
        Assert.All(portal.Commands, static sql => Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase));

        var narrowed = await portal.Client.GetAsync("/c/acme/grids/capped/export?filter=rings:equals:0");
        Assert.Equal(HttpStatusCode.OK, narrowed.StatusCode);
    }

    // ---- filters through HTTP --------------------------------------------------------------------

    [Fact]
    public async Task The_Value_List_Is_Searched_On_The_Server()
    {
        await using var portal = await Portal.StartAsync();

        using var all = JsonDocument.Parse(await portal.Client.GetStringAsync("/c/acme/grids/calls/values?field=destination"));
        Assert.Equal(5, all.RootElement.GetProperty("values").GetArrayLength());
        Assert.True(all.RootElement.GetProperty("hasMore").GetBoolean());
        Assert.True(all.RootElement.GetProperty("serverSearch").GetBoolean());

        var last = portal.Calls.Where(static c => c.Tenant == "acme").Max(static c => c.Destination)!;
        using var found = JsonDocument.Parse(await portal.Client.GetStringAsync(
            $"/c/acme/grids/calls/values?field=destination&search={Uri.EscapeDataString(last[^4..])}"));
        var only = Assert.Single(found.RootElement.GetProperty("values").EnumerateArray());
        Assert.Equal(last, only.GetProperty("value").GetString());
        Assert.False(found.RootElement.GetProperty("hasMore").GetBoolean());

        Assert.All(portal.Commands, static sql => Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_Date_Range_Filters_The_Rows_And_Renders_Two_Inputs()
    {
        await using var portal = await Portal.StartAsync();

        var rows = await portal.Client.GetStringAsync("/c/acme/grids/calls/rows?pageSize=200&filter=startedAt:between:2026-03-02..2026-03-03");
        var expected = portal.Calls
            .Where(static c => c.Tenant == "acme" && c.StartedAt >= new DateTime(2026, 3, 2) && c.StartedAt < new DateTime(2026, 3, 4))
            .Select(static c => c.Id).Order().ToList();
        Assert.NotEmpty(expected);
        Assert.Contains(portal.Calls, static c => c.Tenant == "acme" && c.StartedAt >= new DateTime(2026, 3, 3, 12, 0, 0) && c.StartedAt < new DateTime(2026, 3, 4));
        Assert.Equal(expected, RowIds(rows).Order());

        var page = await portal.Client.GetStringAsync("/c/acme/calls");
        Assert.Contains("<option value=\"between\">", page, StringComparison.Ordinal);
        Assert.Contains("<input type=\"date\" x-model=\"editingFrom\"", page, StringComparison.Ordinal);
        Assert.Contains("<input type=\"date\" x-model=\"editingTo\"", page, StringComparison.Ordinal);
        Assert.Contains("x-show=\"isRangeOp(editingOp)\"", page, StringComparison.Ordinal);

        // A text column that asked for operators offers them instead of the checklist.
        var columns = GridState.Of(page, "calls").GetProperty("columns").EnumerateArray().ToDictionary(
            static c => c.GetProperty("field").GetString()!,
            static c => c.GetProperty("mode").GetString());
        Assert.Equal("op", columns["destination"]);
        Assert.Equal("list", columns["note"]);
    }

    // ---- helpers ---------------------------------------------------------------------------------

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.Single() : null;

    private static List<long> RowIds(string html) =>
        Regex.Matches(html, "<tr[^>]* data-id=\"(?<id>\\d+)\"")
            .Select(static m => long.Parse(m.Groups["id"].Value, CultureInfo.InvariantCulture))
            .ToList();

    private static List<string> CsvLines(string csv) =>
        csv.TrimStart('﻿').Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries).ToList();
}
