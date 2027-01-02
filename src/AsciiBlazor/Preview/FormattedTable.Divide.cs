using System.Globalization;

namespace AsciiBlazor.Preview;

internal static partial class FormattedTable
{
    // Refine just one logical row or column. The extra track is hidden inside
    // every other cell that covers it, so the surrounding geometry is preserved.
    private static Choice DivideCell(Source source, RowView[] view, List<Slot>[] grid, Slot target, int width, bool horizontal)
    {
        if (!horizontal && view[target.Row].Section == "THEAD") return new("見出しは1行のため、左右に分割できます。");
        if (horizontal ? width >= 256 : view.Length >= 4096) return new("表の編集上限に達しました。");
        var lines = source.Lines;
        var map = Enumerable.Range(0, lines.Count).ToList();
        var expected = view.Select(r => r with { Cells = r.Cells.ToArray() }).ToList();
        var patches = new List<(Position At, Patch Patch)>();
        void Replace(Position p, int length, string text) => patches.Add((p, new(p.Offset, length, text)));
        string? columns = null;
        if (horizontal)
        {
            int[] weights;
            if (source.Columns is not { } attr || attr.Value == width.ToString(CultureInfo.InvariantCulture) ||
                attr.Value == width.ToString(CultureInfo.InvariantCulture) + "*")
                weights = Enumerable.Repeat(1, width).ToArray();
            else
            {
                var parts = attr.Value.Split(',');
                if (parts.Length != width || parts.Any(p => !int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var w) || w <= 0))
                    return new("列ごとの書式を保持するため、表の原文から編集してください。");
                weights = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            }
            columns = string.Join(',', weights.SelectMany((w, i) => i == target.Column ? new long[] { w, w } : [2L * w]));
            if (source.Columns is { } previous) Replace(new(previous.Line,previous.Offset), previous.Value.Length, columns);
        }

        foreach (var row in grid)
            foreach (var s in row)
            {
                if (s == target || (horizontal
                    ? s.Column > target.Column || s.Column + s.Cell.ColSpan <= target.Column
                    : s.Row > target.Row || s.Row + s.Cell.RowSpan <= target.Row)) continue;
                var p = source.Rows[s.Row].Cells[s.Index];
                int w = s.Cell.ColSpan, h = s.Cell.RowSpan;
                var old = SpanPrefix(w,h);
                var original = lines[p.Line].AsSpan(p.Offset);
                if (!original.StartsWith(old, StringComparison.Ordinal) || original.Length == old.Length ||
                    original[old.Length] != '|') return new("隣接セルの書式を保持するため、表の原文から編集してください。");
                if (horizontal) w++; else h++;
                var space = p.Offset > 0 && !char.IsWhiteSpace(lines[p.Line][p.Offset-1]) ? " " : "";
                Replace(p, old.Length, space + SpanPrefix(w,h));
                expected[s.Row].Cells[s.Index] = s.Cell with { ColSpan=w, RowSpan=h };
            }

        var blank = new CellView(target.Cell.Tag,1,1,"","");
        var rr = source.Rows[target.Row];
        if (horizontal)
        {
            var next = target.Index + 1;
            if (next < rr.Cells.Count) Replace(rr.Cells[next], 0, "| ");
            else Replace(rr.End, 0, " |");
            var cells = expected[target.Row].Cells.ToList();
            cells.Insert(next, blank);
            expected[target.Row] = expected[target.Row] with { Cells = [..cells] };
        }
        else expected.Insert(target.Row+1,new(view[target.Row].Section,[blank]));
        foreach (var (p,patch) in patches.OrderByDescending(c => c.At.Offset))
            lines[p.Line] = lines[p.Line].Remove(p.Offset,patch.Count).Insert(p.Offset,patch.Value);
        if (horizontal && source.Columns is null) { lines.Insert(source.Open,$"[cols=\"{columns}\"]"); map.Insert(source.Open,-1); }
        if (!horizontal) { lines.Insert(rr.End.Line+1,"|"); map.Insert(rr.End.Line+1,-1); }
        return new("",new(new(string.Join('\n',lines),[..map],[],horizontal ? width+1 : width),[..expected]));
    }

    private static string SpanPrefix(int w, int h) => w == 1 && h == 1 ? "" :
        (w > 1 ? w.ToString(CultureInfo.InvariantCulture) : "") +
        (h > 1 ? "." + h.ToString(CultureInfo.InvariantCulture) : "") + "+";
}
