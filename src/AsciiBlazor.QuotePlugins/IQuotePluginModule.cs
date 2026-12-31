using Microsoft.Extensions.DependencyInjection;

namespace AsciiBlazor.Preview;

/// <summary>管理者または利用者が明示的に導入した引用プラグインの起動時登録口。</summary>
public interface IQuotePluginModule
{
    /// <summary>引用機能を非キー指定のシングルトンとして登録します。ホストが起動時に解決します。</summary>
    void Register(IServiceCollection services);
}

/// <summary>ホストOSの暗号化ストレージ。導入したモジュールはホストと同じ権限で動作します。</summary>
public interface IPluginSecretStore
{
    Task<string?> GetAsync(string key);
    Task SetAsync(string key, string value);
    void Remove(string key);
}
