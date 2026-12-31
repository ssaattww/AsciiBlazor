namespace AsciiBlazor.Preview;

/// <summary>固定済みのコード引用または文書内のコード本体。明示言語には文書既定も含みます。</summary>
public sealed record CodeListing(string Text, string? Language, string? SoleQuoteTarget, string? Highlight = null, string? Start = null);

/// <summary>UTF-16で計った装飾対象。テキストの差し替えやマークアップを含みません。</summary>
public readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);

/// <summary>配色をホストと共有する表示分類。</summary>
public enum CodeTokenKind { Keyword, String, Comment, Number, Directive }

/// <summary>言語と引用元に応じてコード本体の色分け範囲を返す独立したプラグイン契約。</summary>
public interface ICodeHighlighter
{
    /// <summary>対応する場合は開始位置順の重複しない範囲、未対応の場合は null を返します。</summary>
    IReadOnlyList<CodeToken>? Highlight(CodeListing listing);
}
