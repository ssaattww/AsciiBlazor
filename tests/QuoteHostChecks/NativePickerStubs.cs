// Portable host checks exercise the real Razor commands, without invoking a native picker.
namespace Microsoft.Maui.Devices { public enum DevicePlatform { WinUI } }
namespace Microsoft.Maui.Storage
{
    public sealed class FilePicker
    {
        public static FilePicker Default { get; } = new();
        public Task<FileResult?> PickAsync(PickOptions _) => throw new NotSupportedException();
    }
    public sealed class FilePickerFileType
    {
        public FilePickerFileType(Dictionary<Devices.DevicePlatform, IEnumerable<string>> _) { }
    }
    public sealed class PickOptions { public string? PickerTitle { get; set; } public FilePickerFileType? FileTypes { get; set; } }
    public sealed class FileResult { public required string FileName { get; init; } public required string FullPath { get; init; } }
}
namespace AsciiBlazor
{
    internal static class WorkspaceFolderPicker
    {
        public static Task<string?> PickAsync() => throw new NotSupportedException();
    }
}
