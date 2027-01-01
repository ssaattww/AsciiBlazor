using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

/// <summary>変換エンジンが解釈した引用先と、指定された引用範囲の属性です。</summary>
public sealed record ParsedQuoteRequest(string Target, Dictionary<string, string?> Attributes)
{
    internal QuoteRequest ToQuoteRequest()
    {
        var selectors = new[] { "lines", "tag", "tags" }.Where(Attributes.ContainsKey).ToArray();
        return selectors.Length == 1
            ? new(Target, selectors[0], Attributes[selectors[0]] ?? "")
            : new(Target, "", "");
    }
}

/// <summary>選択した文書の近くにあるソースを読み、指定された行だけを表示用に返します。</summary>
internal sealed partial class DocumentQuotes(string documentPath, params IQuoteSource[] sources)
{
    private const int MiB = 1024 * 1024;
    internal const int DocumentLimit = 4 * MiB;
    internal int Remaining { get; private set; } = DocumentLimit;

    internal DocumentQuotes(string path, IQuoteSource[] providers, int available) : this(path, providers)
        => Remaining = Math.Clamp(available, 0, DocumentLimit);
    internal bool RequiresExportWarning { get; private set; }

    internal sealed record PreviewResult(string Text, string? Extension, bool Succeeded);

    internal async Task<string> ReadAsync(QuoteRequest request) => (await ReadPreviewAsync(request)).Text;

