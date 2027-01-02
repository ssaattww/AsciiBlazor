namespace AsciiBlazor.Preview;

/// <summary>ライブ表示のリンク本文と自動付加した注記のUTF-16範囲です。</summary>
public sealed record BlockLinkSpan(int LabelStart, int NoticeStart, int NoticeEnd);

/// <summary>ローカル原文のメタデータ候補を、解析器で実際に属性を受け取ったブロックに対応付けます。</summary>
internal static class ElementMetadata
{
    internal sealed record Node(int Line, string Context, int? Marker, int Lines = 0, int Parent = -1, int? Citation = null, string? Style = null, string[]? SourceLines = null, bool Attributes = false, bool LinePreserving = false);
    internal sealed record Range(int Start, int Body, int End, string Context, int? Citation = null)
    {
        public bool BlockSource { get; init; }
        internal bool Attributes { get; init; }
        internal bool LinePreserving { get; init; }
        internal Dictionary<int, ParagraphSource> Paragraphs { get; } = [];
        internal List<string> Children { get; } = [];
        public IReadOnlyList<string> ChildBoundaries => Children;

        // Lists have separately owned entries. Ordinary table contents belong to
        // the parser's whole-table source range; editor buttons are separate controls.
        public string? ChildControls => Context switch
        {
            "ulist" or "olist" or "dlist" => "li [data-live-id],dt [data-live-id],dd [data-live-id]",
            _ => null
        };
    }
    internal sealed record ParagraphSource(int[] Lines, bool Attributes);
    internal sealed record Probe(string Source, string Key, int[] Map, int[] Starts, bool[] Trivia);

    private static string? SingleLineContext(string line)
    {
        if (line.Length > 1 && line[0] is ' ' or '\t' && !string.IsNullOrWhiteSpace(line)) return "literal";
        var colon = line.IndexOf(':');
        return colon > 0 && colon + 1 < line.Length && line[colon + 1] is ' ' or '\t' &&
            line[..colon] is "NOTE" or "TIP" or "IMPORTANT" or "WARNING" or "CAUTION" ? "admonition" : null;
    }

    internal static bool MightHaveMetadata(string source) => Lines(source).Any(s => IsMetadataLine(s) || Fence(s) != '\0' || SingleLineContext(s) != null);

    private static char Fence(string value)
    {
        var s = value.TrimEnd(' ', '\t');
        return s == "--" || s.Length >= 4 && "-._=*+".Contains(s[0]) && s.All(c => c == s[0]) ? s[0] : '\0';
    }

    private static bool IsBlock(Node node, string opener) => node.Style != "mermaid" &&
        ((node.Context, Fence(opener)) is ("quote" or "verse", '_') or ("open" or "listing", '-')
        or ("literal", '.') or ("sidebar", '*') or ("admonition" or "example", '=') or ("pass" or "stem", '+')
        || opener.TrimEnd(' ', '\t') == "--" && node.Context is "quote" or "verse" or "literal" or "admonition" or "example" or "sidebar" or "pass" or "stem");

