using AsciiBlazor.Preview;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private sealed record MetadataEdit(string Source, ElementMetadata.Range Range, int X, int Y, int Width);
    private MetadataEdit? metadataEdit;
    private Dictionary<int,ElementMetadata.Range> ownedMetadata = [];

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
    public async Task OpenElementMetadata(int session,int line,int x,int y,int width)
    {
        if (session!=visualSession || !syntaxMode || busy || buffer is null || visual is null ||
            !ownedMetadata.TryGetValue(line,out var owner) || metadataEdit is not null) return;
        if (!await ReadVisualAsync((before,_,from,to,raw)=>line=ListStructure.RebaseLine(line,before,from,to,raw))) return;
        var source=buffer.Current;
        if (source!=visualSource) {
            await using var module=await JS.InvokeAsync<IJSObjectReference>("import","./js/file-preview.js");
            var changed=await MetadataAsync(module,source);
            if (!changed.TryGetValue(line,out var next) || next.Context!=owner.Context) {await ResumeVisualAsync();return;}
            owner=next;
        }
        metadataEdit=new(source,owner,Math.Max(0,x),Math.Max(0,y),Math.Max(100,width));
        await InvokeAsync(StateHasChanged);
    }

    private async Task CommitMetadataAsync((string Text,bool Save) edit)
    {
        if (metadataEdit is not { } active || busy || buffer is null) return;
        var source=active.Source;
        busy=true;
        try {
            var next=ElementMetadata.Replace(source,active.Range,edit.Text);
            var focus=new ListFocus(active.Range.Body,null,DisplayOnly:true);
            if (source!=next) {
                var after=new ListFocus(active.Range.Start,null,DisplayOnly:true);
                await RemountListAsync(next,after);
                RememberListStep(new(source,next,focus,after,source,null));
            } else await ResumeVisualAsync();
            metadataEdit=null;
        }
        catch(Exception) {notice="この要素を再表示できませんでした。編集内容を確認してください。";}
        finally {busy=false;}
        if (edit.Save && metadataEdit is null) await SaveDocumentAsync();
    }
}
