using System.Text.Json;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// Several grids in one page, each with its own part of the address: what the server reads for the first paint
/// of each, what it tells the client (the <c>url</c> of the state block) and what it logs when two of them
/// would write the same parameters.
/// </summary>
public class UrlStateRenderingTests : IAsyncLifetime
{
    private MultiGridHost _host = null!;

    public async Task InitializeAsync() => _host = await MultiGridHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static readonly List<MultiOrder> Orders = MultiGridHost.SeedOrders();

    private static List<long> ByTotalDescending(int page) => Orders
        .OrderByDescending(static o => o.Total)
        .Skip((page - 1) * MultiGridHost.PageSize)
        .Take(MultiGridHost.PageSize)
        .Select(static o => o.Id)
        .ToList();

    private static List<long> ByIdDescending(int page) => Orders
        .OrderByDescending(static o => o.Id)
        .Skip((page - 1) * MultiGridHost.PageSize)
        .Take(MultiGridHost.PageSize)
        .Select(static o => o.Id)
        .ToList();

    private static readonly List<long> FirstPage = [1, 2, 3, 4, 5];

    [Fact]
    public async Task A_Prefixed_Grid_Renders_From_Its_Own_Parameters()
    {
        var html = await _host.Client.GetStringAsync("/multi?tops.sort=total:desc&tops.page=2&sort=id:desc");

        Assert.Equal(ByTotalDescending(2), MultiGridHost.Ids(html, "tops"));
        Assert.Equal(ByIdDescending(1), MultiGridHost.Ids(html, "orders"));
        Assert.Equal(2, GridState.Of(html, "tops").GetProperty("initial").GetProperty("page").GetInt32());
        Assert.Equal(1, GridState.Of(html, "orders").GetProperty("initial").GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task A_Prefixed_Grid_Ignores_Unprefixed_Parameters()
    {
        var html = await _host.Client.GetStringAsync("/multi?sort=total:desc&page=2&filter=status:equals:closed&q=ana");

        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "tops"));
        Assert.Equal(Orders.Count, GridState.Of(html, "tops").GetProperty("initial").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task A_Root_Grid_Ignores_Prefixed_Ones()
    {
        var html = await _host.Client.GetStringAsync("/multi?tops.sort=total:desc&tops.page=2&tops.filter=status:equals:closed&tops.q=ana");

        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "orders"));
        Assert.Equal(Orders.Count, GridState.Of(html, "orders").GetProperty("initial").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Repeated_Prefixed_Parameters_Are_All_Read()
    {
        var html = await _host.Client.GetStringAsync("/multi?tops.filter=status:equals:closed&tops.filter=customer:equals:Ana");

        var expected = Orders.Where(static o => o.Status == "closed" && o.Customer == "Ana").Select(static o => o.Id).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, MultiGridHost.Ids(html, "tops"));
    }

    [Fact]
    public async Task Search_And_Page_Size_Follow_The_Prefix()
    {
        var html = await _host.Client.GetStringAsync("/multi?tops.q=Omar&tops.pageSize=10");

        var expected = Orders.Where(static o => o.Customer == "Omar").Select(static o => o.Id).ToList();
        Assert.True(expected.Count > MultiGridHost.PageSize);
        Assert.Equal(expected, MultiGridHost.Ids(html, "tops"));
    }

    [Fact]
    public async Task Cols_And_Hide_Follow_The_Prefix()
    {
        var html = await _host.Client.GetStringAsync("/multi?tops.cols=total,id&tops.hide=status&cols=status,id&hide=total");

        var tops = Header(html, "tops");
        Assert.Equal(["total", "id", "customer"], tops);

        var orders = Header(html, "orders");
        Assert.Equal(["status", "id", "customer"], orders);
    }

    [Fact]
    public async Task Embed_Is_Read_Without_Prefix()
    {
        var html = await _host.Client.GetStringAsync("/shell/tops?under=tops&embed=1&tops.page=2");

        Assert.Contains("<body class=\"text-neutral-900 antialiased", html, StringComparison.Ordinal);
        Assert.Equal([6, 7, 8, 9, 10], MultiGridHost.Ids(html, "tops"));
        Assert.Equal("tops", GridState.Of(html, "tops").GetProperty("url").GetProperty("prefix").GetString());
    }

    [Fact]
    public async Task State_Block_Carries_The_Mode()
    {
        var html = await _host.Client.GetStringAsync("/multi");

        var tops = GridState.Of(html, "tops");
        Assert.Equal("tops", tops.GetProperty("url").GetProperty("prefix").GetString());
        Assert.False(tops.TryGetProperty("detached", out _));

        var orders = GridState.Of(html, "orders");
        Assert.False(orders.TryGetProperty("url", out _));
        Assert.False(orders.TryGetProperty("detached", out _));
    }

    [Fact]
    public async Task A_Grid_Out_Of_The_Address_Says_So_And_Reads_Nothing()
    {
        var html = await _host.Client.GetStringAsync("/quiet?page=3&sort=total:desc");

        Assert.Equal("none", GridState.Of(html, "orders").GetProperty("url").GetString());
        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "orders"));
    }

    [Fact]
    public async Task The_State_Block_Keeps_Its_Order_Of_Keys()
    {
        // "url" goes with the other optional keys, after "virtual" and before "views".
        var html = await _host.Client.GetStringAsync("/multi");
        var keys = GridState.Of(html, "tops").EnumerateObject().Select(static p => p.Name).ToList();

        Assert.True(keys.IndexOf("virtual") < keys.IndexOf("url"));
        Assert.True(keys.IndexOf("url") < keys.IndexOf("views"));
    }

    [Fact]
    public async Task A_Detail_Request_Renders_None_By_Default()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/fragment/orders?page=3&sort=total:desc");
        request.Headers.Add("X-NetGrid-Detail", "true");
        using var response = await _host.Client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        var state = GridState.Of(html, "orders");
        Assert.Equal("none", state.GetProperty("url").GetString());
        Assert.False(state.TryGetProperty("detached", out _));
        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "orders"));
    }

    [Fact]
    public async Task The_Same_Fragment_Asked_As_A_Page_Is_Root()
    {
        var html = await _host.Client.GetStringAsync("/fragment/orders?page=3");

        Assert.False(GridState.Of(html, "orders").TryGetProperty("url", out _));
        Assert.Equal([11, 12, 13, 14, 15], MultiGridHost.Ids(html, "orders"));
    }

    [Fact]
    public async Task A_Detail_Request_With_A_Prefix_Is_Detached()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/customers/2/lines");
        request.Headers.Add("X-NetGrid-Detail", "true");
        using var response = await _host.Client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();

        var state = GridState.Of(html, "lines");
        Assert.Equal("lines", state.GetProperty("url").GetProperty("prefix").GetString());
        Assert.True(state.GetProperty("detached").GetBoolean());
        Assert.Equal("/customers/2/grids", state.GetProperty("prefix").GetString());

        var expected = MultiGridHost.SeedLines().Where(static l => l.CustomerId == 2).Select(static l => l.Id).Take(3).ToList();
        Assert.Equal(expected, MultiGridHost.Ids(html, "lines"));
    }

    [Fact]
    public async Task A_Prefixed_Grid_In_A_Page_Is_Not_Detached()
    {
        var html = await _host.Client.GetStringAsync("/customers/2/lines?lines.pageSize=10");

        var state = GridState.Of(html, "lines");
        Assert.Equal("lines", state.GetProperty("url").GetProperty("prefix").GetString());
        Assert.False(state.TryGetProperty("detached", out _));
        Assert.Equal(10, MultiGridHost.Ids(html, "lines").Count);
    }

    // ---- Two grids, one key ------------------------------------------------------------------------

    [Fact]
    public async Task Two_Root_Grids_Log_An_Error_And_Still_Render()
    {
        using var response = await _host.Client.GetAsync("/twins");
        var html = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "orders"));
        Assert.Equal(FirstPage, MultiGridHost.Ids(html, "tops"));

        var error = Assert.Single(_host.Log);
        Assert.Contains("'orders'", error, StringComparison.Ordinal);
        Assert.Contains("'tops'", error, StringComparison.Ordinal);
        Assert.Contains("WithUrlState", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_Grids_With_The_Same_Prefix_Log_An_Error()
    {
        using var response = await _host.Client.GetAsync("/twins-prefixed");

        Assert.True(response.IsSuccessStatusCode);
        var error = Assert.Single(_host.Log);
        Assert.Contains("'orders'", error, StringComparison.Ordinal);
        Assert.Contains("'tops'", error, StringComparison.Ordinal);
        Assert.Contains("\"a\"", error, StringComparison.Ordinal);
        Assert.Contains("WithUrlState", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Root_And_Prefixed_Log_Nothing()
    {
        await _host.Client.GetStringAsync("/multi");
        await _host.Client.GetStringAsync("/mixed");

        Assert.Empty(_host.Log);
    }

    [Fact]
    public async Task A_None_Grid_Never_Conflicts()
    {
        await _host.Client.GetStringAsync("/quiet");

        Assert.Empty(_host.Log);
    }

    [Fact]
    public async Task One_Grid_Rendered_Twice_Is_Said_As_That()
    {
        await _host.Client.GetStringAsync("/double");

        var error = Assert.Single(_host.Log);
        Assert.Contains("'orders' is rendered twice", error, StringComparison.Ordinal);
        Assert.DoesNotContain("'orders' and 'orders'", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Each_Request_Is_Checked_On_Its_Own()
    {
        // The same grid in Root on two requests is two pages, not two grids in one.
        await _host.Client.GetStringAsync("/fragment/orders");
        await _host.Client.GetStringAsync("/fragment/orders");

        Assert.Empty(_host.Log);
    }

    [Fact]
    public async Task Data_Endpoints_Take_Unprefixed_Parameters_Only()
    {
        using var prefixed = await _host.Client.GetAsync("/netgrid/tops/rows?tops.page=2&tops.sort=total:desc");
        Assert.Equal(FirstPage, MultiGridHost.Ids("<tbody id=\"tops-body\">" + await prefixed.Content.ReadAsStringAsync() + "</tbody>", "tops"));

        using var plain = await _host.Client.GetAsync("/netgrid/tops/rows?page=2");
        Assert.Equal([6, 7, 8, 9, 10], MultiGridHost.Ids("<tbody id=\"tops-body\">" + await plain.Content.ReadAsStringAsync() + "</tbody>", "tops"));
    }

    /// <summary>The fields of the header cells a grid shows, left to right.</summary>
    private static List<string> Header(string html, string gridId)
    {
        var start = html.IndexOf($"<div id=\"{gridId}\" x-data=", StringComparison.Ordinal);
        var end = html.IndexOf($"<tbody id=\"{gridId}-body\"", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);

        return System.Text.RegularExpressions.Regex.Matches(html[start..end], "<th\\b(?<attrs>[^>]*data-field=\"(?<field>[^\"]+)\"[^>]*)>")
            .Where(static m => !System.Text.RegularExpressions.Regex.IsMatch(m.Groups["attrs"].Value, "(^|\\s)hidden(\\s|=|$)"))
            .Select(static m => m.Groups["field"].Value)
            .ToList();
    }
}
