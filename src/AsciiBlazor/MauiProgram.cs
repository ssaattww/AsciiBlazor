using AsciiBlazor.Preview;

namespace AsciiBlazor;

/// <summary>MAUI Blazor アプリケーションを構成します。</summary>
public static class MauiProgram
{
    /// <summary>アプリケーションを作成します。</summary>
    /// <returns>構成済みのアプリケーション。</returns>
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddSingleton<Preview.DocumentCloseGuard>();
        builder.Services.AddSingleton(new StartupDocument(Environment.GetCommandLineArgs()[1..], Environment.CurrentDirectory));
        builder.Services.AddSingleton<ILocalDiagramSurface, DiagramSurface>();
        builder.Services.AddSingleton<IPluginSecretStore, PluginSecretStore>();
        InstalledQuotePlugins.Register(builder.Services, AppContext.BaseDirectory);
        return builder.Build();
    }
}
