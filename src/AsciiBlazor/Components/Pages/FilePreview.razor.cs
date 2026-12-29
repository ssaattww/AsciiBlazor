using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview : IAsyncDisposable
{
    private VisualDocument? visual;
    private string visualSource = "";
    private bool visualDirty;
    private ElementReference visualFrame;
    private int visualSession;
    private IJSObjectReference? controller;
    private DotNetObjectReference<FilePreview>? receiver;

    private async Task EnterVisualAsync()
    {
        CloseMenu();
        if (busy || buffer is null || visual is not null) return;
        busy = true;
        try
        {
            var result = await RenderAsync(path, buffer.Current, visualEditing: true);
            visual = result.Visual!;
            visualSource = buffer.Current;
            visualSession++;
            visualDirty = editing = false;
            ResetPanel();
            notice = visual.Slots.Length == 0 ? "この文書はソース表示で編集できます。" :
                "見出し・段落をクリックして入力できます。Esc でその行を元に戻せます。";
        }
        catch (Exception) { notice = "直接編集の表示を準備できませんでした。"; }
        finally { busy = false; }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (visual is not { } current || controller is not null) return;
        var session = visualSession;
        await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/visual-document.js");
        if (visual != current || session != visualSession || controller is not null) return;
        receiver ??= DotNetObjectReference.Create(this);
        controller = await module.InvokeAsync<IJSObjectReference>("mountVisual", visualFrame, current.Html, receiver, session);
    }

    [JSInvokable]
    public Task VisualDirty(int session, bool changed) => InvokeAsync(() =>
    {
        if (session != visualSession || visual is null) return;
        visualDirty = changed;
        CloseGuard.IsDirty = Dirty;
        StateHasChanged();
    });

    private async Task<bool> ReadVisualAsync()
    {
        if (visual is null) return true;
        if (busy || buffer is null) return false;
        busy = true;
        try
        {
            if (controller is null) throw new InvalidOperationException();
            var edits = await controller.InvokeAsync<VisualTextEdit[]>("read");
            var next = VisualTextEdits.Apply(visualSource, visual.Slots, edits);
            if (edits.Length > 0)
            {
                await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
                if (!await module.InvokeAsync<bool>("verifyVisual", next.TrimStart('\uFEFF'), edits, visual.Slots))
                    throw new InvalidDataException("この入力は AsciiDoc の記法として解釈されます。文章に直すか、Esc で戻してソース表示で編集してください。");
            }
            buffer.AcceptVisual(next);
            CloseGuard.IsDirty = buffer.IsDirty;
            return true;
        }
        catch (InvalidDataException ex) { notice = ex.Message; }
        catch (Exception) { notice = "直接編集中の内容を取得できませんでした。編集画面を保持しています。"; }
        finally { busy = false; }
        return false;
    }

    private async Task LeaveVisualAsync()
    {
        visual = null;
        visualSession++;
        visualDirty = false;
        if (controller is not null)
        {
            var previous = controller;
            controller = null;
            await previous.InvokeVoidAsync("close");
            await previous.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { await LeaveVisualAsync(); }
        catch (JSDisconnectedException) { }
        finally { receiver?.Dispose(); }
    }
}
