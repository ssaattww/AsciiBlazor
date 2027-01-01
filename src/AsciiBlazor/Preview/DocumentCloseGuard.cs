namespace AsciiBlazor.Preview;

/// <summary>編集中の文書を保持するウィンドウ終了確認の状態です。</summary>
public sealed class DocumentCloseGuard
{
    internal Func<Func<Task<bool>>, Task<bool>>? CheckVisualClose { get; set; }
    internal Action<bool>? DirtyChanged { get; init; }
    private bool isDirty;
    internal bool IsDirty
    {
        get => isDirty;
        set
        {
            if (isDirty == value) return;
            isDirty = value;
            DirtyChanged?.Invoke(value);
        }
    }
    internal bool IsBusy { get; set; }
}
