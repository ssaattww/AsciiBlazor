using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace ExampleQuotePlugin;

public sealed class ExampleModule : IQuotePluginModule
{
    public void Register(IServiceCollection services) =>
        services.AddSingleton(new QuotePlugin(new ExampleSource(), typeof(ExampleComposer), typeof(ExampleSettings)));

    private sealed class ExampleSource : IQuoteSource
    {
        public bool Handles(Uri target) => target.Host == "example.test";
        public Task<byte[]> ReadPinnedAsync(string target, int limit) => Task.FromResult("Example source"u8.ToArray());
    }
}
