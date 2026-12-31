using System.Collections.Frozen;
using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Plugins.SyntaxHighlighting;

/// <summary>同梱または追加配置したDLLから C# の構文色分けを登録します。</summary>
public sealed class SyntaxHighlightingModule : IQuotePluginModule
{
    /// <inheritdoc/>
    public void Register(IServiceCollection services) => services.AddSingleton<ICodeHighlighter>(new CSharpHighlighting());
}

internal sealed class CSharpHighlighting : ICodeHighlighter
{
    private static readonly FrozenSet<string> Keywords = ("abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while async await dynamic file get init nameof partial record required set var when where with yield").Split(' ').ToFrozenSet(StringComparer.Ordinal);

    public IReadOnlyList<CodeToken>? Highlight(CodeListing listing)
    {
        if (listing.Language is { Length: > 0 } declared)
        {
            if (declared.ToLowerInvariant() is not ("cs" or "c#" or "csharp")) return null;
        }
        else if (Path.GetExtension(listing.SoleQuoteTarget)?.ToLowerInvariant() is not (".cs" or ".csx")) return null;

        var tokens = new List<CodeToken>();
        var s = listing.Text;
        for (var i = 0; i < s.Length;)
        {
            var start = i;
            var c = s[i++];
            char Next() => i < s.Length ? s[i] : '\0';
            CodeTokenKind kind;
            if (c == '/' && Next() == '/')
            {
                while (i < s.Length && s[i] is not ('\n' or '\r')) i++;
                kind = CodeTokenKind.Comment;
            }
            else if (c == '/' && Next() == '*')
            {
                var close = s.IndexOf("*/", i + 1, StringComparison.Ordinal);
                i = close < 0 ? s.Length : close + 2;
                kind = CodeTokenKind.Comment;
            }
            else if (c is '"' or '\'' || c == '@' && Next() == '"')
            {
                var verbatim = c == '@';
                if (verbatim) { c = '"'; i++; }
                if (!verbatim && c == '"' && i + 1 < s.Length && s[i] == '"' && s[i + 1] == '"')
                {
                    while (Next() == '"') i++;
                    var delimiter = s[start..i];
                    var end = s.IndexOf(delimiter, i, StringComparison.Ordinal);
                    i = end < 0 ? s.Length : end + delimiter.Length;
                }
                else while (i < s.Length)
                {
                    if (!verbatim && s[i] is '\n' or '\r') break;
                    var ch = s[i++];
                    if (!verbatim && ch == '\\' && i < s.Length) { i++; continue; }
                    if (ch != c) continue;
                    if (verbatim && Next() == '"') { i++; continue; }
                    break;
                }
                kind = CodeTokenKind.String;
            }
            else if (char.IsLetter(c) || c == '_' || c == '@' && char.IsLetter(Next()))
            {
                while (char.IsLetterOrDigit(Next()) || Next() == '_') i++;
                if (!Keywords.Contains(s[start..i])) continue;
                kind = CodeTokenKind.Keyword;
            }
            else if (char.IsAsciiDigit(c))
            {
                while (char.IsAsciiLetterOrDigit(Next()) || Next() == '_' || Next() == '.' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])) i++;
                kind = CodeTokenKind.Number;
            }
            else if (c == '#' && char.IsLetter(Next())) { while (char.IsLetter(Next())) i++; kind = CodeTokenKind.Directive; }
            else continue;
            tokens.Add(new(start, i - start, kind));
        }
        return tokens;
    }
}
