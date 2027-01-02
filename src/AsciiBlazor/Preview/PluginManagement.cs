namespace AsciiBlazor.Preview;

/// <summary>プラグインの登録結果と、再起動後に使う設定を分けて表示します。</summary>
internal sealed record PluginEntry(string Name, string Version, bool Enabled, bool Loaded, string Status, bool CanRemove);

/// <summary>プラグイン管理画面と、各ホストの保存処理との境界です。</summary>
internal interface IPluginManagement
{
    IReadOnlyList<PluginEntry> List();
    Task<string> InstallAsync(string fileName, Stream content);
    void SetEnabled(string name, bool enabled);
    string? Remove(string name);
}
