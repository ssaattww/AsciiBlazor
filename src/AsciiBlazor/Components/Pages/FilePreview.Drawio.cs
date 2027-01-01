using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    [Inject] private IServiceProvider ExtensionServices { get; set; } = null!;
    private ILocalDiagramEditor? FigureEditor =>
        (ExtensionServices.GetService(typeof(IReadOnlyList<ILocalDiagramEditor>)) as IReadOnlyList<ILocalDiagramEditor>)?.FirstOrDefault();

    public sealed record FigureResult(bool Ordinary, string? Reference = null, string? Image = null);

    /// <summary>カーソル位置の新規図または選択したSVGを開き、確定したときだけ画像を保存します。</summary>
    [JSInvokable]
    public async Task<FigureResult?> EditFigure(int session, string? existing, string imagesDirectory)
    {
        if (session != visualSession || busy || confirmOpen || visual is null || !syntaxMode ||
            buffer is null || FigureEditor is not { } editor || imagesDirectory.Length > 1024 || existing?.Length > 2048)
            return null;
        busy = true;
        try
        {
            var name = existing ?? $"figure-{Guid.NewGuid():N}.drawio.svg";
            var target = existing ?? (imagesDirectory.TrimEnd('/') is { Length: > 0 } dir ? dir + "/" + name : name);
            var source = existing is null ? EditableDiagramSvg.Create(path, target) : await EditableDiagramSvg.OpenAsync(path, target);
            if (source is null) return new(true);
            var result = await editor.EditAsync(source.Model);
            if (result is null || session != visualSession) return null;
            await source.SaveAsync(result);
            var presentation = await new DocumentImages(path).ReadAsync(target);
            if (!presentation.StartsWith("data:image/svg+xml;base64,",StringComparison.Ordinal)) throw new InvalidDataException(presentation);
            notice = "図を保存しました。";
            return new(false, existing is null ? name : null, presentation);
        }
        catch (InvalidDataException ex) { notice = ex.Message; return null; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
        {
            notice = "図を編集できませんでした。図の形式、保存先の権限、ローカルの編集資産を確認してください。";
            return null;
        }
        finally { busy = false; await InvokeAsync(StateHasChanged); }
    }
}
