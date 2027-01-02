using System.Text.Json;
using Microsoft.AspNetCore.Components;
using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record ListHistoryStep(string Before, string After, ListFocus BeforeFocus, ListFocus AfterFocus, string BeforeFrameSource, JsonElement? BeforeFrame, JsonElement? AfterRedo = null, bool IsMetadata = false);
    private readonly Stack<ListHistoryStep> listUndo = new(), listRedo = new();
    private ListFocus? pendingListFocus;
    private JsonElement? pendingTextRedo, pendingBeforeFrame;

    [JSInvokable]
    public async Task<bool> EditLiveList(int session, int line, int part, string action, int start, int end, int relativeLine, string blockRaw, double viewportY, JsonElement beforeFrame)
    {
        var accepted = false;
        await InvokeAsync(async () =>
        {
            if (session != visualSession || busy || confirmOpen || !syntaxMode || buffer is null || visual is null ||
                !visual.Slots.Any(s => s.Line == line && s.Part == part &&
                    (s.ListPrefix is not null || relativeLine >= 0 && s.Kind is ("paragraph" or "heading" or "item")))) return;
            var beforeVisual = visualSource;
            var rebased = line;
            var placed = false;
            if (!await ReadVisualAsync((before, edit, from, to, text) =>
            {
                if(relativeLine >= 0 && edit.Line == line && edit.Operation == "replace")
                {
                    var offset = ElementSyntax.PlacedOffset(edit.Text, text, blockRaw, relativeLine);
                    rebased = ElementSyntax.PhysicalLine(before, from) + ElementSyntax.PhysicalLine(text, offset);
                    placed = true;
                }
                else rebased = ListStructure.RebaseLine(rebased, before, from, to, text);
            })) return;
            busy = true;
            try
            {
                var before = buffer.Current;
                await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
                var slots = await module.InvokeAsync<VisualSlot[]>("listStructureSlots", before.TrimStart('\uFEFF'));
                if (relativeLine >= 0 && (relativeLine != 0 && !placed ||
                    !slots.Any(s => s.Line == rebased && blockRaw == s.ListPrefix + s.Original)))
                    throw new InvalidDataException("追加した項目の位置を確認できません。");
                var changed = ListStructure.Apply(before, slots, rebased, action, start, end);
                var proof = await module.InvokeAsync<VisualSlot[]>("listStructureSlots", changed.Source.TrimStart('\uFEFF'));
                if (!ListStructure.Verify(changed, proof))
                    throw new InvalidDataException("変更すると別の項目の階層が変わります。元の内容を保持しました。");
                await RemountListAsync(changed.Source, changed.Focus with { ViewportY = viewportY });
                RememberListStep(new(before, changed.Source, new(rebased, start), changed.Focus, beforeVisual, beforeFrame));
                accepted = true;
            }
            catch (InvalidDataException ex) { notice = ex.Message; }
            catch (Exception) { notice = "リストの表示を更新できませんでした。"; }
            finally
            {
                if (!accepted) await ResumeVisualAsync();
                busy = false;
                StateHasChanged();
            }
        });
        return accepted;
    }

    private sealed record TagHistoryState(VisualTextEdit[] Edits, ListFocus Focus);

    /// <summary>タグの変更を含む編集履歴を正しい構造で再描画します。</summary>
    [JSInvokable]
    public async Task<bool> RenderLiveListTag(int session, int line, int part, JsonElement timeline, JsonElement beforeFrame, JsonElement restoreFocus)
    {
        var accepted = false;
        await InvokeAsync(async () =>
        {
            if (session != visualSession || busy || confirmOpen || !syntaxMode || buffer is null || visual is null ||
                !visual.Slots.Any(s => s.Line == line && s.Part == part && s.Kind == "list-text" &&
                    (s.ListMarker is not null || s.TermDelimiter is not null))) return;
            var frameSource = visualSource;
            try
            {
                var states = timeline.Deserialize<TagHistoryState[]>(JsonSerializerOptions.Web);
                var focus = restoreFocus.Deserialize<ListFocus>(JsonSerializerOptions.Web);
                if (states is not { Length: > 0 } || focus is null) return;
                busy = true;
                var history = new List<(string Source, ListFocus Focus)>();
                foreach (var state in states)
                {
                    try
                    {
                        var position = state.Focus;
                        var source = await ValidateVisualAsync(state.Edits, (before, _, from, to, text) =>
                            position = position with { Line = ListStructure.RebaseLine(position.Line, before, from, to, text) });
                        if (history.Count == 0 || history[^1].Source != source) history.Add((source, position));
                    }
                    catch (InvalidDataException) when (history.Count > 0) { /* Intermediate incomplete syntax is not a rendered state. */ }
                }
                busy = false;
                if (history.Count == 0 || !await ReadVisualAsync((before, _, from, to, text) =>
                    focus = focus with { Line = ListStructure.RebaseLine(focus.Line, before, from, to, text) })) return;
                busy = true;
                var after = buffer.Current;
                await RemountListAsync(after, focus);
                for (var i = 0; i < history.Count; i++)
                {
                    var next = i + 1 < history.Count ? history[i + 1] : (Source: after, Focus: focus);
                    if (history[i].Source == next.Source) continue;
                    RememberListStep(new(history[i].Source, next.Source, history[i].Focus, next.Focus,
                        i == 0 ? frameSource : history[i].Source, i == 0 ? beforeFrame : null));
                }
                accepted = true;
            }
            catch (Exception) { notice = "タグの変更を表示できませんでした。入力内容を確認してください。"; }
            finally { busy = false; StateHasChanged(); }
        });
        return accepted;
    }

    [JSInvokable]
    public async Task<bool> LiveListHistory(int session, bool reverse, JsonElement? textRedo, bool branchChanged, double? viewportY = null)
    {
        var accepted = false;
        await InvokeAsync(async () =>
        {
            if (session != visualSession || busy || confirmOpen || !syntaxMode || buffer is null) return;
            // A connected replacement frame can send a key before its focus-restoration round trip completes.
            // Queue only the already resolved metadata-history fallback, never local JavaScript history.
            if (visualRemountPending && visualMetadataHistory && session != visualRemountFromSession &&
                !branchChanged && (textRedo is null || textRedo is { ValueKind: JsonValueKind.Array } localRedo && localRedo.GetArrayLength() == 0))
            {
                if ((reverse ? listRedo : listUndo).TryPeek(out var owner) && owner.IsMetadata)
                {
                    QueueVisualCommand(reverse ? VisualCommand.Redo : VisualCommand.Undo);
                    accepted = true;
                }
                return;
            }
            // A fresh text edit forks the timeline, even if subsequently undone.
            if (branchChanged) listRedo.Clear();
            var from = reverse ? listRedo : listUndo;
            var to = reverse ? listUndo : listRedo;
            if (!from.TryPeek(out var step)) return;
            try
            {
                await BeginVisualRemountAsync(keyboardHandoff: true, metadataHistory: step.IsMetadata &&
                    (reverse ? step.AfterRedo is null || step.AfterRedo is { ValueKind: JsonValueKind.Array } local && local.GetArrayLength() == 0 : step.BeforeFrame is null));
                if (!await ReadVisualAsync()) return;
                busy = true;
                if (buffer.Current != (reverse ? step.Before : step.After)) return;
                var focus = reverse ? step.AfterFocus : step.BeforeFocus;
                var restoredRedo = reverse ? step.AfterRedo : null;
                var restoredBeforeFrame = reverse ? null : step.BeforeFrame;
                await RemountListAsync(reverse ? step.After : step.BeforeFrameSource,
                    step.IsMetadata ? focus : focus with { ViewportY = viewportY },
                    recoveringHistory: restoredRedo.HasValue || restoredBeforeFrame.HasValue);
                pendingTextRedo = restoredRedo;
                pendingBeforeFrame = restoredBeforeFrame;
                if (!reverse) buffer.AcceptVisual(step.Before);
                from.Pop();
                to.Push(step with { AfterRedo = reverse ? null : textRedo });
                accepted = true;
            }
            catch (Exception) { notice = "リストの変更履歴を表示できませんでした。"; }
            finally
            {
                busy = false;
                if (!accepted)
                {
                    EndVisualRemount();
                    await ResumeVisualAsync();
                    if (controller is not null)
                        await controller.InvokeVoidAsync("returnKeyboard", visualKeyboardTarget);
                    await CompleteVisualCommandsAsync();
                }
                StateHasChanged();
            }
        });
        return accepted;
    }

    private void RememberListStep(ListHistoryStep step)
    {
        if (listUndo.Count >= 160)
        {
            var recent = listUndo.Take(159).Reverse().ToArray();
            listUndo.Clear();
            foreach (var prior in recent) listUndo.Push(prior);
        }
        listUndo.Push(step);
        listRedo.Clear();
    }

    private async Task RemountListAsync(string source, ListFocus focus, Action<VisualDocument>? verify = null, bool recoveringHistory = false)
    {
        var rendered = await RenderAsync(path, source, visualEditing: true, syntax: true, recoveringHistory: recoveringHistory);
        verify?.Invoke(rendered.Visual!);
        await LeaveVisualAsync(preserveListHistory: true);
        buffer!.AcceptVisual(source);
        (preview, quoteCount, requiresExportWarning) = (rendered.Html, rendered.Count, rendered.RequiresWarning);
        StartLive(rendered.Visual!, source);
        pendingListFocus = focus;
        editing = false;
        ResetPanel();
        CloseGuard.IsDirty = Dirty;
        notice = null;
    }
}
