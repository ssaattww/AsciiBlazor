using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

internal sealed record ListFocus(int Line, int? Offset, bool SelectAll = false, bool DisplayOnly = false, int Part = 0, bool RawOffset = false, int? End = null, int? CellRow = null, int? CellColumn = null, double? ViewportY = null);
internal sealed record ListStructureResult(string Source, ListFocus Focus, ListItemShape[] Expected);
internal sealed record ListItemShape(int Line, int? ParentLine, int RootLine, string Marker, string Prefix, string Text, bool HasContinuation, int? OwnerLine);

// Parser-issued slots identify the list grammar; this class owns all physical source changes.
internal static class ListStructure
{
    private const string Empty = "{empty}";
    private sealed record Row(int Id, string Text, string Ending);

    internal static ListStructureResult Apply(string source, IReadOnlyList<VisualSlot> slots, int line,
        string action, int start, int end)
    {
        var bom = source.StartsWith('\uFEFF') ? "\uFEFF" : "";
        var rows = new List<Row>();
        var offset = bom.Length;
        while (offset < source.Length)
        {
            var stop = source.IndexOfAny(['\r', '\n'], offset);
            if (stop < 0) stop = source.Length;
            var length = stop == source.Length ? 0 : source.AsSpan(stop).StartsWith("\r\n") ? 2 : 1;
            rows.Add(new(rows.Count, source[offset..stop], source.Substring(stop, length)));
            offset = stop + length;
        }

        var items = Shapes(slots).ToDictionary(i => i.Line);
        if (!items.TryGetValue(line, out var item) ||
            items.Values.Any(i => i.Line < 0 || i.Line >= rows.Count || rows[i.Line].Text != i.Prefix + i.Text))
            throw Invalid("リスト項目の元の位置が変わりました。");

        bool Descends(ListItemShape child, int ancestor)
        {
            var seen = new HashSet<int>();
            for (var p = child.ParentLine; p is not null;)
            {
                if (!seen.Add(p.Value) || !items.TryGetValue(p.Value, out var parent))
                    throw Invalid("リストの親項目を特定できません。");
                if (p == ancestor) return true;
                p = parent.ParentLine;
            }
            return false;
        }

        var subtree = items.Values.Where(i => i.Line == line || Descends(i, line)).OrderBy(i => i.Line).ToArray();
        bool Contiguous(ListItemShape[] sequence) => sequence.Length > 0 &&
            sequence.Select((i, n) => i.Line == sequence[0].Line + n).All(same => same);
        static bool SameFamily(ListItemShape a, ListItemShape b) => a.Marker[0] == b.Marker[0];
        int Position(int id) => rows.FindIndex(r => r.Id == id);
        var focusId = line;
        var focusOffset = start;
        var oldText = item.Text == Empty ? "" : item.Text;
        var selectAll = oldText.Length == 0;
        if (start < 0 || end < start || end > oldText.Length)
            throw Invalid("入力位置をもう一度選んでください。");

        void ChangeText(ListItemShape current, string text)
        {
            var replacement = current with { Text = text.Length == 0 ? Empty : text };
            rows[Position(current.Line)] = rows[Position(current.Line)] with { Text = replacement.Prefix + replacement.Text };
            items[current.Line] = replacement;
        }

        void ChangeLevel(int delta, int? parentLine)
        {
            // A change of marker family starts its own numbering depth. The
            // parser still verifies every descendant and its continuation owner.
            if (subtree.Any(i => i.HasContinuation && slots.First(s => s.Line == i.Line).ListAttachedThrough is null))
                throw Invalid("継続ブロックの範囲を特定できません。");
            var shifted = new HashSet<int>();
            foreach (var entry in subtree)
            {
                var i = items[entry.Line];
                if (i.Line != line && !(i.ParentLine is { } p && shifted.Contains(p) && SameFamily(item, i)))
                    continue;
                var level = i.Marker.Length + delta;
                if (level < 1) throw Invalid("リストの階層を特定できません。");
                shifted.Add(i.Line);
                var marker = new string(i.Marker[0], level);
                var markerOffset = i.Prefix.IndexOf(i.Marker, StringComparison.Ordinal);
                if (markerOffset < 0 || i.Prefix[..markerOffset].Any(c => c is not (' ' or '\t')))
                    throw Invalid("リストの行頭記法を特定できません。");
                var changed = i with
                {
                    Marker = marker,
                    Prefix = i.Prefix[..markerOffset] + marker + i.Prefix[(markerOffset + i.Marker.Length)..],
                    ParentLine = i.Line == line ? parentLine : i.ParentLine
                };
                var pos = Position(i.Line);
                rows[pos] = rows[pos] with { Text = changed.Prefix + changed.Text };
                items[i.Line] = changed;
            }
        }

        void Outdent()
        {
            if (item.ParentLine is not { } parentLine || !items.TryGetValue(parentLine, out var parent) ||
                !SameFamily(parent, item) || parent.Marker.Length != item.Marker.Length - 1)
                throw Invalid("これ以上リストの階層を上げられません。");
            var siblingsAndChildren = items.Values.Where(i => i.Line == parentLine || Descends(i, parentLine)).OrderBy(i => i.Line).ToArray();
            var last = siblingsAndChildren[^1].Line;
            if (last != subtree[^1].Line)
            {
                // Move after the remaining siblings so they do not silently become
                // children of the outdented item. Non-contiguous blocks are ambiguous.
                if (!Contiguous(siblingsAndChildren) || siblingsAndChildren.Any(i => i.HasContinuation))
                    throw Invalid("継続ブロックのあるリストの階層は、構文で編集してください。");
            }
            ChangeLevel(-1, parent.ParentLine);
            if (last == subtree[^1].Line) return;
            var from = Position(line);
            var count = subtree.Length;
            var through = Position(last);
            var endings = rows.Skip(from).Take(through - from + 1).Select(r => r.Ending).ToArray();
            var moved = rows.GetRange(from, count);
            rows.RemoveRange(from, count);
            rows.InsertRange(through - count + 1, moved);
            for (var i = 0; i < endings.Length; i++)
                rows[from + i] = rows[from + i] with { Ending = endings[i] };
        }

        switch (action)
        {
            case "indent":
                var previous = items.Values.Where(i => i.Line < line && i.RootLine == item.RootLine && i.ParentLine == item.ParentLine)
                    .OrderByDescending(i => i.Line).FirstOrDefault();
                if (previous is null || !SameFamily(item, previous) || previous.Marker.Length != item.Marker.Length)
                    throw Invalid("同じ階層にある直前の項目が必要です。");
                ChangeLevel(1, previous.Line);
                break;
            case "outdent":
                Outdent();
                break;
            case "enter":
                if (oldText.Length == 0)
                {
                    if (item.ParentLine is not null) { Outdent(); break; }
                    if (subtree.Length != 1 || items.Values.Any(i => i.Line > line && i.RootLine == item.RootLine) ||
                        item.HasContinuation)
                        throw Invalid("末尾の空の項目からリストを終了してください。");
                    var pos = Position(line);
                    var newline = rows[pos].Ending.Length == 0 ? rows.Select(r => r.Ending).FirstOrDefault(e => e.Length > 0) ?? "\n" : rows[pos].Ending;
                    // A blank line separates the following paragraph from the list.
                    var originalEnding = rows[pos].Ending;
                    rows[pos] = rows[pos] with { Text = "", Ending = newline };
                    rows.Insert(pos + 1, new(-1, Empty, originalEnding));
                    items.Remove(line);
                    focusId = -1;
                    focusOffset = 0;
                    selectAll = true;
                    break;
                }
                var through = line - 1;
                foreach (var entry in subtree)
                {
                    if (entry.Line != through + 1) throw Invalid("項目の原文の範囲を特定できません。");
                    through = entry.Line;
                    if (!entry.HasContinuation) continue;
                    var extent = slots.First(s => s.Line == entry.Line && s.ListMarker == entry.Marker).ListAttachedThrough;
                    if (extent is not int endLine || endLine < entry.Line + 2 || endLine >= rows.Count ||
                        rows[entry.Line + 1].Text != "+")
                        throw Invalid("継続ブロックの範囲を特定できません。要素の構文で編集してください。");
                    through = endLine;
                }
                ChangeText(item, oldText[..start]);
                var right = oldText[end..];
                var prefix = Regex.Replace(item.Prefix, @"\[(?:x|X|\*)\]", "[ ]");
                var tail = Position(through);
                var lastRow = rows[tail];
                var separator = lastRow.Ending.Length == 0 ? rows.Select(r => r.Ending).FirstOrDefault(e => e.Length > 0) ?? "\n" : lastRow.Ending;
                rows[tail] = lastRow with { Ending = separator };
                rows.Insert(tail + 1, new(-1, prefix + (right.Length == 0 ? Empty : right), lastRow.Ending));
                items.Add(-1, item with { Line = -1, Prefix = prefix, HasContinuation = false, Text = right.Length == 0 ? Empty : right });
                focusId = -1;
                focusOffset = 0;
                selectAll = right.Length == 0;
                break;
            default:
                throw Invalid("リストの編集操作を選び直してください。");
        }

        var lineMap = rows.Select((r, index) => (r.Id, index)).ToDictionary(r => r.Id, r => r.index);
        var expected = items.Values.Select(i => i with
        {
            Line = lineMap[i.Line],
            RootLine = lineMap[i.RootLine],
            ParentLine = i.ParentLine is { } p ? lineMap[p] : null,
            OwnerLine = i.OwnerLine is { } o ? lineMap[o] : null
        }).OrderBy(i => i.Line).ToArray();
        var edited = bom + string.Concat(rows.Select(r => r.Text + r.Ending));
        return new(edited, new(lineMap[focusId], focusOffset, selectAll), expected);
    }