    // Both the parser's physical extent and the browser's complete visible
    // scope are needed. The visible scope can contain replacements and generated
    // text; it is not in general a substring or a subsequence of the raw source.
    internal static int? Caret(string source, Range range, int hint, string? text, int column, int count, string? scope, int generatedPrefix = 0, IReadOnlyList<BlockLinkSpan>? links = null)
    {
        if (!range.BlockSource || string.IsNullOrEmpty(text) || column < 0 || column > text.Length) return null;
        if (!TryRemoveLinkNotices(ref text, ref column, ref generatedPrefix, links, out var renderedLabels)) return null;
        var lines = Lines(source);
        int[] selected;
        var attributes = range.Attributes;
        int firstColumn = 0;
        switch (scope)
        {
            case "paragraph":
                if (!range.Paragraphs.TryGetValue(hint, out var paragraph) || paragraph.Lines.Length != count) return null;
                selected = paragraph.Lines;
                attributes = paragraph.Attributes;
                break;
            case "body":
                selected = Enumerable.Range(range.Body + 1, range.End - range.Body - 2).ToArray();
                if (range.LinePreserving)
                {
                    // The parser proved these preformatted lines have only
                    // within-line substitutions; a line index is meaningful.
                    var displayedLines = text.Split('\n');
                    if (displayedLines.Length == selected.Length)
                    {
                        int index = 0;
                        while (index + 1 < displayedLines.Length && column > displayedLines[index].Length)
                            column -= displayedLines[index++].Length + 1;
                        text = displayedLines[index];
                        selected = [selected[index]];
                    }
                }
                break;
            case "title":
                selected = Enumerable.Range(range.Start, range.Body - range.Start)
                    .Where(i => lines[i].Length > 1 && lines[i][0] == '.' && lines[i][1] != '.' && !char.IsWhiteSpace(lines[i][1])).ToArray();
                if (selected.Length != 1 || generatedPrefix < 0 || generatedPrefix > column || generatedPrefix > text.Length) return null;
                firstColumn = 1;
                text = text[generatedPrefix..];
                column -= generatedPrefix;
                attributes = true;
                break;
            case "metadata":
                selected = Enumerable.Range(range.Start, range.Body - range.Start).ToArray();
                attributes = true;
                break;
            default:
                return null;
        }
        if (selected.Length == 0 || selected[0] < range.Start || selected[^1] >= range.End || text.Length == 0) return null;
        // Each projected character retains its original block-relative UTF-16 position.
        // A parser-omitted comment is absent from the projection, not from the file.
        var positions = new List<int>();
        var rawBuilder = new System.Text.StringBuilder();
        int sourceLine = range.Start, offset = 0;
        foreach (var line in selected)
        {
            while (sourceLine < line) offset += lines[sourceLine++].Length + 1;
            if (positions.Count > 0)
            {
                rawBuilder.Append('\n');
                positions.Add(offset - 1);
            }
            for (int i = line == selected[0] ? firstColumn : 0; i < lines[line].Length; i++)
            {
                rawBuilder.Append(lines[line][i]);
                positions.Add(offset + i);
            }
        }
        var raw = rawBuilder.ToString();
        if (raw.Length == 0) return null;
        var excluded = new bool[raw.Length];
        // A parser-enabled attribute reference is a source directive, not a
        // literal copy of its expansion. Exclude the reference itself rather
        // than guessing which characters of the expansion belong to its name.
        if (attributes)
            foreach (System.Text.RegularExpressions.Match reference in System.Text.RegularExpressions.Regex.Matches(raw, @"(?<!\\)\{[\w][\w-]*(?::[^{}\r\n]*)?\}"))
                Array.Fill(excluded, true, reference.Index, reference.Length);

        // The renderer supplies the exact label and notice ranges. Only when
        // its labels agree with the authored macros in order can we exclude
        // their URI and brackets; otherwise ordinary alignment decides.
        if (scope == "paragraph" && renderedLabels.Count > 0)
        {
            var macros = System.Text.RegularExpressions.Regex.Matches(raw, @"(?:link:)?https?://[^\s\[\]]+\[(?<label>[^\[\]\n]+)\]");
            if (macros.Count == renderedLabels.Count &&
                macros.Select(m => m.Groups["label"].Value).SequenceEqual(renderedLabels))
                foreach (System.Text.RegularExpressions.Match macro in macros)
                {
                    var label = macro.Groups["label"];
                    Array.Fill(excluded, true, macro.Index, label.Index - macro.Index);
                    Array.Fill(excluded, true, label.Index + label.Length, macro.Index + macro.Length - label.Index - label.Length);
                }
        }
        var selectedCharacter = Math.Min(column, text.Length - 1);
        return AlignedCharacter(raw, excluded, text, selectedCharacter) is int site
            ? positions[site] + (column == text.Length ? 1 : 0) : null;
    }

