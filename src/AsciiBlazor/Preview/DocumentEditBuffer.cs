using System.Text;

namespace AsciiBlazor.Preview;

internal sealed class DocumentEditBuffer(string original)
{
    internal string Original { get; private set; } = original;
    internal string Current { get; private set; } = original;
    internal string Text => Normalize(Body(Current));
    internal bool IsDirty => Current != Original;

    internal void Update(string text)
    {
        text = Normalize(text);
        var previous = Text;
        if (previous == text) return;
        if (text == Normalize(Body(Original))) { Current = Original; return; }
        var prefix = 0;
        while (prefix < previous.Length && prefix < text.Length && previous[prefix] == text[prefix]) prefix++;
        var suffix = 0;
        while (suffix < previous.Length - prefix && suffix < text.Length - prefix &&
            previous[^(suffix + 1)] == text[^(suffix + 1)]) suffix++;

        var body = Body(Current);
        var start = RawIndex(body, prefix);
        var end = RawIndex(body, previous.Length - suffix);
        var newline = Newline(body);
        Current = (Current.StartsWith('\uFEFF') ? "\uFEFF" : "") + body[..start] +
            text[prefix..(text.Length - suffix)].Replace("\n", newline) + body[end..];
    }

    internal async Task SaveAsync(string path)
    {
        if (!IsDirty) return;
        if (LocalDocumentPath.HasLink(path))
            throw new InvalidDataException("リンクを経由する文書には保存できません。");
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".asciiblazor-{Guid.NewGuid():N}.tmp");
        try
        {
            var encoding = new UTF8Encoding(false, true);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await output.WriteAsync(encoding.GetBytes(Current));
                output.Flush(flushToDisk: true);
            }
            // Hold the original open without sharing writes while checking and replacing it.
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(input, encoding, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            if (await reader.ReadToEndAsync() != Original)
                throw new InvalidDataException("文書が外部で変更されました。編集内容を保持しています。別途内容を確認してください。");
            File.Replace(temp, path, destinationBackupFileName: null);
            Original = Current;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static string Body(string value) => value.StartsWith('\uFEFF') ? value[1..] : value;
    private static string Normalize(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n');
    private static string Newline(string value)
    {
        var index = value.IndexOfAny(['\r', '\n']);
        return index < 0 ? Environment.NewLine : value.AsSpan(index).StartsWith("\r\n") ? "\r\n" : value[index].ToString();
    }

    private static int RawIndex(string raw, int normalizedIndex)
    {
        var rawIndex = 0;
        for (var i = 0; i < normalizedIndex; i++)
        {
            if (raw[rawIndex++] == '\r' && rawIndex < raw.Length && raw[rawIndex] == '\n') rawIndex++;
        }
        return rawIndex;
    }
}
