using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// A grid that waits to be seen (<c>WithDeferredLoad</c>): the server paints it without asking its source for
/// anything, and the client asks for its rows the first time it is on screen, or when the host says so.
/// </summary>
public partial class DeferredLoadTests : IAsyncLifetime
{
    private const string StateEvent = "netgrid:state";
    private MultiGridHost _host = null!;

    public async Task InitializeAsync() => _host = await MultiGridHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static string Body(string html, string gridId)
    {
        var body = Regex.Match(html, $"<tbody id=\"{gridId}-body\"[^>]*>(?<rows>.*?)</tbody>", RegexOptions.Singleline);
        Assert.True(body.Success);
        return body.Groups["rows"].Value;
    }

    private static Dictionary<string, string[]> QueryOf(string url)
    {
        var cut = url.IndexOf('?', StringComparison.Ordinal);
        return QueryHelpers.ParseQuery(cut < 0 ? string.Empty : url[cut..])
            .ToDictionary(static p => p.Key, static p => p.Value.ToArray()!, StringComparer.Ordinal)!;
    }

    private static List<string> LateRows(ClientPage page) =>
        page.Requests().Where(static url => url.Contains("/late/rows", StringComparison.Ordinal)).ToList();

    // ---- Server ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_Deferred_Render_Asks_The_Source_Nothing()
    {
        // A link with a sort and a filter whose values have labels: still nothing.
        var html = await _host.Client.GetStringAsync("/fragment/late?sort=total:desc&filter=status:in:[\"open\"]");

        Assert.Empty(_host.Seen.Sql);
        Assert.Equal(0, _host.Seen.Labels);
        Assert.Contains("data-netgrid-loading", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_Same_Grid_Rendered_At_Once_Does_Ask()
    {
        await _host.Client.GetStringAsync("/fragment/late?defer=0&filter=status:in:[\"open\"]");

        Assert.NotEmpty(_host.Seen.Sql);
        Assert.Equal(1, _host.Seen.Labels);
    }

    [Fact]
    public async Task It_Renders_One_Loading_Row_And_Says_So_In_The_State()
    {
        var html = await _host.Client.GetStringAsync("/fragment/late");

        var body = Body(html, "late");
        Assert.Matches("^<tr data-netgrid-loading><td colspan=\"4\"[^>]* role=\"status\"[^>]*>Loading\\.\\.\\.</td></tr>$", body);
        Assert.DoesNotContain("data-ng-agg", body, StringComparison.Ordinal);       // no totals row either

        var state = GridState.Of(html, "late");
        Assert.True(state.GetProperty("deferred").GetBoolean());
        Assert.Equal(0, state.GetProperty("initial").GetProperty("total").GetInt32());
        Assert.False(state.GetProperty("locale").TryGetProperty("rows.loading", out _));
    }

    [Fact]
    public async Task The_Loading_Row_Keeps_The_Height_Of_The_Empty_Grid()
    {
        // The same reserve an empty grid has, so the page does not jump when the rows arrive.
        var loading = Body(await _host.Client.GetStringAsync("/fragment/late"), "late");
        var empty = Body(await _host.Client.GetStringAsync("/fragment/late?defer=0&filter=customer:equals:nobody"), "late");

        var height = Regex.Match(empty, "data-ng-height=\"[^\"]+\"");
        Assert.True(height.Success);
        Assert.Contains(height.Value, loading, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Grid_That_Does_Not_Wait_Says_Nothing_About_It()
    {
        var html = await _host.Client.GetStringAsync("/fragment/orders");

        Assert.False(GridState.Of(html, "orders").TryGetProperty("deferred", out _));
        Assert.DoesNotContain("data-netgrid-loading", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Keyset_Flag_Survives()
    {
        var html = await _host.Client.GetStringAsync("/fragment/feed?defer=1");

        Assert.Empty(_host.Seen.Sql);
        var state = GridState.Of(html, "feed");
        Assert.True(state.GetProperty("deferred").GetBoolean());

        var keyset = state.GetProperty("initial").GetProperty("keyset");
        Assert.False(keyset.GetProperty("hasPrev").GetBoolean());
        Assert.False(keyset.GetProperty("hasNext").GetBoolean());
        Assert.Equal(string.Empty, keyset.GetProperty("next").GetString());
        Assert.Equal("unknown", keyset.GetProperty("count").GetString());
        // Two lines when they do not fit: three buttons and a select are wider than a phone.
        Assert.Contains("<div class=\"flex flex-wrap items-center justify-between gap-x-4 gap-y-2 text-sm\" data-netgrid-pager=\"keyset\">", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Loading_Text_Is_Localized()
    {
        await using var host = await MultiGridHost.StartAsync("es");

        Assert.Contains(">Cargando...</td>", Body(await host.Client.GetStringAsync("/fragment/late"), "late"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_Rows_Endpoint_Answers_As_Always()
    {
        using var response = await _host.Client.GetAsync("/netgrid/late/rows?sort=total:desc");
        var rows = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode);
        Assert.DoesNotContain("data-netgrid-loading", rows, StringComparison.Ordinal);
        Assert.Equal(
            MultiGridHost.SeedOrders().OrderByDescending(static o => o.Total).Take(MultiGridHost.PageSize).Select(static o => o.Id).ToList(),
            MultiGridHost.Ids("<tbody id=\"late-body\">" + rows + "</tbody>", "late"));
        Assert.Contains("data-agg=\"sum\"", rows, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Per_Render_Override_Wins()
    {
        var eager = await _host.Client.GetStringAsync("/fragment/late?defer=0");
        Assert.False(GridState.Of(eager, "late").TryGetProperty("deferred", out _));
        Assert.Equal([1, 2, 3, 4, 5], MultiGridHost.Ids(eager, "late"));

        var deferred = await _host.Client.GetStringAsync("/fragment/orders?defer=1");
        Assert.True(GridState.Of(deferred, "orders").GetProperty("deferred").GetBoolean());
        Assert.Contains("data-netgrid-loading", Body(deferred, "orders"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Deferred_Shell_Waits_Too()
    {
        var html = await _host.Client.GetStringAsync("/shell/late");

        Assert.Empty(_host.Seen.Sql);
        Assert.True(GridState.Of(html, "late").GetProperty("deferred").GetBoolean());
    }

    // ---- Client ------------------------------------------------------------------------------------

    private Task<ClientPage> OpenAsync(string url = "/multi", ClientPageOptions? options = null) =>
        ClientPage.OpenAsync(_host.Client, url, ["orders", "tops", "late"], options);

    [Fact]
    public async Task Nothing_Is_Requested_Until_Visible()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");

        Assert.Empty(page.Requests());
        Assert.True(late.Run("return grid.pending;").GetBoolean());
        Assert.Contains("data-netgrid-loading", late.Run("return __body.innerHTML;").GetString(), StringComparison.Ordinal);
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Becoming_Visible_Loads_Once()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");

        page.Show("late");
        page.Show("late");
        page.RunTimers();

        Assert.Single(LateRows(page));
        Assert.Single(page.Requests());
        Assert.False(late.Run("return grid.pending;").GetBoolean());
        var body = late.Run("return __body.innerHTML;").GetString()!;
        Assert.DoesNotContain("data-netgrid-loading", body, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3, 4, 5], MultiGridHost.Ids("<tbody id=\"late-body\">" + body + "</tbody>", "late"));
        Assert.Equal(23, late.Run("return grid.meta.total;").GetInt32());
    }

    [Fact]
    public async Task Another_Grid_Becoming_Visible_Does_Not_Load_It()
    {
        using var page = await OpenAsync();

        page.Show("orders");
        page.Show("tops");

        Assert.Empty(page.Requests());
    }

    [Fact]
    public async Task The_Activate_Message_Loads_It()
    {
        using (var page = await OpenAsync())
        {
            page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'orders' } }));");
            Assert.Empty(page.Requests());

            page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'late' } }));");
            page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'late' } }));");
            Assert.Single(LateRows(page));
            Assert.Single(page.Requests());          // and the grids that were already loaded ask for nothing
        }

        // Without `grid` it goes to every grid of the document.
        using (var page = await OpenAsync())
        {
            page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: {} }));");
            Assert.Single(LateRows(page));
            Assert.Single(page.Requests());
        }

        // And from another window of the same origin.
        using (var page = await OpenAsync())
        {
            page.Run("__postMessage({ type: 'netgrid:activate', grid: 'late' });");
            Assert.Single(LateRows(page));
        }
    }

    [Fact]
    public async Task A_Deep_Link_Is_Applied_By_The_First_Request()
    {
        using var page = await OpenAsync("/multi?late.sort=total:desc&late.filter=status:in:[\"closed\"]&late.pageSize=10&tab=2");
        var late = page.Grid("late");

        Assert.Empty(page.Requests());
        page.Show("late");

        var query = QueryOf(Assert.Single(page.Requests()));
        Assert.Equal(["total:desc"], query["sort"]);
        Assert.Equal(["status:in:[\"closed\"]"], query["filter"]);
        Assert.Equal(["10"], query["pageSize"]);

        var expected = MultiGridHost.SeedOrders().Where(static o => o.Status == "closed").OrderByDescending(static o => o.Total).Select(static o => o.Id).ToList();
        Assert.Equal(expected, MultiGridHost.Ids("<tbody id=\"late-body\">" + late.Run("return __body.innerHTML;").GetString() + "</tbody>", "late"));

        // The labels of the filter's values arrive with those rows.
        Assert.Equal("Cerrado", late.Run("return grid.filterValueLabels.status.closed;").GetString());
        Assert.Contains("tab=2", page.Address(), StringComparison.Ordinal);
    }

    /// <summary>The first load is not a change: like a grid painted with the page, it leaves the address alone.</summary>
    [Theory]
    [InlineData("/multi", "")]
    [InlineData("/multi?tab=2&late.sort=total:desc", "?tab=2&late.sort=total:desc")]
    public async Task Being_Seen_Leaves_The_Address_As_It_Was(string url, string address)
    {
        using var page = await OpenAsync(url);

        page.Show("late");

        Assert.Single(page.Requests());
        Assert.Equal(address, page.Address());
        Assert.Empty(page.Grid("late").Events("netgrid:state"));

        // From then on it writes its part like any grid.
        page.Grid("late").Run("await grid.sortBy('id');");
        Assert.Contains("late.sort=id", page.Address(), StringComparison.Ordinal);
    }

    /// <summary>A link to a page of a keyset grid that waits: the cursor is still there when it is seen.</summary>
    [Fact]
    public async Task A_Keyset_Grid_That_Waits_Keeps_Its_Cursor()
    {
        string cursor;
        using (var first = await ClientPage.OpenAsync(_host.Client, "/mixed", ["orders", "feed"]))
        {
            first.Grid("feed").Run("await grid.go(1);");
            cursor = QueryHelpers.ParseQuery(first.Address())["feed.cursor"].ToString();
        }

        Assert.NotEmpty(cursor);
        var address = "?defer=1&feed.cursor=" + Uri.EscapeDataString(cursor);
        using var page = await ClientPage.OpenAsync(_host.Client, "/mixed" + address, ["orders", "feed"]);

        Assert.Empty(page.Requests());
        Assert.Equal(address, page.Address());

        page.Show("feed");

        var rows = Assert.Single(page.Requests());
        Assert.Equal([cursor], QueryOf(rows)["cursor"]);
        Assert.Equal(address, page.Address());
        var expected = MultiGridHost.SeedOrders().OrderByDescending(static o => o.Id).Skip(MultiGridHost.PageSize).Take(MultiGridHost.PageSize).Select(static o => o.Id).ToList();
        Assert.Equal(expected, MultiGridHost.Ids("<tbody id=\"feed-body\">" + page.Grid("feed").Run("return __body.innerHTML;").GetString() + "</tbody>", "feed"));
    }

    [Fact]
    public async Task A_Failed_First_Load_Can_Be_Asked_For_Again()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");
        _host.Seen.FailRows = 1;

        page.Show("late");

        Assert.Single(page.Requests());
        Assert.True(late.Run("return grid.pending;").GetBoolean());                  // still waiting: nothing arrived
        Assert.Contains("data-netgrid-loading", late.Run("return __body.innerHTML;").GetString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, late.Run("return grid.rangeLabel;").GetString());

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'late' } }));");

        Assert.Equal(2, page.Requests().Count);
        Assert.False(late.Run("return grid.pending;").GetBoolean());
        Assert.DoesNotContain("data-netgrid-loading", late.Run("return __body.innerHTML;").GetString(), StringComparison.Ordinal);
        Assert.Equal(string.Empty, page.Address());
    }

    [Fact]
    public async Task While_The_First_Rows_Are_On_Their_Way_It_Still_Says_Loading()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");

        page.HoldRequests();
        page.Show("late");
        page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: {} }));");

        Assert.Single(page.Requests());                                              // asked for once
        Assert.Equal(string.Empty, late.Run("return grid.rangeLabel;").GetString());
        Assert.Equal(string.Empty, late.Run("return grid.recordsLabel;").GetString());

        page.ReleaseRequests();
        Assert.NotEqual(string.Empty, late.Run("return grid.rangeLabel;").GetString());
    }

    [Fact]
    public async Task Saved_Columns_Travel_In_That_Same_Request()
    {
        var storage = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["netgrid:cols:late"] = "[\"total\",\"id\"]",
            ["netgrid:hidden:late"] = "[\"status\"]"
        });
        using var page = await OpenAsync("/multi", new ClientPageOptions { Storage = storage });

        Assert.Empty(page.Requests());                 // a grid that does not wait would refresh here
        page.Show("late");

        var query = QueryOf(Assert.Single(page.Requests()));
        Assert.Equal(["total,id,customer,status"], query["cols"]);
        Assert.Equal(["status"], query["hide"]);
    }

    [Fact]
    public async Task Refresh_Does_Not_Activate_It()
    {
        using var page = await OpenAsync();

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'late' } }));");
        Assert.Empty(page.Requests());

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: {} }));");
        Assert.Empty(LateRows(page));
        Assert.Equal(2, page.Requests().Count);         // `orders` and `tops` did refresh
        Assert.True(page.Grid("late").Run("return grid.pending;").GetBoolean());

        // Once loaded it refreshes like any other.
        page.Show("late");
        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'late' } }));");
        Assert.Equal(2, LateRows(page).Count);
    }

    [Fact]
    public async Task Labels_Are_Empty_While_Pending()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");

        Assert.Equal(string.Empty, late.Run("return grid.recordsLabel;").GetString());
        Assert.Equal(string.Empty, late.Run("return grid.rangeLabel;").GetString());

        page.Show("late");

        Assert.Contains("23", late.Run("return grid.recordsLabel;").GetString(), StringComparison.Ordinal);
        Assert.NotEqual(string.Empty, late.Run("return grid.rangeLabel;").GetString());
    }

    /// <summary>Review focus: the page changes (an htmx swap) before the grid was ever seen.</summary>
    [Fact]
    public async Task Destroyed_Before_Visible_Requests_Nothing()
    {
        using var page = await OpenAsync();
        var late = page.Grid("late");
        Assert.Equal(1, page.Run("return __observers.filter((o) => o.targets.length > 0).length;").GetInt32());

        late.Destroy();

        Assert.Equal(0, page.Run("return __observers.filter((o) => o.targets.length > 0).length;").GetInt32());
        page.Show("late");
        page.Run("document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: { grid: 'late' } }));");
        late.Run("grid.activate();");
        page.RunTimers();

        Assert.Empty(page.Requests());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task The_Observer_Is_Released_Once_It_Loaded()
    {
        using var page = await OpenAsync();

        page.Show("late");

        Assert.Equal(0, page.Run("return __observers.filter((o) => o.targets.length > 0).length;").GetInt32());
    }

    [Fact]
    public async Task Without_IntersectionObserver_It_Loads_At_Once()
    {
        using var page = await OpenAsync("/multi", new ClientPageOptions { IntersectionObserver = false });

        Assert.Single(LateRows(page));
        Assert.False(page.Grid("late").Run("return grid.pending;").GetBoolean());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Activation_Raises_No_State_Event()
    {
        using var page = await OpenAsync("/multi?late.sort=total:desc");
        var late = page.Grid("late");

        page.Show("late");
        Assert.Empty(late.Events(StateEvent));

        // What changes afterwards is announced as always.
        late.Run("await grid.sortBy('id');");
        Assert.Single(late.Events(StateEvent));
    }

    [Fact]
    public async Task A_Change_Made_While_It_Waits_Loads_It()
    {
        // The toolbar of a grid that is not on screen can still be used (a host button, a keyboard user).
        using var page = await OpenAsync();
        var late = page.Grid("late");

        late.Run("await grid.sortBy('total');");

        Assert.Single(LateRows(page));
        Assert.False(late.Run("return grid.pending;").GetBoolean());
        page.Show("late");
        Assert.Single(LateRows(page));
    }

    [Fact]
    public async Task A_Grid_That_Does_Not_Wait_Is_Never_Pending()
    {
        using var page = await OpenAsync();

        Assert.False(page.Grid("orders").Run("return grid.pending;").GetBoolean());
        Assert.NotEqual(string.Empty, page.Grid("orders").Run("return grid.recordsLabel;").GetString());
    }
}
