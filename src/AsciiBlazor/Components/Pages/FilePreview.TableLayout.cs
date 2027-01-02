using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record LayoutRequest(TemplateTableLayout Table, TaskCompletionSource<string?> Answer);
    private LayoutRequest? tableLayout;

    private void CloseLayout(string? raw)
    {
        var pending = tableLayout;
        tableLayout = null;
        pending?.Answer.TrySetResult(raw);
    }

    /// <summary>既存のテンプレート表の設定を開き、確定時だけ更新後の原文を返します。</summary>
    [JSInvokable]
    public async Task<object?> EditTemplateTable(int session, string raw)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy || TemplateTableLayout.Parse(raw) is not { } table) return null;
        CloseLayout(null);
        var pending = tableLayout = new(table, new(TaskCreationOptions.RunContinuationsAsynchronously));
        await InvokeAsync(StateHasChanged);
        var source = await pending.Answer.Task;
        return new { raw = session == visualSession ? source : null };
    }
}
