using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// Master and detail: a grid whose rows open their detail in an element of the page
/// (<c>WithRowDetail(url, target)</c>), and the grid that detail holds. One row is active at a time; the
/// detail grid is a grid like any other, started from the fragment the master put in the panel. The shipped
/// netopengrid.js runs here against a real host (see <see cref="ClientPage"/>).
/// </summary>
public class ClientDetailPanelTests : IAsyncLifetime
{
    private const string DetailEvent = "netgrid:detail";
    private const string StateEvent = "netgrid:state";
    private const string Panel = MultiGridHost.PanelId;
    private MultiGridHost _host = null!;

    public async Task InitializeAsync() => _host = await MultiGridHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private Task<ClientPage> OpenAsync(string url = "/summary", string grid = "customers") =>
        ClientPage.OpenAsync(_host.Client, url, [grid]);

    private static Dictionary<string, string[]> Address(ClientPage page) =>
        QueryHelpers.ParseQuery(page.Address()).ToDictionary(static p => p.Key, static p => p.Value.ToArray()!, StringComparer.Ordinal)!;

    private static Dictionary<string, string[]> QueryOf(string url)
    {
        var cut = url.IndexOf('?', StringComparison.Ordinal);
        return QueryHelpers.ParseQuery(cut < 0 ? string.Empty : url[cut..])
            .ToDictionary(static p => p.Key, static p => p.Value.ToArray()!, StringComparer.Ordinal)!;
    }

    /// <summary>The user activates the row of a customer: its expander, a click on the row, or Enter on it.</summary>
    private static void Activate(ClientGrid master, int customer) => master.Run(
        $"grid.toggleDetail(__body.querySelectorAll('tr[data-detail]').find((r) => r.dataset.detail.includes('/{customer}/')));");

    /// <summary>The customers whose row is marked as the active one.</summary>
    private static string[] Active(ClientGrid master) => master
        .Run("return __body.querySelectorAll('tr[data-detail]').filter((r) => r.hasAttribute('data-detail-active')).map((r) => r.dataset.id);")
        .EnumerateArray().Select(static id => id.GetString()!).ToArray();

    private static string[] Expanded(ClientGrid master) => master
        .Run("return __body.querySelectorAll('tr[data-detail]').filter((r) => r.querySelector('[data-detail-toggle]').getAttribute('aria-expanded') === 'true').map((r) => r.dataset.id);")
        .EnumerateArray().Select(static id => id.GetString()!).ToArray();

