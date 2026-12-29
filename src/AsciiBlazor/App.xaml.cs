using AsciiBlazor.Preview;

namespace AsciiBlazor;

/// <summary>AsciiBlazor アプリケーションのウィンドウを管理します。</summary>
public partial class App : Application
{
    private readonly DocumentCloseGuard closeGuard;

    /// <summary>アプリケーションを初期化します。</summary>
    /// <param name="closeGuard">文書の未保存状態。</param>
    public App(DocumentCloseGuard closeGuard)
    {
        this.closeGuard = closeGuard;
        InitializeComponent();
    }

    /// <summary>メインウィンドウを作成します。</summary>
    /// <param name="activationState">アプリケーションの起動状態。</param>
    /// <returns>メインウィンドウ。</returns>
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage()) { Title = "AsciiBlazor" };
        window.Created += (_, _) =>
        {
            if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native) return;
            var asking = false;
            var allowClose = false;
            native.AppWindow.Closing += async (_, args) =>
            {
                if (allowClose) return;
                if (closeGuard.IsBusy) { args.Cancel = true; return; }
                var checkVisual = closeGuard.CheckVisualClose;
                if (!closeGuard.IsDirty && checkVisual is null) return;
                args.Cancel = true;
                if (asking) return;
                asking = true;
                try
                {
                    Task<bool> ConfirmDiscard() => window.Page!.DisplayAlertAsync("未保存の変更", "編集内容を破棄して終了しますか？", "破棄して終了", "編集に戻る");
                    if (checkVisual is null ? await ConfirmDiscard() : await checkVisual(ConfirmDiscard))
                    {
                        allowClose = true;
                        native.Close();
                    }
                }
                finally { asking = false; }
            };
        };
        return window;
    }
}
