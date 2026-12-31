using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using AsciiBlazor.Preview;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace AsciiBlazor.Plugins.SyntaxHighlighting;

/// <summary>同梱または追加配置したDLLから TextMateSharp の構文色分けを登録します。</summary>
public sealed class SyntaxHighlightingModule : IQuotePluginModule
{
    /// <inheritdoc/>
    public void Register(IServiceCollection services) => services.AddSingleton<ICodeHighlighter>(new TextMateHighlighting());
}

internal sealed class TextMateHighlighting : ICodeHighlighter
{
    private readonly RegistryOptions options = new(ThemeName.LightPlus);
    private Registry? registry;

    public IReadOnlyList<CodeToken>? Highlight(CodeListing listing)
    {
        lock (options)
        {
            string? scope;
            if (!string.IsNullOrWhiteSpace(listing.Language))
            {
                var name = listing.Language;
                if(name is "text" or "plain" or "plaintext") return null;
                var language = options.GetAvailableLanguages().FirstOrDefault(l =>
                    l.Id.Equals(name,StringComparison.OrdinalIgnoreCase) ||
                    l.Aliases?.Contains(name,StringComparer.OrdinalIgnoreCase)==true);
                scope = options.GetScopeByLanguageId(language?.Id ?? name.ToLowerInvariant()) ??
                    options.GetScopeByExtension("."+name);
            }
            else scope = listing.QuoteExtension is { } extension ? options.GetScopeByExtension(extension) : null;
            if (scope is null) return null;
            var grammar = (registry ??= new Registry(options)).LoadGrammar(scope);
            if (grammar is null) return null;

            var tokens = new List<CodeToken>();
            IStateStack? state = null;
            var watch = Stopwatch.StartNew();
            // A cold grammar lazily compiles regex rules while scanning its first lines.
            // Give the listing one overall budget; a timed-out partial state must not color subsequent lines.
            var budget=TimeSpan.FromSeconds(5);
            for (var at=0;at<listing.Text.Length;)
            {
                var remaining=budget-watch.Elapsed;
                if(remaining<=TimeSpan.Zero) return null;
                int next=listing.Text.AsSpan(at).IndexOfAny('\r','\n');
                int length=next<0?listing.Text.Length-at:next;
                var result=grammar.TokenizeLine(listing.Text.AsMemory(at,length),state,remaining);
                if(watch.Elapsed>=budget)return null;
                state=result.RuleStack;
                foreach(var token in result.Tokens)
                {
                    var start=at+Math.Clamp(token.StartIndex,0,length);
                    var end=at+Math.Clamp(token.EndIndex,0,length);
                    if(end<=start || Classify(token.Scopes) is not { } kind) continue;
                    if(tokens.Count>0 && tokens[^1].Kind==kind && tokens[^1].Start+tokens[^1].Length==start)
                        tokens[^1]=tokens[^1] with { Length=end-tokens[^1].Start };
                    else tokens.Add(new(start,end-start,kind));
                }
                at+=length;
                if(at<listing.Text.Length && listing.Text[at]=='\r') at++;
                if(at<listing.Text.Length && listing.Text[at]=='\n') at++;
            }
            return tokens;
        }
    }

    // Translate TextMate scopes to the application's display categories; grammar
    // matching, language definitions and multiline state remain in the library.
    private static CodeTokenKind? Classify(List<string> scopes)
    {
        foreach(var scope in scopes.AsEnumerable().Reverse())
        {
            if(scope.StartsWith("comment.",StringComparison.Ordinal))return CodeTokenKind.Comment;
            if(scope.StartsWith("string.",StringComparison.Ordinal))return CodeTokenKind.String;
            if(scope.StartsWith("constant.numeric.",StringComparison.Ordinal))return CodeTokenKind.Number;
            if(scope.StartsWith("keyword.",StringComparison.Ordinal)||scope.StartsWith("storage.",StringComparison.Ordinal))
                return scope.Contains(".directive.",StringComparison.Ordinal)?CodeTokenKind.Directive:CodeTokenKind.Keyword;
        }
        return null;
    }
}
