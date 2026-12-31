using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AsciiBlazor.Preview;

public static partial class DiagramRendering
{
    public sealed record Input(string Text, bool Supported, int? Line = null);

    public sealed record LiveSite(int Id, int Index, int Line, int Part, string BlockRaw, int RelativeLine, int DiagramLine);

    internal static (string Source, int?[] Locations) Place(string original, VisualDocument view, VisualTextEdit[] edits, LiveSite[] sites)
    {
        var locations = sites.Select(site => edits.Any(e => e.Line == site.Line && e.Part == site.Part && e.Operation is not null)
            ? (int?)null : site.Line + site.RelativeLine + site.DiagramLine).ToArray();
        var source = ElementSyntax.ApplyLive(original, view, edits, trackReplacement: (before, edit, start, end, replacement) =>
        {
            var next = before[..start] + replacement + before[end..];
            for (int i = 0; i < sites.Length; i++)
            {
                var site = sites[i];
                if (site.Line == edit.Line && site.Part == edit.Part)
                {
                    try
                    {
                        var placed = ElementSyntax.PlacedOffset(edit.Text, replacement, site.BlockRaw, site.RelativeLine);
                        locations[i] = ElementSyntax.PhysicalLine(next, start + placed) + site.DiagramLine;
                    }
                    catch (InvalidDataException) { locations[i] = null; }
                }
                else if (locations[i] is { } line)
                {
                    var offset = LineOffset(before, line);
                    locations[i] = offset < 0 || offset >= start && offset < end ? null :
                        ElementSyntax.PhysicalLine(next, offset >= end ? offset + replacement.Length - (end - start) : offset);
                }
            }
        });
        return (source, locations);
    }

    private static int LineOffset(string source, int line)
    {
        if (line < 0) return -1;
        for (int offset = 0; offset <= source.Length; offset++)
        {
            if (line == 0) return offset;
            if (offset == source.Length) break;
            if (source[offset] == '\r')
            {
                if (offset + 1 < source.Length && source[offset + 1] == '\n') offset++;
                line--;
            }
            else if (source[offset] == '\n') line--;
        }
        return -1;
    }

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
