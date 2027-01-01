using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace AsciiBlazor.Preview;

/// <summary>編集用の図モデルと、文書に表示・共有するSVGを分ける。</summary>
internal sealed class EditableDiagramSvg
{
    private const int Limit = 8 * 1024 * 1024;
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    private readonly DocumentEditBuffer? original;
    private readonly string destination;
    public string Model { get; }

    private EditableDiagramSvg(string destination, string model, DocumentEditBuffer? original)
        => (this.destination, Model, this.original) = (destination, model, original);

    internal static bool Supports(string target) =>
        target.EndsWith(".drawio.svg", StringComparison.OrdinalIgnoreCase) ||
        target.EndsWith(".dio.svg", StringComparison.OrdinalIgnoreCase);

    private static XDocument Parse(string xml)
    {
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = Limit
        });
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static string? ModelOf(XDocument svg)
    {
        if (svg.Root?.Name != Svg + "svg" || svg.Root.Attribute("content")?.Value is not { } model) return null;
        var root = Parse(model).Root;
        return root?.Name == "mxfile" && root.Elements("diagram").Any() ? model : null;
    }

    private static bool HasEmbeddedModel(byte[] svg)
    {
        // Treat an ordinary image exactly like other SVGs. Ignore declarations
        // without resolving the DTD; strict parsing applies to embedded models.
        using var input = new MemoryStream(svg);
        using var reader = XmlReader.Create(input, new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = Limit
        });
        return reader.MoveToContent() == XmlNodeType.Element && reader.LocalName == "svg" &&
            reader.NamespaceURI == Svg.NamespaceName && reader.GetAttribute("content") is not null;
    }

    internal static byte[] Presentation(byte[] svg, out bool needsEditHandle)
    {
        needsEditHandle = false;
        if (!HasEmbeddedModel(svg)) return svg;
        var xml = Parse(new UTF8Encoding(false, true).GetString(svg).TrimStart('\uFEFF'));
        if (xml.Root?.Name != Svg + "svg" || xml.Root.Attribute("content") is not { } embedded) return svg;
        // Draw.io exports an empty canvas as a transparent 1×1 SVG. Keep the
        // shared image as-is but provide a separate editing affordance.
        needsEditHandle = xml.Root.Attribute("width")?.Value is "1" or "1px" &&
            xml.Root.Attribute("height")?.Value is "1" or "1px" && ModelOf(xml) is not null;
        // Include only the SVG drawing. In particular do not share other pages from the mxfile.
        embedded.Remove();
        xml.Descendants(Svg + "metadata").Remove();
        xml.DescendantNodes().OfType<XComment>().Remove();
        return Encoding.UTF8.GetBytes(xml.Root.ToString(SaveOptions.DisableFormatting));
    }

    private static string Resolve(string documentPath, string reference)
    {
        var relative = Uri.UnescapeDataString(reference).Replace('\\', '/');
        if (!Path.IsPathFullyQualified(documentPath) || documentPath.StartsWith(@"\\") ||
            (!OperatingSystem.IsBrowser() && new DriveInfo(Path.GetPathRoot(documentPath)!).DriveType == DriveType.Network) ||
            !Supports(relative) || relative.Contains(':') || relative.Split('/').Any(s => s == ".." || LocalDocumentPath.InvalidSegment(s)))
            throw new InvalidDataException("文書フォルダ内の編集可能な図を選んでください。");
        var full = Path.GetFullPath(relative, Path.GetDirectoryName(documentPath)!);
        if (LocalDocumentPath.HasLink(Path.GetDirectoryName(full)!) || File.Exists(full) && LocalDocumentPath.HasLink(full))
            throw new InvalidDataException("リンクを経由しない図を選んでください。");
        return full;
    }

    internal static async Task<EditableDiagramSvg?> OpenAsync(string documentPath, string reference)
    {
        var file = Resolve(documentPath, reference);
        await using var input = await LocalDocumentPath.OpenReadAsync(file, Limit);
        if (input.Length > Limit) throw new InvalidDataException("図が8 MiBを超えています。");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes);
        if (!HasEmbeddedModel(bytes)) return null;
        var raw = new UTF8Encoding(false, true).GetString(bytes);
        return ModelOf(Parse(raw.TrimStart('\uFEFF'))) is { } model ? new(file, model, new(raw)) : null;
    }

    internal static EditableDiagramSvg Create(string documentPath, string reference) =>
        new(Resolve(documentPath, reference), """<mxfile><diagram name="ページ 1"><mxGraphModel><root><mxCell id="0"/><mxCell id="1" parent="0"/></root></mxGraphModel></diagram></mxfile>""", null);

    internal async Task SaveAsync(string svg)
    {
        if (Encoding.UTF8.GetByteCount(svg) > Limit || ModelOf(Parse(svg)) is null)
            throw new InvalidDataException("編集用の図モデルを含む8 MiB以内のSVGを保存してください。");
        if (LocalDocumentPath.HasLink(Path.GetDirectoryName(destination)!))
            throw new InvalidDataException("保存先がリンクに変更されました。");
        if (original is not null)
        {
            original.AcceptVisual(svg);
            await original.SaveAsync(destination);
            return;
        }
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, ".asciiblazor-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool owned = false;
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                owned = true;
                await stream.WriteAsync(Encoding.UTF8.GetBytes(svg));
                stream.Flush(true);
            }
            File.Move(temp, destination, overwrite: false);
            owned = false;
        }
        finally { if (owned) File.Delete(temp); }
    }
}
