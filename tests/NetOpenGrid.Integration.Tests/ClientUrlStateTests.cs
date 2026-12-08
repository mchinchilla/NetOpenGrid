using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// Several grids in one page, each with its own part of the address: what each one reads from it when it
/// starts, what it writes, and what it leaves alone (the other grids' parameters and the host page's). The
/// shipped netopengrid.js runs here against a real host (see <see cref="ClientPage"/>).
/// </summary>
public class ClientUrlStateTests : IAsyncLifetime
{
    private const string StateEvent = "netgrid:state";
    private MultiGridHost _host = null!;

    public async Task InitializeAsync() => _host = await MultiGridHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task<ClientPage> OpenAsync(string url, params string[] grids) => ClientPage.OpenAsync(_host.Client, url, grids);

    /// <summary>The address bar as name → values.</summary>
    private static Dictionary<string, string[]> Address(ClientPage page) =>
        QueryHelpers.ParseQuery(page.Address()).ToDictionary(static p => p.Key, static p => p.Value.ToArray()!, StringComparer.Ordinal)!;

    private static Dictionary<string, string[]> QueryOf(string url)
    {
        var cut = url.IndexOf('?', StringComparison.Ordinal);
        return QueryHelpers.ParseQuery(cut < 0 ? string.Empty : url[cut..])
            .ToDictionary(static p => p.Key, static p => p.Value.ToArray()!, StringComparer.Ordinal)!;
    }

    private static void Filter(ClientGrid grid, string field, string value)
    {
        grid.Run($"grid.openFilter('{field}');");
        grid.Run($"grid.listItems.{field}.find((i) => i.value === '{value}').checked = true; await grid.applyFilter();");
    }

