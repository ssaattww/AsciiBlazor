using AsciiBlazor.Preview;
using System.Text;
using System.Xml.Linq;

static class EditableDiagramChecks
{
    internal static async Task RunAsync()
    {
        var dir = Directory.CreateTempSubdirectory("asciiblazor-editable-diagram-");
        try
        {
            const string hidden = "SECOND-PAGE-PRIVATE-515";
            var model = """<mxfile><diagram name="ページ1"><mxGraphModel/></diagram><diagram name="SECOND-PAGE-PRIVATE-515"><mxGraphModel/></diagram></mxfile>""";
            XNamespace svg = "http://www.w3.org/2000/svg", html = "http://www.w3.org/1999/xhtml";
            var figure = new XElement(svg + "svg", new XAttribute("content", model),
                new XElement(svg + "metadata", hidden),
                new XElement(svg + "foreignObject", new XElement(html + "p", "日本語の表示")));
            var draft = figure.ToString(SaveOptions.DisableFormatting);
            var doc = Path.Combine(dir.FullName, "report.adoc");
            await File.WriteAllTextAsync(doc, "image::図.dio.svg[]");
            const string name = "図.dio.svg";
            var file = Path.Combine(dir.FullName, name);
            dir.CreateSubdirectory("assets");
            var inAssets = EditableDiagramSvg.Create(doc, "./assets/" + name);
            await inAssets.SaveAsync(draft);
            if ((await EditableDiagramSvg.OpenAsync(doc, "assets/" + name))?.Model != model ||
                (await EditableDiagramSvg.OpenAsync(doc, "./assets/" + name))?.Model != model ||
                !(await new DocumentImages(doc).ReadAsync("./assets/" + name)).StartsWith("data:image/svg+xml;base64,"))
                throw new Exception("Relative dot path did not save/reopen/display the same figure.");
            foreach (var invalid in new[] { "../outside.dio.svg", "%2e%2e/outside.dio.svg", "/outside.dio.svg", "https://example.invalid/outside.dio.svg", "assets/../outside.dio.svg" })
            {
                try { EditableDiagramSvg.Create(doc, invalid); throw new Exception("Unsafe figure path accepted: " + invalid); }
                catch (InvalidDataException) { }
            }
            var newEditor = EditableDiagramSvg.Create(doc, name);
            if (File.Exists(file)) throw new Exception("Opening/cancelling new diagram wrote a file.");
            await newEditor.SaveAsync(draft);
            var initial = await File.ReadAllBytesAsync(file);
            var edit = await EditableDiagramSvg.OpenAsync(doc, name);
            if (edit?.Model != model) throw new Exception("Hidden page not available for editing.");
            var display = await new DocumentImages(doc).ReadAsync(name);
            var shown = XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(display.Split(',')[1])));
            if (shown.Attribute("content") != null || shown.ToString().Contains(hidden) ||
                shown.Descendants(html + "p").Single().Value != "日本語の表示" ||
                !(await File.ReadAllBytesAsync(file)).SequenceEqual(initial)) throw new Exception("Display leaked source pages, lost text, or changed SVG.");
            string edited = draft.Replace("日本語の表示","編集後の表示");
            await edit.SaveAsync(edited);
            if (!File.ReadAllText(file).Contains("編集後の表示") || (await EditableDiagramSvg.OpenAsync(doc,name))?.Model != model)
                throw new Exception("Reopen lost model or visible changes.");
            var external = "他のアプリが保存した内容";
            await File.WriteAllTextAsync(file, external);
            try { await edit.SaveAsync(draft); throw new Exception("Concurrent write accepted."); }
            catch (InvalidDataException) { }
            if (await File.ReadAllTextAsync(file) != external) throw new Exception("Concurrent file overwritten.");
            try { await newEditor.SaveAsync(draft); throw new Exception("New file overwrote later creation."); }
            catch (IOException) { }
            if (await File.ReadAllTextAsync(file) != external || dir.EnumerateFiles("*.tmp").Any())
                throw new Exception("Failed new write changed original or left temporary file.");
            var ordinary = """<svg xmlns="http://www.w3.org/2000/svg"><text>ふつうの画像</text></svg>""";
            await File.WriteAllTextAsync(file, ordinary);
            if (await EditableDiagramSvg.OpenAsync(doc, name) != null) throw new Exception("Standard SVG claimed by editor.");
            try { await newEditor.SaveAsync(ordinary); throw new Exception("Damaged model accepted."); }
            catch (InvalidDataException) { }
            if (await File.ReadAllTextAsync(file) != ordinary) throw new Exception("Save failure changed original.");
            var doctype = "<!DOCTYPE svg>" + ordinary;
            await File.WriteAllTextAsync(file, doctype);
            if (await EditableDiagramSvg.OpenAsync(doc, name) != null ||
                await new DocumentImages(doc).ReadAsync(name) != "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(doctype)))
                throw new Exception("An ordinary SVG with a DOCTYPE is no longer displayed as-is.");
            try { await newEditor.SaveAsync("<!DOCTYPE svg>" + draft); throw new Exception("A DOCTYPE in an editable model was accepted."); }
            catch (System.Xml.XmlException) { }
            if (await File.ReadAllTextAsync(file) != doctype) throw new Exception("Invalid edit overwrote a standard SVG.");
            // An actual blank draw.io export has 1px × 1px and an empty visible group.
            var blank = new XElement(svg + "svg", new XAttribute("width","1px"), new XAttribute("height","1px"),
                new XAttribute("viewBox","0 0 1 1"), new XAttribute("content",model), new XElement(svg + "g"));
            var blankRaw = blank.ToString(SaveOptions.DisableFormatting);
            await File.WriteAllTextAsync(file, blankRaw);
            var blankImages = new DocumentImages(doc);
            var blankDisplay = await blankImages.ReadAsync(name);
            var shownBlank = XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(blankDisplay.Split(',')[1])));
            if (!blankImages.SmallEditableFigures.SetEquals([name]) || shownBlank.Attribute("content") is not null ||
                shownBlank.Attribute("width")?.Value != "1px" || shownBlank.Attribute("height")?.Value != "1px" ||
                (await EditableDiagramSvg.OpenAsync(doc,name))?.Model != model || await File.ReadAllTextAsync(file) != blankRaw)
                throw new Exception("Empty editable diagram lost its model, unchanged sharing dimensions or editing affordance.");
            blank.Attribute("content")!.Remove();
            await File.WriteAllTextAsync(file, blank.ToString(SaveOptions.DisableFormatting));
            var ordinaryTiny = new DocumentImages(doc);
            await ordinaryTiny.ReadAsync(name);
            if (ordinaryTiny.SmallEditableFigures.Count != 0) throw new Exception("A normal 1x1 SVG was offered to the diagram editor.");
            blank.SetAttributeValue("content", model);
            blank.SetAttributeValue("width", "200px");
            await File.WriteAllTextAsync(file, blank.ToString(SaveOptions.DisableFormatting));
            var nonBlank = new DocumentImages(doc);
            await nonBlank.ReadAsync(name);
            if (nonBlank.SmallEditableFigures.Count != 0) throw new Exception("A normal-sized editable figure was given a redundant button.");
            Console.WriteLine("PASS: only an editable 1x1 SVG gets an editing affordance; display remains 1x1, model and original unchanged.");
            Console.WriteLine("PASS: 2-page editable SVG preserved; HTML image omits private model/metadata, retains rich Japanese label. Cancel, existing/new conflicts and invalid editor output preserve original.");
        }
        finally { dir.Delete(recursive: true); }
    }
}
