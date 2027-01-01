using AsciiBlazor.Preview;

internal static class FormattedTableChecks
{
    internal static void Run()
    {
        static int[][][] Grid(params int[][] widths) =>
            widths.Select(row => row.Select(w => new[] { w, 1 }).ToArray()).ToArray();
        var regular = Grid([1, 1], [1, 1], [1, 1]);
        const string csv = "[format=csv,options=header]\n|===\nName,Note\n\"A, \"\"B\"\"\",\"same\ntext\"\nSame,\n|===";
        var edit = FormattedTable.Insert(csv, regular, "column", 1, 1);
        if (edit?.Raw != csv.Replace("Name,", "Name,\"\",").Replace("B\"\"\",", "B\"\"\",\"\",").Replace("Same,\n", "Same,\"\",\n") ||
            !edit.LineMap.SequenceEqual(Enumerable.Range(0, 7))) throw new Exception("A quoted or empty CSV field changed.");
        const string dsv = "[format=dsv,separator=\";\"]\n|===\nA\\;B;C\nA;C\n|===";
        if (FormattedTable.Insert(dsv, Grid([1, 1], [1, 1]), "column", 1, 0)?.Raw !=
            dsv.Replace("B;C", "B;;C").Replace("A;C", "A;;C")) throw new Exception("Escaped DSV delimiter changed.");
        const string span = "[cols=\"1,1\"]\n|===\n2+|Both\n|Left a|\n* one\n* two\n|===";
        var widths = Grid([2], [1, 1]);
        if (FormattedTable.Insert(span, widths, "column", 1, 0) is not null) throw new Exception("Insertion split colspan.");
        edit = FormattedTable.Insert(span, widths, "column", 2, 0);
        if (edit?.Raw != span.Replace("1,1", "1,1,1").Replace("Both", "Both\n|").Replace("* two", "* two\n|") ||
            !edit.LineMap.SequenceEqual([0, 1, 2, -1, 3, 4, 5, -1, 6]) ||
            !edit.Physical.SequenceEqual([1, 2])) throw new Exception("Colspan or rich cell was rewritten.");
        const string vertical = "[cols=\"1,1\"]\n|===\n.2+|Both |A\n|B\n|C |D\n|===";
        int[][][] geo = [[[1, 2], [1, 1]], [[1, 1]], [[1, 1], [1, 1]]];
        if (FormattedTable.Insert(vertical, geo, "row", 1, 0) is not null ||
            FormattedTable.Insert(vertical, geo, "row", 2, 0)?.Raw != vertical.Replace("|C ", "||\n|C "))
            throw new Exception("Rowspan boundary was resolved incorrectly.");
        static FormattedTable.RowView[] View(int[][][] spans, int header = 0) =>
            spans.Select((row, i) => new FormattedTable.RowView(i < header ? "THEAD" : "TBODY", row.Select((cell, j) =>
                new FormattedTable.CellView(i < header ? "TH" : "TD", cell[0], cell[1], $"r{i}c{j}", "")).ToArray())).ToArray();
        static void Equal(string raw, FormattedTable.RowView[] view, bool col, int index, string expected, params int[] map)
        {
            var result = FormattedTable.Delete(raw, view, col, index);
            if (result.Candidate?.Edit.Raw != expected || !result.Candidate.Edit.LineMap.SequenceEqual(map))
                throw new Exception($"Wrong deletion ({col},{index}): {result.Reason} {result.Candidate?.Edit.Raw}");
        }
        var basicView = View(regular, 1);
        Equal(csv, basicView, false, 1, csv.Replace("\"A, \"\"B\"\"\",\"same\ntext\"\n", ""), 0, 1, 2, 5, 6);
        Equal(csv, basicView, true, 1, "[format=csv,options=header]\n|===\nName\n\"A, \"\"B\"\"\"\nSame\n|===", 0, 1, 2, 4, 5, 6);
        Equal(dsv, View(Grid([1, 1], [1, 1])), true, 1, dsv.Replace(";C\n", "\n"), 0, 1, 2, 3, 4);
        var commented = "|===\n|A |B\n// Keep this note\n|C |D\n|===";
        var commentView = View(Grid([1, 1], [1, 1]));
        if (FormattedTable.Delete(commented, commentView, false, 0).Candidate is not null)
            throw new Exception("A hidden directive could be discarded with its neighboring row.");
        Equal(commented, commentView, false, 1, commented.Replace("|C |D\n", ""), 0, 1, 2, 4);
        const string attributeBody = "\n|===\nName,Value\nA,B\nC,D\n|===";
        const string remaining = "\n|===\nValue\nB\nD\n|===";
        string[] attributes = [
            """[format=csv,options=header,description='literal,cols="1,1",end']""",
            """[description="literal,format=psv,separator=';',cols='1,1',end",format=csv,options=header]""",
            """[description='escaped\' quote,cols="1,1",end',format=csv,options=header]""",
            """["literal,cols=1,1,format=psv",format=csv,options=header]"""
        ];
        foreach (var attribute in attributes)
        {
            Equal(attribute + attributeBody, basicView, true, 0, attribute + remaining, 0, 1, 2, 3, 4, 5);
            var expected = attribute + attributeBody.Replace("Name,", "Name,\"\",").Replace("A,", "A,\"\",").Replace("C,", "C,\"\",");
            if (FormattedTable.Insert(attribute + attributeBody, regular, "column", 1, 1)?.Raw != expected)
                throw new Exception("Unrelated attribute changed during insertion.");
        }
        const string withOuter = """[format=csv,options=header,cols = "1,1",description='literal,cols="1,1",end']""";
        Equal(withOuter + attributeBody, basicView, true, 0,
            withOuter.Replace("cols = \"1,1\"", "cols = \"1\"") + remaining, 0, 1, 2, 3, 4, 5);
        if (FormattedTable.Delete("""[format=csv,cols="1,1",cols="2,2"]""" + attributeBody, basicView, true, 0).Candidate is not null)
            throw new Exception("Duplicate column attribute was edited.");
        var spanView = View(widths);
        Equal(span, spanView, false, 1, "[cols=\"1,1\"]\n|===\n2+|Both\n|===", 0, 1, 2, 6);
        if (FormattedTable.Delete(span, spanView, true, 0).Candidate is not null ||
            FormattedTable.Delete(vertical, View(geo), false, 1).Candidate is not null ||
            FormattedTable.Delete(csv, basicView, false, 0).Candidate is not null ||
            FormattedTable.Delete("|===\n|a\n|===", View(Grid([1])), true, 0).Candidate is not null ||
            FormattedTable.Delete("|===\n|a\n|===", View(Grid([1])), false, 0).Candidate is not null)
            throw new Exception("A partial span/header/last row or column was offered for deletion.");
        Console.WriteLine("PASS: formatted table raw field coordinates, quote/escape/newline, colspan/rowspan and unchanged source line mapping.");
    }
}
