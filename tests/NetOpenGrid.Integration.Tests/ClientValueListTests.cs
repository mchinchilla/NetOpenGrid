using System.Text.Json;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// The checklist of a column whose values have labels (1.7.1), on the client: it shows the label,
/// its search box looks at the label, the chip reads the label and the filter sends the raw value.
/// The shipped netopengrid.js runs against the test host (see <see cref="ClientGrid"/>); the
/// server's side is in <see cref="ValueListLabelsTests"/>.
/// </summary>
public class ClientValueListTests : IAsyncLifetime
{
    private LabelsHost _host = null!;

    public async Task InitializeAsync() => _host = await LabelsHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private static readonly string Mobile = LabelsHost.Types[0].Id.ToString();

    private sealed record Item(string Value, string Text, int? Count, bool Checked, bool Kept);

    /// <summary>The rows of the checklist as the popover draws them (<c>x-for="item in visibleListItems(field)"</c>).</summary>
    private static List<Item> Shown(ClientGrid grid, string field) =>
        grid.Run($"return grid.visibleListItems('{field}');").EnumerateArray()
            .Select(static i => new Item(
                i.GetProperty("value").GetString()!,
                i.GetProperty("text").GetString()!,
                i.GetProperty("count").ValueKind == JsonValueKind.Number ? i.GetProperty("count").GetInt32() : null,
                i.GetProperty("checked").GetBoolean(),
                i.TryGetProperty("kept", out var kept) && kept.GetBoolean()))
            .ToList();

    private static string Chip(ClientGrid grid, string field) =>
        grid.Run($"return grid.activeFilters.find((f) => f.field === '{field}').label;").GetString()!;

    private static string LastRequest(ClientGrid grid, string endpoint) =>
        Uri.UnescapeDataString(grid.Requests().Last(r => r.Contains($"/{endpoint}", StringComparison.Ordinal)).Replace('+', ' '));

    // ---- A list with labels ----------------------------------------------------------------------

    [Fact]
    public async Task The_Checklist_Shows_The_Label_And_The_Filter_Sends_The_Value()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        grid.Run("grid.openFilter('callType');");
        var items = Shown(grid, "callType");

        // What is drawn (x-text="item.text") is the name; the value behind it is the id.
        Assert.Equal(
            [LabelsHost.OrphanType.ToString(), "Celular", "Fijo", "Internacional", "Interno", "Número gratuito"],
            items.Select(static i => i.Text));
        var celular = items.Single(static i => i.Text == "Celular");
        Assert.Equal(Mobile, celular.Value);
        Assert.Equal(23, celular.Count);

        // Tick "Celular" and apply.
        grid.Run($"grid.listItems.callType.find((i) => i.value === '{Mobile}').checked = true; await grid.applyFilter();");

        // The rows are asked for by id…
        Assert.Contains($"filter=callType:in:[\"{Mobile}\"]", LastRequest(grid, "rows"), StringComparison.Ordinal);
        Assert.DoesNotContain("Celular", LastRequest(grid, "rows"), StringComparison.Ordinal);
        Assert.Contains("callType%3Ain%3A%5B%22" + Mobile, grid.Address(), StringComparison.Ordinal);

