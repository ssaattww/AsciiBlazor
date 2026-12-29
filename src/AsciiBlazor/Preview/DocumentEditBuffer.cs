using System.Text;

namespace AsciiBlazor.Preview;

internal sealed class DocumentEditBuffer(string original)
{
    internal string Original { get; private set; } = original;
    internal string Current { get; private set; } = original;
    internal string Text => Normalize(Body(Current));
    internal bool IsDirty => Current != Original;
    internal void AcceptVisual(string source) => Current = source;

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

    internal Task SaveAsync(string path) => SaveAsync(path, File.Replace);

    internal async Task SaveAsync(string path, Action<string, string, string> replace)
    {
        if (!IsDirty) return;
        if (LocalDocumentPath.HasLink(path))
            throw new InvalidDataException("リンクを経由する文書には保存できません。");
        var edited = Current;
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".asciiblazor-{Guid.NewGuid():N}.tmp");
        try
        {
            var encoding = new UTF8Encoding(false, true);
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await output.WriteAsync(encoding.GetBytes(edited));
                output.Flush(flushToDisk: true);
            }
            // Hold the original open without sharing writes while checking and replacing it.
            await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(input, encoding, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            if (await reader.ReadToEndAsync() != Original)
                throw new InvalidDataException("文書が外部で変更されました。編集内容を保持しています。別途内容を確認してください。");
            await ReplaceVerifiedAsync(temp, path, Original, encoding, replace);
            Original = edited;
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static async Task ReplaceVerifiedAsync(string temp, string path, string original, Encoding encoding,
        Action<string, string, string> replace)
    {
        var backup = Path.ChangeExtension(temp, ".bak");
        try
        {
            replace(temp, path, backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Some Windows replacement failures already moved the original to the backup.
            if (!File.Exists(backup)) throw;
            if (!File.Exists(path))
            {
                try { File.Move(backup, path, overwrite: false); }
                catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException)
                { throw RecoveryNotice(backup, recovery); }
                throw new InvalidDataException("保存処理が中断したため元のファイルを復元しました。編集内容を保持しています。", ex);
            }
            throw RecoveryNotice(backup, ex);
        }

        // A different editor may rename a new file onto the path despite our open read handle.
        // Verify the actual displaced version before discarding its recovery copy.
        try
        {
            using var displaced = new StreamReader(backup, encoding, detectEncodingFromByteOrderMarks: false);
            if (await displaced.ReadToEndAsync() != original)
                throw RecoveryNotice(backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        { throw RecoveryNotice(backup, ex); }
        File.Delete(backup);
    }

    private static InvalidDataException RecoveryNotice(string backup, Exception? error = null) =>
        new($"保存中に文書の状態が変わりました。編集内容を保持しています。置換前のファイルを確認してください：{backup}", error);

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
