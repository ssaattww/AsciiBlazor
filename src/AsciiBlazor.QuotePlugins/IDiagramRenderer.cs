namespace AsciiBlazor.Preview;

/// <summary>文書中の作図原文を端末内で静止SVGへ変換するプラグイン契約。</summary>
public interface IDiagramRenderer
{
    /// <summary>指定形式に対応する場合はSVG、未対応の場合は null を返します。</summary>
    string? RenderSvg(string format, string source);
}
