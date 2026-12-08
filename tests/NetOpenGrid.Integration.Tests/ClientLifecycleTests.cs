using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// What a grid leaves behind when its tree leaves the document (an htmx swap, a detail panel that is replaced):
/// nothing. Its requests in flight are cancelled, what arrives late touches nothing, and a new grid with the
/// same id that started meanwhile is left alone. The shipped netopengrid.js runs here (see <see cref="ClientPage"/>).
/// </summary>
public class ClientReplacementTests : IAsyncLifetime
{
    private MultiGridHost _host = null!;

    public async Task InitializeAsync() => _host = await MultiGridHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    /// <summary>
    /// A grid replaced by another of the same id (an htmx swap) starts with nothing selected. The page was last told
    /// of two selected rows: it is told they are gone.
    /// </summary>
    [Fact]
    public async Task A_Replaced_Grid_Says_Its_Selection_Is_Gone()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/summary", ["customers"]);
        var old = page.Grid("customers");
        old.Run("grid.toggleSelection('1'); grid.toggleSelection('2'); grid.syncSelection();");
        Assert.Equal(2, old.Events("netgrid:selection").Last().GetProperty("count").GetInt32());

        old.Destroy();
        var fresh = page.Mount(await _host.Client.GetStringAsync("/summary"), "customers");

        var gone = Assert.Single(fresh.Events("netgrid:selection"));
        Assert.Equal(0, gone.GetProperty("count").GetInt32());
        Assert.Equal("customers", gone.GetProperty("grid").GetString());
    }

    [Fact]
    public async Task A_Grid_That_Never_Had_A_Selection_Says_Nothing_When_It_Starts_Again()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/summary", ["customers"]);
        page.Grid("customers").Destroy();

        var fresh = page.Mount(await _host.Client.GetStringAsync("/summary"), "customers");

        Assert.Empty(fresh.Events("netgrid:selection"));
    }

    /// <summary>Two grids on the same parameters is an error of the page; when one goes, the other has them.</summary>
    [Fact]
    public async Task When_A_Twin_Goes_The_Other_Has_The_Key()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/twins", ["orders", "tops"]);
        Assert.Single(page.ConsoleErrors());

        page.Grid("orders").Destroy();

        Assert.Equal([""], page.Debug().GetProperty("urlKeys").EnumerateArray().Select(static k => k.GetString()!).ToArray());
        Assert.Equal(1, page.Debug().GetProperty("instances").GetInt32());
    }
}

public class ClientLifecycleTests : IAsyncLifetime
{
    private const string StateEvent = "netgrid:state";
    private LabelsHost _host = null!;

