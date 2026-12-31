using System.Net;
using System.Text;
using System.Text.Json;
using AsciiBlazor.Preview;

internal static class BrowserScenarios
{
    private const string Sha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string Subtree = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    internal static async Task RunAsync()
    {
        foreach (var credential in new string?[] { null, "fixture_only" })
        {
            using var http = new HttpClient(new Catalog(credential));
            var git = new GitHubQuotes(http, owner => Task.FromResult(new GitHubAccess(owner == "tester" ? credential : null)));
            var first = await git.RepositoriesAsync("tester", 1);
            var next = await git.RepositoriesAsync("tester", 2);
            var exact = await git.RepositoriesAsync("tester/example", 1);
            if (!first.HasNext || first.Items.Length != 10 || next.HasNext || next.Items.Single() != exact.Items.Single())
                throw new Exception("Second page and exact repository selection disagree.");
            string repo = exact.Items[0];
            var branches = await git.RevisionsAsync(repo, false, 1);
            var tags = await git.RevisionsAsync(repo, true, 1);
            if (branches.Items.Single() != new GitHubQuotes.Revision("feature/quotes", Sha) || tags.Items.Single().Sha != Sha)
                throw new Exception("Selected version must pin its listed hash.");
            var folder = await git.FolderAsync(repo, Sha);
            if (folder.Entries.Length != 1 || !folder.Entries[0].Directory) throw new Exception("Unexpected file or symlink.");
            var child = await git.FolderAsync(repo, folder.Entries[0].ObjectId);
            var target = GitHubQuotes.FromSelection(repo, Sha, folder.Entries[0].Name + "/" + child.Entries.Single().Name, "tag=test");
            if (!child.Truncated || target.Target != $"https://raw.githubusercontent.com/tester/example/{Sha}/src/My%20File.cs")
                throw new Exception("Incomplete folder or raw URL not represented.");
            if (await new DocumentQuotes("unused", git).ReadAsync(target) != "hello")
                throw new Exception("Selected tag must render from selected revision.");
            foreach (var path in new[] { "../file", "/file", "dir//file" })
                try { GitHubQuotes.FromSelection(repo, Sha, path, "lines=1"); throw new Exception("Invalid path."); }
                catch (InvalidDataException) { }
        }
        Console.WriteLine("PASS: repository paging / exact private repository, slash branch and tag, fixed tree, nested path, tag selection, authenticated and public read.");
    }

    private sealed class Catalog(string? token) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken cancel)
        {
            var u = r.RequestUri!;
            var text = "// tag::test[]\nhello\n// end::test[]";
            if (u.Host == "raw.githubusercontent.com" && token is null && r.Headers.Authorization is null) return Reply(text);
            if (u.Host != "api.github.com" || r.Headers.Authorization?.Parameter != token)
                throw new Exception("Unexpected catalog request or authorization.");
            object payload = u.PathAndQuery switch
            {
                "/users/tester/repos?per_page=10&page=1" => Enumerable.Range(0, 10).Select(i => new { full_name = "tester/r" + i }),
                "/users/tester/repos?per_page=10&page=2" => new[] { new { full_name = "tester/example" } },
                "/repos/tester/example" => new { full_name = "tester/example" },
                "/repos/tester/example/branches?per_page=10&page=1" => new[] { new { name = "feature/quotes", commit = new { sha = Sha } } },
                "/repos/tester/example/tags?per_page=10&page=1" => new[] { new { name = "v1", commit = new { sha = Sha } } },
                "/repos/tester/example/git/trees/" + Sha => new { truncated = false, tree = new[] { new { path = "src", mode = "040000", sha = Subtree }, new { path = "link", mode = "120000", sha = Sha } } },
                "/repos/tester/example/git/trees/" + Subtree => new { truncated = true, tree = new[] { new { path = "My File.cs", mode = "100644", sha = Sha } } },
                "/repos/tester/example/contents/src/My%20File.cs?ref=" + Sha => new { type = "file", size = Encoding.UTF8.GetByteCount(text), encoding = "base64", content = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) },
                _ => throw new Exception("Unexpected fixture route: " + u.PathAndQuery)
            };
            return Reply(JsonSerializer.Serialize(payload));
        }
        private static Task<HttpResponseMessage> Reply(string body) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }
}
