using AsciiBlazor.Preview;

internal static class TemplateTableLayoutChecks
{
    internal static void Run()
    {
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
        var tall = "[cols=\"1\"]\n|===\n" + string.Concat(Enumerable.Repeat("|X\n", 34)) + "|===";
        var large = TemplateTableLayout.Parse(tall)!;
        if (large.Resize(34, 1, false) != tall || large.Resize(35, 1, true) is not null) throw new Exception("legacy size limit");
    }
}
