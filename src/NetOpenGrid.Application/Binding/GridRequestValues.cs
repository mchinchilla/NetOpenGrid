namespace NetOpenGrid.Application.Binding;

/// <summary>
/// Transport-agnostic multi-value request representation (query string / form / headers).
/// </summary>
public sealed class GridRequestValues
{
    private static readonly IReadOnlyDictionary<string, string> NoContext =
        new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase);

    private IReadOnlyDictionary<string, IReadOnlyList<string>> _values;

    public static GridRequestValues Empty { get; } =
        new(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal));

    public GridRequestValues(IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> entries)
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (key, values) in entries)
        {
            map[key] = values is IReadOnlyList<string> list ? list : [.. values];
        }

        _values = map;
        Context = NoContext;
    }

    /// <summary>A copy to change: every With… keeps whatever it does not name.</summary>
    private GridRequestValues Copy() => (GridRequestValues)MemberwiseClone();

    /// <summary>
    /// The services of the request these values came from (<c>HttpContext.RequestServices</c>);
    /// <c>HttpRequest.ToGridRequestValues()</c> fills it in. Column callbacks that need the host's
    /// scoped services, such as <c>FilterValueLabels</c>, get it from here, and so does a data source
    /// built per request. Null outside a request.
    /// </summary>
    public IServiceProvider? Services { get; private set; }

    /// <summary>
    /// Values that do not come from the browser's query string: the route values of the request
    /// (<c>HttpRequest.ToGridRequestValues()</c> copies them) plus whatever the host added with
    /// <see cref="WithContext(string, string?)"/>. A grid reads its context parameters
    /// (<c>WithContextParameters</c>) from here, and the data URLs of a grid mounted under a route
    /// with parameters (<c>/c/{tenant}/grids</c>) are built with them. Names compare without case.
    /// </summary>
    public IReadOnlyDictionary<string, string> Context { get; private set; }

    /// <summary>
    /// The concrete prefix of the grid's data endpoints for this request (<c>/c/acme/grids</c>), when
    /// it is already known: the endpoints set it from their own URL, and a host may set it by hand.
    /// Null lets the grid work it out from its mounts and <see cref="Context"/>.
    /// </summary>
    public string? RoutePrefix { get; private set; }

    /// <summary>
    /// Path of the request the grid is being rendered for (<c>/c/acme/calls</c>);
    /// <c>HttpRequest.ToGridRequestValues()</c> fills it in. With several <c>MapNetOpenGrid</c>
    /// mounts, a fragment publishes the one closest to this path: a grid on a page under
    /// <c>/admin</c> keeps talking to <c>/admin/grids</c>, the same grid under <c>/c/acme</c> talks
    /// to <c>/c/acme/grids</c>.
    /// </summary>
    public string? RequestPath { get; private set; }

    /// <summary>The same values, bound to the services of a request.</summary>
    public GridRequestValues WithServices(IServiceProvider? services)
    {
        var copy = Copy();
        copy.Services = services;
        return copy;
    }

    /// <summary>The same values, for a request to this path (see <see cref="RequestPath"/>).</summary>
    public GridRequestValues WithRequestPath(string? path)
    {
        var copy = Copy();
        copy.RequestPath = string.IsNullOrWhiteSpace(path) ? null : path;
        return copy;
    }

    /// <summary>
    /// The same values with one more context value, set by the host in code: a parent id the page
    /// knows but its own route names differently, a tenant resolved elsewhere. A null or empty
    /// <paramref name="value"/> removes it.
    /// </summary>
    public GridRequestValues WithContext(string name, string? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var context = new Dictionary<string, string>(Context, StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(value))
        {
            context.Remove(name);
        }
        else
        {
            context[name] = value;
        }

        var copy = Copy();
        copy.Context = context;
        return copy;
    }

    /// <summary>The same values with these context values added (later names win; null or empty values are skipped).</summary>
    public GridRequestValues WithContext(IEnumerable<KeyValuePair<string, string?>> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var context = new Dictionary<string, string>(Context, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in values)
        {
            if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrEmpty(value))
            {
                context[name] = value;
            }
        }

        var copy = Copy();
        copy.Context = context;
        return copy;
    }

    /// <summary>The same values with the data endpoints' prefix stated outright (see <see cref="RoutePrefix"/>).</summary>
    public GridRequestValues WithRoutePrefix(string? routePrefix)
    {
        var copy = Copy();
        copy.RoutePrefix = string.IsNullOrWhiteSpace(routePrefix) ? null : routePrefix.TrimEnd('/');
        return copy;
    }

    /// <summary>
    /// Where the grid keeps its state in the address for this render, whatever the grid was
    /// configured with (<c>WithUrlState</c> on its builder). The prefix belongs to the page that puts
    /// the grids together: the same grid can be alone on one page and one of three on another. Null
    /// leaves the grid's own setting.
    /// </summary>
    public Options.GridUrlState? UrlState { get; private set; }

    /// <summary>The same values, with the grid's place in the address stated for this render (see <see cref="UrlState"/>).</summary>
    public GridRequestValues WithUrlState(Options.GridUrlState? state)
    {
        var copy = Copy();
        copy.UrlState = state;
        return copy;
    }

    /// <summary>
    /// The grid is being rendered as the detail of a row of another grid: the client asked for it
    /// with <c>X-NetGrid-Detail: true</c> (<c>HttpRequest.ToGridRequestValues()</c> reads the header).
    /// Such a grid stays out of the address unless it was given a prefix, and the query string of its
    /// own request is not the page's.
    /// </summary>
    public bool IsDetail { get; private set; }

    /// <summary>The same values, marked as the render of a row's detail (see <see cref="IsDetail"/>).</summary>
    public GridRequestValues AsDetail(bool detail = true)
    {
        var copy = Copy();
        copy.IsDetail = detail;
        return copy;
    }

    /// <summary>
    /// A bag that lives as long as the request (<c>HttpContext.Items</c>;
    /// <c>HttpRequest.ToGridRequestValues()</c> fills it in). The grids rendered for one request note
    /// there which part of the address each one uses, so two that would share it are reported. Null
    /// outside a request: nothing is noted.
    /// </summary>
    public IDictionary<object, object?>? Items { get; private set; }

    /// <summary>The same values, with the request's bag (see <see cref="Items"/>).</summary>
    public GridRequestValues WithItems(IDictionary<object, object?>? items)
    {
        var copy = Copy();
        copy.Items = items;
        return copy;
    }

    /// <summary>
    /// Whether this render waits to be seen before it loads its rows, whatever the grid was
    /// configured with (<c>WithDeferredLoad</c> on its builder): the page knows which of its grids
    /// start hidden. Null leaves the grid's own setting.
    /// </summary>
    public bool? Deferred { get; private set; }

    /// <summary>The same values, with deferred load stated for this render (see <see cref="Deferred"/>).</summary>
    public GridRequestValues WithDeferredLoad(bool deferred = true)
    {
        var copy = Copy();
        copy.Deferred = deferred;
        return copy;
    }

    /// <summary>
    /// Whether this render leaves out every way of exporting (the toolbar button and the one of the selection bar),
    /// whatever the grid was configured with: this user may read the rows but not download them.
    /// </summary>
    /// <remarks>
    /// It only shapes the page. Whether <c>…/export</c> answers is decided by the host, with the authorization of the
    /// endpoints or with <c>WithExportGuard</c>.
    /// </remarks>
    public bool ExportHidden { get; private set; }

    /// <summary>The same values, for a render that offers no export (see <see cref="ExportHidden"/>).</summary>
    public GridRequestValues WithoutExport(bool hidden = true)
    {
        var copy = Copy();
        copy.ExportHidden = hidden;
        return copy;
    }

    /// <summary>
    /// The same request (services, context, paths and the rest) with these parameters in place of
    /// its own.
    /// </summary>
    internal GridRequestValues WithValues(IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (key, values) in entries)
        {
            map[key] = values;
        }

        var copy = Copy();
        copy._values = map;
        return copy;
    }

    public string? Get(string name) =>
        _values.TryGetValue(name, out var all) && all.Count > 0 ? all[0] : null;

    public IReadOnlyList<string> GetAll(string name) =>
        _values.TryGetValue(name, out var all) ? all : [];
}
