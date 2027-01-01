using System.Text.Json;
using AsciiBlazor.Preview;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace AsciiBlazor;

/// <summary>アプリのBlazor画面・資格情報から独立したWebViewで、ローカルの図だけを編集する。</summary>
internal sealed class DiagramSurface : ILocalDiagramSurface
{
    private const string Host = "bridge.asciiblazor.localhost", Editor = "editor.asciiblazor.localhost";
    private const string BridgeUrl = "https://" + Host + "/index.html";

    public Task<string?> OpenAsync(string bridgeDirectory, string editorDirectory, string model) =>
        MainThread.InvokeOnMainThreadAsync(() => ShowAsync(bridgeDirectory, editorDirectory, model));

    private static async Task<string?> ShowAsync(string bridgeDirectory, string editorDirectory, string model)
    {
        var native = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
        if (native?.Content?.XamlRoot is not { } root) throw new InvalidOperationException("編集ウィンドウを開けません。");
        var view = new WebView2 { MinHeight = 350, MinWidth = 600 };
        var dialog = new ContentDialog { XamlRoot = root, Title = "図を編集", Content = view,
            CloseButtonText = "保存せずに閉じる", FullSizeDesired = true };
        dialog.Resources["ContentDialogMaxWidth"] = Math.Max(640, root.Size.Width - 50);
        dialog.Resources["ContentDialogMaxHeight"] = Math.Max(400, root.Size.Height - 30);
        string? result = null;
        Exception? failure = null;
        bool closed = false, coreReady = false, filterRegistered = false, editorReady = false, policyServed = false, editorResourceObserved = false;
        var navigation = "未完了";
        dialog.Opened += async (_, _) =>
        {
            try
            {
                await view.EnsureCoreWebView2Async();
                if (closed) return;
                var core = view.CoreWebView2;
                coreReady = true;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreHostObjectsAllowed = false;
                core.Settings.IsWebMessageEnabled = true;
                core.SetVirtualHostNameToFolderMapping(Host, bridgeDirectory, CoreWebView2HostResourceAccessKind.Deny);
                core.SetVirtualHostNameToFolderMapping(Editor, editorDirectory, CoreWebView2HostResourceAccessKind.DenyCors);
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                filterRegistered = true;
                core.NavigationCompleted += (_, e) => navigation = e.IsSuccess ? "成功" : e.WebErrorStatus.ToString();
                var policy = File.ReadAllText(Path.Combine(bridgeDirectory, "editor.csp")).Trim();
                core.WebResourceRequested += (_, request) =>
                {
                    var allowed = Uri.TryCreate(request.Request.Uri, UriKind.Absolute, out var url) &&
                        url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.Host is Host or Editor;
                    if (!allowed || request.Request.Method != "GET")
                        request.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
                    else if (url!.Host == Editor)
                    {
                        if (url.AbsolutePath == "/index.html")
                        {
                            request.Response = core.Environment.CreateWebResourceResponse(File.OpenRead(Path.Combine(editorDirectory, "index.html")).AsRandomAccessStream(),
                                200, "OK", "Content-Type: text/html; charset=utf-8\r\nContent-Security-Policy: " + policy);
                            policyServed = true;
                        }
                        else editorResourceObserved = true;
                    }
                };
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != BridgeUrl;
                core.FrameNavigationStarting += (_, e) =>
                {
                    var url = new Uri(e.Uri);
                    e.Cancel = !(url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.Host == Editor && url.AbsolutePath == "/index.html");
                };
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.DownloadStarting += (_, e) => e.Cancel = true;
                core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
                core.WebMessageReceived += (_, e) =>
                {
                    if (e.Source != BridgeUrl || closed) return;
                    try
                    {
                        var json = e.WebMessageAsJson;
                        if (json.Length > 64 * 1024 * 1024) throw new InvalidDataException("図が大きすぎます。");
                        using var doc = JsonDocument.Parse(json);
                        switch (doc.RootElement.GetProperty("event").GetString())
                        {
                            case "ready":
                                editorReady = true;
                                // Verify the separate-origin iframe is actually covered before sending document data.
                                if (!policyServed || !editorResourceObserved)
                                    throw new InvalidDataException("ローカルエディターの通信制限を確認できません。");
                                core.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = "open", model }));
                                break;
                            case "save": result = doc.RootElement.GetProperty("svg").GetString(); dialog.Hide(); break;
                            case "exit": dialog.Hide(); break;
                        }
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or KeyNotFoundException)
                    { failure = ex; dialog.Hide(); }
                };
                core.Navigate(BridgeUrl);
            }
            catch (Exception ex) { if (!closed) { failure = ex; dialog.Hide(); } }
        };
        try { await dialog.ShowAsync(); }
        finally { closed = true; view.Close(); }
        if (failure is not null)
        {
            static string State(bool value) => value ? "確認済み" : "未確認";
            throw new InvalidDataException(
                $"ローカルの作図エディターを安全に開けませんでした（例外: {failure.GetType().Name}、画面: {State(coreReady)}、監視登録: {State(filterRegistered)}、ナビゲーション: {navigation}、編集画面: {State(editorReady)}、CSP: {State(policyServed)}、資源: {State(editorResourceObserved)}）。");
        }
        return result;
    }
}