    private static bool TryRemoveLinkNotices(ref string text, ref int column, ref int generatedPrefix,
        IReadOnlyList<BlockLinkSpan>? links, out List<string> labels)
    {
        labels = [];
        if (links is null || links.Count == 0) return true;
        const string linkNotice = "［参照先の読み込みは後続対応］";
        var cleaned = new System.Text.StringBuilder(text.Length);
        int previousEnd = 0, removedBeforeCaret = 0, removedBeforePrefix = 0;
        foreach (var link in links)
        {
            if (link.LabelStart < previousEnd || link.NoticeStart < link.LabelStart ||
                link.NoticeEnd <= link.NoticeStart || link.NoticeEnd > text.Length ||
                !text.AsSpan(link.NoticeStart, link.NoticeEnd - link.NoticeStart).SequenceEqual(linkNotice))
                return false;
            // A click in a generated notice has no authored character position.
            if (column >= link.NoticeStart && column < link.NoticeEnd) return false;
            if (generatedPrefix > link.NoticeStart && generatedPrefix < link.NoticeEnd) return false;
            labels.Add(text[link.LabelStart..link.NoticeStart]);
            if (column >= link.NoticeEnd) removedBeforeCaret += link.NoticeEnd - link.NoticeStart;
            if (generatedPrefix >= link.NoticeEnd) removedBeforePrefix += link.NoticeEnd - link.NoticeStart;
            cleaned.Append(text.AsSpan(previousEnd, link.NoticeStart - previousEnd));
            previousEnd = link.NoticeEnd;
        }
        cleaned.Append(text.AsSpan(previousEnd));
        text = cleaned.ToString();
        column -= removedBeforeCaret;
        generatedPrefix -= removedBeforePrefix;
        return true;
    }

    // A complete subsequence, when one exists, is the linear-time case of the
    // same optimum. Otherwise calculate only two LCS rows around the click.
    // A character is proven only when all optimal alignments must match it to
    // the same source character (including the alternative of skipping it).
    private static int? AlignedCharacter(string raw, bool[] excluded, string visible, int selected)
    {
        int left = 0, earliest = -1;
        bool complete = true;
        for (int i = 0; i < visible.Length; i++)
        {
            while (left < raw.Length && (excluded[left] || raw[left] != visible[i])) left++;
            if (left == raw.Length) { complete = false; break; }
            if (i == selected) earliest = left;
            left++;
        }
        if (complete)
        {
            int right = raw.Length - 1;
            for (int i = visible.Length - 1; i >= selected; i--)
            {
                while (right >= 0 && (excluded[right] || raw[right] != visible[i])) right--;
                if (i == selected) return earliest == right ? earliest : null;
                right--;
            }
        }
        // Keep interactive work bounded even in a large transformed listing.
        // Exact/subsequence mapping above remains linear for long plain listings.
        const long maxAlignmentCells = 4_000_000;
        if ((long)raw.Length * visible.Length > maxAlignmentCells) return null;
        int[] before = AlignmentRow(raw, excluded, visible.AsSpan(0, selected), false);
        int[] after = AlignmentRow(raw, excluded, visible.AsSpan(selected + 1), true);
        int bestMatch = -1, bestSkip = -1, site = -1;
        for (int i = 0; i <= raw.Length; i++)
        {
            bestSkip = Math.Max(bestSkip, before[i] + after[raw.Length - i]);
            if (i == raw.Length || excluded[i] || raw[i] != visible[selected]) continue;
            int score = before[i] + 1 + after[raw.Length - i - 1];
            if (score > bestMatch) { bestMatch = score; site = i; }
            else if (score == bestMatch) site = -1;
        }
        return bestMatch > bestSkip && site >= 0 ? site : null;
    }

