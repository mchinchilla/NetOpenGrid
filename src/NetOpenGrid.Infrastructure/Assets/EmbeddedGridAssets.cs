using System.Reflection;
using System.Security.Cryptography;

namespace NetOpenGrid.Infrastructure.Assets;

public sealed record EmbeddedAsset(byte[] Bytes, string Version, string ContentType);

/// <summary>
/// Client runtime, vendor libraries and compiled theme stylesheets embedded in the
/// assembly, loaded once per process. The version (short SHA-256) enables immutable
/// caching via ?v= URLs.
/// </summary>
public static class EmbeddedGridAssets
{
    private const string ResourceRoot = "NetOpenGrid.Infrastructure.Assets.";
    private const string ThemeResourcePrefix = ResourceRoot + "css.netopengrid-";
    private const string CssExtension = ".css";
    private const string JavaScriptContentType = "text/javascript; charset=utf-8";
    private const string CssContentType = "text/css; charset=utf-8";
    private const string TextContentType = "text/plain; charset=utf-8";

    public static readonly EmbeddedAsset ClientRuntime = Load("netopengrid.js", JavaScriptContentType);

    /// <summary>Dark mode before the first paint of a grid document (a file, not an inline script: strict CSP).</summary>
    public static readonly EmbeddedAsset ThemeBoot = Load("netopengrid-theme.js", JavaScriptContentType);
    public static readonly EmbeddedAsset Htmx = Load("vendor/htmx.min.js", JavaScriptContentType);
    public static readonly EmbeddedAsset Alpine = Load("vendor/alpine.min.js", JavaScriptContentType);

    /// <summary>
    /// Compiled Tailwind themes keyed by theme name (the value <c>GridOptions.Theme</c>
    /// takes), with the <c>netopengrid-</c> prefix and <c>.css</c> suffix stripped.
    /// Adding a file to <c>themes/</c> makes it appear here with no code change.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, EmbeddedAsset> Themes = LoadThemes();

    /// <summary>
    /// The utility classes of each theme in <see cref="Themes"/> (same keys), one per line, unescaped: for a host
    /// that imports a theme into its own Tailwind 4 build. Write it next to the copied theme and
    /// <c>@source</c> it, so the host emits the grid's utilities in its own order; otherwise a utility both use
    /// (<c>bg-neutral-50</c>) comes after the theme and hides the grid's <c>dark:</c> variant of it.
    /// </summary>
    /// <remarks>
    /// Computed on first use, not with the other assets: a host that never reads it pays nothing, and a theme the
    /// list cannot be read from never breaks <see cref="Themes"/> or the runtime.
    /// </remarks>
    public static IReadOnlyDictionary<string, EmbeddedAsset> ThemeUtilities => LazyThemeUtilities.Value;

    private static readonly Lazy<IReadOnlyDictionary<string, EmbeddedAsset>> LazyThemeUtilities = new(LoadThemeUtilities);

    private static EmbeddedAsset Load(string relativePath, string contentType)
    {
        var assembly = typeof(EmbeddedGridAssets).Assembly;
        var logicalName = ResourceRoot + relativePath.Replace('/', '.');

        return LoadResource(assembly, logicalName, contentType);
    }

    private static IReadOnlyDictionary<string, EmbeddedAsset> LoadThemes()
    {
        var assembly = typeof(EmbeddedGridAssets).Assembly;
        var themes = new Dictionary<string, EmbeddedAsset>(StringComparer.OrdinalIgnoreCase);

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.StartsWith(ThemeResourcePrefix, StringComparison.Ordinal) ||
                !resourceName.EndsWith(CssExtension, StringComparison.Ordinal))
            {
                continue;
            }

            var theme = resourceName[ThemeResourcePrefix.Length..^CssExtension.Length];
            themes[theme] = LoadResource(assembly, resourceName, CssContentType);
        }

        return themes;
    }

    private static IReadOnlyDictionary<string, EmbeddedAsset> LoadThemeUtilities()
    {
        var lists = new Dictionary<string, EmbeddedAsset>(StringComparer.OrdinalIgnoreCase);
        foreach (var (theme, css) in Themes)
        {
            lists[theme] = Asset(ThemeUtilityClasses.Extract(css.Bytes), TextContentType);
        }

        return lists;
    }

    private static EmbeddedAsset LoadResource(Assembly assembly, string logicalName, string contentType)
    {
        using var stream = assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"Embedded asset '{logicalName}' is missing from the assembly.");

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Asset(buffer.ToArray(), contentType);
    }

    private static EmbeddedAsset Asset(byte[] bytes, string contentType) =>
        new(bytes, Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant(), contentType);
}
