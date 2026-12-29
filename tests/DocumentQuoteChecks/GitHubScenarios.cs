using System.Net;
using System.Text;
using AsciiBlazor.Preview;

internal static class GitHubScenarios
{
    private const string ShaA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ShaB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string Link = "https://github.com/ssaattww/AsciiBlazor/blob/main/src/AsciiBlazor/MainPage.xaml.cs";
    private const string Raw = "https://raw.githubusercontent.com/ssaattww/AsciiBlazor/";
    private const string FilePath = "src/AsciiBlazor/MainPage.xaml.cs";

    internal static async Task RunAsync()
    {
        await PrivateGitHubScenarios.RunAsync();
        var transport = new Versions();
        using var http = new HttpClient(transport);
        var git = new GitHubQuotes(http);
        var quote = await git.PinAsync(Link + "#L7", "");
        Equal(new QuoteRequest(Raw + ShaA + "/" + FilePath, "lines", "7"), quote);
        var doc = new DocumentQuotes("not-used-for-remote", git);
        Equal("    public MainPage()", await doc.ReadAsync(quote));
        Equal(false, doc.RequiresExportWarning);
        var range = await git.PinAsync(Link.Replace("blob/main/", "blob/feature/quotes/") + "?plain=1#L7-L12", "");
        Equal(quote with { Value = "7..12" }, range);
        Equal("    public MainPage()\n8\n9\n10\n11\n12", await doc.ReadAsync(range));

        var count = transport.ApiCalls;
        var pinned = await git.PinAsync(Link.Replace("/main/", "/" + ShaA + "/"), "tag=sample");
        Equal("// before", await doc.ReadAsync(pinned));
        Equal(count, transport.ApiCalls);
        Equal("// before", await doc.ReadAsync(await git.PinAsync(Link, "tags=sample;sample")));
        var original = "\uFEFF= 設計書\r\n\r\n本文。\r\n";
        var suffix = DocumentAppend.Block(quote, original);
        Equal("\r\n\r\n[source]\r\n----\r\ninclude::" + Raw + ShaA + "/" + FilePath + "[lines=7]\r\n----\r\n", suffix);
        var dir = Directory.CreateTempSubdirectory("AsciiBlazor-GitHub-");
        try
        {
            var file = Path.Combine(dir.FullName, "図.adoc");
            await File.WriteAllTextAsync(file, original, new UTF8Encoding(false));
            await DocumentAppend.SaveAsync(file, original, suffix);
            Equal(original + suffix, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file)));
            try { await DocumentAppend.SaveAsync(file, original, suffix); throw new Exception("Concurrent change ignored."); }
            catch (InvalidDataException) { }
            Equal(original + suffix, Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file)));
        }
        finally { dir.Delete(recursive: true); }

        count = transport.ApiCalls;
        transport.Main = ShaB;
        Equal("    public MainPage()", await new DocumentQuotes("unused", git).ReadAsync(quote));
        Equal(count, transport.ApiCalls);
        Equal("changed main", await doc.ReadAsync(await git.PinAsync(Link + "#L7", "")));
        transport.MissingA = true;
        count = transport.ApiCalls;
        if (!(await doc.ReadAsync(quote)).Contains("固定したコミットのファイルが見つかりません")) throw new Exception("Missing pinned source.");
        Equal(count, transport.ApiCalls);
        transport.MissingA = false;
        var redirect = await doc.ReadAsync(quote with { Target = Raw + ShaA + "/redirect" });
        if (!redirect.Contains("HTTP 302")) throw new Exception("Redirect should be an error.");
        var tooLarge = await doc.ReadAsync(quote with { Target = Raw + ShaA + "/large" });
        if (!tooLarge.Contains("上限")) throw new Exception("Size must be bounded.");
        var networkCount = transport.Total;
        foreach (var bad in new[] { "https://example.org/file", "https://name@github.com/o/r/blob/main/file#L7",
                     Link + "?token=fixture-only#L7", Link + "#L0", Link + "#L7-L" })
        {
            try { await git.PinAsync(bad, ""); throw new Exception("Accepted invalid URL."); } catch (InvalidDataException) { }
        }
        var unpinned = await doc.ReadAsync(quote with { Target = Raw + "main/" + FilePath });
        if (!unpinned.Contains("完全なコミット SHA")) throw new Exception("Pinned SHA required.");
        Equal(networkCount, transport.Total);
        Console.WriteLine("PASS: GitHub URL pin, single/range/tag, slash ref, changing main, guarded append, pinned-only reopen and errors.");
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}.");
    }

    private sealed class Versions : HttpMessageHandler
    {
        internal string Main = ShaA;
        internal bool MissingA;
        internal int ApiCalls, Total;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var uri = request.RequestUri!;
            Total++;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            if (uri.Host == "api.github.com")
            {
                ApiCalls++;
                if (request.Headers.Accept.Single().MediaType != "application/vnd.github.sha") throw new Exception("Wrong media type.");
                var sha = path switch
                {
                    "/repos/ssaattww/AsciiBlazor/commits/main" => Main,
                    "/repos/ssaattww/AsciiBlazor/commits/feature/quotes" => ShaA,
                    _ => null
                };
                return Reply(sha is null ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.OK, sha ?? "");
            }
            Equal("raw.githubusercontent.com", uri.Host);
            if (path.EndsWith("/redirect")) return Reply(HttpStatusCode.Redirect, "");
            if (path.EndsWith("/large")) return Reply(HttpStatusCode.OK, new string('x', 1024 * 1024 + 1));
            if (path.Contains("/" + ShaA + "/") && MissingA) return Reply(HttpStatusCode.NotFound, "");
            var seventh = path.Contains("/" + ShaA + "/") ? "    public MainPage()" : "changed main";
            return Reply(HttpStatusCode.OK, "// tag::sample[]\n// before\n// end::sample[]\n4\n5\n6\n" + seventh + "\n8\n9\n10\n11\n12");
        }
        private static Task<HttpResponseMessage> Reply(HttpStatusCode status, string body) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
