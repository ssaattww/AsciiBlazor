using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

/// <summary>表示されたセル構造を原文に対応付け、行・列の挿入と削除を行います。</summary>
internal static partial class FormattedTable
{
    internal sealed record Edit(string Raw, int[] LineMap, int[] Physical, int Width);
    private readonly record struct Position(int Line, int Offset);
    private sealed record Row(Position First, Position End, List<Position> Cells);

    [GeneratedRegex(@"\G[\p{L}\p{N}\p{Pc}][\p{L}\p{N}\p{Pc}\p{M}-]*")]
    private static partial Regex AttributeName();
    [GeneratedRegex(@"\A[1-9]\d*(?:,[1-9]\d*)*\z")]
    private static partial Regex ColumnSpec();
    [GeneratedRegex("""(?:(?<!\S)(?:[1-9]\d*(?:\.[1-9]\d*)?\+|\.[1-9]\d*\+)?[adehlmsv]?)?(?<!\\)\|""")]
    private static partial Regex PipeMarkers();

    private sealed record AttributeValue(int Line, int Offset, string Value);
    private sealed record Source(List<string> Lines, int Open, string Format, string Delimiter, List<Row> Rows, AttributeValue? Columns);

    // Locate only top-level named attribute values. Quoted values, including
    // unknown attributes, are opaque and their bytes are never regenerated.
    private static Dictionary<string, AttributeValue>? ReadAttributes(List<string> lines, int open)
    {
        var result = new Dictionary<string, AttributeValue>(StringComparer.Ordinal);
        for (var line = 0; line < open; line++)
        {
            var text = lines[line];
            if (!text.StartsWith('[')) continue;
            if (text.StartsWith("[[", StringComparison.Ordinal))
            {
                if (!text.EndsWith("]]", StringComparison.Ordinal)) return null;
                continue;
            }
            if (!text.EndsWith(']')) return null;
            var end = text.Length - 1;
            var i = 1;
            void Blank() { while (i < end && text[i] is ' ' or '\t') i++; }
            while (i < end)
            {
                Blank();
                var token = i;
                var name = AttributeName().Match(text, i);
                if (name.Success)
                {
                    i += name.Length;
                    Blank();
                }
                var named = name.Success && i < end && text[i] == '=';
                if (named) { i++; Blank(); } else i = token;
                var first = i;
                var last = i;
                if (i < end && text[i] is '\'' or '"')
                {
                    var quote = text[i++];
                    first = i;
                    // The bundled renderer recognizes an immediately escaped
                    // closing quote as literal; the remaining value is opaque.
                    while (i < end && (text[i] != quote || i > first && text[i - 1] == '\\')) i++;
                    if (i == end) return null;
                    last = i++;
                    Blank();
                    if (i < end && text[i] != ',') return null;
                }
                else
                {
                    while (i < end && text[i] != ',') i++;
                    last = i;
                    while (last > first && text[last - 1] is ' ' or '\t') last--;
                    if (!named && text.AsSpan(first, last - first).Contains('=')) return null;
                }
                if (named && (name.Value is "format" or "separator" or "cols") &&
                    !result.TryAdd(name.Value, new(line, first, text[first..last]))) return null;
                if (i < end) i++;
            }
        }
        return result;
    }

    private static Source? Read(string raw, int[][][] spans)
    {
        if (raw is null || raw.Length > 1_048_576 || spans is null || spans.Length is 0 or > 4096 ||
            spans.Any(row => row is null || row.Length is 0 or > 256 ||
                row.Any(span => span is null || span.Length != 2 || span[0] is < 1 or > 256 || span[1] < 1))) return null;
        var lines = raw.Split('\n').ToList();
        var open = lines.FindIndex(l => l.Length >= 4 && "|,:".Contains(l[0]) && l.AsSpan(1).IndexOfAnyExcept('=') < 0);
        if (open < 0 || lines[^1] != lines[open] || open + 1 >= lines.Count - 1) return null;
        if (ReadAttributes(lines, open) is not { } attrs) return null;
        var format = attrs.GetValueOrDefault("format")?.Value ??
            (lines[open][0] switch { ',' => "csv", ':' => "dsv", _ => "psv" });
        if (format is not ("csv" or "tsv" or "dsv" or "psv")) return null;
        var delim = attrs.GetValueOrDefault("separator")?.Value ??
            (format switch { "csv" => ",", "tsv" => "\t", "dsv" => ":", _ => "|" });
        if (delim == "\\t") delim = "\t";
        if (delim.Length != 1 || delim[0] is '"' or '\r' or '\n' || format == "psv" && delim != "|") return null;

        var rows = format == "psv" ? PipeRows(lines, open, spans) : DelimitedRows(lines, open, delim[0], format == "dsv");
        if (rows is null || rows.Count != spans.Length || rows.Where((row, i) => row.Cells.Count != spans[i].Length).Any()) return null;

        return new(lines, open, format, delim, rows, attrs.GetValueOrDefault("cols"));
    }

