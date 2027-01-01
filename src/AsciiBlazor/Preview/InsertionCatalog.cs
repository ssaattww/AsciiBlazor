namespace AsciiBlazor.Preview;

/// <summary>挿入できる要素、その表示名と固定原文を表します。</summary>
public sealed record InsertionElement(string Key, string Label, string? Raw = null, string? MenuLabel = null);

internal static class InsertionCatalog
{
    private static readonly InsertionElement[] Standard =
    [
        new("table", "表"),
        new("image", "画像", "image::image.png[画像の説明]"),
        new("heading", "見出し", "== 見出し"),
        new("ulist", "箇条書き", "* 項目"),
        new("olist", "番号付きリスト", ". 項目"),
        new("code", "コードブロック", "[source]\n----\nコード\n----"),
        new("quote", "引用", "____\n引用文\n____")
    ];

    private static readonly InsertionElement[] WithDrawing =
        [.. Standard, new("drawing", "図", MenuLabel: "図を作成")];

    internal static IReadOnlyList<InsertionElement> Available(bool figures) => figures ? WithDrawing : Standard;
}
