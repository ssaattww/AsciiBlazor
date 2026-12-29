using System.Text;

namespace AsciiBlazor.Preview;

internal static class DocumentExport
{
    // 一時ファイルを同じディレクトリに書き切ってから置換し、失敗時は元の出力を保つ。
    internal static async Task SaveAsync(string documentPath, string destination, string html, bool overwrite)
    {
        if (!Path.IsPathFullyQualified(destination) || destination.StartsWith(@"\\") ||
            !string.Equals(Path.GetExtension(destination), ".html", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("保存先はローカルの絶対パスで、拡張子 .html を指定してください。");
        var full = Path.GetFullPath(destination);
        var root = Path.GetPathRoot(full)!;
        if (full.Equals(Path.GetFullPath(documentPath), StringComparison.OrdinalIgnoreCase) ||
            full[root.Length..].Split(Path.DirectorySeparatorChar).Any(LocalDocumentPath.InvalidSegment) ||
            new DriveInfo(root).DriveType == DriveType.Network)
            throw new InvalidDataException("元の文書と異なるローカル HTML ファイルを指定してください。");
        var directory = Path.GetDirectoryName(full)!;
        if (LocalDocumentPath.HasLink(directory) || (File.Exists(full) && LocalDocumentPath.HasLink(full)))
            throw new InvalidDataException("リンクを経由しない保存先を指定してください。");
        if (!overwrite && File.Exists(full))
            throw new InvalidDataException("同名のファイルがあります。保存先を変えるか、上書きを選んでください。");

        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        var owned = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                await writer.WriteAsync(html);
            }
            File.Move(temporary, full, overwrite);
            owned = false;
        }
        finally { if (owned) File.Delete(temporary); }
    }
}
