using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Plugins.GitHub;

internal static class GitHubQuotePlugin
{
    internal static void AddGitHubQuotes(this IServiceCollection services)
    {
        services.AddSingleton(_ => GitHubQuotes.Create(GitHubCredential.LoadAsync));
        services.AddSingleton(sp => new QuotePlugin(sp.GetRequiredService<GitHubQuotes>(),
            typeof(GitHubQuoteComposer), typeof(GitHubSettings)));
    }
}
