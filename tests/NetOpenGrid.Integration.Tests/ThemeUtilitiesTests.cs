using System.Diagnostics;
using System.Text;
using NetOpenGrid.Infrastructure.Assets;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// <see cref="EmbeddedGridAssets.ThemeUtilities"/>: the utility classes of each compiled theme, one per line, for a
/// host that imports the theme into its own Tailwind build and must emit those utilities too (README, "Dentro del
/// Tailwind de la app anfitriona").
/// </summary>
public class ThemeUtilitiesTests
{
    private static string[] Lines(string theme) =>
        Encoding.UTF8.GetString(EmbeddedGridAssets.ThemeUtilities[theme].Bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Every_Theme_Has_Its_Utility_List_As_Plain_Text()
    {
        Assert.Equal(
            EmbeddedGridAssets.Themes.Keys.Order(StringComparer.Ordinal),
            EmbeddedGridAssets.ThemeUtilities.Keys.Order(StringComparer.Ordinal));

        foreach (var (_, asset) in EmbeddedGridAssets.ThemeUtilities)
        {
            Assert.NotEmpty(asset.Bytes);
            Assert.Equal("text/plain; charset=utf-8", asset.ContentType);
            Assert.Equal(12, asset.Version.Length);
        }

        Assert.True(EmbeddedGridAssets.ThemeUtilities.ContainsKey("GRID"));
    }

    [Fact]
    public void The_List_Has_The_Utilities_And_Their_Variants_Unescaped()
    {
        var lines = Lines("grid");

        Assert.Contains("bg-neutral-50", lines);
        Assert.Contains("dark:bg-neutral-800/60", lines);   // \: and \/ unescaped
        Assert.Contains("dark:border-neutral-800", lines);
        Assert.Contains("hidden", lines);
        Assert.Contains("space-y-1", lines);                // only inside :where(.space-y-1>:not(:last-child))
        Assert.All(lines, static l => Assert.DoesNotContain('\\', l));
    }

    [Fact]
    public void The_List_Has_Only_Utility_Class_Names()
    {
        var lines = Lines("grid");

        Assert.DoesNotContain("badge", lines);      // components layer, scoped to [data-netgrid]: not a utility
        Assert.DoesNotContain("dark", lines);       // only inside :where(.dark, .dark *) of a variant
        Assert.DoesNotContain(lines, static l => char.IsAsciiDigit(l[0]) && l.EndsWith("px", StringComparison.Ordinal)); // no numbers out of declarations
        Assert.Equal(lines.Distinct().Order(StringComparer.Ordinal), lines);
    }

    /// <summary>
    /// The README recipe, compiled for real: a host that uses <c>bg-neutral-50</c> itself emits it after the theme,
    /// and it hides the theme's <c>dark:bg-neutral-800/60</c> unless the host also sources the utility list.
    /// </summary>
    [TailwindFact]
    public void A_Host_That_Sources_The_List_Keeps_The_Dark_Variants_Of_The_Grid()
    {
        var dir = Directory.CreateTempSubdirectory("netopengrid-host-");
        try
        {
            File.WriteAllBytes(Path.Combine(dir.FullName, "netopengrid-grid.css"), EmbeddedGridAssets.Themes["grid"].Bytes);
            File.WriteAllBytes(Path.Combine(dir.FullName, "netopengrid-grid.txt"), EmbeddedGridAssets.ThemeUtilities["grid"].Bytes);
            File.WriteAllText(Path.Combine(dir.FullName, "page.html"), "<div class=\"bg-neutral-50 hidden lg:flex\"></div>");

            var without = Compile(dir, sourceList: false);
            var with = Compile(dir, sourceList: true);

            Assert.True(Last(without, ".dark\\:bg-neutral-800\\/60:where(") < Last(without, ".bg-neutral-50{"), "the bug this list exists for did not reproduce");
            Assert.True(Last(with, ".dark\\:bg-neutral-800\\/60:where(") > Last(with, ".bg-neutral-50{"));
            Assert.True(Last(with, ".lg\\:flex{") > Last(with, ".hidden{"));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private static int Last(string css, string selector)
    {
        var at = css.LastIndexOf(selector, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{selector}' is not in the compiled CSS");
        return at;
    }

    private static string Compile(DirectoryInfo dir, bool sourceList)
    {
        var input = Path.Combine(dir.FullName, "app.css");
        var output = Path.Combine(dir.FullName, "out.css");
        File.WriteAllText(input, $"""
            @layer theme, base, components, utilities;
            @import "tailwindcss/theme.css" layer(theme);
            @import "tailwindcss/preflight.css" layer(base);
            @import "./netopengrid-grid.css";
            @import "tailwindcss/utilities.css" layer(utilities) source(none);
            @source "./page.html";
            {(sourceList ? "@source \"./netopengrid-grid.txt\";" : "")}
            @custom-variant dark (&:where(.dark, .dark *));
            """);

        using var process = Process.Start(new ProcessStartInfo("tailwindcss", ["-i", input, "-o", output, "--minify"])
        {
            WorkingDirectory = dir.FullName,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        })!;
        var stderr = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, stderr.Result);
        return File.ReadAllText(output);
    }
}

/// <summary>Runs only where the <c>tailwindcss</c> CLI is in the PATH (it builds the themes too).</summary>
public sealed class TailwindFactAttribute : FactAttribute
{
    public TailwindFactAttribute()
    {
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Any(static d => File.Exists(Path.Combine(d, "tailwindcss")) || File.Exists(Path.Combine(d, "tailwindcss.exe")));
        if (!found)
        {
            Skip = "The tailwindcss CLI is not in the PATH.";
        }
    }
}
