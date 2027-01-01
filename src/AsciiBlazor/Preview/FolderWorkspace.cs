namespace AsciiBlazor.Preview;

internal enum EntryKind { Directory, Document, Image }
internal sealed record WorkspaceEntry(string Name, string RelativePath, EntryKind Kind);

// List one directory at a time; opening the root never walks through nested projects.
internal sealed class FolderWorkspace
{
    internal string Root { get; }

    internal FolderWorkspace(string root)
    {
        if (!Path.IsPathFullyQualified(root) || root.StartsWith(@"\\") ||
            (!OperatingSystem.IsBrowser() && new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network))
            throw new InvalidDataException("ローカルドライブ上のフォルダを選択してください。");
        Root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    internal string Resolve(string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Contains('\\') || relative.Contains(':') ||
            relative.Length != 0 && relative.Split('/').Any(s => s is "." or ".." || LocalDocumentPath.InvalidSegment(s)))
            throw new InvalidDataException("選択したフォルダ内の項目を指定してください。");
        var full = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        if (LocalDocumentPath.HasLink(full))
            throw new InvalidDataException("リンクを経由しない項目を選択してください。");
        return full;
    }

    internal IReadOnlyList<WorkspaceEntry> List(string directory)
    {
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System | FileAttributes.Hidden,
            IgnoreInaccessible = false };
        var entries = new List<WorkspaceEntry>();
        foreach (var file in new DirectoryInfo(Resolve(directory)).EnumerateFileSystemInfos("*", options))
        {
            var kind = file.Attributes.HasFlag(FileAttributes.Directory) ? EntryKind.Directory
                : file.Extension.Equals(".adoc", StringComparison.OrdinalIgnoreCase) ? EntryKind.Document
                : DocumentImages.MimeType(file.Extension) is not null ? EntryKind.Image : (EntryKind?)null;
            if (kind is not null && !LocalDocumentPath.InvalidSegment(file.Name))
                entries.Add(new(file.Name, directory.Length == 0 ? file.Name : directory + "/" + file.Name, kind.Value));
        }
        return entries.OrderBy(x => x.Kind != EntryKind.Directory).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
