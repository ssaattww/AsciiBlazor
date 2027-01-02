using AsciiBlazor.Components.Pages;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Deliver the first render after the user has already typed the next character.
#pragma warning disable BL0006
internal sealed class ImageInputChecks(IServiceProvider services, ILoggerFactory log) : Renderer(services, log)
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
    protected override void HandleException(Exception e) => throw e;
    private readonly List<string> renderedValues = [];
    protected override Task UpdateDisplayAsync(in RenderBatch batch)
    {
        foreach (var frame in batch.ReferenceFrames.Array.Take(batch.ReferenceFrames.Count))
            if (frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "value" &&
                frame.AttributeValue is string value) renderedValues.Add(value);
        // No browser is attached to this renderer; DOM focus/JS lifecycle belongs to the Windows test.
        return Task.FromCanceled(new CancellationToken(true));
    }

    internal static async Task RunAsync()
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new ImageInputChecks(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(renderer.Verify);
        Console.WriteLine("PASS: delayed image-field renders preserve the next keystroke and update the corresponding image source.");
    }

    private async Task Verify()
    {
        const string original = "image::picture.svg[Window,24,12]";
        foreach (var (label,first,next,updated,final) in new[]
        {
            ("代替テキスト","Rev","Revi","image::picture.svg[Rev,24,12]","image::picture.svg[Revi,24,12]"),
            ("参照先","pic","pict","image::pic[Window,24,12]","image::pict[Window,24,12]"),
            ("表示幅","4","48","image::picture.svg[Window,4,12]","image::picture.svg[Window,48,12]"),
            ("表示高さ","3","36","image::picture.svg[Window,24,3]","image::picture.svg[Window,24,36]"),
            ("原文","image::picture.svg[Rev,24,12]","image::picture.svg[Revi,24,12]","Rev","image::picture.svg[Revi,24,12]")
        })
        {
            string? model = null;
            var id = AssignRootComponentId(new ImageSourceEditor());
            await RenderRootComponentAsync(id, ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                ["Source"] = original, ["Label"] = "原文", ["Changed"] = EventCallback.Factory.Create<string>(this, v => model = v)
            }));
            async Task Deliver(string value)
            {
                var tree = GetCurrentRenderTreeFrames(id);
                for (int i = 0; i < tree.Count; ++i)
                {
                    var element = tree.Array[i];
                    if (element.FrameType != RenderTreeFrameType.Element || element.ElementName is not ("input" or "textarea")) continue;
                    var attrs = tree.Array.AsSpan(i + 1, element.ElementSubtreeLength - 1).ToArray();
                    if (!attrs.Any(a => a.AttributeName == "aria-label" && Equals(a.AttributeValue, label))) continue;
                    var handler = attrs.Single(a => a.AttributeName == "oninput").AttributeEventHandlerId;
                    await DispatchEventAsync(handler, new EventFieldInfo { ComponentId = id, FieldValue = value }, new ChangeEventArgs { Value = value });
                    return;
                }
                throw new Exception($"Image field missing: {label}");
            }
            renderedValues.Clear();
            await Deliver(first);
            // The updated textarea must be painted. Writing the first input value back now would overwrite the user's second edit.
            if (model != (label == "原文" ? first : updated) || !renderedValues.Contains(updated) || renderedValues.Contains(first))
                throw new Exception($"{label}: pending DOM '{next}' would be replaced; render values [{string.Join(", ",renderedValues)}]");
            await Deliver(next);
            if (model != final) throw new Exception($"{label}: incorrect final source {model}");
            RemoveRootComponent(id);
        }
    }
}
