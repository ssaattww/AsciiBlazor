using AsciiBlazor.Preview;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    [Inject] private IServiceProvider ExtensionServices { get; set; } = null!;
    private ILocalDiagramEditor? FigureEditor =>
        (ExtensionServices.GetService(typeof(IReadOnlyList<ILocalDiagramEditor>)) as IReadOnlyList<ILocalDiagramEditor>)?.FirstOrDefault();

    public sealed record FigureDraft(string Name, JsonElement Edits);
    public sealed record FigureResult(bool Ordinary, string? Reference = null, string? Image = null, string? Target = null, bool NeedsEditHandle = false);

    private async Task<string> NewFigureTargetAsync(FigureDraft draft)
    {
        const string prefix = "figure-", suffix = ".drawio.svg";
        var name = draft.Name;
        if (name is null || !name.StartsWith(prefix, StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.AsSpan(prefix.Length, name.Length - prefix.Length - suffix.Length), "N", out _))
            throw new InvalidDataException("図のファイル名を確認してください。");
        var edits = draft.Edits.Deserialize<VisualTextEdit[]>(JsonSerializerOptions.Web) ?? [];
        var source = await ValidateVisualAsync(edits);
        await using var module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/file-preview.js");
        await using var document = await module.InvokeAsync<IJSObjectReference>("prepareDocument", source.TrimStart('\uFEFF'));
        var targets = await document.InvokeAsync<string[]>("imageTargets");
        var matches = targets.Where(t => t == name || t.EndsWith("/" + name, StringComparison.Ordinal)).ToArray();
        if (matches.Length != 1 || matches[0].Length > 2048)
            throw new InvalidDataException("図を挿入する位置と画像フォルダを確認してください。");
        return matches[0];
    }

    /// <summary>カーソル位置の新規図または選択したSVGを開き、確定したときだけ画像を保存します。</summary>
    [JSInvokable]
    public async Task<FigureResult?> EditFigure(int session, string? existing, FigureDraft? draft)
    {
        if (session != visualSession || busy || confirmOpen || visual is null || !syntaxMode ||
            buffer is null || FigureEditor is not { } editor || (existing is null) != (draft is not null) || existing?.Length > 2048)
            return null;
        busy = true;
        try
        {
            var target = existing ?? await NewFigureTargetAsync(draft!);
            if (session != visualSession) return null;
            var source = existing is null ? EditableDiagramSvg.Create(path, target) : await EditableDiagramSvg.OpenAsync(path, target);
            if (source is null) return new(true);
            var result = await editor.EditAsync(source.Model);
            if (result is null || session != visualSession) return null;
            await source.SaveAsync(result);
            var images = new DocumentImages(path);
            var presentation = await images.ReadAsync(target);
            if (!presentation.StartsWith("data:image/svg+xml;base64,",StringComparison.Ordinal)) throw new InvalidDataException(presentation);
            notice = "図を保存しました。";
            return new(false, draft?.Name, presentation, target, images.SmallEditableFigures.Contains(target));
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
