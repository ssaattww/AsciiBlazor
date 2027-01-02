using AsciiBlazor.Preview;

internal static class InlineDecorationChecks
{
    private static string? Change(string raw,string marker,string opening,string closing,string target)
    {
        var from=Array.Find(InlineDecoration.Choices, v=>v.Marker==marker);
        var to=Array.Find(InlineDecoration.Choices, v=>v.Marker==target);
        var rule=from?.SourceRules.FirstOrDefault(v=>v[0]==opening && v[1]==closing);
        if (rule is null || to is null) return null;
        var pattern=new System.Text.RegularExpressions.Regex(rule[2]);
        return pattern.IsMatch(raw) ? pattern.Replace(raw,to.Replacement) : null;
    }

    internal static void Run()
    {
        string[] markers = ["","*","**","_","__","`","``","#","##","~","^",".underline",".line-through"];
        string[] openers = ["","*","**","_","__","`","``","#","##","~","^","[.underline]#","[.line-through]#"];
        string[] closers = ["","*","**","_","__","`","``","#","##","~","^","#","#"];
        const string body = "日👩‍💻_a_[.custom]#語#";
        for (int i=0; i<markers.Length; i++)
            for (int j=0; j<markers.Length; j++)
                if (Change(openers[i]+body+closers[i], markers[i], openers[i], closers[i], markers[j])
                    != openers[j]+body+closers[j]) throw new Exception($"Decoration {i} to {j}");
        if (Change("[.underline]##温度##",".underline","[.underline]##","##","_") != "_温度_" ||
            Change("手入力","*","*","*","_") is not null ||
            Change("[.unknown]#x#",".unknown","[.unknown]#","#","_") is not null ||
            Change("*","*","*","*","_") is not null ||
            Change("*x*","*","*","*","unregistered") is not null) throw new Exception("Decoration boundary");
        Console.WriteLine("PASS: all 169 inline decoration changes, word-internal role, and original-source boundaries.");
    }
}
