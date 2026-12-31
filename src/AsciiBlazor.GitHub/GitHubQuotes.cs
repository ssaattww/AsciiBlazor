using System.Net;
using System.Text;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

using AsciiBlazor.Preview;

namespace AsciiBlazor.Plugins.GitHub;

/// <summary>GitHub のファイル URL を固定し、指定コミットからコードを取得します。</summary>
internal sealed partial class GitHubQuotes(HttpClient client, Func<string, Task<GitHubAccess>>? readAccess = null) : IQuoteSource
{
    internal static GitHubQuotes Create(Func<string, Task<GitHubAccess>>? readAccess = null) => new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
    }), readAccess);

    private Task<GitHubAccess> AccessAsync(string owner) => readAccess is null ?
        Task.FromResult(new GitHubAccess(null)) : readAccess(owner);

    public bool Handles(Uri target) => OnHost(target, "raw.githubusercontent.com");

    internal async Task<QuoteRequest> PinAsync(string input, string selection)
    {
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var url) || !OnHost(url, "github.com") ||
            url.Query is not ("" or "?plain=1") || !TryParts(url, out var parts) ||
            parts.Length < 5 || parts[2] != "blob")
            throw new InvalidDataException("GitHub のファイル URL（/blob/版/ファイル）を指定してください。");
        var anchor = Anchor().Match(url.Fragment);
        if (url.Fragment.Length != 0 && !anchor.Success)
            throw new InvalidDataException("行リンクは #L7 または #L7-L12 の形式で指定してください。");
        if (selection.Length == 0 && anchor.Success)
            selection = "lines=" + anchor.Groups[1].Value +
                        (anchor.Groups[2].Success ? ".." + anchor.Groups[2].Value : "");
        if (!Selection().IsMatch(selection))
            throw new InvalidDataException("引用範囲を lines=7、lines=7..12、tag=名前、tags=名前;名前 で指定してください。");

        var repo = string.Join("/", parts.Take(2).Select(Uri.EscapeDataString));
        var (sha, fileStart) = Sha().IsMatch(parts[3]) ? (parts[3], 4) : await ResolveAsync(repo, parts);
        var file = string.Join("/", parts[fileStart..].Select(Uri.EscapeDataString));
        var fields = selection.Split('=', 2);
        return new($"https://raw.githubusercontent.com/{repo}/{sha.ToLowerInvariant()}/{file}", fields[0], fields[1]);
    }

    // URL ではブランチ名にもファイル名にも / が入る。最も長く一致した参照を使用する。
    private async Task<(string Sha, int FileStart)> ResolveAsync(string repo, string[] parts)
    {
        var access = await AccessAsync(parts[0]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(access.Changed);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        for (var split = parts.Length - 1; split >= 4; split--)
        {
            var name = Uri.EscapeDataString(string.Join("/", parts[3..split]));
            using var request = ApiRequest($"repos/{repo}/commits/{name}", "application/vnd.github.sha", access.Token);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity) continue;
            Check(response);
            var sha = Encoding.ASCII.GetString(await LimitedAsync(response, 80, timeout.Token)).Trim();
            if (!Sha().IsMatch(sha)) throw new InvalidDataException("GitHub の応答からコミット SHA を確定できません。");
            timeout.Token.ThrowIfCancellationRequested();
            return (sha, split);
        }
        throw new InvalidDataException("指定した版が見つかりません。版名とリポジトリの閲覧権限を確認してください。");
    }

    public async Task<byte[]> ReadPinnedAsync(string target, int limit) =>
        (await ReadForPreviewAsync(target, limit)).Bytes;

    public async Task<QuoteContent> ReadForPreviewAsync(string target, int limit)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var url) || !OnHost(url, "raw.githubusercontent.com") ||
            url.Query.Length != 0 || url.Fragment.Length != 0 || !TryParts(url, out var parts) ||
            parts.Length < 4 || !Sha().IsMatch(parts[2]))
            throw QuoteReadDiagnostic.Create("GitHub の完全なコミット SHA を含む固定 URL を指定してください。");
        var access = await AccessAsync(parts[0]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(access.Changed);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var token = access.Token;
        if (token is not null)
        {
            var repo = string.Join("/", parts[..2].Select(Uri.EscapeDataString));
            var file = string.Join("/", parts[3..].Select(Uri.EscapeDataString));
            using var request = ApiRequest($"repos/{repo}/contents/{file}?ref={parts[2]}", "application/vnd.github.object+json", token);
            using var content = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            Check(content);
            // Contents API の Base64 は改行入り。メタデータを含む応答にも受信上限を設ける。
            var body = await LimitedAsync(content, 2 * limit + 32 * 1024, timeout.Token);
            try
            {
                using var json = JsonDocument.Parse(body);
                var root = json.RootElement;
                if (root.GetProperty("type").GetString() != "file" || root.TryGetProperty("submodule_git_url", out _))
                    throw QuoteReadDiagnostic.Create("引用元には単一のファイルを指定してください。");
                var size = root.GetProperty("size").GetInt64();
                if (size < 0 || size > limit) throw TooLarge();
                if (root.GetProperty("encoding").GetString() != "base64") throw InvalidContent();
                var bytes = Convert.FromBase64String(root.GetProperty("content").GetString() ?? throw InvalidContent());
                if (bytes.Length != size) throw InvalidContent();
                timeout.Token.ThrowIfCancellationRequested();
                return new(bytes, RequiresExportWarning: true);
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            { throw InvalidContent(); }
        }

        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Check(response);
        var publicBytes = await LimitedAsync(response, limit, timeout.Token);
        timeout.Token.ThrowIfCancellationRequested();
        return new(publicBytes, RequiresExportWarning: false);
    }

    private static async Task<byte[]> LimitedAsync(HttpResponseMessage response, int limit, CancellationToken cancel)
    {
        if (response.Content.Headers.ContentLength > limit) throw TooLarge();
        using var stream = await response.Content.ReadAsStreamAsync(cancel);
        using var memory = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - (int)memory.Length + 1)), cancel)) > 0)
        {
            if (count > limit - memory.Length) throw TooLarge();
            memory.Write(buffer, 0, count);
        }
        return memory.ToArray();
    }

    private static HttpRequestMessage ApiRequest(string route, string accept, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/{route}");
        request.Headers.UserAgent.ParseAdd("AsciiBlazor/0.1");
        request.Headers.Accept.ParseAdd(accept);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    private static InvalidDataException InvalidContent() => QuoteReadDiagnostic.Create("GitHub の応答からファイルを読み取れません。");
    private static InvalidDataException TooLarge() => QuoteReadDiagnostic.Create("GitHub の応答が読み取り上限を超えています。");
    private static void Check(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.OK) return;
        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "GitHub の認証に失敗しました。設定画面でトークンを確認してください。",
            HttpStatusCode.NotFound => "固定したコミットのファイルが見つかりません。ファイル名と閲覧権限を確認してください。",
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests => "GitHub の閲覧権限または取得回数の制限を確認してください。",
            _ => $"GitHub から取得できません（HTTP {(int)response.StatusCode}）。"
        };
        throw QuoteReadDiagnostic.Create(message);
    }

    private static bool OnHost(Uri url, string host) =>
        url.Scheme == Uri.UriSchemeHttps && url.Host == host && url.IsDefaultPort && url.UserInfo.Length == 0;

    private static bool TryParts(Uri url, out string[] parts)
    {
        parts = url.AbsolutePath[1..].Split('/').Select(Uri.UnescapeDataString).ToArray();
        return parts.Length is >= 2 and <= 64 && parts.All(p => p.Length > 0 && p is not ("." or "..") &&
            !p.Any(c => c == '/' || c == '\\' || char.IsControl(c))) &&
            RepoPart().IsMatch(parts[0]) && RepoPart().IsMatch(parts[1]);
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+\z")]
    private static partial Regex RepoPart();
    [GeneratedRegex(@"\A[0-9a-fA-F]{40}\z")]
    private static partial Regex Sha();
    [GeneratedRegex(@"\A#L([1-9][0-9]*)(?:-L([1-9][0-9]*))?\z")]
    private static partial Regex Anchor();
    [GeneratedRegex(@"\A(?:lines=[1-9][0-9]*(?:\.\.[1-9][0-9]*)?|tag=[\w.-]+|tags=[\w.-]+(?:;[\w.-]+)*)\z")]
    private static partial Regex Selection();
}
