using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Preview;

/// <summary>インストール先の有効一覧に記載されたローカルDLLだけを起動時に登録します。</summary>
internal static class InstalledQuotePlugins
{
    internal static void Register(IServiceCollection services, string installDirectory)
    {
        var modules = new List<(string Id, ServiceDescriptor[] Quotes)>();
        services.AddSingleton<IReadOnlyList<QuotePlugin>>(provider => Resolve(provider, modules));
        var directory = Path.Combine(installDirectory, "plugins");
        var manifest = Path.Combine(directory, "enabled.txt");
        string[] entries;
        try
        {
            if (!File.Exists(manifest) || IsLink(directory) || IsLink(manifest)) return;
            entries = File.ReadAllLines(manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

        foreach (var id in entries.Select(line => line.Trim()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (id.Length is 0 or > 100 || !char.IsAsciiLetter(id[0]) || id.EndsWith('.') ||
                !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) continue;

            var path = Path.Combine(directory, id + ".dll");
            try
            {
                if (!File.Exists(path) || IsLink(path) || AssemblyName.GetAssemblyName(path).Name != id) continue;
                var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                var contract = typeof(IQuotePluginModule).Assembly.GetName();
                if (!assembly.GetReferencedAssemblies().Any(a => a.Name == contract.Name && a.Version == contract.Version)) continue;
                var entry = assembly.GetExportedTypes().SingleOrDefault(t =>
                    !t.IsAbstract && typeof(IQuotePluginModule).IsAssignableFrom(t));
                if (entry is null || Activator.CreateInstance(entry) is not IQuotePluginModule module) continue;
                // Publish registrations only after the entire module initializes.
                IServiceCollection staged = new ServiceCollection();
                module.Register(staged);
                var quotes = staged.Where(service => service.ServiceType == typeof(QuotePlugin)).ToArray();
                if (quotes.Length == 0 || quotes.Any(service => service.IsKeyedService || service.Lifetime != ServiceLifetime.Singleton))
                    throw new InvalidOperationException("Invalid quote registration.");
                foreach (var service in staged.Where(service => service.ServiceType != typeof(QuotePlugin)))
                    services.Add(service);
                modules.Add((id, quotes));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                // Loading and initialization can fail inside third-party code. Never emit its message or secrets.
                Warn(id);
            }
        }
    }

    private static IReadOnlyList<QuotePlugin> Resolve(IServiceProvider provider, List<(string Id, ServiceDescriptor[] Quotes)> modules)
    {
        var plugins = new List<QuotePlugin>();
        foreach (var (id, quotes) in modules)
        {
            try
            {
                // Resolve using the real host provider, including its OS-backed secret store.
                // One module failing to construct its source must not invalidate the whole list.
                var resolved = quotes.Select(quote => (QuotePlugin)(quote.ImplementationInstance ??
                    (quote.ImplementationFactory is { } factory ? factory(provider) :
                        ActivatorUtilities.CreateInstance(provider, quote.ImplementationType!)))).ToArray();
                if (resolved.Any(plugin => plugin is null)) throw new InvalidOperationException("Missing quote registration.");
                plugins.AddRange(resolved);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                Warn(id);
            }
        }
        return plugins.AsReadOnly();
    }

    private static void Warn(string id) => System.Diagnostics.Trace.TraceWarning("引用プラグイン {0} を読み込めませんでした。", id);

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
}
