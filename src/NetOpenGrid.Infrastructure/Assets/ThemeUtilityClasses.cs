using System.Globalization;
using System.Text;

namespace NetOpenGrid.Infrastructure.Assets;

/// <summary>
/// The utility class names of a compiled theme (its <c>@layer utilities</c>), unescaped, sorted and one per line:
/// the list a host's Tailwind sources so that it emits the grid's utilities in its own order. Without it, a host
/// that uses <c>bg-neutral-50</c> itself emits it after the theme and hides the theme's <c>dark:bg-neutral-800/60</c>.
/// Only selectors are read; declarations and the classes inside <c>:where(…)</c> / <c>:is(…)</c> are not names.
/// </summary>
internal static class ThemeUtilityClasses
{
    private const string UtilitiesLayer = "@layer utilities";

    public static byte[] Extract(byte[] css)
    {
        var text = Encoding.UTF8.GetString(css);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var at = 0;
        while ((at = text.IndexOf(UtilitiesLayer, at, StringComparison.Ordinal)) >= 0)
        {
            var open = text.IndexOf('{', at);
            var semicolon = text.IndexOf(';', at);
            if (open < 0 || (semicolon >= 0 && semicolon < open))
            {
                at += UtilitiesLayer.Length;   // the layer order statement (@layer theme, …, utilities;)
                continue;
            }

            var close = MatchingBrace(text, open);
            ReadBlock(text, open + 1, close, names);
            at = close + 1;
        }

        var list = new StringBuilder();
        foreach (var name in names)
        {
            list.Append(name).Append('\n');
        }

        return Encoding.UTF8.GetBytes(list.ToString());
    }

    /// <summary>The rules of a block: a rule's selector gives names; an at-rule's block (@media, @supports) is read too.</summary>
    private static void ReadBlock(string css, int start, int end, SortedSet<string> names)
    {
        var i = start;
        while (i < end)
        {
            var preludeStart = i;
            while (i < end && css[i] != '{' && css[i] != ';' && css[i] != '}')
            {
                i += css[i] == '\\' ? 2 : 1;
            }

            if (i >= end || css[i] != '{')
            {
                i++;                                     // a statement (or a stray declaration): nothing to read
                continue;
            }

            var prelude = css[preludeStart..i].Trim();
            var close = MatchingBrace(css, i);
            if (prelude.StartsWith('@'))
            {
                ReadBlock(css, i + 1, close, names);
            }
            else
            {
                ReadSelector(prelude, names);
            }

            i = close + 1;
        }
    }

    /// <summary>
    /// The class names of each selector of a list. A class inside parentheses (<c>:where(.dark, .dark *)</c>) is a
    /// condition of the variant, not a name, unless the selector has no class of its own: Tailwind writes
    /// <c>space-y-1</c> as <c>:where(.space-y-1&gt;:not(:last-child))</c>, and that one is the first inside.
    /// </summary>
    private static void ReadSelector(string list, SortedSet<string> names)
    {
        foreach (var selector in SplitTopLevel(list))
        {
            string? firstInside = null;
            var own = false;
            var depth = 0;
            for (var i = 0; i < selector.Length; i++)
            {
                var c = selector[i];
                if (c == '\\')
                {
                    i++;
                }
                else if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                }
                else if (c == '.')
                {
                    var name = new StringBuilder();
                    i = ReadIdentifier(selector, i + 1, name) - 1;
                    if (name.Length == 0)
                    {
                        continue;
                    }

                    if (depth == 0)
                    {
                        names.Add(name.ToString());
                        own = true;
                    }
                    else
                    {
                        firstInside ??= name.ToString();
                    }
                }
            }

            if (!own && firstInside is not null)
            {
                names.Add(firstInside);
            }
        }
    }

    /// <summary>The selectors of a list: split at the commas outside parentheses.</summary>
    private static IEnumerable<string> SplitTopLevel(string list)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < list.Length; i++)
        {
            switch (list[i])
            {
                case '\\':
                    i++;
                    break;
                case '(':
                    depth++;
                    break;
                case ')':
                    depth--;
                    break;
                case ',' when depth == 0:
                    yield return list[start..i];
                    start = i + 1;
                    break;
            }
        }

        yield return list[start..];
    }

    /// <summary>A CSS identifier from <paramref name="start"/>, unescaped (<c>\:</c>, <c>\/</c>, <c>\32 xl</c>); returns where it ends.</summary>
    private static int ReadIdentifier(string s, int start, StringBuilder name)
    {
        var i = start;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                var hex = i + 1;
                while (hex < s.Length && hex - i <= 6 && Uri.IsHexDigit(s[hex]))
                {
                    hex++;
                }

                if (hex > i + 1)
                {
                    name.Append(char.ConvertFromUtf32(int.Parse(s.AsSpan(i + 1, hex - i - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
                    i = hex < s.Length && s[hex] == ' ' ? hex + 1 : hex;
                }
                else
                {
                    name.Append(s[i + 1]);
                    i += 2;
                }
            }
            else if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' || c > 0x7F)
            {
                name.Append(c);
                i++;
            }
            else
            {
                break;
            }
        }

        return i;
    }

    private static int MatchingBrace(string css, int open)
    {
        var depth = 0;
        for (var i = open; i < css.Length; i++)
        {
            switch (css[i])
            {
                case '\\':
                    i++;
                    break;
                case '"' or '\'':
                    var quote = css[i];
                    for (i++; i < css.Length && css[i] != quote; i++)
                    {
                        if (css[i] == '\\')
                        {
                            i++;
                        }
                    }

                    break;
                case '{':
                    depth++;
                    break;
                case '}':
                    if (--depth == 0)
                    {
                        return i;
                    }

                    break;
            }
        }

        return css.Length;
    }
}
