namespace AsciiBlazor.Preview;

// Positions are resolved against the frozen source, never against generated HTML.
internal static class ElementSyntax
{
    internal static string Apply(string source, IReadOnlyList<VisualSlot> slots, VisualTextEdit edit)
    {
        var body = source.StartsWith('\uFEFF') ? 1 : 0;
        var firstBreak = source.IndexOfAny(['\r', '\n']);
        var eol = firstBreak < 0 ? Environment.NewLine : source.AsSpan(firstBreak).StartsWith("\r\n") ? "\r\n" : source[firstBreak].ToString();
        var raw = edit.Text?.ReplaceLineEndings(eol);
        if (string.IsNullOrWhiteSpace(raw)) throw new InvalidDataException("追加または変更する構文を入力してください。");
        int start, end;
        switch (edit.Operation)
        {
            case "start": start = end = body; break;
            case "end": start = end = source.Length; break;
            case "before":
            case "after":
            case "replace":
                var slot = slots.SingleOrDefault(s => s.Line == edit.Line && s.Part == 0 && s.Kind is "paragraph" or "heading");
                if (slot is null) throw new InvalidDataException("編集対象の要素を選び直してください。");
                start = body;
                for (var line = 0; line < slot.Line; line++)
                {
                    var next = source.IndexOfAny(['\r', '\n'], start);
                    if (next < 0) throw new InvalidDataException("要素の位置を確認できません。");
                    start = next + (source.AsSpan(next).StartsWith("\r\n") ? 2 : 1);
                }
                end = source.IndexOfAny(['\r', '\n'], start);
                if (end < 0) end = source.Length;
                if (!source.AsSpan(start, end - start).SequenceEqual(slot.Prefix + slot.Original))
                    throw new InvalidDataException("対象の原文が変わりました。要素を選び直してください。");
                if (edit.Operation == "replace") return source[..start] + raw + source[end..];
                // Only insert next to a structurally separate line; leave attributes, authors and continued blocks intact.
                if (edit.Operation == "before" && start > body && !Separated(source.AsSpan(body, start - body), false) ||
                    edit.Operation == "after" && end < source.Length && !Separated(source.AsSpan(end), true))
                    throw new InvalidDataException("ここには隣接する行があります。別の境界を選ぶか、ソース表示で追加してください。");
                start = end = edit.Operation == "before" ? start : end;
                break;
            default: throw new InvalidDataException("要素の操作を選び直してください。");
        }
        var left = source[body..start];
        var right = source[end..];
        var suffix = right.Length == 0 && left.Length > 0 && left[^1] is '\r' or '\n' ? eol : "";
        return source[..body] + left + Pad(left, false) + raw + Pad(right, true) + right + suffix;

        string Pad(string side, bool forward) => side.Length == 0 || Separated(side, forward) ? "" :
            (forward ? side[0] : side[^1]) is '\r' or '\n' ? eol : eol + eol;
    }

    private static bool Separated(ReadOnlySpan<char> side, bool forward)
    {
        for (var i = 0; i < 2; i++)
        {
            if (forward && side.StartsWith("\r\n")) side = side[2..];
            else if (!forward && side.EndsWith("\r\n")) side = side[..^2];
            else if (!side.IsEmpty && (forward ? side[0] : side[^1]) is '\r' or '\n') side = forward ? side[1..] : side[..^1];
            else return false;
        }
        return true;
    }
}