    internal static bool Verify(ListStructureResult result, IReadOnlyList<VisualSlot> fresh) =>
        Shapes(fresh).OrderBy(s => s.Line).SequenceEqual(result.Expected);

    internal static HashSet<int> ChangedTags(IReadOnlyList<VisualSlot> slots, IReadOnlyList<VisualTextEdit> edits)
    {
        var result = new HashSet<int>();
        foreach (var edit in edits)
        {
            var slot = slots.First(s => s.Line == edit.Line && s.Part == edit.Part);
            if (slot.ListPrefix is { } prefix && Regex.Match(edit.Text, @"^[ \t]*(?:\*+|\.+)[ \t]+(?:\[[xX *]\][ \t]+)?").Value != prefix ||
                slot.TermDelimiter is { } delimiter && Regex.Match(edit.Text, @"(?::{2,4}|;;)$").Value != delimiter)
                result.Add(edit.Line);
        }
        return result;
    }

    internal static bool KeepsNeighbors(IReadOnlyList<VisualSlot> before, IReadOnlyList<VisualSlot> after, ISet<int> changed)
    {
        if (before.Count != after.Count || after.DistinctBy(s => s.Line).Count() != after.Count) return false;
        var next = after.ToDictionary(s => s.Line);
        return before.All(s => next.TryGetValue(s.Line, out var n) &&
            s.ListOwnerLine == n.ListOwnerLine && s.ListHasContinuation == n.ListHasContinuation &&
            s.ListAttachedThrough == n.ListAttachedThrough &&
            (changed.Contains(s.Line) || s.ListMarker == n.ListMarker && s.ListParentLine == n.ListParentLine));
    }

