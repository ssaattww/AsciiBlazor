using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record LayoutAnswer(string? Raw, bool RestoreFocus);
    private sealed record LayoutRequest(TemplateTableLayout Table, int? X, int? Y, TaskCompletionSource<LayoutAnswer> Answer);
    private LayoutRequest? tableLayout;

    private void CloseLayout(string? raw) => FinishLayout(new(raw, true));
    private void LeaveLayout() => FinishLayout(new(null, false));

    private void FinishLayout(LayoutAnswer result)
    {
        var pending = tableLayout;
        tableLayout = null;
        pending?.Answer.TrySetResult(result);
    }

    /// <summary>新規挿入または既存の表設定を開き、確定した表の原文を返します。</summary>
    [JSInvokable]
    public async Task<object?> EditTemplateTable(int session, string? raw, int? x, int? y)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy) return null;
        var table = raw is null && x.HasValue && y.HasValue ? TemplateTableLayout.Empty : raw is not null ? TemplateTableLayout.Parse(raw) : null;
        if (table is null) return null;
        CloseLayout(null);
        var pending = tableLayout = new(table, x, y, new(TaskCreationOptions.RunContinuationsAsynchronously));
        await InvokeAsync(StateHasChanged);
        var answer = await pending.Answer.Task;
        return new { raw = session == visualSession ? answer.Raw : null, restoreFocus = answer.RestoreFocus };
    }
}
