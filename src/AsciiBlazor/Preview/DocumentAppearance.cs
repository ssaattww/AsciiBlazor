using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using ExCSS;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AsciiBlazor.Preview;

public sealed record AppearanceTemplate(string Css = "", string Head = "", string Header = "", string Footer = "")
{
    internal bool WithinLimit => new[]{Css, Head, Header, Footer}.All(v => v is { Length: <= 32768 });
}

internal sealed record DocinfoOptions(string? Scope, string? Directory);

/// <summary>表示設定と選択フォルダの docinfo を文書ごとに組み立てます。</summary>
internal sealed record DocumentAppearance(string Head, string Header, string Footer)
{
    internal static async Task<DocumentAppearance> CreateAsync(AppearanceTemplate defaults, FolderWorkspace? grant,
        string path, DocinfoOptions? options)
    {
        var head = new StringBuilder(Stylesheet(defaults.Css)).Append(Fragment(defaults.Head,true));
        var header = new StringBuilder(Fragment(defaults.Header,false));
        var footer = new StringBuilder(Fragment(defaults.Footer,false));
        if (options?.Scope is {} scope && grant is not null)
        {
            var choices = (scope.Length == 0 ? "private" : scope).Split(',',StringSplitOptions.TrimEntries);
            var dir = Path.GetRelativePath(grant.Root,Path.GetDirectoryName(path)!).Replace(Path.DirectorySeparatorChar,'/');
            var sub = options.Directory ?? "";
            var segments = sub.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(s => s != ".").ToArray();
            // Only descend from this document, inside the user's selected folder.
            if (dir != ".." && !dir.StartsWith("../",StringComparison.Ordinal) && !Path.IsPathRooted(dir) &&
                !sub.StartsWith('/') && segments.All(s => s != ".." && !s.Contains(':') && !s.Contains('\\') && !LocalDocumentPath.InvalidSegment(s)))
            foreach (var (slot, suffix, output) in new[]{("head","",head),("header","-header",header),("footer","-footer",footer)})
            foreach (var mode in new[]{"shared","private"})
            {
                if (!choices.Contains(mode) && !choices.Contains(mode+"-"+slot)) continue;
                var file = (mode == "private" ? Path.GetFileNameWithoutExtension(path)+"-" : "")+"docinfo"+suffix+".html";
                var rel = string.Join("/",new[]{dir == "." ? "" : dir,string.Join("/",segments),file}.Where(s=>s.Length>0));
                try
                {
                    await using var stream = await LocalDocumentPath.OpenReadAsync(grant.Resolve(rel), 32768);
                    if (stream.Length > 32768) continue;
                    var bytes = new byte[(int)stream.Length];
                    await stream.ReadExactlyAsync(bytes);
                    output.Append(Fragment(new UTF8Encoding(false,true).GetString(bytes).TrimStart('\uFEFF'),slot=="head"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { /* Optional/unreadable docinfo leaves the document available. */ }
            }
        }
        return new(head.ToString(),header.ToString(),footer.ToString());
    }

    // A native caption contributes to the table's intrinsic width. Offset its
    // inline contribution so the cell grid still sizes itself from its contents.
    // Nested tables size from their surrounding cell, not the document width.
    private const string TableCaptionStyle = """
        <style>
        :where(body,div,section,li,dd,blockquote):not(table *):has(>table>caption){container-type:inline-size}
        table:not(table table)>caption{inline-size:max-content;max-inline-size:100cqi;margin-inline-end:-100cqi;text-align:start}
        </style>
        """;

    // Only the live frame contains input controls. Keep the code mirror behind
    // its transparent textarea and leave the read-only excerpt untouched.
    private const string InlineFieldStyle = """
        <style>
        .live-block textarea.live-input{color-scheme:light dark;outline:2px solid light-dark(#466b8d,#9ac5ea);outline-offset:0}
        .live-block textarea.live-input:not(.colored-input){color:FieldText;background-color:Field}
        @media(forced-colors:active){.live-block textarea.live-input{outline-color:Highlight}}
        </style>
        """;

    internal string Apply(string html, bool editable = false)
    {
        var end = html.LastIndexOf("</body>", StringComparison.Ordinal);
        var body = html.IndexOf("<body>",StringComparison.Ordinal);
        var head = html.IndexOf("</head>",StringComparison.Ordinal);
        if (head < 0 || body <= head || end <= body) return html;
        static string Region(string slot, string value, bool editable) => editable
            ? $"<template data-ascii-appearance=\"{slot}-start\"></template>{value}<template data-ascii-appearance=\"{slot}-end\"></template>" : value;
        return html.Insert(end,Region("footer",Footer,editable)).Insert(body+6,Region("header",Header,editable)).Insert(head,TableCaptionStyle + (editable ? InlineFieldStyle : "") + Region("head",Head,editable));
    }

    private static string Fragment(string html, bool head)
    {
        if (string.IsNullOrWhiteSpace(html) || html.Length>32768) return "";
        var parser = new HtmlParser();
        var doc = parser.ParseDocument("");
        var result = new StringBuilder();
        void Append(INode node, int depth)
        {
            if (depth > 32) return;
            if (node is AngleSharp.Dom.IText text) { if (!head) result.Append(WebUtility.HtmlEncode(text.Data)); return; }
            if (node is not AngleSharp.Dom.IElement el || el.NamespaceUri != "http://www.w3.org/1999/xhtml") return;
            var tag = el.LocalName;
            if (head)
            {
                if (tag=="style") result.Append(Stylesheet(el.TextContent));
                if (tag=="meta" && el.GetAttribute("name") is "description" or "keywords" or "author")
                    result.Append("<meta name=\"").Append(el.GetAttribute("name")).Append("\" content=\"")
                        .Append(WebUtility.HtmlEncode(el.GetAttribute("content")??"")).Append("\">");
                return;
            }
            if (tag is not ("header" or "footer" or "section" or "div" or "p" or "span" or "small" or "strong" or "em" or "b" or "i" or "code" or "ul" or "ol" or "li" or "br")) return;
            result.Append('<').Append(tag).Append('>');
            if (tag=="br") return;
            foreach (var child in el.ChildNodes) Append(child,depth+1);
            result.Append("</").Append(tag).Append('>');
        }
        foreach(var node in parser.ParseFragment(html,head?doc.Head!:doc.Body!)) Append(node,0);
        return result.ToString();
    }

    // Rebuild only positive, scalar presentation values; no URL/string/function
    // from a source sheet is serialized into a live document.
    private static string Stylesheet(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32768) return "";
        var rules = new StringBuilder();
        foreach (var rule in new StylesheetParser().Parse(input).StyleRules)
        {
            var selectors = rule.SelectorText.Split(',',StringSplitOptions.TrimEntries);
            if (selectors.Any(s => s is not ("body" or "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "pre" or "code" or "blockquote" or "th" or "td" or "li" or "header" or "footer"))) continue;
            var declarations = new StringBuilder();
            foreach (var prop in rule.Style.Declarations)
            {
                var name = prop.Name; var val = prop.Value.Trim();
                var allow = name switch {
                    "color" or "background-color" => Regex.IsMatch(val,@"\A(?:#[a-fA-F0-9]{3,8}|[a-zA-Z]{1,24}|rgba?\(\s*[\d.%]+(?:\s*,\s*[\d.%]+){2,3}\s*\))\z",RegexOptions.CultureInvariant),
                    "font-family" => val is "serif" or "sans-serif" or "monospace" or "system-ui",
                    "font-style" => val is "normal" or "italic",
                    "font-weight" => val is "normal" or "bold" or "400" or "700",
                    "text-align" => val is "left" or "right" or "center" or "start" or "end" or "justify",
                    _ => false
                };
                if (allow) declarations.Append(name).Append(':').Append(val).Append(';');
            }
            if (declarations.Length>0) rules.AppendJoin(",",selectors).Append('{').Append(declarations).Append('}');
        }
        return rules.Length==0 ? "" : "<style>"+rules+"</style>";
    }
}
