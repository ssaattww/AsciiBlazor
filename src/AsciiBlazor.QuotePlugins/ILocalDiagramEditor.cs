namespace AsciiBlazor.Preview;

/// <summary>導入済みDLLが提供する、編集用SVGのローカルエディター。</summary>
public interface ILocalDiagramEditor
{
    /// <summary>編集に必要な資産が不足している場合に、利用者に示す導入手順を返します。</summary>
    string? AssetSetupHint => null;

    /// <summary>設置済みの資産を使って図モデルを編集し、保存時はモデル入りSVG、取消時はnullを返します。</summary>
    Task<string?> EditAsync(string model);
}

/// <summary>ホストから独立したローカルWebViewを開くためのプラットフォーム接点。</summary>
public interface ILocalDiagramSurface
{
    /// <summary>選択文書のファイルパスを渡さず、モデルだけを専用の編集画面に渡します。</summary>
    Task<string?> OpenAsync(string bridgeDirectory, string editorDirectory, string model);
}
