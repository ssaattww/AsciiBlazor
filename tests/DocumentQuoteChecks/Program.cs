using AsciiBlazor.Preview;
ElementMetadataChecks.Run();

{
    const string raw = "\uFEFF温度:: 摂氏。末尾::\r\n気圧:: 朝\n朝の気圧::: 起床時\n* 継続\r\n+\r\n二行目\n";
    VisualSlot[] entrySlots = [
        new(0, "", "温度::", 1, Kind:"list-text", TermDelimiter:"::"), new(0,"","摂氏。末尾::",2,5,"list-text"),
        new(1, "", "気圧::", 1, Kind:"list-text", TermDelimiter:"::"), new(1,"","朝",2,5,"list-text"),
        new(2, "", "朝の気圧:::", 1, Kind:"list-text", TermDelimiter:":::", ListParentLine:1), new(2,"","起床時",2,8,"list-text"),
        new(3,"","継続",1,2,"list-text",ListPrefix:"* ",ListMarker:"*",ListHasContinuation:true,ListAttachedThrough:5),
        new(5,"","二行目",1,0,"list-text")];
    var entries=ListEntrySource.Find(raw,entrySlots);
    if(entries.Length!=7 || entries[0].Start!=entries[1].Start || entries[0].Line!=entries[1].Line ||
        entries[1].Offset!=5 || entries[^1].Offset!=2 ||
        ElementMetadata.Read(raw,entries[^1].Range)!="+\n二行目" ||
        ElementMetadata.Replace(raw,entries[1].Range,"温度;; 摂氏。末尾::")!=raw.Replace("温度::","温度;;"))
        throw new Exception("The source entry lost its actual delimiter, bytes, or neighboring rows.");
    var range=entries[2].Range;
    if(!ListEntrySource.PreservesNeighbors(entrySlots,entrySlots,i=>i,range,"気圧;; 朝") ||
        ListEntrySource.PreservesNeighbors(entrySlots,[..entrySlots[..4],entrySlots[4] with {ListParentLine=null},..entrySlots[5..]],i=>i,range,"気圧;; 朝") ||
        ListEntrySource.Find(raw,[entrySlots[0],entrySlots[1] with{Offset=100}]).Length!=0)
        throw new Exception("An unproven description or changed nested-item owner was accepted.");
    ListOwnership[] owners = [
        new(0,"list_item","::",null,0),
        new(1,"list_item","::",null,1),
        new(2,"list_item",":::",1,2),
        new(3,"list_item",":::",1,2),
        new(4,"paragraph",null,2,null)];
    if (!ListEntrySource.KeepsOwnership(owners,owners,range,"気圧:: 更新") ||
        ListEntrySource.KeepsOwnership(owners,[..owners[..2],owners[2] with { ParentLine=0 },..owners[3..]],range,"気圧::: 更新") ||
        ListEntrySource.KeepsOwnership(owners,owners[..2],range,"気圧だけ") ||
        ListEntrySource.KeepsOwnership(owners,[..owners[..3],owners[3] with { GroupLine=3 },owners[4]],range,"気圧::: 更新") ||
        !ListEntrySource.KeepsOwnership(owners,owners.Select(o=>o.Line<2?o:o with
            { Line=o.Line+1, ParentLine=o.ParentLine>=2?o.ParentLine+1:o.ParentLine, GroupLine=o.GroupLine>=2?o.GroupLine+1:o.GroupLine }).ToArray(),range,"気圧:: 朝\n湿度:: 記録"))
        throw new Exception("Decorated, shared or multiline entries lost parser ownership.");
    Console.WriteLine("PASS: whole source rows, nested description, delimiter-like suffix, mixed newlines, owned continuation and parser ownership independent of editable labels.");
}


{
    var baseDirectory = Path.GetFullPath(Path.GetTempPath());
    var document = Path.Combine(baseDirectory, "with spaces", "sample.ADOC");
    if (new StartupDocument([], baseDirectory).Take() != (null, null))
        throw new InvalidOperationException("Startup without arguments changed behavior.");
    var startup = new StartupDocument([document], baseDirectory);
    if (startup.Take() != (document, null) || startup.Take() != (null, null))
        throw new InvalidOperationException("Absolute startup path or one-time consumption failed.");
    if (new StartupDocument([Path.Combine("with spaces", "sample.ADOC")], baseDirectory).Take() != (document, null))
        throw new InvalidOperationException("Relative startup path was not resolved against the launch directory.");
    foreach (var invalid in new[] { new[] { "" }, new[] { "sample.txt" }, new[] { "one.adoc", "two.adoc" }, new[] { "\0.adoc" } })
    {
        var request = new StartupDocument(invalid, baseDirectory).Take();
        if (request.Path is not null || request.Error is null) throw new InvalidOperationException("Invalid startup arguments accepted.");
    }
    if (OperatingSystem.IsWindows() && new StartupDocument(["NUL.adoc"], baseDirectory).Take().Path is not null)
        throw new InvalidOperationException("A Windows device alias was accepted as a document.");
    Console.WriteLine("PASS: startup path with spaces, relative path, no arguments, invalid and excess arguments, one-time consumption.");
}

