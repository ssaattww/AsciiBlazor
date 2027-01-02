using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record ImageAnswer(string Raw, bool RestoreFocus, bool? History);
    private sealed class ImageEdit(string raw, int index, int caret, string label, int x, int y, int width, bool field)
    {
        internal string Raw { get; set; } = raw;
        internal string Original { get; } = raw;
        internal int Index { get; } = index;
        internal int Caret { get; } = caret;
        internal string Label { get; } = label;
        internal int X { get; } = x;
        internal int Y { get; } = y;
        internal int Width { get; } = width;
        internal bool Field { get; } = field;
        internal TaskCompletionSource<ImageAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private ImageEdit? imageEdit;
    private void FinishImage(ImageEdit? edit, bool cancel, bool? history=null, bool restoreFocus=false)
    {
        if (edit is null || imageEdit != edit) return;
        imageEdit = null;
        edit.Answer.TrySetResult(new(cancel ? edit.Original : edit.Raw, cancel || restoreFocus, history));
    }

    /// <summary>選択した画像の原文と設定を同じフォームで編集し、閉じた時点の原文を返します。</summary>
    [JSInvokable]
    public async Task<object?> EditImageSource(int session, string raw, int index, int caret, string label, int x, int y, int width, bool field)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy || ImageMacro.Find(raw,index) is null) return null;
        FinishImage(imageEdit, false);
        var edit = imageEdit = new(raw,index,caret,label,x,y,width,field);
        await InvokeAsync(StateHasChanged);
        var answer = await edit.Answer.Task;
        return session == visualSession ? answer : null;
    }
}
