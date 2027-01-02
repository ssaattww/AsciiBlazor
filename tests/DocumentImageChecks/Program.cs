using AsciiBlazor.Preview;

ImageMacroChecks.Verify();

var first = Path.Combine(AppContext.BaseDirectory, "fixtures", "first", "images.adoc");
var second = Path.Combine(AppContext.BaseDirectory, "fixtures", "second", "images.adoc");

foreach (var (path, target, mime) in new[]
{
    (first, "figures/mark.svg", "image/svg+xml"), (first, "figures/plan.dio.svg", "image/svg+xml"),
    (first, "figures/tile.png", "image/png"), (first, "figures/photo.jpg", "image/jpeg"),
    (second, "figures/tile.png", "image/png")
})
{
    var actual = await new DocumentImages(path).ReadAsync(target);
    var bytes = await File.ReadAllBytesAsync(Path.Combine(Path.GetDirectoryName(path)!, target));
    if (target.EndsWith(".dio.svg", StringComparison.Ordinal))
    {
        var xml = System.Xml.Linq.XElement.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(actual.Split(',')[1])));
        var raw = System.Xml.Linq.XElement.Parse(System.Text.Encoding.UTF8.GetString(bytes));
        if (xml.Attribute("content") is not null || raw.Attribute("content") is null || !xml.Elements().Any() || !System.Linq.Enumerable.SequenceEqual(xml.Elements().Select(e => e.ToString()), raw.Elements().Select(e => e.ToString()))) throw new Exception("Editable model escaped into presentation or visible geometry changed.");
        continue;
    }
    if (actual != $"data:{mime};base64,{Convert.ToBase64String(bytes)}")
        throw new InvalidOperationException("Wrong file or media type: " + target);
}

foreach (var (target, reason) in new[]
{
    ("figures/missing.png", "画像ファイルが見つかりません。"),
    ("../second/figures/tile.png", "画像は選択した文書のフォルダ内に置いてください。"),
    ("figures/example.bmp", "対応形式は SVG・PNG・JPEG です。"),
    ("https://example.invalid/graphic.png", "文書フォルダを基準とするローカルの相対パスを指定してください。"),
    ("//example.invalid/art/graphic.png", "文書フォルダを基準とするローカルの相対パスを指定してください。"),
    ("NUL.png", "文書フォルダを基準とするローカルの相対パスを指定してください。")
})
{
    if (await new DocumentImages(first).ReadAsync(target) != reason)
        throw new InvalidOperationException("Wrong failure message: " + target);
}
Console.WriteLine("PASS: four ordinary images unchanged; editable SVG retains visible geometry only; six unavailable references explained.");

await EditableDiagramChecks.RunAsync();
DiagramAssetChecks.Run(args);

var workspace = new FolderWorkspace(Path.Combine(AppContext.BaseDirectory, "fixtures"));
foreach (var (parent, width, height) in new[] { ("first", 24, 12), ("second", 10, 25) })
{
    var document = workspace.List(parent).Single(e => e.Kind == EntryKind.Document && e.Name == "images.adoc");
    var list = workspace.List(parent + "/figures");
    var tile = list.Single(e => e.Kind == EntryKind.Image && e.Name == "tile.png");
    var actual = await new DocumentImages(workspace.Resolve(document.RelativePath)).ReadAsync("figures/tile.png");
    var bytes = Convert.FromBase64String(actual.Split(',')[1]);
    var expected = await File.ReadAllBytesAsync(workspace.Resolve(tile.RelativePath));
    if (!bytes.SequenceEqual(expected) ||
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) != width ||
        System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) != height)
        throw new InvalidOperationException("Wrong document/image identity: " + parent);
}
foreach (var invalid in new[] { "../neighbor.adoc", "/outside", "foo/../images.adoc", @"foo\bar.adoc" })
{
    try { workspace.Resolve(invalid); throw new Exception("Invalid path accepted: " + invalid); }
    catch (InvalidDataException) { }
}
Console.WriteLine("PASS: folder entries preserve relative paths, image identity and boundaries.");

var scratch = Directory.CreateTempSubdirectory("asciiblazor-workspace-");
try
{
    var root = scratch.CreateSubdirectory("root");
    var sibling = scratch.CreateSubdirectory("sibling");
    await File.WriteAllTextAsync(Path.Combine(sibling.FullName, "outside.adoc"), "= Sibling");
    var link = Path.Combine(root.FullName, "linked");
    try { Directory.CreateSymbolicLink(link, sibling.FullName); }
    catch (Exception ex) when (OperatingSystem.IsWindows() && (ex is UnauthorizedAccessException || (ex.HResult & 0xffff) == 1314))
    {
        Console.WriteLine("SKIP: Windows account lacks symbolic-link creation rights.");
        return;
    }
    var selected = new FolderWorkspace(root.FullName);
    if (selected.List("").Any(e => e.Name == "linked")) throw new Exception("Linked folder was listed.");
    try { selected.Resolve("linked/outside.adoc"); throw new Exception("Linked path was accepted."); }
    catch (InvalidDataException) { }
    Console.WriteLine("PASS: linked directory excluded from both listing and direct selection.");
}
finally { scratch.Delete(recursive: true); }
