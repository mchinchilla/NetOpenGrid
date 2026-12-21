using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NetOpenGrid.Application.Binding;
using NetOpenGrid.Application.Options;
using NetOpenGrid.Infrastructure.Assets;
using NetOpenGrid.Infrastructure.Binding;
using NetOpenGrid.Infrastructure.Runtime;

namespace NetOpenGrid.Infrastructure.Endpoints;

public sealed class NetOpenGridEndpointOptions
{
    public string Prefix { get; set; } = "/netgrid";
}

public static class NetOpenGridEndpointExtensions
{
    /// <summary>
    /// Mounts the grids' data endpoints (<c>{prefix}/{gridId}/rows|values|export</c> and the shell at
    /// <c>{prefix}/{gridId}</c>) and returns their group, for <c>RequireAuthorization</c> and
    /// endpoint filters.
    /// <para>
    /// It can be called more than once: each call is one more mount, with its own authorization. A
    /// mount may sit under a route with parameters, either on a route group
    /// (<c>app.MapGroup("/c/{tenant}").MapNetOpenGrid(o =&gt; o.Prefix = "/grids")</c>) or in the prefix
    /// itself. A grid rendered in a page then builds its data URLs with the route values of that
    /// page's request, and the grids that declare those parameters (<c>WithContextParameters</c>)
    /// receive them in their data source.
    /// </para>
    /// <para>
    /// The embedded assets (JS, vendor libraries, themes) are mapped once, anonymous, at the
    /// application's root, by the first call made on the application itself. A host whose only mount
    /// is on a route group calls <see cref="MapNetOpenGridAssets"/> on the application.
    /// </para>
    /// </summary>
    public static RouteGroupBuilder MapNetOpenGrid(
        this IEndpointRouteBuilder endpoints,
        Action<NetOpenGridEndpointOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var options = new NetOpenGridEndpointOptions();
        configure?.Invoke(options);

        var assetOptions = endpoints.ServiceProvider.GetService<NetOpenGridAssetOptions>() ?? new NetOpenGridAssetOptions();
        var prefix = options.Prefix.TrimEnd('/');
        var throughGroup = endpoints is RouteGroupBuilder;

        // A plain mount publishes its prefix to the client as it always did (the last one wins).
        // One under a route group, or with parameters of its own, is only known whole once the
        // endpoints are built: the grid finds it there when it renders (GridMountTable).
        if (!throughGroup && !prefix.Contains('{'))
        {
            assetOptions.RoutePrefix = prefix;
        }

        // Assets stay anonymous and outside the returned group; never under a route group, where
        // they would take its route parameters and its authorization.
        if (!throughGroup)
        {
            MapAssets(endpoints, assetOptions);
        }

        var data = endpoints.MapGroup(prefix);

        data.MapGet("/{gridId}/rows", async (string gridId, HttpContext http, CancellationToken cancellationToken) =>
        {
            if (ResolveRuntime(http, gridId) is not { } runtime)
            {
                return Results.NotFound($"Unknown grid '{gridId}'.");
            }

            var response = await runtime.RenderRowsAsync(http.Request.ToGridRequestValues(), cancellationToken);
            ApplyMetaHeaders(http, response);

            return Results.Text(response.Html, "text/html; charset=utf-8");
        }).WithMetadata(new GridMountMetadata(throughGroup));

        data.MapGet("/{gridId}/values", async (string gridId, HttpContext http, CancellationToken cancellationToken) =>
        {
            if (ResolveRuntime(http, gridId) is not { } runtime)
            {
                return Results.NotFound($"Unknown grid '{gridId}'.");
            }

            var field = http.Request.Query["field"].ToString();
            var json = await runtime.RenderValuesAsync(field, http.Request.ToGridRequestValues(), cancellationToken);
            http.Response.Headers.CacheControl = "no-store";

            return Results.Content(json, "application/json; charset=utf-8");
        });

        data.MapGet("/{gridId}/export", async (string gridId, HttpContext http, CancellationToken cancellationToken) =>
        {
            if (ResolveRuntime(http, gridId) is not { } runtime)
            {
                return Results.NotFound($"Unknown grid '{gridId}'.");
            }

            var format = http.Request.Query["format"].ToString().ToLowerInvariant() switch
            {
                "" or "csv" => GridExportFormats.Csv,
                "xlsx" => GridExportFormats.Xlsx,
                _ => GridExportFormats.None
            };

            if (format == GridExportFormats.None || (runtime.ExportFormats & format) == 0)
            {
                return Results.Text("This export format is not available for this grid.", "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
            }

            var export = await runtime.CreateExportAsync(http.Request.ToGridRequestValues(), format, cancellationToken);
            http.Response.Headers.CacheControl = "no-store";

            if (export.IsRefused)
            {
                return Results.Text(export.RefusalMessage, "text/plain; charset=utf-8", statusCode: StatusCodes.Status422UnprocessableEntity);
            }

            // The preflight (1.12): the client asks first, so a refusal is said in the grid and not as a page.
            if (http.Request.Query["check"] == "1")
            {
                return Results.NoContent();
            }

            return Results.Stream(
                output => export.WriteToAsync(output, cancellationToken),
                export.ContentType,
                fileDownloadName: export.FileName);
        });

        data.MapGet("/{gridId}", async (string gridId, HttpContext http, CancellationToken cancellationToken) =>
        {
            if (ResolveRuntime(http, gridId) is not { } runtime)
            {
                return Results.NotFound($"Unknown grid '{gridId}'.");
            }

            // The shell is served from the mount itself: its data URLs are this URL's siblings.
            var values = http.Request.ToGridRequestValues();
            if (ShellPrefix(http.Request.Path.Value, gridId) is { } mountPrefix)
            {
                values = values.WithRoutePrefix(mountPrefix);
            }

            var html = await runtime.RenderShellAsync(values, cancellationToken);
            return Results.Text(html, "text/html; charset=utf-8");
        });

        return data;
    }

    /// <summary>
    /// Maps the embedded assets (client runtime, vendor libraries, themes) under the asset prefix,
    /// anonymous. <see cref="MapNetOpenGrid"/> does it by itself when called on the application; call
    /// this on the application when every mount is on a route group. Calling it again does nothing.
    /// </summary>
    public static IEndpointRouteBuilder MapNetOpenGridAssets(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        if (endpoints is RouteGroupBuilder)
        {
            throw new InvalidOperationException(
                "MapNetOpenGridAssets must be called on the application (app.MapNetOpenGridAssets()), not on a route group: " +
                "the assets are served from a fixed, anonymous path.");
        }

        MapAssets(endpoints, endpoints.ServiceProvider.GetService<NetOpenGridAssetOptions>() ?? new NetOpenGridAssetOptions());
        return endpoints;
    }

    private static void MapAssets(IEndpointRouteBuilder endpoints, NetOpenGridAssetOptions assetOptions)
    {
        // Once per application: a second mount must not map the same paths again (two endpoints
        // for one path is an ambiguous match on every asset request).
        if (!assetOptions.TryMarkAssetsMapped())
        {
            return;
        }

        var assetPrefix = assetOptions.NormalizedAssetPrefix;

        MapAsset(endpoints, $"{assetPrefix}/netopengrid.js", EmbeddedGridAssets.ClientRuntime);
        MapAsset(endpoints, $"{assetPrefix}/netopengrid-theme.js", EmbeddedGridAssets.ThemeBoot);
        MapAsset(endpoints, $"{assetPrefix}/vendor/htmx.min.js", EmbeddedGridAssets.Htmx);
        MapAsset(endpoints, $"{assetPrefix}/vendor/alpine.min.js", EmbeddedGridAssets.Alpine);

        foreach (var (theme, asset) in EmbeddedGridAssets.Themes)
        {
            MapAsset(endpoints, $"{assetPrefix}/css/netopengrid-{theme}.css", asset);
        }
    }

    /// <summary>
    /// The grid's runtime, or null (a 404) for an unknown grid and for a grid reached through a
    /// mount whose route lacks one of its context parameters. Such a grid only answers where the
    /// route provides them all: asking for it at <c>/admin/grids/calls/rows</c> when it needs the
    /// tenant of <c>/c/{tenant}/grids</c> finds nothing, whatever the query string says.
    /// </summary>
    private static IGridRuntime? ResolveRuntime(HttpContext http, string gridId)
    {
        if (http.RequestServices.GetKeyedService<IGridRuntime>(gridId) is not { } runtime)
        {
            return null;
        }

        foreach (var name in runtime.ContextParameters)
        {
            if (!http.Request.RouteValues.TryGetValue(name, out var value) ||
                string.IsNullOrEmpty(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)))
            {
                return null;
            }
        }

        return runtime;
    }

