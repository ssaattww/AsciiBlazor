using AsciiBlazor.Components.Pages;
using AsciiBlazor.Preview;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

internal static class InstalledPluginChecks
{
    internal static async Task RunAsync(string realDll)
    {
        const string id = "AsciiBlazor.GitHub";
        var app = Directory.CreateTempSubdirectory("AsciiBlazor-Install-");
        var directory = app.CreateSubdirectory("plugins").FullName;
        var manifest = Path.Combine(directory, "enabled.txt");
        var installed = Path.Combine(directory, id + ".dll");
        try
        {
            File.Copy(realDll, installed);
            await Check(false); // A DLL alone cannot register itself.
            File.WriteAllText(manifest, "../" + id + "\nhttps://example.test/code\n");
            await Check(false);
            File.WriteAllText(manifest, id + "\n" + id);
            File.Delete(installed);
            await Check(false);
            File.WriteAllText(installed, "not a compatible assembly");
            await Check(false);
            File.Copy(realDll, installed, overwrite: true);
            await Check(true);
            const string broken = "BrokenQuotePlugin";
            File.Copy(Path.Combine(AppContext.BaseDirectory, "plugins", broken + ".dll"), Path.Combine(directory, broken + ".dll"));
            using var trace = new StringWriter();
            using var listener = new System.Diagnostics.TextWriterTraceListener(trace);
            System.Diagnostics.Trace.Listeners.Add(listener);
            try
            {
                File.WriteAllText(manifest, broken + "\n" + id);
                await Check(true);
                File.WriteAllText(manifest, id + "\n" + broken);
                await Check(true);
                File.WriteAllText(manifest, broken);
                await Check(false);
                listener.Flush();
                if (trace.ToString().Split(broken + " を読み込めませんでした。").Length != 4)
                    throw new Exception("Expected the incompatible DLL to fail resolution once per host.");
            }
            finally { System.Diagnostics.Trace.Listeners.Remove(listener); }
            File.WriteAllText(manifest, "");
            await Check(false);
            Console.WriteLine("PASS: an enabled DLL with an unregistered dependency is isolated regardless of order; the healthy GitHub module and local document save/reopen remain usable.");
            Console.WriteLine("PASS: independent installed DLL adds actual GitHub settings/composer. Disabled, missing, invalid and path entries preserve local quotations; restored DLL works without rebuilding host.");
        }
        finally
        {
            // Windows maps the dynamically loaded DLL until process exit.
            // Windows CI exercises the installed DLL across actual application restarts.
            if (!OperatingSystem.IsWindows()) app.Delete(true);
        }

        async Task Check(bool enabled)
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IErrorBoundaryLogger, BoundaryLogger>();
            var store = new EmptySecrets();
            services.AddSingleton<IPluginSecretStore>(store);
            InstalledQuotePlugins.Register(services, app.FullName);
            using var sp = services.BuildServiceProvider();
            var plugins = sp.GetRequiredService<IReadOnlyList<QuotePlugin>>();
            if (!store.Removals.SequenceEqual(enabled ? new[] { "github-read-token" } : Array.Empty<string>()))
                throw new Exception("Legacy cleanup must run only when the GitHub plugin starts.");
            if (plugins.Count != (enabled ? 1 : 0)) throw new Exception("Unexpected number of installed plugins.");
            if (enabled && plugins[0].Source.GetType().Assembly.Location != installed)
                throw new Exception("Expected source from manually installed DLL.");
            var path = Path.Combine(app.FullName, "doc.adoc");
            var local = new DocumentQuotes(path, plugins.Select(p => p.Source).ToArray());
            File.WriteAllText(Path.Combine(app.FullName, "local.cs"), "outside\nlocal excerpt\n");
            var request = new QuoteRequest("local.cs", "lines", "2");
            const string document = "= Document\n";
            File.WriteAllText(path, document);
            await DocumentAppend.SaveAsync(path, document, DocumentAppend.Block(request, document));
            if (!(await File.ReadAllTextAsync(path)).Contains("include::local.cs[lines=2]") ||
                await local.ReadAsync(request) != "local excerpt")
                throw new Exception("Local file failed after plugin configuration change.");
            await using var renderer = new HtmlRenderer(sp, sp.GetRequiredService<ILoggerFactory>());
            await renderer.Dispatcher.InvokeAsync(async () =>
            {
                var settings = await renderer.RenderComponentAsync<QuotePluginOutlet>();
                var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    ["Context"] = new QuoteComposerContext(false, () => Task.CompletedTask, _ => Task.CompletedTask)
                });
                var composer = await renderer.RenderComponentAsync<QuotePluginOutlet>(parameters);
                if (System.Net.WebUtility.HtmlDecode(settings.ToHtmlString()).Contains("GitHub 認証設定") != enabled ||
                    System.Net.WebUtility.HtmlDecode(composer.ToHtmlString()).Contains("GitHub からコードを引用") != enabled)
                    throw new Exception("Installed component registration did not match menu.");
            });
        }
    }

    private sealed class EmptySecrets : IPluginSecretStore
    {
        public Task<string?> GetAsync(string key) => Task.FromResult<string?>(null);
        public Task SetAsync(string key, string value) => throw new NotSupportedException();
        internal readonly List<string> Removals = [];
        public void Remove(string key)
        {
            Removals.Add(key);
            throw new NotSupportedException();
        }
    }
}