var fixtures = Path.Combine(AppContext.BaseDirectory, "fixtures");
var a = new DocumentQuotes(Path.Combine(fixtures, "a/docs/sample.adoc"));
var b = new DocumentQuotes(Path.Combine(fixtures, "b/docs/sample.adoc"));
const string src = "../src/Example.cs";
var lines = File.ReadAllLines(Path.Combine(fixtures, "a/src/Example.cs"));
var cases = new (DocumentQuotes Doc, string File, string Selector, string Value, string Expected)[]
{
    (a, src, "lines", "12..25", string.Join("\n", lines[11..25])),
    (a, src, "lines", "7", "// end::first[]"),
    (a, src, "tag", "example", "// SINGLE-TAG-VISIBLE"),
    (a, src, "tags", "second;first", "// FIRST-TAG-VISIBLE\n// SECOND-TAG-VISIBLE"),
    (b, src, "lines", "1", "// SECOND-FOLDER-VISIBLE"),
    (a, src, "lines", "5..2", "［../src/Example.cs: 行範囲 5..2 を表示できません（全26行）。］"),
    (a, src, "lines", "999", "［../src/Example.cs: 行範囲 999 を表示できません（全26行）。］"),
    (a, src, "tags", "first;nope", "［../src/Example.cs: タグ nope が見つかりません。］"),
    (a, ".github/workflows/build.yml", "lines", "1", "name: quote-fixture"),
    (a, ".editorconfig", "lines", "1", "root = true"),
    (a, "../src/../Example.cs", "lines", "1", "［../src/../Example.cs: 引用元は文書フォルダ内または隣の src フォルダに置いてください。］"),
    (a, "../src/Missing.cs", "lines", "1", "［../src/Missing.cs: 引用元が見つかりません。］"),
    (a, "../other/File.cs", "lines", "1", "［../other/File.cs: 引用元は文書フォルダ内または隣の src フォルダに置いてください。］"),
    (a, "https://example.invalid/File.cs", "lines", "1", "［外部引用: この引用元に対応するプラグインを登録してください。］"),
    (a, "//example.invalid/share/File.cs", "lines", "1", "［//example.invalid/share/File.cs: ローカルの相対パスを指定してください。］")
};
foreach (var (doc, target, selector, value, expected) in cases)
{
    var actual = await doc.ReadAsync(new(target, selector, value));
    if (expected != actual) throw new InvalidOperationException($"{target} {selector}={value}: {actual}");
}
Console.WriteLine($"PASS: {cases.Length} document-relative quote and diagnostic cases.");

// Preserve the converter boundary distinction between absence and explicitly empty/null.
// Resolve through the same file-reading path used by initial and live previews.
var parsedRanges = new (string Attributes, string Expected)[]
{
    ("""{"lines":"2..3"}""", string.Join("\n", lines[1..3])),
    ("""{"tag":"example"}""", "// SINGLE-TAG-VISIBLE"),
    ("""{"tags":"second;first"}""", "// FIRST-TAG-VISIBLE\n// SECOND-TAG-VISIBLE"),
    ("""{"lines":"1","tag":"example"}""", "lines、tag、tags のいずれか一つで引用範囲を指定してください。"),
    ("""{"tag":"example","tags":""}""", "lines、tag、tags のいずれか一つで引用範囲を指定してください。"),
    ("{}", "lines、tag、tags のいずれか一つで引用範囲を指定してください。"),
    ("""{"lines":""}""", "行範囲  を表示できません（全26行）。"),
    ("""{"lines":null}""", "行範囲  を表示できません（全26行）。"),
    ("""{"tags":""}""", "タグ名を指定してください。"),
    ("""{"tag":null}""", "タグ名を指定してください。")
};
foreach (var (attributes, expected) in parsedRanges)
{
    var parsed = System.Text.Json.JsonSerializer.Deserialize<ParsedQuoteRequest>(
        "{\"target\":\"../src/Example.cs\",\"attributes\":" + attributes + "}",
        System.Text.Json.JsonSerializerOptions.Web)!;
    var reader = new DocumentQuotes(Path.Combine(fixtures, "a/docs/sample.adoc"));
    var quote = await reader.ReadPreviewAsync(parsed.ToQuoteRequest());
    var rejected = expected.EndsWith("。", StringComparison.Ordinal);
    if (quote.Text != (rejected ? $"［{src}: {expected}］" : expected) || quote.Succeeded == rejected)
        throw new InvalidOperationException($"Parsed range {attributes}: {quote.Text}");
    if (expected.StartsWith("lines、", StringComparison.Ordinal) && reader.Remaining != DocumentQuotes.DocumentLimit)
        throw new InvalidOperationException("An ambiguous citation consumed the reading budget.");
}
Console.WriteLine($"PASS: {parsedRanges.Length} parsed selection cases, no quota consumption for ambiguous/missing range.");

var root = Path.GetPathRoot(fixtures)!;
var immediatelyBelowRoot = Path.Combine(root, "docs");
if (!DocumentQuotes.IsWithinQuoteScope(immediatelyBelowRoot, ["..", "src", "Example.cs"]))
    throw new InvalidOperationException("A document beside src directly below the volume root must allow that reference.");
if (DocumentQuotes.IsWithinQuoteScope(root, ["..", "src", "Example.cs"]))
    throw new InvalidOperationException("A document in the volume root has no parent.");
Console.WriteLine("PASS: root-child document can refer to sibling src; volume root cannot ascend.");

await GitHubScenarios.RunAsync();

await PluginScenarios.RunAsync(Path.Combine(fixtures, "a/docs/sample.adoc"));

await BrowserScenarios.RunAsync();
await OwnerCredentialScenarios.RunAsync();
await SourceEditScenarios.RunAsync();

var exportDirectory = Directory.CreateTempSubdirectory("AsciiBlazor-Html-");
try
{
    var source = Path.Combine(exportDirectory.FullName, "design.adoc");
    var dest = Path.ChangeExtension(source, ".html");
    await File.WriteAllTextAsync(source, "= 原文");
    const string rendered = "<!doctype html><html lang='ja'><body>表示中の引用</body></html>";
    await DocumentExport.SaveAsync(source, dest, rendered, false);
    if (await File.ReadAllTextAsync(dest) != rendered) throw new Exception("Export changed the rendered snapshot.");
    foreach (var invalid in new[] { dest, source, "relative.html" })
    {
        try { await DocumentExport.SaveAsync(source, invalid, "unexpected", false); throw new Exception("Invalid export succeeded."); }
        catch (InvalidDataException) { }
    }
    if (await File.ReadAllTextAsync(dest) != rendered || await File.ReadAllTextAsync(source) != "= 原文")
        throw new Exception("Rejected save changed an existing document.");
    await DocumentExport.SaveAsync(source, dest, rendered + "\n", true);
    if (await File.ReadAllTextAsync(dest) != rendered + "\n" || Directory.GetFiles(exportDirectory.FullName).Length != 2)
        throw new Exception("Replacement failed or temporary files remain.");
    Console.WriteLine("PASS: HTML snapshot save, overwrite opt-in, source preservation and destination validation.");
}
finally { exportDirectory.Delete(true); }

