using AsciiBlazor.Preview;
using Microsoft.Extensions.DependencyInjection;

namespace BrokenQuotePlugin;

public sealed class BrokenModule : IQuotePluginModule
{
    public void Register(IServiceCollection services) =>
        services.AddSingleton(sp => sp.GetRequiredService<IOptionalFormatter>().Create());

    public interface IOptionalFormatter
    {
        QuotePlugin Create();
    }
}
