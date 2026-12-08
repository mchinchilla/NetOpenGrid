using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// <c>netgrid:state</c> (1.7.1): the grid tells the host page when its state changed and it rewrote
/// the address bar, so a host with a filter bar, totals or export links of its own no longer has to
/// wrap <c>history.replaceState</c> to find out.
/// <para>
/// The shipped netopengrid.js runs here against the test host (see <see cref="ClientGrid"/>): each
/// test does what a user does (sort, filter, search, page) and reads the events the grid raised.
/// </para>
/// </summary>
public class ClientStateEventTests : IAsyncLifetime
{
    private const string StateEvent = "netgrid:state";

    private LabelsHost _host = null!;

    public async Task InitializeAsync() => _host = await LabelsHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static Dictionary<string, string[]> Query(string query) =>
        QueryHelpers.ParseQuery(query).ToDictionary(static p => p.Key, static p => p.Value.Select(static v => v ?? string.Empty).ToArray());

    private static Dictionary<string, string[]> Query(JsonElement detail) => Query(detail.GetProperty("query").GetString()!);

    // ---- Not on the first render -----------------------------------------------------------------

    [Theory]
    [InlineData("/page/calls")]
    [InlineData("/page/calls?tab=open&sort=site:asc&filter=site:equals:La%20Ceiba&q=ceiba")]     // a deep link
    [InlineData("/page/calls?cols=site,id&hide=startedAt")]     // a view the grid needs one request to show
    [InlineData("/page/calls?cursor=not-a-cursor")]             // a cursor the server refused: the grid drops it from the URL
    [InlineData("/page/tickets?groupby=status")]
    public async Task The_First_Render_Raises_Nothing(string page)
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, page, page.Contains("tickets", StringComparison.Ordinal) ? "tickets" : "calls");
        grid.RunTimers();

        Assert.Empty(grid.Events(StateEvent));
        Assert.Empty(grid.ConsoleErrors());
    }

    [Fact]
    public async Task A_Refused_Cursor_In_The_Link_Leaves_The_Address_Without_An_Event()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls?tab=open&cursor=not-a-cursor", "calls");

        // The address was rewritten while the grid started (the cursor is gone, the host's own
        // parameter stays), and that is still the first render.
        Assert.DoesNotContain("cursor", grid.Address(), StringComparison.Ordinal);
        Assert.Contains("tab=open", grid.Address(), StringComparison.Ordinal);
        Assert.Empty(grid.Events(StateEvent));
    }

    // ---- Once per change, with the grid's own query ----------------------------------------------

    [Fact]
    public async Task Each_Change_Raises_One_Event_With_The_Grids_Own_Query()
    {
        // "tab" is the host page's own parameter: it stays in the address and never reaches the event.
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls?tab=open", "calls");
        var seen = 0;

        Dictionary<string, string[]> Next()
        {
            var events = grid.Events(StateEvent);
            Assert.Equal(++seen, events.Count);            // exactly one more
            var detail = events[^1];
            Assert.Equal("calls", detail.GetProperty("grid").GetString());

            // The query of the event is the grid's part of the address bar, as it is right now.
            var query = detail.GetProperty("query").GetString()!;
            Assert.Equal("?" + query + "&tab=open", grid.Address());
            var parsed = Query(query);
            Assert.DoesNotContain("tab", parsed.Keys);
            return parsed;
        }

        // Sort from a header.
        grid.Run("await grid.sortBy('site');");
        var q = Next();
        Assert.Equal(["site:asc"], q["sort"]);
        Assert.Equal(["10"], q["pageSize"]);
        Assert.DoesNotContain("filter", q.Keys);

        // Filter from a header: the checklist of the column.
        grid.Run("grid.openFilter('site');");
        grid.Run("grid.listItems.site.find((i) => i.value === 'La Ceiba').checked = true; await grid.applyFilter();");
        q = Next();
        Assert.Equal(["site:in:[\"La Ceiba\"]"], q["filter"]);
        Assert.Equal(["site:asc"], q["sort"]);

        // Quick search.
        grid.Run("grid.q = 'ceiba'; await grid.onSearch();");
        q = Next();
        Assert.Equal(["ceiba"], q["q"]);

        // Next page: keyset, so the position is a cursor.
        grid.Run("await grid.go(1);");
        q = Next();
        Assert.NotEmpty(q["cursor"].Single());
        var cursor = q["cursor"].Single();

        // Another page size: the cursor belonged to the old one and goes away.
        grid.Run("grid.pageSize = 20; await grid.onPageSize();");
        q = Next();
        Assert.Equal(["20"], q["pageSize"]);
        Assert.DoesNotContain("cursor", q.Keys);

        // A chip removed.
        grid.Run("await grid.clearFilter('site');");
        q = Next();
        Assert.DoesNotContain("filter", q.Keys);
        Assert.Equal(["ceiba"], q["q"]);

        // A column hidden: it is in the URL (hide=), so it is a change of state too.
        grid.Run("__root.querySelectorAll = (s) => s.includes('th[data-field]') ? ['id', 'startedAt', 'site'].map((f) => ({ dataset: { field: f }, hidden: false })) : [];");
        grid.Run("await grid.toggleColumn('startedAt');");
        q = Next();
        Assert.Equal(["startedAt"], q["hide"]);

        Assert.NotEmpty(cursor);
        Assert.Empty(grid.ConsoleErrors());
    }

    [Fact]
    public async Task The_Event_Comes_After_The_Address_Is_Rewritten_And_Before_The_Rows_Are_Asked_For()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        // What a host handler would see when the event reaches it.
        grid.Run("""
            window.__atEvent = [];
            __root.dispatchEvent = (e) => { __atEvent.push({ type: e.type, address: window.location.search, requests: __requests.length }); return true; };
            """);
        var before = grid.Requests().Count;
        grid.Run("await grid.sortBy('site');");

        var at = Assert.Single(grid.Run("return __atEvent.filter((e) => e.type === 'netgrid:state');").EnumerateArray());
        Assert.Contains("sort=site%3Aasc", at.GetProperty("address").GetString(), StringComparison.Ordinal);
        Assert.Equal(before, at.GetProperty("requests").GetInt32());
        Assert.Equal(before + 1, grid.Requests().Count);
    }

    [Fact]
    public async Task The_Same_View_Again_Raises_Nothing()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls?filter=site:equals:La%20Ceiba", "calls");
        var before = grid.Requests().Count;

        // The grid's own refresh, and the host asking for fresh rows.
        grid.Run("await grid.refresh(); await grid.refresh();");
        grid.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'calls' } }));");

        Assert.Equal(before + 3, grid.Requests().Count);      // it did ask the server each time
        Assert.Empty(grid.Events(StateEvent));

        // Sorting twice by the same column is two changes: asc, then desc.
        grid.Run("await grid.sortBy('site'); await grid.sortBy('site');");
        var events = grid.Events(StateEvent);
        Assert.Equal(2, events.Count);
        Assert.Equal(["site:asc"], Query(events[0])["sort"]);
        Assert.Equal(["site:desc"], Query(events[1])["sort"]);
    }

    // ---- The state, already taken apart ----------------------------------------------------------

    [Fact]
    public async Task The_Detail_Carries_Filters_Search_Sort_Page_Size_And_Cursor()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");
        var mobile = LabelsHost.Types[0].Id.ToString();
        var landline = LabelsHost.Types[1].Id.ToString();

        grid.Run("grid.openFilter('callType');");
        grid.Run($"for (const i of grid.listItems.callType) i.checked = i.value === '{mobile}' || i.value === '{landline}'; await grid.applyFilter();");
        grid.Run("grid.q = 'ceiba'; await grid.onSearch();");
        grid.Run("await grid.sortBy('site'); await grid.sortBy('site');");
        grid.Run("await grid.go(1);");

        var detail = grid.Events(StateEvent)[^1];

        // The filter says the ids, which is what the URL has: never the names the list showed.
        var filter = Assert.Single(detail.GetProperty("filters").EnumerateArray());
        Assert.Equal("callType", filter.GetProperty("field").GetString());
        Assert.Equal("in", filter.GetProperty("op").GetString());
        Assert.Equal(JsonSerializer.Serialize(new[] { mobile, landline }), filter.GetProperty("value").GetString());
        Assert.Equal([mobile, landline], filter.GetProperty("values").EnumerateArray().Select(static v => v.GetString()));

        Assert.Equal("ceiba", detail.GetProperty("q").GetString());
        var sort = Assert.Single(detail.GetProperty("sort").EnumerateArray());
        Assert.Equal(("site", "desc"), (sort.GetProperty("field").GetString(), sort.GetProperty("dir").GetString()));
        Assert.Equal(10, detail.GetProperty("pageSize").GetInt32());
        Assert.Equal(Query(detail)["cursor"].Single(), detail.GetProperty("cursor").GetString());
        Assert.Empty(detail.GetProperty("groupBy").EnumerateArray());

        // And it agrees with the query next to it.
        var query = Query(detail);
        Assert.Equal([$"callType:in:[\"{mobile}\",\"{landline}\"]"], query["filter"]);
        Assert.Equal(["site:desc"], query["sort"]);
        Assert.Equal(["ceiba"], query["q"]);
    }

    [Fact]
    public async Task A_Grid_That_Pages_By_Number_Says_Its_Page()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/tickets?pageSize=2", "tickets");

        grid.Run("await grid.go(1);");

        var detail = Assert.Single(grid.Events(StateEvent));
        Assert.Equal(2, detail.GetProperty("page").GetInt32());
        Assert.Equal(string.Empty, detail.GetProperty("cursor").GetString());
        Assert.Equal(["2"], Query(detail)["page"]);
    }

    // ---- Inside an iframe --------------------------------------------------------------------------

    [Fact]
    public async Task Inside_An_Iframe_The_Same_Payload_Goes_To_The_Parent()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls?embed=1", "calls", inIframe: true);

        Assert.Empty(grid.Posted());                       // nothing on the first render there either
        grid.Run("await grid.sortBy('site');");

        var detail = Assert.Single(grid.Events(StateEvent));
        var posted = Assert.Single(grid.Posted());

        // Only to a parent of the same origin, as { type, ...detail }.
        Assert.Equal("https://host.test", posted.GetProperty("origin").GetString());
        var data = posted.GetProperty("data");
        Assert.Equal(StateEvent, data.GetProperty("type").GetString());
        foreach (var property in detail.EnumerateObject())
        {
            Assert.Equal(property.Value.GetRawText(), data.GetProperty(property.Name).GetRawText());
        }

        // embed=1 is the host's: it stays in the frame's address and out of the query.
        Assert.Contains("embed=1", grid.Address(), StringComparison.Ordinal);
        Assert.DoesNotContain("embed", Query(detail).Keys);
    }

    [Fact]
    public async Task Outside_An_Iframe_Nothing_Is_Posted()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        grid.Run("await grid.sortBy('site');");

        Assert.Single(grid.Events(StateEvent));
        Assert.Empty(grid.Posted());
    }

    // ---- Edges -------------------------------------------------------------------------------------

    [Fact]
    public async Task A_Grid_Started_Again_Does_Not_Announce_Its_First_Render()
    {
        // An htmx swap takes the grid away (destroy) and a new one starts on the next page.
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/calls", ["calls"]);
        var first = page.Grid("calls");
        first.Run("await grid.sortBy('site');");
        Assert.Single(first.Events(StateEvent));

        const string next = "/page/calls?filter=site:equals:La%20Ceiba";
        first.Destroy();
        page.Run("window.location.search = '?filter=site:equals:La%20Ceiba';");
        var grid = page.Mount(await _host.Client.GetStringAsync(next), "calls");
        page.RunTimers();
        Assert.Empty(grid.Events(StateEvent));

        grid.Run("await grid.clearFilter('site');");
        var detail = Assert.Single(grid.Events(StateEvent));
        Assert.DoesNotContain("filter", Query(detail).Keys);
    }

    [Fact]
    public async Task A_Cursor_The_Server_Refuses_Is_Followed_By_Where_The_Grid_Really_Is()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        // The page on screen offers this cursor; by the time it is used the server no longer takes it.
        grid.Run("grid.meta.keyset.next = 'not-a-cursor'; grid.meta.keyset.hasNext = true; await grid.go(1);");

        // Two rewrites of the address, two events: the cursor asked for, then the first page the
        // server answered with. The last event always says what the address bar says.
        var events = grid.Events(StateEvent);
        Assert.Equal(2, events.Count);
        Assert.Equal(["not-a-cursor"], Query(events[0])["cursor"]);
        Assert.DoesNotContain("cursor", Query(events[1]).Keys);
        Assert.Equal("?" + events[1].GetProperty("query").GetString(), grid.Address());
    }
}
