namespace AsciiBlazor.Preview;

/// <summary>ローカル文書の参照で、Windows の特殊名とリンクを確認します。</summary>
internal static class LocalDocumentPath
{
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
