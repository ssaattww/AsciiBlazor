using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Plugins.Drawio;

/// <summary>インストール先にある固定版の公式作図エディターを登録します。</summary>
public sealed class DrawioModule : IQuotePluginModule
{
    public void Register(IServiceCollection services) => services.AddSingleton<ILocalDiagramEditor, DrawioEditor>();
}

internal sealed class DrawioEditor(ILocalDiagramSurface surface) : ILocalDiagramEditor
{
    private static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "plugins", "AsciiBlazor.Drawio");
    private static string EditorPath => Path.Combine(DirectoryPath, "v33.0.9");
    public string? AssetSetupHint => File.Exists(Path.Combine(EditorPath,"index.html")) && File.Exists(Path.Combine(EditorPath,".installed"))
        ? null : "Draw.io の編集資産を導入してください。手順は README の「図を編集する」にあります。";

    public Task<string?> EditAsync(string model)
    {
        if (AssetSetupHint is { } hint) throw new InvalidDataException(hint);
        return surface.OpenAsync(Path.Combine(DirectoryPath, "bridge"), EditorPath, model);
    }
}
