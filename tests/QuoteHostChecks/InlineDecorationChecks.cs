using AsciiBlazor.Preview;

internal static class InlineDecorationChecks
{
    internal static void Run()
    {
        string[] markers = ["","*","**","_","__","`","``","#","##","~","^",".underline",".line-through"];
        string[] openers = ["","*","**","_","__","`","``","#","##","~","^","[.underline]#","[.line-through]#"];
        string[] closers = ["","*","**","_","__","`","``","#","##","~","^","#","#"];
        const string body = "日👩‍💻_a_[.custom]#語#";
        for (int i=0; i<markers.Length; i++)
            for (int j=0; j<markers.Length; j++)
                if (InlineDecoration.Change(openers[i]+body+closers[i], markers[i], openers[i], closers[i], markers[j])?.Raw
                    != openers[j]+body+closers[j]) throw new Exception($"Decoration {i} to {j}");
        if (InlineDecoration.Change("[.underline]##温度##",".underline","[.underline]##","##","_")?.Raw != "_温度_" ||
            InlineDecoration.Change("手入力","*","*","*","_") is not null ||
            InlineDecoration.Change("[.unknown]#x#",".unknown","[.unknown]#","#","_") is not null ||
            InlineDecoration.Change("*","*","*","*","_") is not null ||
            InlineDecoration.Change("*x*","*","*","*","unregistered") is not null) throw new Exception("Decoration boundary");
        Console.WriteLine("PASS: all 169 inline decoration changes, word-internal role, and original-source boundaries.");
    }
}
