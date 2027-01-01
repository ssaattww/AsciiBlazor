using AsciiBlazor.Preview;
using Microsoft.JSInterop;
using System.Text.Json;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private const string AppearanceKey = "asciiblazor.appearance.v1";
    private AppearanceTemplate appearance = new();
    // This is the grant of the open document, not the currently browsed folder.
    private FolderWorkspace? appearanceFolder;
    private async Task LoadAppearanceAsync()
    {
        try
        {
            var json = await JS.InvokeAsync<string?>("localStorage.getItem",AppearanceKey);
            if (json is {Length: <= 800000} && JsonSerializer.Deserialize<AppearanceTemplate>(json) is {WithinLimit:true} saved) appearance=saved;
        }
        catch (Exception ex) when (ex is JSException or JsonException) { /* An unavailable store uses the app defaults. */ }
    }
    private async Task SaveAppearanceAsync(AppearanceTemplate value)
    {
        if (busy || !value.WithinLimit || !await ReadVisualAsync()) return;
        busy=true;
        try
        {
            await JS.InvokeVoidAsync("localStorage.setItem", AppearanceKey,JsonSerializer.Serialize(value));
            appearance=value;
            if(buffer is not null && !editing)
            {
                var result=await RenderAsync(path,buffer.Current);
                // Appearance changes do not change source ownership or start a new edit session.
                if (controller is not null && !await controller.InvokeAsync<bool>("applyAppearance", result.Layout))
                    throw new JSException("The appearance slots are unavailable.");
                (preview,quoteCount,requiresExportWarning)=(result.Html,result.Count,result.RequiresWarning);
                documentGeneration++;
            }
            ResetPanel(); notice="文書の表示設定を保存しました。";
        }
        catch(JSException) { notice="表示設定を保存できませんでした。ブラウザーの保存設定を確認してください。"; }
        finally { await ResumeVisualAsync(); busy=false; }
    }
}
