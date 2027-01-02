namespace AsciiBlazor.Preview;

internal sealed record InlineDecoration(string Marker, string Label)
{
    internal static readonly InlineDecoration[] Choices = [
        new("", "通常"), new("*", "太字"), new("**", "太字（語中）"), new("_", "斜体"), new("__", "斜体（語中）"),
        new("`", "等幅"), new("``", "等幅（語中）"), new("#", "目印"), new("##", "目印（語中）"),
        new("~", "下付き"), new("^", "上付き"), new(".underline", "下線"), new(".line-through", "取消線")
    ];
    private bool IsRole => Marker.StartsWith('.');
    private string Opening => IsRole ? $"[{Marker}]#" : Marker;
    private string Closing => IsRole ? "#" : Marker;

    internal sealed record Replacement(string Raw, string Marker, string Opening, string Closing);
    internal static Replacement? Change(string raw, string marker, string opening, string closing, string target)
    {
        var old = Array.Find(Choices, item => item.Marker == marker);
        var next = Array.Find(Choices, item => item.Marker == target);
        if (old is null || next is null) return null;
        bool wrapperMatches = opening == old.Opening && closing == old.Closing ||
            old.IsRole && opening == old.Opening + "#" && closing == "##";
        if (!wrapperMatches || raw.Length < opening.Length + closing.Length ||
            !raw.StartsWith(opening, StringComparison.Ordinal) || !raw.EndsWith(closing, StringComparison.Ordinal)) return null;
        return new(next.Opening + raw[opening.Length..(raw.Length - closing.Length)] + next.Closing,
            next.Marker, next.Opening, next.Closing);
    }
}
