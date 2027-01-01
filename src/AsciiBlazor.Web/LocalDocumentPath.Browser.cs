using Microsoft.JSInterop;

namespace AsciiBlazor.Preview;

internal static partial class LocalDocumentPath
{
    private sealed record FileHandle(IJSObjectReference Selection, int Index, long Size);
    private static readonly Dictionary<string, FileHandle> selected = new(StringComparer.Ordinal);
    internal static void RegisterSelected(string path, IJSObjectReference selection, int index, long size) =>
        selected.Add(path, new(selection, index, size));

    internal static void ForgetSelected(string root)
    {
        foreach (var path in selected.Keys.Where(p => p.StartsWith(root + "/", StringComparison.Ordinal)).ToArray())
            selected.Remove(path);
    }

    static partial void OpenSelected(string path, long limit, ref Task<Stream>? stream)
    {
        if (!selected.TryGetValue(path, out var file)) throw new FileNotFoundException();
        if (file.Size > limit) throw new InvalidDataException($"ファイルの上限（{limit / 1024 / 1024} MiB）を超えています。");
        stream = ReadAsync(file);
    }

    private static async Task<Stream> ReadAsync(FileHandle file) =>
        new MemoryStream(await file.Selection.InvokeAsync<byte[]>("bytes", file.Index), writable: false);
}
