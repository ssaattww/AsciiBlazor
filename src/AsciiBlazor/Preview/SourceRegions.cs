using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

internal static class SourceRegions
{
    // The browser's existing source partition uses ECMAScript whitespace and
    // physical CR/LF lines, not Unicode's broader whitespace category.
    private const string JsSpaces = @"\u0009-\u000D\u0020\u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000\uFEFF";
    private static readonly Regex Directive = new(@"^(?://|:[^" + JsSpaces + @":]+:|(?:include|ifn?def|ifeval|endif|toc)::|\[[^\r\n\u2028\u2029]*\]$|\.[^" + JsSpaces + @".])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static int[][] Partition(string source)
    {
        // ReplaceLineEndings recognizes Unicode separators too; AsciiDoc's
        // physical anchors in the browser split only CRLF, CR and LF.
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var units = new List<int[]>();
        for (var i = 0; i < lines.Length;)
        {
            if (Blank(lines[i])) { i++; continue; }
            var start = i;
            var mark = lines[i++];
            if (Fence(mark))
            {
                var end = Array.IndexOf(lines, mark, i);
                if (end >= 0) i = end + 1;
            }
            else if (!IsDirective(mark))
                while (i < lines.Length && !Blank(lines[i]) && !Fence(lines[i]) && !IsDirective(lines[i]) && !Heading(lines[i])) i++;
            units.Add([start, i]);
        }
        return units.ToArray();
    }

    private static bool Blank(string line)
    {
        foreach (var c in line)
            if (c is not (>= '\u0009' and <= '\u000D' or '\u0020' or '\u00A0' or '\u1680' or >= '\u2000' and <= '\u200A'
                or '\u2028' or '\u2029' or '\u202F' or '\u205F' or '\u3000' or '\uFEFF')) return false;
        return true;
    }

    private static bool Fence(string line)
    {
        if (line == "--") return true;
        if (line.Length < 4) return false;
        if (line[0] is '|' or '!' or ',' or ':') return line.AsSpan(1).IndexOfAnyExcept('=') < 0;
        return line[0] is '-' or '.' or '_' or '*' or '=' or '+' or '/' && line.AsSpan(1).IndexOfAnyExcept(line[0]) < 0;
    }

    private static bool IsDirective(string line) =>
        line.Length > 0 && line[0] is '/' or ':' or 'i' or 'e' or 't' or '[' or '.' && Directive.IsMatch(line);

    private static bool Heading(string line)
    {
        if (line.Length < 2 || line[0] != '=') return false;
        var i = 1;
        while (i < line.Length && line[i] == '=') i++;
        return i <= 6 && i < line.Length && line[i] == ' ';
    }
}