const string visualSource = "\uFEFF= 原文\r\n\r\n同じ\n\n同じ\r\n\r\n----\n同じ\n----\n";
VisualSlot[] slots = [new(0, "= ", "原文"), new(2, "", "同じ"), new(4, "", "同じ")];
var visualResult = VisualTextEdits.Apply(visualSource, slots, [new(4, "𠮷田さんと𝟙"), new(0, "新しい題名")]);
if (visualResult != "\uFEFF= 新しい題名\r\n\r\n同じ\n\n𠮷田さんと𝟙\r\n\r\n----\n同じ\n----\n") throw new Exception("Unedited bytes changed.");
foreach (var rejected in new VisualTextEdit[][] {
    [new(7,"本文")], [new(4,"a"),new(4,"b")], [new(2,"a\nb")], [new(2,"include::file[]")], [new(0,"")],
    [new(2,"\u0301a")], [new(2,"a😀")], [new(2,"a\uD800")],
})
{
    try { VisualTextEdits.Apply(visualSource, slots, rejected); throw new Exception("Invalid visual edit accepted."); }
    catch (InvalidDataException) {}
}
Console.WriteLine("PASS: exact visual source line edits, repeated paragraphs, BOM/mixed line endings, rejected ambiguous and nonliteral input.");

const string cells = "\uFEFF|===\r\n| Same  | Same | Last\n|===\r\n\r\n____\nQuote\n____";
VisualSlot[] ranges = [new(1, "", "Same", 1, 2), new(1, "", "Same", 2, 10), new(5, "", "Quote")];
var editedCells = VisualTextEdits.Apply(cells, ranges, [new(1, "長い変更", 2), new(1, "A", 1), new(5, "短い引用")]);
if (editedCells != "\uFEFF|===\r\n| A  | 長い変更 | Last\n|===\r\n\r\n____\n短い引用\n____")
    throw new Exception("Table cells, separators or quotation delimiters did not round-trip.");
foreach (var invalid in new VisualTextEdit[][] { [new(1, "Extra", 3)], [new(1, "A|B", 1)], [new(5, "include::file[]")] })
{
    try { VisualTextEdits.Apply(cells, ranges, invalid); throw new Exception("Invalid cell/quote edit accepted."); }
    catch (InvalidDataException) {}
}
Console.WriteLine("PASS: independent cell spans on one line and quoted paragraph with exact bytes.");

{
    var ordinary = VisualVerification.For(visualResult, slots,
        [new(4, "𠮷田さんと𝟙"), new(0, "新しい題名")]);
    if (ordinary.Source != visualResult.TrimStart('\uFEFF') || ordinary.Live ||
        !ordinary.Checks.SequenceEqual([new ExpectedVisualText(4,0,"𠮷田さんと𝟙","","paragraph"),
            new ExpectedVisualText(0,0,"新しい題名","= ","paragraph")]))
        throw new Exception("Visual proof lost source, exact duplicate position, expected text or prefix.");
    var marked = VisualVerification.For(editedCells,
        [ranges[0] with { Kind = "cell" }, ranges[1] with { Kind = "cell" }, ranges[2] with { Kind = "quote" }],
        [new(1,"長い変更",2),new(5,"短い引用")]);
    if (marked.Live || !marked.Checks.SequenceEqual([new ExpectedVisualText(1,2,"長い変更","","cell"),
            new ExpectedVisualText(5,0,"短い引用","","quote")]))
        throw new Exception("Visual proof lost independent cell or quote identity.");
    var liveSlots = new VisualSlot[] { new(2,"","Same",1,2,"list-text"),new(3,"","Same",1,6,"block-text"),new(4,"","Same",Kind:"range") };
    var live = VisualVerification.For("* List\n\nNOTE: Body",liveSlots,[new(2,"List",1),new(3,"Body",1)]);
    if (!live.Live || !live.Checks.SequenceEqual([new ExpectedVisualText(2,1,"List","","list-text"),new ExpectedVisualText(3,1,"Body","","block-text")]))
        throw new Exception("Live parser selection or expected body type changed.");
    try { VisualVerification.For(visualResult,slots,[new(2,"Other",1)]); throw new Exception("Unknown part accepted."); }
    catch (InvalidDataException) { }
    Console.WriteLine("PASS: compact visual proof, BOM and mixed newline candidate, duplicate text and same-line cells, source kind and live parser selection.");
}

{
    const string before="\uFEFF* 親\r\n** 子\n+\r\n本文\r\n* [x] 済\n\n温度:: 摂氏\r\n";
    VisualSlot[] tags=[new(1,"","** 子",1,0,"list-text",ListPrefix:"** ",ListMarker:"**",ListParentLine:0,ListHasContinuation:true,ListAttachedThrough:3),
        new(4,"","* [x] 済",1,0,"list-text",ListPrefix:"* [x] ",ListMarker:"*"),
        new(6,"","温度::",1,0,"list-text",TermDelimiter:"::"),new(6,"","摂氏",2,5,"list-text")];
    VisualTextEdit[] changes=[new(1,"** 子供",1),new(4,"* [ ] 未",1),new(6,"気温;;",1),new(6,"度",2)];
    var actual=ElementSyntax.ApplyLive(before,new("",tags,null,0),changes);
    if(actual!="\uFEFF* 親\r\n** 子供\n+\r\n本文\r\n* [ ] 未\n\n気温;; 度\r\n" ||
        !ListStructure.ChangedTags(tags,changes).SetEquals([4,6]))throw new Exception("タグ編集が対象外の原文や改行を変更しました。");
    var sites=tags.Take(3).ToArray();
    if(!ListStructure.KeepsNeighbors(sites,sites,new HashSet<int>{4,6}) ||
        ListStructure.KeepsNeighbors(sites,[sites[0] with{ ListParentLine=4 },sites[1],sites[2]],new HashSet<int>{4,6}) ||
        ListStructure.KeepsNeighbors(sites,[sites[0] with{ ListHasContinuation=false },sites[1],sites[2]],new HashSet<int>{1}))
        throw new Exception("タグ編集で別項目や継続の移動を受理しました。");
    Console.WriteLine("PASS: raw list markers, check and definition edits preserve BOM, mixed line endings and unrelated ownership.");
}

