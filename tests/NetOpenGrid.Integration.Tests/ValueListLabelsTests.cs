using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NetOpenGrid.Domain.Abstractions;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// The value list of a column carries a label next to each raw value (1.7.1): the checklist shows
/// the label and the filter sends the value. These tests are the server's side of it, over HTTP:
/// what <c>/values</c> answers. The client's side is in <see cref="ClientValueListTests"/>.
/// </summary>
public class ValueListLabelsTests : IAsyncLifetime
{
    private LabelsHost _host = null!;

    public async Task InitializeAsync() => _host = await LabelsHost.StartAsync();

    public async Task DisposeAsync() => await _host.DisposeAsync();

    private sealed record Entry(string Value, int Count, string? Label);

    private sealed record ValueList(JsonElement Root, List<Entry> Values)
    {
        public bool HasMore => Root.GetProperty("hasMore").GetBoolean();

        public int TotalDistinct => Root.GetProperty("totalDistinct").GetInt32();
    }

    private async Task<ValueList> ValuesAsync(string query)
    {
        var json = await _host.Client.GetStringAsync(query);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement.Clone();
        var values = root.GetProperty("values").EnumerateArray()
            .Select(static v => new Entry(
                v.GetProperty("value").GetString()!,
                v.GetProperty("count").GetInt32(),
                v.TryGetProperty("label", out var label) ? label.GetString() : null))
            .ToList();
        return new ValueList(root, values);
    }

    // ---- The list carries value and label ------------------------------------------------------

    [Fact]
    public async Task The_List_Has_The_Raw_Value_And_Its_Label()
    {
        var list = await ValuesAsync("/netgrid/calls/values?field=callType");

        // The value is the id, which is what a filter sends; the label is the name from the catalog.
        var celular = list.Values.Single(v => v.Label == "Celular");
        Assert.Equal(LabelsHost.Types[0].Id.ToString(), celular.Value);
        Assert.Equal(23, celular.Count);

        // An id that is in no catalog keeps its raw text: no label at all.
        var orphan = list.Values.Single(v => v.Value == LabelsHost.OrphanType.ToString());
        Assert.Null(orphan.Label);
        Assert.Equal(1, orphan.Count);

        // Ordered by what is read: the names, with the unlabelled id sorted by its own text.
        Assert.Equal(
            [LabelsHost.OrphanType.ToString(), "Celular", "Fijo", "Internacional", "Interno", "Número gratuito"],
            list.Values.Select(static v => v.Label ?? v.Value));
        Assert.False(list.HasMore);
    }

    [Fact]
    public async Task The_Labels_Of_A_List_Are_Resolved_In_One_Call_After_The_List_Is_Read()
    {
        await ValuesAsync("/netgrid/calls/values?field=callType");

        // One call for the column, with every id of the list.
        var call = Assert.Single(_host.Seen.Resolved);
        Assert.Equal("callType", call.Field);
        Assert.Equal(
            LabelsHost.Types.Select(static t => t.Id.ToString()).Append(LabelsHost.OrphanType.ToString()).Order(),
            call.Values.Order());

        // The list's query, then the resolver, then the resolver's own query: never two at once on
        // the request's connection.
        Assert.Equal(["sql", "labels:callType", "sql"], _host.Seen.Timeline);
    }

