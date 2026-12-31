using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

// Only compiled into the temporary measurement application.
internal static partial class ProbeTable
{
    [GeneratedRegex("^\\[cols=\"(1(?:,1)*)\"(,options=\"header\")?\\]$")]
    private static partial Regex Header();

    internal static string Create(string? source, int rows, int cols)
    {
        if (rows < 1 || cols < 1 || rows > 32 || cols > 32) throw new ArgumentOutOfRangeException();
        string[][] retained = [];
        var options = "";
        if (source is not null)
        {
            var lines = source.Split('\n');
            var h = Header().Match(lines[0]);
            if (!h.Success || lines.Length < 4 || lines[1] != "|===" || lines[^1] != "|===")
                throw new InvalidDataException("Complex table.");
            var columns = h.Groups[1].Value.Split(',').Length;
            retained = lines[2..^1].Select(row => row.StartsWith('|') && !row.Contains('\\')
                ? row[1..].Split('|') : throw new InvalidDataException("Complex row.")).ToArray();
            if (retained.Any(row => row.Length != columns)) throw new InvalidDataException("Complex cells.");
            options = h.Groups[2].Value;
        }
        var b = new StringBuilder(rows * cols * 10 + 32);
        b.Append("[cols=\"").Append(string.Join(",", Enumerable.Repeat("1", cols))).Append('"').Append(options).Append("]\n|===\n");
        for (var i = 0; i < rows; i++)
        {
            var old = i < retained.Length ? retained[i] : [];
            for (var j = 0; j < cols; j++)
            {
                b.Append('|');
                if (j < old.Length) b.Append(old[j]);
                else
                {
                    b.Append("セル").Append(i + 1).Append('・').Append(j + 1);
                    if (j + 1 < cols) b.Append(' ');
                }
            }
            b.Append('\n');
        }
        return b.Append("|===").ToString();
    }
}