static void ExpectElement(string expected, string actual)
{
    if (expected != actual) throw new Exception($"Unexpected element edit: [{actual}] expected [{expected}]");
}
var syntaxSource = "\uFEFF= 同じ\r\n\r\n同じ\n\n同じ\r\n";
VisualSlot[] syntaxSlots = [new(0, "= ", "同じ", Kind: "heading"), new(2, "", "同じ"), new(4, "", "同じ")];
var liveView = new VisualDocument("", syntaxSlots, 0, 2);
var imageSource="\uFEFF= 題\r\n\r\n.観測窓\nimage::before.svg[窓,80,40]\r\n\n次の段落";
var imageView=new VisualDocument("",[new(3,"","image::before.svg[窓,80,40]",Kind:"image")],0,2);
var afterImage=ElementSyntax.ApplyLive(imageSource,imageView,[new(3,"image::after.svg[夜,40,20]",Operation:"image")]);
ExpectElement(imageSource.Replace("image::before.svg[窓,80,40]","image::after.svg[夜,40,20]"),afterImage);
const string noCaptionImage = "= T\r\n\r\nimage::a.svg[Photo]\n\nFollowing";
var noCaptionView = new VisualDocument("",[new(2,"","image::a.svg[Photo]",Kind:"image")],0,2);
foreach (var imageBlocks in new[]{"image::a.svg[Photo]\n\n== Added", "== Added\n\nimage::a.svg[Photo]"})
    ExpectElement(noCaptionImage.Replace("image::a.svg[Photo]",imageBlocks.ReplaceLineEndings("\r\n")),ElementSyntax.ApplyLive(noCaptionImage,noCaptionView,[new(2,imageBlocks,Operation:"image-blocks")]));
try { ElementSyntax.ApplyLive(imageSource,imageView,[new(3,"== Added\n\nimage::before.svg[窓,80,40]",Operation:"image-blocks")]);throw new Exception("Caption moved to another block."); } catch (InvalidDataException) {}
var regionSource="\uFEFF= 題\r\n\r\n// 倍\n\n____\r\n本文A\n本文B\r\n____\r\n\n// 倍";
var regionView=new VisualDocument("",[new(2,"","// 倍",Kind:"range"),new(4,"","____\n本文A\n本文B\n____",Kind:"range",Count:4),new(9,"","// 倍",Kind:"range")],0,2);
ExpectElement(regionSource.Replace("本文B","本文乙").Replace("\r\n\n// 倍","\r\n\n// 末尾"),ElementSyntax.ApplyLive(regionSource,regionView,[new(9,"// 末尾",Operation:"range"),new(4,"____\n本文A\n本文乙\n____",Operation:"range")]));
try {ElementSyntax.ApplyLive(regionSource.Replace("本文A","別の値"),regionView,[new(4,"変更",Operation:"range")]);throw new Exception("Stale source span accepted.");}
catch(InvalidDataException){}
const string inlineTable = "[cols=\"1,1\"]\n|===\n|甲 |乙\n|丙 |丁\n|===";
var physicalTable = "\uFEFF= Test\r\n\n[cols=\"1,1\",options=\"header\"]\r\n|===\n|Same|Value\r\n|Same|Same\n|===\r\n\n|===\n|Same|Same\r\n|===";
var tableRaw = "[cols=\"1,1\",options=\"header\"]\n|===\n|Same|Value\n|Same|Same\n|===";
var ownedView = new VisualDocument("", [new(2,"",tableRaw,Kind:"range",Count:5,TableRange:true)], 0,2);
var gridUpdate=tableRaw.Replace("1,1","1,1,1").Replace("|Same|Value","|Same||Value\n|||").Replace("|Same|Same","|Same||Same");
var ownedEdit=new VisualTextEdit(2,gridUpdate,Operation:"range",LineMap:[0,1,2,-1,3,4]);
var expectedGrid=physicalTable.Replace("1,1","1,1,1").Replace("|Same|Value\r\n","|Same||Value\r\n|||\r\n").Replace("|Same|Same\n|===","|Same||Same\n|===");
var tablePath=Path.GetTempFileName();
try
{
    var encoding=new System.Text.UTF8Encoding(false,true);
    await File.WriteAllBytesAsync(tablePath,encoding.GetBytes(physicalTable));
    var gridBuffer=new DocumentEditBuffer(physicalTable);
    gridBuffer.AcceptVisual(ElementSyntax.ApplyLive(physicalTable,ownedView,[ownedEdit]));
    await gridBuffer.SaveAsync(tablePath);
    if (!(await File.ReadAllBytesAsync(tablePath)).SequenceEqual(encoding.GetBytes(expectedGrid)))
        throw new Exception("Empty row/column save changed unaffected bytes or another table.");
    var reopenedGrid=new DocumentEditBuffer(encoding.GetString(await File.ReadAllBytesAsync(tablePath)));
    if(reopenedGrid.Current!=expectedGrid||reopenedGrid.IsDirty)throw new Exception("Reopened grid differs.");
    try {ElementSyntax.ApplyLive(physicalTable,ownedView,[ownedEdit with{LineMap=[0,1,2,-1,2,4]}]);throw new Exception("Duplicate source row accepted.");}
    catch(InvalidDataException) {}
}
finally { File.Delete(tablePath); }
Console.WriteLine("PASS: local rectangular table structural edit, empty cells, BOM, mixed endings, independent neighbor and exact save/reopen.");

var tableEdit=ElementSyntax.ApplyLive(syntaxSource,liveView,[new(2,"同\n\n"+inlineTable+"\n\nじ",Operation:"replace")]);
ExpectElement(syntaxSource.Replace("同じ\n\n",("同\n\n"+inlineTable+"\n\nじ").ReplaceLineEndings("\r\n")+"\n\n"),tableEdit);
try {ElementSyntax.ApplyLive(syntaxSource,liveView,[new(0,"= 題名\n\n= 重複",Operation:"replace")]);throw new Exception("Second title accepted.");}
catch(InvalidDataException){}
var joined = new VisualDocument("", [new(0,"","Alpha"),new(2,"","Beta"),new(4,"","Gamma")],null,0);
ExpectElement("Al!mma",ElementSyntax.ApplyLive("Alpha\r\n\r\nBeta\n\nGamma",joined,
    [new(0,"Al!mma",Operation:"replace"),new(2,"",Operation:"join"),new(4,"",Operation:"join")]));