    private static int[] AlignmentRow(string raw, bool[] excluded, ReadOnlySpan<char> visible, bool reverse)
    {
        var row = new int[raw.Length + 1];
        for (int v = 0; v < visible.Length; v++)
        {
            char character = visible[reverse ? visible.Length - v - 1 : v];
            int diagonal = 0;
            for (int i = 1; i <= raw.Length; i++)
            {
                int previous = row[i], index = reverse ? raw.Length - i : i - 1;
                row[i] = !excluded[index] && raw[index] == character
                    ? diagonal + 1 : Math.Max(previous, row[i - 1]);
                diagonal = previous;
            }
        }
        return row;
    }

    internal static Probe Prepare(string source, Node[] parsed)
    {
        var lines = Lines(source);
        var key = "ab-owner-" + Guid.NewGuid().ToString("N");
        var text = new List<string>();
        var map = new List<int>();
        var starts = new List<int>();
        var opaque = OpaqueLines(lines, parsed);
        var trivia = MetadataTrivia(lines, opaque);
        bool following = false;
        for (int i = 0; i < lines.Length; i++)
        {
            var s = lines[i];
            bool candidate = !opaque[i] && !trivia[i] && IsMetadataLine(s);
            if (candidate && !following)
            {
                starts.Add(i);
                text.Add($"[{key}={i}]");
                map.Add(-1);
            }
            // The parser carries local attributes across blank lines and comments.
            // A document setting or another authored block ends the contiguous local range.
            following = candidate || following && trivia[i];
            text.Add(s);
            map.Add(i);
        }
        return new(string.Join('\n', text), key, [.. map], [.. starts], trivia);
    }

