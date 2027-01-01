using AsciiBlazor.Preview;
using Microsoft.JSInterop;
using System.Text;
using System.Text.Json;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    internal static async Task CheckFigureTargetAsync()
    {
        const string name = "figure-0123456789abcdef0123456789abcdef.drawio.svg";
        const string macro = "image::" + name + "[図]";
        const string original = "\uFEFF= T\r\n:imagesdir: assets\r\n\r\nFirst\r\n\r\nSecond";
        var slots = new VisualSlot[] { new(0, "= ", "T", Kind: "heading"), new(3, "", "First"), new(5, "", "Second") };
        var folder = Directory.CreateTempSubdirectory("AsciiBlazor-FigureTarget-");
        try
        {
            folder.CreateSubdirectory("assets");
            folder.CreateSubdirectory("other");
            var doc = Path.Combine(folder.FullName, "document.adoc");
            await File.WriteAllTextAsync(doc, original);
            foreach (var (edits, expected, target) in new (VisualTextEdit[], string, string)[]
            {
                ([new(-1, ":imagesdir: other\n\n"+macro, Operation:"end")], original+"\r\n\r\n:imagesdir: other\r\n\r\n"+macro, "other/"+name),
                ([new(-1, ":imagesdir!:\n\n"+macro, Operation:"end")], original+"\r\n\r\n:imagesdir!:\r\n\r\n"+macro, name),
                ([new(3, ":imagesdir: other\n\nFirst", Operation:"replace"),new(-1, macro, Operation:"end")],
                    original.Replace("First",":imagesdir: other\r\n\r\nFirst")+"\r\n\r\n"+macro, "other/"+name)
            })
            {
                var fixture = new FigureTargetJs(expected.TrimStart('\uFEFF'), [target]);
                var page = new FilePreview { JS = fixture, CloseGuard = new(), buffer = new(original), path = doc };
                page.StartLive(new VisualDocument("", slots, 0, 3), original);
                var draft = new FigureDraft(name, JsonSerializer.SerializeToElement(edits, JsonSerializerOptions.Web));
                var resolved = await page.NewFigureTargetAsync(draft);
                var image = Path.Combine(folder.FullName, resolved);
                if (resolved != target || File.Exists(image) || page.buffer.Current != original || !(await File.ReadAllBytesAsync(doc)).SequenceEqual(Encoding.UTF8.GetBytes(original)))
                    throw new Exception("Resolving a tentative figure changed the original or selected a wrong path.");
                fixture.Targets = [];
                try { await page.NewFigureTargetAsync(draft); throw new Exception("Unrendered figure accepted."); }
                catch (InvalidDataException) { }
                fixture.Targets = [target,target];
                try { await page.NewFigureTargetAsync(draft); throw new Exception("Ambiguous figure accepted."); }
                catch (InvalidDataException) { }
                var editor = EditableDiagramSvg.Create(doc,resolved);
                await editor.SaveAsync("""<svg xmlns="http://www.w3.org/2000/svg" content="&lt;mxfile&gt;&lt;diagram name=&quot;図&quot;/&gt;&lt;/mxfile&gt;"><text>確認</text></svg>""");
                page.buffer.AcceptVisual(expected);
                await page.buffer.SaveAsync(doc);
                if (!(await new DocumentImages(doc).ReadAsync(resolved)).StartsWith("data:image/svg+xml;base64,") ||
                    await EditableDiagramSvg.OpenAsync(doc,resolved) is null || !(await File.ReadAllBytesAsync(doc)).SequenceEqual(Encoding.UTF8.GetBytes(expected)))
                    throw new Exception("Save and reopen diverged from the tentative figure.");
                File.Delete(image);
                await File.WriteAllTextAsync(doc, original);
            }
            Console.WriteLine("PASS: real managed pending draft validation, BOM/CRLF, other source regions, refusal, save and local figure reread.");
        }
        finally { folder.Delete(true); }
    }

    // The actual parser is exercised by Verify-DrawioInsertion.html; this fixture
    // checks the precise source that the managed host hands to that parser.
    private sealed class FigureTargetJs(string expected, string[] targets) : IJSRuntime, IJSObjectReference
    {
        public string[] Targets { get; set; } = targets;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        public ValueTask<T> InvokeAsync<T>(string method, object?[]? args) => InvokeAsync<T>(method, default, args);
        public ValueTask<T> InvokeAsync<T>(string method, CancellationToken ct, object?[]? args)
        {
            object value = method switch {
                "import" => this,
                "prepareDocument" when (string)args![0]! == expected => this,
                "prepareDocument" => throw new Exception("Managed candidate differs from the expected full source: " + args![0]),
                "imageTargets" => Targets,
                _ => throw new Exception("Unexpected JS call: " + method)
            };
            return ValueTask.FromResult((T)value);
        }
    }
}
