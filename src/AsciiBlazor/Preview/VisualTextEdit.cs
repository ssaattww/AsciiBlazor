using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

internal sealed record VisualSlot(int Line, string Prefix, string Original);
internal sealed record VisualTextEdit(int Line, string Text);
internal sealed record VisualDocument(string Html, VisualSlot[] Slots);

internal static partial class VisualTextEdits
{
    [GeneratedRegex(@"\A[\p{L}\p{N}（「『(][\p{L}\p{M}\p{N} （）「」『』()、。！？・，．,.!?]*\z")]
    private static partial Regex PlainText();

    internal static string Apply(string source, IReadOnlyList<VisualSlot> slots, IReadOnlyList<VisualTextEdit> edits)
    {
        if (edits.Count == 0) return source;
        var available = slots.ToDictionary(slot => slot.Line);
        var pending = new Dictionary<int, VisualTextEdit>();
        foreach (var edit in edits)
        {
            if (!available.ContainsKey(edit.Line) || !pending.TryAdd(edit.Line, edit))
                throw new InvalidDataException("編集箇所を確認できません。いったん元に戻してソース表示で編集してください。");
            if (string.IsNullOrEmpty(edit.Text) || !PlainText().IsMatch(edit.Text) || edit.Text.EndsWith(' '))
                throw new InvalidDataException($"{edit.Line + 1} 行目は一行の通常の文章を入力してください。記法や改行はソース表示で編集できます。");
        }
        var result = new StringBuilder(source.Length);
        var start = source.StartsWith('\uFEFF') ? 1 : 0;
        if (start != 0) result.Append('\uFEFF');
        var number = 0;
        while (start < source.Length)
        {
            var end = source.IndexOfAny(['\r', '\n'], start);
            if (end < 0) end = source.Length;
            var line = source.AsSpan(start, end - start);
            if (pending.Remove(number, out var edit))
            {
                var slot = available[number];
                if (!line.SequenceEqual(slot.Prefix + slot.Original))
                    throw new InvalidDataException("編集した箇所の原文が変わりました。ソース表示で確認してください。");
                result.Append(slot.Prefix).Append(edit.Text);
            }
            else result.Append(line);
            start = end;
            if (end < source.Length)
            {
                start += source[end] == '\r' && end + 1 < source.Length && source[end + 1] == '\n' ? 2 : 1;
                result.Append(source, end, start - end);
            }
            number++;
        }
        if (pending.Count != 0) throw new InvalidDataException("編集した行が見つかりません。");
        return result.ToString();
    }
}
