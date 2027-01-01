using AsciiBlazor.Preview;

internal static class SpanChecks
{
    internal static void Run()
    {
        static FormattedTable.CellView Cell(string s, int w=1, int h=1) => new("TD",w,h,s,"");
        static FormattedTable.RowView Row(params FormattedTable.CellView[] cells) => new("TBODY",cells);
        var rows = new[]{ Row(Cell("A"),Cell("B"),Cell("C")), Row(Cell("D"),Cell("E"),Cell("F")) };
        const string source = ".Cap\n[cols=\"1,1,1\",role=custom]\n|===\n|A |B |C\n|D |E |F\n|===";
        var h = FormattedTable.ChangeSpan(source,rows,0,1,0,0,false).Candidate;
        if (h?.Edit.Raw != source.Replace("|A |B", "2+|A / B") || h.Expected[0].Cells[0] != Cell("A / B",2))
            throw new Exception("Horizontal merge lost content or attributes.");
        var restored = FormattedTable.ChangeSpan(h.Edit.Raw,h.Expected,0,0,0,0,true).Candidate;
        if (restored?.Expected[0].Cells.Length != 3 || restored.Expected[0].Cells[0] != Cell("A / B") || restored.Expected[0].Cells[1] != Cell(""))
            throw new Exception("Horizontal split failed.");
        var rect = FormattedTable.ChangeSpan(source,rows,1,1,0,0,false).Candidate;
        if (rect?.Edit.Raw != source.Replace("|A |B", "2.2+|A / B / D / E").Replace("|D |E ","") ||
            rect.Expected[0].Cells[0] != Cell("A / B / D / E",2,2)) throw new Exception("Rectangular merge failed.");
        var split = FormattedTable.ChangeSpan(rect.Edit.Raw,rect.Expected,0,0,0,0,true).Candidate;
        if (split?.Expected[1].Cells.Length != 3 || split.Expected[1].Cells[2] != Cell("F")) throw new Exception("Rectangular split failed.");
        if (FormattedTable.ChangeSpan(source, rows,0,0,1,2,false).Candidate is not null ||
            FormattedTable.ChangeSpan(source, [rows[0] with { Section = "THEAD" },rows[1]],0,0,1,0,false).Candidate is not null ||
            FormattedTable.ChangeSpan(source.Replace("|A ","|{custom} "),rows,0,0,0,1,false).Candidate is not null)
            throw new Exception("Unrepresentable or ambiguous cell merge must preserve source.");
        Console.WriteLine("PASS PSV span: joins nonempty values, rectangle, split, header and markup refusal");
    }
}
