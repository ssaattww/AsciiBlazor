using AsciiBlazor.Preview;
using System.Text.Json;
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
    private int? mountingSession;
    private bool mountFailed;
    private IJSObjectReference? controller;
    private DotNetObjectReference<FilePreview>? receiver;

    // Temporary diagnostic for the isolated Windows CI runner, not user documents.
    private static readonly string? HistoryTracePath = !OperatingSystem.IsBrowser() &&
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted"
        ? Environment.GetEnvironmentVariable("ASCIIBLAZOR_HISTORY_TRACE") : null;
    private static readonly object HistoryTraceLock = new();

    /// <summary>隔離CIで履歴フォーカスの診断情報を記録します。</summary>
    [JSInvokable]
    public void HistoryFocusDiagnostic(JsonElement records)
    {
        if (HistoryTracePath is null || records.ValueKind != JsonValueKind.Array) return;
        lock (HistoryTraceLock)
            File.AppendAllLines(HistoryTracePath, records.EnumerateArray().Select(record => record.GetRawText()));
    }

    private IReadOnlyList<InsertionElement> InsertableElements => InsertionCatalog.Available(FigureEditor is not null);

    private async Task InsertElementAsync(string kind)
    {
        if (!busy && !confirmOpen && syntaxMode && controller is not null)
            await controller.InvokeVoidAsync("insertElement", kind);
    }

    public sealed record LiveImages(string[] Values, string[] EditableFigures);

    [JSInvokable]
    public async Task<LiveImages> ReadLiveImages(int session, string[] targets)
    {
        if (session != visualSession || !syntaxMode || visual is null || buffer is null || targets.Length > 128)
            return new([], []);
        var resolver = new DocumentImages(path);
        var result = new List<string>(targets.Length);
        foreach (var target in targets) result.Add(await resolver.ReadAsync(target));
        return session == visualSession ? new(result.ToArray(), resolver.EditableFigures.Count != 0 && FigureEditor is not null ? [.. resolver.EditableFigures] : []) : new([], []);
    }

    /// <summary>編集中のコードだけを現在有効なプラグインで色分けします。</summary>
    [JSInvokable]
    public string? ColorLiveCode(int session, CodeRenderInput listing, QuoteColorHint?[]? hints = null) =>
        session == visualSession && syntaxMode && visual is not null ? listing.Paint(Highlighters, hints) : null;

    /// <summary>編集中の文書全体を現在の原文から組み立て、図の順番と画像容量を再計算します。</summary>
    [JSInvokable]
    public async Task<object?> LocateLiveDiagrams(int session, JsonElement changes, DiagramRendering.LiveSite[] sites)
    {
        if (session != visualSession || !syntaxMode || visual is not { } view || buffer is null ||
            sites.Length > 1024) return null;
        try
        {
            var edits = changes.Deserialize<VisualTextEdit[]>(JsonSerializerOptions.Web) ?? [];
            var (source, locations) = DiagramRendering.Place(visualSource, view, edits, sites);
            await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
            await using var document = await module.InvokeAsync<IJSObjectReference>("prepareDocument", source.TrimStart('\uFEFF'));
            var inputs = await document.InvokeAsync<DiagramRendering.Input[]>("diagramInputs");
            if (session != visualSession || !ReferenceEquals(view, visual)) return null;
            var results = DiagramRendering.Render(inputs, DiagramRenderers);
            var byLine = inputs.Select((input, i) => (input, i)).Where(x => x.input.Line is not null)
                .GroupBy(x => x.input.Line!.Value).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single());
            var seen = new HashSet<int>();
            return sites.Select((site, i) =>
            {
                if (locations[i] is { } line && seen.Add(line) && byLine.TryGetValue(line, out var item))
                    return new { site.Id, site.Index, Text = inputs[item.i].Text, Value = results[item.i] };
                return new { site.Id, site.Index, Text = site.BlockRaw, Value = "作図の位置を確認してください。" };
            }).ToArray();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { return null; }
    }

    /// <summary>表の原文編集を閉じる前に、保存時と同じ基準で一つの表として読み戻せるかを確かめます。</summary>
    [JSInvokable]
    public async Task<bool> ValidateTableSource(int session, string raw, Dictionary<string, string>? context)
    {
        if (session != visualSession || !syntaxMode || visual is null) return false;
        await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
        return await module.InvokeAsync<bool>("verifyTableRanges",
            new TableVerification(null, [], [new TableFragment(raw, context)]));
    }

    /// <summary>一つの表で、原文と表示セルの境界が一致する場合だけ挿入候補を返します。</summary>
    [JSInvokable]
    public object? InsertFormattedTable(int session, string raw, int[][][] spans, string axis, int at, int head) =>
        session == visualSession && syntaxMode && visual is not null ? FormattedTable.Insert(raw, spans, axis, at, head) : null;

    private long quoteRevision;
    public sealed record LiveQuoteEdit(int Line, ParsedQuoteRequest? Request);

    /// <summary>引用の変更・除去を一括で反映し、現在の原文に対応する引用結果を返します。</summary>
    [JSInvokable]
    public async Task<object?> ReadLiveQuotes(int session, long revision, LiveQuoteEdit[] edits)
    {
        var view = visual;
        if (session != visualSession || !syntaxMode || panel == Panel.Settings || view?.QuoteReads is not { } reads ||
            edits.Length > 64 || revision <= quoteRevision) return null;
        var changes = new Dictionary<int, QuoteRequest?>();
        foreach (var edit in edits)
        {
            var line = edit.Line;
            var index = Array.IndexOf(view.QuoteLines, line);
            if (index < 0 || Array.LastIndexOf(view.QuoteLines, line) != index ||
                !view.Slots.Any(s => s.Line == line && s.Kind == "range" && s.Original.StartsWith("include::", StringComparison.Ordinal)) ||
                (edit.Request is not null && edit.Request is not { Target.Length: > 0, Attributes: not null }) ||
                !changes.TryAdd(index, edit.Request?.ToQuoteRequest())) return null;
        }
        quoteRevision = revision;
        bool Current() => session == visualSession && ReferenceEquals(view, visual) && panel != Panel.Settings && quoteRevision == revision;
        var result = await reads.RefreshAsync(changes, Current);
        return result is null ? null : edits.Select(e => result[Array.IndexOf(view.QuoteLines, e.Line)]).ToArray();
    }

    private bool syntaxMode;
    private Task EnterVisualAsync() => SwitchVisualAsync(false);
    private Task EnterSyntaxAsync() => SwitchVisualAsync(true);

    [JSInvokable]
    public Task SaveLiveDocument(int session) => InvokeAsync(async () =>
    {
        if (confirmOpen) return;
        if (visualRemountPending && (session == visualSession || session == visualRemountFromSession))
        {
            QueueVisualCommand(VisualCommand.Save);
            return;
        }
        if (session != visualSession) return;
        await SaveDocumentAsync();
        StateHasChanged();
    });

    private void StartLive(VisualDocument view, string source)
    {
        visual = view;
        visualSource = source;
        syntaxMode = true;
        visualDirty = mountFailed = false;
        CloseGuard.CheckVisualClose = CheckVisualCloseAsync;
        visualSession++;
    }

    private async Task SwitchVisualAsync(bool syntax)
    {
        if (busy || confirmOpen || buffer is null || !await ReadVisualAsync()) return;
        busy = true;
        try
        {
            var result = await RenderAsync(path, buffer.Current, visualEditing: true, syntax: syntax);
            await LeaveVisualAsync();
            syntaxMode = syntax;
            (preview, quoteCount, requiresExportWarning) = (result.Html, result.Count, result.RequiresWarning);
            visual = result.Visual!;
            visualSource = buffer.Current;
            CloseGuard.CheckVisualClose = CheckVisualCloseAsync;
            visualSession++;
            mountFailed = false;
            visualDirty = editing = false;
            ResetPanel();
            notice = syntax ? null : visual.Slots.Length == 0 ? "この文書はソース表示で編集できます。" :
                "見出し、段落、表のセル、引用本文をクリックして入力できます。Esc でその箇所を元に戻せます。";
        }
        catch (Exception) { notice = "直接編集の表示を準備できませんでした。"; }
        finally { await ResumeVisualAsync(); busy = false; }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await LoadAppearanceAsync();
            var (startupPath, error) = Startup.Take();
            if (error is not null) { notice = error; StateHasChanged(); return; }
            if (startupPath is not null)
            {
                await OpenFileAsync(null, startupPath);
                StateHasChanged();
                return;
            }
        }
        if (openExportAfterRender && export is not null) { openExportAfterRender = false; export.Begin(); }
        if (visual is not { } current || controller is not null || mountingSession == visualSession || mountFailed) return;
        var session = visualSession;
        mountingSession = session;
        try
        {
            await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/visual-document.js");
            if (session != visualSession) return;
            receiver ??= DotNetObjectReference.Create(this);
            var mounted = await module.InvokeAsync<IJSObjectReference>("mountVisual", visualFrame, current.Html, receiver, session, FigureEditor is not null, current.ListEntries, pendingBeforeFrame.HasValue || pendingTextRedo.HasValue, HistoryTracePath is not null);
            if (session == visualSession)
            {
                controller = mounted;
                if (metadataEdit is { PendingMount: true } element)
                {
                    element.PendingMount = false;
                    await ReserveMetadataAsync(element);
                }
                if (pendingListFocus is { } focus)
                {
                    pendingListFocus = null;
                    var redo = pendingTextRedo;
                    pendingTextRedo = null;
                    var beforeFrame = pendingBeforeFrame;
                    pendingBeforeFrame = null;
                    ElementReference? keyboardOwner = visualKeyboardHandoff ? visualKeyboardTarget : null;
                    if (visualKeyboardHandoff)
                        await mounted.InvokeVoidAsync("metadataSpace", 0, focus.Line, metadataToken, false);
                    if (!visualKeyboardHandoff) await visualFrame.FocusAsync(preventScroll: true);
                    await mounted.InvokeVoidAsync("focusListItem", focus, redo, beforeFrame, keyboardOwner);
                }
                if(pendingMetadataScroll is int scroll){pendingMetadataScroll=null;await mounted.InvokeVoidAsync("metadataScroll",scroll);}
                if (visualRemountPending && session == visualSession && session != visualRemountFromSession)
                {
                    var metadataHistory = visualMetadataHistory;
                    EndVisualRemount();
                    if (visualCommands.Count > 0 && metadataEdit is null)
                    {
                        await CompleteVisualCommandsAsync(metadataHistory);
                        StateHasChanged();
                    }
                }
            }
            else { await mounted.InvokeVoidAsync("close"); await mounted.DisposeAsync(); }
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or OperationCanceledException)
        {
            if (session == visualSession)
            {
                mountFailed = true;
                notice = "直接編集の接続を準備できませんでした。再接続して編集を続けられます。";
                StateHasChanged();
            }
        }
        finally { if (mountingSession == session) mountingSession = null; }
    }

    private void RetryVisual()
    {
        if (!mountFailed || busy || visual is null) return;
        mountFailed = false;
        notice = null;
    }

    [JSInvokable]
    public Task VisualDirty(int session, bool changed) => InvokeAsync(() =>
    {
        if (session != visualSession || visual is null) return;
        visualDirty = changed;
        CloseGuard.IsDirty = Dirty;
        StateHasChanged();
    });

    // Native close intercepts a visual session even before its asynchronous dirty notification arrives.
    private async Task<bool> CheckVisualCloseAsync(Func<Task<bool>> confirmDiscard)
    {
        EndStyleMenu(styleMenu);
        FinishImage(imageEdit,false);
        busy = true;
        try
        {
            var changed = true;
            if (controller is not null)
            {
                try { changed = (await controller.InvokeAsync<VisualTextEdit[]>("read")).Length > 0; }
                catch (JSException) { }
            }
            if ((!changed && metadataEdit?.HasChanges != true && visualSource == buffer?.Original) || await confirmDiscard()) return true;
            await ResumeVisualAsync();
            return false;
        }
        finally { busy = false; }
    }

    private async Task ResumeVisualAsync()
    {
        if (controller is not null) await controller.InvokeVoidAsync("resume");
    }

    private async Task CancelOpenAsync()
    {
        pendingEntry = null;
        confirmOpen = false;
        await ResumeVisualAsync();
    }

    private async Task<bool> ReadVisualAsync(Action<string, VisualTextEdit, int, int, string>? trackReplacement = null)
    {
        if (visual is null) return true;
        if (busy || buffer is null || metadataEdit is not null) return false;
        EndStyleMenu(styleMenu);
        FinishImage(imageEdit,false);
        busy = true;
        try
        {
            if (controller is null) throw new InvalidOperationException();
            var edits = await controller.InvokeAsync<VisualTextEdit[]>("read");
            var next = await ValidateVisualAsync(edits, trackReplacement);
            buffer.AcceptVisual(next);
            CloseGuard.IsDirty = buffer.IsDirty;
            return true;
        }
        catch (InvalidDataException ex) { notice = ex.Message; }
        catch (Exception) { notice = "直接編集中の内容を取得できませんでした。編集画面を保持しています。"; }
        finally { busy = false; }
        await ResumeVisualAsync();
        return false;
    }

    private async Task<string> ValidateVisualAsync(VisualTextEdit[] edits,
        Action<string, VisualTextEdit, int, int, string>? trackReplacement = null)
    {
        if (visual is null) throw new InvalidOperationException();
        var tablePlacements = new List<PlacedTableCheck>();
        var next = syntaxMode ? ElementSyntax.ApplyLive(visualSource, visual, edits, tablePlacements, trackReplacement) : VisualTextEdits.Apply(visualSource, visual.Slots, edits);
        if (syntaxMode && TableVerification.For(next, visual.Slots, edits, tablePlacements) is { } tables)
        {
            await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
            if (!await module.InvokeAsync<bool>("verifyTableRanges", tables))
                throw new InvalidDataException("表の構造・セル・参照属性を確認してください。取り消すか、AsciiDoc構文を編集してください。属性変更は先に保存して開き直してください。");
        }
        var literals = syntaxMode ? edits.Where(e => e.Operation is null).ToArray() : edits;
        if (literals.Length > 0)
        {
            await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
            var literalSource = syntaxMode ? VisualTextEdits.Apply(visualSource, visual.Slots, literals) : next;
            if (!await module.InvokeAsync<bool>("verifyVisual", VisualVerification.For(literalSource, visual.Slots, literals)))
                throw new InvalidDataException("この入力は AsciiDoc の記法として解釈されます。入力を直すか、Ctrl+Z で戻してソース表示で編集してください。");
            var tags = ListStructure.ChangedTags(visual.Slots, literals);
            if (tags.Count > 0)
            {
                var before = await module.InvokeAsync<VisualSlot[]>("listTagSites", visualSource.TrimStart('\uFEFF'), tags);
                var after = await module.InvokeAsync<VisualSlot[]>("listTagSites", literalSource.TrimStart('\uFEFF'), tags);
                if (!ListStructure.KeepsNeighbors(before, after, tags))
                    throw new InvalidDataException("この記号に変えると別の項目の所属が変わります。階層をまとめて変更するには Tab または Shift+Tab を使ってください。");
            }
        }
        return next;
    }

    private async Task LeaveVisualAsync(bool preserveListHistory = false)
    {
        if (!preserveListHistory)
        {
            EndVisualRemount();
            visualCommands.Clear();
            listUndo.Clear();
            listRedo.Clear();
            pendingListFocus = null;
            pendingTextRedo = null;
            pendingBeforeFrame = null;
        }
        CloseGuard.CheckVisualClose = null;
        CloseTableMenu();
        CloseLayout(null);
        EndStyleMenu(styleMenu);
        FinishImage(imageEdit,true);
        visual = null;
        quoteRevision = 0;
        mountFailed = false;
        visualSession++;
        visualDirty = false;
        if (controller is not null)
        {
            var previous = controller;
            controller = null;
            await previous.InvokeVoidAsync("close", preserveListHistory && visualKeyboardHandoff);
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
