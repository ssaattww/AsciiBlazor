using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

/// <summary>表示されたセルの構造に対応する原文内の境界だけに、空行・空列を挿入する。</summary>
internal static partial class FormattedTable
{
    internal sealed record Edit(string Raw, int[] LineMap, int[] Physical, int Width);
    private readonly record struct Position(int Line, int Offset);
    private sealed record Row(Position First, Position End, List<Position> Cells);

    [GeneratedRegex("""(?:^|[\[,])\s*format\s*=\s*"?(csv|tsv|dsv|psv)"?\s*(?=[,\]])""")]
    private static partial Regex Format();
    [GeneratedRegex("""(?:^|[\[,])\s*separator\s*=\s*(?:"([^"]+)"|([^,\]]+))\s*(?=[,\]])""")]
    private static partial Regex Separator();
    [GeneratedRegex("""(?:^|[\[,])\s*cols\s*=\s*"(?<cols>[1-9]\d*(?:,[1-9]\d*)*)"(?=\s*[,\]])""")]
    private static partial Regex ColumnSpec();
    [GeneratedRegex("""(?:(?<!\S)(?:[1-9]\d*(?:\.[1-9]\d*)?\+|\.[1-9]\d*\+)?[adehlmsv]?)?(?<!\\)\|""")]
    private static partial Regex PipeMarkers();

    // Geometry comes from Asciidoctor's rendered rows, never from matching visible text.
    // A field marker is located in the original bytes; existing field values are never reserialized.
    internal static Edit? Insert(string raw, int[][][] spans, string axis, int at, int head)
    {
        if (raw is null || raw.Length > 1_048_576 || spans is null || spans.Length is 0 or > 4096 || axis is not ("row" or "column") ||
            at < 0 || head is < 0 or > 1 || spans.Any(row => row is null || row.Length is 0 or > 256 ||
                row.Any(span => span is null || span.Length != 2 || span[0] is < 1 or > 256 || span[1] < 1))) return null;
        var lines = raw.Split('\n').ToList();
        var open = lines.FindIndex(l => l.Length >= 4 && "|,:".Contains(l[0]) && l.AsSpan(1).IndexOfAnyExcept('=') < 0);
        if (open < 0 || lines[^1] != lines[open] || open + 1 >= lines.Count - 1) return null;
        var attrs = string.Join("\n", lines.Take(open).Where(l => l.StartsWith('[')));
        var format = Format().Match(attrs) is { Success: true } f ? f.Groups[1].Value :
            lines[open][0] switch { ',' => "csv", ':' => "dsv", _ => "psv" };
        var sep = Separator().Match(attrs);
        var delim = sep.Success ? (sep.Groups[1].Success ? sep.Groups[1] : sep.Groups[2]).Value.TrimEnd() :
            format switch { "csv" => ",", "tsv" => "\t", "dsv" => ":", _ => "|" };
        if (delim == "\\t") delim = "\t";
        if (delim.Length != 1 || delim[0] is '"' or '\r' or '\n' || format == "psv" && delim != "|") return null;

        var width = spans[0].Sum(cell => cell[0]);
        if (width is < 1 or > 256 || at > (axis == "row" ? spans.Length : width) || axis == "row" && at < head) return null;
        var physical = new int[spans.Length];
        var coveredUntil = new int[width];
        for (var r = 0; r < spans.Length; r++)
        {
            var col = 0;
            var insertBefore = spans[r].Length;
            for (var c = 0; c < spans[r].Length; c++)
            {
                while (col < width && coveredUntil[col] > r) col++;
                var end = col + spans[r][c][0];
                var bottom = (long)r + spans[r][c][1];
                if (end > width || bottom > spans.Length ||
                    axis == "column" && col < at && at < end || axis == "row" && r < at && at < bottom) return null;
                if (col >= at && insertBefore == spans[r].Length) insertBefore = c;
                for (; col < end; col++)
                {
                    if (coveredUntil[col] > r) return null;
                    coveredUntil[col] = (int)bottom;
                }
            }
            if (coveredUntil.Any(n => n <= r)) return null;
            physical[r] = insertBefore;
        }
        var rows = format == "psv" ? PipeRows(lines, open, spans) : DelimitedRows(lines, open, delim[0], format == "dsv");
        if (rows is null || rows.Count != spans.Length || rows.Where((row, i) => row.Cells.Count != spans[i].Length).Any()) return null;

        var lineMap = Enumerable.Range(0, lines.Count).ToList();
        void InsertLine(int index, string value) { lines.Insert(index, value); lineMap.Insert(index, -1); }
        if (axis == "row")
        {
            var empty = format == "psv" ? new string('|', width) :
                string.Join(delim, Enumerable.Repeat(format == "dsv" ? "" : "\"\"", width));
            if (empty.Length == 0) return null;
            InsertLine(at < rows.Count ? rows[at].First.Line : lines.Count - 1, empty);
        }
        else
        {
            // Numeric cols=, if present, specifies the count as well as width.
            // Keep every original spec. Unequal weights need an explicit new-column width.
            for (var i = 0; i < open; i++)
            {
                if (!lines[i].StartsWith('[') || !Regex.IsMatch(lines[i], @"(?:^|[\[,])\s*cols\s*=")) continue;
                var match = ColumnSpec().Match(lines[i]);
                if (!match.Success) return null;
                var v = match.Groups["cols"]; var weights = v.Value.Split(',');
                if (weights.Length != width || weights.Any(w => w != weights[0])) return null;
                lines[i] = lines[i].Insert(v.Index + v.Length, "," + weights[0]);
            }
            for (var r = rows.Count - 1; r >= 0; r--)
            {
                var row = rows[r]; var c = physical[r];
                if (format == "psv" && c == row.Cells.Count)
                {
                    // End a rich cell on its own line; appending "|" to a list item would alter it.
                    InsertLine(row.End.Line + 1, "|"); continue;
                }
                var position = c == row.Cells.Count ? row.End : row.Cells[c];
                var field = format == "dsv" ? "" : "\"\"";
                var text = format == "psv" ? "| " : c == row.Cells.Count ? delim + field : field + delim;
                lines[position.Line] = lines[position.Line].Insert(position.Offset, text);
            }
        }
        return new(string.Join('\n', lines), [.. lineMap], physical, width);
    }

