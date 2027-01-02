using AsciiBlazor.Preview;

internal static class TemplateTableLayoutChecks
{
    internal static void Run()
    {
        const string one = "[cols=\"1\"]\n|===\n|セル1・1\n|===";
        var empty = TemplateTableLayout.Empty;
        if (empty.Resize(1, 1, false) != one || empty.Resize(33, 1, false) is not null ||
            empty.Resize(1, 0, false) is not null || empty.Resize(32, 32, false) is not { } full ||
            TemplateTableLayout.Parse(full) is not { Rows: 32, Columns: 32 } || !full.EndsWith("|セル32・32\n|===", StringComparison.Ordinal))
            throw new Exception("new table source or bounds");
        const string raw = "[cols=\"1,1\",options=\"header\"]\n|===\n|  温度  ||\n| |  値\n|===";
        var source = raw.Replace("温度  ||", "温度  |");
        var table = TemplateTableLayout.Parse(source) ?? throw new Exception("template not recognized");
        if (table.Rows != 2 || table.Columns != 2 || table.Resize(2, 2, false) != source ||
            table.Resize(3, 3, false) != "[cols=\"1,1,1\",options=\"header\"]\n|===\n|  温度  ||セル1・3\n| |  値|セル2・3\n|セル3・1 |セル3・2 |セル3・3\n|===" ||
            table.Resize(1, 2, false) is not null || table.Resize(2, 1, false) is not null ||
            table.Resize(1, 1, true) != "[cols=\"1\",options=\"header\"]\n|===\n|  温度  \n|===" ||
            table.Resize(33, 2, true) is not null || table.Resize(0, 2, true) is not null)
            throw new Exception("template dimensions, whitespace, generated cells or consent");
        foreach (var malformed in new[] { raw, source.Replace("1,1", "1,2"), source.Replace("温度", @"a\|b"), source.Replace("| |  値", "2+|内容") })
            if (TemplateTableLayout.Parse(malformed) is not null) throw new Exception("unsupported table recognized");
        static string TwoCells(string first, string last) => $"[cols=\"1,1\"]\n|===\n|{first}|{last}\n|===";
        foreach (var spec in new[] { "h", "^", "2+", "2*" })
            if (TemplateTableLayout.Parse(TwoCells("残す " + spec, "消す")) is not null)
                throw new Exception("structural cell spec treated as literal text");
        foreach (var plain in new[] { "h", "残す h ", "ordinary", "残す plain" })
            if (TemplateTableLayout.Parse(TwoCells(plain, "残す"))?.Resize(1, 1, true) != $"[cols=\"1\"]\n|===\n|{plain}\n|===")
                throw new Exception("ordinary text mistaken for a cell spec");
        var tail = TwoCells("左", "残す h");
        var last = TemplateTableLayout.Parse(tail) ?? throw new Exception("literal final cell not recognized");
        if (last.Resize(1, 2, false) != tail || last.Resize(1, 3, true) is not null ||
            last.Resize(2, 2, false) is null || last.Resize(1, 1, true) is null)
            throw new Exception("only column expansion would reinterpret the last cell");
        var tall = "[cols=\"1\"]\n|===\n" + string.Concat(Enumerable.Repeat("|X\n", 34)) + "|===";
        var large = TemplateTableLayout.Parse(tall)!;
        if (large.Resize(34, 1, false) != tall || large.Resize(35, 1, true) is not null) throw new Exception("legacy size limit");
    }
}
