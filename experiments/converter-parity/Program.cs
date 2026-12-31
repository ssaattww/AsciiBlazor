using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdocNet;
using AdocNet.Ast;
using AdocNet.Parser;
using AdocNet.Converters.Html;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

// リポジトリ直下から実行する。対象は同梱した固定入力だけ。
var folder = Path.GetFullPath("experiments/converter-parity");
var catalog = Path.GetFullPath("samples/element-catalog");
var assetPath = Path.Combine(catalog, "assets", "Reading.cs");
var asset = File.ReadAllText(assetPath);
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var cases = JsonSerializer.Deserialize<Input[]>(File.ReadAllText(Path.Combine(folder, "cases.json")), json)!;
for (int i = 0; i < cases.Length; i++)
    cases[i] = cases[i] with { Source = cases[i].Name switch {
        "catalog" => File.ReadAllText(Path.Combine(catalog, "element-catalog.adoc")),
        "bench" => string.Join("\n\n", Enumerable.Range(1, 40).Select(n => $"== 観測 {n}\n\n*秒速* {n}。\n\n* 雨\n* 晴")),
        _ => cases[i].Source ?? throw new InvalidDataException("入力本文がありません") } };

var options = new ParseOptions { SafeMode = SafeMode.Safe, BaseDirectory = catalog, ExpandIncludes = true,
    AllowUriRead = false, IncludeReader = new AssetReader(assetPath, asset) };
var csharpFirst = args.Contains("--candidate-first", StringComparer.Ordinal);
var measured = new Dictionary<string, double[]>();
if (csharpFirst) MeasureCandidate();

var start = new ProcessStartInfo("node") {
    RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false
};
start.ArgumentList.Add(Path.Combine(folder, "reference.mjs"));
using var js = Process.Start(start) ?? throw new IOException("Nodeを起動できません");
var read = js.StandardOutput.ReadToEndAsync();
await js.StandardInput.WriteAsync(JsonSerializer.Serialize(new { cases, asset }, json));
js.StandardInput.Close();
var jsOutput = await read;
await js.WaitForExitAsync();
if (js.ExitCode != 0) throw new InvalidOperationException($"参照エンジンが終了コード {js.ExitCode} で停止しました");
var references = JsonSerializer.Deserialize<Reference[]>(jsOutput, json)!.ToDictionary(x => x.Name);

if (!csharpFirst) MeasureCandidate();
var parser = new HtmlParser();
var evidence = new List<object>();
var outputDir = Path.GetFullPath("artifacts/converter-parity");
Directory.CreateDirectory(outputDir);
int failedChecks = 0;
foreach (var item in cases) {
    var reference = references[item.Name];
    var result = AdocParser.Parse(item.Source!, options);
    var html = Render(result.Document);
    var a = parser.ParseDocument(reference.Html).Body!;
    var b = parser.ParseDocument(html).Body!;
    var left = Dom(a).ToArray();
    var right = Dom(b).ToArray();
    var jsProbe = Probe(a, item);
    var csProbe = Probe(b, item);
    var okRef = item.Selector is null || jsProbe == item.Expected;
    var positions = item.Positions is null ? [] : Paragraphs(result.Document, result).ToArray();
    var linesOk = item.Positions is null || (reference.ParagraphLines.SequenceEqual(item.Positions.Select(n => (int?)n)) && positions.Select(p => p.Start).SequenceEqual(item.Positions) && positions.All(p => p.Start == p.End && !p.Synthetic));
    var samples = measured.GetValueOrDefault(item.Name, []);
    File.WriteAllText(Path.Combine(outputDir, item.Name + ".js.html"), reference.Html);
    File.WriteAllText(Path.Combine(outputDir, item.Name + ".cs.html"), html);
    var diff = 0;
    while (diff < Math.Min(left.Length, right.Length) && left[diff] == right[diff]) diff++;
    var equalDom = diff == left.Length && diff == right.Length;
    var equalText = VisibleText(a) == VisibleText(b);
    var expectedDifferencesOnly = equalDom || ((item.Name is "table" or "catalog") && MatchesKnownDifferences(a, b));
    if (!okRef || csProbe != item.Expected || !linesOk || !equalText || !expectedDifferencesOnly || result.HasErrors) failedChecks++;
    evidence.Add(new { item.Name, chars = item.Source!.Length, equalDom, equalText, jsProbe, csProbe,
        item.Expected, oracleProbe = okRef, csProbeOk = item.Selector == null ? (bool?)null : csProbe == item.Expected,
        linesOk, expectedDifferencesOnly, jsNodes = a.QuerySelectorAll("*").Length, csNodes = b.QuerySelectorAll("*").Length,
        firstDomDifference = equalDom ? null : new { token = diff, js = left.ElementAtOrDefault(diff), cs = right.ElementAtOrDefault(diff) },
        jsParagraphLines = reference.ParagraphLines, csParagraphRanges = positions, jsMs = reference.Samples,
        csMs = samples, jsTiming = Timing(reference.Samples), csTiming = Timing(samples), diagnostics = result.Diagnostics.Select(d => d.ToString()) });
    if (!okRef || !linesOk || !expectedDifferencesOnly || !equalText || result.HasErrors) Console.Error.WriteLine($"{item.Name}: 期待値と異なります。results.jsonを確認してください。");
    Console.WriteLine($"{item.Name,-12}  DOM={equalDom,-5}  text={equalText,-5}  expected(js/cs)={jsProbe == item.Expected}/{csProbe == item.Expected}");
}
File.WriteAllText(Path.Combine(outputDir,"results.json"), JsonSerializer.Serialize(evidence, json));
return failedChecks == 0 ? 0 : 1;

