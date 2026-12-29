namespace AsciiBlazor;

/// <summary>AsciiBlazor アプリケーションのウィンドウを管理します。</summary>
public partial class App : Application
{
    /// <summary>アプリケーションを初期化します。</summary>
    public App()
    {
        InitializeComponent();
    }

    /// <summary>メインウィンドウを作成します。</summary>
    /// <param name="activationState">アプリケーションの起動状態。</param>
    /// <returns>メインウィンドウ。</returns>
    protected override Window CreateWindow(IActivationState? activationState)
        => new(new MainPage()) { Title = "AsciiBlazor" };
}
