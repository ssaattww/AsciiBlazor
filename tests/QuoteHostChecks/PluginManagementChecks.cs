using System.IO.Compression;
using AsciiBlazor.Preview;

internal static class PluginManagementChecks
{
    internal static async Task RunAsync(string payload)
    {
        var folder = Directory.CreateTempSubdirectory("AB-Plugin-Manager-");
        const string id = "ExampleQuotePlugin";
        var dll = await File.ReadAllBytesAsync(Path.Combine(payload,id+".dll"));
        var manifest = Path.Combine(folder.FullName,"enabled.txt");
        const string original = "OtherPlugin\n";
        await File.WriteAllTextAsync(manifest, original);
        var manager = new DesktopPluginManagement(folder.FullName);
        try
        {
            await Reject("wrong.txt",dll);
            await Reject("ordinary.dll","ordinary"u8.ToArray());
            await Reject("two.zip",Zip((id+".dll",dll),("Other.dll",dll)));
            await Reject("foreign.zip",Zip((id+".dll",dll),("enabled.txt","new"u8.ToArray())));
            await Reject("escape.zip",Zip((id+".dll",dll),(id+"/../outside",[])));
            await Reject("devices.zip",Zip((id+".dll",dll),(id+"/AUX.bin",[])));
            await Reject("deps.zip",Zip((id+".dll",dll),(id+"/notes",[]),(id+"/NOTES",[])));
            var color="AsciiBlazor.SyntaxHighlighting";
            await Reject(color+".dll", await File.ReadAllBytesAsync(Path.Combine(payload,color+".dll")));
            if (Directory.EnumerateFileSystemEntries(folder.FullName).Count()!=1 || File.ReadAllText(manifest)!=original)
                throw new Exception("Invalid packages changed prior state.");
            await manager.InstallAsync(id+".dll",new MemoryStream(dll));
            Require(!Item().Enabled && Item().CanRemove && !string.IsNullOrWhiteSpace(Item().Version),"installed DLL");
            await Reject("duplicate.zip",Zip((id+".dll",dll)));
            manager.SetEnabled(id,true);
            Require(Item().Enabled && !Item().Loaded && Item().Status.Contains("再起動"),"pending activation");
            manager.Registered(id);
            Require(Item().Loaded && Item().Status.Contains("読み込み済み"),"registered");
            manager.SetEnabled(id,false);
            Require(!Item().Enabled && !Item().CanRemove && Item().Status.Contains("再起動"),"pending disable");
            try { manager.Remove(id); throw new Exception("Deleted an active module."); } catch(InvalidDataException) {}
            manager=new DesktopPluginManagement(folder.FullName);
            manager.Remove(id);
            Require(!manager.List().Any(p=>p.Name==id) && File.ReadAllLines(manifest).SequenceEqual(["OtherPlugin"]),"removed after restart");
            var data=Zip((id+".dll",dll),(id+"/docs/notice.txt","notice"u8.ToArray()));
            await manager.InstallAsync("release.zip",new MemoryStream(data));
            Require(File.ReadAllText(Path.Combine(folder.FullName,id,"docs","notice.txt"))=="notice","ZIP dependencies");
            manager.Remove(id);
            Require(!Directory.Exists(Path.Combine(folder.FullName,id)),"remove own files");
            Console.WriteLine("PASS: plugin management lists assembly version, installs selected DLL/ZIP, toggles next-start state, removes inactive copies and preserves existing state on rejected input.");
        }
        finally { folder.Delete(true); }

        PluginEntry Item()=>manager.List().Single(p=>p.Name==id);
        async Task Reject(string name,byte[] bytes)
        {
            try { await manager.InstallAsync(name,new MemoryStream(bytes)); }
            catch(Exception ex) when(ex is InvalidDataException or BadImageFormatException){return;}
            throw new Exception("Expected rejection: "+name);
        }
        static void Require(bool ok,string check){if(!ok)throw new Exception(check);}
        static byte[] Zip(params (string Path,byte[] Data)[] files)
        {
            using var bytes=new MemoryStream();
            using(var archive=new ZipArchive(bytes,ZipArchiveMode.Create,true))
                foreach(var (path,data) in files){using var s=archive.CreateEntry(path).Open();s.Write(data);}
            return bytes.ToArray();
        }
    }
}