string Render(DocumentNode doc) => new HtmlRenderer().RenderToString(doc, new HtmlRenderOptions { FullDocument = false });

void MeasureCandidate() {
    foreach (var item in cases.Where(c => c.Measure)) {
        var baseline = Render(AdocParser.Parse(item.Source!, options).Document);
        var samples = new List<double>();
        for (int j = 0; j < 60; j++) {
            var t = Stopwatch.GetTimestamp();
            var rendered = Render(AdocParser.Parse(item.Source!, options).Document);
            var elapsed = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if (!string.Equals(rendered, baseline, StringComparison.Ordinal)) throw new InvalidOperationException("反復で出力が変わりました");
            if (j >= 10) samples.Add(elapsed);
        }
        measured.Add(item.Name, samples.ToArray());
    }
}

static object? Timing(double[] samples) {
    if (samples.Length == 0) return null;
    var sorted = samples.Order().ToArray();
    return new { median = (sorted[24] + sorted[25]) / 2, p95 = sorted[47] };
}

// 報告済みの差だけを正規化したコピーでもう一度全文を比較する。
static bool MatchesKnownDifferences(IElement left, IElement candidate) {
    var right = (IElement)candidate.Clone(true);
    foreach (var col in right.QuerySelectorAll("col[style='width: 50%;']")) {
        col.RemoveAttribute("style");
        col.SetAttribute("width","50%");
    }
    foreach (var div in right.QuerySelectorAll("div[style='page-break-after: always;']")) {
        div.RemoveAttribute("style");
        div.ClassList.Add("page-break");
    }
    foreach (var span in right.QuerySelectorAll("pre code > span.highlight")) {
        span.Replace(right.Owner!.CreateTextNode(span.TextContent));
    }
    right.Normalize();
    return Dom(right).SequenceEqual(Dom(left));
}

static string? Probe(IElement body, Input item) => item.Selector == null ? null : body.QuerySelector(item.Selector)?.TextContent.Trim();

static IEnumerable<ParagraphRange> Paragraphs(AstNode node, ParseResult result) {
    if (node is ParagraphNode) {
        if (!result.TryGetLineOrigin(node.Source.Start.Line, out var first) || !result.TryGetLineOrigin(node.Source.End.Line, out var last))
            throw new InvalidDataException("段落の原文位置が得られません");
        yield return new(first.SourceLine, last.SourceLine, first.IsSynthetic || last.IsSynthetic);
    }
    foreach (var child in node.Children)
        foreach (var row in Paragraphs(child, result)) yield return row;
}

// 属性順・ブロック間の整形改行だけを除外し、pre内やインライン間の空白は保持する。
static IEnumerable<string> Dom(INode node, bool pre = false) {
    if (node is IElement el) {
        yield return "<" + el.LocalName;
        foreach (var attr in el.Attributes.OrderBy(a => a.Name, StringComparer.Ordinal)) yield return "@" + attr.Name + "=" + attr.Value;
        foreach (var child in el.ChildNodes)
            foreach (var token in Dom(child, pre || el.LocalName == "pre")) yield return token;
        yield return "</" + el.LocalName;
    } else if (node is IText t && (pre || !string.IsNullOrWhiteSpace(t.Data) || !t.Data.Contains('\n') || t.ParentElement?.LocalName is not ("body" or "div" or "table" or "colgroup" or "tr" or "thead" or "tbody" or "ol" or "ul" or "li" or "dl"))) {
        yield return "#" + t.Data;
    }
}
static string VisibleText(IElement element) => Regex.Replace(element.TextContent.Trim(), @"\s+", " ");

record Input(string Name, string? Source, string? Selector, string? Expected, int[]? Positions = null, bool Measure = false);
record ParagraphRange(int Start, int End, bool Synthetic);
record Reference(string Name, string Html, double[] Samples, int?[] ParagraphLines);
sealed class AssetReader(string path, string text) : IIncludeReader {
    public bool Exists(string candidate) => Path.GetFullPath(candidate) == path;
    public string Read(string candidate) => Exists(candidate) ? text : throw new FileNotFoundException("評価用の引用元以外は取得できません");
}
