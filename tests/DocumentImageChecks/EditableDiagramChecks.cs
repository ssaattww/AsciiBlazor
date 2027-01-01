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
            Console.WriteLine("PASS: 2-page editable SVG preserved; HTML image omits private model/metadata, retains rich Japanese label. Cancel, existing/new conflicts and invalid editor output preserve original.");
        }
        finally { dir.Delete(recursive: true); }
    }
}
