using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

/// <summary>挿入テンプレートと同じ構文を持つ表を、残るセルの原文を保って伸縮します。</summary>
public sealed partial class TemplateTableLayout
{
    private readonly string[][] cells;
    private readonly int columns;
    private readonly bool header;
    private TemplateTableLayout(string[][] cells, int columns, bool header) => (this.cells, this.columns, this.header) = (cells, columns, header);

    internal int Rows => cells.Length;
    internal int Columns => columns;

    [GeneratedRegex("""\A\[cols="(1(?:,1)*)"(,options="header")?\]\z""")]
    private static partial Regex HeaderPattern();

    internal static TemplateTableLayout? Parse(string source)
    {
        var lines = source.Split('\n');
        if (lines.Length < 4 || lines[1] != "|===" || lines[^1] != "|===") return null;
        var match = HeaderPattern().Match(lines[0]);
        if (!match.Success) return null;
        int width = (match.Groups[1].Length + 1) / 2;
        var rows = new string[lines.Length - 3][];
        for (int i = 0; i < rows.Length; i++)
        {
            var line = lines[i + 2];
            if (!line.StartsWith('|') || line.Contains('\\')) return null;
            rows[i] = line[1..].Split('|');
            if (rows[i].Length != width) return null;
        }
        return new(rows, width, match.Groups[2].Success);
    }

    internal bool CanResize(int rows, int cols, bool consent) =>
        rows >= 1 && rows <= Math.Max(Rows, 32) && cols >= 1 && cols <= Math.Max(Columns, 32) &&
        (consent || rows >= Rows && cols >= Columns);

    internal string? Resize(int rows, int cols, bool consent)
    {
        if (!CanResize(rows, cols, consent)) return null;
        var result = new StringBuilder("[cols=\"1");
        for (int c = 1; c < cols; c++) result.Append(",1");
        result.Append(header ? "\",options=\"header\"]\n|===\n" : "\"]\n|===\n");
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                result.Append('|');
                if (r < Rows && c < Columns) result.Append(cells[r][c]);
                else
                {
                    result.Append(CultureInfo.InvariantCulture, $"セル{r + 1}・{c + 1}");
                    if (c + 1 < cols) result.Append(' ');
                }
            }
            result.Append('\n');
        }
        return result.Append("|===").ToString();
    }
}
