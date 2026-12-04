namespace NetOpenGrid.Application.Binding;

/// <summary>
/// Transport-agnostic multi-value request representation (query string / form / headers).
/// </summary>
public sealed class GridRequestValues
{
    private static readonly IReadOnlyDictionary<string, string> NoContext =
        new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlyDictionary<string, IReadOnlyList<string>> _values;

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

    private GridRequestValues(
        IReadOnlyDictionary<string, IReadOnlyList<string>> values,
        IServiceProvider? services,
        IReadOnlyDictionary<string, string> context,
        string? routePrefix,
        string? requestPath)
    {
        _values = values;
        Services = services;
        Context = context;
        RoutePrefix = routePrefix;
        RequestPath = requestPath;
    }

    /// <summary>
    /// The services of the request these values came from (<c>HttpContext.RequestServices</c>);
    /// <c>HttpRequest.ToGridRequestValues()</c> fills it in. Column callbacks that need the host's
    /// scoped services, such as <c>FilterValueLabels</c>, get it from here, and so does a data source
    /// built per request. Null outside a request.
    /// </summary>
    public IServiceProvider? Services { get; }

    /// <summary>
    /// Values that do not come from the browser's query string: the route values of the request
    /// (<c>HttpRequest.ToGridRequestValues()</c> copies them) plus whatever the host added with
    /// <see cref="WithContext(string, string?)"/>. A grid reads its context parameters
    /// (<c>WithContextParameters</c>) from here, and the data URLs of a grid mounted under a route
    /// with parameters (<c>/c/{tenant}/grids</c>) are built with them. Names compare without case.
    /// </summary>
    public IReadOnlyDictionary<string, string> Context { get; }

    /// <summary>
    /// The concrete prefix of the grid's data endpoints for this request (<c>/c/acme/grids</c>), when
    /// it is already known: the endpoints set it from their own URL, and a host may set it by hand.
    /// Null lets the grid work it out from its mounts and <see cref="Context"/>.
    /// </summary>
    public string? RoutePrefix { get; }

    /// <summary>
    /// Path of the request the grid is being rendered for (<c>/c/acme/calls</c>);
    /// <c>HttpRequest.ToGridRequestValues()</c> fills it in. With several <c>MapNetOpenGrid</c>
    /// mounts, a fragment publishes the one closest to this path: a grid on a page under
    /// <c>/admin</c> keeps talking to <c>/admin/grids</c>, the same grid under <c>/c/acme</c> talks
    /// to <c>/c/acme/grids</c>.
    /// </summary>
    public string? RequestPath { get; }

    /// <summary>The same values, bound to the services of a request.</summary>
    public GridRequestValues WithServices(IServiceProvider? services) => new(_values, services, Context, RoutePrefix, RequestPath);

    /// <summary>The same values, for a request to this path (see <see cref="RequestPath"/>).</summary>
    public GridRequestValues WithRequestPath(string? path) =>
        new(_values, Services, Context, RoutePrefix, string.IsNullOrWhiteSpace(path) ? null : path);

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

        return new GridRequestValues(_values, Services, context, RoutePrefix, RequestPath);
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

        return new GridRequestValues(_values, Services, context, RoutePrefix, RequestPath);
    }

    /// <summary>The same values with the data endpoints' prefix stated outright (see <see cref="RoutePrefix"/>).</summary>
    public GridRequestValues WithRoutePrefix(string? routePrefix) =>
        new(_values, Services, Context, string.IsNullOrWhiteSpace(routePrefix) ? null : routePrefix.TrimEnd('/'), RequestPath);

    public string? Get(string name) =>
        _values.TryGetValue(name, out var all) && all.Count > 0 ? all[0] : null;

    public IReadOnlyList<string> GetAll(string name) =>
        _values.TryGetValue(name, out var all) ? all : [];
}
