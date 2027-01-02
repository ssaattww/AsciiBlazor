using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

internal sealed record InlineDecoration(string Marker, string Label)
{
    internal static readonly InlineDecoration[] Choices = [
        new("", "通常"), new("*", "太字"), new("**", "太字（語中）"), new("_", "斜体"), new("__", "斜体（語中）"),
        new("`", "等幅"), new("``", "等幅（語中）"), new("#", "目印"), new("##", "目印（語中）"), new("~", "下付き"),
        new("^", "上付き"), new(".underline", "下線"), new(".line-through", "取消線")
    ];

    private bool IsRole => Marker.StartsWith('.');
    internal string Opening => IsRole ? $"[{Marker}]#" : Marker;
    internal string Closing => IsRole ? "#" : Marker;
    internal string Replacement => Opening + "$1" + Closing;
    internal string[][] SourceRules => IsRole
        ? [Rule(Opening, Closing), Rule(Opening + "#", "##")]
        : [Rule(Opening, Closing)];

    // C# supplies both the complete source match and the substitution. The native
    // select applies the rule synchronously to the current browser input value.
    private static string[] Rule(string opening, string closing) =>
        [opening, closing, "^" + Regex.Escape(opening) + @"([\s\S]*)" + Regex.Escape(closing) + @"(?![\s\S])"];
}
