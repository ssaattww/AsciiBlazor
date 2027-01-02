namespace AsciiBlazor.Preview;

internal static partial class FormattedTable
{
    private sealed record Slot(int Row, int Index, int Column, CellView Cell);
    private sealed record Patch(int Offset, int Count, string Value);

    private static bool SpanColumnsKeepFormatting(string columns)
    {
        if (ColumnSpec().IsMatch(columns)) return true;
        if (columns.EndsWith('*') && int.TryParse(columns.AsSpan(0, columns.Length-1), out var count) && count > 0) return true;
        // Column widths may differ. Identical explicit alignment on all columns
        // is also invariant under remapping from physical to logical columns.
        string? alignment = null;
        foreach (var specification in columns.Split(','))
        {
            var value = specification.Trim();
            var prefix = value.TrimEnd("0123456789".ToCharArray());
            if (prefix is not ("<" or ">" or "^" or ".<" or ".>" or ".^") ||
                alignment is not null && prefix != alignment) return false;
            alignment = prefix;
        }
        return alignment is not null;
    }

    internal enum SpanOperation { Merge, Unmerge, SplitLeftRight, SplitTopBottom }

    // All coordinates are logical. Only existing AsciiDoc PSV span syntax is emitted.
    internal static Choice ChangeSpan(string raw, RowView[] view, int row, int col, int endRow, int endCol, SpanOperation operation)
    {
        const string unsafeText = "内容・書式をそのまま保持できないセルは、表の原文から編集してください。";
        if (view.Length is 0 or > 4096 || view.Any(r => r.Cells.Length is 0 or > 256 ||
            r.Section is not ("THEAD" or "TBODY"))) return new(unsafeText);
        var spans = view.Select(r => r.Cells.Select(c => new[] { c.ColSpan, c.RowSpan }).ToArray()).ToArray();
        if (Read(raw, spans) is not { } source) return new(unsafeText);
        if (source.Format != "psv") return new("この表の区切り形式では結合セルを表現できません。");
        // Asciidoctor can reassign a later physical cell to another column's
        // alignment/style after a span changes, even when its text is identical.
        if (source.Columns is { Value: var columns } && !SpanColumnsKeepFormatting(columns))
            return new("列ごとの配置・書式を保持するため、表の原文から編集してください。");
        if (source.Rows.Any(rr => rr.Cells.Any(p => p.Offset > 0 && "+<>^".Contains(source.Lines[p.Line][p.Offset - 1]))))
            return new("セルの配置・書式を保持するため、表の原文から編集してください。");
        var width = spans[0].Sum(c => c[0]);
        if (width is < 1 or > 256 || Math.Min(row, endRow) < 0 || Math.Max(row, endRow) >= view.Length ||
            Math.Min(col, endCol) < 0 || Math.Max(col, endCol) >= width) return new(unsafeText);
        var until = new int[width];
        var grid = new List<Slot>[view.Length];
        for (var r = 0; r < grid.Length; r++)
        {
            grid[r] = [];
            var x = 0;
            for (var i = 0; i < view[r].Cells.Length; i++)
            {
                var c = view[r].Cells[i];
                while (x < width && until[x] > r) x++;
                if (x + c.ColSpan > width || (long)r + c.RowSpan > view.Length) return new(unsafeText);
                grid[r].Add(new(r, i, x, c));
                for (int n = 0; n < c.ColSpan; n++, x++)
                {
                    if (until[x] > r) return new(unsafeText);
                    until[x] = r + c.RowSpan;
                }
            }
            if (until.Any(y => y <= r)) return new(unsafeText);
        }
        var top = Math.Min(row, endRow); var left = Math.Min(col, endCol);
        var bottom = Math.Max(row, endRow); var right = Math.Max(col, endCol);
        var anchor = grid[top].Find(s => s.Column == left);
        if (anchor is null) return new("結合セルの途中からは選択できません。");
        if (operation is SpanOperation.SplitLeftRight or SpanOperation.SplitTopBottom)
        {
            if (row != endRow || col != endCol || anchor.Cell.ColSpan != 1 || anchor.Cell.RowSpan != 1) return new(unsafeText);
            return DivideCell(source, view, grid, anchor, width, operation == SpanOperation.SplitLeftRight);
        }
        else if (operation == SpanOperation.Unmerge)
        {
            if (row != endRow || col != endCol || anchor.Cell.ColSpan == 1 && anchor.Cell.RowSpan == 1)
                return new("分割する結合セルを一つ選択してください。");
            bottom = top + anchor.Cell.RowSpan - 1; right = left + anchor.Cell.ColSpan - 1;
        }
        else if (row == endRow && col == endCol) return new("隣接するセルまで範囲を選択してください。");
        if (view[top].Section != view[bottom].Section) return new("見出しと本文の境界を保持します。");
        var changes = new Dictionary<int,List<Patch>>();
        void PatchAt(Position p, int count, string value)
        {
            if (!changes.TryGetValue(p.Line, out var list)) changes[p.Line] = list = [];
            list.Add(new(p.Offset, count, value));
        }
        Position Start(Slot s) => source.Rows[s.Row].Cells[s.Index];
        static string Marker(int w, int h) => SpanPrefix(w, h) + "|";
        var expected = view.ToArray();
        if (operation == SpanOperation.Unmerge)
        {
            var p = Start(anchor); var marker = Marker(anchor.Cell.ColSpan, anchor.Cell.RowSpan);
            if (!source.Lines[p.Line].AsSpan(p.Offset).StartsWith(marker, StringComparison.Ordinal)) return new(unsafeText);
            PatchAt(p, marker.Length, "|");
            for (var r = top; r <= bottom; r++)
            {
                var index = grid[r].FindIndex(s => s.Column > right);
                if (index < 0) index = grid[r].Count;
                var count = right - left + (r == top ? 0 : 1);
                if (count == 0) continue;
                var loc = index < grid[r].Count ? Start(grid[r][index]) : source.Rows[r].End;
                var empty = string.Concat(Enumerable.Repeat("| ", count));
                PatchAt(loc, 0, (index == grid[r].Count ? " " : "") + empty);
                var cells = view[r].Cells.ToList();
                cells.InsertRange(index, Enumerable.Repeat(new CellView(anchor.Cell.Tag, 1, 1, "", ""), count));
                expected[r] = view[r] with { Cells = [.. cells] };
            }
            expected[top] = expected[top] with { Cells = expected[top].Cells.ToArray() };
            expected[top].Cells[anchor.Index] = anchor.Cell with { ColSpan = 1, RowSpan = 1 };
        }
        else
        {
            var items = grid.Skip(top).Take(bottom - top + 1)
                .SelectMany(rr => rr.Where(s => s.Column >= left && s.Column <= right)).ToArray();
            if (items.Length != (bottom - top + 1) * (right - left + 1) || items.Any(s => s.Cell.ColSpan != 1 || s.Cell.RowSpan != 1))
                return new("既存の結合セルを先に分割してください。");
            var texts = new List<string>();
            foreach (var s in items)
            {
                var p = Start(s); var rr = source.Rows[s.Row];
                var end = s.Index + 1 < rr.Cells.Count ? rr.Cells[s.Index + 1] : rr.End;
                var line = source.Lines[p.Line];
                if (line[p.Offset] != '|' || s.Cell.Shape != "") return new(unsafeText);
                if (end.Line != p.Line && source.Lines.Skip(p.Line + 1).Take(end.Line - p.Line - (end.Offset == 0 ? 1 : 0)).Any(l => l.Length != 0))
                    return new(unsafeText);
                var limit = end.Line == p.Line ? end.Offset : line.Length;
                var value = line[(p.Offset + 1)..limit].Trim();
                if (value != s.Cell.Text || value.IndexOfAny(['\\','|','{','}','[',']','*','_','`','#','<','>']) >= 0) return new(unsafeText);
                if (value.Length > 0) texts.Add(value);
                if (s != anchor) PatchAt(p, limit - p.Offset, "");
            }
            var joined = string.Join(" / ", texts);
            var a = Start(anchor);
            var rowSource = source.Rows[top];
            var next = anchor.Index+1 < rowSource.Cells.Count ? rowSource.Cells[anchor.Index+1] : rowSource.End;
            var len = (next.Line == a.Line ? next.Offset : source.Lines[a.Line].Length) - a.Offset;
            PatchAt(a, len, Marker(right-left+1,bottom-top+1) + joined + (next.Line == a.Line && anchor.Index+1 < rowSource.Cells.Count ? " " : ""));
            for (var r = top; r <= bottom; r++)
            {
                var cells = grid[r].Where(s => s.Column < left || s.Column > right || s == anchor)
                    .Select(s => s == anchor ? s.Cell with { Text = joined, ColSpan = right-left+1, RowSpan = bottom-top+1 } : s.Cell).ToArray();
                if (cells.Length == 0) return new("行全体が上のセルに隠れる範囲は表現できません。");
                expected[r] = view[r] with { Cells = cells };
            }
        }
        var lines = source.Lines; var map = Enumerable.Range(0, lines.Count).ToList();
        foreach (var (line, patches) in changes.OrderByDescending(e => e.Key))
        {
            foreach (var patch in patches.OrderByDescending(p => p.Offset))
                lines[line] = lines[line].Remove(patch.Offset,patch.Count).Insert(patch.Offset,patch.Value);
            if (string.IsNullOrWhiteSpace(lines[line])) { lines.RemoveAt(line); map.RemoveAt(line); }
        }
        return new("", new(new(string.Join('\n',lines), [.. map], [], width), expected));
    }
}