    public async Task InitializeAsync() => _host = await LabelsHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    [Fact]
    public async Task Destroy_Aborts_The_Rows_Request()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);
        var grid = page.Grid("tickets");
        var before = grid.Run("return __body.innerHTML;").GetString();

        page.HoldRequests();
        grid.Run("grid.sortBy('status');");                       // in flight
        grid.Destroy();
        page.ReleaseRequests();

        Assert.Contains(page.Cancelled(), url => url.Contains("/tickets/rows", StringComparison.Ordinal));
        Assert.Equal(before, grid.Run("return __body.innerHTML;").GetString());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Destroy_Aborts_The_Value_List_Request()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/calls", ["calls"]);
        var grid = page.Grid("calls");

        page.HoldRequests();
        grid.Run("grid.openFilter('site');");                     // the list of values, in flight
        grid.Destroy();
        page.ReleaseRequests();

        Assert.Contains(page.Cancelled(), url => url.Contains("/calls/values", StringComparison.Ordinal));
        Assert.Equal("null", grid.Run("return grid.listItems.site;").GetRawText());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task A_Value_List_Still_Loads_On_A_Live_Grid()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/calls", ["calls"]);
        var grid = page.Grid("calls");

        page.HoldRequests();
        grid.Run("grid.openFilter('site');");
        page.ReleaseRequests();

        Assert.Empty(page.Cancelled());
        Assert.Equal(LabelsHost.Sites.Length, grid.Run("return grid.listItems.site.length;").GetInt32());
    }

    /// <summary>
    /// An htmx swap puts the new grid in the document before Alpine gets to destroy the old one: the late
    /// destroy must clean up its own instance, never the one that now has the id.
    /// </summary>
    [Fact]
    public async Task A_Late_Destroy_Of_The_Old_Instance_Leaves_The_New_One_Alone()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);
        var old = page.Grid("tickets");

        var fresh = page.Mount(await _host.Client.GetStringAsync("/page/tickets"), "tickets");
        page.HoldRequests();
        fresh.Run("grid.sortBy('status');");                      // the new grid has a request in flight
        old.Run("grid.destroy();");
        page.ReleaseRequests();

        Assert.Empty(page.Cancelled());                           // it was not the old grid's to cancel
        Assert.Single(fresh.Events(StateEvent));
        fresh.Run("await grid.sortBy('status');");
        Assert.Equal(2, fresh.Events(StateEvent).Count);          // and it keeps announcing its changes
        Assert.Equal(1, page.Debug().GetProperty("instances").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task What_Arrives_After_Destroy_Does_Not_Reach_The_Grid_That_Took_The_Id()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);
        var old = page.Grid("tickets");

        page.HoldRequests();
        old.Run("grid.sortBy('status');");
        var fresh = page.Mount(await _host.Client.GetStringAsync("/page/tickets"), "tickets");
        var before = fresh.Run("return __body.innerHTML;").GetString();
        old.Run("grid.destroy();");
        page.ReleaseRequests();
        page.RunTimers();

        Assert.Equal(before, fresh.Run("return __body.innerHTML;").GetString());
        Assert.Empty(fresh.Events(StateEvent));                   // nor is anything announced in its name
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task A_Second_Live_Instance_With_The_Same_Id_Is_An_Error()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);

        page.Mount(await _host.Client.GetStringAsync("/page/tickets"), "tickets", replace: false);

        var error = Assert.Single(page.ConsoleErrors());
        Assert.Contains("\"tickets\"", error, StringComparison.Ordinal);
        Assert.Contains("id", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Grid_That_Replaces_Another_Is_Not_An_Error()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);

        page.Mount(await _host.Client.GetStringAsync("/page/tickets"), "tickets");

        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task Nothing_Is_Kept_After_Destroy()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/calls", ["calls"]);
        var grid = page.Grid("calls");
        grid.Run("await grid.sortBy('site'); grid.openFilter('site');");
        Assert.Equal(1, page.Debug().GetProperty("instances").GetInt32());

        grid.Destroy();
        grid.Destroy();                                           // twice is the same as once

        Assert.Equal(0, page.Debug().GetProperty("instances").GetInt32());
        Assert.Empty(page.ConsoleErrors());
    }

    [Fact]
    public async Task A_Destroyed_Grid_No_Longer_Answers_The_Host()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/tickets", ["tickets"]);
        var grid = page.Grid("tickets");
        grid.Destroy();
        var requests = page.Requests().Count;

        page.Run("document.dispatchEvent(new CustomEvent('netgrid:refresh', { detail: { grid: 'tickets' } }));");
        page.Run("__postMessage({ type: 'netgrid:refresh', grid: 'tickets' });");
        page.RunTimers();

        Assert.Equal(requests, page.Requests().Count);
    }

    [Fact]
    public async Task A_Search_Timer_Left_Pending_Does_Nothing_After_Destroy()
    {
        using var page = await ClientPage.OpenAsync(_host.Client, "/page/calls", ["calls"]);
        var grid = page.Grid("calls");
        grid.Run("grid.openFilter('center');");
        grid.Run("grid.listSearch = 'norte'; grid.onListSearch('center');");   // the debounce is running
        var requests = page.Requests().Count;

        grid.Destroy();
        page.RunTimers();

        Assert.Equal(requests, page.Requests().Count);
    }
}