    private static List<string> To(ClientPage page, string url) =>
        page.Requests().Where(u => u == url || u.StartsWith(url + "?", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task Activating_A_Row_Fills_The_Panel()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, 1);

        Assert.Equal(["/customers/1/lines"], page.Requests());
        Assert.Equal(["true"], page.RequestHeader("/customers/1/lines", "X-NetGrid-Detail"));
        Assert.Contains("<div id=\"lines\" x-data=\"netgrid('lines')\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.Equal(["1"], Active(master));
        Assert.Equal(["1"], Expanded(master));

        var detail = Assert.Single(master.Events(DetailEvent));
        Assert.Equal("customers", detail.GetProperty("grid").GetString());
        Assert.Equal("/customers/1/lines", detail.GetProperty("url").GetString());
        Assert.Equal("1", detail.GetProperty("key").GetString());
        Assert.True(detail.GetProperty("open").GetBoolean());

        // Nothing was put under the row.
        Assert.Equal(0, master.Run("return __body.querySelectorAll('tr[data-detail-row]').length;").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }

    /// <summary>
    /// The three ways in, through the handlers the body delegates to and not through toggleDetail: a click on the
    /// expander, a click anywhere else on the row, and Enter on one of its cells (which clicks the expander).
    /// </summary>
    [Theory]
    [InlineData("expander")]
    [InlineData("row")]
    [InlineData("enter")]
    public async Task A_Click_Or_Enter_On_The_Row_Activates_It(string how)
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        master.Run($$"""
            const rows = __body.querySelectorAll('tr[data-detail]');
            const row = rows.find((r) => r.dataset.detail.includes('/2/'));
            const toggle = row.querySelector('[data-detail-toggle]');
            const up = (s) => s === 'tr[data-detail-row]' ? null : s.startsWith('tr') ? row : null;      // not inside an open detail
            toggle.closest = (s) => s.includes('data-detail-toggle') ? toggle : up(s);
            toggle.click = () => grid.onRowClick({ type: 'click', button: 0, target: toggle });
            const cell = {
              parentElement: row,
              closest: (s) => s === 'td' ? cell : up(s),
              querySelectorAll: () => [],
              getClientRects: () => [{}],
              focus() {}
            };
            row.cells = [cell];
            const find = row.querySelector.bind(row);
            row.querySelector = (s) => s === '[aria-expanded]' ? toggle : find(s);
            __body.rows = rows;

            window.getSelection ??= () => ({ toString: () => '' });      // no text is selected
            const how = '{{how}}';
            if (how === 'expander') toggle.click();
            else if (how === 'row') grid.onRowClick({ type: 'click', button: 0, target: cell });
            else await grid.onBodyKeydown({ key: 'Enter', target: cell, preventDefault() {} });
            """);

        Assert.Equal(["/customers/2/lines"], page.Requests());
        Assert.Equal(["2"], Active(master));
        Assert.Contains("\"prefix\":\"/customers/2/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.True(Assert.Single(master.Events(DetailEvent)).GetProperty("open").GetBoolean());
    }

    [Fact]
    public async Task The_Detail_Grid_Is_A_Grid_Like_Any_Other()
    {
        using var page = await OpenAsync();
        Activate(page.Grid("customers"), 2);

        var lines = Assert.Single(page.MountInserted(Panel));
        Assert.Equal("lines", lines.Id);
        Assert.Equal("prefixed", lines.Run("return grid.urlMode;").GetString());
        Assert.Empty(To(page, "/customers/2/grids/lines/rows"));       // nothing of its own in the address: no request

        lines.Run("await grid.go(1);");

        var expected = MultiGridHost.SeedLines().Where(static l => l.CustomerId == 2).Skip(3).Take(3).Select(static l => l.Id).ToList();
        Assert.Equal(expected, MultiGridHost.Ids("<tbody id=\"lines-body\">" + lines.Run("return __body.innerHTML;").GetString() + "</tbody>", "lines"));
        Assert.NotEmpty(Assert.Single(Address(page)["lines.cursor"]));
        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);
        Assert.Equal(2, page.Debug().GetProperty("instances").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Activating_Another_Row_Replaces_It()
    {
        using var page = await OpenAsync("/summary?tab=1");
        var master = page.Grid("customers");
        Activate(master, 1);
        var lines = Assert.Single(page.MountInserted(Panel));
        lines.Run("await grid.go(1);");
        Assert.Contains("lines.cursor", Address(page).Keys);

        page.HoldRequests();
        lines.Run("grid.refresh();");                                 // the detail grid has a request in flight
        Activate(master, 2);

        // The grid of the first customer is gone before the second one's arrives: its request, its place in the
        // address, its instance.
        Assert.Contains(page.Cancelled(), static url => url.StartsWith("/customers/1/grids/lines/rows", StringComparison.Ordinal));
        Assert.DoesNotContain(Address(page).Keys, static key => key.StartsWith("lines.", StringComparison.Ordinal));
        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);
        Assert.Equal(["1"], Address(page)["tab"]);
        Assert.Equal(1, page.Debug().GetProperty("instances").GetInt32());
        Assert.Equal(["2"], Active(master));
        Assert.Equal(["2"], Expanded(master));

        page.ReleaseRequests();

        Assert.Contains("\"prefix\":\"/customers/2/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.DoesNotContain("/customers/1/grids", page.ElementHtml(Panel), StringComparison.Ordinal);

        // The Alpine destroy of the old grid, whenever it comes, changes nothing.
        lines.Run("grid.destroy();");
        var fresh = Assert.Single(page.MountInserted(Panel));
        Assert.Equal(string.Empty, fresh.Run("return grid.cursor;").GetString());      // it starts clean
        Assert.Equal(2, page.Debug().GetProperty("instances").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Activating_The_Same_Row_Closes_It()
    {
        using var page = await OpenAsync("/summary?tab=1");
        var master = page.Grid("customers");
        Activate(master, 3);
        var lines = Assert.Single(page.MountInserted(Panel));
        lines.Run("await grid.go(1);");

        Activate(master, 3);

        Assert.Equal(string.Empty, page.ElementHtml(Panel));
        Assert.Equal(string.Empty, page.ElementText(Panel));
        Assert.Empty(Active(master));
        Assert.Empty(Expanded(master));
        Assert.Equal(["pageSize", "tab"], Address(page).Keys.Order(StringComparer.Ordinal).ToArray());   // neither `detail` nor the detail grid's state
        Assert.Equal(1, page.Debug().GetProperty("instances").GetInt32());

        var events = master.Events(DetailEvent);
        Assert.Equal(2, events.Count);
        Assert.False(events[1].GetProperty("open").GetBoolean());
        Assert.Equal("/customers/3/lines", events[1].GetProperty("url").GetString());
        Assert.Equal("3", events[1].GetProperty("key").GetString());
    }

    /// <summary>The event names the row by the grid's row key, also for a row the user cannot select.</summary>
    [Fact]
    public async Task The_Event_Carries_The_Row_Key_Of_A_Row_That_Cannot_Be_Selected()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, MultiGridHost.UnselectableCustomer);

        Assert.Equal(
            MultiGridHost.UnselectableCustomer.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Assert.Single(master.Events(DetailEvent)).GetProperty("key").GetString());
    }

    /// <summary>Review focus: the user goes down the rows faster than the server answers.</summary>
    [Fact]
    public async Task Fast_Switching_Lands_Only_The_Last()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        page.HoldRequests();
        Activate(master, 1);
        Activate(master, 2);
        Activate(master, 3);
        page.ReleaseRequests();

        Assert.Equal(["/customers/1/lines", "/customers/2/lines"], page.Cancelled());
        Assert.Contains("\"prefix\":\"/customers/3/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.Equal(["3"], Active(master));
        Assert.Equal(["/customers/3/lines"], Address(page)["detail"]);
        Assert.Empty(page.ConsoleErrors());                           // a cancelled request is not an error
    }

    [Fact]
    public async Task A_Late_Answer_Does_Not_Fill_A_Panel_That_Was_Closed()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        page.HoldRequests();
        Activate(master, 1);
        Activate(master, 1);
        page.ReleaseRequests();

        Assert.Equal(["/customers/1/lines"], page.Cancelled());
        Assert.Equal(string.Empty, page.ElementHtml(Panel));
        Assert.Equal(string.Empty, page.ElementText(Panel));
    }

    [Fact]
    public async Task The_Address_Keeps_The_Active_Row()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, 2);
        Assert.Contains("detail=%2Fcustomers%2F2%2Flines", page.Address(), StringComparison.Ordinal);
        Assert.Empty(master.Events(StateEvent));                      // the grid's state did not change

        // `detail` is the address's only: no request, export or event of the grid carries it.
        master.Run("await grid.sortBy('name');");
        master.Run("grid.openFilter('city');");
        master.Run("grid.exportAs('csv');");

        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);
        Assert.Equal(["name:asc"], Address(page)["sort"]);
        Assert.All(page.Requests().Where(static url => url.StartsWith("/netgrid/customers/", StringComparison.Ordinal)),
            static url => Assert.DoesNotContain("detail", QueryOf(url).Keys));
        Assert.DoesNotContain("detail", QueryOf(page.Run("return window.location.href;").GetString()!).Keys);
        Assert.Equal("pageSize=25&sort=name%3Aasc", Assert.Single(master.Events(StateEvent)).GetProperty("query").GetString());
    }

    [Fact]
    public async Task A_Prefixed_Master_Keeps_It_Under_Its_Prefix()
    {
        var page = await OpenAsync("/summary-prefixed?detail=host");
        try
        {
            Activate(page.Grid("customers"), 2);
            Assert.Equal(["/customers/2/lines"], Address(page)["c.detail"]);
            Assert.Equal(["host"], Address(page)["detail"]);          // the plain one is the host page's

            page = await page.ReloadAsync();

            Assert.Equal(["/customers/2/lines"], page.Requests());
            Assert.Equal(["2"], Active(page.Grid("customers")));
            Assert.Equal(["host"], Address(page)["detail"]);
        }
        finally
        {
            page.Dispose();
        }
    }

    [Fact]
    public async Task Reloading_Reopens_It_And_Restores_The_Detail_Grid()
    {
        var page = await OpenAsync();
        try
        {
            Activate(page.Grid("customers"), 2);
            var lines = Assert.Single(page.MountInserted(Panel));
            lines.Run("await grid.go(1);");
            var second = lines.Run("return __body.innerHTML;").GetString();

            page = await page.ReloadAsync();
            var master = page.Grid("customers");

            // The master asks for the fragment of the row the address names, as a click on it would.
            Assert.Equal(["/customers/2/lines"], page.Requests());
            Assert.Equal(["true"], page.RequestHeader("/customers/2/lines", "X-NetGrid-Detail"));
            Assert.Equal(["2"], Active(master));
            Assert.Equal(["2"], Expanded(master));
            Assert.Empty(master.Events(DetailEvent));                 // restoring is not the user opening it

            // The fragment was rendered without the page's address: the detail grid applies what is there for it.
            lines = Assert.Single(page.MountInserted(Panel));
            var rows = Assert.Single(To(page, "/customers/2/grids/lines/rows"));
            Assert.NotEmpty(Assert.Single(QueryOf(rows)["cursor"]));
            Assert.Equal(second, lines.Run("return __body.innerHTML;").GetString());
            Assert.Empty(lines.Events(StateEvent));
            Assert.Empty(page.ConsoleErrors());
        }
        finally
        {
            page.Dispose();
        }
    }

    [Fact]
    public async Task Restoring_Leaves_The_Address_As_It_Was()
    {
        using var page = await OpenAsync("/summary?tab=1&detail=%2Fcustomers%2F2%2Flines");

        Assert.Equal(["2"], Active(page.Grid("customers")));
        Assert.Equal("?tab=1&detail=%2Fcustomers%2F2%2Flines", page.Address());
    }

    /// <summary>
    /// A grid with a saved column preference asks for its rows again as it starts, and that writes the address:
    /// the active row must still be there, and open.
    /// </summary>
    [Theory]
    [InlineData("netgrid:hidden:customers", "[\"city\"]")]
    [InlineData("netgrid:cols:customers", "[\"city\",\"id\",\"name\"]")]
    public async Task A_Saved_Column_Preference_Does_Not_Lose_The_Active_Row(string key, string value)
    {
        var storage = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value });
        using var page = await ClientPage.OpenAsync(
            _host.Client, "/summary?detail=%2Fcustomers%2F2%2Flines&lines.sort=amount:desc", ["customers"],
            new ClientPageOptions { Storage = storage });
        var master = page.Grid("customers");

        Assert.Single(To(page, "/netgrid/customers/rows"));
        Assert.Single(To(page, "/customers/2/lines"));
        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);
        Assert.Equal(["amount:desc"], Address(page)["lines.sort"]);
        Assert.Equal(["2"], Active(master));
        Assert.Contains("\"prefix\":\"/customers/2/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.Empty(master.Events(DetailEvent));
    }

    /// <summary>
    /// What the address kept for the detail grid of a row belongs to that row: the detail of another one starts
    /// without it, also when the grid that wrote it is no longer there to take it away.
    /// </summary>
    [Fact]
    public async Task Another_Row_Starts_Without_What_The_Address_Had_For_The_Previous_Detail()
    {
        using var page = await OpenAsync("/summary?tab=1&detail=%2Fcustomers%2F99%2Flines&lines.sort=amount:desc&lines.pageSize=3&lines.tab=x");
        Assert.DoesNotContain("detail", Address(page).Keys);

        Activate(page.Grid("customers"), 1);
        var lines = Assert.Single(page.MountInserted(Panel));

        Assert.Empty(To(page, "/customers/1/grids/lines/rows"));
        Assert.Empty(lines.Run("return grid.sorts;").EnumerateArray());
        Assert.DoesNotContain("lines.sort", Address(page).Keys);
        Assert.DoesNotContain("lines.pageSize", Address(page).Keys);
        Assert.Equal(["x"], Address(page)["lines.tab"]);              // not a grid parameter: the host page's
        Assert.Equal(["1"], Address(page)["tab"]);
    }

    [Fact]
    public async Task Back_To_The_First_Row_Before_Anything_Arrives()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        // In one go, as a script of the page would do it: nothing of the first request has been settled yet when
        // the same row is asked for again.
        page.HoldRequests();
        master.Run("""
            const row = (n) => __body.querySelectorAll('tr[data-detail]').find((r) => r.dataset.detail.includes(`/${n}/`));
            grid.toggleDetail(row(1)); grid.toggleDetail(row(2)); grid.toggleDetail(row(1));
            """);
        page.ReleaseRequests();

        Assert.Equal(["/customers/1/lines", "/customers/2/lines"], page.Cancelled());
        Assert.Equal(2, To(page, "/customers/1/lines").Count);
        Assert.Contains("\"prefix\":\"/customers/1/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
        Assert.Equal(["1"], Active(master));
    }

    /// <summary>htmx replaces the master alone: the panel, and the grid in it, are not the master's to restart.</summary>
    [Fact]
    public async Task Replacing_The_Master_Keeps_The_Detail_Grid()
    {
        using var page = await OpenAsync();
        Activate(page.Grid("customers"), 2);
        var lines = Assert.Single(page.MountInserted(Panel));
        lines.Run("await grid.go(1);");
        var cursor = Address(page)["lines.cursor"];
        var panel = page.ElementHtml(Panel);

        var master = page.Mount(await _host.Client.GetStringAsync("/summary"), "customers");

        Assert.Single(To(page, "/customers/2/lines"));
        Assert.Equal(panel, page.ElementHtml(Panel));
        Assert.Equal(cursor, Address(page)["lines.cursor"]);
        Assert.Equal(["2"], Active(master));
        Assert.Equal(2, page.Debug().GetProperty("instances").GetInt32());
        Assert.Empty(page.ConsoleErrors());

        // And it is the master's again: the same row closes it.
        Activate(master, 2);
        Assert.Equal(string.Empty, page.ElementHtml(Panel));
        Assert.DoesNotContain(Address(page).Keys, static k => k.StartsWith("lines.", StringComparison.Ordinal) || k == "detail");
    }

    /// <summary>
    /// Review focus: what is fetched and put in the page always comes from a row the server rendered, never from
    /// the address. A link made by hand cannot make the page load another URL.
    /// </summary>
    [Theory]
    [InlineData("/evil")]
    [InlineData("/customers/99/lines")]
    [InlineData("https://elsewhere.example/x")]
    [InlineData("/customers/2/lines?x=1")]
    public async Task A_Detail_No_Row_Has_Is_Dropped(string url)
    {
        using var page = await OpenAsync("/summary?tab=1&detail=" + Uri.EscapeDataString(url));
        var master = page.Grid("customers");

        Assert.Empty(page.Requests());
        Assert.DoesNotContain("detail", Address(page).Keys);
        Assert.Equal(["1"], Address(page)["tab"]);
        Assert.DoesNotContain(url, Uri.UnescapeDataString(page.Address()), StringComparison.Ordinal);
        Assert.Empty(Active(master));
        Assert.Equal(string.Empty, page.ElementHtml(Panel));
        Assert.Empty(master.Events(DetailEvent));
        Assert.Empty(master.Events(StateEvent));
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Sorting_The_Master_Keeps_The_Panel_And_Marks_The_Row_Again()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");
        Activate(master, 2);
        var panel = page.ElementHtml(Panel);

        master.Run("await grid.sortBy('name'); await grid.sortBy('name');");

        Assert.Equal(panel, page.ElementHtml(Panel));
        Assert.Single(To(page, "/customers/2/lines"));
        Assert.Equal(["2"], Active(master));
        Assert.Equal(["2"], Expanded(master));
        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);
    }

    [Fact]
    public async Task When_The_Row_Leaves_The_Page_The_Panel_Stays()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");
        Activate(master, 2);
        var panel = page.ElementHtml(Panel);

        master.Run("grid.filters.city = { op: 'equals', value: 'Cusco' }; await grid.refresh();");

        Assert.Empty(Active(master));
        Assert.Equal(panel, page.ElementHtml(Panel));
        Assert.Equal(["/customers/2/lines"], Address(page)["detail"]);

        // Back in the rows, it is marked again without another request.
        master.Run("await grid.clearFilter('city');");
        Assert.Equal(["2"], Active(master));
        Assert.Single(To(page, "/customers/2/lines"));
    }

    [Fact]
    public async Task A_Failed_Load_Offers_Retry_In_The_Panel()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, 5);                                          // her detail URL answers 404

        Assert.Single(To(page, "/customers/5/broken"));
        Assert.Contains("Retry", page.ElementText(Panel), StringComparison.Ordinal);
        Assert.Equal("alert", page.Run($"return __els['{Panel}'].__kids[0].getAttribute('role');").GetString());
        Assert.Equal(["5"], Active(master));

        page.Run($"__els['{Panel}'].__kids[0].__kids.find((k) => k.hasAttribute && k.hasAttribute('data-detail-retry')).__fire('click', {{}});");

        Assert.Equal(2, To(page, "/customers/5/broken").Count);
        Assert.Contains("Retry", page.ElementText(Panel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task While_It_Loads_The_Panel_Says_So()
    {
        using var page = await OpenAsync();

        page.HoldRequests();
        Activate(page.Grid("customers"), 1);

        Assert.Equal("status", page.Run($"return __els['{Panel}'].__kids[0].getAttribute('role');").GetString());
        Assert.NotEqual(string.Empty, page.ElementText(Panel));
        page.ReleaseRequests();
        Assert.Equal(string.Empty, page.ElementText(Panel));
        Assert.NotEqual(string.Empty, page.ElementHtml(Panel));
    }

    [Fact]
    public async Task Reopening_A_Row_Uses_The_Fragment_It_Already_Has()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, 1);
        Activate(master, 2);
        Activate(master, 1);

        Assert.Single(To(page, "/customers/1/lines"));
        Assert.Contains("\"prefix\":\"/customers/1/grids\"", page.ElementHtml(Panel), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Host_Refresh_Of_The_Master_Leaves_The_Panel()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");
        Activate(master, 1);
        var panel = page.ElementHtml(Panel);

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'customers' } }));");

        Assert.Single(To(page, "/netgrid/customers/rows"));
        Assert.Single(To(page, "/customers/1/lines"));                // the panel was not asked for again
        Assert.Equal(panel, page.ElementHtml(Panel));
        Assert.Equal(["1"], Active(master));

        // The fragments it had were dropped: the data changed, so the next time the row opens it is fetched again.
        Activate(master, 1);
        Activate(master, 1);
        Assert.Equal(2, To(page, "/customers/1/lines").Count);
    }

    [Fact]
    public async Task A_Refresh_For_Every_Grid_Reaches_The_Detail_Grid_And_Keeps_Its_State()
    {
        using var page = await OpenAsync();
        Activate(page.Grid("customers"), 2);
        var lines = Assert.Single(page.MountInserted(Panel));
        lines.Run("await grid.go(1);");
        var second = lines.Run("return __body.innerHTML;").GetString();

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: {} }));");

        Assert.Equal(2, To(page, "/customers/2/grids/lines/rows").Count);
        Assert.Equal(second, lines.Run("return __body.innerHTML;").GetString());
        Assert.NotEqual(string.Empty, page.ElementHtml(Panel));
    }

    [Fact]
    public async Task A_Missing_Target_Is_An_Error_In_The_Console()
    {
        using var page = await OpenAsync("/summary-missing");
        var master = page.Grid("customers");

        Activate(master, 1);

        var error = Assert.Single(page.ConsoleErrors());
        Assert.Contains("\"customers\"", error, StringComparison.Ordinal);
        Assert.Contains("#" + Panel, error, StringComparison.Ordinal);
        Assert.Empty(page.Requests());
        Assert.Empty(Active(master));
        Assert.Empty(master.Events(DetailEvent));
        Assert.Equal(string.Empty, page.Address());
    }

    [Fact]
    public async Task Each_Parent_Uses_Its_Own_Endpoints()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        Activate(master, 1);
        Assert.Single(page.MountInserted(Panel)).Run("await grid.refresh();");
        Activate(master, 2);
        Assert.Single(page.MountInserted(Panel)).Run("await grid.refresh();");

        var rows = page.Requests().Where(static url => url.Contains("/lines/rows", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, rows.Count);
        Assert.StartsWith("/customers/1/grids/lines/rows", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("/customers/2/grids/lines/rows", rows[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Destroying_The_Master_Cancels_Its_Detail()
    {
        using var page = await OpenAsync();
        var master = page.Grid("customers");

        page.HoldRequests();
        Activate(master, 1);
        master.Destroy();
        page.ReleaseRequests();

        Assert.Equal(["/customers/1/lines"], page.Cancelled());
        Assert.Empty(page.ConsoleErrors());
    }

    // ---- The detail in a row, as before ------------------------------------------------------------

    [Fact]
    public async Task A_Grid_Without_A_Target_Does_Not_Claim_Detail()
    {
        using var page = await OpenAsync("/inline?detail=x", "inline");
        var grid = page.Grid("inline");

        grid.Run("grid.toggleDetail(__body.querySelectorAll('tr[data-detail]')[0]);");
        grid.Run("await grid.sortBy('name');");

        Assert.Equal(["x"], Address(page)["detail"]);                 // the host page's: left as it was
        Assert.Equal(["x"], QueryOf(page.Requests().Last())["detail"]);
    }

    [Fact]
    public async Task Row_Detail_Without_A_Target_Works_As_Before()
    {
        using var page = await OpenAsync("/inline", "inline");
        var grid = page.Grid("inline");

        grid.Run("const rows = __body.querySelectorAll('tr[data-detail]'); grid.toggleDetail(rows[0]); grid.toggleDetail(rows[1]);");

        // Several rows open at once, each with its fragment in a row underneath.
        Assert.Equal(["/customers/1/lines", "/customers/2/lines"], page.Requests());
        Assert.Equal(2, grid.Run("return __body.querySelectorAll('tr[data-detail-row]').length;").GetInt32());
        Assert.Equal(2, grid.Run("return __body.querySelectorAll('tr[data-detail-row]').filter((r) => r.querySelector('.ng-detail-panel').innerHTML.includes('netgrid(')).length;").GetInt32());
        Assert.Equal(0, grid.Run("return __body.querySelectorAll('tr[data-detail]').filter((r) => r.hasAttribute('data-detail-active')).length;").GetInt32());
        Assert.Empty(grid.Events(DetailEvent));
        Assert.Equal(string.Empty, page.Address());

        grid.Run("grid.toggleDetail(__body.querySelectorAll('tr[data-detail]')[0]);");
        Assert.Equal(1, grid.Run("return __body.querySelectorAll('tr[data-detail-row]').length;").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }
}