var codeView = new VisualDocument("", [new(2,"","var x = 3;\nConsole.WriteLine(x);",Kind:"code",Count:2)],null,0);
var codeSource = "[source,csharp]\r\n----\r\nvar x = 3;\nConsole.WriteLine(x);\r\n----";
ExpectElement(codeSource.Replace("var x","int x"),ElementSyntax.ApplyLive(codeSource,codeView,
    [new(2,"int x = 3;\nConsole.WriteLine(x);",Operation:"code")]));
ExpectElement(syntaxSource.Replace("= 同じ", "== 先頭").Replace("同じ\n\n", "前\r\n\r\n== 後\n\n"),
    ElementSyntax.ApplyLive(syntaxSource,liveView,[new(2,"前\n\n== 後",Operation:"replace"),new(0,"== 先頭",Operation:"replace")]));
ExpectElement(syntaxSource.Replace("= 同じ", "== 同じ"), ElementSyntax.Apply(syntaxSource, syntaxSlots, new(0, "== 同じ", Operation: "replace")));
ExpectElement(syntaxSource.Replace("\n\n同じ", "\n\n* 先頭項目\r\n* 次の項目\r\n\r\n同じ"), ElementSyntax.Apply(syntaxSource, syntaxSlots, new(4, "* 先頭項目\n* 次の項目", Operation: "before")));
ExpectElement(syntaxSource.Replace("同じ\n\n", "同じ\r\n\r\n=== 新節\n\n"), ElementSyntax.Apply(syntaxSource, syntaxSlots, new(2, "=== 新節", Operation: "after")));
ExpectElement("\uFEFF初め\r\n\r\n" + syntaxSource[1..], ElementSyntax.Apply(syntaxSource, [], new(-1, "初め", Operation: "start")));
ExpectElement(syntaxSource+"\r\n末尾\r\n", ElementSyntax.Apply(syntaxSource, [], new(-1, "末尾", Operation: "end")));
ExpectElement("\uFEFF= 空から", ElementSyntax.Apply("\uFEFF", [], new(-1, "= 空から", Operation: "end")));
ExpectElement("A"+Environment.NewLine+Environment.NewLine+"B", ElementSyntax.Apply("A", [], new(-1, "B", Operation: "end")));
ExpectElement("A\r\n\r\nB\r\n", ElementSyntax.Apply("A\r\n", [new(0, "", "A")], new(0, "B", Operation: "after")));
foreach (var (source, slot, operation) in new[] {
    ("[role]\r\nP", new VisualSlot(1,"","P"), "before"),
    ("= Title\nAuthor",new VisualSlot(0,"= ","Title",Kind:"heading"),"after"),
    ("|X",new VisualSlot(0,"","X",1,1,"cell"),"replace"),
    ("Other",new VisualSlot(0,"","Wrong"),"replace")
})
{
    try { ElementSyntax.Apply(source,[slot], new(slot.Line, "X", Operation: operation)); throw new Exception("Unsafe boundary accepted."); }
    catch (InvalidDataException) { }
}
Console.WriteLine("PASS: exact element syntax replacement, duplicate positions, boundary insertion, empty file and BOM/mixed newlines.");

var withHeader = "= Report\nJane Doe\n:product: Duck\n\nThe {product}";
var titleSlot = new VisualSlot(0, "= ", "Report", Kind: "heading");
ExpectElement(withHeader.Replace("The {product}", "Intro\n\nThe {product}"), ElementSyntax.Apply(withHeader, [titleSlot], new(-1,"Intro",Operation:"start"), 0, 4));
ExpectElement(withHeader.Replace("The {product}", "Intro\n\nThe {product}"), ElementSyntax.Apply(withHeader, [titleSlot], new(0,"Intro",Operation:"after"), 0, 4));
foreach (var invalid in new[] {new VisualTextEdit(0,"== Report",Operation:"replace"), new VisualTextEdit(-1,"= Second",Operation:"end"), new VisualTextEdit(0,"Intro",Operation:"before")})
{
    try { ElementSyntax.Apply(withHeader,[titleSlot],invalid,0,4); throw new Exception("An unsafe document header edit was accepted."); }
    catch (InvalidDataException) { }
}

const string sectionSource = "\uFEFF= Title\r\n\r\n== Section\nBody";
VisualSlot[] sectionSlots = [new(0,"= ","Title",Kind:"heading"), new(2,"== ","Section",Kind:"heading"),new(3,"","Body")];
foreach (var replacement in new[] {"Section", "* Section", ". Section"})
{
    ExpectElement("\uFEFF= Title\r\n\r\n"+replacement+"\n\r\nBody", ElementSyntax.Apply(sectionSource,sectionSlots,new(2,replacement,Operation:"replace"),0,2));
    var separated = sectionSource.Replace("\nBody","\n\nBody");
    ExpectElement(separated.Replace("== Section",replacement), ElementSyntax.Apply(separated,sectionSlots,new(2,replacement,Operation:"replace"),0,2));
}
ExpectElement("== First\n\n* Second\n\nBody", ElementSyntax.Apply("== First\n== Second\nBody",[new(0,"== ","First",Kind:"heading"),new(1,"== ","Second",Kind:"heading"),new(2,"","Body")],new(1,"* Second",Operation:"replace")));
try {
    ElementSyntax.Apply("[#section]\n== Section\nBody",[new(1,"== ","Section",Kind:"heading")],new(1,"Section",Operation:"replace"));
    throw new Exception("Ambiguous preceding block attribute was detached.");
} catch (InvalidDataException) { }

