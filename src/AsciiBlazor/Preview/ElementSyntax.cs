namespace AsciiBlazor.Preview;

// Positions are resolved against the frozen source, never against generated HTML.
internal static class ElementSyntax
{
    internal static string Apply(string source, IReadOnlyList<VisualSlot> slots, VisualTextEdit edit, int? headerLine = null, int? bodyStartLine = 0, IReadOnlyDictionary<int, VisualTextEdit>? liveEdits = null, Action<int,int,string>? onReplace = null)
    {
        string Replace(int from, int to, string replacement)
        {
            onReplace?.Invoke(from, to, replacement);
            return source[..from] + replacement + source[to..];
        }
        var body = source.StartsWith('\uFEFF') ? 1 : 0;
        var firstBreak = source.IndexOfAny(['\r', '\n']);
        var eol = firstBreak < 0 ? Environment.NewLine : source.AsSpan(firstBreak).StartsWith("\r\n") ? "\r\n" : source[firstBreak].ToString();
        var raw = edit.Text?.ReplaceLineEndings(eol);
        if (raw is null || string.IsNullOrWhiteSpace(raw) && edit.Operation is not ("replace" or "join" or "code" or "range")) throw new InvalidDataException("追加または変更する構文を入力してください。");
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
        if (edit.Operation is not ("code" or "range") && raw.ReplaceLineEndings("\n").Contains("\n= ", StringComparison.Ordinal))
            throw new InvalidDataException("文書の題名は先頭に一つ置きます。本文では == で節見出しを指定してください。");
        var title = raw.StartsWith("= ", StringComparison.Ordinal);
        int start, end;
        switch (edit.Operation)
        {
            case "range":
            {
                var region = slots.SingleOrDefault(s => s.Line == edit.Line && s.Kind == "range");
                if (region is null || region.Count < 1) throw new InvalidDataException("編集する原文の範囲を選び直してください。");
                start = LineOffset(region.Line);
                end = source.IndexOfAny(['\r','\n'], LineOffset(region.Line + region.Count - 1));
                if (end < 0) end = source.Length;
                var before = source[start..end];
                if (before.ReplaceLineEndings("\n") != region.Original) throw new InvalidDataException("編集中に原文の範囲が変わりました。");
                if (region.TableRange && edit.LineMap is { } map)
                {
                    var next = raw.ReplaceLineEndings("\n").Split('\n');
                    var endings = System.Text.RegularExpressions.Regex.Matches(before, @"\r\n|\r|\n");
                    var last = -1;
                    if (map.Length != next.Length || map.Any(i => i < -1 || i >= region.Count))
                        throw new InvalidDataException("表の編集範囲を選び直してください。");
                    var replacement = new System.Text.StringBuilder();
                    for (var i = 0; i < map.Length; i++)
                    {
                        var prior = map[i];
                        if (prior >= 0 && prior <= last) throw new InvalidDataException("表の行が重複しています。");
                        if (prior >= 0) last = prior;
                        replacement.Append(next[i]);
                        if (i + 1 < map.Length) replacement.Append(prior >= 0 && prior < endings.Count ? endings[prior].Value : eol);
                    }
                    return Replace(start, end, replacement.ToString());
                }
                var buffer = new DocumentEditBuffer(before);
                buffer.Update(raw);
                return Replace(start, end, buffer.Current);
            }
            case "image":
            case "image-blocks":
            {
                var image = slots.SingleOrDefault(s => s.Line == edit.Line && s.Kind == "image");
                static bool IsImage(string line) => line.StartsWith("image::", StringComparison.Ordinal) && line.EndsWith(']') && line.IndexOfAny(['\r','\n']) < 0;
                var pieces = raw.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
                if (edit.Operation == "image" ? !IsImage(raw) : pieces.Length < 2 || !pieces.Any(IsImage))
                    throw new InvalidDataException("ブロック画像は image::参照先[説明] の一行で指定してください。");
                if (image is null) throw new InvalidDataException("画像の位置をもう一度選んでください。");
                start = LineOffset(image.Line);
                if (edit.Operation == "image-blocks" && !IsImage(pieces[0]) && image.Line > 0)
                {
                    var previous = source[LineOffset(image.Line - 1)..start].TrimEnd('\r','\n');
                    if (previous.StartsWith('[') || previous.Length > 1 && previous[0] == '.' && !char.IsWhiteSpace(previous[1]))
                        throw new InvalidDataException("画像の題名・属性を保つため、画像の末尾で挿入してください。");
                }
                end = source.IndexOfAny(['\r', '\n'], start);
                if (end < 0) end = source.Length;
                if (!source.AsSpan(start, end - start).SequenceEqual(image.Original))
                    throw new InvalidDataException("画像の元の行が変わりました。");
                return Replace(start, end, raw);
            }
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
                if (!was.Contains('\n') && !was.Contains('\r')) return Replace(start, end, raw);
                var updated = new DocumentEditBuffer(was);
                updated.Update(raw);
                return Replace(start, end, updated.Current);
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
                return Replace(start, end, string.Empty);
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
                    // The editor's blocks are separated in the source as well: ordinary
                    // adjacent blocks need a blank line, whereas two different list
                    // kinds need the AsciiDoc list separator (blank lines alone nest them).
                    static int Kind(string line) => line.StartsWith(". ") ? 1 : line.StartsWith("* ") ? 2 :
                        System.Text.RegularExpressions.Regex.IsMatch(line, "^={1,6} ") ? 3 : 0;
                    static bool ListKind(int kind) => kind is 1 or 2;
                    static bool Mixed(int left, int right) => ListKind(left) && ListKind(right) && left != right;
                    static bool NeedBlank(int left, int right) => !(left == right && ListKind(left)) && !(left == 3 && right == 3);
                    var pieces = raw.ReplaceLineEndings("\n").Split("\n\n");
                    var firstKind = Kind(pieces[0]);
                    var lastKind = Kind(pieces[^1]);
                    for (var i = 1; i < pieces.Length; i++)
                        if (Mixed(Kind(pieces[i - 1]), Kind(pieces[i]))) pieces[i - 1] += "\n\n//";
                    if (pieces.Length > 1) raw = string.Join("\n\n", pieces).ReplaceLineEndings(eol);

                    var previous = slots.Where(s => s.Line < slot.Line && s.Part == 0 && s.Kind is "heading" or "paragraph" or "item").MaxBy(s => s.Line);
                    var previousStart = LineOffset(Math.Max(0, slot.Line - 1));
                    var previousKind = previous is not null && liveEdits?.TryGetValue(previous.Line, out var priorEdit) == true
                        ? Kind(priorEdit.Text.ReplaceLineEndings("\n").Split("\n\n")[^1])
                        : previous is null ? 0 : Kind(previous.Prefix + previous.Original);
                    var adjacentPrevious = previous is not null && source.AsSpan(LineOffset(previous.Line + 1), start - LineOffset(previous.Line + 1)).IsWhiteSpace();
                    var addBefore = adjacentPrevious && Mixed(previousKind, firstKind);
                    var firstChanged = Kind(slot.Prefix + slot.Original) != firstKind;
                    var lastChanged = Kind(slot.Prefix + slot.Original) != lastKind || pieces.Length > 1;
                    if (slot.Line > 0 && !source.AsSpan(previousStart, start - previousStart).IsWhiteSpace() &&
                        (firstChanged && NeedBlank(previousKind, firstKind) || addBefore))
                    {
                        if (!adjacentPrevious)
                            throw new InvalidDataException("前の行との区切りを確認できません。ソース表示で変更してください。");
                        var separator = source[start - 1] == '\r' && eol == "\n" ? "\r" : eol;
                        if (!raw.StartsWith('\r') && !raw.StartsWith('\n')) raw = separator + raw;
                    }
                    if (addBefore) raw = eol + "//" + eol + eol + raw.TrimStart('\r','\n');

                    var next = slots.Where(s => s.Line > slot.Line && s.Part == 0 && s.Kind is "heading" or "paragraph" or "item").MinBy(s => s.Line);
                    var nextStart = LineOffset(slot.Line + 1);
                    var nextEnd = LineOffset(slot.Line + 2);
                    var nextKind = next is null ? 0 : Kind(next.Prefix + next.Original);
                    // When both sides change, the right-side edit (applied first) owns
                    // the mixed-list separator so the earlier replacement cannot add it twice.
                    var addAfter = next is not null && liveEdits?.ContainsKey(next.Line) != true &&
                        source.AsSpan(nextStart, LineOffset(next.Line) - nextStart).IsWhiteSpace() && Mixed(lastKind,nextKind);
                    if (addAfter) raw += eol + eol + "//" + (Separated(source.AsSpan(end), true) ? "" : eol);
                    else if (lastChanged && nextStart < source.Length && !source.AsSpan(nextStart, nextEnd - nextStart).IsWhiteSpace() &&
                        NeedBlank(lastKind, Kind(source[nextStart..nextEnd].TrimEnd('\r', '\n'))))
                    {
                        var terminator = source[end..nextStart];
                        var separator = terminator == "\r" && eol == "\n" ? "\r" : eol;
                        var tail = raw.AsSpan(raw.LastIndexOfAny(['\r', '\n']) + 1);
                        if (!tail.IsWhiteSpace() || raw.EndsWith('\r') && terminator == "\n")
                            return Replace(start, nextStart, raw + terminator + separator);
                    }
                    return Replace(start, end, raw);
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
        return Replace(start, end, Pad(left, false) + raw + Pad(right, true) + suffix);

        string Pad(string side, bool forward) => string.IsNullOrWhiteSpace(side) || Separated(side, forward) ? "" :
            (forward ? side[0] : side[^1]) is '\r' or '\n' ? eol : eol + eol;
    }

    // Keep all line anchors relative to the frozen source. Later edits cannot move an earlier line.
    internal static string ApplyLive(string source, VisualDocument view, VisualTextEdit[] edits, List<PlacedTableCheck>? tablePlacements = null,
        Action<string, VisualTextEdit, int, int, string>? trackReplacement = null)
    {
        var plain = edits.Where(e => e.Operation is null).ToArray();
        if (plain.Any(e => !view.Slots.Any(s => s.Line == e.Line && s.Part == e.Part && s.Kind is "cell" or "quote" or "list-text" or "block-text")))
            throw new InvalidDataException("編集位置を確認できません。");
        var result = VisualTextEdits.Apply(source, view.Slots, plain);
        var blocks = edits.Where(e => e.Operation is not null).ToArray();
        if (blocks.GroupBy(e => e.Line).Any(g => g.Count() != 1) ||
            blocks.Any(e => e.Part != 0 || !(e.Operation == "end" && e.Line == -1 || e.Operation is ("replace" or "code" or "join" or "image" or "image-blocks" or "range") && e.Line >= 0)))
            throw new InvalidDataException("編集位置を確認できません。");
        var byLine = blocks.ToDictionary(e => e.Line);
        var pending = new List<(int Offset, TableCheck Check)>();
        foreach (var edit in blocks.OrderByDescending(e => e.Operation == "end" ? int.MaxValue : e.Line))
        {
            result = Apply(result, view.Slots, edit, view.HeaderLine, view.BodyStartLine, byLine, tablePlacements is null && trackReplacement is null ? null : (start, end, replacement) =>
            {
                trackReplacement?.Invoke(result, edit, start, end, replacement);
                if (tablePlacements is null) return;
                for (var i = 0; i < pending.Count; i++)
                {
                    var (offset, check) = pending[i];
                    if (offset >= start && offset < end) throw new InvalidDataException("表の編集範囲が重複しています。");
                    if (offset >= end) pending[i] = (offset + replacement.Length - (end - start), check);
                }
                foreach (var check in edit.TableChecks ?? [])
                    pending.Add((start + PlacedOffset(edit.Text, replacement, check.Raw, check.RelativeLine), check));
            });
        }
        if (tablePlacements is not null)
            foreach (var (offset, check) in pending)
                tablePlacements.Add(new(PhysicalLine(result, offset), check));
        return result;
    }

    // Table locations are tracked through the actual C# replacement, not by
    // searching the full output for repeated cell text. Added separators may
    // shift lines; the ordered occurrences within one replacement remain exact.
    internal static int PlacedOffset(string authored, string replacement, string raw, int relativeLine)
    {
        var needle = raw.ReplaceLineEndings("\n").Split('\n');
        static int[] Occurrences(string text, string[] needle)
        {
            var lines = text.ReplaceLineEndings("\n").Split('\n');
            return Enumerable.Range(0, Math.Max(0, lines.Length - needle.Length + 1))
                .Where(i => lines.AsSpan(i, needle.Length).SequenceEqual(needle)).ToArray();
        }
        var before = Occurrences(authored, needle);
        var after = Occurrences(replacement, needle);
        var occurrence = Array.IndexOf(before, relativeLine);
        if (occurrence < 0 || before.Length != after.Length)
            throw new InvalidDataException("変更した要素の保存位置を確認できません。");
        var offset = 0;
        for (var i = 0; i < after[occurrence]; i++)
        {
            var end = replacement.IndexOfAny(['\r', '\n'], offset);
            if (end < 0) throw new InvalidDataException("変更した要素の保存位置を確認できません。");
            offset = end + (replacement.AsSpan(end).StartsWith("\r\n") ? 2 : 1);
        }
        return offset;
    }

    internal static int PhysicalLine(string source, int offset)
    {
        var line = 0;
        for (var i = 0; i < offset; i++)
        {
            if (source[i] == '\r') { line++; if (i + 1 < offset && source[i + 1] == '\n') i++; }
            else if (source[i] == '\n') line++;
        }
        return line;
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
