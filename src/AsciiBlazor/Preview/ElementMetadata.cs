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
        (node.Context, Fence(opener)) is ("quote" or "verse", '_') or ("open" or "listing", '-')
        or ("literal", '.') or ("sidebar", '*') or ("admonition" or "example", '=') or ("pass" or "stem", '+');

    internal static int? Caret(string source, Range range, int hint, string? text, int column)
    {
        if (!range.BlockSource || string.IsNullOrEmpty(text)) return null;
        var lines = Lines(source);
        // Prefer the physical line supplied by the parser. For generated labels and
        // verbatim content, accept only a single matching span inside this block.
        var offset = 0;
        int? only = null;
        var matches = 0;
        for (int line=range.Start; line<range.End; line++)
        {
            var value = lines[line];
            var first = value.IndexOf(text, StringComparison.Ordinal);
            if (first >= 0)
            {
                var unique = value.IndexOf(text, first + 1, StringComparison.Ordinal) < 0;
                only = offset + first + Math.Clamp(column, 0, text.Length);
                if (unique && line == hint) return only;
                matches += unique ? 1 : 2;
            }
            offset += value.Length + 1;
        }
        return matches==1?only:null;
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