    /// <summary><c>/c/acme/grids</c> for the shell at <c>/c/acme/grids/calls</c>.</summary>
    private static string? ShellPrefix(string? path, string gridId)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        var trimmed = path.TrimEnd('/');
        var cut = trimmed.LastIndexOf('/');
        if (cut < 0)
        {
            return null;
        }

        // The last segment is the grid id as the browser sent it (possibly percent-encoded).
        return string.Equals(Uri.UnescapeDataString(trimmed[(cut + 1)..]), gridId, StringComparison.Ordinal)
            ? trimmed[..cut]
            : null;
    }

    private static void MapAsset(IEndpointRouteBuilder endpoints, string pattern, EmbeddedAsset asset)
    {
        endpoints.MapGet(pattern, (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.File(asset.Bytes, asset.ContentType);
        });
    }

    private static void ApplyMetaHeaders(HttpContext http, GridRowsResponse response)
    {
        var headers = http.Response.Headers;
        headers["X-Grid-Total"] = response.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers["X-Grid-Page"] = response.Page.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers["X-Grid-Page-Size"] = response.PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture);
        headers["X-Grid-Page-Count"] = response.PageCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (response.TotalCountIsCapped)
        {
            headers["X-Grid-Total-Capped"] = "1";
        }

        // Keyset paging: no page numbers; the client moves with the two cursors (base64url, plain ASCII).
        if (response.Keyset is { } keyset)
        {
            headers["X-Grid-Paging"] = "keyset";
            headers["X-Grid-Has-Prev"] = keyset.HasPrevious ? "1" : "0";
            headers["X-Grid-Has-Next"] = keyset.HasNext ? "1" : "0";
            headers["X-Grid-Count"] = keyset.CountKind switch
            {
                NetOpenGrid.Domain.Results.GridKeysetCount.Exact => "exact",
                NetOpenGrid.Domain.Results.GridKeysetCount.Bounded => "bounded",
                _ => "unknown"
            };

            if (keyset.PreviousCursor is { } previous)
            {
                headers["X-Grid-Prev-Cursor"] = previous;
            }

            if (keyset.NextCursor is { } next)
            {
                headers["X-Grid-Next-Cursor"] = next;
            }

            if (keyset.CursorRejected)
            {
                headers["X-Grid-Cursor-Rejected"] = "1";
            }
        }

        // Filter value labels travel next to the rest of the rows' metadata, as ASCII-only JSON
        // (see GridFilterLabels.ToJson). The body stays what it is, a run of <tr>: it is swapped
        // into the <tbody>, cached block by block by the virtual scroll and handed to hosts as
        // GridRowsResponse.Html, and none of those should have to strip a <script> out of it.
        if (response.FilterLabels.Count > 0)
        {
            var json = GridFilterLabels.ToJson(response.FilterLabels);
            if (json.Length <= GridFilterLabels.MaxHeaderLength)
            {
                headers[GridFilterLabels.HeaderName] = json;
            }
            else
            {
                http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger("NetOpenGrid").LogWarning(
                    "NetOpenGrid: the filter value labels take {Length} characters, above the {Limit} a response header may carry; the filter chips show the raw values.",
                    json.Length,
                    GridFilterLabels.MaxHeaderLength);
            }
        }

        if (response.InvalidFilters.Count > 0)
        {
            // Field names may be anything a JSON payload has: same ASCII-only JSON as the labels.
            headers[GridFilterLabels.InvalidFiltersHeaderName] = System.Text.Json.JsonSerializer.Serialize(response.InvalidFilters);
        }

        headers["Cache-Control"] = "no-store";
    }
}
