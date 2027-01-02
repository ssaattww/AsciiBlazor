#:property PublishAot=true
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

const string version = "33.0.9";
const string source = "https://codeload.github.com/jgraph/drawio/tar.gz/refs/tags/v" + version;
const string expected = "21E68F4E4D480C6913541CA11021229D6647D9EB64CD18FB19E8E88B48E33B53";
if (args.Length is < 2 or > 3 || args[1] != "--accept-upstream-terms")
{
    Console.Error.WriteLine("公式の利用条件を確認してください: https://github.com/jgraph/drawio/blob/v33.0.9/README.md#license");
    Console.Error.WriteLine("InstallDrawio.exe <AsciiBlazor のフォルダ> --accept-upstream-terms [取得済みの公式 .tar.gz]");
    return 2;
}
var app = Path.GetFullPath(args[0]);
var plugins = Path.Combine(app, "plugins");
if (!File.Exists(Path.Combine(plugins, "AsciiBlazor.Drawio.dll")))
{ Console.Error.WriteLine("指定先に AsciiBlazor.Drawio.dll がありません。"); return 2; }
var parent = Directory.CreateDirectory(Path.Combine(plugins,"AsciiBlazor.Drawio")).FullName;
var target = Path.Combine(parent, "v" + version);
if (Directory.Exists(target))
{
    if (File.Exists(Path.Combine(target, ".installed")) && File.ReadAllText(Path.Combine(target, ".installed")) == expected)
    { Console.WriteLine("公式編集資産は導入済みです。"); return 0; }
    Console.Error.WriteLine("既存のフォルダを確認してください: " + target); return 1;
}
var stage = Directory.CreateDirectory(Path.Combine(parent, ".install-" + Guid.NewGuid().ToString("N"))).FullName;
var archive = Path.Combine(stage, "download.tar.gz");
try
{
    if (args.Length == 3) File.Copy(Path.GetFullPath(args[2]), archive);
    else
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        await using var download = await client.GetStreamAsync(source);
        await using var output = File.Create(archive);
        await download.CopyToAsync(output);
    }
    await using (var input = File.OpenRead(archive))
    {
        if (Convert.ToHexString(await SHA256.HashDataAsync(input)) != expected)
            throw new InvalidDataException("公式固定版と一致しません。");
        input.Position = 0;
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        var root = "drawio-" + version + "/";
        var assets = root + "src/main/webapp/";
        while (await tar.GetNextEntryAsync() is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null) continue;
            string relative;
            if (entry.Name.StartsWith(assets, StringComparison.Ordinal)) relative = entry.Name[assets.Length..];
            else if (entry.Name == root+"LICENSE" || entry.Name == root+"README.md") relative = "upstream/" + entry.Name[root.Length..];
            else continue;
            if (relative.Split('/').Any(s => s is "." or ".." or "" || s.Contains('\\') || s.Contains(':')))
                throw new InvalidDataException("予期しないアーカイブ内パスです。");
            var file = Path.Combine(stage,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await using var output = new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            await entry.DataStream.CopyToAsync(output);
        }
    }
    File.Delete(archive);
    if (!File.Exists(Path.Combine(stage,"index.html")) || !File.Exists(Path.Combine(stage,"js","app.min.js")))
        throw new InvalidDataException("公式のWebアプリを展開できませんでした。");
    await File.WriteAllTextAsync(Path.Combine(stage,".installed"), expected);
    Directory.Move(stage, target);
    Console.WriteLine("ローカルに導入しました: "+target);
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or UnauthorizedAccessException or OperationCanceledException)
{
    Console.Error.WriteLine("導入できませんでした: " + error.Message);
    return 1;
}
finally { if (Directory.Exists(stage)) Directory.Delete(stage,true); }
