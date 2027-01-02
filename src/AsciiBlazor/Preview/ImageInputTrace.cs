using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace AsciiBlazor.Preview;

// Temporary #138 probe: buffer observations in memory so input is not paced by disk or interop.
internal sealed class ImageInputTrace(string path) : IAsyncDisposable
{
    private readonly List<object> received = [];
    private IJSObjectReference? observation;
    private static readonly object FileLock = new();

    internal static ImageInputTrace? For(string source) =>
        OperatingSystem.IsWindows() && source == "image::catalog-window.svg[Window,24,12]" &&
        Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true" &&
        Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") == "github-hosted" &&
        Environment.GetEnvironmentVariable("ASCIIBLAZOR_IMAGE_INPUT_TRACE") is { Length: > 0 } path
            ? new(path) : null;

    internal async Task StartAsync(IJSRuntime js, ElementReference dialog)
    {
        await using var module = await js.InvokeAsync<IJSObjectReference>("import", "./ci/image-input.js");
        observation = await module.InvokeAsync<IJSObjectReference>("observe", dialog);
    }

    internal void Record(string stage, string value) => received.Add(new
    {
        utcMs = (DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds, stage, value
    });

    public async ValueTask DisposeAsync()
    {
        if (observation is null) return;
        await using var current = observation;
        var dom = await current.InvokeAsync<JsonElement>("finish");
        var line = JsonSerializer.Serialize(new { dom, managed = received });
        lock (FileLock) File.AppendAllText(path, line + Environment.NewLine);
    }
}
