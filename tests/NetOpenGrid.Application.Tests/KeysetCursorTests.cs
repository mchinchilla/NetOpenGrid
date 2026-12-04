using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Keyset;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using NetOpenGrid.Domain.GridQuerying;
using Xunit;

namespace NetOpenGrid.Application.Tests;

public class KeysetCursorTests
{
    private enum Level
    {
        Low = 1,
        High = 9
    }

    public static TheoryData<object, Type> Values() => new()
    {
        { 42, typeof(int) },
        { -7L, typeof(long) },
        { 12.5m, typeof(decimal) },
        { 0.1 + 0.2, typeof(double) },
        { 1.1f, typeof(float) },
        { "text with \"quotes\", ñ and \u001f", typeof(string) },
        { string.Empty, typeof(string) },
        { true, typeof(bool) },
        { new Guid("0f8fad5b-d9cb-469f-a165-70867728950e"), typeof(Guid) },
        { new DateOnly(2026, 2, 28), typeof(DateOnly) },
        { new TimeOnly(23, 59, 59, 999), typeof(TimeOnly) },
        { new DateTime(2026, 3, 1, 8, 30, 0, DateTimeKind.Utc).AddTicks(7), typeof(DateTime) },
        { new DateTime(2026, 3, 1, 8, 30, 0, DateTimeKind.Unspecified), typeof(DateTime) },
        { new DateTimeOffset(2026, 3, 1, 8, 30, 0, TimeSpan.FromHours(-6)).AddTicks(3), typeof(DateTimeOffset) },
        { Level.High, typeof(Level) },
        { 5, typeof(int?) },
    };

    [Theory]
    [MemberData(nameof(Values))]
    public void A_Key_Value_Comes_Back_From_A_Cursor_Exactly_As_It_Went_In(object value, Type type)
    {
        Assert.True(GridKeysetValueCodec.IsSupported(type));

        var text = GridKeysetValueCodec.Format(value);
        Assert.True(GridKeysetValueCodec.TryParse(text, type, out var back));

        Assert.Equal(value, back);
        if (value is DateTime moment)
        {
            Assert.Equal(moment.Kind, ((DateTime)back!).Kind);
            Assert.Equal(moment.Ticks, ((DateTime)back).Ticks);
        }

        if (value is DateTimeOffset offset)
        {
            Assert.Equal(offset.Offset, ((DateTimeOffset)back!).Offset);
        }
    }

    [Fact]
    public void A_Null_Key_Value_Is_Kept_As_Null_Only_Where_The_Key_Can_Be_Null()
    {
        Assert.Null(GridKeysetValueCodec.Format(null));

        Assert.True(GridKeysetValueCodec.TryParse(null, typeof(int?), out var nullable));
        Assert.Null(nullable);
        Assert.True(GridKeysetValueCodec.TryParse(null, typeof(string), out var text));
        Assert.Null(text);

        Assert.False(GridKeysetValueCodec.TryParse(null, typeof(int), out _));
    }

    [Theory]
    [InlineData("abc", typeof(int))]
    [InlineData("99999999999999999999", typeof(long))]
    [InlineData("1.5", typeof(int))]
    [InlineData("2", typeof(bool))]
    [InlineData("not-a-guid", typeof(Guid))]
    [InlineData("12:34", typeof(DateTime))]
    [InlineData("1:9", typeof(DateTime))]
    [InlineData("-5:0", typeof(DateTime))]
    [InlineData("5", typeof(DateTimeOffset))]
    [InlineData("99999999", typeof(DateOnly))]
    [InlineData("x", typeof(decimal))]
    public void A_Value_Of_The_Wrong_Shape_Is_Rejected_Not_Thrown(string raw, Type type)
    {
        Assert.False(GridKeysetValueCodec.TryParse(raw, type, out _));
    }

    [Theory]
    [InlineData(typeof(byte[]))]
    [InlineData(typeof(object))]
    [InlineData(typeof(List<int>))]
    public void Types_That_Cannot_Order_A_Page_Are_Not_Supported(Type type)
    {
        Assert.False(GridKeysetValueCodec.IsSupported(type));
    }

