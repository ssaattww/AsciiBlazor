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
            !a.Contains("tok-comment") || !a.Contains("tok-number") || a.Contains("<tag>")) throw new Exception("Missing colors or escaping.");
        if (!Show(new(source, "unknown", null, "2;999..2147483647;3..2;0;huge")).Contains("class=\"code-mark\"></span>"))
            throw new Exception("Blank marker without a supported language.");
        if (CodeColoring.Paint(new(source, "text", "sample.cs"), loaded) != null ||
            CodeColoring.Paint(new(source, null, null), loaded) != null) throw new Exception("Unknown language or ambiguous source was guessed.");
        var targets = new[] { "local.cs", "https://raw.githubusercontent.com/a/b/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/src/sample.cs" };
        foreach (var target in targets) if (!Show(new("return 42;", null, target)).Contains("tok-keyword")) throw new Exception("Plain source quote: " + target);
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
                local = Show(new("public record Reading;", null, targets[0], "1")),
                git = Show(new("return 42;", null, targets[1])), plainMark }));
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

    private sealed class BadRanges : ICodeHighlighter
    {
        public IReadOnlyList<CodeToken>? Highlight(CodeListing listing) => [new(0,int.MaxValue,CodeTokenKind.Keyword)];
    }
}
