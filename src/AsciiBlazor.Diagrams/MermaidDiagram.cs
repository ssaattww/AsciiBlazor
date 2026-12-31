using AsciiBlazor.Preview;
using Mermaider;
using Mermaider.Models;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Plugins.Diagrams;

/// <summary>ローカル作図機能を登録するDLLの入口。</summary>
public sealed class MermaidModule : IQuotePluginModule
{
    /// <summary>Mermaidの描画を登録します。</summary>
    public void Register(IServiceCollection services) => services.AddSingleton<IDiagramRenderer, MermaidDiagram>();
}

internal sealed class MermaidDiagram : IDiagramRenderer
{
    public string? RenderSvg(string format, string source) =>
        format == "mermaid" ? MermaidRenderer.RenderSvg(source, new RenderOptions
        {
            Limits = new ResourceLimits
            {
                MaxInputLength = 16384, MaxLines = 100, MaxLineLength = 512,
                MaxElements = 100, MaxNodesAfterLayout = 500, MaxRecursionDepth = 16,
                MaxOutputLength = 1024 * 1024, RenderDeadline = TimeSpan.FromSeconds(1)
            }
        }) : null;
}
