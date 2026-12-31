namespace AsciiBlazor.Preview;

/// <summary>起動時に指定された文書を初回表示に引き渡します。</summary>
internal sealed class StartupDocument
{
    private (string? Path, string? Error) pending;

    internal StartupDocument(string[] arguments, string workingDirectory)
    {
        if (arguments.Length == 0) return;
        if (arguments.Length != 1)
        {
            pending.Error = "起動時に指定できる文書は1つです。使用例: AsciiBlazor.exe \"C:\\docs\\sample.adoc\"";
            return;
        }

        try
        {
            var path = arguments[0];
            if (string.IsNullOrWhiteSpace(path) || !string.Equals(System.IO.Path.GetExtension(path), ".adoc", StringComparison.OrdinalIgnoreCase))
            {
                pending.Error = "起動時には拡張子 .adoc の文書を指定してください。";
                return;
            }
            var fullPath = System.IO.Path.GetFullPath(path, workingDirectory);
            if (OperatingSystem.IsWindows() && (fullPath.StartsWith(@"\\.\", StringComparison.Ordinal) ||
                fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ||
                fullPath[System.IO.Path.GetPathRoot(fullPath)!.Length..].Split(System.IO.Path.DirectorySeparatorChar).Any(LocalDocumentPath.InvalidSegment)))
            {
                pending.Error = "起動時の文書パスが正しくありません。";
                return;
            }
            pending.Path = fullPath;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            pending.Error = "起動時の文書パスが正しくありません。";
        }
    }

    internal (string? Path, string? Error) Take()
    {
        var request = pending;
        pending = default;
        return request;
    }
}
