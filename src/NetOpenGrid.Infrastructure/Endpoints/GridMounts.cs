using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace NetOpenGrid.Infrastructure.Endpoints;

/// <summary>
/// Marks the rows endpoint of one <c>MapNetOpenGrid</c> call, so the grid can find its mounts
/// among the application's endpoints: a mount made on a route group only learns its full route
/// (<c>/c/{tenant}/grids</c>) once the application builds its endpoints.
/// </summary>
internal sealed class GridMountMetadata(bool throughGroup)
{
    /// <summary>The mount was made on a <see cref="RouteGroupBuilder"/> (its prefix is not the whole route).</summary>
    public bool ThroughGroup { get; } = throughGroup;
}

/// <summary>
/// One place the grid's data endpoints are mounted at: the route in front of
/// <c>/{gridId}/rows</c>, which may hold parameters (<c>/c/{tenant}/grids</c>).
/// </summary>
internal sealed class GridMount
{
    private readonly RoutePatternPathSegment[] _segments;

    private GridMount(RoutePatternPathSegment[] segments, string[] parameters, bool throughGroup)
    {
        _segments = segments;
        Parameters = parameters;
        ThroughGroup = throughGroup;
    }

    /// <summary>Names of the route parameters in the mount's prefix.</summary>
    public IReadOnlyList<string> Parameters { get; }

    public bool ThroughGroup { get; }

    /// <summary>
    /// Only mounts the grid cannot know from its options take part in the choice of a fragment's
    /// prefix: one with route parameters, or one made on a route group. A plain
    /// <c>app.MapNetOpenGrid()</c> keeps publishing its prefix as it always did.
    /// </summary>
    public bool IsDiscovered => ThroughGroup || Parameters.Count > 0;

    public bool Provides(string parameter)
    {
        foreach (var name in Parameters)
        {
            if (string.Equals(name, parameter, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The mount's prefix with its parameters filled in from <paramref name="values"/>
    /// (<c>/c/acme/grids</c>). False when a parameter has no value.
    /// </summary>
    public bool TryResolve(IReadOnlyDictionary<string, string> values, out string prefix)
    {
        var builder = new System.Text.StringBuilder();

        foreach (var segment in _segments)
        {
            builder.Append('/');
            foreach (var part in segment.Parts)
            {
                switch (part)
                {
                    case RoutePatternLiteralPart literal:
                        builder.Append(literal.Content);
                        break;
                    case RoutePatternSeparatorPart separator:
                        builder.Append(separator.Content);
                        break;
                    case RoutePatternParameterPart parameter:
                        if (!values.TryGetValue(parameter.Name, out var value) || string.IsNullOrEmpty(value))
                        {
                            prefix = string.Empty;
                            return false;
                        }

                        builder.Append(parameter.IsCatchAll
                            ? string.Join('/', value.Split('/').Select(Uri.EscapeDataString))
                            : Uri.EscapeDataString(value));
                        break;
                }
            }
        }

        prefix = builder.ToString();
        return true;
    }

    /// <summary>The mount of a rows endpoint: its route without the trailing <c>/{gridId}/rows</c>.</summary>
    public static GridMount? From(RouteEndpoint endpoint, GridMountMetadata metadata)
    {
        var segments = endpoint.RoutePattern.PathSegments;
        if (segments.Count < 2)
        {
            return null;
        }

        var prefix = segments.Take(segments.Count - 2).ToArray();
        var parameters = prefix
            .SelectMany(static s => s.Parts)
            .OfType<RoutePatternParameterPart>()
            .Select(static p => p.Name)
            .ToArray();

        return new GridMount(prefix, parameters, metadata.ThroughGroup);
    }
}

/// <summary>The mounts of an application, read from its endpoints and kept until they change.</summary>
internal static class GridMountTable
{
    private static readonly ConditionalWeakTable<EndpointDataSource, Snapshot> Cache = new();

    /// <summary>Every mount of the application these services belong to; empty outside one.</summary>
    public static IReadOnlyList<GridMount> For(IServiceProvider? services)
    {
        if (services?.GetService<EndpointDataSource>() is not { } source)
        {
            return [];
        }

        var endpoints = source.Endpoints;
        if (Cache.TryGetValue(source, out var snapshot) && ReferenceEquals(snapshot.Endpoints, endpoints))
        {
            return snapshot.Mounts;
        }

        var mounts = new List<GridMount>();
        foreach (var endpoint in endpoints)
        {
            if (endpoint is RouteEndpoint route &&
                route.Metadata.GetMetadata<GridMountMetadata>() is { } metadata &&
                GridMount.From(route, metadata) is { } mount)
            {
                mounts.Add(mount);
            }
        }

        Cache.AddOrUpdate(source, new Snapshot(endpoints, mounts));
        return mounts;
    }

    private sealed record Snapshot(IReadOnlyList<Endpoint> Endpoints, IReadOnlyList<GridMount> Mounts);
}
