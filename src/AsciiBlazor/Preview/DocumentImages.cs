using System.Xml;

namespace AsciiBlazor.Preview;

/// <summary>選択した文書のフォルダを基準に、プレビューへ渡す画像データを読み取ります。</summary>
internal sealed class DocumentImages(string documentPath)
{
    private const int MiB = 1024 * 1024;
    private int remaining = 24 * MiB;
    internal HashSet<string> SmallEditableFigures { get; } = [];

    // 画像の取得結果は、この文書の変換中だけ使う。元文書に書かれた URL を WebView に渡さない。
    internal async Task<string> ReadAsync(string reference)
    {
        try
        {
            var path = Uri.UnescapeDataString(reference).Replace('\\', '/');
            if (path.StartsWith('/') || path.Contains(':') || path.Length == 0 ||
                path.Split('/').Any(LocalDocumentPath.InvalidSegment))
                return "文書フォルダを基準とするローカルの相対パスを指定してください。";
            var mime = MimeType(Path.GetExtension(path));
            if (mime is null) return "対応形式は SVG・PNG・JPEG です。";
            if (!Path.IsPathFullyQualified(documentPath) || documentPath.StartsWith(@"\\") ||
                (!OperatingSystem.IsBrowser() && new DriveInfo(Path.GetPathRoot(documentPath)!).DriveType == DriveType.Network))
                return "ローカルドライブ上の文書から画像を開いてください。";

            var directory = Path.GetDirectoryName(documentPath)!;
            var full = Path.GetFullPath(path, directory);
            var relative = Path.GetRelativePath(directory, full);
            if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative))
                return "画像は選択した文書のフォルダ内に置いてください。";
            if (LocalDocumentPath.HasLink(full))
                return "リンクを経由しないローカルの画像を指定してください。";

            await using var stream = await LocalDocumentPath.OpenReadAsync(full, 8 * MiB);
            if (stream.Length > 8 * MiB) return "画像の上限（8 MiB）を超えています。";
            if (stream.Length > remaining) return "文書の画像合計が上限（24 MiB）を超えています。";
            var bytes = new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes);
            remaining -= bytes.Length;
            if (!MatchesFormat(mime, bytes)) return "画像の内容が拡張子と一致しません。";
            if (EditableDiagramSvg.Supports(path))
            {
                bytes = EditableDiagramSvg.Presentation(bytes, out var needsEditHandle);
                if (needsEditHandle) SmallEditableFigures.Add(reference);
            }
            return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return "画像ファイルが見つかりません。";
        }
        catch (Exception ex) when (ex is XmlException or System.Text.DecoderFallbackException) { return "編集可能SVGの形式を確認してください。"; }
        catch (InvalidDataException ex) { return ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or FormatException)
        {
            return "ファイルの場所と読み取り権限を確認してください。";
        }
    }

    internal static string? MimeType(string extension) => extension.ToLowerInvariant() switch
        {
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => null
        };

    private static bool MatchesFormat(string mime, byte[] bytes)
    {
        if (mime == "image/png") return bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]);
        if (mime == "image/jpeg") return bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[255, 216, 255]);
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "svg" && reader.NamespaceURI == "http://www.w3.org/2000/svg";
        }
        catch (XmlException) { return false; }
    }
}
