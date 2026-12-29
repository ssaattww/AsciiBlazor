using AsciiBlazor.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Drive Blazor's rendered click handlers. No browser, native file picker or actual credential here.
#pragma warning disable BL0006
internal sealed class ExportActions(IServiceProvider services, ILoggerFactory logger) : Renderer(services, logger)
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
    protected override void HandleException(Exception exception) => throw exception;
    protected override Task UpdateDisplayAsync(in RenderBatch _) => Task.CompletedTask;

    internal static async Task RunAsync()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new ExportActions(services, services.GetRequiredService<ILoggerFactory>());
        var folder = Directory.CreateTempSubdirectory("AsciiBlazor-ExportForm-");
        try
        {
            foreach (bool warn in new[] { true, false })
                await renderer.Dispatcher.InvokeAsync(() => renderer.VerifyAsync(folder.FullName, warn));
        }
        finally { folder.Delete(true); }
        Console.WriteLine("PASS: export confirmation distinguishes private-risk and public snapshots, cancellation writes nothing, confirmation writes only the rendered document.");
    }

    private async Task VerifyAsync(string directory, bool warn)
    {
        string file = Path.Combine(directory, warn ? "private.adoc" : "public.adoc");
        string dest = Path.ChangeExtension(file, ".html");
        var result = warn ? await PrivateGitHubScenarios.ReadFixtureAsync() : (Excerpt: "公開の行", Warning: false);
        string html = "<html><body><pre>" + System.Net.WebUtility.HtmlEncode(result.Excerpt) + "</pre></body></html>";
        await File.WriteAllTextAsync(file, "= 原文");
        var id = AssignRootComponentId(new HtmlExport());
        await RenderRootComponentAsync(id, ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            ["DocumentPath"] = file, ["Html"] = html, ["RequiresWarning"] = result.Warning
        }));
        async Task Click(string label)
        {
            var tree = GetCurrentRenderTreeFrames(id);
            for (int i = 0; i < tree.Count; i++)
            {
                var item = tree.Array[i];
                if (item.FrameType != RenderTreeFrameType.Element || item.ElementName != "button") continue;
                var button = tree.Array[(i + 1)..(i + item.ElementSubtreeLength)];
                if (button.Any(f => (f.FrameType == RenderTreeFrameType.Text && f.TextContent == label) ||
                    (f.FrameType == RenderTreeFrameType.Markup && f.MarkupContent == label)))
                {
                    var handler = button.Single(f => f.FrameType == RenderTreeFrameType.Attribute && f.AttributeName == "onclick");
                    await DispatchEventAsync(handler.AttributeEventHandlerId, null!, new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
                    return;
                }
            }
            throw new Exception("Expected export button: " + label);
        }
        await Click("HTML として保存");
        var frames = GetCurrentRenderTreeFrames(id);
        bool warning = frames.Array.Take(frames.Count).Any(f =>
            f.FrameType == RenderTreeFrameType.Markup && f.MarkupContent.Contains("非公開リポジトリ") ||
            f.FrameType == RenderTreeFrameType.Text && f.TextContent.Contains("非公開リポジトリ"));
        if (warning != warn || File.Exists(dest)) throw new Exception("Confirmation warning/output is incorrect.");
        await Click("保存を取り消す");
        if (File.Exists(dest)) throw new Exception("Cancel wrote a file.");
        await Click("HTML として保存");
        await Click("この場所に HTML を保存");
        var saved = await File.ReadAllTextAsync(dest);
        if (saved != html || saved.Contains("fixture_access_only") || saved.Contains("tag::") || await File.ReadAllTextAsync(file) != "= 原文")
            throw new Exception("Export changed the rendered content or source.");
        RemoveRootComponent(id);
    }
}
