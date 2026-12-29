using System.Text;

namespace AsciiBlazor.Preview;

internal static class DocumentAppend
{
    internal static string Block(QuoteRequest quote, string document)
    {
        if (quote.Target.Any(c => char.IsControl(c) || c is '[' or ']') ||
            quote.Value.Any(c => char.IsControl(c) || c is '[' or ']') ||
            quote.Selector is not ("lines" or "tag" or "tags"))
            throw new InvalidDataException("この引用は include の1行に保存できません。");
        var nl = document.Contains("\r\n") ? "\r\n" : "\n";
        return string.Join(nl, "", "", "[source]", "----",
            $"include::{quote.Target}[{quote.Selector}={quote.Value}]", "----", "");
    }

    // Recheck under the write lock before appending; preserve every existing byte, including BOM.
    internal static async Task SaveAsync(string path, string original, string suffix)
    {
        if (LocalDocumentPath.HasLink(path))
            throw new InvalidDataException("リンクを経由する文書には追記できません。");
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false, leaveOpen: true);
        if (await reader.ReadToEndAsync() != original)
            throw new InvalidDataException("文書が変更されました。開き直してから引用を追加してください。");
        var end = stream.Length;
        try
        {
            stream.Position = end;
            await stream.WriteAsync(Encoding.UTF8.GetBytes(suffix));
            await stream.FlushAsync();
        }
        catch (IOException)
        {
            stream.SetLength(end);
            throw;
        }
    }
}
