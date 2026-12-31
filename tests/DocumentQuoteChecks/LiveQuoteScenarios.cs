using System.Net;
using System.Text;
using System.Text.Json;
using AsciiBlazor.Preview;

internal static class LiveQuoteScenarios
{
    internal static async Task RunAsync()
    {
        const string sha = "0123456789abcdef0123456789abcdef01234567";
        var http = new Replies(sha);
        using var client = new HttpClient(http);
        var github = new GitHubQuotes(client, owner => Task.FromResult(new GitHubAccess(owner == "private-owner" ? "fixture-only" : null)));
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures/a/docs/sample.adoc");
        var local = new QuoteRequest("../src/Example.cs", "lines", "1");
        var initial = new DocumentQuotes(path, github);
        var first = await initial.ReadPreviewAsync(local);
        var entry = new LiveQuoteReads.Entry(local, first, DocumentQuotes.DocumentLimit - initial.Remaining, false);
        var live = new LiveQuoteReads(path, [github], [entry, entry]);
        var localRange = await ReadAsync(live, 0, local with { Value = "2..4" }, () => true);
        Require(localRange is { Succeeded:true } && localRange.Text.Split('\n').Length == 3, "real relative file");
        var a = new QuoteRequest($"https://raw.githubusercontent.com/public-owner/source/{sha}/A.cs", "lines", "2..3");
        var b = a with { Target = a.Target.Replace("public-owner", "private-owner") };
        var generation = 1;
        var expired = ReadAsync(live, 0, a, () => generation == 1);
        await http.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        generation++;
        var skipped = ReadAsync(live, 0, b, () => generation == 2);
        generation++;
        var newest = ReadAsync(live, 0, a, () => generation == 3);
        http.Release.SetResult();
        await Task.WhenAll(expired, skipped, newest).WaitAsync(TimeSpan.FromSeconds(5));
        Require(expired.Result is null && skipped.Result is null && newest.Result?.Text == "two\nthree" &&
            http.PublicCalls == 1 && http.PrivateCalls == 0 && !live.MayContainPrivate, "A→B→A, one in-flight read");
        Require((await ReadAsync(live, 1, a, () => true))?.Text == "two\nthree" && http.PublicCalls == 1, "identical second quote");
        Require((await ReadAsync(live, 0, b, () => true))?.Text == "PRIVATE-TWO\nPRIVATE-THREE" && live.MayContainPrivate, "Owner-only credential");
        var calls = http.PrivateCalls + http.PublicCalls;
        Require((await ReadAsync(live, 0, b with { Target = b.Target.Replace(sha, "main") }, () => true)) is { Succeeded:false } && calls == http.PrivateCalls + http.PublicCalls, "unpinned ref");
        Require((await ReadAsync(live, 0, local with { Target = "../../unavailable.cs" }, () => true)) is { Succeeded:false }, "outside local scope");
        Require((await ReadAsync(live, 0, local with { Target = "nonexistent.cs" }, () => true))?.Text.Contains("見つかりません") == true, "missing file");
        await CheckBudgetAsync();
        var full = new LiveQuoteReads(path, [github], Enumerable.Repeat(entry, 64).ToArray());
        Require((await ReadAsync(full, 63, local, () => true))?.Succeeded == true && await ReadAsync(full, 64, a, () => true) is null, "64 occupied slots, replace last only");
        Require(await ReadAsync(full, 0, a, () => false) is null, "document changed");
        Console.WriteLine("PASS: live citations: local, public and Owner-specific fixed SHA, pending A→B→A, dedup, detached document, missing/blocked, shared 64/4MiB.");
    }

    private static async Task CheckBudgetAsync()
    {
        var directory = Directory.CreateTempSubdirectory("AsciiBlazor-LiveBudget-");
        try
        {
            var path = Path.Combine(directory.FullName, "sample.adoc");
            var requests = Enumerable.Range(0,5).Select(i => new QuoteRequest($"L{i}.cs","lines","1")).ToArray();
            const int MiB = 1024 * 1024;
            var reader = new DocumentQuotes(path);
            var entries = new List<LiveQuoteReads.Entry>();
            foreach (var request in requests)
            {
                var prefix = Path.GetFileNameWithoutExtension(request.Target) + "\n";
                await File.WriteAllTextAsync(Path.Combine(directory.FullName, request.Target),
                    prefix + new string('x', MiB - prefix.Length));
                var before = reader.Remaining;
                var preview = await reader.ReadPreviewAsync(request);
                entries.Add(new(request, preview, before - reader.Remaining, false));
            }
            Require(entries[4].Preview.Succeeded == false, "fifth 1MiB initially refused");
            var live = new LiveQuoteReads(path, [], [.. entries]);
            var removed = await live.RefreshAsync(new Dictionary<int,QuoteRequest?> { [0] = null }, () => true);
            Require(removed is not null && removed[0] is null && removed[4]?.Text == "L4", "removed quote frees budget");
            var restored = await live.RefreshAsync(new Dictionary<int,QuoteRequest?> { [0] = requests[0] }, () => true);
            Require(restored?[0]?.Text == "L0" && restored[4]?.Succeeded == false, "undo restores quota in source order");
            var changed = await live.RefreshAsync(new Dictionary<int,QuoteRequest?> { [0] = null, [4] = requests[4] with { Value = "1..1" } }, () => true);
            Require(changed?[0] is null && changed?[4]?.Text == "L4", "redo and changed selector");
            Require(await live.RefreshAsync(new Dictionary<int,QuoteRequest?> { [0] = requests[0] }, () => false) is null,
                "old snapshot cannot restore removed quote");
            var current = await live.RefreshAsync(new Dictionary<int,QuoteRequest?>(), () => true);
            Require(current?[0] is null && current?[4]?.Text == "L4", "current quota unchanged after expired snapshot");
        }
        finally { directory.Delete(true); }
    }

    private static async Task<DocumentQuotes.PreviewResult?> ReadAsync(LiveQuoteReads reads, int index, QuoteRequest request, Func<bool> current)
    {
        var result = await reads.RefreshAsync(new Dictionary<int,QuoteRequest?> { [index] = request }, current);
        return result?[index];
    }

    private static void Require(bool ok,string what)
    {
        if(!ok) throw new InvalidOperationException("Live quote: " + what);
    }

    private sealed class Replies(string sha) : HttpMessageHandler
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int PublicCalls, PrivateCalls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var url=request.RequestUri!;
            if(url.Host=="raw.githubusercontent.com")
            {
                Require(url.AbsolutePath=="/public-owner/source/"+sha+"/A.cs" && request.Headers.Authorization is null,"public credentials");
                PublicCalls++; Started.TrySetResult(); await Release.Task.WaitAsync(cancel);
                return new(HttpStatusCode.OK){Content=new StringContent("one\ntwo\nthree")};
            }
            Require(url.Host=="api.github.com" && url.PathAndQuery=="/repos/private-owner/source/contents/A.cs?ref="+sha &&
                request.Headers.Authorization?.Parameter=="fixture-only","private fixed SHA credentials");
            PrivateCalls++;
            var bytes=Encoding.UTF8.GetBytes("PRIVATE-ONE\nPRIVATE-TWO\nPRIVATE-THREE");
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{type="file", size=bytes.Length,encoding="base64",content=Convert.ToBase64String(bytes)}))};
        }
    }
}
