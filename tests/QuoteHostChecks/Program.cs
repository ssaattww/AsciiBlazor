using AsciiBlazor.Components.Pages;
using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

await PluginManagementChecks.RunAsync(Path.Combine(AppContext.BaseDirectory,"plugins"));
await ExportActions.RunAsync();
await ImageInputChecks.RunAsync();
await FilePreview.CheckOwnerSettingsAsync();
await FilePreview.CheckMetadataCloseAsync();
await FilePreview.CheckFigureTargetAsync();
await CodeColorChecks.RunAsync(args.Length > 1 ? args[1] : null);
DiagramChecks.Run(args.Length > 1 ? args[1] : null);
FormattedTableChecks.Run();
TemplateTableLayoutChecks.Run();
InlineDecorationChecks.Run();
SpanChecks.Run();
SourceRegionChecks.Run(args.Length > 1 ? args[1] : null);
if (args.Length >= 1) await InstalledPluginChecks.RunAsync(args[0]);

foreach (bool register in new[] { false, true })
{
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddSingleton<IErrorBoundaryLogger, BoundaryLogger>();
    // The host has no compile-time reference to this separately built example module.
    var manifest = Path.Combine(AppContext.BaseDirectory, "plugins", "enabled.txt");
    File.WriteAllText(manifest, register ? "ExampleQuotePlugin" : "");
    InstalledQuotePlugins.Register(services, AppContext.BaseDirectory);
    using var sp = services.BuildServiceProvider();
    await using var renderer = new HtmlRenderer(sp, sp.GetRequiredService<ILoggerFactory>());
    await renderer.Dispatcher.InvokeAsync(async () =>
    {
        var settings = await renderer.RenderComponentAsync<QuotePluginOutlet>();
        if (settings.ToHtmlString().Contains("Example settings") != register) throw new Exception("Settings registration mismatch.");
        string? content = null;
        var providers = sp.GetRequiredService<IReadOnlyList<QuotePlugin>>().Select(p => p.Source).ToArray();
        var ctx = new QuoteComposerContext(false, () => Task.CompletedTask, async resolve =>
        {
            var quote = await resolve();
            var folder = Directory.CreateTempSubdirectory("AsciiBlazor-Plugin-");
            try
            {
                var path = Path.Combine(folder.FullName, "new.adoc");
                const string original = "= Document\n";
                await File.WriteAllTextAsync(path, original);
                var preview = await new DocumentQuotes(path, providers).ReadExternalAsync(quote);
                await DocumentAppend.SaveAsync(path, original, DocumentAppend.Block(quote, original));
                const string include = "include::https://example.test/rev-1/source[lines=1]";
                if (!(await File.ReadAllTextAsync(path)).Contains(include)) throw new Exception("Custom quote not saved.");
                content = await new DocumentQuotes(path, providers).ReadAsync(quote);
                if (content != preview) throw new Exception("Custom quote changed on reread.");
            }
            finally { folder.Delete(true); }
        });
        var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { ["Context"] = ctx });
        var composer = await renderer.RenderComponentAsync<QuotePluginOutlet>(parameters);
        if (composer.ToHtmlString().Contains("Example composer") != register || (content == "Example source") != register)
            throw new Exception("Host did not dispatch added composer, request and source.");
    });
}
Console.WriteLine("PASS: the application's Blazor outlet dispatches independently registered settings, quote UI and source, previews its range and saves/re-reads its fixed include; an empty registry contributes none.");

internal sealed class BoundaryLogger : IErrorBoundaryLogger
{
    public ValueTask LogErrorAsync(Exception exception) => throw new InvalidOperationException("Unexpected plugin failure.", exception);
}
