using System.Text.Json;
using AsciiBlazor.Preview;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace AsciiBlazor;

/// <summary>アプリのBlazor画面・資格情報から独立したWebViewで、ローカルの図だけを編集する。</summary>
internal sealed class DiagramSurface : ILocalDiagramSurface
{
    private const string BridgeUrl = DiagramAssets.BridgeUrl;
    private static string? lastProfileName;
    private static uint? lastBrowser;

    public Task<string?> OpenAsync(string bridgeDirectory, string editorDirectory, string model) =>
        MainThread.InvokeOnMainThreadAsync(() => ShowAsync(bridgeDirectory, editorDirectory, model));

    private static async Task<string?> ShowAsync(string bridgeDirectory, string editorDirectory, string model)
    {
        var window = Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault();
        var native = window?.Handler?.PlatformView as Microsoft.UI.Xaml.Window;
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
        var initializationStage = "画面準備";
        var initializationEvent = "未通知";
        var dataFolderOverride = "未確認";
        var profileName = "AsciiBlazorDrawio-" + Guid.NewGuid().ToString("N");
        CoreWebView2Profile? ownedProfile = null;
        var sameProfile = "未確認";
        var sameBrowser = "未確認";
        var frameNavigation = "未完了";
        var frameDom = false;
        var scriptState = "未取得";
        int successful = 0, blocked = 0, missing = 0, others = 0;
        var scripts = new int[5];
        CoreWebView2Frame? editorFrame = null;
        string DiagnosticText() => $"profile={sameProfile}; browser={sameBrowser}; top={navigation}; iframe={frameNavigation}; dom={frameDom}; " +
            $"200={successful}; 403={blocked}; 404={missing}; other={others}; boot/pre/app/main/post={string.Join("/", scripts)}; " +
            $"CSP={policyServed}; assets={editorResourceObserved}; init={editorReady}; script={scriptState}";
        view.CoreWebView2Initialized += (_, e) =>
        {
            var error = e.Exception;
            initializationEvent = error is null || error.HResult == 0 ? "成功" : $"{error.GetType().Name}/0x{error.HResult:X8}";
        };
        dialog.Opened += async (_, _) =>
        {
            try
            {
                initializationStage = "本体の環境取得";
                // WinUI's existing browser environment must be reused. Only
                // the environment is shared; the editor gets a distinct profile.
                var environment = (window?.Page as MainPage)?.DiagramEnvironment
                    ?? throw new InvalidDataException("本体のWebView2環境が取得できません。");
                initializationStage = "環境指定確認";
                var configuredFolder = System.Environment.GetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER");
                dataFolderOverride = string.IsNullOrEmpty(configuredFolder) ? "未指定" :
                    string.Equals(environment.UserDataFolder, configuredFolder, StringComparison.OrdinalIgnoreCase) ? "一致" : "不一致";
                initializationStage = "プロファイルオプション作成";
                var options = environment.CreateCoreWebView2ControllerOptions()
                    ?? throw new InvalidDataException("作図専用のコントローラー設定を取得できません。");
                options.ProfileName = profileName;
                options.IsInPrivateModeEnabled = true;
                initializationStage = "コントローラー初期化";
                await view.EnsureCoreWebView2Async(environment, options);
                if (closed) return;
                initializationStage = "Core取得";
                var core = view.CoreWebView2 ?? throw new InvalidDataException("WebView2のCoreが取得できません。");
                coreReady = true;
                initializationStage = "プロファイル取得";
                var profile = core.Profile ?? throw new InvalidDataException("作図専用のプロファイルが取得できません。");
                initializationStage = "プロファイル照合";
                if (!profile.IsInPrivateModeEnabled || !string.Equals(profile.ProfileName, profileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("作図専用の一時プロファイルを確認できません。");
                ownedProfile = profile;
                initializationStage = "ブラウザー識別";
                sameProfile = lastProfileName is null ? "初回" : lastProfileName == profile.ProfileName ? "同一" : "別";
                sameBrowser = lastBrowser is null ? "初回" : lastBrowser == core.BrowserProcessId ? "同一" : "別";
                lastProfileName = profile.ProfileName;
                lastBrowser = core.BrowserProcessId;
                initializationStage = "ブラウザー設定取得";
                var settings = core.Settings ?? throw new InvalidDataException("WebView2の設定を取得できません。");
                initializationStage = "ブラウザー設定適用";
                settings.AreDevToolsEnabled = false;
                settings.AreDefaultContextMenusEnabled = false;
                settings.AreHostObjectsAllowed = false;
                settings.IsWebMessageEnabled = true;
                initializationStage = "応答環境取得";
                var responseEnvironment = core.Environment ?? throw new InvalidDataException("作図資源の応答環境を取得できません。");
                // Virtual-host mapping and WebResourceRequested cannot be combined reliably.
                // Reply explicitly for every request, including both local HTTPS origins.
                var assets = new DiagramAssets(bridgeDirectory, editorDirectory);
                initializationStage = "監視登録";
                core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                filterRegistered = true;
                core.NavigationCompleted += (_, e) =>
                {
                    navigation = e.IsSuccess ? "成功" : e.WebErrorStatus.ToString();
                };
                core.FrameCreated += (_, e) =>
                {
                    var frame = e.Frame;
                    frame.NavigationStarting += (_, nav) =>
                    {
                        if (Uri.TryCreate(nav.Uri, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
                            uri.IsDefaultPort && uri.Host == DiagramAssets.EditorHost && uri.AbsolutePath == "/index.html")
                            editorFrame = frame;
                    };
                    frame.DOMContentLoaded += (_, _) =>
                    {
                        if (ReferenceEquals(editorFrame, frame)) { frameDom = true; }
                    };
                    frame.NavigationCompleted += (_, nav) =>
                    {
                        if (ReferenceEquals(editorFrame, frame))
                        {
                            frameNavigation = nav.IsSuccess ? "成功" : nav.WebErrorStatus.ToString();
                        }
                    };
                };
                var policy = File.ReadAllText(Path.Combine(bridgeDirectory, "editor.csp")).Trim();
                core.WebResourceRequested += (_, request) =>
                {
                    try
                    {
                        var asset = assets.Read(request.Request.Uri, request.Request.Method);
                        var reason = asset.Status switch { 200 => "OK", 404 => "Not Found", 413 => "Too Large", _ => "Blocked" };
                        // The response is read asynchronously. A bounded read-only memory
                        // stream leaves no pinned file handle when the editor closes.
                        var content = asset.Bytes is null ? null : new MemoryStream(asset.Bytes, writable: false).AsRandomAccessStream();
                        request.Response = responseEnvironment.CreateWebResourceResponse(content, asset.Status, reason, asset.Headers(policy));
                        switch (asset.Status)
                        {
                            case 200: successful++; break;
                            case 403: blocked++; break;
                            case 404: missing++; break;
                            default: others++; break;
                        }
                        if (asset.Success && asset.Editor)
                        {
                            if (asset.Index) policyServed = true;
                            else editorResourceObserved = true;
                            if (Uri.TryCreate(request.Request.Uri, UriKind.Absolute, out var uri))
                            {
                                var script = uri.AbsolutePath switch { "/js/bootstrap.js" => 0, "/js/PreConfig.js" => 1,
                                    "/js/app.min.js" => 2, "/js/main.js" => 3, "/js/PostConfig.js" => 4, _ => -1 };
                                if (script >= 0) scripts[script]++;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
                    {
                        failure = ex;
                        // An unexpected host error must not leave the request to normal network handling.
                        try { request.Response = responseEnvironment.CreateWebResourceResponse(null, 500, "Blocked", ""); }
                        finally { if (!closed) dialog.Hide(); }
                    }
                };
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != BridgeUrl;
                core.FrameNavigationStarting += (_, e) =>
                {
                    e.Cancel = !(Uri.TryCreate(e.Uri, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps &&
                        url.IsDefaultPort && url.UserInfo.Length == 0 && url.Host == DiagramAssets.EditorHost && url.AbsolutePath == "/index.html");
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
                initializationStage = "ナビゲーション";
                core.Navigate(BridgeUrl);
                // Before model delivery, report only fixed upstream startup flags.
                // This does not retry navigation, change the model, or expose its contents.
                while (!closed && !editorReady)
                {
                    await Task.Delay(500);
                    if (closed || editorReady) break;
                    if (editorFrame is { } frame)
                    {
                        try
                        {
                            if (frame.IsDestroyed() == 0)
                            {
                                var snapshot = await frame.ExecuteScriptAsync("""
                                    ({state:document.readyState, bootstrap:typeof urlParams!=="undefined",
                                    scripts:window.mxScriptsLoaded===true, loaded:window.mxWinLoaded===true,
                                    app:typeof App!=="undefined", error:!!document.getElementById("geStatus")?.textContent})
                                    """);
                                if (closed || editorReady) break;
                                using var state = JsonDocument.Parse(snapshot);
                                var value = state.RootElement;
                                if (value.ValueKind == JsonValueKind.Object)
                                {
                                    var readyState = value.GetProperty("state").GetString() switch
                                    { "loading" => "loading", "interactive" => "interactive", "complete" => "complete", _ => "unknown" };
                                    string Flag(string name) => value.GetProperty(name).ValueKind == JsonValueKind.True ? "1" : "0";
                                    scriptState = $"{readyState}:bootstrap={Flag("bootstrap")},scripts={Flag("scripts")},load={Flag("loaded")},app={Flag("app")},error={Flag("error")}";
                                }
                            }
                        }
                        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
                        { scriptState = ex.GetType().Name; }
                    }
                    if (!closed && !editorReady)
                    {
                        try { core.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = "diagnostic", text = DiagnosticText() })); }
                        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
                        { System.Diagnostics.Debug.WriteLine("Draw.io bridge diagnostic: " + ex.GetType().Name); }
                    }
                }
            }
            catch (Exception ex) { if (!closed) { failure = ex; dialog.Hide(); } }
        };
        try { await dialog.ShowAsync(); }
        finally
        {
            closed = true;
            // Delete only the new, verified profile owned by this modal. The
            // default profile of the main application is never read or cleared.
            try { ownedProfile?.Delete(); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException))
            { System.Diagnostics.Debug.WriteLine("Draw.io profile cleanup: " + ex.GetType().Name); }
            finally { view.Close(); }
        }
        if (failure is not null)
        {
            static string State(bool value) => value ? "確認済み" : "未確認";
            throw new InvalidDataException(
                $"ローカルの作図エディターを安全に開けませんでした（例外: {failure.GetType().Name}/0x{failure.HResult:X8}、段階: {initializationStage}、初期化通知: {initializationEvent}、環境指定: {dataFolderOverride}、画面: {State(coreReady)}、監視登録: {State(filterRegistered)}、ナビゲーション: {navigation}、編集画面: {State(editorReady)}、CSP: {State(policyServed)}、資源: {State(editorResourceObserved)}）。");
        }
        return result;
    }
}