    internal static Dictionary<int, Range> Resolve(string source, Probe probe, Node[] parsed, Node[] marked)
    {
        var lines = Lines(source);
        var starts = probe.Starts.ToHashSet();
        var owners = new Dictionary<int, Range>();
        // A listing containing only a resolved include has a virtual parser location.
        // The include reader supplies its physical directive; only a delimited, local
        // directive is accepted as the body of that listing.
        parsed = NormalizeQuotes(parsed, lines);
        marked = NormalizeQuotes(marked, Lines(probe.Source));
        var byLocation = parsed.Select((node, index) => (node, index)).ToLookup(p => (p.node.Line, p.node.Context));
        var ends = parsed.Select(n => n.Line + Math.Max(n.Lines, 1)).ToArray();
        var physicalLocations = parsed.Where(n => n.Line >= 0).Select(n => n.Line).Distinct().Order().ToArray();
        for (int i = parsed.Length - 1; i >= 0; i--)
            if (parsed[i].Parent is var parent && parent >= 0 && parent < i)
                ends[parent] = Math.Max(ends[parent], ends[i]);
        foreach (var n in marked)
        {
            if (n.Marker is not int start || !starts.Contains(start) || n.Line < 0 || n.Line >= probe.Map.Length) continue;
            var body = probe.Map[n.Line];
            if (body <= start || body >= lines.Length) continue;
            var match = byLocation[(body, n.Context)].ToArray();
            if (match.Length != 1) continue;
            // The synthetic attribute must reach the same original physical block.
            // Preserve interstitial comments/blank lines, but never absorb document settings or other blocks.
            if (Enumerable.Range(start, body - start).Any(i => !probe.Trivia[i] && !IsMetadataLine(lines[i]))) continue;
            var end = body + 1;
            var opener = lines[body].TrimEnd(' ', '\t');
            if (opener.Length >= 4 && (opener.All(c => c == opener[0]) && "-._=*+/".Contains(opener[0]) ||
                "|!,:".Contains(opener[0]) && opener.AsSpan(1).IndexOfAnyExcept('=') < 0) || opener == "--")
            {
                int close = Array.FindIndex(lines, body + 1, value => value.TrimEnd(' ', '\t') == opener);
                if (close < 0) continue;
                end = close + 1;
            }
            else if (n.Context is "ulist" or "olist" or "dlist")
                end = Math.Min(lines.Length, ends[match[0].index]);
            else if (match[0].node.Lines > 0)
            {
                if (n.Lines != match[0].node.Lines || PhysicalBodyEnd(lines, probe.Trivia, parsed, body, n.Lines) is not int through) continue;
                end = through;
            }
            owners.TryAdd(body, new(start, body, end, n.Context, match[0].node.Citation));
        }
        foreach (var n in parsed)
        {
            if (n.Line < 0 || n.Line >= lines.Length) continue;
            if (n.Lines == 1 && SingleLineContext(lines[n.Line]) == n.Context)
            {
                // The parser, not the prefix alone, owns this physical line. A
                // prefix inside a listing must remain ordinary listing content.
                owners.TryAdd(n.Line,new(n.Line,n.Line,n.Line+1,n.Context));
                continue;
            }
            if (!IsBlock(n,lines[n.Line])) continue;
            var opener = lines[n.Line].TrimEnd(' ', '\t');
            var close = Array.FindIndex(lines,n.Line+1,value => value.TrimEnd(' ','\t') == opener);
            if(close < 0) continue;
            var current = owners.GetValueOrDefault(n.Line);
            if(current is not null && current.Context != n.Context) continue;
            owners[n.Line] = new(current?.Start ?? n.Line,n.Line,close+1,n.Context,n.Citation) { BlockSource=true, Attributes=n.Attributes,
                LinePreserving=n.LinePreserving && n.SourceLines is { } authored && authored.SequenceEqual(lines[(n.Line + 1)..close]) };
        }
        // A nested child can end an enclosing raw region without becoming editable.
        // Heading attributes belong to the heading line, not to all following blocks.
        for (int i = 0; i < parsed.Length; i++)
        {
            var child = parsed[i];
            if (child.Line < 0) continue;
            for (int p = child.Parent; p >= 0 && p < i;)
            {
                var parent = parsed[p];
                if (parent.Line != child.Line && owners.TryGetValue(parent.Line, out var owner) &&
                    owner.Context == parent.Context && child.Line >= owner.Body && child.Line < owner.End)
                {
                    if (owner.BlockSource && child.Context == "paragraph" &&
                        ParagraphLines(lines, probe.Trivia, physicalLocations, child, owner) is { } physical)
                        owner.Paragraphs[child.Line] = new(physical, child.Attributes);
                    owner.Children.Add($"{child.Line}:{child.Context}");
                    break;
                }
                var next = parent.Parent;
                if (next >= p) break;
                p = next;
            }
        }
        return owners;
    }

