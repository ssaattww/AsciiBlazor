using System.Net;
using System.Text;
using System.Text.Json;
using AsciiBlazor.Preview;

internal static class PrivateGitHubScenarios
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Link = "https://github.com/example/limited/blob/main/folder/source.cs#L2";
    private const string Active = "fixture_access_only";
    private const string Revoked = "fixture_expired_only";

    internal static async Task<(string Excerpt, bool Warning)> ReadFixtureAsync()
    {
        using var client = new HttpClient(new PrivateContent());
        var api = new GitHubQuotes(client, owner => Task.FromResult(new GitHubAccess(owner == "example" ? Active : null)));
        var doc = new DocumentQuotes("unused", api);
        var excerpt = await doc.ReadAsync(await api.PinAsync(Link, ""));
        Require(excerpt == "<sample>" && !excerpt.Contains(Active));
        return (excerpt, doc.RequiresExportWarning);
    }

    internal static async Task RunAsync()
    {
        var stub = new PrivateContent();
        using var client = new HttpClient(stub);
        string? saved = Active;
        var api = new GitHubQuotes(client, owner => Task.FromResult(new GitHubAccess(owner == "example" ? saved : null)));
        var view = new DocumentQuotes("unused", api);
        var quote = await api.PinAsync(Link, "");
        Require(quote.Target == $"https://raw.githubusercontent.com/example/limited/{A}/folder/source.cs");
        Require(await view.ReadAsync(quote) == "<sample>");
        Require(view.RequiresExportWarning);
        Require(await view.ReadAsync(await api.PinAsync(Link, "tag=private")) == "<sample>");
        Require(!DocumentAppend.Block(quote, "").Contains(Active));

        foreach (var unsafeTarget in new[] { quote.Target + "?token=" + Active, quote.Target.Replace("https://", "https://" + Active + "@") })
            CheckSafe(await view.ReadAsync(quote with { Target = unsafeTarget }), "外部引用");
        saved = Revoked;
        CheckSafe(await view.ReadAsync(quote), "認証に失敗");
        try { await api.PinAsync(Link, ""); throw new Exception("A revoked token resolved a private ref."); }
        catch (InvalidDataException ex) { CheckSafe(ex.Message, "認証に失敗"); }
        saved = null;
        CheckSafe(await view.ReadAsync(quote), "閲覧権限");
        saved = Active;
        foreach (var (status, expected) in new[] { (HttpStatusCode.Redirect,"HTTP 302"), (HttpStatusCode.Forbidden,"閲覧権限"), (HttpStatusCode.NotFound,"閲覧権限") })
        {
            stub.Status = status;
            CheckSafe(await view.ReadAsync(quote), expected);
        }
        stub.Status = HttpStatusCode.OK;
        stub.Size = 1024 * 1024 + 1;
        CheckSafe(await view.ReadAsync(quote), "上限");
        stub.Size = null;
        stub.Broken = true;
        CheckSafe(await view.ReadAsync(quote), "応答から");
        stub.Broken = false;
        var calls = stub.Calls;
        foreach (var target in new[] { "https://example.org/code", "https://api.github.com/repos/example/limited", quote.Target.Replace("https:", "http:"), quote.Target.Replace("/" + A + "/", "/main/") })
        {
            try { await api.ReadPinnedAsync(target, 1024); throw new Exception("Accepted invalid quote source."); }
            catch (InvalidDataException) { }
        }
        Require(calls == stub.Calls);
        Console.WriteLine("PASS: private pinned Contents with scoped bearer; denied/expired credential, removal, redirects, limits and redacted errors.");
    }

    private static void CheckSafe(string result, string part) =>
        Require(result.Contains(part) && !result.Contains(Active) && !result.Contains(Revoked));
    private static void Require(bool ok)
    {
        if (!ok) throw new Exception("Private GitHub quote expectation failed.");
    }

    private sealed class PrivateContent : HttpMessageHandler
    {
        internal int Calls;
        internal HttpStatusCode Status = HttpStatusCode.OK;
        internal int? Size;
        internal bool Broken;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var u = request.RequestUri!;
            Require(u.Scheme == "https" && !u.AbsoluteUri.Contains(Active) && !u.AbsoluteUri.Contains(Revoked));
            if (u.Host == "raw.githubusercontent.com")
            {
                Require(request.Headers.Authorization is null);
                return Reply(HttpStatusCode.NotFound, "");
            }
            Require(u.Host == "api.github.com" && request.Headers.Authorization?.Scheme == "Bearer");
            if (request.Headers.Authorization?.Parameter != Active) return Reply(HttpStatusCode.Unauthorized, Revoked);
            if (u.PathAndQuery == "/repos/example/limited/commits/main")
                return Reply(HttpStatusCode.OK, A);
            if (u.AbsolutePath.StartsWith("/repos/example/limited/commits/"))
                return Reply(HttpStatusCode.NotFound, Active);
            Require(u.PathAndQuery == "/repos/example/limited/contents/folder/source.cs?ref=" + A);
            Require(request.Headers.Accept.Single().MediaType == "application/vnd.github.object+json");
            var data = Encoding.UTF8.GetBytes("// tag::private[]\n<sample>\n// end::private[]");
            var json = JsonSerializer.Serialize(new { type = "file", size = Size ?? data.Length, encoding = "base64", content = Convert.ToBase64String(data, Base64FormattingOptions.InsertLineBreaks) });
            return Reply(Status, Status != HttpStatusCode.OK || Broken ? Active : json);
        }
        private static Task<HttpResponseMessage> Reply(HttpStatusCode status, string body)
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent(body) };
            if (status == HttpStatusCode.Redirect) response.Headers.Location = new Uri("https://example.org/redirected");
            return Task.FromResult(response);
        }
    }
}
