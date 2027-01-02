using System.Text.Json;
using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    /// <summary>表示上の文字と解析器の原文行からキャレットを復元するための情報です。</summary>
    public sealed record BlockHit(int Line, string Text, int Column, int Count, string Scope, int GeneratedPrefix = 0, BlockLinkSpan[]? Links = null);

    private sealed record SourceChange(string Before, int Start, int End, string Replacement);
    private sealed record MetadataClick(int? OwnerLine, int Line, int Part, int? Offset, int? Row, int? Column, int ViewportHeight, BlockHit? Hit = null);
    private sealed class MetadataEdit(string source, ElementMetadata.Range range, int frameLine, int viewportHeight,
        int token, IReadOnlyDictionary<int, ElementMetadata.Range> owners, IReadOnlyList<SourceChange> changes)
    {
        internal string Source { get; } = source;
        internal ElementMetadata.Range Range { get; } = range;
        internal int FrameLine { get; } = frameLine;
        internal JsonElement? PriorFrame { get; init; }
        internal int? EntryPart { get; init; }
        internal int? InitialOffset { get; init; }
        internal int ViewportHeight { get; } = viewportHeight;
        internal int Token { get; } = token;
        internal string Original { get; } = ElementMetadata.Read(source, range);
        internal string Draft { get; set; } = ElementMetadata.Read(source, range);
        internal bool HasChanges => Draft != Original;
        internal int Height => Math.Min(Math.Clamp(Draft.Count(c => c == '\n') + (EntryPart.HasValue ? 1 : 2), EntryPart.HasValue ? 1 : 3, 14) * 24 + (EntryPart.HasValue ? 12 : 0), Math.Max(24, ViewportHeight * 3 / 5));
        internal MetadataPosition? Position { get; set; }
        internal MetadataClick? Destination { get; set; }
        internal bool PendingMount { get; set; }
        internal IReadOnlyDictionary<int, ElementMetadata.Range> Owners { get; } = owners;
        internal IReadOnlyList<SourceChange> Changes { get; } = changes;

        internal int? SourceLine(int line)
        {
            try
            {
                foreach (var change in Changes)
                    line = ListStructure.RebaseLine(line, change.Before, change.Start, change.End, change.Replacement);
                return line;
            }
            catch (InvalidDataException) { return null; }
        }

        internal int? DestinationLine(int frameLine)
        {
            if (SourceLine(frameLine) is not int line || line >= Range.Start && line < Range.End) return null;
            return line < Range.End ? line : line + Draft.Count(c => c == '\n') + 1 - (Range.End - Range.Start);
        }
    }

    private sealed record MetadataPosition(int X, int Y, int Width, int Height, int Top, int Bottom, int Scroll)
    {
        internal bool Outside => Height <= 0 || Y + Height <= Top || Y >= Bottom;
        internal string Style => $"left:{X}px;top:{Y}px;width:{Width}px;height:{Height}px;clip-path:inset({Math.Max(0, Top - Y)}px 0 {Math.Max(0, Y + Height - Bottom)}px 0)";
    }
    private MetadataEdit? metadataEdit;
    private ElementMetadataEditor? elementEditor;
    private int metadataToken;
    private int? pendingMetadataScroll;
    private ElementReference visualKeyboardTarget;
    private bool visualRemountPending, visualKeyboardHandoff, visualMetadataHistory;
    private int? visualRemountFromSession;
    private enum VisualCommand { Save, Undo, Redo }
    private readonly Queue<VisualCommand> visualCommands = new();

    private async Task BeginVisualRemountAsync(bool keyboardHandoff, bool metadataHistory = false)
    {
        visualRemountPending = true;
        visualRemountFromSession = visualSession;
        visualKeyboardHandoff = keyboardHandoff;
        visualMetadataHistory = keyboardHandoff && metadataHistory;
        if (keyboardHandoff && controller is not null)
            await controller.InvokeVoidAsync("holdKeyboard", visualKeyboardTarget);
    }

    private void EndVisualRemount()
    {
        visualRemountPending = visualKeyboardHandoff = visualMetadataHistory = false;
        visualRemountFromSession = null;
    }

    private void QueueVisualCommand(VisualCommand command)
    {
        if (command != VisualCommand.Save || visualCommands.Count == 0 || visualCommands.Last() != VisualCommand.Save)
            visualCommands.Enqueue(command);
    }

    private async Task<bool> QueuePendingVisualSaveAsync()
    {
        if (metadataEdit is { } active)
        {
            QueueVisualCommand(VisualCommand.Save);
            if (!busy) await CommitMetadataAsync(active, ElementMetadataEditor.Exit.Save);
            return true;
        }
        if (!visualRemountPending) return false;
        QueueVisualCommand(VisualCommand.Save);
        return true;
    }

    private async Task VisualKeyAsync(KeyboardEventArgs key)
    {
        if (!(key.CtrlKey || key.MetaKey)) return;
        if (key.Key.Equals("s", StringComparison.OrdinalIgnoreCase))
            await QueuePendingVisualSaveAsync();
        else if (metadataEdit is null && (key.Key.Equals("z", StringComparison.OrdinalIgnoreCase) ||
            key.Key.Equals("y", StringComparison.OrdinalIgnoreCase)))
        {
            // The host keeps keyboard ownership until the browser accepts focus in the frame.
            var reverse = key.ShiftKey || key.Key.Equals("y", StringComparison.OrdinalIgnoreCase);
            if (visualRemountPending)
            {
                if (visualMetadataHistory) QueueVisualCommand(reverse ? VisualCommand.Redo : VisualCommand.Undo);
            }
            else if (!busy && controller is not null &&
                (reverse ? listRedo : listUndo).TryPeek(out var step) && step.IsMetadata)
                await LiveListHistory(visualSession, reverse, null, false);
        }
    }

    private async Task CompleteVisualCommandsAsync(bool metadataHistory = false)
    {
        while (!visualRemountPending && metadataEdit is null && visualCommands.TryDequeue(out var command))
        {
            if (command == VisualCommand.Save) await SaveDocumentAsync();
            else if (metadataHistory)
            {
                var reverse = command == VisualCommand.Redo;
                var history = reverse ? listRedo : listUndo;
                if (history.TryPeek(out var step) && step.IsMetadata)
                    await LiveListHistory(visualSession, reverse, null, false);
                else await ResumeVisualAsync();
            }
        }
    }

    private static async Task<Dictionary<int, ElementMetadata.Range>> MetadataAsync(IJSObjectReference module, string source)
    {
        if (!ElementMetadata.MightHaveMetadata(source)) return [];
        var actual = await module.InvokeAsync<ElementMetadata.Node[]>("metadataNodes", source.TrimStart('\uFEFF'), "");
        var plan = ElementMetadata.Prepare(source, actual);
        var probe = plan.Starts.Length == 0 ? [] : await module.InvokeAsync<ElementMetadata.Node[]>("metadataNodes", plan.Source, plan.Key);
        return ElementMetadata.Resolve(source, plan, actual, probe);
    }

    /// <summary>クリックした解析ブロックに所属する属性と局所原文を、その位置に開きます。</summary>
    [JSInvokable]
    public async Task OpenElementMetadata(int session, int line, int viewportHeight, BlockHit? hit)
    {
        if (session != visualSession || !syntaxMode || buffer is null || visual is null ||
            !visual.Metadata.TryGetValue(line, out var owner)) return;
        if (metadataEdit is { } current)
        {
            if (current.FrameLine != line)
                current.Destination = new(line, line, 0, null, null, null, viewportHeight, hit);
            return;
        }
        if (busy) return;
        var frameLine = line;
        var changes = new List<SourceChange>();
        if (!await ReadVisualAsync((before, _, from, to, raw) =>
        {
            changes.Add(new(before, from, to, raw));
            line = ListStructure.RebaseLine(line, before, from, to, raw);
        })) return;
        var source = buffer.Current;
        var owners = visual.Metadata;
        if (source != visualSource)
        {
            await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
            owners = await MetadataAsync(module, source);
            if (!owners.TryGetValue(line, out var next) || next.Context != owner.Context) { await ResumeVisualAsync(); return; }
            owner = next;
        }
        metadataEdit = new(source, owner, frameLine, viewportHeight, ++metadataToken, owners, changes)
        { InitialOffset=ElementMetadata.Caret(source,owner,(hit?.Line ?? -1)+line-frameLine,hit?.Text,hit?.Column ?? 0,hit?.Count ?? 0,hit?.Scope,hit?.GeneratedPrefix ?? 0,hit?.Links) };
        await ReserveMetadataAsync(metadataEdit);
        await ResumeVisualAsync();
    }

    /// <summary>表示中の語・説明・継続段落を含む原文を、クリック位置から編集します。</summary>
    [JSInvokable]
    public async Task OpenListEntry(int session, int line, int part, int offset, int viewportHeight, JsonElement? beforeFrame)
    {
        if (session != visualSession || busy || !syntaxMode || buffer is null || visual is null ||
            visual.ListEntries.SingleOrDefault(e => e.Line == line && e.Part == part) is not { } entry) return;
        if (metadataEdit is { } current)
        {
            current.Destination = new(null,line,part,offset,null,null,viewportHeight);
            return;
        }
        var changes = new List<SourceChange>();
        var rebased = line;
        if (!await ReadVisualAsync((before, _, from, to, raw) =>
        {
            changes.Add(new(before,from,to,raw));
            rebased = ListStructure.RebaseLine(rebased,before,from,to,raw);
        })) return;
        var range = entry.Range with { Start = entry.Start + rebased-line, Body = rebased, End = rebased+1 };
        if (ElementMetadata.Read(buffer.Current,range) != ElementMetadata.Read(visualSource,entry.Range))
        { await ResumeVisualAsync(); return; }
        metadataEdit = new(buffer.Current,range,line,viewportHeight,++metadataToken,visual.Metadata,changes)
        { EntryPart=part, InitialOffset=entry.Offset+Math.Max(0,offset), PriorFrame=beforeFrame };
        await ReserveMetadataAsync(metadataEdit);
        await ResumeVisualAsync();
    }

    private async Task ReserveMetadataAsync(MetadataEdit edit)
    {
        if (controller is not null)
            await controller.InvokeVoidAsync("metadataSpace", edit.Height, edit.FrameLine, edit.Token, false, edit.EntryPart);
    }

    /// <summary>ブラウザから受け取った表示範囲に、局所編集欄を合わせます。</summary>
    [JSInvokable]
    public Task PositionElementMetadata(int session, int token, int x, int y, int width, int height, int top, int bottom, int scroll) => InvokeAsync(async () =>
    {
        if (session != visualSession || metadataEdit is not { } active || active.Token != token || busy) return;
        var position = new MetadataPosition(x, y, width, height, top, bottom, scroll);
        if (position.Outside)
        {
            await CommitMetadataAsync(active, ElementMetadataEditor.Exit.Scroll, scroll);
            StateHasChanged();
            return;
        }
        if (active.Position == position) return;
        active.Position = position;
        StateHasChanged();
    });

    /// <summary>クリック位置を保持し、確定後の解析結果から次の編集対象を選び直します。</summary>
    [JSInvokable]
    public Task MetadataDestination(int session, int token, int? ownerLine, int line, int part, int? offset, int? row, int? column, int viewportHeight, BlockHit? hit) => InvokeAsync(() =>
    {
        if (session != visualSession || metadataEdit is not { } active || active.Token != token) return;
        active.Destination = new(ownerLine, line, part, offset, row, column, viewportHeight, hit);
    });

    private MetadataEdit? NextMetadata(MetadataEdit active, MetadataClick click, bool remounted, string source)
    {
        if (!click.OwnerLine.HasValue && active.DestinationLine(click.Line) is int nextLine &&
            visual!.ListEntries.SingleOrDefault(e => e.Line == (remounted ? nextLine : click.Line) && e.Part == click.Part) is { } entry)
        {
            var delta = nextLine - entry.Line;
            var range = entry.Range with { Start=entry.Start+delta, Body=nextLine, End=nextLine+1 };
            return new(source,range,entry.Line,click.ViewportHeight,++metadataToken,visual.Metadata,
                remounted ? [] : active.Changes) { PendingMount=remounted, PriorFrame=remounted?null:active.PriorFrame, EntryPart=entry.Part, InitialOffset=entry.Offset+(click.Offset??0) };
        }
        if (click.OwnerLine is not int frameLine || active.SourceLine(frameLine) is not int beforeLine ||
            active.DestinationLine(frameLine) is not int afterLine || !active.Owners.TryGetValue(beforeLine, out var beforeOwner)) return null;
        var owners = remounted ? visual!.Metadata : active.Owners;
        if (!owners.TryGetValue(afterLine, out var owner) || owner.Context != beforeOwner.Context ||
            ElementMetadata.Read(source, owner) != ElementMetadata.Read(active.Source, beforeOwner)) return null;
        return new(source, owner, remounted ? afterLine : frameLine, click.ViewportHeight, ++metadataToken,
            owners, remounted ? [] : active.Changes) { PendingMount = remounted,
            InitialOffset=ElementMetadata.Caret(source,owner,(click.Hit?.Line ?? -1)+afterLine-frameLine,click.Hit?.Text,click.Hit?.Column ?? 0,click.Hit?.Count ?? 0,click.Hit?.Scope,click.Hit?.GeneratedPrefix ?? 0,click.Hit?.Links) };
    }

    private ListFocus? NextSlot(MetadataEdit active, MetadataClick click, VisualDocument before, bool remounted)
    {
        if (click.OwnerLine.HasValue || active.DestinationLine(click.Line) is not int line) return null;
        var slot = before.Slots.SingleOrDefault(s => s.Line == click.Line && s.Part == click.Part);
        if (slot is null) return null;
        if (remounted && !visual!.Slots.Any(s => s.Line == line && s.Part == slot.Part && s.Kind == slot.Kind &&
            s.Original == slot.Original && s.Prefix == slot.Prefix)) return null;
        return new(remounted ? line : click.Line, click.Offset, Part: slot.Part, RawOffset: true,
            CellRow: slot.TableRange ? click.Row : null, CellColumn: slot.TableRange ? click.Column : null);
    }

    private void UpdateMetadataDraft(MetadataEdit active, string text)
    {
        if (!ReferenceEquals(metadataEdit, active)) return;
        active.Draft = text;
        CloseGuard.IsDirty = Dirty;
    }

    private async Task CommitMetadataAsync(MetadataEdit active, ElementMetadataEditor.Exit exit, int? scroll = null)
    {
        if (!ReferenceEquals(metadataEdit, active) || busy || buffer is null || visual is not { } previous) return;
        var source = active.Source;
        var rejectedTable = false;
        busy = true;
        try
        {
            var next = ElementMetadata.Replace(source, active.Range, active.Draft);
            var changed = source != next;
            var back = new ListFocus(active.Range.Body, null, DisplayOnly: true, Part: active.EntryPart ?? 0);
            if (changed)
            {
                // Keep keyboard input in the Razor component while the old frame is replaced.
                await BeginVisualRemountAsync(exit is ElementMetadataEditor.Exit.Escape or ElementMetadataEditor.Exit.Save or ElementMetadataEditor.Exit.Scroll, metadataHistory: true);
                var after = new ListFocus(active.Range.Start, null, DisplayOnly: true);
                pendingMetadataScroll = scroll;
                var beforeFrameSource = active.PriorFrame.HasValue ? visualSource : source;
                var ownership = previous.ListOwnership;
                if (active.EntryPart.HasValue && source != visualSource)
                {
                    // Prior live edits have already been accepted into the buffer.
                    await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
                    await using var document = await module.InvokeAsync<IJSObjectReference>("prepareDocument", source.TrimStart('\uFEFF'), true, true);
                    ownership = await document.InvokeAsync<ListOwnership[]>("listOwnership");
                }
                await RemountListAsync(next, after, candidate =>
                {
                    if (active.Range.Context == "table")
                    {
                        // Removing attributes can transfer a valid table to the frame's parser-owned slot.
                        var start = active.Range.Start;
                        var count = active.Draft.Count(c => c == '\n') + 1;
                        rejectedTable = !candidate.Metadata.Values.Any(o => o.Context == "table" && o.Start == start &&
                                o.End == start + count && ElementMetadata.Read(next, o) == active.Draft) &&
                            !candidate.Slots.Any(s => s.TableRange && s.Line == start && s.Count == count && s.Original == active.Draft);
                        if (rejectedTable) throw new InvalidDataException("表の開始と終了の区切りを揃えてください。");
                    }
                    if (active.Range.BlockSource && !candidate.Metadata.Values.Any(o =>
                        o.BlockSource && o.Start == active.Range.Start && o.End == active.Range.Start + active.Draft.Count(c => c == '\n') + 1))
                        throw new InvalidDataException("開始と終了の区切りを揃えてください。編集するブロックの範囲を確認してください。");
                    if (active.EntryPart.HasValue &&
                        (!ListEntrySource.KeepsOwnership(ownership, candidate.ListOwnership, active.Range, active.Draft) ||
                         !ListEntrySource.PreservesNeighbors(previous.Slots, candidate.Slots, active.SourceLine, active.Range, active.Draft)))
                        throw new InvalidDataException("この編集で別のリスト項目の所属が変わります。元の項目と区切りを確認してください。");
                });
                var owner = visual!.Metadata.Values.SingleOrDefault(o => o.Start == active.Range.Start && o.Context == active.Range.Context);
                var body = owner?.Body ?? (active.EntryPart.HasValue ? active.Range.Body : active.Range.Start);
                var slot = visual.Slots.FirstOrDefault(s => s.Line == body);
                after = new ListFocus(body, null, DisplayOnly: true, Part: slot?.Part ?? 0);
                pendingListFocus = after;
                RememberListStep(new(source, next, back, after, beforeFrameSource, active.PriorFrame, IsMetadata: true));
            }
            else await ReturnToOriginalAsync();

            metadataEdit = null;
            if (exit == ElementMetadataEditor.Exit.Blur && active.Destination is { } click)
            {
                metadataEdit = NextMetadata(active, click, changed, next);
                if (metadataEdit is not null)
                {
                    pendingListFocus = null;
                    if (!changed) await ReserveMetadataAsync(metadataEdit);
                }
                else if (NextSlot(active, click, previous, changed) is { } destination)
                {
                    if (changed) pendingListFocus = destination;
                    else if (controller is not null) await controller.InvokeVoidAsync("focusListItem", destination);
                }
            }
            CloseGuard.IsDirty = Dirty;
        }
        catch (InvalidDataException ex)
        {
            EndVisualRemount();
            visualCommands.Clear();
            notice = ex.Message;
            if (rejectedTable && exit == ElementMetadataEditor.Exit.Escape)
            {
                await ReturnToOriginalAsync();
                metadataEdit = null;
                pendingMetadataScroll = null;
                CloseGuard.IsDirty = Dirty;
            }
            else if (elementEditor is not null) await elementEditor.Refocus();
        }
        catch (Exception)
        {
            EndVisualRemount();
            visualCommands.Clear();
            notice = "この要素を再表示できませんでした。編集内容を確認してください。";
        }
        finally { busy = false; }
        if (!visualRemountPending && metadataEdit is null) await CompleteVisualCommandsAsync();

        async Task ReturnToOriginalAsync()
        {
            if (exit is ElementMetadataEditor.Exit.Escape or ElementMetadataEditor.Exit.Scroll or ElementMetadataEditor.Exit.Save)
            {
                await visualKeyboardTarget.FocusAsync(preventScroll: true);
                await visualFrame.FocusAsync(preventScroll: true);
            }
            if (controller is not null)
                await controller.InvokeVoidAsync("metadataSpace", 0, active.FrameLine, active.Token, exit == ElementMetadataEditor.Exit.Escape);
            await ResumeVisualAsync();
        }
    }
}
