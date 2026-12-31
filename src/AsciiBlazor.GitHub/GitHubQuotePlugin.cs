using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Plugins.GitHub;

public sealed class GitHubQuotePlugin : IQuotePluginModule
{
    public void Register(IServiceCollection services)
    {
        services.AddSingleton<GitHubCredential>();
        services.AddSingleton(sp => GitHubQuotes.Create(sp.GetRequiredService<GitHubCredential>().AccessAsync));
        services.AddSingleton(sp => new QuotePlugin(sp.GetRequiredService<GitHubQuotes>(),
            typeof(GitHubQuoteComposer), typeof(GitHubSettings)));
    }
}
