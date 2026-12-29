using System.Text;
using AsciiBlazor.Preview;

internal static class PluginScenarios
{
    internal static async Task RunAsync(string path)
    {
        var provider = new ExampleSource();
        var quote = new QuoteRequest("https://example.test/sample.cs", "tag", "sample");
        var document = new DocumentQuotes(path, provider);
        if (await document.ReadAsync(quote) != "<b>source</b>") throw new Exception("Second provider quote missing.");
        if (!document.RequiresExportWarning) throw new Exception("Unclassified plugin content must show the sharing warning.");
        if (!(await document.ReadAsync(quote with { Target = "https://other.test/file" })).Contains("プラグインを登録"))
            throw new Exception("Unknown URL should have no reader.");
        var empty = new DocumentQuotes(path);
        if (!(await empty.ReadAsync(quote with { Target = "https://raw.githubusercontent.com/o/r/main/x" })).Contains("プラグインを登録") ||
            await empty.ReadAsync(new(".editorconfig", "lines", "1")) != "root = true")
            throw new Exception("Local quotes must still work without external modules.");
        provider.Fail = true;
        var error = await document.ReadAsync(quote);
        if (!error.Contains("ファイルを取得できません") || error.Contains("fixture_secret"))
            throw new Exception("Provider error text crossed the preview boundary.");
        provider.Fail = false;
        provider.Bytes = [0xff];
        if (!(await document.ReadAsync(quote)).Contains("UTF-8")) throw new Exception("Invalid UTF-8 accepted.");
        provider.Bytes = new byte[1024 * 1024 + 1];
        if (!(await document.ReadAsync(quote)).Contains("1 MiB")) throw new Exception("Plugin exceeded shared byte limit.");
        provider.Bytes = Enumerable.Repeat((byte)'x', 1024 * 1024).ToArray();
        document = new DocumentQuotes(path, provider);
        for (var i = 0; i < 4; i++) await document.ReadExternalAsync(quote with { Selector = "lines", Value = "1" });
        provider.Bytes = [(byte)'x'];
        if (!(await document.ReadAsync(quote)).Contains("4 MiB")) throw new Exception("Plugin exceeded document limit.");
        Console.WriteLine("PASS: second quote module, no-module local reading, unknown source, UTF-8 and shared byte budgets.");
    }

    private sealed class ExampleSource : IQuoteSource
    {
        public bool Fail;
        public byte[] Bytes = Encoding.UTF8.GetBytes("// tag::sample[]\n<b>source</b>\n// end::sample[]");
        public bool Handles(Uri target) => target.Host == "example.test";
        public Task<byte[]> ReadPinnedAsync(string target, int limit) =>
            Fail ? throw new InvalidDataException("fixture_secret") : Task.FromResult(Bytes);
    }
}
