using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

/// <summary>選択した画像マクロだけを原文の表記を保って編集します。</summary>
internal sealed partial class ImageMacro
{
    internal enum Field { Target, Alt, Width, Height }
    private readonly string source;
    private readonly Match match;
    private readonly string[] attributes;

    private ImageMacro(string source, Match match)
    {
        this.source = source;
        this.match = match;
        var args = match.Groups["attributes"].Value;
        attributes = args.Length == 0 ? [] : args.Split(',');
    }

    [GeneratedRegex(@"(?<![\\a-zA-Z0-9_])(?<prefix>image:{1,2})(?<target>[^\s\[\]]+)\[(?<attributes>[^\]\n]*)\]", RegexOptions.CultureInvariant)]
    private static partial Regex Macros();

    internal static ImageMacro? Find(string source, int ordinal)
    {
        if (ordinal < 0) return null;
        var found = Macros().Matches(source);
        if (ordinal >= found.Count) return null;
        var macro = new ImageMacro(source, found[ordinal]);
        return macro.attributes.Length <= 3 && !macro.match.Groups["attributes"].Value.Any(c => c is '=' or '"' or '\'' or '\\') ? macro : null;
    }

    internal string this[Field field] => field == Field.Target ? match.Groups["target"].Value
        : attributes.ElementAtOrDefault((int)field - 1) ?? "";

    internal string? Replace(Field field, string value)
    {
        var valid = field switch
        {
            Field.Target => value.Length > 0 && !value.Any(c => char.IsWhiteSpace(c) || c is '[' or ']'),
            Field.Alt => !value.Any(c => c is '[' or ']' or '\r' or '\n' or ',' or '\\' or '"' or '\'' or '='),
            _ => value.Length == 0 || value.Length <= 4 && value[0] != '0' && value.All(char.IsAsciiDigit)
        };
        if (!valid) return null;
        var args = attributes.ToList();
        if (field != Field.Target)
        {
            while (args.Count < (int)field) args.Add("");
            args[(int)field - 1] = value;
        }
        var raw = match.Groups["prefix"].Value + (field == Field.Target ? value : this[Field.Target]) + "[" + string.Join(',', args) + "]";
        return string.Concat(source.AsSpan(0, match.Index), raw, source.AsSpan(match.Index + match.Length));
    }
}
