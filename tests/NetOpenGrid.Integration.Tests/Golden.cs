using System.Runtime.CompilerServices;
using Xunit;

namespace NetOpenGrid.Integration.Tests;

/// <summary>
/// Reference files under <c>Goldens/</c>: what a grid without any 1.8.0 option rendered, answered and did in 1.7.1.
/// <c>NOG_UPDATE_GOLDENS=1 dotnet test</c> rewrites them from the current code; review the diff before keeping it.
/// </summary>
internal static class Golden
{
    public static void Check(string name, string actual, [CallerFilePath] string caller = "")
    {
        var path = Path.Combine(Path.GetDirectoryName(caller)!, "Goldens", name + ".txt");
        actual = actual.Replace("\r\n", "\n", StringComparison.Ordinal);

        if (Environment.GetEnvironmentVariable("NOG_UPDATE_GOLDENS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }

        Assert.True(File.Exists(path), $"No reference file {path}. Run the tests once with NOG_UPDATE_GOLDENS=1.");
        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal(expected, actual);
    }
}
