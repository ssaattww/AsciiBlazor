using System.Text;
using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

internal static class DiagramChecks
{
    internal static void Run(string? artifact)
    {
        const string id = "AsciiBlazor.Diagrams";
        const string source = "flowchart LR\nA[受付] --> B{確認}\nB -->|はい| C[処理]";
        var manifest = Path.Combine(AppContext.BaseDirectory, "plugins", "enabled.txt");
        File.WriteAllText(manifest, id);
        var loaded = Load(AppContext.BaseDirectory);
        string Render(string text, bool supported = true) => DiagramRendering.Render([new(text, supported)], loaded)[0];
        var result = Render(source);
        const string prefix = "data:image/svg+xml;base64,";
        if (!result.StartsWith(prefix)) throw new Exception("Diagram plugin could not render: " + result);
        var svg = Encoding.UTF8.GetString(Convert.FromBase64String(result[prefix.Length..]));
        if (!svg.Contains("受付") || !svg.Contains("確認") || !svg.Contains("処理") || !svg.Contains("<path"))
            throw new Exception("The rendered graph does not contain all nodes and edges.");
        if (Render("sequenceDiagram\nA->>B: hello").StartsWith(prefix) ||
            Render("flowchart LR\ninclude::https://example.invalid/diagram[]").StartsWith(prefix) ||
            Render(source, false).StartsWith(prefix) ||
            Render("flowchart LR\n" + new string('a', 16384)).StartsWith(prefix))
            throw new Exception("An out-of-scope diagram was rendered.");
        var block = "[mermaid]\n----\ngraph TD\nA[One] --> B[Two]\n----";
        var originals = Enumerable.Repeat(block, 17).ToArray();
        var document = "= Test\r\n\r\n" + string.Join("\r\n\r\n", originals.Select(b => b.ReplaceLineEndings("\r\n")));
        var slots = originals.Select((b, i) => new VisualSlot(2 + i * 6, "", b, Kind: "range", Count: 5)).ToArray();
        var view = new VisualDocument("", slots, 0, 2);
        var changed = block.Replace("One", "Change");
        var edits = new[] { new VisualTextEdit(slots[0].Line, "Removed diagram.", Operation: "range"),
            new VisualTextEdit(slots[^1].Line, changed, Operation: "range") };
        var sites = slots.Skip(1).Select((slot,i) => new DiagramRendering.LiveSite(i, 0, slot.Line, 0,
            i == 15 ? changed : block, 0, 0)).ToArray();
        var placement = DiagramRendering.Place(document, view, edits, sites);
        var expected = "= Test\n\n" + string.Join("\n\n", new[] { "Removed diagram." }.Concat(originals.Skip(1).Take(15)).Append(changed));
        if(placement.Source.ReplaceLineEndings("\n") != expected ||
            !placement.Locations.SequenceEqual(Enumerable.Range(0, 16).Select(i => (int?)(4 + i * 6))))
            throw new Exception("Whole-source diagram placement differs for repeated diagrams: " + string.Join(",", placement.Locations));
        var all = Enumerable.Repeat(new DiagramRendering.Input(source, true), 17).ToArray();
        var capped = DiagramRendering.Render(all, loaded);
        if(capped.Count(value => value.StartsWith(prefix)) != 16 || !capped[^1].Contains("16件"))
            throw new Exception("Document diagram count cap failed.");
        var bytes = DiagramRendering.Render(all.Take(6).ToArray(), [new LargeSvg()]);
        if(bytes.Take(5).Any(value=>!value.StartsWith(prefix)) || !bytes[^1].Contains("4 MiB"))
            throw new Exception("Aggregate output limit is not enforced in document order.");
        Console.WriteLine("PASS: repeated authored blocks rebase by actual source location, 17th diagram is capped, aggregate 4 MiB output cap is enforced.");
        if(artifact is not null) File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(artifact))!, "diagram-result.json"), System.Text.Json.JsonSerializer.Serialize(new { source, result }));
        File.WriteAllText(manifest, "");
        if (DiagramRendering.Render([new(source, true)], Load(AppContext.BaseDirectory))[0].StartsWith(prefix))
            throw new Exception("Disabled diagram plugin rendered.");
        var missing = Directory.CreateTempSubdirectory("AsciiBlazor-MissingDiagram-");
        try
        {
            Directory.CreateDirectory(Path.Combine(missing.FullName, "plugins"));
            File.WriteAllText(Path.Combine(missing.FullName, "plugins", "enabled.txt"), id);
            if (DiagramRendering.Render([new(source, true)], Load(missing.FullName))[0].StartsWith(prefix))
                throw new Exception("Missing diagram plugin rendered.");
        }
        finally { missing.Delete(true); }
        Console.WriteLine("PASS: independent Mermaid DLL renders Japanese flowchart, rejects unsupported/reference/oversized input; disabled and missing DLL preserve a diagnostic.");
    }

    private sealed class LargeSvg : IDiagramRenderer
    {
        public string? RenderSvg(string format, string source) =>
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1\" height=\"1\"><text>" + new string('x', 800_000) + "</text></svg>";
    }

    private static IReadOnlyList<IDiagramRenderer> Load(string path)
    {
        var services = new ServiceCollection();
        InstalledQuotePlugins.Register(services, path);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IReadOnlyList<IDiagramRenderer>>();
    }
}
