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
        Console.WriteLine("PASS: formatted table raw field coordinates, quote/escape/newline, colspan/rowspan and unchanged source line mapping.");
    }
}
