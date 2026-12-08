using System.Text.RegularExpressions;
using NetOpenGrid.Domain;

namespace NetOpenGrid.Application.Options;

/// <summary>Where a grid keeps its state in the address of the page (see <see cref="GridUrlState"/>).</summary>
public enum GridUrlStateMode
{
    /// <summary>In the plain parameters: <c>page</c>, <c>sort</c>, <c>filter</c>…</summary>
    Root,

    /// <summary>In parameters of its own: <c>tops.page</c>, <c>tops.sort</c>…</summary>
    Prefixed,

    /// <summary>Nowhere: the grid neither reads the address nor writes it.</summary>
    None
}

/// <summary>
/// Where a grid keeps its state (page, sort, filters, search, grouping, columns) in the address of the
/// page it is on. One grid on a page uses the plain parameters (<see cref="Root"/>); with several, each
/// one but the first gets a prefix (<see cref="Prefixed"/>) or stays out of the address
/// (<see cref="None"/>). Two grids on one page must never share a key: they would overwrite each
/// other's parameters.
/// <para>
/// A grid that was given none is Root on a page and None when it is rendered as the detail of a row
/// (the request carries <c>X-NetGrid-Detail: true</c>). The requests a grid makes to its data
/// endpoints, its saved views and the <c>query</c> of <c>netgrid:state</c> never carry the prefix.
/// </para>
/// </summary>
public sealed partial class GridUrlState
{
    /// <summary>What separates the prefix from the parameter name: <c>tops.page</c>.</summary>
    public const char Separator = '.';

    private GridUrlState(GridUrlStateMode mode, string? prefix)
    {
        Mode = mode;
        Prefix = prefix;
    }

    /// <summary>The plain parameters of the address, as a single grid has always used them.</summary>
    public static GridUrlState Root { get; } = new(GridUrlStateMode.Root, null);

    /// <summary>The grid neither reads the address nor writes it; it still raises <c>netgrid:state</c>.</summary>
    public static GridUrlState None { get; } = new(GridUrlStateMode.None, null);

    /// <summary>
    /// Parameters of the grid's own: <c>{prefix}.page</c>, <c>{prefix}.sort</c>, <c>{prefix}.filter</c>…
    /// The prefix starts with a letter and has up to 32 letters, digits, <c>_</c> or <c>-</c>; no dot,
    /// so <c>prefix.name</c> splits one way only.
    /// </summary>
    /// <exception cref="GridConfigurationException">The prefix does not have that shape.</exception>
    public static GridUrlState Prefixed(string prefix)
    {
        if (prefix is null || !PrefixShape().IsMatch(prefix))
        {
            throw new GridConfigurationException(
                $"'{prefix}' is not a valid URL state prefix: it must start with a letter and have up to 32 letters, digits, '_' or '-' " +
                "(GridUrlState.Prefixed(\"tops\") keeps the grid's state in tops.page, tops.sort, tops.filter...).");
        }

        return new GridUrlState(GridUrlStateMode.Prefixed, prefix);
    }

    public GridUrlStateMode Mode { get; }

    /// <summary>The prefix, without the separator; null unless the mode is <see cref="GridUrlStateMode.Prefixed"/>.</summary>
    public string? Prefix { get; }

    /// <summary>
    /// What tells this grid's parameters apart from another's on the same page: empty for Root, the
    /// prefix for Prefixed, null for None (it has no parameters).
    /// </summary>
    internal string? Key => Mode switch
    {
        GridUrlStateMode.Root => string.Empty,
        GridUrlStateMode.Prefixed => Prefix,
        _ => null
    };

    public override string ToString() => Mode == GridUrlStateMode.Prefixed ? $"Prefixed(\"{Prefix}\")" : Mode.ToString();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,31}\\z")]
    private static partial Regex PrefixShape();
}
