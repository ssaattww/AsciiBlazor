using AsciiBlazor.Preview;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private FolderWorkspace? folder;
    private string directory = "";
    private IReadOnlyList<WorkspaceEntry> entries = [];
    private bool showFiles;
    private int visibleEntries;
    private const int PageSize = 100;
    private string? openedEntry, standaloneImage;
    private sealed record FolderTarget(FolderWorkspace Folder, WorkspaceEntry Entry);
    private FolderTarget? pendingEntry;

    private async Task ChooseFolderAsync()
    {
        if (busy || confirmOpen) return;
        busy = true;
        try
        {
            var selected = await PickDirectoryPathAsync();
            if (selected is null) { notice = "フォルダの選択を取り消しました。"; return; }
            await LoadDirectoryAsync(new FolderWorkspace(selected), "");
        }
        catch (InvalidDataException ex) { notice = ex.Message; }
        catch (Exception) { notice = "フォルダを開けませんでした。場所と読み取り権限を確認してください。"; }
        finally { await ReleaseUnusedSelectionsAsync(); busy = false; }
    }

    private async Task BrowseAsync(string relative)
    {
        if (busy || confirmOpen || folder is null) return;
        busy = true;
        try { await LoadDirectoryAsync(folder, relative); }
        catch (Exception) { notice = "フォルダを開けませんでした。場所と読み取り権限を確認してください。"; }
        finally { busy = false; }
    }

    private async Task LoadDirectoryAsync(FolderWorkspace next, string relative)
    {
        var contents = await Task.Run(() => next.List(relative));
        (folder, directory, entries, visibleEntries, showFiles, notice) = (next, relative, contents, PageSize, true, null);
    }

    private Task SelectEntryAsync(WorkspaceEntry item) => item.Kind == EntryKind.Directory
        ? BrowseAsync(item.RelativePath)
        : RequestOpenAsync(new FolderTarget(folder!, item));

    private string ParentDirectory => Path.GetDirectoryName(directory)?.Replace(Path.DirectorySeparatorChar, '/') ?? "";
}
