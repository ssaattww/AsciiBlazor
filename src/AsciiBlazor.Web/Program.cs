using AsciiBlazor.Components.Pages;
using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<FilePreview>("#app");
builder.Services.AddSingleton(new StartupDocument([], "/"));
builder.Services.AddSingleton<DocumentCloseGuard>();
builder.Services.AddSingleton<IReadOnlyList<QuotePlugin>>([]);
builder.Services.AddSingleton<IReadOnlyList<ICodeHighlighter>>([]);
builder.Services.AddSingleton<IReadOnlyList<IDiagramRenderer>>([]);
await builder.Build().RunAsync();
