using System.Text.Json;
using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record TableMenu(int Row, int Column, int EndRow, int EndColumn, int X, int Y, FormattedTable.Choice RowChoice,
        FormattedTable.Choice ColumnChoice, FormattedTable.Choice SpanChoice, FormattedTable.Choice HorizontalChoice, FormattedTable.Choice VerticalChoice, bool Split, TaskCompletionSource<string> Answer);
    private TableMenu? tableMenu;
    private int menuGeneration;

    private void CloseTableMenu(string answer = "cancel")
    {
        menuGeneration++;
        var previous = tableMenu;
        tableMenu = null;
        previous?.Answer.TrySetResult(answer);
    }

    /// <summary>表示中のセルに対応する原文の表操作候補を確認し、利用者が選んだ操作を返します。</summary>
    [JSInvokable]
    public async Task<object?> SelectTableOperation(int session, string raw, JsonElement signature, int row, int column,
        int x, int y, JsonElement context, string? tableCaption, string expectedCaption, int endRow, int endColumn, bool spanCell)
    {
        if (session != visualSession || !syntaxMode || visual is null || busy || raw.Length > 1_048_576 || row < 0 || column < 0) return null;
        CloseTableMenu();
        var revision = menuGeneration;
        var view = signature.Deserialize<FormattedTable.RowView[]>(JsonSerializerOptions.Web);
        if (view is null || row >= view.Length) return null;
        await using var js = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
        async Task<FormattedTable.Choice> Check(bool byColumn)
        {
            var choice = FormattedTable.Delete(raw, view, byColumn, byColumn ? column : row);
            if (choice.Candidate is { } c && !await js.InvokeAsync<bool>("verifyRenderedTable", c.Edit.Raw, c.Expected, context, tableCaption, expectedCaption))
                return new("削除すると他のセルの表示が変わるため、表の原文から編集してください。");
            return choice;
        }
        bool range = row != endRow || column != endColumn;
        var rowChoice = range ? new FormattedTable.Choice("") : await Check(false);
        var colChoice = range ? new FormattedTable.Choice("") : await Check(true);
        if (revision != menuGeneration || session != visualSession) return null;
        async Task<FormattedTable.Choice> Span(FormattedTable.SpanOperation operation)
        {
            var choice = FormattedTable.ChangeSpan(raw, view, row, column, endRow, endColumn, operation);
            if (choice.Candidate is { } c && !await js.InvokeAsync<bool>("verifyRenderedTable", c.Edit.Raw, c.Expected, context, tableCaption, expectedCaption))
                return new("操作後のセルと原文の対応を確認できないため、表の原文から編集してください。");
            return choice;
        }
        var empty = new FormattedTable.Choice("");
        var span = range || spanCell ? await Span(spanCell ? FormattedTable.SpanOperation.Unmerge : FormattedTable.SpanOperation.Merge) : empty;
        var horizontal = !range && !spanCell ? await Span(FormattedTable.SpanOperation.SplitLeftRight) : empty;
        var vertical = !range && !spanCell ? await Span(FormattedTable.SpanOperation.SplitTopBottom) : empty;
        if (revision != menuGeneration || session != visualSession) return null;
        var menu = tableMenu = new(row, column, endRow, endColumn, x, y, rowChoice, colChoice, span, horizontal, vertical, spanCell, new(TaskCreationOptions.RunContinuationsAsynchronously));
        await InvokeAsync(StateHasChanged);
        var action = await menu.Answer.Task;
        if (session != visualSession || action == "cancel") return null;
        var candidate = (action switch { "row" => rowChoice, "column" => colChoice, "merge" or "split" => span, "split-horizontal" => horizontal, "split-vertical" => vertical, _ => null })?.Candidate;
        return action == "source" ? new { action } : candidate is null ? null : new { action, candidate.Edit, candidate.Expected };
    }

    /// <summary>メニューを開く前に選択が移動した場合、古い結果を取り消します。</summary>
    [JSInvokable]
    public void DismissTableOperation(int session) { if (session == visualSession) { CloseTableMenu(); StateHasChanged(); } }
}