    [Fact]
    public void A_Cursor_Round_Trips_And_Is_Safe_In_A_Url()
    {
        string?[] values = ["639080181120000000:1", null, "a/b+c=d&e", "ñ"];

        var token = GridKeysetCursor.Encode(backward: true, "k.StartedAt:d,k.Id:d", values);

        Assert.Matches("^[A-Za-z0-9_-]+$", token);
        Assert.True(GridKeysetCursor.TryDecode(token, out var backward, out var order, out var decoded));
        Assert.True(backward);
        Assert.Equal("k.StartedAt:d,k.Id:d", order);
        Assert.Equal(values, decoded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!not-base64!!!")]
    [InlineData("bm90IGpzb24")]                                    // "not json"
    [InlineData("W10")]                                            // []
    [InlineData("eyJkIjoibiJ9")]                                   // {"d":"n"}
    [InlineData("eyJkIjoieCIsIm8iOiJhIiwidiI6W119")]               // direction "x"
    [InlineData("eyJkIjoibiIsIm8iOiJhIiwidiI6WzEsMl19")]           // numbers where strings belong
    [InlineData("eyJkIjoibiIsIm8iOiJhIiwidiI6e319")]               // an object where the list belongs
    [InlineData("eyJkIjoibiIsIm8iOjUsInYiOltdfQ")]                 // a number as the order
    public void A_Token_That_Is_Not_A_Cursor_Is_Rejected_Not_Thrown(string? token)
    {
        Assert.False(GridKeysetCursor.TryDecode(token, out _, out _, out _));
    }

    [Fact]
    public void A_Cursor_Has_A_Size_Limit()
    {
        Assert.False(GridKeysetCursor.TryDecode(new string('A', GridKeysetCursor.MaxLength + 1), out _, out _, out _));

        var tooMany = GridKeysetCursor.Encode(false, "o", Enumerable.Repeat<string?>("1", GridKeysetCursor.MaxValues + 1).ToList());
        Assert.False(GridKeysetCursor.TryDecode(tooMany, out _, out _, out _));
    }

    // ---- the plan --------------------------------------------------------------------------------

    // Keyset paging orders in the database, so its columns are expressions.
    private static GridOptions<Person> Keyset(Action<GridKeysetBuilder<Person>>? keys = null) =>
        new Builders.GridOptionsBuilder<Person>()
            .WithId("people")
            .AddColumn(p => p.Id, c => c.Filterable(false))
            .AddColumn(p => p.Name, c => c.Searchable())
            .AddColumn(p => p.City)
            .AddColumn(p => p.Salary)
            .AddColumn(p => p.BirthDate)
            .WithKeysetPaging(keys ?? (k => k.Descending(p => p.BirthDate).Ascending(p => p.Id)))
            .Build();

    private static GridQuery Query(params SortDescriptor[] sorts) => new(new PageRequest(1, 10), sorts, []);

    [Fact]
    public void A_Grid_Without_Keyset_Paging_Has_No_Plan()
    {
        Assert.Null(GridKeysetPlan<Person>.Create(TestGrid.Options(), Query()));
    }

    [Fact]
    public void The_Plan_Is_The_Users_Sort_Followed_By_The_Declared_Keys()
    {
        var plan = GridKeysetPlan<Person>.Create(Keyset(), Query(new SortDescriptor("name", SortDirection.Descending)))!;

        Assert.Equal(["c.name", "k.BirthDate", "k.Id"], plan.Parts.Select(static p => p.Name));
        Assert.Equal([true, true, false], plan.Parts.Select(static p => p.Descending));

        // Sorting by a declared key does not repeat it: the user's direction stands.
        var byKey = GridKeysetPlan<Person>.Create(Keyset(), Query(new SortDescriptor("birthDate", SortDirection.Ascending)))!;
        Assert.Equal(["c.birthDate", "k.Id"], byKey.Parts.Select(static p => p.Name));
        Assert.Equal([false, false], byKey.Parts.Select(static p => p.Descending));
    }

    [Fact]
    public void A_Cursor_Is_Only_Read_By_The_Order_And_Filters_It_Was_Made_For()
    {
        var options = Keyset();
        var query = Query();
        var plan = GridKeysetPlan<Person>.Create(options, query)!;
        var cursor = plan.CreateCursor(TestGrid.People[1], backward: false);

        Assert.True(plan.TryReadCursor(cursor, out var backward, out var values));
        Assert.False(backward);
        Assert.Equal([new DateOnly(1985, 11, 2), 2], values);

        // Other filters, another search, another declared order: each is a different list of rows.
        var filtered = query with { Filters = [new FilterDescriptor("city", FilterOperator.Equals, "Lima")] };
        Assert.False(GridKeysetPlan<Person>.Create(options, filtered)!.TryReadCursor(cursor, out _, out _));

        var searched = query with { Search = "ana" };
        Assert.False(GridKeysetPlan<Person>.Create(options, searched)!.TryReadCursor(cursor, out _, out _));

        var otherOrder = Keyset(k => k.Ascending(p => p.BirthDate).Ascending(p => p.Id));
        Assert.False(GridKeysetPlan<Person>.Create(otherOrder, query)!.TryReadCursor(cursor, out _, out _));

        // The same filters in the same request are the same list.
        var again = GridKeysetPlan<Person>.Create(options, query with { Paging = new PageRequest(1, 50) })!;
        Assert.True(again.TryReadCursor(cursor, out _, out _));
    }

    [Fact]
    public void A_Cursor_With_Values_Of_The_Wrong_Type_Or_Number_Is_Not_Read()
    {
        var plan = GridKeysetPlan<Person>.Create(Keyset(), Query())!;

        string Forge(params string?[] values) => GridKeysetCursor.Encode(false, plan.Signature, values);

        Assert.False(plan.TryReadCursor(Forge("1"), out _, out _));
        Assert.False(plan.TryReadCursor(Forge("1", "2", "3"), out _, out _));
        Assert.False(plan.TryReadCursor(Forge("not-a-date", "2"), out _, out _));
        Assert.False(plan.TryReadCursor(Forge("739000", "x"), out _, out _));
        Assert.False(plan.TryReadCursor(Forge("739000", null), out _, out _));
        Assert.True(plan.TryReadCursor(Forge("739000", "2"), out _, out _));
    }

    // ---- the request ------------------------------------------------------------------------------

    private static GridRequestValues Values(params (string Key, string[] Values)[] entries) =>
        new(entries.Select(e => new KeyValuePair<string, IReadOnlyList<string>>(e.Key, e.Values)));

    [Fact]
    public void A_Keyset_Grid_Reads_The_Cursor_And_Ignores_Page_Numbers_And_Grouping()
    {
        var normalization = GridRequestParser.Parse(
            Values(("cursor", ["abc"]), ("page", ["7"]), ("groupby", ["city"]), ("expand", ["Lima"])),
            Keyset());

        Assert.Equal("abc", normalization.Query.Cursor);
        Assert.Equal(1, normalization.Query.Paging.Page);
        Assert.Empty(normalization.Query.GroupFields);
    }

    [Fact]
    public void A_Paged_Grid_Does_Not_Read_A_Cursor()
    {
        var normalization = GridRequestParser.Parse(Values(("cursor", ["abc"]), ("page", ["7"])), TestGrid.Options());

        Assert.Null(normalization.Query.Cursor);
        Assert.Equal(7, normalization.Query.Paging.Page);
    }

    [Fact]
    public void A_Cursor_Longer_Than_The_Limit_Is_Dropped_At_The_Door()
    {
        var normalization = GridRequestParser.Parse(
            Values(("cursor", [new string('A', GridKeysetCursor.MaxLength + 1)])),
            Keyset());

        Assert.Null(normalization.Query.Cursor);
    }

    [Fact]
    public void Keyset_Paging_Needs_A_Declared_Order_And_Does_Not_Mix_With_Virtual_Scroll()
    {
        Assert.Throws<GridConfigurationException>(() => Keyset(_ => { }));
        Assert.Throws<GridConfigurationException>(() => Keyset(k => k.Ascending(p => p.Id).Descending(p => p.Id)));
        Assert.ThrowsAny<Exception>(() => Keyset(k => k.Ascending(p => p.Id).WithCountCap(0)));

        // Columns computed in memory cannot order a page in the database.
        var error = Assert.Throws<GridConfigurationException>(() => TestGrid.Options(b => b.WithKeysetPaging(k => k.Ascending(p => p.Id))));
        Assert.Contains("Sortable(false)", error.Message, StringComparison.Ordinal);

        Assert.Throws<GridConfigurationException>(() => new Builders.GridOptionsBuilder<Person>()
            .WithId("people")
            .AddColumn(p => p.Id)
            .WithVirtualScroll()
            .WithKeysetPaging(k => k.Ascending(p => p.Id))
            .Build());
    }

    [Fact]
    public void A_Range_Is_Parsed_Only_Where_The_Column_Asked_For_It()
    {
        var plain = GridRequestParser.Parse(Values(("filter", ["salary:between:1..5"])), TestGrid.Options());
        Assert.Empty(plain.Query.Filters);

        var options = TestGrid.Options(b => b
            .AddColumn("income", p => p.Salary, c => c.WithRangeFilter())
            .AddColumn("born", p => p.BirthDate, c => c.WithRangeFilter()));

        var ranged = GridRequestParser.Parse(
            Values(("filter", ["income:between:50000..70000", "born:between:..1990-12-31", "income:between:x..y"])),
            options);

        Assert.Equal(2, ranged.Query.Filters.Count);
        Assert.All(ranged.Query.Filters, static f => Assert.Equal(FilterOperator.Between, f.Operator));
        Assert.Single(ranged.InvalidFilters);
    }

    [Theory]
    [InlineData("1..5", "1", "5")]
    [InlineData("1..", "1", null)]
    [InlineData("..5", null, "5")]
    [InlineData(" 2026-01-01 .. 2026-01-31 ", "2026-01-01", "2026-01-31")]
    public void A_Range_Splits_On_Two_Dots(string raw, string? from, string? to)
    {
        Assert.True(FilterRange.TrySplit(raw, out var actualFrom, out var actualTo));
        Assert.Equal(from, actualFrom);
        Assert.Equal(to, actualTo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("5")]
    [InlineData(null)]
    public void A_Range_Needs_At_Least_One_End(string? raw)
    {
        Assert.False(FilterRange.TrySplit(raw, out _, out _));
    }
}