    // Visual block edits are applied in descending source order. Track the
    // selected physical line through each preceding replacement, not by text search.
    internal static int RebaseLine(int line, string before, int start, int end, string replacement)
    {
        static int Breaks(ReadOnlySpan<char> text)
        {
            var n = 0;
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\r') { n++; if (i + 1 < text.Length && text[i + 1] == '\n') i++; }
                else if (text[i] == '\n') n++;
            return n;
        }
        var first = Breaks(before.AsSpan(0, start));
        var last = Breaks(before.AsSpan(0, end));
        var delta = Breaks(replacement) - (last - first);
        if (last < line) return line + delta;
        if (first > line || first == line && last == line && delta == 0) return line;
        throw Invalid("項目の行構成が変わりました。編集位置を選び直してください。");
    }

    private static IEnumerable<ListItemShape> Shapes(IReadOnlyList<VisualSlot> slots)
    {
        foreach (var s in slots)
            if (s.ListPrefix is { } prefix && s.ListMarker is { Length: > 0 } marker &&
                marker.All(c => c == marker[0]) && marker[0] is '*' or '.' && s.ListRootLine is { } root)
                yield return new(s.Line, s.ListParentLine, root, marker, prefix, s.Original, s.ListHasContinuation, s.ListOwnerLine);
    }

    private static InvalidDataException Invalid(string message) => new(message);
}
