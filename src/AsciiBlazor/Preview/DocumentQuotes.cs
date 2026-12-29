using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

internal sealed record QuoteRequest(string Target, string Selector, string Value);

/// <summary>選択した文書の近くにあるソースを読み、指定された行だけを表示用に返します。</summary>
internal sealed partial class DocumentQuotes(string documentPath)
{
    private const int MiB = 1024 * 1024;
    private int remaining = 4 * MiB;

    internal async Task<string> ReadAsync(QuoteRequest request)
    {
        string Error(string reason) => $"［{request.Target}: {reason}］";
        try
        {
            if (request.Selector is not ("lines" or "tag" or "tags"))
                return Error("lines、tag、tags のいずれか一つで引用範囲を指定してください。");
            var directory = Path.GetDirectoryName(documentPath);
            var relative = request.Target.Replace('\\', '/');
            var parts = relative.Split('/');
            if (directory is null || !Path.IsPathFullyQualified(documentPath) ||
                documentPath.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(documentPath)!).DriveType == DriveType.Network ||
                relative.StartsWith('/') || relative.Contains(':') || parts.Any(DocumentImages.InvalidSegment))
                return Error("ローカルの相対パスを指定してください。");

            // 文書の隣の src だけは ../src/ を許す。より上のフォルダやリンクへは移動しない。
            var sibling = parts.Length >= 3 && parts[0] == ".." && parts[1] == "src" &&
                Directory.GetParent(directory)?.Parent != null;
            if (parts.Skip(sibling ? 2 : 0).Any(p => p != "." && p.StartsWith('.')))
                return Error("引用元は文書フォルダ内または隣の src フォルダに置いてください。");
            var full = Path.GetFullPath(relative, directory);
            var ancestors = new Stack<string>();
            for (string? p = full; p != null; p = Path.GetDirectoryName(p)) ancestors.Push(p);
            foreach (var p in ancestors)
                if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                    return Error("リンクを経由しないファイルを指定してください。");
            for (string? p = directory; p != null; p = Path.GetDirectoryName(p))
                if (File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                    return Error("リンクを経由しない文書を選んでください。");

            await using var stream = File.OpenRead(full);
            if (stream.Length > MiB || stream.Length > remaining)
                return Error("引用元は1ファイル1 MiB、1文書の合計4 MiBまでです。");
            var bytes = new byte[(int)stream.Length];
            remaining -= bytes.Length;
            await stream.ReadExactlyAsync(bytes);
            var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            if (text.Contains('\0')) return Error("UTF-8 のテキストを指定してください。");
            return Select(text, request);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        { return Error("引用元が見つかりません。"); }
        catch (DecoderFallbackException) { return Error("UTF-8 のテキストを指定してください。"); }
        catch (InvalidDataException ex) { return Error(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return Error("ファイルの場所と読み取り権限を確認してください。"); }
    }

    private static string Select(string text, QuoteRequest request)
    {
        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) lines.Add(line);
        if (request.Selector == "lines")
        {
            var range = request.Value.Split("..", StringSplitOptions.None);
            if (range.Length > 2 ||
                !int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out var first) ||
                !int.TryParse(range[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var last) ||
                first < 1 || last < first || last > lines.Count)
                throw new InvalidDataException($"行範囲 {request.Value} を表示できません（全{lines.Count}行）。");
            return string.Join("\n", lines.GetRange(first - 1, last - first + 1));
        }

        var names = request.Selector == "tags" ? request.Value.Split(';') : [request.Value];
        if (names.Any(n => string.IsNullOrWhiteSpace(n) || n.Any(char.IsWhiteSpace) || n.Contains(';')))
            throw new InvalidDataException("タグ名を指定してください。");
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var active = new Dictionary<string, int>(StringComparer.Ordinal);
        var selected = new List<string>();
        foreach (var line in lines)
        {
            var marker = TagMarker().Match(line);
            if (!marker.Success)
            {
                if (active.Count > 0) selected.Add(line);
                continue;
            }
            var name = marker.Groups[2].Value;
            if (!wanted.Contains(name)) continue;
            active.TryGetValue(name, out var depth);
            if (marker.Groups[1].Value == "tag")
            {
                found.Add(name);
                active[name] = depth + 1;
            }
            else if (depth == 0) throw new InvalidDataException($"タグ {name} の開始位置が見つかりません。");
            else if (depth == 1) active.Remove(name);
            else active[name] = depth - 1;
        }
        if (active.Count > 0) throw new InvalidDataException($"タグ {active.Keys.First()} の終了位置が見つかりません。");
        if (names.FirstOrDefault(n => !found.Contains(n)) is { } missing)
            throw new InvalidDataException($"タグ {missing} が見つかりません。");
        return string.Join("\n", selected);
    }

    [GeneratedRegex(@"\b(tag|end)::(\S+?)\[\](?:$| )", RegexOptions.NonBacktracking)]
    private static partial Regex TagMarker();
}