    private static List<Row>? PipeRows(List<string> lines, int open, int[][][] spans)
    {
        var positions = new List<Position>();
        for (var i = open + 1; i < lines.Count - 1; i++)
            foreach (Match m in PipeMarkers().Matches(lines[i])) positions.Add(new(i, m.Index));
        if (positions.Count != spans.Sum(row => row.Length)) return null;
        var rows = new List<Row>(); var n = 0;
        foreach (var row in spans)
        {
            var cells = positions.GetRange(n, row.Length); n += row.Length;
            // Do not move source between rows sharing a physical line.
            if (cells[0].Offset != 0) return null;
            var last = (n < positions.Count ? positions[n].Line : lines.Count - 1) - 1;
            if (last < cells[^1].Line) return null;
            rows.Add(new(cells[0], new(last, lines[last].Length), cells));
        }
        return rows;
    }

    // Preserve raw coordinates of fields, including CSV double quotes, escaped delimiters and embedded newlines.
    // Asciidoctor, not this scanner, decides whether the proposed insertion preserves the rendered document.
    private static List<Row>? DelimitedRows(List<string> lines, int open, char sep, bool dsv)
    {
        var rows = new List<Row>(); List<Position>? cells = null; var quoted = false;
        for (var line = open + 1; line < lines.Count - 1; line++)
        {
            var text = lines[line];
            if (cells is null && text.Length == 0) continue;
            cells ??= [new(line, 0)];
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (!dsv && c == '"')
                {
                    if (quoted && i + 1 < text.Length && text[i + 1] == '"') i++;
                    else quoted = !quoted;
                }
                else if (!quoted && c == sep && !(dsv && i > 0 && text[i - 1] == '\\')) cells.Add(new(line, i + 1));
            }
            if (quoted || dsv && text.EndsWith("\\" + sep, StringComparison.Ordinal)) continue;
            rows.Add(new(cells[0], new(line, text.Length), cells)); cells = null;
        }
        return cells is null ? rows : null;
    }
}