        // …and the chip reads the name.
        Assert.Equal("Tipo any of Celular", Chip(grid, "callType"));
        Assert.Empty(grid.ConsoleErrors());
    }

    [Fact]
    public async Task The_Chip_Reads_The_Label_Before_The_Rows_Answer()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");
        grid.Run("grid.openFilter('callType');");

        // The server's labels for the chip come with the rows; until then the chip has the list's.
        var chip = grid.Run($$"""
            grid.listItems.callType.find((i) => i.value === '{{Mobile}}').checked = true;
            let seen = null;
            const fetchRows = window.fetch;
            window.fetch = (url) => { seen = grid.activeFilters[0].label; return fetchRows(url); };
            await grid.applyFilter();
            window.fetch = fetchRows;
            return seen;
            """).GetString();

        Assert.Equal("Tipo any of Celular", chip);
    }

    [Fact]
    public async Task The_Search_Box_Of_A_Whole_List_Looks_At_The_Labels()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");
        grid.Run("grid.openFilter('callType');");
        var requests = grid.Requests().Count;

        grid.Run("grid.listSearch = 'INTER'; grid.onListSearch('callType');");
        grid.RunTimers();
        Assert.Equal(["Internacional", "Interno"], Shown(grid, "callType").Select(static i => i.Text));

        // The ids all share "7d2f1c1a": typing it finds the one entry that shows its id, no other.
        grid.Run("grid.listSearch = '7d2f1c1a';");
        Assert.Equal([LabelsHost.OrphanType.ToString()], Shown(grid, "callType").Select(static i => i.Text));

        // The whole list is here (6 values, limit 8): nothing was asked of the server.
        Assert.Equal(requests, grid.Requests().Count);
    }

    [Fact]
    public async Task A_Cut_List_Is_Searched_By_Label_On_The_Server()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        // 40 centers, 8 shown.
        grid.Run("grid.openFilter('center');");
        Assert.Equal(LabelsHost.ListLimit, Shown(grid, "center").Count);
        Assert.True(grid.Run("return grid.listTruncated('center');").GetBoolean());

        // Tick one of the eight, then look for the ones the list did not bring.
        var first = Shown(grid, "center")[0];
        grid.Run($"grid.listItems.center.find((i) => i.value === '{first.Value}').checked = true;");
        grid.Run("grid.listSearch = 'sur 3'; grid.onListSearch('center');");
        grid.RunTimers();                                    // the debounce

        Assert.Contains("search=sur 3", LastRequest(grid, "values"), StringComparison.Ordinal);
        var found = Shown(grid, "center");
        Assert.Equal(
            Enumerable.Range(30, 10).Select(static i => $"Centro Sur {i:D2}").Take(LabelsHost.ListLimit),
            found.Where(static i => !i.Kept).Select(static i => i.Text));

        // The ticked value the search left out is kept at the end, still with its name.
        var kept = Assert.Single(found, static i => i.Kept);
        Assert.Equal((first.Value, first.Text, true), (kept.Value, kept.Text, kept.Checked));
        Assert.StartsWith("Centro ", kept.Text, StringComparison.Ordinal);

        // Tick one of the found and apply: both ids go out, and the chip names both.
        var sur = found[0];
        grid.Run($"grid.listItems.center.find((i) => i.value === '{sur.Value}').checked = true; await grid.applyFilter();");

        var rows = LastRequest(grid, "rows");
        Assert.Contains(first.Value, rows, StringComparison.Ordinal);
        Assert.Contains(sur.Value, rows, StringComparison.Ordinal);
        var chip = Chip(grid, "center");
        Assert.Contains(first.Text, chip, StringComparison.Ordinal);
        Assert.Contains(sur.Text, chip, StringComparison.Ordinal);
        Assert.DoesNotContain("c0c0c0c0", chip, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reopening_The_List_Names_The_Filtered_Values_It_Does_Not_Bring()
    {
        // A link that filters by a center the first eight do not include.
        var last = LabelsHost.Centers[39];
        using var grid = await ClientGrid.OpenAsync(_host.Client, $"/page/calls?filter={LabelsHost.InFilter("center", last.Id)}", "calls");

        Assert.Equal("Centro de costo any of Centro Sur 39", Chip(grid, "center"));

        grid.Run("grid.openFilter('center');");
        var kept = Assert.Single(Shown(grid, "center"), static i => i.Kept);
        Assert.Equal((last.Id.ToString(), "Centro Sur 39", true), (kept.Value, kept.Text, kept.Checked));
    }

    // ---- A source that brings its own labels -----------------------------------------------------

    [Fact]
    public async Task Labels_From_The_Source_Reach_The_List_And_The_Chip_Without_A_Resolver()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/custom", "custom");

        grid.Run("grid.openFilter('status');");
        Assert.Equal(["", "Abierto", "Cerrado"], Shown(grid, "status").Select(static i => i.Text));

        grid.Run("grid.listItems.status.find((i) => i.value === 'open').checked = true; await grid.applyFilter();");

        Assert.Contains("filter=status:in:[\"open\"]", LastRequest(grid, "rows"), StringComparison.Ordinal);
        Assert.Equal("Status any of Abierto", Chip(grid, "status"));
    }

    // ---- A list without labels is the 1.7.0 list --------------------------------------------------

    [Fact]
    public async Task A_Column_Without_Labels_Shows_And_Sends_Its_Values_As_Before()
    {
        using var grid = await ClientGrid.OpenAsync(_host.Client, "/page/calls", "calls");

        grid.Run("grid.openFilter('site');");
        var items = Shown(grid, "site");

        Assert.Equal(["La Ceiba", "San Pedro Sula", "Tegucigalpa"], items.Select(static i => i.Value));
        Assert.All(items, static i => Assert.Equal(i.Value, i.Text));
        Assert.All(items, static i => Assert.Equal(40, i.Count));

        grid.Run("grid.listSearch = 'pedro';");
        Assert.Equal(["San Pedro Sula"], Shown(grid, "site").Select(static i => i.Value));

        grid.Run("grid.toggleListAll('site', true); await grid.applyFilter();");

        Assert.Contains("filter=site:in:[\"San Pedro Sula\"]", LastRequest(grid, "rows"), StringComparison.Ordinal);
        Assert.Equal("Site any of San Pedro Sula", Chip(grid, "site"));

        // Nothing was added to the labels the chips read: the value is its own text.
        Assert.False(grid.Run("return 'site' in grid.filterValueLabels;").GetBoolean());
    }
}
