using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record StyleMenu(int Id, string Raw, string Marker, string Opening, string Closing, int X, int Y)
    {
        internal TaskCompletionSource<object?> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private StyleMenu? styleMenu;
    private (int Session, int Id) latestStyleRequest;
    private void EndStyleMenu(StyleMenu? menu, string? target = null, bool restore = false, bool? history = null)
    {
        if (menu is null || styleMenu != menu) return;
        styleMenu = null;
        var change = target is null ? null : InlineDecoration.Change(menu.Raw,menu.Marker,menu.Opening,menu.Closing,target);
        menu.Answer.TrySetResult(new { change, restoreFocus = restore, history });
    }

    /// <summary>原文欄で文字装飾を選び、選択した部分の置換結果を返します。</summary>
    [JSInvokable]
    public async Task<object?> ChooseInlineStyle(int session, int id, string raw, string marker, string opening, string closing, int x, int y)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy ||
            latestStyleRequest.Session == session && id <= latestStyleRequest.Id) return null;
        latestStyleRequest = (session,id);
        EndStyleMenu(styleMenu);
        var menu = styleMenu = new(id,raw,marker,opening,closing,x,y);
        await InvokeAsync(StateHasChanged);
        var result = await menu.Answer.Task;
        return session == visualSession ? result : null;
    }
    /// <summary>先に別の編集対象へ移った場合、そのセッションの選択要求だけを取り消します。</summary>
    [JSInvokable]
    public Task CancelInlineStyle(int session, int id)
    {
        if (session != visualSession) return Task.CompletedTask;
        if (latestStyleRequest.Session != session || id > latestStyleRequest.Id) latestStyleRequest = (session,id);
        if (styleMenu?.Id != id) return Task.CompletedTask;
        EndStyleMenu(styleMenu);
        return InvokeAsync(StateHasChanged);
    }
}
