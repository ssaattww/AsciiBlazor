using System.Text.Json;
using AsciiBlazor.Preview;

internal static class SourceRegionChecks
{
    internal static void Run(string? verificationPath)
    {
        const string example = "Title\r\n\r\n= Heading\rbody\n// note\n----\ncode\n----\r\n\r\nend";
        var actual = SourceRegions.Partition(example);
        int[][] expected = [[0,1],[2,4],[4,5],[5,8],[9,10]];
        if (!actual.SelectMany(x=>x).SequenceEqual(expected.SelectMany(x=>x)))
            throw new InvalidOperationException("Mixed physical line endings or fence boundaries changed.");
        if (verificationPath is null) return;
        var catalog = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"element-catalog.adoc"));
        var tokens = new[] { "", " ", "\uFEFF", "\u0085", "\u2028", "\u2029", "\u00a0", "// hidden", "[a]", "[a\u2028b]", "[a\u2029b]",
            ":test: value", ": x: value", "ifdef::a[]", "ifndef::a[]", "ifeval::[]", "endif::[]", "toc::[]", "include::file[]", ".title",
            ". heading", "--", "----", "____", "....", "****", "====", "++++", "////", "|===", "!===", ",===", ":===", "= title",
            "== title", "====== title", "======= title", "paragraph", "* item", "\titem" };
        var corpus = string.Join("\n", tokens.SelectMany((a,i)=>tokens.SelectMany((b,j)=>new[]{a,b,tokens[(i+j)%tokens.Length],""})));
        var cases = new[] { catalog, corpus, example }.Select(source=>new { source, units=SourceRegions.Partition(source) });
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(verificationPath))!, "source-regions.json"),
            JsonSerializer.Serialize(cases, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Console.WriteLine("PASS: managed source regions, mixed CR/LF, and parser parity fixture generated.");
    }
}
