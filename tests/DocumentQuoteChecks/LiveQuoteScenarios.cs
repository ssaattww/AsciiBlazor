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
        var localRange = await live.ReadAsync(0, local with { Value = "2..4" }, () => true);
        Require(localRange is { Succeeded:true } && localRange.Text.Split('\n').Length == 3, "real relative file");
        var a = new QuoteRequest($"https://raw.githubusercontent.com/public-owner/source/{sha}/A.cs", "lines", "2..3");
        var b = a with { Target = a.Target.Replace("public-owner", "private-owner") };
        var generation = 1;
        var expired = live.ReadAsync(0, a, () => generation == 1);
        await http.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        generation++;
        var skipped = live.ReadAsync(0, b, () => generation == 2);
        generation++;
        var newest = live.ReadAsync(0, a, () => generation == 3);
        http.Release.SetResult();
        await Task.WhenAll(expired, skipped, newest).WaitAsync(TimeSpan.FromSeconds(5));
        Require(expired.Result is null && skipped.Result is null && newest.Result?.Text == "two\nthree" &&
            http.PublicCalls == 1 && http.PrivateCalls == 0 && !live.MayContainPrivate, "A→B→A, one in-flight read");
        Require((await live.ReadAsync(1, a, () => true))?.Text == "two\nthree" && http.PublicCalls == 1, "identical second quote");
        Require((await live.ReadAsync(0, b, () => true))?.Text == "PRIVATE-TWO\nPRIVATE-THREE" && live.MayContainPrivate, "Owner-only credential");
        var calls = http.PrivateCalls + http.PublicCalls;
        Require((await live.ReadAsync(0, b with { Target = b.Target.Replace(sha, "main") }, () => true)) is { Succeeded:false } && calls == http.PrivateCalls + http.PublicCalls, "unpinned ref");
        Require((await live.ReadAsync(0, local with { Target = "../../unavailable.cs" }, () => true)) is { Succeeded:false }, "outside local scope");
        Require((await live.ReadAsync(0, local with { Target = "nonexistent.cs" }, () => true))?.Text.Contains("見つかりません") == true, "missing file");
        var bounded = new LiveQuoteReads(path, [github], [entry,entry with { Bytes = DocumentQuotes.DocumentLimit - 1 }]);
        Require((await bounded.ReadAsync(0, a, () => true)) is { Succeeded:false }, "4 MiB shared");
        var full = new LiveQuoteReads(path, [github], Enumerable.Repeat(entry, 64).ToArray());
        Require((await full.ReadAsync(63, local, () => true))?.Succeeded == true && await full.ReadAsync(64, a, () => true) is null, "64 occupied slots, replace last only");
        Require(await full.ReadAsync(0, a, () => false) is null, "document changed");
        Console.WriteLine("PASS: live citations: local, public and Owner-specific fixed SHA, pending A→B→A, dedup, detached document, missing/blocked, shared 64/4MiB.");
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
