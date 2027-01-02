using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record StyleMenu(string Raw, string Marker, string Opening, string Closing, int X, int Y)
    {
        internal TaskCompletionSource<object?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private StyleMenu? styleMenu;
    private void EndStyleMenu(StyleMenu? menu, string? target = null, bool restore = false, bool? history = null)
    {
        if (menu is null || styleMenu != menu) return;
        styleMenu = null;
        var change = target is null ? null : InlineDecoration.Change(menu.Raw,menu.Marker,menu.Opening,menu.Closing,target);
        menu.Answer.TrySetResult(new { change, restoreFocus = restore, history });
    }

    /// <summary>原文欄で文字装飾を選び、選択した部分の置換結果を返します。</summary>
    [JSInvokable]
    public async Task<object?> ChooseInlineStyle(int session, string raw, string marker, string opening, string closing, int x, int y)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy) return null;
        EndStyleMenu(styleMenu);
        var menu = styleMenu = new(raw,marker,opening,closing,x,y);
        await InvokeAsync(StateHasChanged);
        var result = await menu.Answer.Task;
        return session == visualSession ? result : null;
    }
}
