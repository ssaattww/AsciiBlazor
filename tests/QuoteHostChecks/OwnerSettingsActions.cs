using AsciiBlazor.Plugins.GitHub;
using AsciiBlazor.Preview;
using Microsoft.JSInterop;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text;
using System.Text.Json;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private const string FixtureTarget = "https://raw.githubusercontent.com/alpha/project/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/code.cs";
    private const string FixtureExcerpt = "PRIVATE-FIXTURE";

    internal static async Task CheckOwnerSettingsAsync()
    {
        var store = new FixtureStore();
        var credentials = new GitHubCredential(store);
        await credentials.SetAsync("alpha", "fixture_active");
        using var http = new HttpClient(new FixtureGitHub());
        var github = new GitHubQuotes(http, credentials.AccessAsync);
        var js = new FixtureJs();
        using var services = new ServiceCollection().BuildServiceProvider();
        var doc = "= Doc\n\ninclude::" + FixtureTarget + "[lines=1]\n";
        var file = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(file, doc);
            var page = new FilePreview { CloseGuard = new(), ExtensionServices = services, JS = js, Highlighters = [], DiagramRenderers = [], Plugins = [new(github, typeof(QuotePluginOutlet))],
                buffer = new(doc), path = file, editing = true };
            await page.ShowPreviewAsync();
            Require(page.preview == FixtureExcerpt && page.requiresExportWarning);
            // Begin with a real exported-screen snapshot and a reviewed quote.
            var canWriteOld = page.ExportGuard(page.documentGeneration);
            page.openExportAfterRender = true;
            page.draft = new(doc, new(FixtureTarget, "lines", "1"), "draft", FixtureExcerpt, FixtureExcerpt, true, null);
            await page.OpenQuoteSettingsAsync();
            await page.ShowPreviewAsync();  // original regression: Settings -> private preview -> delete
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var change = page.ApplyQuoteSettingsAsync(async () =>
            {
                entered.SetResult(); await release.Task; await credentials.RemoveAsync("alpha");
            });
            await entered.Task;
            page.ClosePanel();
            await page.BeginQuoteAsync(); await page.BeginExport(); await page.SaveQuoteAsync();
            await page.SaveDocumentAsync(); await page.EnterSyntaxAsync();
            await page.PreviewAsync(() => throw new Exception("Quote began during settings."));
            Require(page.panel == Panel.Settings && page.editing && page.preview is null && page.visual is null &&
                page.draft is null && !page.openExportAfterRender && !canWriteOld());
            release.SetResult(); await change; page.ClosePanel();
            await page.ShowPreviewAsync();
            Require(page.preview is not null && !page.preview.Contains(FixtureExcerpt) && !canWriteOld());
            Require(await File.ReadAllTextAsync(file) == doc);

            // Enter visual mode from a formerly anonymous preview after registration.
            await page.OpenQuoteSettingsAsync();
            await page.ApplyQuoteSettingsAsync(() => credentials.SetAsync("alpha", "fixture_active"));
            page.ClosePanel(); await page.EnterSyntaxAsync();
            Require(page.requiresExportWarning && page.visual?.Html == FixtureExcerpt);
            // The host generates the recovery bootstrap before adding its appearance regions.
            js.ExpectRecovery = true;
            js.VisualHtml = "<!doctype html><html><head></head><body><script>boot(true)</script></body></html>";
            var restored = await page.RenderAsync(file, doc, visualEditing:true, syntax:true, recoveringHistory:true);
            Require(restored.Visual!.Html.Contains("boot(true)</script><template data-ascii-appearance=\"footer-start\""));
            js.ExpectRecovery = false; js.VisualHtml = null;
            page.controller = js; // simulate the mounted read/close bridge, with no edits
            await page.OpenQuoteSettingsAsync();
            Require(page.visual is null && page.preview is null && page.editing && page.buffer!.Current == doc);
            await page.ApplyQuoteSettingsAsync(() => credentials.SetAsync("alpha", "fixture_replaced"));
            page.ClosePanel(); await page.ShowPreviewAsync();
            Require(page.preview is not null && !page.preview.Contains(FixtureExcerpt));
            Console.WriteLine("PASS: real host commands: Settings excludes re-preview, save, quote confirmation and export; deletion/rotation discards old visual, export and excerpt while preserving source.");
        }
        finally { File.Delete(file); }
    }

    internal static async Task CheckMetadataCloseAsync()
    {
        const string doc = "[discrete]\r\n=== Heading";
        var page = new FilePreview { CloseGuard = new(), JS = new FixtureJs(), buffer = new(doc) };
        page.StartLive(new VisualDocument("", [], null, null), doc);
        page.controller = new FixtureJs();
        page.metadataEdit = new(doc, new(0, 1, 2, "floating_title"), 1, 600, 1, new Dictionary<int, ElementMetadata.Range>(), []);
        int prompts = 0;
        Task<bool> Cancel() { prompts++; return Task.FromResult(false); }
        if (!await page.CloseGuard.CheckVisualClose!(Cancel) || prompts != 0) throw new Exception("Unchanged metadata requested discard.");
        page.UpdateMetadataDraft(page.metadataEdit, "[discrete]\n=== Pending");
        if (!page.CloseGuard.IsDirty) throw new Exception("Metadata draft was not marked dirty.");
        if (await page.CloseGuard.CheckVisualClose!(Cancel) || prompts != 1 || page.metadataEdit.Draft != "[discrete]\n=== Pending" || page.buffer.Current != doc)
            throw new Exception("Returning to the editor lost or committed the draft.");
        if (!await page.CloseGuard.CheckVisualClose!(() => Task.FromResult(true))) throw new Exception("Confirmed discard did not permit closing.");
        Console.WriteLine("PASS: native close callback checks uncommitted metadata, unchanged, cancel and confirmed discard.");
        const string two = "[[one]]\n[discrete]\n== Same\n\n[[two]]\n[discrete]\n== Same";
        var first = new ElementMetadata.Range(0, 2, 3, "floating_title");
        var second = new ElementMetadata.Range(4, 6, 7, "floating_title");
        var previous = new VisualDocument("", [], null, null) { Metadata = new Dictionary<int, ElementMetadata.Range>() { [2] = first, [6] = second } };
        var active = new MetadataEdit(two, first, 2, 600, 1, previous.Metadata, []);
        var click = new MetadataClick(6, 6, 0, 0, null, null, 600);
        var opened = page.NextMetadata(active, click, false, two);
        if (opened?.Draft != "[[two]]\n[discrete]\n== Same" || opened.FrameLine != 6) throw new Exception("Distinct owner not preserved.");
        active.Draft = "[[one]]\n== Same";
        var changedSource = ElementMetadata.Replace(two, first, active.Draft);
        page.visual = new VisualDocument("", [], null, null) { Metadata = new Dictionary<int, ElementMetadata.Range>() { [5] = second with { Start = 3, Body = 5, End = 6 } } };
        opened = page.NextMetadata(active, click, true, changedSource);
        if (opened?.Draft != "[[two]]\n[discrete]\n== Same" || opened.FrameLine != 5 || !opened.PendingMount) throw new Exception("Owner line shifted incorrectly.");
        if (page.NextMetadata(active, click, true, changedSource.Replace("[[two]]", "[[bad]]")) is not null) throw new Exception("Changed identity was accepted.");
        Console.WriteLine("PASS: next metadata owner: same heading, exact ID, physical line removed, new view re-identification and refusal.");
        // Changing documents and ordinary non-history remounts must discard the prior frame's commands.
        page.metadataEdit = null;
        var oldSession = page.visualSession;
        await page.BeginVisualRemountAsync(keyboardHandoff: false);
        page.QueueVisualCommand(VisualCommand.Undo);
        page.QueueVisualCommand(VisualCommand.Save);
        page.QueueVisualCommand(VisualCommand.Save);
        if (!page.visualCommands.SequenceEqual(new[] { VisualCommand.Undo, VisualCommand.Save }))
            throw new Exception("Deferred commands lost their order or duplicate saves were queued.");
        await page.LeaveVisualAsync();
        const string other = "= Other document";
        page.buffer = new(other);
        page.StartLive(new VisualDocument("", [], null, null), other);
        if (page.visualSession == oldSession || page.visualRemountPending || page.visualRemountFromSession is not null || page.visualCommands.Count != 0 || page.buffer.Current != other)
            throw new Exception("Old document commands survived document replacement.");
        Console.WriteLine("PASS: deferred visual commands retain arrival order, coalesce consecutive saves and end at the document boundary.");
    }

    private static void Require(bool value)
    {
        if (!value) throw new Exception("Owner settings host boundary check failed.");
    }

    private sealed class FixtureStore : IPluginSecretStore
    {
        private readonly Dictionary<string,string> value = new();
        public Task<string?> GetAsync(string k) => Task.FromResult(value.GetValueOrDefault(k));
        public Task SetAsync(string k,string v) { value[k] = v; return Task.CompletedTask; }
        public void Remove(string k) => value.Remove(k);
    }

    private sealed class FixtureGitHub : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            if (req.Headers.Authorization?.Parameter != "fixture_active")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            var bytes = Encoding.UTF8.GetBytes(FixtureExcerpt);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(
                JsonSerializer.Serialize(new {type="file", size=bytes.Length, encoding="base64", content=Convert.ToBase64String(bytes)})) });
        }
    }

    // Model only the JS conversion boundary; document commands, source resolution and credential storage are real.
    private sealed class FixtureJs : IJSRuntime, IJSObjectReference
    {
        private string html = "";
        internal bool ExpectRecovery;
        internal string? VisualHtml;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public ValueTask<T> InvokeAsync<T>(string method, object?[]? args) => InvokeAsync<T>(method, default, args);
        public ValueTask<T> InvokeAsync<T>(string method, CancellationToken ct, object?[]? args)
        {
            if (method == "editable")
            {
                // This fixture constructs the component outside Razor DI. It now
                // also verifies the actual initial HTML-generation arguments.
                Require(args is [bool syntax, _, IReadOnlyList<InsertionElement> elements, bool recovering] && recovering == ExpectRecovery &&
                    elements.Select(e => e.Key).SequenceEqual(syntax ? new[] { "table", "image", "heading", "ulist", "olist", "code", "quote" } : Array.Empty<string>()));
            }
            object? value = method switch
            {
                "import" or "prepareDocument" => this,
                "quoteTargets" => new ParsedQuoteRequest[] {new(FixtureTarget,new() {["lines"]="1"})},
                "codeListings" => Array.Empty<CodeRenderInput>(),
                "imageTargets" => Array.Empty<string>(),
                "metadataNodes" => Array.Empty<ElementMetadata.Node>(),
                "diagramInputs" => Array.Empty<DiagramRendering.Input>(),
                "render" => html = ((List<string>)args![1]!)[0],
                "editable" => new VisualDocument(VisualHtml ?? html, [], null, null),
                "read" => Array.Empty<VisualTextEdit>(),
                "close" or "resume" => null,
                _ => throw new InvalidOperationException("Unknown fixture JS call: " + method)
            };
            return ValueTask.FromResult(value is null ? default! : (T)value);
        }
    }
}
