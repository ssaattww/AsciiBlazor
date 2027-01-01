namespace AsciiBlazor.Preview;

/// <summary>ローカル文書の参照で、Windows の特殊名とリンクを確認します。</summary>
internal static partial class LocalDocumentPath
{
    // Native documents use the filesystem. The browser supplies only files explicitly selected by the user.
    static partial void OpenSelected(string path, long limit, ref Task<Stream>? stream);
    internal static Task<Stream> OpenReadAsync(string path, long limit)
    {
        Task<Stream>? selected = null;
        OpenSelected(path, limit, ref selected);
        return selected ?? Task.FromResult<Stream>(File.OpenRead(path));
    }

    internal static bool HasLink(string fullPath)
    {
        var parts = new Stack<string>();
        for (string? part = fullPath; part != null; part = Path.GetDirectoryName(part)) parts.Push(part);
        foreach (var part in parts)
            if (File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint)) return true;
        return false;
    }

    internal static bool InvalidSegment(string segment)
    {
        if (segment is "." or "..") return false;
        if (segment.Length == 0 || segment.EndsWith(' ') || segment.EndsWith('.') ||
            segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return true;
        var name = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return name is "CON" or "NUL" or "PRN" or "AUX" or "CONIN$" or "CONOUT$" ||
            name.Length == 4 && (name.StartsWith("COM") || name.StartsWith("LPT")) && "0123456789¹²³".Contains(name[3]);
    }
}
