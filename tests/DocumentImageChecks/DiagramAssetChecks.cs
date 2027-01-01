using AsciiBlazor;
using System.Text;

static class DiagramAssetChecks
{
    internal static void Run(string[] args)
    {
        var parent = Directory.CreateTempSubdirectory("AsciiBlazor-DiagramAssets-");
        try
        {
            var bridge = parent.CreateSubdirectory("bridge");
            var editor = parent.CreateSubdirectory("editor");
            editor.CreateSubdirectory("js");
            File.WriteAllText(Path.Combine(bridge.FullName,"index.html"), "BRIDGE");
            File.WriteAllText(Path.Combine(bridge.FullName,"surface.js"), "BRIDGE SCRIPT");
            File.WriteAllText(Path.Combine(bridge.FullName,"editor.csp"), "INTERNAL POLICY");
            File.WriteAllText(Path.Combine(editor.FullName,"index.html"), "EDITOR");
            File.WriteAllText(Path.Combine(editor.FullName,"js","日本語.js"), "EDITOR SCRIPT");
            File.WriteAllText(Path.Combine(editor.FullName,".installed"), "INSTALL MARKER");
            File.WriteAllText(Path.Combine(parent.FullName,"outside.js"), "OUTSIDE");
            var assets = new DiagramAssets(bridge.FullName,editor.FullName);
            var origin = "https://" + DiagramAssets.EditorHost;
            if (new DiagramAssets(bridge.FullName,"relative").Read(origin+"/index.html","GET").Status != 403 ||
                new DiagramAssets(bridge.FullName,@"\\example.invalid\share").Read(origin+"/index.html","GET").Status != 403)
                throw new Exception("Non-local asset root accepted.");
            var bridgeOrigin = "https://" + DiagramAssets.BridgeHost;
            void Check(string url, string text, string mime, bool isEditor, bool isIndex)
            {
                var actual = assets.Read(url,"GET");
                if (actual.Status != 200 || actual.Mime != mime || actual.Editor != isEditor || actual.Index != isIndex ||
                    actual.Bytes is null || Encoding.UTF8.GetString(actual.Bytes) != text)
                    throw new Exception("Wrong static asset response: " + url);
            }
            Check(bridgeOrigin+"/index.html", "BRIDGE", "text/html; charset=utf-8", false,true);
            Check(bridgeOrigin+"/surface.js?cache=1", "BRIDGE SCRIPT", "application/javascript; charset=utf-8",false,false);
            Check(origin+"/index.html?embed=1", "EDITOR","text/html; charset=utf-8",true,true);
            Check(origin+"/js/%E6%97%A5%E6%9C%AC%E8%AA%9E.js?cache=1", "EDITOR SCRIPT","application/javascript; charset=utf-8",true,false);
            const string policy = "default-src 'none'; script-src 'self'";
            var htmlHeaders = assets.Read(origin+"/index.html?embed=1","GET").Headers(policy);
            if (!htmlHeaders.Contains("Content-Security-Policy: "+policy) || !htmlHeaders.Contains("Cache-Control: no-store") ||
                !htmlHeaders.Contains("X-Content-Type-Options: nosniff") || htmlHeaders.Contains("Access-Control-Allow-Origin") ||
                assets.Read(bridgeOrigin+"/surface.js","GET").Headers(policy).Contains("Content-Security-Policy"))
                throw new Exception("Incorrect local response security headers.");
            try { assets.Read(origin+"/index.html","GET").Headers("invalid\r\nLocation: https://external.invalid"); throw new Exception("Header injection accepted."); }
            catch (InvalidDataException) { }
            foreach (var (file,mime) in new[] { ("diagram.svg","image/svg+xml"),("icons.png","image/png"),
                ("palette.gif","image/gif"),("data.xml","application/xml; charset=utf-8"),("style.css","text/css; charset=utf-8"),
                ("font.ttf","font/ttf"),("local.txt","text/plain; charset=utf-8"),("data.json","application/json; charset=utf-8") })
            {
                File.WriteAllText(Path.Combine(editor.FullName,file),file);
                Check(origin+"/"+file,file,mime,true,false);
            }
            foreach (var url in new[] { "https://external.invalid/index.html", "http://"+DiagramAssets.EditorHost+"/index.html",
                "https://"+DiagramAssets.EditorHost+":8443/index.html", "https://owner@"+DiagramAssets.EditorHost+"/index.html",
                origin+"/../outside.js",origin+"/%2e%2e/outside.js",origin+"/js/../index.html",origin+"/js/%2e%2e/index.html",
                origin+"/%2e%2e%2foutside.js",origin+"/%252e%252e/outside.js",origin+"/js%5coutside.js",
                origin+"/js%2foutside.js",origin+"//index.html",origin+"/C:/outside.js",origin+"/NUL.js",
                origin+"/.installed",bridgeOrigin+"/editor.csp",bridgeOrigin+"/js/%E6%97%A5%E6%9C%AC%E8%AA%9E.js" })
                if (assets.Read(url,"GET").Status != 403) throw new Exception("Forbidden resource accepted: "+url);
            if (assets.Read(origin+"/missing.js","GET").Status != 404 || assets.Read(origin+"/index.html","POST").Status != 403)
                throw new Exception("Unexpected missing-file or method response.");
            var big = Path.Combine(editor.FullName,"large.js");
            using (var file = File.Create(big)) file.SetLength(32L*1024*1024+1);
            if (assets.Read(origin+"/large.js","GET").Status != 413) throw new Exception("Oversized resource opened.");
            File.Delete(big);
            var linked = Path.Combine(editor.FullName,"linked");
            try { Directory.CreateSymbolicLink(linked,parent.FullName); }
            catch (Exception ex) when (OperatingSystem.IsWindows() && (ex is UnauthorizedAccessException || (ex.HResult & 0xffff) == 1314))
            { Console.WriteLine("SKIP: Windows account lacks symbolic-link creation rights."); }
            if (Directory.Exists(linked) && assets.Read(origin+"/linked/outside.js","GET").Status != 403)
                throw new Exception("Linked resource opened.");
            // Even a link whose destination is missing is a forbidden request, not a
            // missing asset: the resolver must check the link before probing the target.
            var dangling = Path.Combine(editor.FullName,"dangling.js");
            var danglingDirectory = Path.Combine(editor.FullName,"dangling-dir");
            bool linksAvailable = true;
            try
            {
                File.CreateSymbolicLink(dangling,Path.Combine(parent.FullName,"missing.js"));
                Directory.CreateSymbolicLink(danglingDirectory,Path.Combine(parent.FullName,"missing-dir"));
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && (ex is UnauthorizedAccessException || (ex.HResult & 0xffff) == 1314))
            { linksAvailable = false; Console.WriteLine("SKIP: Windows account lacks symbolic-link creation rights."); }
            if (linksAvailable && (assets.Read(origin+"/dangling.js","GET").Status != 403 ||
                assets.Read(origin+"/dangling-dir/missing.js","GET").Status != 403))
                throw new Exception("Target was probed before rejecting its link.");
            Console.WriteLine("PASS: independent local origins, explicit MIME and file bytes, external/method/traversal/link/configuration/size refusal.");
        }
        finally { parent.Delete(true); }
        if (args.Length == 3 && args[0] == "--official-assets")
        {
            var official = new DiagramAssets(args[1], args[1]);
            var requests = System.Text.Json.JsonSerializer.Deserialize<string[]>(File.ReadAllText(args[2]))!;
            long bytes = 0;
            foreach (var request in requests)
            {
                var path = Path.Combine(args[1], Uri.UnescapeDataString(new Uri(request).AbsolutePath.TrimStart('/')));
                var response = official.Read(request,"GET");
                if (!response.Success || response.Mime is null || response.Bytes is null || !response.Bytes.SequenceEqual(File.ReadAllBytes(path)))
                    throw new Exception("Real fixed-version requested asset differs: " + new Uri(request).AbsolutePath);
                bytes += response.Bytes.Length;
            }
            Console.WriteLine($"PASS: {requests.Length} actual official editor request URLs, {bytes} response bytes exactly match fixed source files.");
        }
    }
}
