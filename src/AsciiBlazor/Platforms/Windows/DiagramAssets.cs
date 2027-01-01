using AsciiBlazor.Preview;

namespace AsciiBlazor;

/// <summary>作図エディターのHTTPSリクエストを、許可したローカル資源だけに解決します。</summary>
internal sealed class DiagramAssets(string bridgeDirectory, string editorDirectory)
{
    internal const string BridgeHost = "bridge.asciiblazor.localhost", EditorHost = "editor.asciiblazor.localhost";
    internal const string BridgeUrl = "https://" + BridgeHost + "/index.html";
    private const int AssetLimit = 32 * 1024 * 1024;

    internal sealed record Response(int Status, string? Mime = null, byte[]? Bytes = null, bool Editor = false, bool Index = false)
    {
        internal bool Success => Status == 200;

        internal string Headers(string policy)
        {
            const string common = "Cache-Control: no-store\r\nX-Content-Type-Options: nosniff";
            if (!Success) return common;
            var headers = common + "\r\nContent-Type: " + Mime;
            if (Editor && Mime == "text/html; charset=utf-8")
            {
                if (string.IsNullOrWhiteSpace(policy) || policy.IndexOfAny(['\r', '\n']) >= 0)
                    throw new InvalidDataException("作図エディターの通信制限を確認してください。");
                headers += "\r\nContent-Security-Policy: " + policy;
            }
            return headers;
        }
    }

    internal Response Read(string requestUrl, string method)
    {
        if (method != "GET" || !Uri.TryCreate(requestUrl, UriKind.Absolute, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0 ||
            url.Host is not (BridgeHost or EditorHost) || requestUrl.Any(char.IsControl))
            return new(403);
        try
        {
            // Uri normalizes dot segments. Check the originally supplied path as well
            // so an explicit traversal attempt is refused rather than silently rewritten.
            var authority = requestUrl.IndexOf("://", StringComparison.Ordinal);
            var pathStart = requestUrl.IndexOfAny(['/', '\\', '?', '#'], authority + 3);
            if (authority < 0 || pathStart < 0 || requestUrl[pathStart] != '/') return new(403);
            var pathEnd = requestUrl.IndexOfAny(['?', '#'], pathStart);
            var path = requestUrl[(pathStart + 1)..(pathEnd < 0 ? requestUrl.Length : pathEnd)];
            var segments = path.Split('/').Select(Uri.UnescapeDataString).ToArray();
            if (segments.Any(segment => segment is "." or ".." || segment.IndexOfAny(['/', '\\', ':', '%', '<', '>', '"', '|', '?', '*']) >= 0 ||
                segment.Any(char.IsControl) || LocalDocumentPath.InvalidSegment(segment)))
                return new(403);

            var editor = url.Host == EditorHost;
            // The bridge serves only its entry page and script, never its policy/configuration files.
            if (!editor && (segments.Length != 1 || segments[0] is not ("index.html" or "surface.js"))) return new(403);
            var relative = Path.Combine(segments);
            var mime = Mime(relative);
            if (mime is null) return new(403);
            var directory = editor ? editorDirectory : bridgeDirectory;
            if (!Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal)) return new(403);
            var root = Path.GetFullPath(directory);
            if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(root)!).DriveType == DriveType.Network) return new(403);
            var full = Path.GetFullPath(relative, root);
            var checkedRelative = Path.GetRelativePath(root, full);
            if (checkedRelative == ".." || checkedRelative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                Path.IsPathRooted(checkedRelative)) return new(403);
            // Check ancestors before opening the leaf. An existence probe could follow a link.
            if (LocalDocumentPath.HasLink(full)) return new(403);
            using var input = File.OpenRead(full);
            if (input.Length > AssetLimit) return new(413);
            var bytes = new byte[(int)input.Length];
            input.ReadExactly(bytes);
            if (input.Length != bytes.Length) return new(404);
            return new(200, mime, bytes, editor, segments.Length == 1 && segments[0] == "index.html");
        }
        catch (UnauthorizedAccessException) { return new(403); }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or FormatException) { return new(404); }
    }

    private static string? Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".ico" => "image/x-icon",
        ".xml" => "application/xml; charset=utf-8",
        ".json" or ".map" => "application/json; charset=utf-8",
        ".txt" or ".md" or ".properties" or ".mf" => "text/plain; charset=utf-8",
        ".ttf" => "font/ttf",
        ".woff" => "font/woff",
        ".woff2" => "font/woff2",
        "" when Path.GetFileName(path) == "LICENSE" => "text/plain; charset=utf-8",
        _ => null
    };
}
