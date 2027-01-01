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
    public Task<string?> EditAsync(string model)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "plugins", "AsciiBlazor.Drawio");
        var editor = Path.Combine(directory, "v33.0.9");
        if (!File.Exists(Path.Combine(editor, "index.html")) || !File.Exists(Path.Combine(editor, ".installed")))
            throw new InvalidDataException("Draw.io の編集資産を導入してください。手順は README の「図を編集する」にあります。");
        return surface.OpenAsync(Path.Combine(directory, "bridge"), editor, model);
    }
}
