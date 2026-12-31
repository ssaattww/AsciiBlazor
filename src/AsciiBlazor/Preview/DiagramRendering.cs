using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AsciiBlazor.Preview;

public static partial class DiagramRendering
{
    public sealed record Input(string Text, bool Supported);

    internal static string[] Render(Input[] diagrams, IReadOnlyList<IDiagramRenderer> renderers)
    {
        int remaining = 4 * 1024 * 1024;
        var results = new string[diagrams.Length];
        for (int i = 0; i < diagrams.Length; i++)
        {
            var input = diagrams[i];
            if (i >= 16) { results[i] = "作図数が上限（16件）を超えています。"; continue; }
            if (!input.Supported || !Allowed(input.Text)) { results[i] = "対応するフローチャート構文と長さを確認してください。外部参照やクリック設定は対象外です。"; continue; }
            if (renderers.Count == 0) { results[i] = "作図プラグインを有効にしてください。"; continue; }
            results[i] = "作図を表示できません。構文を確認してください。";
            foreach (var renderer in renderers)
            {
                try
                {
                    var svg = renderer.RenderSvg("mermaid", input.Text);
                    if (svg is null || svg.Length > 1024 * 1024 || !StaticSvg(svg)) continue;
                    var bytes = Encoding.UTF8.GetBytes(svg);
                    if (bytes.Length > remaining) { results[i] = "文書の作図画像が上限（4 MiB）を超えています。"; break; }
                    remaining -= bytes.Length;
                    results[i] = "data:image/svg+xml;base64," + Convert.ToBase64String(bytes);
                    break;
                }
                catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { }
            }
        }
        return results;
    }

    private static bool Allowed(string text) =>
        text.Length is > 0 and <= 16384 &&
        text.Split('\n') is { Length: <= 100 } lines &&
        lines.All(line => line.Length <= 512) &&
        Heading().IsMatch(lines[0].Trim()) &&
        !Unsupported().IsMatch(text);

    // The library has an always-on SVG allowlist. The host keeps the result in an
    // image (not inline HTML) and independently excludes references to other files.
    private static bool StaticSvg(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
        });
        var root = XDocument.Load(reader).Root;
        XNamespace ns = "http://www.w3.org/2000/svg";
        if (root?.Name != ns + "svg") return false;
        foreach (var element in root.DescendantsAndSelf())
        {
            if (element.Name.Namespace != ns || element.Name.LocalName is not ("svg" or "style" or "g" or "path" or "rect"
                or "text" or "tspan" or "defs" or "marker" or "polygon" or "polyline" or "line" or "circle" or "ellipse"
                or "linearGradient" or "radialGradient" or "stop" or "title" or "desc" or "clipPath")) return false;
            foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration))
            {
                if (attribute.Name.Namespace != XNamespace.None || attribute.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || attribute.Name.LocalName.Equals("href", StringComparison.OrdinalIgnoreCase) || HasExternalCss(attribute.Value)) return false;
            }
            if (element.Name.LocalName == "style" && HasExternalCss(element.Value)) return false;
        }
        return true;
    }

    private static bool HasExternalCss(string text) => text.Contains("@import", StringComparison.OrdinalIgnoreCase) ||
        Url().Matches(text).Any(match => !match.Groups[1].Value.TrimStart().StartsWith('#'));

    [GeneratedRegex(@"^(?:flowchart|graph)\s+(?:TD|TB|BT|LR|RL)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Heading();
    [GeneratedRegex(@"(?im)(?:^\s*(?:click\b|%%\{|include::|!include|linkStyle\b|classDef\b)|://|data:|<|@\{|;|\b(?:href|image|img)\s*[:=])", RegexOptions.CultureInvariant)]
    private static partial Regex Unsupported();
    [GeneratedRegex(@"url\s*\(\s*([^)]*)\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();
}
