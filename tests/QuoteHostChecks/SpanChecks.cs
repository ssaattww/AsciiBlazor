using static AsciiBlazor.Preview.FormattedTable.SpanOperation;
using AsciiBlazor.Preview;

internal static class SpanChecks
{
    internal static void Run()
    {
        static FormattedTable.CellView Cell(string s, int w=1, int h=1) => new("TD",w,h,s,"");
        static FormattedTable.RowView Row(params FormattedTable.CellView[] cells) => new("TBODY",cells);
        var rows = new[]{ Row(Cell("A"),Cell("B"),Cell("C")), Row(Cell("D"),Cell("E"),Cell("F")) };
        const string source = ".Cap\n[cols=\"1,1,1\",role=custom]\n|===\n|A |B |C\n|D |E |F\n|===";
        var h = FormattedTable.ChangeSpan(source,rows,0,1,0,0,Merge).Candidate;
        if (h?.Edit.Raw != source.Replace("|A |B", "2+|A / B") || h.Expected[0].Cells[0] != Cell("A / B",2))
            throw new Exception("Horizontal merge lost content or attributes.");
        var restored = FormattedTable.ChangeSpan(h.Edit.Raw,h.Expected,0,0,0,0,Unmerge).Candidate;
        if (restored?.Expected[0].Cells.Length != 3 || restored.Expected[0].Cells[0] != Cell("A / B") || restored.Expected[0].Cells[1] != Cell(""))
            throw new Exception("Horizontal split failed.");
        var slashRows = new[]{Row(Cell("A / B"), Cell("C"), Cell("Neighbor")), rows[1]};
        var slashSource = source.Replace("|A |B |C","|A / B |C |Neighbor");
        var slash = FormattedTable.ChangeSpan(slashSource,slashRows,0,0,0,1,Merge).Candidate;
        if (slash?.Edit.Raw != slashSource.Replace("|A / B |C","2+|A / B / C") ||
            FormattedTable.ChangeSpan(slash.Edit.Raw,slash.Expected,0,0,0,0,Unmerge).Candidate?.Edit.Raw !=
                slashSource.Replace("|A / B |C","|A / B / C |"))
            throw new Exception("A slash in the original text must remain literal after merge and split.");
        var rect = FormattedTable.ChangeSpan(source,rows,1,1,0,0,Merge).Candidate;
        if (rect?.Edit.Raw != source.Replace("|A |B", "2.2+|A / B / D / E").Replace("|D |E ","") ||
            rect.Expected[0].Cells[0] != Cell("A / B / D / E",2,2)) throw new Exception("Rectangular merge failed.");
        var split = FormattedTable.ChangeSpan(rect.Edit.Raw,rect.Expected,0,0,0,0,Unmerge).Candidate;
        if (split?.Expected[1].Cells.Length != 3 || split.Expected[1].Cells[2] != Cell("F")) throw new Exception("Rectangular split failed.");
        if (FormattedTable.ChangeSpan(source.Replace("1,1,1",">1,>2,>1"),rows,0,0,0,1,Merge).Candidate is null) throw new Exception("Uniform alignment and unequal widths can be preserved.");
        if (FormattedTable.ChangeSpan(source.Replace("1,1,1","<1,>1,1"),rows,0,0,0,1,Merge).Candidate is not null ||
            FormattedTable.ChangeSpan(source, rows,0,0,1,2,Merge).Candidate is not null ||
            FormattedTable.ChangeSpan(source, [rows[0] with { Section = "THEAD" },rows[1]],0,0,1,0,Merge).Candidate is not null ||
            FormattedTable.ChangeSpan(source.Replace("|A ","|{custom} "),rows,0,0,0,1,Merge).Candidate is not null)
            throw new Exception("Unrepresentable or ambiguous cell merge must preserve source.");
        const string catalog = ".結合セル\n[cols=\"1,1\"]\n|===\n2+|両方の列\n|左 |右\n|===";
        var example = new[] { Row(Cell("両方の列",2)), Row(Cell("左"),Cell("右")) };
        var across = FormattedTable.ChangeSpan(catalog,example,1,0,1,0,SplitLeftRight).Candidate;
        if (across?.Edit.Raw != catalog.Replace("1,1","1,1,2").Replace("2+|","3+|").Replace("|左 |右","|左 | |右") ||
            across.Expected[0].Cells[0] != Cell("両方の列",3) ||
            !across.Expected[1].Cells.SequenceEqual(new[]{Cell("左"),Cell(""),Cell("右")}))
            throw new Exception("Split left/right must keep the surrounding cells and original column widths.");
        var down = FormattedTable.ChangeSpan(catalog,example,1,0,1,0,SplitTopBottom).Candidate;
        if (down?.Edit.Raw != catalog.Replace("|左 |右","|左 .2+|右\n|") ||
            down.Expected[1].Cells[1] != Cell("右",1,2) || down.Expected[2].Cells.Single() != Cell(""))
            throw new Exception("Split top/bottom must keep the neighboring cell across the new row.");
        var weighted = FormattedTable.ChangeSpan(source.Replace("1,1,1","2,3,5"),rows,1,1,1,1,SplitLeftRight).Candidate;
        if (weighted is null || !weighted.Edit.Raw.Contains("[cols=\"4,3,3,10\",role=custom]"))
            throw new Exception("A single split must preserve relative widths and custom table attributes.");
        if (FormattedTable.ChangeSpan(source, [rows[0] with { Section = "THEAD" },rows[1]],0,1,0,1,SplitTopBottom).Candidate is not null ||
            FormattedTable.ChangeSpan(source.Replace("1,1,1","<1,>1,1"),rows,1,1,1,1,SplitLeftRight).Candidate is not null)
            throw new Exception("Preserve the header or mixed column formatting when the split cannot be represented.");
        Console.WriteLine("PASS PSV span: joins nonempty values, rectangle, split, header and markup refusal, ordinary cell division on both axes");
    }
}
