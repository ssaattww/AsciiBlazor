namespace AsciiBlazor;

/// <summary>Blazor 画面を表示するメインページです。</summary>
public partial class MainPage : ContentPage
{
    internal Microsoft.Web.WebView2.Core.CoreWebView2Environment? DiagramEnvironment =>
        (blazorWebView.Handler?.PlatformView as Microsoft.UI.Xaml.Controls.WebView2)?.CoreWebView2?.Environment;

    /// <summary>メインページを初期化します。</summary>
    public MainPage()
    {
        InitializeComponent();
    }
}
