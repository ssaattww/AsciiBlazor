namespace AsciiBlazor.Preview;

/// <summary>ローカル原文のメタデータ候補を、解析器で実際に属性を受け取ったブロックに対応付けます。</summary>
internal static class ElementMetadata
{
    internal sealed record Node(int Line, string Context, int? Marker, int Lines = 0);
    internal sealed record Range(int Start, int Body, int End, string Context)
    {
        // The same HTML cell can mean either a table value or an admonition label.
        // Preserve child controls only for the parsed block that owns them.
        public string? ChildControls => Context switch
        {
            "table" => "td,th",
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
            bool candidate = s.StartsWith('[') && s.EndsWith(']') ||
                s.Length > 1 && s[0] == '.' && s[1] != '.' && !char.IsWhiteSpace(s[1]);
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
        foreach (var n in marked)
        {
            if (n.Marker is not int start || !starts.Contains(start) || n.Line < 0 || n.Line >= probe.Map.Length) continue;
            var body = probe.Map[n.Line];
            if (body <= start || body >= lines.Length) continue;
            var match = parsed.Where(p => p.Line == body && p.Context == n.Context).ToArray();
            if (match.Length != 1) continue;
            // The synthetic attribute preceding the first line must reach precisely this
            // original context and body. A setting, comment or conditional is a boundary.
            if (lines[start..body].Any(s => !(s.Trim().Length == 0 ||
                s.StartsWith('[') && s.EndsWith(']') || s.Length > 1 && s[0]=='.' && s[1]!='.' && !char.IsWhiteSpace(s[1])))) continue;
            var end = body + 1;
            var opener = lines[body];
            if (opener.Length >= 4 && (opener.All(c => c == opener[0]) && "-._=*+/".Contains(opener[0]) ||
                "|!,:".Contains(opener[0]) && opener.AsSpan(1).IndexOfAnyExcept('=') < 0) || opener == "--")
            {
                int close = Array.IndexOf(lines, opener, body + 1);
                if (close < 0) continue;
                end = close + 1;
            }
            else if (n.Context == "paragraph") end = Math.Min(lines.Length, body + Math.Max(1, match[0].Lines));
            owners.TryAdd(body, new(start, body, end, n.Context));
        }
        return owners;
    }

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
