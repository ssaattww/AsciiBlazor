using System.Text;
using System.Text.Encodings.Web;

namespace AsciiBlazor.Preview;

/// <summary>プラグインの範囲だけを検証し、元の文字から表示専用のHTMLを組み立てます。</summary>
internal static class CodeColoring
{
    internal static string? Paint(CodeListing listing, IReadOnlyList<ICodeHighlighter> highlighters)
    {
        if (listing.Text.Length > 1_048_576) return null;
        foreach (var highlighter in highlighters)
        {
            try
            {
                if (highlighter.Highlight(listing) is not { } tokens) continue;
                var html = new StringBuilder();
                var offset = 0;
                foreach (var token in tokens)
                {
                    if (token.Start < offset || token.Length < 1 || token.Start > listing.Text.Length - token.Length ||
                        !Enum.IsDefined(token.Kind) || MiddleOfPair(token.Start) || MiddleOfPair(token.Start + token.Length)) return null;
                    Append(offset, token.Start);
                    html.Append("<span class=\"tok-").Append(token.Kind.ToString().ToLowerInvariant()).Append("\">");
                    Append(token.Start, token.Start + token.Length);
                    html.Append("</span>");
                    offset = token.Start + token.Length;
                }
                Append(offset, listing.Text.Length);
                return html.ToString();

                bool MiddleOfPair(int n) => n > 0 && n < listing.Text.Length && char.IsSurrogatePair(listing.Text, n - 1);
                void Append(int from, int to) => html.Append(HtmlEncoder.Default.Encode(listing.Text[from..to]));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { /* One faulty plugin leaves literal code available. */ }
        }
        return null;
    }
}
