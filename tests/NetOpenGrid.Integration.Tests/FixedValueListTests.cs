using System.Text.Json;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Infrastructure.Runtime;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// <c>FilterValues</c> (1.11.0): a column whose values are known (a status, a type) offers them as they are, with
/// their labels, without reading the data: complete however many rows there are, and at no cost.
/// </summary>
public class FixedValueListTests
{
    public sealed record Invoice(int Id, int Status);

    private static GridRuntime<Invoice> Runtime(IReadOnlyList<Invoice> rows, Action<GridColumnBuilder<Invoice, int>> status)
    {
        var options = new GridOptionsBuilder<Invoice>()
            .WithId("invoices")
            .AddColumn("id", i => i.Id, c => c.Filterable(false))
            .AddColumn("status", i => i.Status, status)
            .Build();
        return new GridRuntime<Invoice>(options, new InMemoryGridDataSource<Invoice>(options, rows), new NetOpenGridAssetOptions(), new NetOpenGridLocalizationOptions());
    }

    private static readonly Dictionary<string, string> Names = new() { ["1"] = "Issued", ["4"] = "Rejected", ["7"] = "Voided" };

    private static Task<IReadOnlyDictionary<string, string>> Labels(NetOpenGrid.Domain.Columns.GridFilterValueLabelContext ctx, CancellationToken _) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(ctx.Values.Where(Names.ContainsKey).ToDictionary(v => v, v => Names[v]));

    private static async Task<JsonElement> ValuesAsync(GridRuntime<Invoice> runtime, string? search = null)
    {
        var values = search is null ? GridRequestValues.Empty : new GridRequestValues([new("search", [search])]);
        using var document = JsonDocument.Parse(await runtime.RenderValuesAsync("status", values));
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task The_List_Is_The_Declared_Values_With_Their_Labels_Even_With_No_Rows()
    {
        var runtime = Runtime([], c => c.FilterValues("1", "4", "7").FilterValueLabels(Labels));

        var root = await ValuesAsync(runtime);

        var entries = root.GetProperty("values").EnumerateArray().Select(static v => (v.GetProperty("value").GetString(), v.GetProperty("label").GetString())).ToList();
        Assert.Equal([("1", "Issued"), ("4", "Rejected"), ("7", "Voided")], entries);
        Assert.False(root.GetProperty("hasCounts").GetBoolean());
        Assert.False(root.GetProperty("hasMore").GetBoolean());
        Assert.Equal(3, root.GetProperty("totalDistinct").GetInt32());
    }

    [Fact]
    public async Task The_List_Keeps_The_Declared_Order_And_Ignores_The_Data()
    {
        var runtime = Runtime([new(1, 4), new(2, 4), new(3, 9)], c => c.FilterValues("7", "1", "4"));

        var root = await ValuesAsync(runtime);

        Assert.Equal(["7", "1", "4"], root.GetProperty("values").EnumerateArray().Select(static v => v.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task A_Search_Narrows_It_By_Label_Or_Value()
    {
        var runtime = Runtime([], c => c.FilterValues("1", "4", "7").FilterValueLabels(Labels));

        var root = await ValuesAsync(runtime, "rej");

        Assert.Equal(["4"], root.GetProperty("values").EnumerateArray().Select(static v => v.GetProperty("value").GetString()));
    }

    [Fact]
    public void The_Column_Becomes_A_Checklist_And_Rejects_An_Empty_List()
    {
        var options = new GridOptionsBuilder<Invoice>().WithId("x").AddColumn("status", i => i.Status, c => c.FilterValues("1")).Build();
        Assert.Equal(NetOpenGrid.Domain.Columns.GridFilterEditor.ValueList, options.Columns.Single().FilterEditor);
        Assert.Equal(["1"], options.Columns.Single().FilterValueList!);

        Assert.Throws<NetOpenGrid.Domain.GridConfigurationException>(() =>
            new GridOptionsBuilder<Invoice>().WithId("y").AddColumn("status", i => i.Status, c => c.FilterValues()).Build());
    }
}
