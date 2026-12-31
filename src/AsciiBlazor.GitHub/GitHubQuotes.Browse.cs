using System.Text.Json;
using AsciiBlazor.Preview;

namespace AsciiBlazor.Plugins.GitHub;

internal sealed partial class GitHubQuotes
{
    internal const int PageSize = 10;
    internal sealed record Page<T>(T[] Items, bool HasNext);
    internal sealed record Revision(string Name, string Sha);
    internal sealed record Entry(string Name, bool Directory, string ObjectId);
    internal sealed record Folder(Entry[] Entries, bool Truncated);

    internal async Task<Page<string>> RepositoriesAsync(string input, int page)
    {
        var parts = input.Trim().Split('/');
        if (parts.Length is not (1 or 2) || !parts.All(ValidRepoPart))
            throw new InvalidDataException("所有者または 所有者/リポジトリ を入力してください。");
        var owner = Uri.EscapeDataString(parts[0]);
        if (parts.Length == 2)
        {
            var name = await JsonAsync($"repos/{owner}/{Uri.EscapeDataString(parts[1])}", root => Repository(root, parts[0]));
            return new([name], false);
        }
        return await ListAsync($"users/{owner}/repos", page, item => Repository(item, parts[0]));
    }

    internal Task<Page<Revision>> RevisionsAsync(string repository, bool tags, int page) =>
        ListAsync($"repos/{Repo(repository)}/{(tags ? "tags" : "branches")}", page, item =>
            new Revision(item.GetProperty("name").GetString() ?? throw InvalidContent(),
                FullSha(item.GetProperty("commit").GetProperty("sha").GetString())));

    internal Task<Folder> FolderAsync(string repository, string objectId) =>
        JsonAsync($"repos/{Repo(repository)}/git/trees/{FullSha(objectId)}", root =>
        {
            var entries = new List<Entry>();
            foreach (var item in root.GetProperty("tree").EnumerateArray())
            {
                var mode = item.GetProperty("mode").GetString();
                if (mode is not ("040000" or "100644" or "100755")) continue;
                var name = item.GetProperty("path").GetString();
                if (!ValidSegment(name)) continue;
                entries.Add(new(name!, mode == "040000", FullSha(item.GetProperty("sha").GetString())));
            }
            return new Folder(entries.OrderByDescending(e => e.Directory).ThenBy(e => e.Name, StringComparer.Ordinal).ToArray(),
                root.GetProperty("truncated").GetBoolean());
        });

    internal static QuoteRequest FromSelection(string repository, string sha, string path, string selection)
    {
        var parts = path.Split('/');
        if (parts.Length > 61 || !parts.All(ValidSegment))
            throw new InvalidDataException("リポジトリ内のファイルパスを指定してください。");
        if (!Selection().IsMatch(selection)) throw new InvalidDataException("lines=7、lines=7..12、tag=名前 または tags=名前;名前 を指定してください。");
        var fields = selection.Split('=', 2);
        return new($"https://raw.githubusercontent.com/{Repo(repository)}/{FullSha(sha)}/{string.Join("/", parts.Select(Uri.EscapeDataString))}", fields[0], fields[1]);
    }

    internal static string FullSha(string? sha) => sha is not null && Sha().IsMatch(sha) ? sha.ToLowerInvariant() :
        throw new InvalidDataException("40桁のコミット SHA を指定してください。");

    private static bool ValidSegment(string? value) => !string.IsNullOrEmpty(value) && value is not ("." or "..") &&
        !value.Any(c => c is '/' or '\\' || char.IsControl(c));

    private static bool ValidRepoPart(string value) => ValidSegment(value) && RepoPart().IsMatch(value);

    private static string Repository(JsonElement item, string owner)
    {
        var full = Repo(item.GetProperty("full_name").GetString() ?? "");
        if (!full.Split('/')[0].Equals(owner, StringComparison.OrdinalIgnoreCase)) throw InvalidContent();
        return full;
    }

    private static string Repo(string name)
    {
        var parts = name.Split('/');
        if (parts.Length != 2 || !parts.All(ValidRepoPart)) throw new InvalidDataException("リポジトリの所有者と名前を確認してください。");
        return string.Join("/", parts.Select(Uri.EscapeDataString));
    }

    private Task<Page<T>> ListAsync<T>(string route, int page, Func<JsonElement, T> parse)
    {
        if (page <= 0) throw new InvalidDataException("一覧のページ番号を確認してください。");
        return JsonAsync($"{route}?per_page={PageSize}&page={page}", root =>
        {
            var items = root.EnumerateArray().Select(parse).ToArray();
            return new Page<T>(items, items.Length == PageSize);
        });
    }

    private async Task<T> JsonAsync<T>(string route, Func<JsonElement, T> parse)
    {
        // Only internally built /repos/{owner}/... or /users/{owner}/repos routes enter here.
        var access = await AccessAsync(route.Split('/')[1]);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(access.Changed);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = ApiRequest(route, "application/vnd.github+json", access.Token);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        Check(response);
        var body = await LimitedAsync(response, 4 * 1024 * 1024, timeout.Token);
        try
        {
            using var json = JsonDocument.Parse(body);
            var value = parse(json.RootElement);
            timeout.Token.ThrowIfCancellationRequested();
            return value;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException)
        { throw InvalidContent(); }
    }
}
