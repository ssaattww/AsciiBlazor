namespace AsciiBlazor.WinUI;

/// <summary>Windows の MAUI アプリケーションを起動します。</summary>
public partial class App : MauiWinUIApplication
{
    /// <summary>Windows のアプリケーションを初期化します。</summary>
    public App()
    {
        InitializeComponent();
    }

    /// <summary>MAUI アプリケーションを作成します。</summary>
    /// <returns>構成済みのアプリケーション。</returns>
    protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();
}
