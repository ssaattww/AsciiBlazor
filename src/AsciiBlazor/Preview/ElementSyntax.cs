namespace AsciiBlazor.Preview;

// Positions are resolved against the frozen source, never against generated HTML.
internal static class ElementSyntax
{
    internal static string Apply(string source, IReadOnlyList<VisualSlot> slots, VisualTextEdit edit, int? headerLine = null, int? bodyStartLine = 0)
    {
        var body = source.StartsWith('\uFEFF') ? 1 : 0;
        var firstBreak = source.IndexOfAny(['\r', '\n']);
        var eol = firstBreak < 0 ? Environment.NewLine : source.AsSpan(firstBreak).StartsWith("\r\n") ? "\r\n" : source[firstBreak].ToString();
        var raw = edit.Text?.ReplaceLineEndings(eol);
        if (raw is null || string.IsNullOrWhiteSpace(raw) && edit.Operation is not ("replace" or "join" or "code")) throw new InvalidDataException("追加または変更する構文を入力してください。");
        int LineOffset(int index)
        {
            var cursor = body;
            for (var line = 0; line < index && cursor < source.Length; line++)
            {
                var next = source.IndexOfAny(['\r', '\n'], cursor);
                if (next < 0) return source.Length;
                cursor = next + (source.AsSpan(next).StartsWith("\r\n") ? 2 : 1);
            }
            return cursor;
        }
        int BodyStart() => bodyStartLine is { } line ? LineOffset(line) :
            throw new InvalidDataException("ヘッダーと本文の区切りを確認できません。ソース表示で追加してください。");
        if (edit.Operation != "code" && raw.ReplaceLineEndings("\n").Contains("\n= ", StringComparison.Ordinal))
            throw new InvalidDataException("文書の題名は先頭に一つ置きます。本文では == で節見出しを指定してください。");
        var title = raw.StartsWith("= ", StringComparison.Ordinal);
        int start, end;
        switch (edit.Operation)
        {
            case "code":
            {
                var code = slots.SingleOrDefault(s => s.Line == edit.Line && s.Kind == "code");
                if (code is null || code.Count < 1 || raw.ReplaceLineEndings("\n").Split('\n').Any(l => l == "----"))
                    throw new InvalidDataException("コードの区切り行を変更する場合はソース表示を選んでください。");
                start = LineOffset(code.Line);
                end = LineOffset(code.Line + code.Count - 1);
                end = source.IndexOfAny(['\r','\n'], end);
                if (end < 0) end = source.Length;
                var was = source[start..end];
                if (was.ReplaceLineEndings("\n") != code.Original)
                    throw new InvalidDataException("コードの原文が変わりました。");
                if (!was.Contains('\n') && !was.Contains('\r')) return source[..start] + raw + source[end..];
                var updated = new DocumentEditBuffer(was);
                updated.Update(raw);
                return source[..start] + updated.Current + source[end..];
            }
            case "join":
            {
                var current = slots.SingleOrDefault(s => s.Line == edit.Line && s.Kind is "paragraph" or "heading" or "item");
                var previous = slots.Where(s => s.Line < edit.Line).MaxBy(s => s.Line);
                if (current is null || previous is null || previous.Kind is not ("paragraph" or "heading" or "item") ||
                    !string.IsNullOrEmpty(raw)) throw new InvalidDataException("この要素境界はソース表示で編集してください。");
                var previousStart = LineOffset(previous.Line);
                start = source.IndexOfAny(['\r','\n'], previousStart);
                var next = LineOffset(current.Line);
                end = source.IndexOfAny(['\r','\n'],next);
                if (end < 0) end = source.Length;
                if (start < 0 || start >= next || !source.AsSpan(start,next-start).IsWhiteSpace() ||
                    !source.AsSpan(next,end-next).SequenceEqual(current.Prefix + current.Original))
                    throw new InvalidDataException("別の構文をまたぐ結合はソース表示で行ってください。");
                return source[..start] + source[end..];
            }
            case "start": start = end = BodyStart(); break;
            case "end": start = end = source.Length; break;
            case "before":
            case "after":
            case "replace":
                var slot = slots.SingleOrDefault(s => s.Line == edit.Line && s.Part == 0 && s.Kind is "paragraph" or "heading" or "item");
                if (slot is null) throw new InvalidDataException("編集対象の要素を選び直してください。");
                start = LineOffset(slot.Line);
                end = source.IndexOfAny(['\r', '\n'], start);
                if (end < 0) end = source.Length;
                if (!source.AsSpan(start, end - start).SequenceEqual(slot.Prefix + slot.Original))
                    throw new InvalidDataException("対象の原文が変わりました。要素を選び直してください。");
                if (edit.Operation == "replace")
                {
                    if (title && slot.Line != (headerLine ?? 0))
                        throw new InvalidDataException("文書の題名は先頭で編集してください。");
                    if (slot.Line == headerLine && (!title || raw.Contains('\n') || raw.Contains('\r')))
                    {
                        var nextLine = LineOffset(slot.Line + 1);
                        if (nextLine < source.Length && source[nextLine] is not ('\r' or '\n'))
                            throw new InvalidDataException("題名に著者・属性などのヘッダー行が続きます。題名の内容を編集するか、ソース表示でヘッダー全体を変更してください。");
                    }
                    var prefixLength = raw.IndexOf(' ');
                    var singleHeading = prefixLength is >= 1 and <= 6 &&
                        raw.AsSpan(0, prefixLength).IndexOfAnyExcept('=') < 0 &&
                        !raw.Contains('\r') && !raw.Contains('\n');
                    if (slot.Kind == "heading" && !singleHeading)
                    {
                        // A heading ends at the line break; a paragraph or list does not.
                        // Preserve the original terminator and insert a separator only where needed.
                        var previousStart = LineOffset(Math.Max(0, slot.Line - 1));
                        if (slot.Line > 0 && !source.AsSpan(previousStart, start - previousStart).IsWhiteSpace())
                        {
                            if (!slots.Any(s => s.Line == slot.Line - 1 && s.Part == 0 && s.Kind is "heading" or "paragraph"))
                                throw new InvalidDataException("前の行との区切りを確認できません。ソース表示で変更してください。");
                            var separator = source[start - 1] == '\r' && eol == "\n" ? "\r" : eol;
                            if (!raw.StartsWith('\r') && !raw.StartsWith('\n')) raw = separator + raw;
                        }
                        var nextStart = LineOffset(slot.Line + 1);
                        var nextEnd = LineOffset(slot.Line + 2);
                        if (nextStart < source.Length && !source.AsSpan(nextStart, nextEnd - nextStart).IsWhiteSpace())
                        {
                            var terminator = source[end..nextStart];
                            var separator = terminator == "\r" && eol == "\n" ? "\r" : eol;
                            var tail = raw.AsSpan(raw.LastIndexOfAny(['\r', '\n']) + 1);
                            if (!tail.IsWhiteSpace() || raw.EndsWith('\r') && terminator == "\n")
                                return source[..start] + raw + terminator + separator + source[nextStart..];
                        }
                    }
                    return source[..start] + raw + source[end..];
                }
                if (slot.Line == headerLine)
                {
                    if (edit.Operation == "before") throw new InvalidDataException("文書のヘッダーは先頭に保ちます。本文の先頭に追加してください。");
                    start = end = BodyStart();
                    break;
                }
                // Only insert next to a structurally separate line; leave attributes, authors and continued blocks intact.
                var neighbor = edit.Operation == "before" ? source.AsSpan(body, start - body) : source.AsSpan(end);
                if (!neighbor.IsWhiteSpace() && !Separated(neighbor, edit.Operation == "after"))
                    throw new InvalidDataException("ここには隣接する行があります。別の境界を選ぶか、ソース表示で追加してください。");
                start = end = edit.Operation == "before" ? start : end;
                break;
            default: throw new InvalidDataException("要素の操作を選び直してください。");
        }
        if (title && (headerLine is not null || start != body && !source.AsSpan(body, start - body).IsWhiteSpace()))
            throw new InvalidDataException("文書の題名は文書の先頭に一つ置きます。本文には節見出しを選んでください。");
        var left = source[body..start];
        var right = source[end..];
        var suffix = right.Length == 0 && left.Length > 0 && left[^1] is '\r' or '\n' ? eol : "";
        return source[..body] + left + Pad(left, false) + raw + Pad(right, true) + right + suffix;

        string Pad(string side, bool forward) => string.IsNullOrWhiteSpace(side) || Separated(side, forward) ? "" :
            (forward ? side[0] : side[^1]) is '\r' or '\n' ? eol : eol + eol;
    }

    // Keep all line anchors relative to the frozen source. Later edits cannot move an earlier line.
    internal static string ApplyLive(string source, VisualDocument view, VisualTextEdit[] edits)
    {
        var plain = edits.Where(e => e.Operation is null).ToArray();
        if (plain.Any(e => !view.Slots.Any(s => s.Line == e.Line && s.Part == e.Part && s.Kind is "cell" or "quote")))
            throw new InvalidDataException("編集位置を確認できません。");
        var result = VisualTextEdits.Apply(source, view.Slots, plain);
        var blocks = edits.Where(e => e.Operation is not null).ToArray();
        if (blocks.GroupBy(e => e.Line).Any(g => g.Count() != 1) ||
            blocks.Any(e => e.Part != 0 || !(e.Operation == "end" && e.Line == -1 || e.Operation is ("replace" or "code" or "join") && e.Line >= 0)))
            throw new InvalidDataException("編集位置を確認できません。");
        foreach (var edit in blocks.OrderByDescending(e => e.Operation == "end" ? int.MaxValue : e.Line))
            result = Apply(result, view.Slots, edit, view.HeaderLine, view.BodyStartLine);
        return result;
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
