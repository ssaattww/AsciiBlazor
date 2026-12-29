namespace AsciiBlazor.Preview;

/// <summary>AsciiDoc の include に保存する引用先と抽出範囲。</summary>
public sealed record QuoteRequest(string Target, string Selector, string Value);

/// <summary>引用元の内容と、保存前に共有範囲の確認を必要とするかを表します。</summary>
public sealed record QuoteContent(byte[] Bytes, bool RequiresExportWarning);

/// <summary>登録した外部の引用元から、指定サイズ以内のファイルを取得します。</summary>
public interface IQuoteSource
{
    bool Handles(Uri target);
    Task<byte[]> ReadPinnedAsync(string target, int limit);

    /// <summary>公開取得を保証できる場合に限り、HTML 保存前の注意を省略できます。</summary>
    async Task<QuoteContent> ReadForPreviewAsync(string target, int limit) =>
        new(await ReadPinnedAsync(target, limit), RequiresExportWarning: true);
}

/// <summary>ひとつの引用機能が提供する取得処理と Blazor コンポーネント。設定画面は任意です。</summary>
public sealed record QuotePlugin(IQuoteSource Source, Type Composer, Type? Settings = null);

/// <summary>入力変更時に下書きを破棄し、確定した引用を本体のプレビューに渡します。</summary>
public sealed record QuoteComposerContext(bool Busy, Func<Task> Changed, Func<Func<Task<QuoteRequest>>, Task> Preview);

// Only controlled messages from a built-in source may cross the reader boundary.
// Keep InvalidDataException for the existing URL and picker callers.
internal sealed class QuoteReadDiagnostic(string safeMessage) : Exception(safeMessage)
{
    internal static InvalidDataException Create(string safeMessage) => new(safeMessage, new QuoteReadDiagnostic(safeMessage));
}
