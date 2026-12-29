using System.Text;
using AsciiBlazor.Preview;

internal static class SourceEditScenarios
{
    internal static async Task RunAsync()
    {
        var folder = Directory.CreateTempSubdirectory("AsciiBlazor-Source-");
        try
        {
            var path = Path.Combine(folder.FullName, "design.adoc");
            const string original = "\uFEFF= 文書\r\n\r\n本文\n[source,csharp]\r----\r\ninclude::../src/Example.cs[lines=1]\r\n----";
            var encoding = new UTF8Encoding(false, true);
            await File.WriteAllBytesAsync(path, encoding.GetBytes(original));
            var buffer = new DocumentEditBuffer(original);
            if (buffer.Text.StartsWith('\uFEFF') || buffer.Text.Contains('\r') || buffer.IsDirty) throw new InvalidOperationException("Source view must retain text without exposing BOM or CR.");
            var before = buffer.Text;
            buffer.Update(before.Replace("本文", "変更した本文\n追記"));
            const string expected = "\uFEFF= 文書\r\n\r\n変更した本文\r\n追記\n[source,csharp]\r----\r\ninclude::../src/Example.cs[lines=1]\r\n----";
            if (buffer.Current != expected || !buffer.IsDirty) throw new InvalidOperationException("Changed text or untouched mixed newlines changed unexpectedly.");
            buffer.Update(before);
            if (buffer.Current != original || buffer.IsDirty) throw new InvalidOperationException("Undo must restore every original byte.");
            buffer.Update(before.Replace("本文", "変更した本文\n追記"));
            await buffer.SaveAsync(path);
            if (buffer.IsDirty || !(await File.ReadAllBytesAsync(path)).SequenceEqual(encoding.GetBytes(expected)))
                throw new InvalidOperationException("Save changed bytes outside the edited region.");
            buffer.Update(buffer.Text.Replace("変更した本文", "再編集"));
            await File.WriteAllTextAsync(path, "外から更新");
            try { await buffer.SaveAsync(path); throw new InvalidOperationException("Conflicting save succeeded."); }
            catch (InvalidDataException) { }
            if (!buffer.IsDirty || await File.ReadAllTextAsync(path) != "外から更新" || Directory.GetFiles(folder.FullName).Length != 1)
                throw new InvalidOperationException("Conflicting save lost content or left a temporary file.");
            File.Delete(path);
            try { await buffer.SaveAsync(path); throw new InvalidOperationException("Missing file was recreated."); }
            catch (FileNotFoundException) { }
            if (!buffer.IsDirty || Directory.GetFiles(folder.FullName).Length != 0)
                throw new InvalidOperationException("Missing source save lost changes or left files.");
            Console.WriteLine("PASS: source edit round trip, BOM and mixed newline preservation, undo, external change and missing source protection.");
        }
        finally { folder.Delete(true); }
    }
}