// The same fixtures are exercised by the real renderer in Verify-ElementSyntax.html.
{
    const string source = "= T\r\n\r\n前は *同じ語* を確認。\r\n後は *同じ語* を修正。\n\n別の段落。 +\r\n明示改行の後。\r\n";
    var view = new VisualDocument("", [
        new(2, "", "前は *同じ語* を確認。\n後は *同じ語* を修正。", Kind: "range", Count: 2),
        new(5, "", "別の段落。 +\n明示改行の後。", Kind: "range", Count: 2)], 0, 2);
    var edited = ElementSyntax.ApplyLive(source, view, [
        new(2, "前は *同じ語* を確認。\n後は *同追じ語* を修正。", Operation: "range"),
        new(5, "別の段落。 +\n明追示改行の後。", Operation: "range")]);
    if (edited != source.Replace("後は *同じ語*", "後は *同追じ語*").Replace("明示改行の後。", "明追示改行の後。"))
        throw new InvalidDataException("Multi-line paragraph changed adjacent source or mixed newlines.");
    Console.WriteLine("PASS: multi-line repeated inline edit and hardbreak retain mixed newlines and neighboring text.");
}
{
    const string original = "\uFEFFNOTE: Same\r\n\r\n Same\nNeighbor";
    var view = new VisualDocument("", [new(0, "", "Same", 1, 6, "block-text"), new(2, "", "Same", 1, 1, "block-text")], null, 0);
    var result = ElementSyntax.ApplyLive(original, view, [new(0, "Same!", 1), new(2, "Same?", 1)]);
    if (result != "\uFEFFNOTE: Same!\r\n\r\n Same?\nNeighbor") throw new InvalidDataException("Block editing changed the prefix, line endings or a neighbor.");
    Console.WriteLine("PASS: one-line parser-owned block bodies preserve their prefix, BOM, line endings and neighbors.");
}
{
    static VisualSlot Item(int line, int? parent, string marker, string text, string? prefix = null, bool continuation = false) =>
        new(line, "", text, Part: 1, Offset: (prefix ?? marker + " ").Length, Kind: "list-text",
            ListPrefix: prefix ?? marker + " ", ListMarker: marker, ListRootLine: 0, ListParentLine: parent, ListHasContinuation: continuation);
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
    VisualSlot[] list = [Item(0, null, "*", "A"), Item(1, 0, "**", "B"),
        Item(2, 1, "***", "C"), Item(3, 0, "**", "D"), Item(4, null, "*", "E")];
    const string original = "\uFEFF* A\r\n** B\n*** C\r\n** D\n* E";
    var indent = ListStructure.Apply(original, list, 3, "indent", 1, 1);
    Require(indent.Source == original.Replace("** D", "*** D") && indent.Focus == new ListFocus(3, 1),
        "Indent must preserve neighboring lines, CRLF/BOM and caret.");
    Require(ListStructure.Verify(indent, [list[0],list[1],list[2],Item(3,1,"***","D"),list[4]]), "Indent parent proof");
    Require(!ListStructure.Verify(indent, list), "Unexpected list structure accepted after indentation");
    var outdent = ListStructure.Apply(original, list, 1, "outdent", 1, 1);
    Require(outdent.Source == "\uFEFF* A\r\n** D\n* B\r\n** C\n* E" && outdent.Focus == new ListFocus(2, 1),
        "Outdent must move the subtree after remaining siblings without changing their ancestry.");
    Require(ListStructure.Verify(outdent, [list[0],Item(1,0,"**","D"),Item(2,null,"*","B"),Item(3,2,"**","C"),list[4]]),
        "Outdent parent proof");
    var enter = ListStructure.Apply(original, list, 1, "enter", 1, 1);
    Require(enter.Source == "\uFEFF* A\r\n** B\n*** C\r\n** {empty}\r\n** D\n* E" && enter.Focus == new ListFocus(3, 0, true),
        "Enter inserts after the existing subtree, not before its children.");
    const string mixed = "\uFEFF* A\r\n* B\n. C\r\n.. D\n+\r\nKept paragraph\n* E";
    VisualSlot[] tree = [Item(0,null,"*","A"),Item(1,null,"*","B"),Item(2,1,".","C"),Item(3,2,"..","D",continuation:true) with { ListAttachedThrough = 5 },Item(6,null,"*","E")];
    var deeper = ListStructure.Apply(mixed, tree, 1, "indent", 1, 1);
    var nestedTree = tree.ToArray();
    nestedTree[1] = Item(1,0,"**","B");
    Require(deeper.Source == mixed.Replace("* B","** B") && ListStructure.Verify(deeper, nestedTree),
        "Tab changes the selected marker while preserving numbered descendants and their continuation.");
    Require(!ListStructure.Verify(deeper, [..nestedTree[..3],Item(3,2,"..","D"),nestedTree[4]]), "Lost continuation ownership was not detected.");
    var shallower = ListStructure.Apply(deeper.Source, nestedTree, 1, "outdent", 1, 1);
    Require(shallower.Source == mixed && ListStructure.Verify(shallower, tree), "Shift+Tab restores the exact mixed list bytes.");
    const string formatted = "* A\n* Before\n** *bold*\n* C";
    VisualSlot[] formattedTree = [Item(0,null,"*","A"),Item(1,null,"*","Before"),Item(2,1,"**","*bold*"),Item(3,null,"*","C")];
    var indented = ListStructure.Apply(formatted, formattedTree, 1, "indent", 2, 2);
    Require(indented.Source == "* A\n** Before\n*** *bold*\n* C" && ListStructure.Verify(indented,[formattedTree[0],Item(1,0,"**","Before"),Item(2,1,"***","*bold*"),formattedTree[3]]), "Formatted descendant stays under its actual owner.");
    Require(!ListStructure.Verify(indented,[formattedTree[0],Item(1,0,"**","Before"),Item(2,0,"**","*bold*"),formattedTree[3]]), "Changed parent of noneditable formatted descendant was accepted.");
    var split = ListStructure.Apply(formatted, formattedTree, 1, "enter", 2, 2);
    Require(split.Source == "* A\n* Be\n** *bold*\n* fore\n* C" && ListStructure.Verify(split,[formattedTree[0],Item(1,null,"*","Be"),formattedTree[2],Item(3,null,"*","fore"),Item(4,null,"*","C")]), "Enter preserves formatted child under the first item.");
    const string owned = "Term:: Detail\n* A\n* B";
    var ownA = Item(1,null,"*","A") with { ListRootLine=1, ListOwnerLine=0 };
    var ownB = Item(2,null,"*","B") with { ListRootLine=1, ListOwnerLine=0 };
    var ownIndent = ListStructure.Apply(owned,[ownA,ownB],2,"indent",1,1);
    Require(ListStructure.Verify(ownIndent,[ownA,ownB with { ListParentLine=1,ListMarker="**",ListPrefix="** " }]),"An ordered or unordered sublist of a description item has an external owner.");
    Require(!ListStructure.Verify(ownIndent,[ownA,ownB with { ListParentLine=1,ListMarker="**",ListPrefix="** ",ListOwnerLine=null }]),"Detached description owner accepted.");
    const string attached = "\uFEFF* Start\r\n+\nKept\r\nsecond line\n* Neighbor";
    var attachment = Item(0,null,"*","Start",continuation:true) with { ListAttachedThrough = 3 };
    var continuation = ListStructure.Apply(attached, [attachment,Item(4,null,"*","Neighbor")], 0, "enter", 2, 2);
    Require(continuation.Source == "\uFEFF* St\r\n+\nKept\r\nsecond line\n* art\n* Neighbor" &&
        ListStructure.Verify(continuation, [attachment with { Original = "St" },Item(4,null,"*","art"),Item(5,null,"*","Neighbor")]) &&
        continuation.Focus == new ListFocus(4,0), "Enter inserts the next sibling after the exact attached paragraph.");
    var task = ListStructure.Apply("* [x] Done", [Item(0,null,"*","Done","* [x] ")], 0, "enter", 4, 4);
    Require(task.Source == "* [x] Done\n* [ ] {empty}", "The new checklist item must be unchecked.");
    var exit = ListStructure.Apply("* A\r\n* {empty}\r\n", [Item(0,null,"*","A"), Item(1,null,"*","{empty}")], 1, "enter", 0, 0);
    Require(exit.Source == "* A\r\n\r\n{empty}\r\n" && exit.Focus == new ListFocus(2,0,true), "Exit empty list item.");
    Require(ListStructure.RebaseLine(3, "A\r\nB\nC\r\n* D", 0, 1, "A\r\nSecond") == 4, "Track item through preceding block insertion.");
    Require(ListStructure.RebaseLine(3, "A\r\nB\nC\r\n* D", 8, 11, "* D revised") == 3, "Track unchanged physical list line.");
    var draftSource = "* First\r\n* Last";
    var draftView = new VisualDocument("", [
        new(0, "* ", "First", Kind: "item"), new(1, "* ", "Last", Kind: "item")], null, 0);
    var trackedLine = -1;
    var draft = ElementSyntax.ApplyLive(draftSource, draftView, [
        new(0, "* First\n\n* {empty}", Operation: "replace")], trackReplacement: (before, edit, from, to, text) =>
        trackedLine = ElementSyntax.PhysicalLine(before, from) +
            ElementSyntax.PhysicalLine(text, ElementSyntax.PlacedOffset(edit.Text, text, "* {empty}", 2)));
    Require(draft == "* First\r\n\r\n* {empty}\r\n* Last" && trackedLine == 2, "Locate an unsaved newly inserted item.");
    var draftIndent = ListStructure.Apply(draft, [
        Item(0,null,"*","First"),Item(2,null,"*","{empty}"),Item(3,null,"*","Last")], trackedLine, "indent", 0, 0);
    Require(draftIndent.Source == draft.Replace("* {empty}", "** {empty}") && draftIndent.Focus == new ListFocus(2,0,true),
        "Tab applies to the newly created empty item, not the original item.");
    foreach (var invalid in new[] { "indent", "outdent" })
    {
        try { ListStructure.Apply(original, list, 0, invalid, 0, 0); throw new Exception("Unsupported level edit accepted."); }
        catch (InvalidDataException) { }
    }
    try {
        ListStructure.Apply("* A\n+\nText\n* B", [Item(0,null,"*","A",continuation:true),Item(3,null,"*","B")], 0, "enter", 1, 1);
        throw new Exception("Unproven continuation range accepted.");
    } catch (InvalidDataException) { }
    Console.WriteLine("PASS: structural list edit, subtree/indent/outdent/checklist/empty exit/caret/source and parser topology.");
}