    internal async Task<PreviewResult> ReadPreviewAsync(QuoteRequest request, bool requireExternal = false)
    {
        if (requireExternal) return Success(await ReadExternalAsync(request), request.Target);
        var external = request.Target.Contains("://", StringComparison.Ordinal);
        PreviewResult Error(string reason) => new($"［{(external ? "外部引用" : request.Target)}: {reason}］", null, false);
        try
        {
            if (request.Selector is not ("lines" or "tag" or "tags"))
                return Error("lines、tag、tags のいずれか一つで引用範囲を指定してください。");
            if (external) return Success(await ReadExternalAsync(request), request.Target);
            var directory = Path.GetDirectoryName(documentPath);
            var relative = request.Target.Replace('\\', '/');
            var parts = relative.Split('/');
            if (directory is null || !Path.IsPathFullyQualified(documentPath) ||
                documentPath.StartsWith(@"\\") || (!OperatingSystem.IsBrowser() && new DriveInfo(Path.GetPathRoot(documentPath)!).DriveType == DriveType.Network) ||
                relative.StartsWith('/') || relative.Contains(':') || parts.Any(LocalDocumentPath.InvalidSegment))
                return Error("ローカルの相対パスを指定してください。");

            if (!IsWithinQuoteScope(directory, parts))
                return Error("引用元は文書フォルダ内または隣の src フォルダに置いてください。");
            var full = Path.GetFullPath(relative, directory);
            if (LocalDocumentPath.HasLink(directory) || LocalDocumentPath.HasLink(full))
                return Error("リンクを経由しない文書・引用元を指定してください。");

            await using var stream = await LocalDocumentPath.OpenReadAsync(full, MiB);
            if (stream.Length > MiB || stream.Length > Remaining)
                return Error("引用元は1ファイル1 MiB、1文書の合計4 MiBまでです。");
            var bytes = new byte[(int)stream.Length];
            Remaining -= bytes.Length;
            await stream.ReadExactlyAsync(bytes);
            return Success(Decode(bytes, request), request.Target);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        { return Error("引用元が見つかりません。"); }
        catch (HttpRequestException) { return Error("引用元に接続できません。"); }
        catch (OperationCanceledException) { return Error("引用元の取得がタイムアウトしました。"); }
        catch (DecoderFallbackException) { return Error("UTF-8 のテキストを指定してください。"); }
        catch (InvalidDataException ex) { return Error(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return Error("ファイルの場所と読み取り権限を確認してください。"); }
    }

    private static PreviewResult Success(string text, string target)
    {
        var path = target.Contains("://", StringComparison.Ordinal)
            ? new Uri(target).AbsolutePath : target.Replace('\\', '/');
        var extension = Path.GetExtension(path);
        var hint = extension.Length is >= 2 and <= 12 && extension.AsSpan(1).ToArray().All(char.IsAsciiLetterOrDigit)
            ? extension.ToLowerInvariant() : null;
        return new(text, hint, true);
    }

    internal async Task<string> ReadExternalAsync(QuoteRequest request)
    {
        if (!Uri.TryCreate(request.Target, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || request.Selector is not ("lines" or "tag" or "tags"))
            throw new InvalidDataException("引用元の HTTPS URL と範囲を確認してください。");
        var limit = Math.Min(MiB, Remaining);
        QuoteContent content;
        try
        {
            var source = sources.FirstOrDefault(s => s.Handles(uri))
                ?? throw QuoteReadDiagnostic.Create("この引用元に対応するプラグインを登録してください。");
            content = await source.ReadForPreviewAsync(request.Target, limit);
        }
        catch (InvalidDataException ex) when (ex.InnerException is QuoteReadDiagnostic diagnostic)
        { throw new InvalidDataException(diagnostic.Message); }
        catch (Exception ex) when (ex is not (OperationCanceledException or HttpRequestException))
        { throw new InvalidDataException("引用プラグインからファイルを取得できません。"); }
        if (content?.Bytes is not { } bytes || bytes.Length > limit)
            throw new InvalidDataException("引用元は1ファイル1 MiB、1文書の合計4 MiBまでです。");
        Remaining -= bytes.Length;
        var excerpt = Decode(bytes, request);
        RequiresExportWarning |= content.RequiresExportWarning;
        return excerpt;
    }

    private static string Decode(byte[] bytes, QuoteRequest request)
    {
        var text = new UTF8Encoding(false, true).GetString(bytes).TrimStart((char)0xFEFF);
        if (text.Contains((char)0)) throw new InvalidDataException("UTF-8 のテキストを指定してください。");
        return Select(text, request);
    }

    // 文書フォルダの外への移動は、親にある src への移動を一度だけ許可する。
    internal static bool IsWithinQuoteScope(string directory, string[] parts)
    {
        var sibling = parts.Length >= 3 && parts[0] == ".." && parts[1] == "src" &&
            Path.GetDirectoryName(directory) is not null;
        return !parts.Skip(sibling ? 2 : 0).Contains("..");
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

/// <summary>現在の引用を原文の順序で評価し、同一指定の取得結果を共有します。</summary>
internal sealed class LiveQuoteReads(string path, IQuoteSource[] sources, LiveQuoteReads.Entry?[] entries)
{
    internal sealed record Entry(QuoteRequest Request, DocumentQuotes.PreviewResult Preview, int Bytes, bool Warn);
    private readonly SemaphoreSlim gate = new(1, 1);
    private int externalReads;
    private Entry? lastRead;
    internal bool MayContainPrivate => externalReads > 0 || lastRead?.Warn == true || entries.Any(e => e?.Warn == true);

    internal async Task<DocumentQuotes.PreviewResult?[]?> RefreshAsync(
        IReadOnlyDictionary<int, QuoteRequest?> changes, Func<bool> current)
    {
        if (entries.Length > 64 || changes.Keys.Any(i => (uint)i >= (uint)entries.Length) || !current()) return null;
        var external = changes.Values.Any(r => r?.Target.Contains("://", StringComparison.Ordinal) == true) || entries.Any(e => e?.Request.Target.Contains("://", StringComparison.Ordinal) == true);
        if (external) externalReads++;
        try
        {
            await gate.WaitAsync();
            try
            {
                if (!current()) return null;
                var next = new Entry?[entries.Length];
                var available = DocumentQuotes.DocumentLimit;
                var previousAvailable = available;
                for (var i = 0; i < entries.Length; i++)
                {
                    var prior = entries[i];
                    var request = changes.TryGetValue(i, out var changed) ? changed : prior?.Request;
                    var priorBudget = previousAvailable;
                    previousAvailable -= prior?.Bytes ?? 0;
                    if (request is null) continue;
                    bool Reusable(Entry? e) => e?.Request == request && e.Preview.Succeeded && e.Bytes <= available;
                    var existing = Reusable(prior) ? prior :
                        Reusable(lastRead) ? lastRead : next.FirstOrDefault(Reusable) ?? entries.FirstOrDefault(Reusable);
                    // An unchanged failure can be retained while its budget is unchanged;
                    // removing an earlier citation can allow a previously refused read.
                    if (existing is null && prior?.Request == request && !prior.Preview.Succeeded && priorBudget == available)
                        existing = prior;
                    if (existing is null)
                    {
                        var reader = new DocumentQuotes(path, sources, available);
                        var preview = await reader.ReadPreviewAsync(request);
                        existing = new(request, preview, available - reader.Remaining, reader.RequiresExportWarning);
                        lastRead = existing;
                    }
                    if (!current()) return null;
                    next[i] = existing;
                    available -= existing.Bytes;
                }
                if (!current()) return null;
                Array.Copy(next, entries, next.Length);
                return entries.Select(e => e?.Preview).ToArray();
            }
            finally { gate.Release(); }
        }
        finally { if (external) externalReads--; }
    }
}
