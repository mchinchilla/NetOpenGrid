using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Builders;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Domain;
using Xunit;

namespace NetOpenGrid.Application.Tests;

public class GridUrlStateTests
{
    private sealed record Row(int Id);

    [Theory]
    [InlineData("tops")]
    [InlineData("a1")]
    [InlineData("top_10")]
    [InlineData("x-y")]
    [InlineData("a")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345")]     // 32 characters: the longest
    public void Prefixed_Accepts(string prefix)
    {
        var state = GridUrlState.Prefixed(prefix);

        Assert.Equal(GridUrlStateMode.Prefixed, state.Mode);
        Assert.Equal(prefix, state.Prefix);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("1a")]
    [InlineData("a.b")]
    [InlineData("a b")]
    [InlineData("tops\n")]                               // a trailing line break is not part of a name
    [InlineData("_a")]
    [InlineData("ñu")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]    // 33
    public void Prefixed_Rejects(string prefix)
    {
        var error = Assert.Throws<GridConfigurationException>(() => GridUrlState.Prefixed(prefix));
        Assert.Contains("prefix", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Prefixed_Rejects_Null() =>
        Assert.Throws<GridConfigurationException>(() => GridUrlState.Prefixed(null!));

    [Fact]
    public void Root_And_None_Are_Singletons()
    {
        Assert.Same(GridUrlState.Root, GridUrlState.Root);
        Assert.Same(GridUrlState.None, GridUrlState.None);
        Assert.Equal(GridUrlStateMode.Root, GridUrlState.Root.Mode);
        Assert.Equal(GridUrlStateMode.None, GridUrlState.None.Mode);
        Assert.Null(GridUrlState.Root.Prefix);
        Assert.Null(GridUrlState.None.Prefix);
        Assert.Equal('.', GridUrlState.Separator);
    }

    [Fact]
    public void A_Grid_Has_No_Mode_Of_Its_Own_Until_It_Is_Given_One()
    {
        var plain = new GridOptionsBuilder<Row>().WithId("rows").AddColumn("id", r => r.Id).Build();
        Assert.Null(plain.UrlState);

        var prefixed = new GridOptionsBuilder<Row>().WithId("rows").AddColumn("id", r => r.Id)
            .WithUrlState(GridUrlState.Prefixed("rows")).Build();
        Assert.Equal("rows", prefixed.UrlState!.Prefix);
    }

    [Fact]
    public void WithUrlState_Refuses_Null() =>
        Assert.Throws<ArgumentNullException>(() => new GridOptionsBuilder<Row>().WithId("rows").WithUrlState(null!));

    [Fact]
    public void Request_Values_Carry_The_Mode_Of_One_Render()
    {
        var values = GridRequestValues.Empty;
        Assert.Null(values.UrlState);
        Assert.False(values.IsDetail);
        Assert.Null(values.Items);

        var items = new Dictionary<object, object?>();
        var changed = values
            .WithUrlState(GridUrlState.None)
            .AsDetail()
            .WithItems(items)
            // Every other With… keeps them.
            .WithContext("tenant", "acme")
            .WithRoutePrefix("/x")
            .WithRequestPath("/page")
            .WithServices(null);

        Assert.Same(GridUrlState.None, changed.UrlState);
        Assert.True(changed.IsDetail);
        Assert.Same(items, changed.Items);
        Assert.Equal("acme", changed.Context["tenant"]);
        Assert.Equal("/x", changed.RoutePrefix);
        Assert.Equal("/page", changed.RequestPath);

        Assert.Null(changed.WithUrlState(null).UrlState);
        Assert.False(changed.AsDetail(false).IsDetail);
        Assert.Null(GridRequestValues.Empty.UrlState);      // the shared empty instance was not touched
    }

    [Fact]
    public void WithValues_Replaces_The_Parameters_And_Keeps_The_Rest()
    {
        var values = new GridRequestValues([new("page", ["3"]), new("tops.page", ["2"])])
            .WithContext("tenant", "acme")
            .AsDetail();

        var translated = values.WithValues([new("page", values.GetAll("tops.page"))]);

        Assert.Equal("2", translated.Get("page"));
        Assert.Null(translated.Get("tops.page"));
        Assert.Equal("acme", translated.Context["tenant"]);
        Assert.True(translated.IsDetail);
        Assert.Equal("3", values.Get("page"));
    }
}
