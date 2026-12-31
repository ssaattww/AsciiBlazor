using System.Net;
using System.Text;
using System.Text.Json;
using AsciiBlazor.Preview;

internal static class OwnerCredentialScenarios
{
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private sealed class MemoryStore : IPluginSecretStore
    {
        internal const string Legacy = "github-read-token";
        internal const string Marker = "fixture_old_secret";
        internal readonly Dictionary<string, string> Values = new() { [Legacy] = Marker, ["other-plugin-token"] = "other" };
        internal readonly List<string> Operations = [];
        internal bool FailLegacyRemoval = true;
        public Task<string?> GetAsync(string key)
        {
            Operations.Add("get:" + key);
            return Task.FromResult(Values.GetValueOrDefault(key));
        }
        public Task SetAsync(string key, string value)
        {
            Operations.Add("set:" + key);
            Values[key] = value;
            return Task.CompletedTask;
        }
        public void Remove(string key)
        {
            Operations.Add("remove:" + key);
            if (key == Legacy && FailLegacyRemoval) throw new IOException(Marker);
            Values.Remove(key);
        }
    }
    private sealed class Transport : HttpMessageHandler
    {
        internal readonly Dictionary<string,string> Expected = new(StringComparer.OrdinalIgnoreCase);
        internal bool WrongOwner;
        internal TaskCompletionSource? Started, Release;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken cancel)
        {
            var url = req.RequestUri!;
            var path = url.AbsolutePath.Trim('/').Split('/');
            var raw = url.Host == "raw.githubusercontent.com";
            Verify(raw || url.Host == "api.github.com");
            var owner = raw ? path[0] : path[1];
            var token = Expected.GetValueOrDefault(owner);
            Verify(!Expected.Values.Any(v => url.AbsoluteUri.Contains(v)));
            Verify(raw ? req.Headers.Authorization is null && token is null :
                req.Headers.Authorization?.Parameter == token);
            if (Started is not null) { Started.TrySetResult(); await Release!.Task; }
            var name = WrongOwner ? "other/project" : owner + "/project";
            var content = "// tag::part[]\nexample line\n// end::part[]";
            string body;
            if (raw) body = content;
            else if (path.Contains("commits")) body = Sha;
            else if (path[0] == "users") body = JsonSerializer.Serialize(new[] { new { full_name = name } });
            else if (path.Contains("branches") || path.Contains("tags")) body = JsonSerializer.Serialize(new[] { new { name = "main", commit = new { sha = Sha } } });
            else if (path.Contains("trees")) body = JsonSerializer.Serialize(new { truncated = false, tree = new[] { new { path = "sample.cs", mode = "100644", sha = Sha } } });
            else if (path.Contains("contents")) body = JsonSerializer.Serialize(new { type = "file", size = Encoding.UTF8.GetByteCount(content), encoding = "base64", content = Convert.ToBase64String(Encoding.UTF8.GetBytes(content)) });
            else body = JsonSerializer.Serialize(new { full_name = name });
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }
    }

    private static void Verify(bool condition)
    {
        if (!condition) throw new Exception("Owner-scoped GitHub fixture expectation failed.");
    }

    internal static async Task RunAsync()
    {
        var store = new MemoryStore();
        GitHubCredential StartPlugin()
        {
            var first = store.Operations.Count;
            using var diagnostics = new StringWriter();
            using var listener = new System.Diagnostics.TextWriterTraceListener(diagnostics);
            System.Diagnostics.Trace.Listeners.Add(listener);
            try
            {
                var credential = new GitHubCredential(store);
                listener.Flush();
                Verify(!diagnostics.ToString().Contains(MemoryStore.Marker));
                Verify(store.Operations.Skip(first).SequenceEqual(["remove:" + MemoryStore.Legacy]));
                return credential;
            }
            finally { System.Diagnostics.Trace.Listeners.Remove(listener); }
        }
        var settings = StartPlugin();
        var handler = new Transport();
        using var http = new HttpClient(handler);
        var a = "fixture_" + Guid.NewGuid().ToString("N");
        var b = "fixture_" + Guid.NewGuid().ToString("N");
        var a2 = "fixture_" + Guid.NewGuid().ToString("N");
        await settings.SetAsync("Alpha", a); await settings.SetAsync("beta", b);
        handler.Expected["alpha"] = a; handler.Expected["beta"] = b;
        settings = StartPlugin(); // Failed cleanup still permits registered and anonymous quotations.
        Verify((await settings.OwnersAsync()).SequenceEqual(["alpha", "beta"]));
        var git = new GitHubQuotes(http, settings.AccessAsync);
        async Task Check(string owner)
        {
            var repo = (await git.RepositoriesAsync(owner, 1)).Items.Single();
            Verify((await git.RepositoriesAsync(repo, 1)).Items.Single() == repo);
            var rev = (await git.RevisionsAsync(repo, false, 1)).Items.Single();
            var path = (await git.FolderAsync(repo, rev.Sha)).Entries.Single().Name;
            var tag = GitHubQuotes.FromSelection(repo, rev.Sha, path, "tag=part");
            var pinned = await git.PinAsync($"https://github.com/{repo}/blob/main/{path}#L2", "");
            var doc = new DocumentQuotes("unused", git);
            Verify(await doc.ReadAsync(pinned) == "example line" && await doc.ReadAsync(tag) == "example line");
            Verify(doc.RequiresExportWarning == handler.Expected.ContainsKey(owner));
            var text = DocumentAppend.Block(pinned, "") + DocumentAppend.Block(tag, "");
            Verify(!new[]{a,b,a2}.Any(text.Contains));
        }
        await Check("ALphA"); await Check("Beta"); await Check("unregistered");
        Verify(store.Values[MemoryStore.Legacy] == MemoryStore.Marker);
        var retained = store.Values.Where(kv => kv.Key != MemoryStore.Legacy).ToDictionary();
        store.FailLegacyRemoval = false;
        foreach (var restart in new[] { 1, 2 })
        {
            settings = StartPlugin();
            git = new GitHubQuotes(http, settings.AccessAsync);
            Verify(!store.Values.ContainsKey(MemoryStore.Legacy) &&
                store.Values.Count == retained.Count && retained.All(kv => store.Values.GetValueOrDefault(kv.Key) == kv.Value));
            await Check("alpha"); await Check("beta"); await Check("unregistered");
        }
        handler.WrongOwner = true;
        try { await git.RepositoriesAsync("alpha", 1); throw new Exception("Cross-owner result accepted."); }
        catch (InvalidDataException) { }
        handler.WrongOwner = false;
        // Rotation while the old response is outstanding: it must not become preview content.
        handler.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = git.ReadForPreviewAsync($"https://raw.githubusercontent.com/alpha/project/{Sha}/sample.cs", 4096);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await settings.SetAsync("ALPHA", a2);
        handler.Expected["alpha"] = a2; handler.Release.SetResult();
        try { await pending; throw new Exception("Stale private response returned."); }
        catch (OperationCanceledException) { }
        handler.Started = null;
        await Check("alpha"); await Check("beta");
        await settings.RemoveAsync("aLpha"); handler.Expected.Remove("alpha");
        await Check("alpha"); await Check("beta");
        Verify((await new GitHubCredential(store).OwnersAsync()).SequenceEqual(["beta"]));
        Verify(!store.Operations.Contains("get:" + MemoryStore.Legacy) && !store.Operations.Contains("set:" + MemoryStore.Legacy));
        Verify(store.Values["other-plugin-token"] == "other");
        Console.WriteLine("PASS: legacy cleanup retries after failure; no old value read, exposed or copied; both owner and anonymous quotes survive both restarts.");
        Console.WriteLine("PASS: two owners, case variants, public fallback, restart, rotation, stale response, deletion and pinned range/tag/API isolation.");
    }
}
