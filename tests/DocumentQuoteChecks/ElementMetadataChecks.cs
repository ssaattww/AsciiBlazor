using AsciiBlazor.Preview;

internal static class ElementMetadataChecks
{
    internal static void Run()
    {
        // Physical fixtures and body lengths from the bundled Asciidoctor parser.
        foreach (var (metadata, body, context, count) in new (string, string, string, int)[]
        {
            ("[discrete]  ", "== Alpha", "floating_title", 0),
            ("[.chosen]\t\n// preserve comment\n[custom=\"x\"]  ", "Unique", "paragraph", 1),
            ("[custom=\"x\"]\n// preserve comment", "Unique", "paragraph", 1),
            ("[[p-id]]\n  \t\n[.chosen,odd=\"a,b\"]", "Unique", "paragraph", 1),
            ("[.chosen]\n////\n[.not-an-attribute]\n\n////\n[custom=\"x\"]", "Unique", "paragraph", 1),
            ("[NOTE]", "First line\n// preserve comment\nSecond line", "admonition", 2),
            ("[source,java]", "First line\n// code comment\nSecond line", "listing", 3),
            ("[quote,A]", "First line\nSecond line", "quote", 2),
            ("[literal]", "First line\nSecond line", "literal", 2),
            ("[verse,A]", "First line\n// verse text\nSecond line", "verse", 3),
            ("[sidebar]", "First line\nSecond line", "sidebar", 2),
            ("[source,java]", "----  \nint x;\n----  ", "listing", 1),
            ("[NOTE]", "====  \nFirst\nSecond\n====  ", "admonition", 0),
            ("[cols=\"1,1\"]", "|===  \n|Left|Right\n|===  ", "table", 0),
            ("[#weather.custom]\n// 注記\n.観測\n[cols=\"1,1\"]", "|===\n|朝 |八度\n|昼 |十二度\n|===", "table", 0),
        })
        {
            const int start = 3;
            var expected = metadata + "\n" + body;
            var local = string.Concat(expected.Split('\n').Select((line, i) => (i == 0 ? "" : i % 2 == 1 ? "\r\n" : "\n") + line));
            var source = "\uFEFF= Title\r\n:station: North\n\n" + local + "\r\n\nNeighbor\r\n";
            int bodyLine = start + metadata.Count(c => c == '\n') + 1;
            int end = bodyLine + body.Count(c => c == '\n') + 1;
            ElementMetadata.Node[] parsed = [new(bodyLine, context, null, count), new(end + 1, "paragraph", null, 1)];
            var probe = ElementMetadata.Prepare(source, parsed);
            Require(probe.Starts.SequenceEqual([start]), "Incorrect candidate partition: " + metadata);
            var location = Array.IndexOf(probe.Map, bodyLine);
            var resolved = ElementMetadata.Resolve(source, probe, parsed, [new(location, context, start, count)]);
            Require(resolved.TryGetValue(bodyLine, out var range) && range.Start == start && range.End == end && ElementMetadata.Read(source, range) == expected,
                "Incorrect physical ownership: " + metadata);
            var edited = expected + "X";
            Require(ElementMetadata.Replace(source, range!, edited) == source.Replace(local, local + "X"), "Untouched original bytes changed: " + metadata);
        }

        foreach (var (text,context) in new[] { ("NOTE: 調整","admonition"), ("TIP: 助言","admonition"), ("  字下げ","literal") })
        {
            var doc = text+"\r\n\r\nNeighbor";
            ElementMetadata.Node[] nodes = [new(0,context,null,1), new(2,"paragraph",null,1)];
            var owner = ElementMetadata.Resolve(doc,ElementMetadata.Prepare(doc,nodes),nodes,[]);
            Require(ElementMetadata.MightHaveMetadata(doc) && ElementMetadata.Read(doc,owner[0]) == text &&
                !owner.ContainsKey(2),"Unattributed one-line element retains its tag or indentation");
        }

        foreach (var (style, delimiter, context) in new (string, string, string)[]
        {
            ("source", "----", "listing"),
            ("source", "--", "listing"),
            ("listing", "--  ", "listing"),
            ("literal", "--", "literal"),
            ("verse", "--", "verse"),
        })
        {
            var codeThenMetadata = $"[{style}]\n{delimiter}\n////\n[.fake]\n{delimiter}\n\n[.chosen]\n////\ncomment\n////\n[custom=\"one\"]\nUnique";
            ElementMetadata.Node[] codeParsed = [new(1, context, null, 2), new(11, "paragraph", null, 1)];
            var codeProbe = ElementMetadata.Prepare(codeThenMetadata, codeParsed);
            Require(codeProbe.Starts.SequenceEqual([0, 6]), "Code resembling comments or attributes swallowed the next block: " + style + delimiter);
            var codeRange = ElementMetadata.Resolve(codeThenMetadata, codeProbe, codeParsed, [new(Array.IndexOf(codeProbe.Map, 11), "paragraph", 6, 1)]);
            Require(codeRange[11].Start == 6 && codeRange[11].End == 12 &&
                ElementMetadata.Read(codeThenMetadata, codeRange[11]) == "[.chosen]\n////\ncomment\n////\n[custom=\"one\"]\nUnique",
                "The next owner absorbed the preceding code or dropped its own metadata: " + style + delimiter);
        }

        const string edge = "\uFEFF= Test\r\n\n_____\r\nRepeat\n\nRepeat\r\n_____\n\nNeighbor\r\n";
        ElementMetadata.Node[] blockNodes = [new(2,"quote",null),new(3,"paragraph",null,1,0),new(5,"paragraph",null,1,0),new(8,"paragraph",null,1)];
        var blockOwners = ElementMetadata.Resolve(edge,ElementMetadata.Prepare(edge,blockNodes),blockNodes,[]);
        var block = blockOwners[2];
        Require(block.BlockSource && block.Start==2 && block.End==7 && !blockOwners.ContainsKey(8),"Unattributed quote owns exactly its delimited source");
        Require(ElementMetadata.Caret(edge,block,5,"Repeat",2,1,"paragraph")=="_____\nRepeat\n\n".Length+2 &&
                ElementMetadata.Caret(edge,block,2,"Repeat",2,1,"paragraph") is null,"Caret must follow the clicked parser line, not identical text in the first paragraph");
        var editedBlock = ElementMetadata.Read(edge,block).Replace("\n\nRepeat","\n\nEdited");
        Require(ElementMetadata.Replace(edge,block,editedBlock)==edge.Replace("\n\nRepeat","\n\nEdited"),"Surrounding and mixed line endings must round-trip");
        foreach (var (raw, body, context, rendered, column, expected, hint, count, scope) in
            new (string, int, string, string, int, int?, int, int, string)[]
            {
                ("[stem]\n++++\nx^2 + y^2 = r^2\n++++",1,"stem","\n\\$x^2 + y^2 = r^2\\$\n",15,24,-1,0,"body"),
                ("____\n*同じ* と *同じ*\n____",0,"quote","同じ と 同じ",6,14,1,1,"paragraph"),
                ("____\n同じ。\n同じ。\n____",0,"quote","同じ。\n同じ。",5,10,1,2,"paragraph"),
                ("[verse]\n____\nあ\nあ\n____",1,"verse","あ\nあ",2,15,-1,0,"body"),
                ("----\nあ\nあ\n----",0,"listing","あ\nあ",2,7,-1,0,"body"),
                ("++++\nplain text only\n++++",0,"pass","plain text only",6,11,-1,0,"body"),
                ("++++\n<strong>左</strong><em>右</em>\n++++",0,"pass","左右",1,27,-1,0,"body"),
                ("[quote]\n--\n同じ。\n同じ。\n--",1,"quote","同じ。\n同じ。",4,15,2,2,"paragraph"),
                ("____\nlink:https://example.com[example] と example\n____",0,"quote",
                    "example［参照先の読み込みは後続対応］ と example",0,30,1,1,"paragraph"),
                ("____\nAAA\n____",0,"quote","AA",1,null,1,1,"paragraph")
            })
        {
            var source = raw+"\n\nNeighbor";
            ElementMetadata.Node[] parsed = scope == "paragraph" ?
                [new(body,context,null), new(hint,"paragraph",null,count,0)] : [new(body,context,null)];
            var probe = ElementMetadata.Prepare(source,parsed);
            ElementMetadata.Node[] marked = body == 0 ? [] : [new(Array.IndexOf(probe.Map,body),context,0)];
            var owner = ElementMetadata.Resolve(source,probe,parsed,marked)[body];
            Require(owner.BlockSource && ElementMetadata.Read(source,owner)==raw,"Delimited block range: "+context);
            BlockLinkSpan[]? links = rendered.StartsWith("example［",StringComparison.Ordinal) ? [new(0,7,7+"［参照先の読み込みは後続対応］".Length)] : null;
            var actual = ElementMetadata.Caret(source,owner,hint,rendered,column,count,scope,links:links);
            Require(actual==expected,$"Caret {context}: expected {expected}, actual {actual}");
        }
        // Exact outputs of the bundled converter, including substitutions that
        // disprove the assumption that visible text is a source subsequence.
        foreach (var (bodyText, displayed, clicked, expected) in new (string, string, int, int?)[]
        {
            ("前 -- 後", "前\u2009—\u2009後", 4, 10),
            ("先 (C) 後", "先 © 後", 4, 11),
            ("前 {foo} 後", "前 展開済み 後", 7, 13),
            ("前 {foo} 後", "前 foo 後", 3, null), // expansion is not the attribute name
            ("最初の行\n// コメント\n最後の行", "最初の行\n最後の行", 5, 18),
            ("前 ... -> footnote:[脚注] 後", "前 …\u200b → [1] 後", 11, 28),
            ("前 -- 後", "前\u2009—\u2009後", 2, null),
            ("AAXAA", "AAA", 1, null), // repeated candidates remain ambiguous
        })
        {
            string raw = "____\n" + bodyText + "\n____";
            string[] parserLines = bodyText.Split('\n').Where(l => !l.StartsWith("// ", StringComparison.Ordinal)).ToArray();
            ElementMetadata.Node[] parsed = [new(0,"quote",null), new(1,"paragraph",null,parserLines.Length,0,SourceLines:parserLines,Attributes:true)];
            var owner = ElementMetadata.Resolve(raw,ElementMetadata.Prepare(raw,parsed),parsed,[])[0];
            var actual = ElementMetadata.Caret(raw,owner,1,displayed,clicked,parserLines.Length,"paragraph");
            Require(actual==expected,$"Transformed paragraph: {bodyText}, caret {actual}, expected {expected}");
        }
        const string generatedNotice = "［参照先の読み込みは後続対応］";
        foreach (var label in new[] { "example", "参照先", "後" })
        {
            string linkRaw = "____\nlink:https://example.com[" + label + "] " + generatedNotice + " 終点\n____";
            string shown = label + generatedNotice + " " + generatedNotice + " 終点";
            ElementMetadata.Node[] linkNodes = [new(0,"quote",null),new(1,"paragraph",null,1,0,
                SourceLines:[linkRaw.Split('\n')[1]],Attributes:true)];
            var linkOwner = ElementMetadata.Resolve(linkRaw,ElementMetadata.Prepare(linkRaw,linkNodes),linkNodes,[])[0];
            BlockLinkSpan[] spans = [new(0,label.Length,label.Length+generatedNotice.Length)];
            Require(ElementMetadata.Caret(linkRaw,linkOwner,1,shown,0,1,"paragraph",links:spans)==30, "Link label must retain its exact position: "+label);
            Require(ElementMetadata.Caret(linkRaw,linkOwner,1,shown,label.Length+1,1,"paragraph",links:spans)==null, "Generated notice has no source character: "+label);
            Require(ElementMetadata.Caret(linkRaw,linkOwner,1,shown,label.Length+generatedNotice.Length+2,1,"paragraph",links:spans)
                ==linkRaw.IndexOf(generatedNotice,StringComparison.Ordinal)+1,"Identical authored notice remains editable: "+label);
            Require(ElementMetadata.Caret(linkRaw,linkOwner,1,shown,shown.LastIndexOf("終点",StringComparison.Ordinal),1,"paragraph",links:spans)
                ==linkRaw.LastIndexOf("終点",StringComparison.Ordinal),"Following text retains caret: "+label);
            Require(ElementMetadata.Caret(linkRaw,linkOwner,1,shown,0,1,"paragraph",links:[new(-1,label.Length,label.Length+generatedNotice.Length)])==null,
                "Invalid marker spans can't grant source positions");
        }
        const string ambiguousLink = "____\n後 link:https://example.com[後]\n____";
        ElementMetadata.Node[] ambiguousLinkNodes = [new(0,"quote",null),new(1,"paragraph",null,1,0,SourceLines:[ambiguousLink.Split('\n')[1]],Attributes:true)];
        var ambiguousLinkOwner = ElementMetadata.Resolve(ambiguousLink,ElementMetadata.Prepare(ambiguousLink,ambiguousLinkNodes),ambiguousLinkNodes,[])[0];
        var linkedText = "後 後"+generatedNotice;
        Require(ElementMetadata.Caret(ambiguousLink,ambiguousLinkOwner,1,linkedText,0,1,"paragraph",links:[new(2,3,linkedText.Length)])==5 &&
            ElementMetadata.Caret(ambiguousLink,ambiguousLinkOwner,1,linkedText,2,1,"paragraph",links:[new(2,3,linkedText.Length)])==32,
            "Identical authored and linked words must retain distinct source positions");
        const string codeRaw = "[source,csharp]\n----\nvar temperature = 8; // <1>\n----";
        const string codeDisplay = "var temperature = 8; // (1)";
        ElementMetadata.Node[] codeNodes = [new(1,"listing",null,1,Style:"source",SourceLines:["var temperature = 8; // <1>"],LinePreserving:true)];
        var codePlan = ElementMetadata.Prepare(codeRaw,codeNodes);
        var codeOwner = ElementMetadata.Resolve(codeRaw,codePlan,codeNodes,[new(Array.IndexOf(codePlan.Map,1),"listing",0,1)])[1];
        Require(ElementMetadata.Caret(codeRaw,codeOwner,-1,codeDisplay,0,0,"body") == 21,"Code callout must preserve preceding character position");
        const string titleRaw = ".タイトル\n====\n本文\n====";
        ElementMetadata.Node[] titleNodes = [new(1,"example",null),new(2,"paragraph",null,1,0,SourceLines:["本文"])];
        var titlePlan = ElementMetadata.Prepare(titleRaw,titleNodes);
        var titleOwner = ElementMetadata.Resolve(titleRaw,titlePlan,titleNodes,[new(Array.IndexOf(titlePlan.Map,1),"example",0)])[1];
        Require(ElementMetadata.Caret(titleRaw,titleOwner,-1,"Example 1. タイトル",11,0,"title",11)==1 &&
                ElementMetadata.Caret(titleRaw,titleOwner,-1,"Example 1. タイトル",4,0,"title",11)==null,"Caption is generated; title is authored");
        // A repetitive large code block is narrowed to the parser-proven
        // physical preformatted line; transformed unproven scopes are bounded.
        string[] largeLines = Enumerable.Repeat("var x=1; // <1>", 5000).ToArray();
        string largeRaw = "----\n" + string.Join('\n',largeLines) + "\n----";
        ElementMetadata.Node[] largeNodes = [new(0,"listing",null,largeLines.Length,SourceLines:largeLines,LinePreserving:true)];
        var largeOwner = ElementMetadata.Resolve(largeRaw,ElementMetadata.Prepare(largeRaw,largeNodes),largeNodes,[])[0];
        var largeVisible = string.Join('\n', largeLines.Select(l=>l.Replace("<1>","(1)")));
        var lastLine = largeVisible.LastIndexOf("var",StringComparison.Ordinal);
        Require(ElementMetadata.Caret(largeRaw,largeOwner,-1,largeVisible,lastLine,0,"body") ==
            largeRaw.LastIndexOf("var",StringComparison.Ordinal),"Long transformed listing selects the physical line");
        var largeAmbiguous = "____\n" + new string('A',3000) + "B\n____";
        ElementMetadata.Node[] ambiguousNodes = [new(0,"quote",null),new(1,"paragraph",null,1,0)];
        var ambiguousOwner = ElementMetadata.Resolve(largeAmbiguous,ElementMetadata.Prepare(largeAmbiguous,ambiguousNodes),ambiguousNodes,[])[0];
        Require(ElementMetadata.Caret(largeAmbiguous,ambiguousOwner,1,new string('A',3000)+"X",1500,1,"paragraph")==null,
            "Large unproven transformed scopes decline quadratic alignment");
        const string setting = "[.before]\n:station: North\n[custom=\"x\"]\nUnique";
        ElementMetadata.Node[] settingParsed = [new(3, "paragraph", null, 1)];
        var settingProbe = ElementMetadata.Prepare(setting, settingParsed);
        Require(settingProbe.Starts.SequenceEqual([0, 2]), "Document attribute was treated as local trivia.");
        var settingRange = ElementMetadata.Resolve(setting, settingProbe, settingParsed, [new(Array.IndexOf(settingProbe.Map, 3), "paragraph", 2, 1)]);
        Require(settingRange[3].Start == 2, "Document attribute was included in the next local owner.");
        Require(ElementMetadata.Resolve(setting, settingProbe, settingParsed, [new(Array.IndexOf(settingProbe.Map, 3), "paragraph", 0, 1)]).Count == 0,
            "Synthetic marker crossed a document attribute boundary.");
        const string unmatched = "[source,java]\n----  \nint x;\n\nNeighbor";
        ElementMetadata.Node[] unmatchedParsed = [new(1, "listing", null, 3)];
        var unmatchedProbe = ElementMetadata.Prepare(unmatched, unmatchedParsed);
        Require(ElementMetadata.Resolve(unmatched, unmatchedProbe, unmatchedParsed, [new(Array.IndexOf(unmatchedProbe.Map, 1), "listing", 0, 3)]).Count == 0,
            "An unclosed raw block was assigned a guessed extent.");
        Console.WriteLine("PASS: parser-owned metadata whitespace, comment trivia, multiline physical extents, opaque code and document-attribute boundaries.");
    }

    private static void Require(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }
}
