using AsciiBlazor.Preview;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Storage;

namespace AsciiBlazor.Components.Pages;

public partial class FilePreview
{
    private static async Task<string?> PickDocumentPathAsync() => (await FilePicker.Default.PickAsync(new PickOptions
    {
        PickerTitle = "AsciiDoc 文書を開く",
        FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
        {
            [DevicePlatform.WinUI] = [".adoc"]
        })
    }))?.FullPath;
    private static Task<string?> PickDirectoryPathAsync() => WorkspaceFolderPicker.PickAsync();
    private static Task PersistDocumentAsync(DocumentEditBuffer document, string documentPath) => document.SaveAsync(documentPath);
    private static Task DownloadHtmlAsync(string documentPath, string html) => throw new PlatformNotSupportedException();
    private static Task CloseBrowserDocumentAsync() => throw new PlatformNotSupportedException();
    private static Task ReleaseUnusedSelectionsAsync() => Task.CompletedTask;
    private static bool BrowserCopyReady => false;
    private static Task ConfirmBrowserCopyAsync() => throw new PlatformNotSupportedException();
}
