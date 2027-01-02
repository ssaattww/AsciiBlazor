using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AsciiBlazor.Preview;

internal sealed record VisualSlot(int Line, string Prefix, string Original, int Part = 0, int Offset = 0, string Kind = "paragraph", int Count = 1, bool TableRange = false, Dictionary<string,string>? TableContext = null,
    string? ListPrefix = null, string? ListMarker = null, int? ListRootLine = null, int? ListParentLine = null, bool ListHasContinuation = false, int? ListAttachedThrough = null, int? ListOwnerLine = null, string? TermDelimiter = null);
internal sealed record VisualTextEdit(int Line, string Text, int Part = 0, string? Operation = null, int[]? LineMap = null, TableCheck[]? TableChecks = null);
internal sealed record TableCheck(string Raw, JsonElement Expected, Dictionary<string,string>? Context = null, int RelativeLine = 0, string? Caption = null);
internal sealed record PlacedTableCheck(int Line, TableCheck Check);
internal sealed record ExpectedTableAt(int Line, string Raw, JsonElement Expected, string? Caption = null);
internal sealed record TableFragment(string Raw, Dictionary<string,string>? Context)
{
    public int[][] Units => SourceRegions.Partition(Raw);
}
internal sealed record TableVerification(string? Candidate, ExpectedTableAt[] Placements, TableFragment[] Ranges)
{
    public int[][]? Units => Candidate is null ? null : SourceRegions.Partition(Candidate.StartsWith('\uFEFF') ? Candidate[1..] : Candidate);
    internal static TableVerification? For(string candidate, VisualSlot[] slots, VisualTextEdit[] edits, List<PlacedTableCheck> placed)
    {
        if (edits.Length == 0) return null;
        if (edits.Sum(e => e.TableChecks?.Length ?? 0) != placed.Count || placed.DistinctBy(p => p.Line).Count() != placed.Count)
            throw new InvalidDataException("変更した表の保存位置を確認できません。");
        var tables = slots.Where(s => s.TableRange).ToDictionary(s => (s.Line, s.Part));
        var ranges = new List<TableFragment>();
        foreach (var edit in edits)
            if (tables.TryGetValue((edit.Line, edit.Part), out var table))
                ranges.Add(new(edit.Text, table.TableContext));
        return ranges.Count == 0 && placed.Count == 0 ? null : new(
            placed.Count == 0 ? null : candidate,
            placed.Select(p => new ExpectedTableAt(p.Line, p.Check.Raw, p.Check.Expected, p.Check.Caption)).ToArray(), ranges.ToArray());
    }
}
internal sealed record VisualDocument(string Html, VisualSlot[] Slots, int? HeaderLine, int? BodyStartLine)
{
    public ListOwnership[] ListOwnership { get; init; } = [];
    internal ListEntrySource[] ListEntries { get; set; } = [];
    public int?[] QuoteLines { get; init; } = [];
    internal IReadOnlyDictionary<int, ElementMetadata.Range> Metadata { get; set; } = new Dictionary<int, ElementMetadata.Range>();
    internal LiveQuoteReads? QuoteReads { get; set; }
}
internal sealed record ExpectedVisualText(int Line, int Part, string Text, string Prefix, string Kind);
internal sealed record VisualVerification(string Source, bool Live, ExpectedVisualText[] Checks)
{
    public int[][]? Units => Live ? SourceRegions.Partition(Source) : null;
    internal static VisualVerification For(string source, IReadOnlyList<VisualSlot> slots, IReadOnlyList<VisualTextEdit> edits)
    {
        var available = slots.ToDictionary(slot => (slot.Line, slot.Part));
        var checks = edits.Select(edit => available.TryGetValue((edit.Line, edit.Part), out var slot)
            ? new ExpectedVisualText(edit.Line, edit.Part, edit.Text, slot.Prefix, slot.Kind)
            : throw new InvalidDataException("編集箇所を確認できません。")).ToArray();
        return new(source.TrimStart('\uFEFF'), checks.Any(c => c.Kind is "block-text" or "list-text"), checks);
    }
}

internal static class VisualTextEdits
{
    private static bool IsPlainText(string text)
    {
        var first = true;
        foreach (var rune in text.EnumerateRunes())
        {
            var allowed = Rune.IsLetter(rune) || Rune.IsNumber(rune)
                || rune.Value is (int)'（' or (int)'「' or (int)'『' or (int)'(';
            if (!first)
                allowed = allowed || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                    || rune.IsBmp && " ）」』)、。！？・，．,.!?".Contains((char)rune.Value);
            if (!allowed) return false;
            first = false;
        }
        return !first && !text.EndsWith(' ');
    }

    internal static string Apply(string source, IReadOnlyList<VisualSlot> slots, IReadOnlyList<VisualTextEdit> edits)
    {
        if (edits.Count == 0) return source;
        var available = slots.ToDictionary(slot => (slot.Line, slot.Part));
        var pending = new Dictionary<(int, int), VisualTextEdit>();
        foreach (var edit in edits)
        {
            if (!available.ContainsKey((edit.Line, edit.Part)) || !pending.TryAdd((edit.Line, edit.Part), edit))
                throw new InvalidDataException("編集箇所を確認できません。いったん元に戻してソース表示で編集してください。");
            if (string.IsNullOrWhiteSpace(edit.Text) || (available[(edit.Line, edit.Part)].Kind is "list-text" or "block-text"
                    ? edit.Text.IndexOfAny(['\r', '\n']) >= 0 : !IsPlainText(edit.Text)))
                throw new InvalidDataException($"{edit.Line + 1} 行目は一行の通常の文章を入力してください。記法や改行はソース表示で編集できます。");
        }
        var changes = pending.Values.ToLookup(edit => edit.Line);
        var applied = 0;
        var result = new StringBuilder(source.Length);
        var start = source.StartsWith('\uFEFF') ? 1 : 0;
        if (start != 0) result.Append('\uFEFF');
        var number = 0;
        while (start < source.Length)
        {
            var end = source.IndexOfAny(['\r', '\n'], start);
            if (end < 0) end = source.Length;
            var line = source.AsSpan(start, end - start);
            var cursor = 0;
            foreach (var edit in changes[number].OrderBy(e => available[(number, e.Part)].Offset))
            {
                var slot = available[(number, edit.Part)];
                var offset = slot.Part == 0 ? slot.Prefix.Length : slot.Offset;
                if (offset < cursor || offset > line.Length || !line[offset..].StartsWith(slot.Original, StringComparison.Ordinal)
                    || (slot.Part == 0 && (!line.StartsWith(slot.Prefix, StringComparison.Ordinal) || offset + slot.Original.Length != line.Length)))
                    throw new InvalidDataException("編集した箇所の原文が変わりました。ソース表示で確認してください。");
                result.Append(line[cursor..offset]).Append(edit.Text);
                cursor = offset + slot.Original.Length;
                applied++;
            }
            result.Append(line[cursor..]);
            start = end;
            if (end < source.Length)
            {
                start += source[end] == '\r' && end + 1 < source.Length && source[end + 1] == '\n' ? 2 : 1;
                result.Append(source, end, start - end);
            }
            number++;
        }
        if (applied != pending.Count) throw new InvalidDataException("編集した行が見つかりません。");
        return result.ToString();
    }
}
