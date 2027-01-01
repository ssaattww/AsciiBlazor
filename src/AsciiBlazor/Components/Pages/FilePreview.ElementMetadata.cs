using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record MetadataEdit(string Source, ElementMetadata.Range Range)
    {
        internal string Draft { get; set; } = ElementMetadata.Read(Source, Range);
        internal bool HasChanges => Draft != ElementMetadata.Read(Source, Range);
        internal int Height => Math.Clamp(ElementMetadata.Read(Source,Range).Count(c=>c=='\n')+2,3,14)*24;
        internal MetadataPosition? Position { get; set; }
        internal ListFocus? Destination { get; set; }
    }

    private sealed record MetadataPosition(int X,int Y,int Width,int Height,int Top,int Bottom,int Scroll)
    {
        internal bool Outside => Height<=0 || Y+Height<=Top || Y>=Bottom;
        internal string Style => $"left:{X}px;top:{Y}px;width:{Width}px;height:{Height}px;clip-path:inset({Math.Max(0,Top-Y)}px 0 {Math.Max(0,Y+Height-Bottom)}px 0)";
    }
    private MetadataEdit? metadataEdit;
    private int? pendingMetadataScroll;

    private static async Task<Dictionary<int, ElementMetadata.Range>> MetadataAsync(IJSObjectReference module, string source)
    {
        var plan=ElementMetadata.Prepare(source);
        if (plan.Starts.Length==0) return [];
        var actual=await module.InvokeAsync<ElementMetadata.Node[]>("metadataNodes",source.TrimStart('\uFEFF'), "");
        var probe=await module.InvokeAsync<ElementMetadata.Node[]>("metadataNodes",plan.Source, plan.Key);
        return ElementMetadata.Resolve(source,plan,actual,probe);
    }

    /// <summary>クリックした解析ブロックに所属する属性と局所原文を、その位置に開きます。</summary>
    [JSInvokable]
    public async Task OpenElementMetadata(int session,int line,int viewportHeight)
    {
        if (session!=visualSession || !syntaxMode || busy || buffer is null || visual is null ||
            !visual.Metadata.TryGetValue(line,out var owner) || metadataEdit is not null) return;
        if (!await ReadVisualAsync((before,_,from,to,raw)=>line=ListStructure.RebaseLine(line,before,from,to,raw))) return;
        var source=buffer.Current;
        if (source!=visualSource) {
            await using var module=await JS.InvokeAsync<IJSObjectReference>("import","./js/file-preview.js");
            var changed=await MetadataAsync(module,source);
            if (!changed.TryGetValue(line,out var next) || next.Context!=owner.Context) {await ResumeVisualAsync();return;}
            owner=next;
        }
        metadataEdit=new(source,owner);
        if (controller is not null) await controller.InvokeVoidAsync("metadataSpace", Math.Min(metadataEdit.Height, Math.Max(24, viewportHeight*3/5)));
        await ResumeVisualAsync();
    }

    /// <summary>ブラウザから受け取った表示範囲に、局所編集欄を合わせます。</summary>
    [JSInvokable]
    public Task PositionElementMetadata(int session,int x,int y,int width,int height,int top,int bottom,int scroll) => InvokeAsync(async () =>
    {
        if (session!=visualSession || metadataEdit is not { } active || busy) return;
        var position=new MetadataPosition(x,y,width,height,top,bottom,scroll);
        if (position.Outside)
        {
            await CommitMetadataAsync(false,scroll);
            StateHasChanged();
            return;
        }
        if (active.Position==position) return;
        active.Position=position;
        StateHasChanged();
    });

    /// <summary>選択した次の本文位置を、変更後の文書へ引き継ぎます。</summary>
    [JSInvokable]
    public Task MetadataDestination(int session,int line,int part,int? offset) => InvokeAsync(() =>
    {
        if (session != visualSession || metadataEdit is not { } active || visual is null || active.Source != visualSource ||
            !visual.Slots.Any(slot=>slot.Line==line && slot.Part==part && slot.Kind is "heading" or "paragraph" or "item")) return;
        if (line>=active.Range.Start && line<active.Range.End) return;
        if (line>=active.Range.End) line+=active.Draft.Count(c=>c=='\n')+1-(active.Range.End-active.Range.Start);
        active.Destination=new ListFocus(line,offset,Part:part,RawOffset:true);
    });

    private Task FinishMetadataAsync(bool save) => CommitMetadataAsync(save);

    private void UpdateMetadataDraft(string text)
    {
        if (metadataEdit is not { } active) return;
        active.Draft = text;
        CloseGuard.IsDirty = Dirty;
    }

    private async Task CommitMetadataAsync(bool save,int? scroll=null)
    {
        if (metadataEdit is not { } active || busy || buffer is null) return;
        var source=active.Source;
        busy=true;
        try {
            var next=ElementMetadata.Replace(source,active.Range,active.Draft);
            var focus=new ListFocus(active.Range.Body,null,DisplayOnly:true);
            if (source!=next) {
                var after=new ListFocus(active.Range.Start,null,DisplayOnly:true);
                pendingMetadataScroll=scroll;
                await RemountListAsync(next,after);
                if(active.Destination is { } destination) pendingListFocus=destination;
                RememberListStep(new(source,next,focus,after,source,null));
            } else {
                if (controller is not null) await controller.InvokeVoidAsync("metadataSpace", 0);
                await ResumeVisualAsync();
            }
            metadataEdit=null;
            CloseGuard.IsDirty = Dirty;
        }
        catch(Exception) {notice="この要素を再表示できませんでした。編集内容を確認してください。";}
        finally {busy=false;}
        if (save && metadataEdit is null) await SaveDocumentAsync();
    }
}
