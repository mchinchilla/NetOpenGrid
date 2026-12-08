using System.Text;
using System.Text.RegularExpressions;
using NetOpenGrid.Infrastructure.Assets;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// The client runtime rebuilds the query string from grid state alone, which drops anything else in the
/// URL: what the host page put there and, on a page with several grids, the state of the others.
/// <c>otherParams</c> collects those parameters, and they are merged ONLY where the address bar is
/// written.
///
/// <para><b>What these tests are.</b> Assertions over the shipped
/// <see cref="EmbeddedGridAssets.ClientRuntime"/> source. How the merge behaves at run time is covered
/// where the runtime runs (<c>ClientStateEventTests</c>, <c>ClientUrlStateTests</c>); what these pin is
/// the part a later edit is most likely to break by accident: <b>where</b> the merge is applied. That
/// placement is the whole safety argument, so it is worth a test even in this weaker form.</para>
/// </summary>
public class HostParamPreservationTests
{
    private static string ClientRuntime =>
        Encoding.UTF8.GetString(EmbeddedGridAssets.ClientRuntime.Bytes);

    [Fact]
    public void The_Client_Runtime_Carries_Other_Parameters_Through()
    {
        var js = ClientRuntime;

        Assert.Contains("const otherParams = (state) =>", js, StringComparison.Ordinal);
        Assert.Contains("const GRID_PARAMS = new Set(", js, StringComparison.Ordinal);
    }

    /// <summary>
    /// The merge must not reach <c>toParams</c> itself. That function also builds the
    /// <c>/values</c> fetches, the export URL and the query persisted in a saved view: merging
    /// there would bake whatever was in the URL into stored state and, with several grids, hand one
    /// grid's state to another.
    ///
    /// <para>One application, in the function that writes the address, which holds the only
    /// <c>history.replaceState</c> of the file.</para>
    /// </summary>
    [Fact]
    public void The_Merge_Is_Applied_Only_Where_The_Address_Bar_Is_Written()
    {
        var js = ClientRuntime;

        // Counted as applications, not as mentions of the name — the surrounding comments
        // reference it too, and a test that breaks when a comment is reworded is noise.
        var applications = js.Split("otherParams(").Length - 1;
        Assert.Equal(1, applications);
        Assert.Contains("const others = otherParams(state);", js, StringComparison.Ordinal);

        // Every caller of toParams outside writeAddress passes `this` (the Alpine component): the
        // /values fetches, the export URL and the saved-view query. None of them may be merged.
        Assert.DoesNotContain("otherParams(this", js, StringComparison.Ordinal);

        // The address is written in one place only, and the merge sits right before it: it cannot
        // have drifted onto a fetch without this failing.
        Assert.Equal(1, js.Split("history.replaceState(").Length - 1);
        var mergeAt = js.IndexOf("const others = otherParams(state);", StringComparison.Ordinal);
        var replaceStateAt = js.IndexOf("window.history.replaceState", mergeAt, StringComparison.Ordinal);
        Assert.InRange(replaceStateAt - mergeAt, 0, 400);

        // The prefix a grid has in the address is put on in one place too, and never by toParams.
        Assert.Equal(1, js.Split("${state.urlPrefix}.${key}").Length - 1);
    }

    /// <summary>
    /// GRID_PARAMS must cover EVERY key <c>toParams</c> can emit, so the keys are read back out of
    /// <c>toParams</c> rather than restated here — a hand-kept list is exactly what drifts.
    ///
    /// <para>It drifted once already: the set was first written from
    /// <c>GridRequestParser</c>'s server-side constants, which omit <c>cols</c> and <c>hide</c>
    /// because a different server path reads those. The client emitted them anyway, so both were
    /// treated as the host page's, re-appended on every address-bar write, and the query string
    /// grew a second contradictory <c>cols</c> per interaction until the row fetch failed.</para>
    /// </summary>
    [Fact]
    public void Grid_Params_Covers_Every_Key_ToParams_Emits()
    {
        var js = ClientRuntime;

        var start = js.IndexOf("const GRID_PARAMS = new Set(", StringComparison.Ordinal);
        Assert.True(start >= 0, "GRID_PARAMS is missing from the client runtime.");
        var declared = js[start..js.IndexOf("]);", start, StringComparison.Ordinal)];

        var bodyStart = js.IndexOf("function toParams(", StringComparison.Ordinal);
        Assert.True(bodyStart >= 0, "toParams is missing from the client runtime.");
        var body = js[bodyStart..js.IndexOf("\n  }", bodyStart, StringComparison.Ordinal)];

        var emitted = Regex
            .Matches(body, @"params\.(?:set|append)\(\s*'(?<key>[A-Za-z]+)'")
            .Select(m => m.Groups["key"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(emitted);

        foreach (var key in emitted)
        {
            Assert.True(
                declared.Contains($"'{key}'", StringComparison.Ordinal),
                $"toParams emits '{key}' but GRID_PARAMS does not list it, so it would be treated "
                + "as a host parameter and re-appended on every address-bar write.");
        }
    }
}
