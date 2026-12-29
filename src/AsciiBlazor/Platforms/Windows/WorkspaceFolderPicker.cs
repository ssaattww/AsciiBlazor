namespace AsciiBlazor;

internal static class WorkspaceFolderPicker
{
    internal static Task<string?> PickAsync() => MainThread.InvokeOnMainThreadAsync(async () =>
    {
        var window = Application.Current?.Windows.SingleOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window
            ?? throw new InvalidOperationException("アプリのウィンドウを取得できません。");
        var picker = new Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        return (await picker.PickSingleFolderAsync())?.Path;
    });
}