void VerifyLiveList(string source, string expected, params VisualTextEdit[] edits)
{
    var slots = source.Split('\n').Select((line,i) => (line,i)).Where(x=>x.line.Length>0).Select(x =>
    {
        var prefix = x.line.StartsWith(". ") ? ". " : x.line.StartsWith("* ") ? "* " : x.line.StartsWith("== ") ? "== " : "";
        return new VisualSlot(x.i,prefix,x.line[prefix.Length..],Kind:prefix=="== "?"heading":prefix.Length>0?"item":"paragraph");
    }).ToArray();
    var actual=ElementSyntax.ApplyLive(source,new VisualDocument("",slots,null,0),edits);
    ExpectElement(expected,actual);
}
VerifyLiveList("Alpha\n\nBeta\n\nAfter", ". Alpha\n\n. Beta\n\nAfter", new VisualTextEdit(0,". Alpha",Operation:"replace"),new VisualTextEdit(2,". Beta",Operation:"replace"));
VerifyLiveList("Alpha\n\n. Beta\n\nAfter", ". Alpha\n\n. Beta\n\nAfter", new VisualTextEdit(0,". Alpha",Operation:"replace"));
VerifyLiveList(". Alpha\n\nBeta\n\nAfter", ". Alpha\n\n. Beta\n\nAfter", new VisualTextEdit(2,". Beta",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter","Alpha\n\n. Beta\n\nAfter",new VisualTextEdit(0,"Alpha",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter",". Alpha\n\nBeta\n\nAfter",new VisualTextEdit(1,"Beta",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n. Gamma\n\nAfter",". Alpha\n\n//\n\n* Beta\n\n//\n\n. Gamma\n\nAfter",new VisualTextEdit(1,"* Beta",Operation:"replace"));
VerifyLiveList("== Alpha\n\n== Beta\n\nAfter",". Alpha\n\n. Beta\n\nAfter",new VisualTextEdit(0,". Alpha",Operation:"replace"),new VisualTextEdit(2,". Beta",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter",". Alpha\n\n. Gamma\n. Beta\n\nAfter",new VisualTextEdit(0,". Alpha\n\n. Gamma",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter","== Alpha\n\n. Beta\n\nAfter",new VisualTextEdit(0,"== Alpha",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter",". Alpha\n\n== Beta\n\nAfter",new VisualTextEdit(1,"== Beta",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta\n\nAfter",". Alpha\n\nNew\n\n. Beta\n\nAfter",new VisualTextEdit(0,". Alpha\n\nNew",Operation:"replace"));
VerifyLiveList(". Alpha\n. Beta","* Alpha\n* Beta",new VisualTextEdit(0,"* Alpha",Operation:"replace"),new VisualTextEdit(1,"* Beta",Operation:"replace"));
VerifyLiveList("== Section\n\nAlpha\n\nBeta","* Section\n\nAXta",new VisualTextEdit(0,"* Section",Operation:"replace"),new VisualTextEdit(2,"AXta",Operation:"replace"),new VisualTextEdit(4,"",Operation:"join"));
VerifyLiveList("* Section\n\nAlpha\n\nBeta","Section\n\nAXta",new VisualTextEdit(0,"Section",Operation:"replace"),new VisualTextEdit(2,"AXta",Operation:"replace"),new VisualTextEdit(4,"",Operation:"join"));
Console.WriteLine("PASS: fourteen adjacent list and selection operations produce independent source blocks.");
Console.WriteLine("PASS: heading-to-paragraph/list replacement preserves adjacent body and mixed newlines.");

// Opening a read handle before the append begins is a real sharing conflict on
// Windows. The test driver must wait for the app's completion before reading.
if (OperatingSystem.IsWindows())
{
    var appendPath = Path.Combine(Path.GetTempPath(), $"ascii-append-share-{Guid.NewGuid():N}.adoc");
    const string originalAppend = "= 選択画面による引用\n";
    const string suffixAppend = "\n\n[source]\n----\ninclude::Example.cs[lines=7]\n----\n";
    try
    {
        await File.WriteAllTextAsync(appendPath, originalAppend);
        using (var reader = new FileStream(appendPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try
            {
                await DocumentAppend.SaveAsync(appendPath, originalAppend, suffixAppend);
                throw new InvalidOperationException("Exclusive append unexpectedly passed an open reader.");
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33) { }
        }
        if (File.ReadAllText(appendPath) != originalAppend) throw new InvalidOperationException("Blocked append changed the file.");
        await DocumentAppend.SaveAsync(appendPath, originalAppend, suffixAppend);
        if (File.ReadAllText(appendPath) != originalAppend + suffixAppend) throw new InvalidOperationException("Append after the read handle closed failed.");
        Console.WriteLine("PASS: Windows append sharing conflict preserves original; app append after read handle closes is exact.");
    }
    finally { File.Delete(appendPath); }
}

// Placement records are derived from the actual C# replacements. Identical
// authored table strings are never associated with a different table.
{
    const string table = "|===\n|Left|Right\n|Other|Same\n|===";
    const string changed = "|===\n|After|Right\n|Other|Same\n|===";
    var placeholder = System.Text.Json.JsonDocument.Parse("[]").RootElement.Clone();
    var proof = new TableCheck(changed, placeholder, Caption:"Table 2. 結合セル");
    var source = "= T\r\n:project: Mercury\n\n" + table + "\r\n\n:project: Venus\n\n" + table;
    var placementSlots = new VisualSlot[] {
        new(1,"",":project: Mercury",Kind:"range"),
        new(3,"",table,Kind:"range",Count:4,TableRange:true),
        new(10,"",table,Kind:"range",Count:4,TableRange:true)
    };
    var edits = new VisualTextEdit[] {
        new(1,":project: Mercury\n:unused: Other",Operation:"range"),
        new(3,changed,Operation:"range",TableChecks:[proof]),
        new(10,changed,Operation:"range",TableChecks:[proof])
    };
    var placed = new List<PlacedTableCheck>();
    var actual = ElementSyntax.ApplyLive(source,new VisualDocument("",placementSlots,0,3),edits,placed);
    var placementLines = actual.ReplaceLineEndings("\n").Split('\n');
    if (!placed.Select(p=>p.Line).Order().SequenceEqual(new[]{4,11}) ||
        placed.Any(p=>string.Join("\n",placementLines.Skip(p.Line).Take(4))!=changed))
        throw new InvalidOperationException("Repeated table placements did not retain exact final line identity");

    var context = new Dictionary<string,string> { ["project"] = "Mercury" };
    placementSlots[1] = placementSlots[1] with { TableContext = context };
    var plan = TableVerification.For(actual, placementSlots, edits, placed);
    if (plan is null || plan.Candidate != actual || !plan.Placements.Select(p => p.Line).Order().SequenceEqual([4,11])
        || plan.Placements.Any(p => p.Caption != proof.Caption)
        || !plan.Ranges.SequenceEqual([new TableFragment(changed,context), new TableFragment(changed,null)]))
        throw new InvalidOperationException("Table verification lost the final candidate, placement, or scoped context");
    var rawOnly = TableVerification.For(actual, placementSlots, [edits[1] with { TableChecks = null }], []);
    if (rawOnly is not { Candidate: null, Placements.Length: 0, Ranges.Length: 1 } ||
        rawOnly.Ranges[0] != new TableFragment(changed,context) ||
        TableVerification.For(actual, placementSlots, [edits[0]], []) is not null)
        throw new InvalidOperationException("Unrelated edits or the full document were sent for a local range check");
    foreach (var broken in new[] { placed.Take(1).ToList(), new List<PlacedTableCheck> { placed[0], placed[0] } })
    {
        try { TableVerification.For(actual,placementSlots,edits,broken); throw new InvalidOperationException("Incomplete or duplicate table proof accepted"); }
        catch (InvalidDataException) { }
    }
    // Two equal new tables within one replacement: only the second has a proof.
    var inserted = "Before\n\n"+changed+"\n\n"+changed+"\n\nAfter";
    placed.Clear();
    actual=ElementSyntax.ApplyLive("Before",new VisualDocument("",[new(0,"","Before")],null,0),
        [new(0,inserted,Operation:"replace",TableChecks:[proof with { RelativeLine=7 }])],placed);
    if (placed.Count!=1||placed[0].Line!=7||actual.ReplaceLineEndings("\n")!=inserted)
        throw new InvalidOperationException("Repeated inserted tables within one replacement lost location");
    Console.WriteLine("PASS: exact table proof placement after preceding edits and duplicate tables in one replacement.");
}

await LiveQuoteScenarios.RunAsync();
