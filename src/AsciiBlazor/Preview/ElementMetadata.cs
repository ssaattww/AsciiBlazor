namespace AsciiBlazor.Preview;

/// <summary>ローカル原文のメタデータ候補を、解析器で実際に属性を受け取ったブロックに対応付けます。</summary>
internal static class ElementMetadata
{
    internal sealed record Node(int Line, string Context, int? Marker, int Lines = 0, int Parent = -1, int? Citation = null);
    internal sealed record Range(int Start, int Body, int End, string Context, int? Citation = null)
    {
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
    internal sealed record Probe(string Source, string Key, int[] Map, int[] Starts);

    internal static Probe Prepare(string source)
    {
        var lines = Lines(source);
        var key = "ab-owner-" + Guid.NewGuid().ToString("N");
        var text = new List<string>();
        var map = new List<int>();
        var starts = new List<int>();
        bool following = false;
        for (int i = 0; i < lines.Length; i++)
        {
            var s = lines[i];
            bool candidate = IsMetadataLine(s);
            if (candidate && !following)
            {
                starts.Add(i);
                text.Add($"[{key}={i}]");
                map.Add(-1);
            }
            // Never include a document-level setting, even if it precedes a local attribute.
            following = candidate || following && s.Length == 0;
            text.Add(s);
            map.Add(i);
        }
        return new(string.Join('\n', text), key, [.. map], [.. starts]);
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
            // The synthetic attribute preceding the first line must reach precisely this
            // original context and body. A setting, comment or conditional is a boundary.
            if (lines[start..body].Any(s => !(s.Trim().Length == 0 ||
                IsMetadataLine(s)))) continue;
            var end = body + 1;
            var opener = lines[body];
            if (opener.Length >= 4 && (opener.All(c => c == opener[0]) && "-._=*+/".Contains(opener[0]) ||
                "|!,:".Contains(opener[0]) && opener.AsSpan(1).IndexOfAnyExcept('=') < 0) || opener == "--")
            {
                int close = Array.IndexOf(lines, opener, body + 1);
                if (close < 0) continue;
                end = close + 1;
            }
            else if (n.Context == "paragraph") end = Math.Min(lines.Length, body + Math.Max(1, match[0].node.Lines));
            else if (n.Context is "ulist" or "olist" or "dlist")
                end = Math.Min(lines.Length, ends[match[0].index]);
            owners.TryAdd(body, new(start, body, end, n.Context, match[0].node.Citation));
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

    private static bool IsMetadataLine(string s) =>
        s.StartsWith('[') && s.EndsWith(']') ||
        s.Length > 1 && s[0] == '.' && s[1] != '.' && !char.IsWhiteSpace(s[1]);

    private static Node[] NormalizeQuotes(Node[] nodes, string[] lines) => nodes.Select(n =>
        n is { Context: "listing", Line: < 0, Citation: int at } &&
        at > 0 && at + 1 < lines.Length && lines[at - 1] == "----" &&
        lines[at].StartsWith("include::", StringComparison.Ordinal) && lines[at + 1] == "----"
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