    [Fact]
    public async Task A_Filter_By_The_Raw_Value_Finds_The_Rows_And_Its_Chip_Gets_The_Label()
    {
        var id = LabelsHost.Types[0].Id;
        var response = await _host.Client.GetAsync($"/netgrid/calls/rows?pageSize=200&filter={LabelsHost.InFilter("callType", id)}");

        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(23, html.Split("<tr").Length - 1);

        var labels = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
            response.Headers.GetValues(GridFilterLabels.HeaderName).Single())!;
        Assert.Equal("Celular", labels["callType"][id.ToString()]);
    }

    // ---- Search by label -------------------------------------------------------------------------

    [Fact]
    public async Task A_List_Longer_Than_Its_Limit_Is_Cut_And_Still_Labelled_In_One_Call()
    {
        var list = await ValuesAsync("/netgrid/calls/values?field=center");

        Assert.Equal(LabelsHost.ListLimit, list.Values.Count);
        Assert.True(list.HasMore);
        Assert.True(list.Root.GetProperty("serverSearch").GetBoolean());
        Assert.All(list.Values, static v => Assert.StartsWith("Centro ", v.Label));

        // Only the values that are shown are named.
        var call = Assert.Single(_host.Seen.Resolved);
        Assert.Equal(LabelsHost.ListLimit, call.Values.Length);
    }

    [Fact]
    public async Task The_Server_Search_Finds_By_Label()
    {
        // 40 centers, 8 listed: "norte" is in the name of four of them and in no id.
        var list = await ValuesAsync("/netgrid/calls/values?field=center&search=NORTE");

        Assert.Equal(
            ["Centro Norte 00", "Centro Norte 01", "Centro Norte 02", "Centro Norte 03"],
            list.Values.Select(static v => v.Label));
        Assert.Equal(
            LabelsHost.Centers.Take(4).Select(static c => c.Id.ToString()),
            list.Values.Select(static v => v.Value));
        Assert.All(list.Values, static v => Assert.Equal(3, v.Count));
        Assert.False(list.HasMore);
        Assert.Equal(4, list.TotalDistinct);
        Assert.Equal("NORTE", list.Root.GetProperty("search").GetString());

        // Still one resolver call per request, with the values the search looked at.
        var call = Assert.Single(_host.Seen.Resolved);
        Assert.Equal(LabelsHost.Centers.Length, call.Values.Length);
        Assert.Equal(["sql", "labels:center", "sql"], _host.Seen.Timeline);
    }

    [Fact]
    public async Task A_Search_With_More_Matches_Than_The_Limit_Says_There_Are_More()
    {
        var list = await ValuesAsync("/netgrid/calls/values?field=center&search=centro");

        Assert.Equal(LabelsHost.ListLimit, list.Values.Count);
        Assert.True(list.HasMore);
        Assert.Equal(LabelsHost.ListLimit + 1, list.TotalDistinct);
    }

    [Fact]
    public async Task The_Search_Looks_At_What_The_List_Shows()
    {
        // Every center id starts with "c0c0c0c0", and every center shows a name: nothing to find.
        var byId = await ValuesAsync("/netgrid/calls/values?field=center&search=c0c0");
        Assert.Empty(byId.Values);

        // A value without a label shows its raw text, so that is what the search finds it by.
        var orphan = await ValuesAsync("/netgrid/calls/values?field=callType&search=00ff");
        Assert.Equal([LabelsHost.OrphanType.ToString()], orphan.Values.Select(static v => v.Value));
    }

    [Fact]
    public async Task The_Search_Respects_The_Other_Filters_And_Ignores_The_Columns_Own()
    {
        // Only the calls of one site, and a filter on the column itself that the list must ignore.
        var site = LabelsHost.Encode("site:equals:La Ceiba");
        var own = LabelsHost.InFilter("center", LabelsHost.Centers[39].Id);
        var list = await ValuesAsync($"/netgrid/calls/values?field=center&search=norte&filter={site}&filter={own}");

        var expected = LabelsHost.SeedCalls()
            .Where(static c => c.Site == "La Ceiba")
            .GroupBy(static c => c.Center)
            .Where(static g => Array.FindIndex(LabelsHost.Centers, c => c.Id == g.Key) < 4)
            .ToDictionary(static g => g.Key.ToString(), static g => g.Count());

        Assert.Equal(expected.Count, list.Values.Count);
        Assert.All(list.Values, v => Assert.Equal(expected[v.Value], v.Count));
    }

    // ---- A column without labels is the 1.7.0 list -----------------------------------------------

    [Fact]
    public async Task A_Column_Without_Labels_Answers_Exactly_As_In_1_7_0()
    {
        var json = await _host.Client.GetStringAsync("/netgrid/calls/values?field=site");

        // Byte for byte the 1.7.0 payload: no "label" anywhere, the source's order.
        Assert.Equal(
            """{"field":"site","totalDistinct":3,"limit":8,"hasMore":false,"hasCounts":true,"serverSearch":true,"search":"","values":[{"value":"La Ceiba","count":40},{"value":"San Pedro Sula","count":40},{"value":"Tegucigalpa","count":40}]}""",
            json);
        Assert.Empty(_host.Seen.Resolved);
    }

    [Fact]
    public async Task A_Column_Without_Labels_Is_Still_Searched_In_The_Database()
    {
        var json = await _host.Client.GetStringAsync("/netgrid/calls/values?field=site&search=ceiba");

        Assert.Equal(
            """{"field":"site","totalDistinct":1,"limit":8,"hasMore":false,"hasCounts":true,"serverSearch":true,"search":"ceiba","values":[{"value":"La Ceiba","count":40}]}""",
            json);

        // The search is part of the one query the list runs, as before.
        var sql = Assert.Single(_host.Seen.Sql);
        Assert.Contains("LIKE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(_host.Seen.Resolved);
    }

    [Fact]
    public async Task An_In_Memory_List_Gets_Its_Labels_And_Skips_The_Blank_Value()
    {
        var list = await ValuesAsync("/netgrid/tickets/values?field=status");

        Assert.Equal(
            new (string, string?)[] { ("", null), ("open", "Abierto"), ("closed", "Cerrado") },
            list.Values.Select(static v => (v.Value, v.Label)));
        Assert.False(list.Root.GetProperty("serverSearch").GetBoolean());

        // The blank status is in the list, and it is never handed to the resolver.
        var call = Assert.Single(_host.Seen.Resolved);
        Assert.Equal(["closed", "open"], call.Values.Order());

        // The column next to it has no resolver: nothing is asked, nothing is added.
        _host.Seen.Clear();
        var owners = await _host.Client.GetStringAsync("/netgrid/tickets/values?field=owner");
        Assert.DoesNotContain("label", owners, StringComparison.Ordinal);
        Assert.Empty(_host.Seen.Resolved);
    }

    // ---- Sources of the host's own ---------------------------------------------------------------

    [Fact]
    public async Task A_Source_Of_Its_Own_Returns_The_Label_With_The_Value()
    {
        var list = await ValuesAsync("/netgrid/custom/values?field=status");

        Assert.Equal(
            new (string, string?)[] { ("", null), ("open", "Abierto"), ("closed", "Cerrado") },
            list.Values.Select(static v => (v.Value, v.Label)));
        Assert.Empty(_host.Seen.Resolved);          // no resolver on the column: the labels are the source's

        // Its search is its own: the text goes to the source, which looks for it in the label.
        var found = await ValuesAsync("/netgrid/custom/values?field=status&search=abier");
        Assert.Equal(new (string, string?)[] { ("open", "Abierto") }, found.Values.Select(static v => (v.Value, v.Label)));
        Assert.Equal("abier", _host.Seen.CustomRequests[^1].Search);
        Assert.Equal(LabelsHost.ListLimit, _host.Seen.CustomRequests[^1].Limit);
    }

    [Fact]
    public async Task A_Source_That_Searches_Its_Labels_Gets_The_Search_Even_With_A_Resolver_On_The_Column()
    {
        // The resolver is there for the chip of a filter that came in a link…
        using var rows = await _host.Client.GetAsync("/netgrid/both/rows?filter=status:equals:open");
        Assert.Contains("Abierto", string.Join(",", rows.Headers.GetValues("X-Grid-Filter-Labels")), StringComparison.Ordinal);
        _host.Seen.Clear();

        // …and the list's search is the source's (SearchesLabels): its text and its limit, not a window of values.
        var found = await ValuesAsync("/netgrid/both/values?field=status&search=abier");

        Assert.Equal(new (string, string?)[] { ("open", "Abierto") }, found.Values.Select(static v => (v.Value, v.Label)));
        var request = Assert.Single(_host.Seen.CustomRequests);
        Assert.Equal(("abier", LabelsHost.ListLimit), (request.Search, request.Limit));
        Assert.Empty(_host.Seen.Resolved);          // every entry came with its label: nothing to resolve
    }

    [Fact]
    public void A_Value_Without_A_Label_Is_What_It_Was()
    {
        var plain = new GridValueCount("open", 3);
        Assert.Null(plain.Label);
        Assert.Equal(plain, new GridValueCount("open", 3));

        var (value, count) = plain;                  // the positional shape is untouched
        Assert.Equal(("open", 3), (value, count));
        Assert.Equal("Abierto", (plain with { Label = "Abierto" }).Label);
    }

    // ---- Labels are text, and never break the list -------------------------------------------------

    [Fact]
    public async Task Labels_Travel_As_Text_Never_As_Markup()
    {
        _host.Seen.LabelSuffix = " <b onclick=\"x()\">ñ</b> & co";
        var json = await _host.Client.GetStringAsync("/netgrid/calls/values?field=callType");

        // JSON with every HTML-sensitive and non-ASCII character escaped.
        Assert.DoesNotContain("<", json, StringComparison.Ordinal);
        Assert.DoesNotContain(">", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ñ", json, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(json);
        var labels = document.RootElement.GetProperty("values").EnumerateArray()
            .Where(static v => v.TryGetProperty("label", out _))
            .Select(static v => v.GetProperty("label").GetString()!)
            .ToList();
        Assert.Contains("Celular <b onclick=\"x()\">ñ</b> & co", labels);

        // And the checklist binds it as text: x-text, nothing that parses HTML.
        var shell = await _host.Client.GetStringAsync("/netgrid/calls");
        Assert.Contains("x-text=\"item.text\"", shell, StringComparison.Ordinal);
        Assert.DoesNotContain("x-text=\"item.value\"", shell, StringComparison.Ordinal);
        Assert.DoesNotContain("x-html", shell, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_Failing_Resolver_Leaves_The_Raw_Values_And_Logs_A_Warning()
    {
        _host.Seen.Failure = static () => new InvalidOperationException("catalog down");

        var list = await ValuesAsync("/netgrid/calls/values?field=callType");
        Assert.Equal(6, list.Values.Count);
        Assert.All(list.Values, static v => Assert.Null(v.Label));
        Assert.Contains(_host.Seen.Warnings, static w => w.Contains("'callType'", StringComparison.Ordinal) && w.Contains("value list", StringComparison.Ordinal));

        // A search then looks at the raw values, which is all there is to show.
        var found = await ValuesAsync("/netgrid/calls/values?field=callType&search=00ff");
        Assert.Equal([LabelsHost.OrphanType.ToString()], found.Values.Select(static v => v.Value));
    }

    [Fact]
    public async Task The_Runtime_Answers_The_Same_Without_The_Endpoint()
    {
        // A host that builds its own UI calls the runtime; the services are the request's.
        await using var scope = _host.Services.CreateAsyncScope();
        var runtime = scope.ServiceProvider.GetRequiredKeyedService<IGridRuntime>("calls");
        var values = new Application.Binding.GridRequestValues([new("search", ["interna"])]).WithServices(scope.ServiceProvider);

        using var document = JsonDocument.Parse(await runtime.RenderValuesAsync("callType", values));

        var entry = Assert.Single(document.RootElement.GetProperty("values").EnumerateArray());
        Assert.Equal("Internacional", entry.GetProperty("label").GetString());
        Assert.Equal(LabelsHost.Types[2].Id.ToString(), entry.GetProperty("value").GetString());
    }
}
