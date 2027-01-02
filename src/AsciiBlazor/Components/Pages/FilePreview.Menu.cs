using Microsoft.AspNetCore.Components;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private MenuBar.Item Command(string label, Func<Task> run, bool disabled = false) =>
        new(label, EventCallback.Factory.Create(this, run), busy || disabled);

    private MenuBar.Group[] MenuGroups =>
    [
        new("ファイル", [
            Command("文書を開く", OpenAsync),
            Command("フォルダを開く", ChooseFolderAsync),
            .. OperatingSystem.IsBrowser() && buffer is not null
                ? new[] { Command("文書を閉じる", CloseBrowserDocumentAsync) } : [],
            Command(OperatingSystem.IsBrowser() ? "編集した文書のコピーをダウンロード" : "文書を保存", SaveFromMenuAsync, !Dirty),
            Command(OperatingSystem.IsBrowser() ? "HTML をダウンロード" : "HTML として保存", BeginExport,
                preview is null || editing || visual is not null && !syntaxMode)
        ]),
        new("表示", [
            Command("一行テキスト編集", EnterVisualAsync, buffer is null || visual is not null && !syntaxMode),
            Command("文書を直接編集", EnterSyntaxAsync, buffer is null || visual is not null && syntaxMode),
            Command("ソース表示", EnterSource, buffer is null || editing),
            Command("文書のプレビュー", ShowPreviewAsync, !editing && visual is null)
        ]),
        new("挿入", [
            .. InsertableElements.Select(item => Command(item.MenuLabel ?? item.Label, () => InsertElementAsync(item.Key), !syntaxMode || visual is null)),
            Command("コード引用", BeginQuoteAsync, buffer is null || editing || visual is not null && !syntaxMode || Dirty)
        ]),
        new("設定", [
            Command("引用元の設定", OpenQuoteSettingsAsync),
            PanelCommand("プラグイン管理", Panel.Plugins),
            PanelCommand("文書の表示設定", Panel.Appearance)
        ]),
        new("ヘルプ", [PanelCommand("AsciiBlazor について", Panel.About)])
    ];

    private MenuBar.Item PanelCommand(string label, Panel target) =>
        new(label, EventCallback.Factory.Create(this, () => ShowPanel(target)), busy);
}
