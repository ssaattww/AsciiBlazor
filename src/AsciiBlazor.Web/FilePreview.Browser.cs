using AsciiBlazor.Preview;
using Microsoft.JSInterop;
using System.Text;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    // Only names are mirrored in the ephemeral filesystem. The selected files are read on demand.
    private readonly Dictionary<string, IJSObjectReference> selections = [];
    private sealed record SelectedFile(string Path, long Size);
    private Task<string?> PickDocumentPathAsync() => PickAsync(false);
    private Task<string?> PickDirectoryPathAsync() => PickAsync(true);

    private async Task<string?> PickAsync(bool directory)
    {
        await using var api = await JS.InvokeAsync<IJSObjectReference>("import", "./files.js");
        var picked = await api.InvokeAsync<IJSObjectReference?>("choose", directory);
        if (picked is null) return null;
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        selections.Add(root, picked);
        Directory.CreateDirectory(root);
        var files = await picked.InvokeAsync<SelectedFile[]>("manifest");
        if (files.Length is 0 or > 1000)
            throw new InvalidDataException("1000ファイル以内のフォルダを選択してください。");
        string? first = null, top = null;
        for (int i = 0; i < files.Length; i++)
        {
            var file = files[i];
            var parts = file.Path.Split('/');
            if ((!directory && parts.Length != 1) || (directory && parts.Length < 2) ||
                parts.Any(p => p is "." or ".." || p.Contains('\\') || p.Contains(':') || LocalDocumentPath.InvalidSegment(p)))
                throw new InvalidDataException("選択したフォルダからの相対パスを読み取れません。");
            top ??= parts[0];
            if (directory && top != parts[0]) throw new InvalidDataException("フォルダを1つ選択してください。");
            var target = Path.Combine(root, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (File.Create(target)) { } // directory listing only; defer reading until a document or asset is requested
            LocalDocumentPath.RegisterSelected(target, picked, i, file.Size);
            first ??= target;
        }
        return directory ? Path.Combine(root, top!) : first;
    }

    private async Task PersistDocumentAsync(DocumentEditBuffer document, string documentPath)
    {
        await DownloadAsync(Path.GetFileName(documentPath), document.Current, "text/plain;charset=utf-8");
        buffer = new DocumentEditBuffer(document.Current);
    }

    private async Task DownloadAsync(string name, string content, string type)
    {
        await using var api = await JS.InvokeAsync<IJSObjectReference>("import", "./files.js");
        await api.InvokeVoidAsync("download", name, Encoding.UTF8.GetBytes(content), type);
    }

    private Task DownloadHtmlAsync(string documentPath, string html) =>
        DownloadAsync(Path.GetFileNameWithoutExtension(documentPath) + ".html", html, "text/html;charset=utf-8");

    private async Task CloseBrowserDocumentAsync()
    {
        if (busy || !await ReadVisualAsync()) return;
        if (buffer?.IsDirty == true && !await JS.InvokeAsync<bool>("confirm", "編集した内容を破棄して閉じますか？"))
        { await ResumeVisualAsync(); return; }
        await LeaveVisualAsync();
        (buffer, preview, folder, path, standaloneImage, openedEntry, notice) = (null, null, null, "", null, null, "文書を閉じました。");
        CloseGuard.IsDirty = editing = false;
        documentGeneration++;
        ResetPanel();
        await ReleaseUnusedSelectionsAsync();
    }

    private async Task ReleaseUnusedSelectionsAsync()
    {
        foreach (var (root, selected) in selections.ToArray())
        {
            if (path.StartsWith(root + "/", StringComparison.Ordinal) || folder?.Root.StartsWith(root + "/", StringComparison.Ordinal) == true) continue;
            LocalDocumentPath.ForgetSelected(root);
            await selected.DisposeAsync();
            if (Directory.Exists(root)) Directory.Delete(root, true);
            selections.Remove(root);
        }
    }
}
