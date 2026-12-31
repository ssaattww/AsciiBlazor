using System.Text.Json;
using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record ListHistoryStep(string Before, string After, ListFocus BeforeFocus, ListFocus AfterFocus, string BeforeFrameSource, JsonElement BeforeFrame, JsonElement? AfterRedo = null);
    private readonly Stack<ListHistoryStep> listUndo = new(), listRedo = new();
    private ListFocus? pendingListFocus;
    private JsonElement? pendingTextRedo, pendingBeforeFrame;

    [JSInvokable]
    public async Task<bool> EditLiveList(int session, int line, int part, string action, int start, int end, int relativeLine, string blockRaw, JsonElement beforeFrame)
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
                await RemountListAsync(changed.Source, changed.Focus);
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

    [JSInvokable]
    public async Task<bool> RenderLiveListTag(int session, int line, int part, JsonElement previous, JsonElement beforeFrame)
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
                var edits = previous.Deserialize<VisualTextEdit[]>(JsonSerializerOptions.Web);
                if (edits is null) return;
                var before = ElementSyntax.ApplyLive(frameSource, visual, edits);
                if (!await ReadVisualAsync()) return;
                busy = true;
                var after = buffer.Current;
                if (after == before) return;
                var focus = new ListFocus(line, 0, DisplayOnly: true);
                await RemountListAsync(after, focus);
                RememberListStep(new(before, after, focus, focus, frameSource, beforeFrame));
                accepted = true;
            }
            catch (Exception) { notice = "タグの変更を表示できませんでした。入力内容を確認してください。"; }
            finally { busy = false; StateHasChanged(); }
        });
        return accepted;
    }

    [JSInvokable]
    public async Task<bool> LiveListHistory(int session, bool reverse, JsonElement? textRedo, bool branchChanged)
    {
        var accepted = false;
        await InvokeAsync(async () =>
        {
            if (session != visualSession || busy || confirmOpen || !syntaxMode || buffer is null) return;
            // A fresh text edit forks the timeline, even if subsequently undone.
            if (branchChanged) listRedo.Clear();
            var from = reverse ? listRedo : listUndo;
            var to = reverse ? listUndo : listRedo;
            if (!from.TryPeek(out var step) || !await ReadVisualAsync()) return;
            busy = true;
            try
            {
                if (buffer.Current != (reverse ? step.Before : step.After)) return;
                await RemountListAsync(reverse ? step.After : step.BeforeFrameSource, reverse ? step.AfterFocus : step.BeforeFocus);
                pendingTextRedo = reverse ? step.AfterRedo : null;
                pendingBeforeFrame = reverse ? null : step.BeforeFrame;
                if (!reverse) buffer.AcceptVisual(step.Before);
                from.Pop();
                to.Push(step with { AfterRedo = reverse ? null : textRedo });
                accepted = true;
            }
            catch (Exception) { notice = "リストの変更履歴を表示できませんでした。"; }
            finally
            {
                if (!accepted) await ResumeVisualAsync();
                busy = false;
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

    private async Task RemountListAsync(string source, ListFocus focus)
    {
        var rendered = await RenderAsync(path, source, visualEditing: true, syntax: true);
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
