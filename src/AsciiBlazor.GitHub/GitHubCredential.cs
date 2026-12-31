using AsciiBlazor.Preview;

namespace AsciiBlazor.Plugins.GitHub;

// Class (rather than a record) so diagnostics never stringify the token.
internal sealed class GitHubAccess(string? token, CancellationToken changed = default)
{
    internal string? Token { get; } = token;
    internal CancellationToken Changed { get; } = changed;
}

internal sealed class GitHubCredential
{
    private readonly IPluginSecretStore store;

    public GitHubCredential(IPluginSecretStore store)
    {
        this.store = store;
        // The host resolves this singleton on plugin startup, even without opening Settings.
        try { store.Remove("github-read-token"); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            // OS store errors can contain sensitive details. Leave the value for the next startup.
            System.Diagnostics.Trace.TraceWarning("GitHub の旧共通トークンの削除を次回起動時に再試行します。");
        }
    }

    private const string Index = "github-owner-index-v1";
    private static string Key(string owner) => "github-owner-token-v1-" + owner;
    private readonly SemaphoreSlim gate = new(1);
    private readonly Dictionary<string, CancellationTokenSource> changes = new();

    internal static string Owner(string input)
    {
        var owner = input.Trim();
        if (owner.Length is 0 or > 39 || owner[0] == '-' || owner[^1] == '-' ||
            owner.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new InvalidDataException("GitHub のOwner名（個人またはOrganization）を入力してください。");
        return owner.ToLowerInvariant();
    }

    private async Task<T> WithStore<T>(Func<Task<T>> action)
    {
        await gate.WaitAsync();
        try { return await action(); }
        catch (Exception) { throw new InvalidDataException("Windows の資格情報を読み書きできません。"); }
        finally { gate.Release(); }
    }

    private async Task<SortedSet<string>> IndexAsync() =>
        new((await store.GetAsync(Index) ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    internal Task<string[]> OwnersAsync() => WithStore(async () =>
    {
        var owners = await IndexAsync();
        var registered = new List<string>();
        foreach (var owner in owners)
            if (await store.GetAsync(Key(owner)) is not null) registered.Add(owner);
        return registered.ToArray();
    });

    internal Task<GitHubAccess> AccessAsync(string input)
    {
        var owner = Owner(input);
        return WithStore(async () =>
        {
            if (!changes.TryGetValue(owner, out var lifetime))
                changes[owner] = lifetime = new();
            return new GitHubAccess(await store.GetAsync(Key(owner)), lifetime.Token);
        });
    }

    internal Task SetAsync(string input, string token)
    {
        var owner = Owner(input);
        if (token.Length is 0 or > 1024 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException("GitHub のアクセストークンを空白を含めずに入力してください。");
        return WithStore(async () =>
        {
            var owners = await IndexAsync();
            // Index first: failed writes never leave an undiscoverable credential.
            if (owners.Add(owner)) await store.SetAsync(Index, string.Join('\n', owners));
            await store.SetAsync(Key(owner), token);
            Revoke(owner);
            return true;
        });
    }

    internal Task RemoveAsync(string input)
    {
        var owner = Owner(input);
        return WithStore(async () =>
        {
            store.Remove(Key(owner));
            Revoke(owner);
            var owners = await IndexAsync();
            if (owners.Remove(owner)) await store.SetAsync(Index, string.Join('\n', owners));
            return true;
        });
    }

    private void Revoke(string owner)
    {
        if (changes.Remove(owner, out var lifetime)) lifetime.Cancel();
    }
}
