namespace NetOpenGrid.Domain.GridQuerying;

/// <summary>
/// What a request brings besides the query itself: the request's own services and the grid's
/// context parameters (<c>WithContextParameters</c>).
/// <para>
/// Context parameters come from the route (<c>/c/{tenant}/grids/…</c>, <c>/plans/{planId}/…</c>) or
/// from values the host sets in code; never from the query string the browser sends. A data source
/// built per request receives this to compose its <c>IQueryable</c>.
/// </para>
/// </summary>
public sealed class GridRequestContext
{
    private static readonly IReadOnlyDictionary<string, string> NoParameters =
        new Dictionary<string, string>(0, StringComparer.OrdinalIgnoreCase);

    /// <summary>No request: no parameters and a provider that resolves nothing.</summary>
    public static GridRequestContext Empty { get; } = new(NoServiceProvider.Instance, NoParameters, hasRequestServices: false);

    public GridRequestContext(IServiceProvider? services, IReadOnlyDictionary<string, string>? parameters)
        : this(services ?? NoServiceProvider.Instance, parameters ?? NoParameters, services is not null)
    {
    }

    private GridRequestContext(IServiceProvider services, IReadOnlyDictionary<string, string> parameters, bool hasRequestServices)
    {
        Services = services;
        Parameters = parameters;
        HasRequestServices = hasRequestServices;
    }

    /// <summary>
    /// The services of the current request (<c>HttpContext.RequestServices</c>): the host's scoped
    /// services, such as its <c>DbContext</c> with the tenant already resolved. Outside a request it
    /// is a provider that resolves nothing (see <see cref="HasRequestServices"/>).
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>False when the grid was called without a request (hand-built values with no services).</summary>
    public bool HasRequestServices { get; }

    /// <summary>The grid's declared context parameters, by name (names compare without case, like route values).</summary>
    public IReadOnlyDictionary<string, string> Parameters { get; }

    /// <summary>The value of a declared context parameter. Throws when the grid does not declare it.</summary>
    public string this[string name] =>
        Parameters.TryGetValue(name, out var value)
            ? value
            : throw new KeyNotFoundException(
                $"The grid has no context parameter '{name}'. Declare it with WithContextParameters(\"{name}\").");

    public bool TryGetValue(string name, out string value)
    {
        if (Parameters.TryGetValue(name, out var found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private sealed class NoServiceProvider : IServiceProvider
    {
        public static NoServiceProvider Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}
