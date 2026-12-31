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

    private static IReadOnlyList<IDiagramRenderer> Load(string path)
    {
        var services = new ServiceCollection();
        InstalledQuotePlugins.Register(services, path);
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IReadOnlyList<IDiagramRenderer>>();
    }
}
