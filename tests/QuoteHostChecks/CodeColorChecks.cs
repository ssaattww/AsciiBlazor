using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

internal static class CodeColorChecks
{
    internal static async Task RunAsync(string? fixturePath)
    {
        const string id = "AsciiBlazor.SyntaxHighlighting";
        var directory = Path.Combine(AppContext.BaseDirectory, "plugins");
        var manifest = Path.Combine(directory, "enabled.txt");
        const string source = "var 絵 = \"<tag>😀\";\n\n// 日本語\nreturn 12;";
        const string changed = "var 絵 = \"<tag>😀\";\n\n// 日本語\nreturn 42;";
        var style = new CodeListing(source, "csharp", null, "10,12..13", "10");
        var disabled = Load("");
        if (disabled.Count != 0 || CodeColoring.Paint(style with { Highlight = null }, disabled) != null)
            throw new Exception("Disabling the lexical module should preserve plain text.");
        var loaded = Load(id);
        if (loaded.Count != 1 || loaded[0].GetType().Assembly.Location != Path.Combine(directory, id + ".dll"))
            throw new Exception("Not the actual dynamically installed DLL.");
        var a = Show(style);
        var b = Show(style with { Text = changed });
        if (Regex.Matches(a, "class=\"code-mark\"").Count != 3 || !a.Contains("tok-keyword") || !a.Contains("tok-string") ||
            !a.Contains("tok-comment") || !a.Contains("tok-number") || a.Contains("<tag>")) throw new Exception("Missing colors or escaping: "+a);
        if (!Show(new(source, "unknown", null, "2;999..2147483647;3..2;0;huge")).Contains("class=\"code-mark\"></span>"))
            throw new Exception("Blank marker without a supported language.");
        if (CodeColoring.Paint(new(source, "text", ".cs"), loaded) != null ||
            CodeColoring.Paint(new(source, null, null), loaded) != null) throw new Exception("Unknown language or ambiguous source was guessed.");
        var targets = new[] { ".cs", ".csx" };
        foreach (var target in targets) if (!Show(new("return 42;", null, target)).Contains("tok-keyword")) throw new Exception("Plain source quote: " + target);
        var rejected = new CodeRenderInput("［外部引用: 取得失敗］", "csharp", "1", null, [0], 0);
        var mustNotRun = new CountingHighlighter();
        if (rejected.Paint([mustNotRun], [new(false, null)]) is not { } diagnostic || mustNotRun.Calls!=0 || diagnostic.Contains("tok-") ||
            !diagnostic.Contains("code-mark")) throw new Exception("Failed quote reached lexical plugin.");
        CheckQuotePlacement();
        // The real DOM fixture supplies the unresolved (64) position for any excess quotation.
        // Use the installed module behind a counting wrapper, not a fake grammar.
        var limitText = "［引用数は1文書64件までです。］";
        var limitHints = Enumerable.Repeat<QuoteColorHint?>(new(true, ".cs"), 64).ToArray();
        var limitCases = new[] {
            new CodeRenderInput("return 42;", "csharp", "1", null, [63], 63),
            new CodeRenderInput(limitText, "csharp", "1", null, [64], 64),
            new CodeRenderInput("return 42;\n"+limitText, "csharp", "1,2", null, [63,64]),
            new CodeRenderInput("return 42;\n"+limitText, "csharp", "1,2", null, [], null)
        };
        var limitColors = new string?[limitCases.Length];
        for(var i=0;i<limitCases.Length;i++)
        {
            var counter = new CountingHighlighter(loaded[0]);
            var html = limitCases[i].Paint([counter], limitHints) ?? throw new Exception("Lost quote limit marker.");
            if(counter.Calls!=(i is 0 or 3 ? 1 : 0) || html.Contains("tok-keyword")!=(i is 0 or 3) ||
                !html.Contains("code-mark") || WebUtility.HtmlDecode(Regex.Replace(html,"<[^>]+>",""))!=limitCases[i].Text)
                throw new Exception("Quote limit color case "+i);
            limitColors[i]=html;
        }
        Console.WriteLine("PASS: actual lexical DLL calls at slot 64, rejected slot 65, mixed overflow and authored diagnostic: 1,0,0,1.");
        var failedMixed = new CodeRenderInput("return 42;\n［取得失敗］", "csharp", null, null, [0, 1]);
        var mixedDiagnostic = failedMixed.Paint(loaded, [new(true, ".cs"), new(false, null)]);
        if (mixedDiagnostic is not null) throw new Exception("A mixed failed quote reached the actual lexical module.");
        var py = Show(new("def greet(name):\n    return \"hello\" # note", "python", null));
        var json = Show(new("{\"value\":42}", null, ".json"));
        if(!py.Contains("tok-keyword")||!py.Contains("tok-string")||!py.Contains("tok-comment")||
            !json.Contains("tok-number")) throw new Exception("TextMate grammar coverage failed.");
        var missingRoot=Directory.CreateTempSubdirectory("AsciiBlazor-ColorMissing-");
        try
        {
            var missingDir=Path.Combine(missingRoot.FullName,"plugins");
            Directory.CreateDirectory(Path.Combine(missingDir,id));
            File.Copy(Path.Combine(directory,id+".dll"),Path.Combine(missingDir,id+".dll"));
            File.WriteAllText(Path.Combine(missingDir,"enabled.txt"),id);
            var services=new ServiceCollection();
            InstalledQuotePlugins.Register(services,missingRoot.FullName);
            using var provider=services.BuildServiceProvider();
            var missing=provider.GetRequiredService<IReadOnlyList<ICodeHighlighter>>();
            if(missing.Count!=0||CodeColoring.Paint(style with { Highlight=null },missing)!=null)
                throw new Exception("Missing private dependency must fall back to plain text.");
        }
        finally{if(!OperatingSystem.IsWindows())missingRoot.Delete(true);}
        var plainMark = CodeColoring.Paint(style, disabled);
        if (plainMark is null || plainMark.Contains("tok-") || !plainMark.Contains("code-mark")) throw new Exception("Marker requires a language DLL.");
        if (CodeColoring.Paint(new("abc","unknown",null,"1..2;x"), [new BadRanges()]) is not { } safe || safe.Contains("tok-"))
            throw new Exception("Malformed lexical ranges changed the marker.");
        var multiline = Show(new("/* a\r\nb\nc */", "csharp", null, "2"));
        if (Regex.Matches(multiline, "tok-comment").Count != 3 || Regex.Matches(multiline, "code-mark").Count != 1)
            throw new Exception("Multiline token/marker intersection.");
        // Round-trip the same edit returned by the browser fixture, preserving adjacent quoted sources verbatim.
        var folder = Directory.CreateTempSubdirectory("AsciiBlazor-CodeColors-");
        try
        {
            var path = Path.Combine(folder.FullName, "変更.adoc");
            const string original = "\uFEFF= 色の検証\r\n\r\n[source,csharp,start=10,highlight=\"10,12..13\"]\n----\r\nvar 絵 = \"<tag>😀\";\r\n\n// 日本語\rreturn 12;\r\n----\n\n[source]\n----\ninclude::local.cs[tag=sample]\n----\n\n[source]\n----\ninclude::https://raw.githubusercontent.com/a/b/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/src/sample.cs[lines=7]\n----";
            var encoding = new System.Text.UTF8Encoding(false, true);
            await File.WriteAllBytesAsync(path, encoding.GetBytes(original));
            var view = new VisualDocument("", [new VisualSlot(4, "", source, Kind: "code", Count: 4)], 0, 2);
            var localPath = Path.Combine(folder.FullName,"Sample.CS");
            await File.WriteAllTextAsync(localPath,"// tag::sample[]\npublic record Reading;\n// end::sample[]");
            var quotes = new DocumentQuotes(path, new FixtureSource());
            var local = await quotes.ReadPreviewAsync(new("Sample.CS","tag","sample"));
            var remote = await quotes.ReadPreviewAsync(new("https://example.test/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/Sample.CS?token=fixture_redaction_canary","lines","1"));
            if (!local.Succeeded || local.Extension!=".cs" || local.Text!="public record Reading;" ||
                !remote.Succeeded || remote.Extension!=".cs" || remote.Text!="return 42;")
                throw new Exception("Successful excerpt hints must contain only normalized extensions.");
            foreach (var request in new QuoteRequest[] {
                new("https://other.test/Sample.cs?token=fixture_redaction_canary","lines","1"),
                new("https://fixture_redaction_canary@example.test/Sample.cs","lines","1"),
                new("Sample.CS","tag","missing"),
                new("missing.cs","lines","1") })
            {
                var failure=await quotes.ReadPreviewAsync(request);
                if(failure.Succeeded||failure.Extension!=null||failure.Text.Contains("fixture_redaction_canary"))
                    throw new Exception("Failed excerpt yielded a hint or exposed a rejected URL.");
            }
            var edit = new DocumentEditBuffer(original);
            edit.AcceptVisual(ElementSyntax.ApplyLive(original, view, [new VisualTextEdit(4,changed,Operation:"code")]));
            await edit.SaveAsync(path);
            var actual = await File.ReadAllBytesAsync(path);
            if (!actual.SequenceEqual(encoding.GetBytes(original.Replace("return 12;", "return 42;"))) ||
                new DocumentEditBuffer(encoding.GetString(actual)).Text.Contains("tok-"))
                throw new Exception("Code edit failed byte-exact BOM/EOL/quote preservation.");
        }
        finally { folder.Delete(true); }

        if (fixturePath is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(fixturePath))!);
            File.WriteAllText(fixturePath, JsonSerializer.Serialize(new { source, changed, a, b,
                local = new CodeRenderInput("public record Reading;", null, "1", null, [0], 0).Paint(loaded, [new(true,targets[0])]),
                git = new CodeRenderInput("return 42;", null, null, null, [0], 0).Paint(loaded, [new(true,targets[1])]), plainMark,
                calloutText="return 12;\nreturn 42; // (1)",
                callout=Show(new("return 12;\nreturn 42; // (1)","csharp",null,"1")),
                diagnostic, mixedDiagnostic, limitText, limitColors }));
        }
        File.WriteAllText(manifest, "");
        Console.WriteLine("PASS: enabled/disabled DLL, explicit language and extension fallback, literal HTML, UTF-16, empty line, start/invalid/large ranges and multiline token boundaries.");

        IReadOnlyList<ICodeHighlighter> Load(string entries)
        {
            File.WriteAllText(manifest, entries);
            var services = new ServiceCollection();
            InstalledQuotePlugins.Register(services, AppContext.BaseDirectory);
            using var sp = services.BuildServiceProvider();
            return sp.GetRequiredService<IReadOnlyList<ICodeHighlighter>>();
        }
        string Show(CodeListing listing)
        {
            var html = CodeColoring.Paint(listing, loaded) ?? throw new Exception("No result.");
            if (WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")) != listing.Text)
                throw new Exception("Decoded highlighted text differs.");
            return html;
        }
    }

    private static void CheckQuotePlacement()
    {
        var cs = new QuoteColorHint(true, ".cs");
        var unknown = new QuoteColorHint(true, "");
        var failed = new QuoteColorHint(false, null);
        (string Name, int[]? Indices, int? Sole, QuoteColorHint?[]? Hints, string? Extension, bool Failed)[] cases =
        [
            ("no quote", null, null, null, null, false),
            ("sole extension", [0], 0, [cs], ".cs", false),
            ("sole unknown", [0], 0, [unknown], null, false),
            ("sole success without extension", [0], 0, [new(true, null)], null, false),
            ("sole failed", [0], 0, [failed], null, true),
            ("sole missing", [0], 0, [], null, true),
            ("mixed authored", [0], null, [cs], null, false),
            ("multiple success", [0,1], null, [cs,new(true,".rs")], null, false),
            ("multiple failed", [0,1], null, [cs,failed], null, true),
            ("multiple missing", [2,4], null, [cs,unknown,cs], null, true),
            ("non-first slot", [7], 7, [cs,cs,cs,cs,cs,cs,cs,new(true,".csx")], ".csx", false),
            ("slot 64", [63], 63, Enumerable.Repeat<QuoteColorHint?>(cs,64).ToArray(), ".cs", false),
            ("empty text sibling", [0], 0, [cs], ".cs", false),
            ("element child", [0], null, [cs], null, false),
            ("missing result", [0], 0, [null], null, true),
            ("negative index", [-1], -1, [cs], null, true),
            ("out of range", [64], 64, Enumerable.Repeat<QuoteColorHint?>(cs,65).ToArray(), null, true),
            ("invalid sole", [1], 0, [cs,cs], null, true),
            ("sole but no positions", [], 0, [cs], null, true),
            ("duplicate positions", [0,0], null, [cs], null, true),
            ("failed but extension present", [0], 0, [new(false,".cs")], null, true)
        ];
        foreach (var c in cases)
        {
            var plugin = new CountingHighlighter();
            var input = new CodeRenderInput("return 42;", "csharp", "1", null, c.Indices, c.Sole);
            var html = input.Paint([plugin], c.Hints);
            if (plugin.Calls != (c.Failed ? 0 : 1) || plugin.Last?.QuoteExtension != c.Extension ||
                plugin.Last is { Language: not "csharp" } || html is null || !html.Contains("code-mark") ||
                WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")) != input.Text)
                throw new Exception("Quote color placement: " + c.Name);
        }
        Console.WriteLine($"PASS: {cases.Length} quote color placement cases, explicit language, failed/missing reference and line markers.");
    }

    private sealed class FixtureSource : IQuoteSource
    {
        public bool Handles(Uri target) => target.Host=="example.test";
        public Task<byte[]> ReadPinnedAsync(string target,int limit) => Task.FromResult(System.Text.Encoding.UTF8.GetBytes("return 42;"));
    }

    private sealed class CountingHighlighter(ICodeHighlighter? actual = null) : ICodeHighlighter
    {
        internal int Calls;
        internal CodeListing? Last;
        public IReadOnlyList<CodeToken>? Highlight(CodeListing listing) { Calls++; Last=listing; return actual is null ? [] : actual.Highlight(listing); }
    }

    private sealed class BadRanges : ICodeHighlighter
    {
        public IReadOnlyList<CodeToken>? Highlight(CodeListing listing) => [new(0,int.MaxValue,CodeTokenKind.Keyword)];
    }
}