    // Geometry comes from Asciidoctor's rendered rows, never from matching visible text.
    // A field marker is located in the original bytes; existing field values are never reserialized.
    internal static Edit? Insert(string raw, int[][][] spans, string axis, int at, int head)
    {
        if (axis is not ("row" or "column") || at < 0 || head is < 0 or > 1 || Read(raw, spans) is not { } source) return null;
        var (lines, open, format, delim, rows, columns) = source;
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
            if (columns is { } v)
            {
                if (!ColumnSpec().IsMatch(v.Value)) return null;
                var weights = v.Value.Split(',');
                if (weights.Length != width || weights.Any(w => w != weights[0])) return null;
                lines[v.Line] = lines[v.Line].Insert(v.Offset + v.Value.Length, "," + weights[0]);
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

    internal sealed record CellView(string Tag, int ColSpan, int RowSpan, string Text, string Shape);
    internal sealed record RowView(string Section, CellView[] Cells);
    internal sealed record Removal(Edit Edit, RowView[] Expected);
    internal sealed record Choice(string Reason, Removal? Candidate = null);

    // Use the renderer's logical grid, not a DOM cell ordinal: rowspans can shift
    // a physical cell to the right. Removing a complete spanned cell is allowed.
    internal static Choice Delete(string raw, RowView[] view, bool column, int at)
    {
        const string ambiguous = "原文と表示の対応を確認できないため、表の原文から編集してください。";
        static Choice No(string reason) => new(reason);
        if (at < 0 || view is not { Length: > 0 and <= 4096 } ||
            view.Any(r => r?.Cells is not { Length: > 0 and <= 256 } || r.Cells.Any(c => c is null) ||
                r.Section is not ("THEAD" or "TBODY"))) return No(ambiguous);
        var spans = view.Select(r => r.Cells.Select(c => new[] { c.ColSpan, c.RowSpan }).ToArray()).ToArray();
        if (Read(raw, spans) is not { } source) return No(ambiguous);
        var (lines, open, format, _, rows, columns) = source;
        var width = spans[0].Sum(c => c[0]);
        if (width is < 1 or > 256 || at >= (column ? width : view.Length)) return No(ambiguous);
        if (!column && view[at].Section == "THEAD") return No("見出し行を保持します。");
        if (column ? width == 1 : view.Count(r => r.Section == "TBODY") == 1)
            return No(column ? "最後の列を保持します。" : "最後の本文行を保持します。");

        var covered = new int[width];
        var physical = Enumerable.Repeat(-1, view.Length).ToArray();
        for (var r = 0; r < view.Length; r++)
        {
            var col = 0;
            for (var c = 0; c < spans[r].Length; c++)
            {
                while (col < width && covered[col] > r) col++;
                var end = col + spans[r][c][0];
                var bottom = (long)r + spans[r][c][1];
                if (end > width || bottom > view.Length) return No(ambiguous);
                if (column && col <= at && at < end)
                {
                    if (end - col != 1) return No("複数の列にまたがる結合セルを保持します。");
                    physical[r] = c;
                }
                if (!column && r <= at && at < bottom && bottom - r != 1)
                    return No("複数の行にまたがる結合セルを保持します。");
                for (; col < end; col++)
                {
                    if (covered[col] > r) return No(ambiguous);
                    covered[col] = (int)bottom;
                }
            }
            if (covered.Any(last => last <= r)) return No(ambiguous);
        }

        var map = Enumerable.Range(0, lines.Count).ToList();
        // An invisible directive between PSV rows may belong to the document rather than the removed cell.
        // Reject only when the range to be erased contains a line whose ownership is uncertain.
        bool HasDirective(int first, int end) => format == "psv" &&
            lines.Skip(first).Take(end - first).Any(l => l.StartsWith("//", StringComparison.Ordinal) ||
                l.StartsWith('[') || l.StartsWith(':') || l.StartsWith("include::", StringComparison.Ordinal) ||
                l.StartsWith("ifdef::", StringComparison.Ordinal) || l.StartsWith("ifndef::", StringComparison.Ordinal) ||
                l.StartsWith("ifeval::", StringComparison.Ordinal) || l.StartsWith("endif::", StringComparison.Ordinal));
        void Drop(int first, int count) { lines.RemoveRange(first, count); map.RemoveRange(first, count); }
        var expected = view.ToArray();
        if (!column)
        {
            if (HasDirective(rows[at].First.Line, rows[at].End.Line + 1)) return No(ambiguous);
            Drop(rows[at].First.Line, rows[at].End.Line - rows[at].First.Line + 1);
            expected = expected.Where((_, r) => r != at).ToArray();
        }
        else
        {
            if (columns is { } v)
            {
                if (!ColumnSpec().IsMatch(v.Value)) return No(ambiguous);
                var weights = v.Value.Split(',');
                if (weights.Length != width) return No(ambiguous);
                // A lone numeric cols value denotes a column count in AsciiDoc.
                var spec = width == 2 ? "1" : string.Join(',', weights.Where((_, c) => c != at));
                lines[v.Line] = lines[v.Line].Remove(v.Offset, v.Value.Length).Insert(v.Offset, spec);
            }
            for (var r = rows.Count - 1; r >= 0; r--)
            {
                var c = physical[r];
                if (c < 0) continue; // Cell content belongs to the row where its rowspan starts.
                var row = rows[r]; var start = row.Cells[c]; var hasNext = c + 1 < row.Cells.Count;
                var end = hasNext ? row.Cells[c + 1] : row.End;
                if (!hasNext && format != "psv") start = start with { Offset = start.Offset - 1 };
                if (start.Offset < 0 || HasDirective(start.Line, end.Line + (hasNext ? 0 : 1))) return No(ambiguous);
                if (format == "psv" && start.Offset == 0 && (!hasNext || end.Offset == 0))
                    Drop(start.Line, end.Line - start.Line + (hasNext ? 0 : 1));
                else
                {
                    var joined = lines[start.Line][..start.Offset] + lines[end.Line][end.Offset..];
                    var startIndex = start.Line;
                    Drop(startIndex, end.Line - startIndex);
                    lines[startIndex] = joined;
                }
                expected[r] = view[r] with { Cells = view[r].Cells.Where((_, n) => n != c).ToArray() };
            }
        }
        return new("", new(new(string.Join('\n', lines), [.. map], physical, width), expected));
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
