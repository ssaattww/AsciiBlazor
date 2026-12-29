using Microsoft.Maui.Storage;

namespace AsciiBlazor.Plugins.GitHub;

/// <summary>GitHub の読み取り用トークンを Windows の利用者ごとの暗号化ストレージに保存します。</summary>
internal static class GitHubCredential
{
    private const string Key = "github-read-token";

    internal static async Task<string?> LoadAsync()
    {
        try { return await SecureStorage.Default.GetAsync(Key); }
        catch (Exception) { throw StorageError(); }
    }

    internal static async Task SetAsync(string token)
    {
        if (token.Length is 0 or > 1024 || token.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException("GitHub のアクセストークンを空白を含めずに入力してください。");
        try { await SecureStorage.Default.SetAsync(Key, token); }
        catch (Exception) { throw StorageError(); }
    }

    internal static void Remove()
    {
        try { SecureStorage.Default.Remove(Key); }
        catch (Exception) { throw StorageError(); }
    }

    private static InvalidDataException StorageError() => new("Windows の資格情報を読み書きできません。");
}
