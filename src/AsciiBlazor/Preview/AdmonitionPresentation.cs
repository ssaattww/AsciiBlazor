using System.Text;

namespace AsciiBlazor.Preview;

internal static class AdmonitionPresentation
{
    private static readonly string Css = CreateCss();

    private static string CreateCss()
    {
        using var license = new StreamReader(typeof(AdmonitionPresentation).Assembly.GetManifestResourceStream("Admonitions.LICENSE.txt")!);
        var css = new StringBuilder("<style>/*").Append(license.ReadToEnd()).Append("*/");
        foreach (var (kind, asset) in new[] { ("note", "info-circle"), ("tip", "lightbulb"),
            ("important", "exclamation-circle-fill"), ("warning", "exclamation-triangle-fill"), ("caution", "cone-striped") })
        {
            using var input = typeof(AdmonitionPresentation).Assembly.GetManifestResourceStream("Admonitions." + asset + ".svg")
                ?? throw new InvalidOperationException("注意書きアイコンが見つかりません: " + asset);
            using var bytes = new MemoryStream();
            input.CopyTo(bytes);
            css.Append("td.admonition-").Append(kind).Append("::before{content:'';display:block;inline-size:1.4em;block-size:1.4em;margin:auto;background:currentColor;mask:url(data:image/svg+xml;base64,")
                .Append(Convert.ToBase64String(bytes.ToArray())).Append(") center/contain no-repeat}");
        }
        return css.Append("</style>").ToString();
    }

    internal static string Style(string html)
    {
        var end = html.IndexOf("</head>", StringComparison.Ordinal);
        return end < 0 ? html : html.Insert(end, Css);
    }
}
