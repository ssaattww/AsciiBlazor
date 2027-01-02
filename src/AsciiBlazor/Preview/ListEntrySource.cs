namespace AsciiBlazor.Preview;

internal sealed record ListOwnership(int Line, string Context, string? Marker, int? ParentLine, int? GroupLine);

/// <summary>解析済みの表示位置を、用語と説明を含む一行、または継続記号を含む段落に対応付けます。</summary>
internal sealed record ListEntrySource(int Line, int Part, int Start, int Offset)
{
    internal ElementMetadata.Range Range => new(Start, Line, Line + 1, "list-entry");

    internal static ListEntrySource[] Find(string source, IReadOnlyList<VisualSlot> slots)
    {
        var lines = source.TrimStart('\uFEFF').Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        var rows = slots.Where(s => s.Kind == "list-text").ToLookup(s => s.Line);
        var attachmentEnd = -1;
        var result = new List<ListEntrySource>();
        foreach (var row in rows.OrderBy(r => r.Key))
        {
            var i = row.Key;
            if ((uint)i >= lines.Length) continue;
            if (row.FirstOrDefault(s => s.TermDelimiter is not null) is { } term &&
                row.FirstOrDefault(s => s.Part == 2) is { } description &&
                term.Offset == 0 && lines[i].StartsWith(term.Original, StringComparison.Ordinal) &&
                description.Offset >= term.Original.Length && description.Offset <= lines[i].Length &&
                lines[i].AsSpan(description.Offset).SequenceEqual(description.Original))
            {
                result.Add(new(i,term.Part,i,0));
                result.Add(new(i,description.Part,i,description.Offset));
            }
            if (i > 1 && lines[i-1] == "+" && row.Count() == 1 && row.First() is { } text &&
                text.Offset == 0 && text.Original == lines[i] &&
                attachmentEnd >= i)
                result.Add(new(i,text.Part,i-1,2));
            foreach (var slot in row) attachmentEnd = Math.Max(attachmentEnd, slot.ListAttachedThrough ?? -1);
        }
        return [..result];
    }

    internal static bool KeepsOwnership(IReadOnlyList<ListOwnership> before, IReadOnlyList<ListOwnership> after,
        ElementMetadata.Range range, string draft)
    {
        var delta = draft.Count(c => c == '\n') + 1 - (range.End - range.Start);
        int? Map(int? line) => line >= range.End ? line + delta : line;
        var fresh = after.ToLookup(s => s.Line);
        foreach (var old in before)
        {
            if (old.Line >= range.Start && old.Line < range.End) continue;
            if (!fresh[Map(old.Line)!.Value].Any(n => n.Context == old.Context && n.Marker == old.Marker &&
                n.ParentLine == Map(old.ParentLine) && n.GroupLine == Map(old.GroupLine))) return false;
        }
        return true;
    }

    // Verify after reparsing, before replacing the live document. A raw delimiter must not
    // silently reparent, hide or consume a different entry or its continuation.
    internal static bool PreservesNeighbors(IReadOnlyList<VisualSlot> before, IReadOnlyList<VisualSlot> after,
        Func<int,int?> sourceLine, ElementMetadata.Range range, string draft)
    {
        var delta = draft.Count(c => c == '\n') + 1 - (range.End - range.Start);
        int? Map(int? line)
        {
            if (line is null || sourceLine(line.Value) is not int n) return null;
            return n < range.End ? n : n + delta;
        }
        static bool ListSlot(VisualSlot s) => s.Kind is "list-text" or "item";
        var fresh = after.Where(ListSlot).ToLookup(s => (s.Line,s.Part));
        foreach (var old in before.Where(ListSlot))
        {
            if (sourceLine(old.Line) is not int original || original >= range.Start && original < range.End) continue;
            if (Map(old.Line) is not int mapped || !fresh[(mapped,old.Part)].Any(s =>
                s.ListMarker == old.ListMarker &&
                s.ListParentLine == Map(old.ListParentLine) && s.ListOwnerLine == Map(old.ListOwnerLine) &&
                s.ListHasContinuation == old.ListHasContinuation &&
                s.ListAttachedThrough == Map(old.ListAttachedThrough)))
                return false;
        }
        return true;
    }
}
