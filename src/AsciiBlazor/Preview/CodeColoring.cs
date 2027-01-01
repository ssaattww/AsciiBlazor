using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;

namespace AsciiBlazor.Preview;

/// <summary>引用元の取得結果のうち、色付けの判断に使う情報です。</summary>
public sealed record QuoteColorHint(bool Succeeded, string? Extension);

/// <summary>変換器のコード本文、属性と表示ノードに属する引用の位置を表します。</summary>
public sealed record CodeRenderInput(string Text, string? Language, string? Highlight, string? Start,
    int[]? QuoteIndices = null, int? SoleQuoteIndex = null)
{
    internal string? Paint(IReadOnlyList<ICodeHighlighter> highlighters, QuoteColorHint?[]? hints = null)
    {
        var indices = QuoteIndices ?? [];
        QuoteColorHint? Hint(int index) => hints is not null && index >= 0 && index < hints.Length ? hints[index] : null;
        // A missing, failed or inconsistent result must never reach a lexical plugin.
        // Authored line markers, even on a failed quotation, remain available.
        var failed = indices.Length > 64 || indices.Distinct().Count() != indices.Length ||
            SoleQuoteIndex is int sole && (indices.Length != 1 || indices[0] != sole) ||
            indices.Any(index => index is < 0 or >= 64 || Hint(index)?.Succeeded != true);
        var extension = !failed && SoleQuoteIndex is int only ? Hint(only)?.Extension : null;
        return CodeColoring.Paint(new(Text, Language, string.IsNullOrEmpty(extension) ? null : extension, Highlight, Start),
            failed ? [] : highlighters);
    }
}

/// <summary>プラグインの範囲を検証し、表示するコードだけから色と行マーカーのHTMLを組み立てます。</summary>
internal static class CodeColoring
{

    internal static string? Paint(CodeListing listing, IReadOnlyList<ICodeHighlighter> highlighters)
    {
        var text = listing.Text;
        if (text.Length > 1_048_576) return null;
        IReadOnlyList<CodeToken>? tokens = null;
        foreach (var highlighter in highlighters)
        {
            try
            {
                var candidate = highlighter.Highlight(listing);
                if (candidate is null) continue;
                int after = 0;
                if (candidate.Any(t => !Valid(t))) continue;
                tokens = candidate;
                break;
                bool Valid(CodeToken t)
                {
                    if (t.Start < after || t.Length < 1 || t.Start > text.Length - t.Length || !Enum.IsDefined(t.Kind) ||
                        MiddleOfPair(t.Start) || MiddleOfPair(t.Start + t.Length)) return false;
                    after = t.Start + t.Length;
                    return true;
                }
                bool MiddleOfPair(int n) => n > 0 && n < text.Length && char.IsSurrogatePair(text, n - 1);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { /* Other plugins and plain code remain available. */ }
        }
        var ranges = MarkedRanges(listing.Highlight);
        if (tokens is null && ranges.Count == 0) return null;
        var handled = tokens is not null;
        tokens ??= [];
        var html = new StringBuilder();
        var first = Number(listing.Start, out var n) ? n : 1;
        var tokenIndex = 0;
        var rangeIndex = 0;
        var markedAny = false;
        int at = 0;
        for (long line = first;; line++)
        {
            while (rangeIndex < ranges.Count && ranges[rangeIndex].Last < line) rangeIndex++;
            bool mark = rangeIndex < ranges.Count && ranges[rangeIndex].First <= line;
            markedAny |= mark;
            if (mark) html.Append("<span class=\"code-mark\">");
            int next = text.AsSpan(at).IndexOfAny('\r', '\n');
            var end = next < 0 ? text.Length : at + next;
            while (at < end)
            {
                while (tokenIndex < tokens.Count && tokens[tokenIndex].Start + tokens[tokenIndex].Length <= at) tokenIndex++;
                if (tokenIndex >= tokens.Count || tokens[tokenIndex].Start >= end) { AppendTo(end); break; }
                var token = tokens[tokenIndex];
                if (at < token.Start) AppendTo(token.Start);
                html.Append("<span class=\"tok-").Append(token.Kind.ToString().ToLowerInvariant()).Append("\">");
                AppendTo(Math.Min(end, token.Start + token.Length));
                html.Append("</span>");
            }
            if (mark) html.Append("</span>");
            if (at == text.Length) break;
            if (text[at] == '\r') AppendTo(at + 1);
            if (at < text.Length && text[at] == '\n') AppendTo(at + 1);
        }
        return handled || markedAny ? html.ToString() : null;

        void AppendTo(int end)
        {
            html.Append(HtmlEncoder.Default.Encode(text[at..end]));
            at = end;
        }
    }

    private static bool Number(string? value, out int n) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n > 0;

    private static List<(int First, int Last)> MarkedRanges(string? raw)
    {
        var ranges = new List<(int First, int Last)>();
        if (raw is null || raw.Length > 8192) return ranges;
        foreach (var value in raw.Split([',',';'], StringSplitOptions.TrimEntries))
        {
            var delimiter = value.IndexOf("..", StringComparison.Ordinal);
            if (!Number(delimiter < 0 ? value : value[..delimiter], out var first)) continue;
            var last = first;
            if (delimiter >= 0 && (!Number(value[(delimiter + 2)..], out last) || last < first)) continue;
            ranges.Add((first,last));
        }
        ranges.Sort();
        return ranges;
    }
}
