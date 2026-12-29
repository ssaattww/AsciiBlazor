namespace AsciiBlazor.Preview;

/// <summary>編集中の文書を保持するウィンドウ終了確認の状態です。</summary>
public sealed class DocumentCloseGuard
{
    internal bool IsDirty { get; set; }
    internal bool IsBusy { get; set; }
}