    private static int[]? ParagraphLines(string[] lines, bool[] trivia, int[] physicalLocations, Node node, Range owner)
    {
        if (node.Lines <= 0 || node.Line <= owner.Body || node.SourceLines is { } expected && expected.Length != node.Lines) return null;
        int next = Array.BinarySearch(physicalLocations, node.Line) + 1;
        int limit = Math.Min(owner.End - 1, next > 0 && next < physicalLocations.Length ? physicalLocations[next] : lines.Length);
        var physical = new List<int>();
        for (int i = node.Line; i < limit; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) return null;
            if (trivia[i]) continue;
            if (node.SourceLines is { } authored &&
                authored[physical.Count].TrimEnd(' ', '\t') != lines[i].TrimEnd(' ', '\t')) return null;
            physical.Add(i);
            if (physical.Count == node.Lines) return [.. physical];
        }
        return null;
    }

    private static int? PhysicalBodyEnd(string[] lines, bool[] trivia, Node[] parsed, int body, int remaining)
    {
        // Non-delimited blocks expose their authored body line count in the parser.
        // A prose comment may be omitted from that count, so walk physical lines without crossing the next parsed block or a blank line.
        var limit = parsed.Where(node => node.Line > body).Select(node => node.Line).DefaultIfEmpty(lines.Length).Min();
        for (int i = body; i < limit && i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) return null;
            if (!trivia[i] && --remaining == 0) return i + 1;
        }
        return null;
    }

    private static bool IsMetadataLine(string s) =>
        s.StartsWith('[') && s.TrimEnd(' ', '\t').EndsWith(']') ||
        s.Length > 1 && s[0] == '.' && s[1] != '.' && !char.IsWhiteSpace(s[1]);

    private static bool[] OpaqueLines(string[] lines, Node[] parsed)
    {
        var opaque = new bool[lines.Length];
        foreach (var node in parsed)
        {
            if (node.Context is not ("listing" or "literal" or "pass" or "stem" or "verse" or "table") || node.Line < 0 || node.Line >= lines.Length) continue;
            var opener = lines[node.Line].TrimEnd(' ', '\t');
            var end = Math.Min(lines.Length, node.Line + Math.Max(1, node.Lines));
            if (opener.Length >= 4 && (opener.All(c => c == opener[0]) && "-._+".Contains(opener[0]) ||
                "|!,:".Contains(opener[0]) && opener.AsSpan(1).IndexOfAnyExcept('=') < 0) || opener == "--")
            {
                for (int i = node.Line + 1; i < lines.Length; i++)
                    if (lines[i].TrimEnd(' ', '\t') == opener) { end = i + 1; break; }
            }
            // Parser-owned verbatim/table bodies can contain text which merely resembles comment delimiters or attributes.
            Array.Fill(opaque, true, node.Line, end - node.Line);
        }
        return opaque;
    }

    private static bool[] MetadataTrivia(string[] lines, bool[] opaque)
    {
        var trivia = new bool[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            if (opaque[i]) continue;
            var line = lines[i].TrimEnd(' ', '\t');
            if (string.IsNullOrWhiteSpace(line)) { trivia[i] = true; continue; }
            if (!line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.Length < 4 || !line.All(c => c == '/')) { trivia[i] = true; continue; }
            // Only a complete matching block comment belongs to the interstitial trivia.
            for (int j = i + 1; j < lines.Length; j++)
                if (!opaque[j] && lines[j].TrimEnd(' ', '\t') == line)
                {
                    Array.Fill(trivia, true, i, j - i + 1);
                    i = j;
                    break;
                }
        }
        return trivia;
    }

    private static Node[] NormalizeQuotes(Node[] nodes, string[] lines) => nodes.Select(n =>
        n is { Context: "listing", Line: < 0, Citation: int at } &&
        at > 0 && at + 1 < lines.Length && lines[at - 1].TrimEnd(' ', '\t') == "----" &&
        lines[at].StartsWith("include::", StringComparison.Ordinal) && lines[at + 1].TrimEnd(' ', '\t') == "----"
            ? n with { Line = at - 1 } : n).ToArray();

    internal static string Read(string source, Range r) => string.Join('\n', Lines(source)[r.Start..r.End]);
    internal static string Replace(string source, Range range, string edited)
    {
        var offsets = new List<int> {source.StartsWith('\uFEFF') ? 1 : 0};
        for (int i = 0; i < source.Length; i++)
            if (source[i] is '\r' or '\n') {
                if (source[i]=='\r' && i+1<source.Length && source[i+1]=='\n') i++;
                offsets.Add(i+1);
            }
        var begin = offsets[range.Start];
        int finish = range.End < offsets.Count ? offsets[range.End] : source.Length;
        while (finish > begin && source[finish-1] is '\r' or '\n') finish--;
        var slice = new DocumentEditBuffer(source[begin..finish]);
        slice.Update(edited);
        return source[..begin] + slice.Current + source[finish..];
    }
    private static string[] Lines(string s) => s.TrimStart('\uFEFF').Replace("\r\n","\n",StringComparison.Ordinal).Replace('\r','\n').Split('\n');
}
