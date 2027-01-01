using AsciiBlazor.Components.Pages;
using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using Microsoft.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<FilePreview>("#app");
builder.Services.AddSingleton(new StartupDocument([], "/"));
builder.Services.AddSingleton(services => new DocumentCloseGuard
{
    DirtyChanged = dirty => ((IJSInProcessRuntime)services.GetRequiredService<IJSRuntime>()).InvokeVoid("asciiBrowserDeparture", dirty)
});
builder.Services.AddSingleton<IReadOnlyList<QuotePlugin>>([]);
builder.Services.AddSingleton<IReadOnlyList<ICodeHighlighter>>([]);
builder.Services.AddSingleton<IReadOnlyList<IDiagramRenderer>>([]);
await builder.Build().RunAsync();
