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
            await File.WriteAllTextAsync(path, expected);
            const string external = "別のエディタの更新";
            string? recovery = null;
            try
            {
                await buffer.SaveAsync(path, (temp, target, backup) =>
                {
                    // The other editor saves by rename after the initial check.
                    string other = Path.Combine(folder.FullName, "other.tmp");
                    File.WriteAllText(other, external);
                    var displaced = Path.Combine(folder.FullName, $"other-{Guid.NewGuid():N}.bak");
                    File.Replace(other, target, displaced);
                    File.Replace(temp, target, backup);
                    recovery = backup;
                });
                throw new InvalidOperationException("Concurrent rename was treated as an uncontested save.");
            }
            catch (InvalidDataException error) when (recovery is not null && error.Message.Contains(recovery)) { }
            if (!buffer.IsDirty || await File.ReadAllTextAsync(recovery!) != external ||
                !(await File.ReadAllBytesAsync(path)).SequenceEqual(encoding.GetBytes(buffer.Current)))
                throw new InvalidOperationException("Concurrent rename lost the displaced or edited content.");
            File.Delete(recovery!);

            foreach (bool newerFileAppears in new[] { false, true })
            {
                await File.WriteAllBytesAsync(path, encoding.GetBytes(expected));
                string? backupPath = null;
                try
                {
                    await buffer.SaveAsync(path, (_, target, backup) =>
                    {
                        // Mimic a replacement failure after moving the original; preserve later writes.
                        var placeholder = Path.Combine(folder.FullName, $"interrupted-{Guid.NewGuid():N}.tmp");
                        File.WriteAllText(placeholder, "");
                        File.Replace(placeholder, target, backup);
                        File.Delete(target);
                        backupPath = backup;
                        if (newerFileAppears) File.WriteAllText(target, external);
                        throw new IOException("replacement interrupted");
                    });
                    throw new InvalidOperationException("Interrupted replacement was reported successful.");
                }
                catch (InvalidDataException error) when (!newerFileAppears || error.Message.Contains(backupPath!)) { }
                if (!buffer.IsDirty ||
                    !(await File.ReadAllBytesAsync(newerFileAppears ? backupPath! : path)).SequenceEqual(encoding.GetBytes(expected)) ||
                    (newerFileAppears && await File.ReadAllTextAsync(path) != external) ||
                    (!newerFileAppears && File.Exists(backupPath)))
                    throw new InvalidOperationException("Interrupted save lost the original, edit, or concurrent file.");
                if (newerFileAppears) File.Delete(backupPath!);
            }
            Console.WriteLine("PASS: concurrent rename retains displaced file and draft; interrupted replacement restores missing original and preserves later writes.");
            Console.WriteLine("PASS: source edit round trip, BOM and mixed newline preservation, undo, external change and missing source protection.");
        }
        finally { folder.Delete(true); }
    }
}
