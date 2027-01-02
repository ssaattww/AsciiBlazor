namespace AsciiBlazor.Preview;

/// <summary>ローカル原文のメタデータ候補を、解析器で実際に属性を受け取ったブロックに対応付けます。</summary>
internal static class ElementMetadata
{
    internal sealed record Node(int Line, string Context, int? Marker, int Lines = 0, int Parent = -1, int? Citation = null, string? Style = null);
    internal sealed record Range(int Start, int Body, int End, string Context, int? Citation = null)
    {
        public bool BlockSource { get; init; }
        internal List<string> Children { get; } = [];
        public IReadOnlyList<string> ChildBoundaries => Children;

        // The same HTML cell can mean either a table value or an admonition label.
        // Preserve child controls only for the parsed block that owns them.
        public string? ChildControls => Context switch
        {
            "table" => "td,th",
            "listing" when Citation.HasValue => "[data-quote-directive]",
            "ulist" or "olist" or "dlist" => "li [data-live-id],dt [data-live-id],dd [data-live-id]",
            _ => null
        };
    }
    internal sealed record Probe(string Source, string Key, int[] Map, int[] Starts, bool[] Trivia);

    internal static bool MightHaveMetadata(string source) => Lines(source).Any(s => IsMetadataLine(s) || Fence(s) != '\0');

    private static char Fence(string value)
    {
        var s = value.TrimEnd(' ', '\t');
        return s == "--" || s.Length >= 4 && "-._=*+".Contains(s[0]) && s.All(c => c == s[0]) ? s[0] : '\0';
    }

    private static bool IsBlock(Node node, string opener) => !node.Citation.HasValue && node.Style != "mermaid" &&
        ((node.Context, Fence(opener)) is ("quote" or "verse", '_') or ("open" or "listing", '-')
        or ("literal", '.') or ("sidebar", '*') or ("admonition" or "example", '=') or ("pass" or "stem", '+')
        || opener.TrimEnd(' ', '\t') == "--" && node.Context is "quote" or "verse" or "literal" or "admonition" or "example" or "sidebar" or "pass" or "stem");

    // Use the complete rendered scope and its UTF-16 position. Equal words/lines
    // are distinguished by their actual order, not by finding a clicked word.
    internal static int? Caret(string source, Range range, int hint, string? text, int column, int count, string? scope)
    {
        if (!range.BlockSource || string.IsNullOrEmpty(text) || column < 0 || column > text.Length) return null;
        var lines = Lines(source);
        var first = scope switch { "paragraph" => hint, "body" => range.Body + 1, "metadata" => range.Start, _ => -1 };
        var end = scope switch { "paragraph" => hint + count, "body" => range.End - 1, "metadata" => range.Body, _ => -1 };
        if (first < range.Start || first >= end || end > range.End ||
            scope == "paragraph" && (first <= range.Body || end >= range.End)) return null;
        var raw = string.Join('\n', lines[first..end]);
        var offset = lines[range.Start..first].Sum(line => line.Length + 1);

        // The HTML converter adds layout whitespace and, for STEM, math wrappers.
        // Strip only known generated content, adjusting the DOM caret with it.
        var leading = text.Length - text.TrimStart('\n', '\r').Length;
        column -= leading;
        text = text.Trim('\n', '\r');
        if (range.Context == "stem" && scope == "body")
        {
            foreach (var (open, close) in new[] { ("\\$", "\\$"), ("\\[", "\\]") })
                if (text.StartsWith(open, StringComparison.Ordinal) && text.EndsWith(close, StringComparison.Ordinal) &&
                    text.Length >= open.Length + close.Length && !(raw.StartsWith(open, StringComparison.Ordinal) && raw.EndsWith(close, StringComparison.Ordinal)))
                {
                    text = text[open.Length..^close.Length];
                    column -= open.Length;
                    break;
                }
        }
        if (scope == "metadata" && text.StartsWith("— ", StringComparison.Ordinal) && !raw.Contains("— ", StringComparison.Ordinal))
        {
            text = text[2..];
            column -= 2;
        }
        const string linkNotice = "［参照先の読み込みは後続対応］";
        if (!raw.Contains(linkNotice, StringComparison.Ordinal))
        {
            for (int i = text.IndexOf(linkNotice, StringComparison.Ordinal); i >= 0; i = text.IndexOf(linkNotice, i, StringComparison.Ordinal))
            {
                if (column >= i && column < i + linkNotice.Length) return null;
                if (column >= i + linkNotice.Length) column -= linkNotice.Length;
                text = text.Remove(i, linkNotice.Length);
            }
        }
        if (text.Length == 0 || column < 0 || column > text.Length) return null;
        if (scope == "paragraph")
        {
            // The renderer exposes a labelled link as its label, not the URI.
            // Project this specific macro form before aligning the whole paragraph.
            // Keep all original positions; unknown substitutions fail closed.
            var links = System.Text.RegularExpressions.Regex.Matches(raw, @"(?:link:)?https?://[^\s\[\]]+\[(?<label>[^\[\]\n]+)\]");
            if (links.Count > 0)
            {
                var positions = new List<int>();
                int cursor = 0;
                foreach (System.Text.RegularExpressions.Match link in links)
                {
                    var label = link.Groups["label"];
                    for (; cursor < link.Index; cursor++) positions.Add(cursor);
                    for (int i = label.Index; i < label.Index + label.Length; i++) positions.Add(i);
                    cursor = link.Index + link.Length;
                }
                for (; cursor < raw.Length; cursor++) positions.Add(cursor);
                var projected = new string(positions.Select(i => raw[i]).ToArray());
                if (AlignedCaret(projected, text, column) is int site)
                    return offset + (site == positions.Count ? positions[^1] + 1 : positions[site]);
            }
        }
        return AlignedCaret(raw, text, column) is int position ? offset + position : null;
    }

    private static int? AlignedCaret(string raw, string visible, int column)
    {
        // A complete monotonic alignment has a unique clicked character only if
        // scanning from both ends agrees there. Neither an ambiguous nor a
        // generated character is silently attributed to the first occurrence.
        var selected = Math.Min(column, visible.Length - 1);
        int left = -1, right = raw.Length, earliest = -1, latest = -1;
        for (int i = 0; i < visible.Length; i++)
        {
            left = raw.IndexOf(visible[i], left + 1);
            if (left < 0) return null;
            if (i == selected) earliest = left;
        }
        for (int i = visible.Length - 1; i >= 0; i--)
        {
            if (right == 0) return null;
            right = raw.LastIndexOf(visible[i], right - 1);
            if (right < 0) return null;
            if (i == selected) latest = right;
        }
        return earliest == latest ? earliest + (column == visible.Length ? 1 : 0) : null;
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
            if (n.Line < 0 || n.Line >= lines.Length || !IsBlock(n,lines[n.Line])) continue;
            var opener = lines[n.Line].TrimEnd(' ', '\t');
            var close = Array.FindIndex(lines,n.Line+1,value => value.TrimEnd(' ','\t') == opener);
            if(close < 0) continue;
            var current = owners.GetValueOrDefault(n.Line);
            if(current is not null && current.Context != n.Context) continue;
            owners[n.Line] = new(current?.Start ?? n.Line,n.Line,close+1,n.Context) { BlockSource=true };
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