    [Fact]
    public async Task Each_Grid_Writes_Its_Own_Parameters()
    {
        using var page = await OpenAsync("/multi", "orders", "tops");

        page.Grid("orders").Run("await grid.sortBy('total');");
        page.Grid("tops").Run("await grid.sortBy('customer'); await grid.go(1);");

        var address = Address(page);
        Assert.Equal(["total:asc"], address["sort"]);
        Assert.Equal(["customer:asc"], address["tops.sort"]);
        Assert.Equal(["2"], address["tops.page"]);
        Assert.DoesNotContain("page", address.Keys);
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task A_Grid_Keeps_The_Others_And_The_Hosts_Parameters()
    {
        using var page = await OpenAsync("/multi?tab=2&tops.q=Ana", "orders", "tops");

        page.Grid("orders").Run("await grid.go(1);");
        var address = Address(page);
        Assert.Equal(["2"], address["tab"]);
        Assert.Equal(["Ana"], address["tops.q"]);
        Assert.Equal(["2"], address["page"]);

        Filter(page.Grid("tops"), "status", "closed");
        address = Address(page);
        Assert.Equal(["2"], address["tab"]);
        Assert.Equal(["2"], address["page"]);
        Assert.Equal(["Ana"], address["tops.q"]);
        Assert.Equal(["status:in:[\"closed\"]"], address["tops.filter"]);
        Assert.DoesNotContain("filter", address.Keys);
        Assert.DoesNotContain("q", address.Keys);
    }

    /// <summary>Writing the address again and again must not pile parameters up.</summary>
    [Fact]
    public async Task Nothing_Is_Repeated_In_The_Address()
    {
        using var page = await OpenAsync("/multi?tab=2", "orders", "tops");
        var orders = page.Grid("orders");
        var tops = page.Grid("tops");

        orders.Run("await grid.sortBy('total');");
        tops.Run("await grid.sortBy('total');");
        orders.Run("await grid.go(1);");
        tops.Run("await grid.go(1);");
        orders.Run("await grid.go(1);");
        tops.Run("await grid.sortBy('total');");          // the other direction, back to its first page

        var address = Address(page);
        Assert.All(address.Values, static values => Assert.Single(values));
        Assert.Equal(["2"], address["tab"]);
        Assert.Equal(["total:asc"], address["sort"]);
        Assert.Equal(["3"], address["page"]);
        Assert.Equal(["total:desc"], address["tops.sort"]);
    }

    /// <summary>Review focus: a parameter of the host that only looks like the grid's.</summary>
    [Fact]
    public async Task A_Host_Parameter_That_Looks_Like_The_Prefix_Is_Left_Alone()
    {
        using var page = await OpenAsync("/multi?tops.tab=x&topsy.sort=total:desc&tops=1", "orders", "tops");
        var tops = page.Grid("tops");

        Assert.Equal("[]", tops.Run("return grid.sorts;").GetRawText());
        Assert.Equal(1, tops.Run("return grid.page;").GetInt32());

        tops.Run("await grid.sortBy('total');");
        page.Grid("orders").Run("await grid.sortBy('total');");

        var address = Address(page);
        Assert.Equal(["x"], address["tops.tab"]);
        Assert.Equal(["total:desc"], address["topsy.sort"]);
        Assert.Equal(["1"], address["tops"]);
        Assert.Equal(["total:asc"], address["tops.sort"]);
    }

    [Fact]
    public async Task Requests_And_The_State_Query_Carry_No_Prefix()
    {
        using var page = await OpenAsync("/multi?tops.sort=total:desc", "orders", "tops");
        var tops = page.Grid("tops");

        tops.Run("await grid.go(1);");
        tops.Run("grid.openFilter('customer');");
        tops.Run("grid.exportAs('csv');");

        var requests = page.Requests();
        Assert.Contains(requests, static url => url.StartsWith("/netgrid/tops/rows?", StringComparison.Ordinal));
        Assert.Contains(requests, static url => url.StartsWith("/netgrid/tops/values?", StringComparison.Ordinal));
        Assert.All(requests, static url => Assert.DoesNotContain("tops.", url, StringComparison.Ordinal));

        var rows = QueryOf(requests.Last(static url => url.Contains("/tops/rows", StringComparison.Ordinal)));
        Assert.Equal(["total:desc"], rows["sort"]);
        Assert.Equal(["2"], rows["page"]);

        var exported = page.Run("return window.location.href;").GetString()!;
        Assert.StartsWith("/netgrid/tops/export?", exported, StringComparison.Ordinal);
        Assert.DoesNotContain("tops.", exported, StringComparison.Ordinal);
        Assert.Equal(["total:desc"], QueryOf(exported)["sort"]);

        var detail = Assert.Single(tops.Events(StateEvent));
        Assert.Equal(["page=2", "pageSize=5", "sort=total%3Adesc"], detail.GetProperty("query").GetString()!.Split('&').Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// What a grid asks its server with: its own state and the host page's parameters, as always, and never
    /// the state of the grid next to it.
    /// </summary>
    [Fact]
    public async Task A_Grids_Requests_Leave_The_Other_Grids_State_Out()
    {
        using var page = await OpenAsync("/multi?tab=2&tops.q=Ana&sort=id:desc&q=Luis", "orders", "tops");

        page.Grid("tops").Run("await grid.sortBy('total');");
        var tops = QueryOf(page.Requests().Last());
        Assert.Equal(["2"], tops["tab"]);                       // the host's: it goes along, as with one grid
        Assert.Equal(["Ana"], tops["q"]);                       // its own search, not the one of `orders`
        Assert.Equal(["total:asc"], tops["sort"]);              // its own sort, not the one of `orders`
        Assert.DoesNotContain(tops.Keys, static key => key.StartsWith("tops.", StringComparison.Ordinal));

        page.Grid("orders").Run("await grid.go(1);");
        var orders = QueryOf(page.Requests().Last());
        Assert.Equal(["2"], orders["tab"]);
        Assert.Equal(["id:desc"], orders["sort"]);
        Assert.Equal(["Luis"], orders["q"]);
        Assert.DoesNotContain(orders.Keys, static key => key.StartsWith("tops.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task State_Event_Names_The_Prefix()
    {
        using var page = await OpenAsync("/multi", "orders", "tops");

        page.Grid("tops").Run("await grid.sortBy('total');");
        page.Grid("orders").Run("await grid.sortBy('total');");

        Assert.Equal("tops", Assert.Single(page.Grid("tops").Events(StateEvent)).GetProperty("urlPrefix").GetString());
        Assert.Equal(JsonValueKind.Null, Assert.Single(page.Grid("orders").Events(StateEvent)).GetProperty("urlPrefix").ValueKind);
    }

    [Fact]
    public async Task Reloading_Restores_Every_Grid()
    {
        var page = await OpenAsync("/multi?tab=2", "orders", "tops");
        try
        {
            page.Grid("orders").Run("await grid.sortBy('total');");
            Filter(page.Grid("orders"), "status", "open");
            page.Grid("orders").Run("await grid.go(1);");

            page.Grid("tops").Run("await grid.sortBy('id'); await grid.sortBy('id');");
            Filter(page.Grid("tops"), "customer", "Eva");
            var ordersRows = page.Grid("orders").Run("return __body.innerHTML;").GetString();
            var topsRows = page.Grid("tops").Run("return __body.innerHTML;").GetString();

            page = await page.ReloadAsync();

            var orders = page.Grid("orders");
            Assert.Equal("[{\"field\":\"total\",\"dir\":\"asc\"}]", orders.Run("return grid.sorts;").GetRawText());
            Assert.Equal("in", orders.Run("return grid.filters.status.op;").GetString());
            Assert.Equal(2, orders.Run("return grid.page;").GetInt32());
            Assert.Equal(ordersRows, orders.Run("return __body.innerHTML;").GetString());

            var tops = page.Grid("tops");
            Assert.Equal("[{\"field\":\"id\",\"dir\":\"desc\"}]", tops.Run("return grid.sorts;").GetRawText());
            Assert.Equal("[\"Eva\"]", tops.Run("return grid.filters.customer.value;").GetString());
            Assert.Equal(1, tops.Run("return grid.page;").GetInt32());
            Assert.Equal(topsRows, tops.Run("return __body.innerHTML;").GetString());
            Assert.False(tops.Run("return 'status' in grid.filters;").GetBoolean());

            // The server painted each grid from its own parameters: nothing is asked again, nothing is announced.
            Assert.Empty(page.Requests());
            Assert.Empty(orders.Events(StateEvent));
            Assert.Empty(tops.Events(StateEvent));
            Assert.Equal(["2"], Address(page)["tab"]);
            Assert.Empty(page.ConsoleErrors());
        }
        finally
        {
            page.Dispose();
        }
    }

    [Fact]
    public async Task A_Root_Grid_Without_Keyset_Leaves_The_Hosts_Cursor()
    {
        // `feed` pages by cursor and keeps it under its prefix; the plain `cursor` here is the host page's.
        using var page = await OpenAsync("/mixed?cursor=host-token", "orders", "feed");

        page.Grid("orders").Run("await grid.sortBy('total');");
        Assert.Equal(["host-token"], Address(page)["cursor"]);

        page.Grid("feed").Run("await grid.go(1);");
        var address = Address(page);
        Assert.Equal(["host-token"], address["cursor"]);
        Assert.NotEmpty(Assert.Single(address["feed.cursor"]));
        Assert.Equal(string.Empty, page.Grid("feed").Run("return grid.cursor === 'host-token' ? 'host' : '';").GetString());

        // The cursor `feed` sends is its own, and the host's does not reach its server as one.
        var rows = QueryOf(page.Requests().Last(static url => url.Contains("/feed/rows", StringComparison.Ordinal)));
        Assert.Equal(address["feed.cursor"], rows["cursor"]);
    }

    [Fact]
    public async Task A_Prefixed_Keyset_Grid_Comes_Back_On_Its_Page()
    {
        var page = await OpenAsync("/mixed", "orders", "feed");
        try
        {
            page.Grid("feed").Run("await grid.go(1);");
            var second = page.Grid("feed").Run("return __body.innerHTML;").GetString();

            page = await page.ReloadAsync();

            Assert.Equal(second, page.Grid("feed").Run("return __body.innerHTML;").GetString());
            Assert.NotEqual(string.Empty, page.Grid("feed").Run("return grid.cursor;").GetString());
            Assert.Empty(page.Requests());
        }
        finally
        {
            page.Dispose();
        }
    }

    // ---- Two grids, one key ------------------------------------------------------------------------

    [Fact]
    public async Task Two_Root_Grids_Are_An_Error_In_The_Console()
    {
        using var page = await OpenAsync("/twins", "orders", "tops");

        var error = Assert.Single(page.ConsoleErrors());
        Assert.Contains("\"orders\"", error, StringComparison.Ordinal);
        Assert.Contains("\"tops\"", error, StringComparison.Ordinal);
        Assert.Contains("WithUrlState", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_Prefix_Is_An_Error()
    {
        using var page = await OpenAsync("/twins-prefixed", "orders", "tops");

        var error = Assert.Single(page.ConsoleErrors());
        Assert.Contains("\"orders\"", error, StringComparison.Ordinal);
        Assert.Contains("\"tops\"", error, StringComparison.Ordinal);
        Assert.Contains("a.page", error, StringComparison.Ordinal);
        Assert.Contains("WithUrlState", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Root_And_Prefixed_Are_Not()
    {
        using var page = await OpenAsync("/multi", "orders", "tops");

        Assert.Empty(page.ConsoleErrors());
        Assert.Equal(["", "tops"], page.Debug().GetProperty("urlKeys").EnumerateArray().Select(static k => k.GetString()!).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task A_Destroyed_Grid_Frees_Its_Key()
    {
        using var page = await OpenAsync("/multi", "orders", "tops");

        page.Grid("tops").Destroy();
        Assert.Equal([""], page.Debug().GetProperty("urlKeys").EnumerateArray().Select(static k => k.GetString()!).ToArray());

        page.Mount(await _host.Client.GetStringAsync("/multi"), "tops");
        Assert.Empty(page.ConsoleErrors());
        Assert.Equal(2, page.Debug().GetProperty("urlKeys").GetArrayLength());
    }

    [Fact]
    public async Task A_Grid_That_Takes_Over_An_Id_Takes_Over_Its_Key_Without_An_Error()
    {
        // An htmx swap: the new grid starts before the old one is destroyed.
        using var page = await OpenAsync("/multi", "orders", "tops");
        var old = page.Grid("tops");

        var fresh = page.Mount(await _host.Client.GetStringAsync("/multi"), "tops");
        old.Run("grid.destroy();");
        fresh.Run("await grid.sortBy('total');");

        Assert.Empty(page.ConsoleErrors());
        Assert.Equal(["total:asc"], Address(page)["tops.sort"]);
        Assert.Equal(2, page.Debug().GetProperty("urlKeys").GetArrayLength());
    }

    // ---- Out of the address ------------------------------------------------------------------------

    [Fact]
    public async Task A_None_Grid_Never_Touches_The_Address()
    {
        using var page = await OpenAsync("/quiet?x=1&sort=total:desc&page=2", "orders", "tops");
        var orders = page.Grid("orders");

        // It read nothing from it…
        Assert.Equal("[]", orders.Run("return grid.sorts;").GetRawText());
        Assert.Equal(1, orders.Run("return grid.page;").GetInt32());

        // …and writes nothing to it.
        orders.Run("await grid.sortBy('id'); await grid.go(1);");
        Assert.Equal("?x=1&sort=total:desc&page=2", page.Address());
        Assert.Empty(page.ConsoleErrors());

        // Its requests carry its own state, not the page's `sort` and `page`.
        var rows = QueryOf(page.Requests().Last());
        Assert.Equal(["id:asc"], rows["sort"]);
        Assert.Equal(["2"], rows["page"]);
        Assert.Equal(["1"], rows["x"]);
    }

    [Fact]
    public async Task A_None_Grid_Still_Raises_State()
    {
        using var page = await OpenAsync("/quiet", "orders", "tops");
        var orders = page.Grid("orders");

        orders.Run("await grid.sortBy('id');");

        var detail = Assert.Single(orders.Events(StateEvent));
        Assert.Equal("pageSize=5&sort=id%3Aasc", detail.GetProperty("query").GetString());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("urlPrefix").ValueKind);
        Assert.Empty(page.Grid("tops").Events(StateEvent));
    }

    [Fact]
    public async Task A_Detail_Fragment_Mounted_In_A_Page_Stays_Out_Of_Its_Address()
    {
        using var page = await OpenAsync("/multi?tab=2", "orders", "tops");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/fragment/feed");
        request.Headers.Add("X-NetGrid-Detail", "true");
        using var response = await _host.Client.SendAsync(request);
        var feed = page.Mount(await response.Content.ReadAsStringAsync(), "feed");

        feed.Run("await grid.go(1);");

        Assert.Equal("?tab=2", page.Address());
        Assert.Single(feed.Events(StateEvent));
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Local_Storage_Stays_Per_Grid_Id()
    {
        using var page = await OpenAsync("/multi", "orders", "tops");

        // The header cells the column chooser counts (the harness has no <thead>).
        page.Grid("tops").Run(
            "const cells = ['id', 'customer', 'status', 'total'].map((field) => ({ dataset: { field }, hidden: false }));" +
            "__root.querySelectorAll = (selector) => (selector === 'thead th[data-field]' ? cells : []);" +
            "await grid.toggleColumn('status');");

        var store = page.Run("return __store;");
        Assert.Equal("[\"status\"]", store.GetProperty("netgrid:hidden:tops").GetString());
        Assert.False(store.TryGetProperty("netgrid:hidden:orders", out _));
        Assert.Equal(["status"], Address(page)["tops.hide"]);
        Assert.False(page.Grid("orders").Run("return grid.isHidden('status');").GetBoolean());
    }
}
