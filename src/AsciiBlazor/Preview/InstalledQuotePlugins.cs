using System.Reflection;
using System.Runtime.Loader;
using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Preview;

/// <summary>インストール先の有効一覧に記載されたローカルDLLだけを起動時に登録します。</summary>
internal static class InstalledQuotePlugins
{
    internal static void Register(IServiceCollection services, string installDirectory)
    {
        var manager = new DesktopPluginManagement(Path.Combine(installDirectory, "plugins"));
        services.AddSingleton<IPluginManagement>(provider =>
        {
            _ = provider.GetRequiredService<IReadOnlyList<ILocalDiagramEditor>>();
            return manager;
        });
        var modules = new List<(string Id, ServiceDescriptor[] Services)>();
        services.AddSingleton<IReadOnlyList<QuotePlugin>>(provider => Resolve<QuotePlugin>(provider, modules, manager));
        services.AddSingleton<IReadOnlyList<ICodeHighlighter>>(provider => Resolve<ICodeHighlighter>(provider, modules, manager));
        services.AddSingleton<IReadOnlyList<IDiagramRenderer>>(provider => Resolve<IDiagramRenderer>(provider, modules, manager));
        services.AddSingleton<IReadOnlyList<ILocalDiagramEditor>>(provider => Resolve<ILocalDiagramEditor>(provider, modules, manager));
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
            if (!DesktopPluginManagement.IsId(id)) continue;
            manager.Failed(id); // Cleared only after registration succeeds.

            var path = Path.Combine(directory, id + ".dll");
            try
            {
                if (!File.Exists(path) || IsLink(path) || AssemblyName.GetAssemblyName(path).Name != id) continue;
                var dependencyFolder = Path.Combine(directory,id);
                if (Directory.Exists(dependencyFolder) && IsLink(dependencyFolder)) continue;
                var assembly = Directory.Exists(dependencyFolder)
                    ? new ModuleLoadContext(dependencyFolder).LoadFromAssemblyPath(path)
                    : AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
                var contract = typeof(IQuotePluginModule).Assembly.GetName();
                if (!assembly.GetReferencedAssemblies().Any(a => a.Name == contract.Name && a.Version == contract.Version)) continue;
                var entry = FindEntry(assembly);
                if (entry is null || Activator.CreateInstance(entry) is not IQuotePluginModule module) continue;
                // Publish registrations only after the entire module initializes.
                IServiceCollection staged = new ServiceCollection();
                module.Register(staged);
                static bool IsExtension(ServiceDescriptor d) => d.ServiceType == typeof(QuotePlugin) || d.ServiceType == typeof(ICodeHighlighter) || d.ServiceType == typeof(IDiagramRenderer) || d.ServiceType == typeof(ILocalDiagramEditor);
                var quotes = staged.Where(IsExtension).ToArray();
                if (quotes.Length == 0 || quotes.Any(service => service.IsKeyedService || service.Lifetime != ServiceLifetime.Singleton))
                    throw new InvalidOperationException("Invalid quote registration.");
                foreach (var service in staged.Where(service => !IsExtension(service)))
                    services.Add(service);
                modules.Add((id, quotes));
                manager.Registered(id);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                // Loading and initialization can fail inside third-party code. Never emit its message or secrets.
                manager.Failed(id);
                Warn(id);
            }
        }
    }

    private static IReadOnlyList<T> Resolve<T>(IServiceProvider provider, List<(string Id, ServiceDescriptor[] Services)> modules, DesktopPluginManagement manager) where T : class
    {
        var plugins = new List<T>();
        foreach (var (id, quotes) in modules)
        {
            try
            {
                // Resolve using the real host provider, including its OS-backed secret store.
                // One module failing to construct its source must not invalidate the whole list.
                var resolved = quotes.Where(service => service.ServiceType == typeof(T)).Select(quote => (T)(quote.ImplementationInstance ??
                    (quote.ImplementationFactory is { } factory ? factory(provider) :
                        ActivatorUtilities.CreateInstance(provider, quote.ImplementationType!)))).ToArray();
                if (resolved.Any(plugin => plugin is null)) throw new InvalidOperationException("Missing quote registration.");
                foreach (var editor in resolved.OfType<ILocalDiagramEditor>()) manager.AttachEditor(id, editor);
                plugins.AddRange(resolved);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            {
                manager.Failed(id);
                Warn(id);
            }
        }
        return plugins.AsReadOnly();
    }

    private static Type? FindEntry(Assembly assembly) => assembly.GetExportedTypes().SingleOrDefault(t =>
        !t.IsAbstract && typeof(IQuotePluginModule).IsAssignableFrom(t));

    // Inspect the same registration entry without constructing it. Read streams keep the selected DLLs unlocked.
    internal static void CheckEntry(string dll, string dependencies)
    {
        var inspection = new ModuleLoadContext(dependencies, inspect: true);
        try
        {
            using var stream = File.OpenRead(dll);
            var entry = FindEntry(inspection.LoadFromStream(stream));
            if (entry?.GetConstructor(Type.EmptyTypes) is null || entry.ContainsGenericParameters)
                throw new InvalidDataException("起動可能なプラグイン登録型を一つ含む DLL を選んでください。");
        }
        catch (Exception ex) when (ex is ReflectionTypeLoadException or TypeLoadException or InvalidOperationException)
        { throw new InvalidDataException("プラグインの登録型または依存 DLL を確認してください。",ex); }
        finally { inspection.Unload(); }
    }

    private sealed class ModuleLoadContext(string directory, bool inspect = false) : AssemblyLoadContext(isCollectible: inspect)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            // Contracts and host services are shared, private DLLs stay with the module.
            if(name.Name is not { } id || id==typeof(IQuotePluginModule).Assembly.GetName().Name ||
                (id.StartsWith("Microsoft.Extensions.",StringComparison.Ordinal) && id != "Microsoft.Extensions.ObjectPool") || id.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                return null;
            var candidate=Path.Combine(directory,id+".dll");
            if (!File.Exists(candidate) || IsLink(directory) || IsLink(candidate) || AssemblyName.GetAssemblyName(candidate).Name!=id) return null;
            if (!IsCollectible) return LoadFromAssemblyPath(candidate);
            using var stream = File.OpenRead(candidate);
            return LoadFromStream(stream);
        }
    }

    private static void Warn(string id) => System.Diagnostics.Trace.TraceWarning("引用プラグイン {0} を読み込めませんでした。", id);

    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
}
