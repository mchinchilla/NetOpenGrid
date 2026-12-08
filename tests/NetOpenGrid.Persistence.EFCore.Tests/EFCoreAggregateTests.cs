using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.DataSources;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain.Columns;
using NetOpenGrid.Domain.GridQuerying;
using NetOpenGrid.Domain.Results;
using Xunit;

namespace NetOpenGrid.Persistence.EFCore.Tests;

public sealed class EFCoreAggregateTests : IDisposable
{
    private const GridAggregate AllFunctions = GridAggregate.Sum | GridAggregate.Avg | GridAggregate.Min | GridAggregate.Max;

    private readonly SqliteConnection _connection;
    private readonly TestDb _db;

    private readonly GridOptions<EfProduct> _options = new GridOptionsBuilder<EfProduct>()
        .WithId("ef-aggregates")
        .AddColumn(p => p.Name)
        .AddColumn(p => p.Category)
        .AddColumn(p => p.Price, c => c.Aggregate(AllFunctions))
        .AddColumn(p => p.Stock, c => c.Aggregate(AllFunctions))
        .Build();

    public EFCoreAggregateTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _db = new TestDb(new DbContextOptionsBuilder<TestDb>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
        _db.Products.AddRange(EfProductData.All);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private EFCoreGridDataSource<EfProduct> CreateSource() =>
        new(_options, _ => ValueTask.FromResult<IQueryable<EfProduct>>(_db.Products.AsNoTracking()));

    private static GridQuery Query(params FilterDescriptor[] filters) => new(new PageRequest(1, 5), [], filters);

    [Fact]
    public async Task Aggregates_Are_Computed_In_Sql_Over_The_Filtered_Set()
    {
        var query = Query(new FilterDescriptor("category", FilterOperator.Equals, "Home"));
        var home = EfProductData.All.Where(p => p.Category == "Home").ToArray();

        var totals = await CreateSource().GetAggregatesAsync(query);

        var price = totals.For("price")!;
        Assert.Equal(home.Sum(p => p.Price), price.Sum);
        Assert.Equal(home.Average(p => p.Price), price.Avg!.Value, 10);
        Assert.Equal(home.Min(p => p.Price), price.Min);
        Assert.Equal(home.Max(p => p.Price), price.Max);

        var stock = totals.For("stock")!;
        Assert.Equal(home.Sum(p => p.Stock), stock.Sum);
        Assert.Equal((decimal)home.Average(p => p.Stock), stock.Avg!.Value, 10);
        Assert.Equal(home.Min(p => p.Stock), stock.Min);
        Assert.Equal(home.Max(p => p.Stock), stock.Max);
    }

    [Fact]
    public async Task Aggregates_Match_The_In_Memory_Source()
    {
        var query = Query(new FilterDescriptor("price", FilterOperator.GreaterThan, "50"));

        var sql = await CreateSource().GetAggregatesAsync(query);
        var memory = await new InMemoryGridDataSource<EfProduct>(_options, EfProductData.All).GetAggregatesAsync(query);

        foreach (var field in new[] { "price", "stock" })
        {
            var expected = memory.For(field)!;
            var actual = sql.For(field)!;
            Assert.Equal(expected.Sum, actual.Sum);
            Assert.Equal(expected.Min, actual.Min);
            Assert.Equal(expected.Max, actual.Max);
            Assert.Equal(expected.Avg!.Value, actual.Avg!.Value, 10);
        }
    }

    [Fact]
    public async Task Aggregates_Run_As_A_Single_Sql_Query()
    {
        var commands = new List<string>();
        using var db = new TestDb(new DbContextOptionsBuilder<TestDb>()
            .UseSqlite(_connection)
            .LogTo(commands.Add, [RelationalEventId.CommandExecuted])
            .Options);
        var source = new EFCoreGridDataSource<EfProduct>(_options,
            _ => ValueTask.FromResult<IQueryable<EfProduct>>(db.Products.AsNoTracking()));

        await source.GetAggregatesAsync(Query());

        var sql = Assert.Single(commands);
        Assert.Contains("SUM", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AVG", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MIN", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("MAX", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Empty_Result_Yields_Nulls()
    {
        var totals = await CreateSource().GetAggregatesAsync(Query(new FilterDescriptor("category", FilterOperator.Equals, "Nope")));

        Assert.Equal(new GridAggregateValues(null, null, null, null), totals.For("price"));
    }

    // ---- Count: COUNT(*) in the same SELECT ---------------------------------------------------

    private static readonly GridOptions<EfProduct> Counted = new GridOptionsBuilder<EfProduct>()
        .WithId("ef-counted")
        .AddColumn(p => p.Name, c => c.Aggregate(GridAggregate.Count))
        .AddColumn(p => p.Category)
        .AddColumn(p => p.Price, c => c.Aggregate(GridAggregate.Sum | GridAggregate.Count))
        .Build();

    private EFCoreGridDataSource<EfProduct> CountedSource(TestDb? db = null) =>
        new(Counted, _ => ValueTask.FromResult<IQueryable<EfProduct>>((db ?? _db).Products.AsNoTracking()));

    [Fact]
    public async Task Count_Travels_In_The_Same_Select_As_The_Sums()
    {
        var commands = new List<string>();
        using var db = new TestDb(new DbContextOptionsBuilder<TestDb>()
            .UseSqlite(_connection)
            .LogTo(commands.Add, [RelationalEventId.CommandExecuted])
            .Options);

        var totals = await CountedSource(db).GetAggregatesAsync(Query());

        var sql = Assert.Single(commands);
        Assert.Contains("SUM(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, Occurrences(sql, "COUNT(*)"));          // two columns ask for it; it is counted once
        Assert.Equal(EfProductData.All.Count, totals.For("name")!.Count);
        Assert.Equal(EfProductData.All.Count, totals.For("price")!.Count);
        Assert.Equal(EfProductData.All.Sum(p => p.Price), totals.For("price")!.Sum);
        Assert.Null(totals.For("name")!.Sum);
    }

    [Fact]
    public async Task Count_Follows_The_Filter()
    {
        var query = Query(new FilterDescriptor("category", FilterOperator.Equals, "Home"));

        var totals = await CountedSource().GetAggregatesAsync(query);

        Assert.Equal(EfProductData.All.Count(p => p.Category == "Home"), totals.For("name")!.Count);
    }

    [Fact]
    public async Task Count_Matches_The_In_Memory_Source()
    {
        var query = Query(new FilterDescriptor("price", FilterOperator.GreaterThan, "50"));

        var sql = await CountedSource().GetAggregatesAsync(query);
        var memory = await new InMemoryGridDataSource<EfProduct>(Counted, EfProductData.All).GetAggregatesAsync(query);

        Assert.Equal(memory.For("name"), sql.For("name"));
        Assert.Equal(memory.For("price"), sql.For("price"));
    }

    [Fact]
    public async Task Empty_Set_Has_No_Count()
    {
        var totals = await CountedSource().GetAggregatesAsync(Query(new FilterDescriptor("category", FilterOperator.Equals, "Nope")));

        Assert.Null(totals.For("name")!.Count);                 // like the sums: nothing to show
        Assert.Null(totals.For("price")!.Count);
        Assert.Null(totals.For("price")!.Sum);
    }

    [Fact]
    public async Task Count_Only_Column_Needs_No_Selector_Expression()
    {
        // A computed column (a delegate, nothing SQL can translate) that only counts rows.
        var options = new GridOptionsBuilder<EfProduct>()
            .WithId("ef-count-only")
            .AddColumn(p => p.Category)
            .AddColumn("label", p => p.Name.ToUpperInvariant(), c => c
                .Sortable(false)
                .Filterable(false)
                .Searchable(false)                             // text is searched by default, and that needs SQL
                .Aggregate(GridAggregate.Count))
            .Build();
        var source = new EFCoreGridDataSource<EfProduct>(options, _ => ValueTask.FromResult<IQueryable<EfProduct>>(_db.Products.AsNoTracking()));

        var totals = await source.GetAggregatesAsync(Query());

        Assert.Equal(EfProductData.All.Count, totals.For("label")!.Count);
    }

    [Fact]
    public void A_Sum_Still_Needs_A_Selector_Expression()
    {
        var options = new GridOptionsBuilder<EfProduct>()
            .WithId("ef-sum-delegate")
            .AddColumn("double", p => p.Price * 2, c => c
                .Sortable(false)
                .Filterable(false)
                .Aggregate(GridAggregate.Sum | GridAggregate.Count))
            .Build();

        var error = Assert.Throws<NetOpenGrid.Domain.GridConfigurationException>(() =>
            new EFCoreGridDataSource<EfProduct>(options, _ => ValueTask.FromResult<IQueryable<EfProduct>>(_db.Products.AsNoTracking())));
        Assert.Contains("double", error.Message, StringComparison.Ordinal);
    }

    private static int Occurrences(string text, string value) =>
        (text.Length - text.Replace(value, string.Empty, StringComparison.OrdinalIgnoreCase).Length) / value.Length;
}
