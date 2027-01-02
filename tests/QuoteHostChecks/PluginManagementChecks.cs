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
            var host = typeof(PluginManagementChecks).Assembly.Location;
            await Reject(Path.GetFileName(host),await File.ReadAllBytesAsync(host)); // references the contract but provides no module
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
            Require((await File.ReadAllBytesAsync(Path.Combine(folder.FullName,id+".dll"))).SequenceEqual(dll),"selected DLL bytes");
            Require(!Item().Enabled && Item().CanRemove && !string.IsNullOrWhiteSpace(Item().Version),"installed DLL");
            await Reject("duplicate.zip",Zip((id+".dll",dll)));
            File.Move(manifest,manifest+".saved");
            Directory.CreateDirectory(manifest); // a directory at the manifest path prevents the atomic rename
            try
            {
                try { manager.SetEnabled(id,true); throw new Exception("Manifest write unexpectedly succeeded."); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {}
                Require(File.ReadAllText(manifest+".saved")==original && !Directory.EnumerateFiles(folder.FullName,".enabled-*").Any(),"manifest failure preserves prior data");
            }
            finally { Directory.Delete(manifest); File.Move(manifest+".saved",manifest); }
            // Two separate manager instances disable different rows in the same manifest.
            var second = new DesktopPluginManagement(folder.FullName);
            ManifestReplacementProbe.Run(folder.FullName);
            for (int i=0; i<20; i++)
            {
                await File.WriteAllLinesAsync(manifest, ["OtherPlugin",id,"Keep"]);
                using var start = new ManualResetEventSlim();
                Task<bool> Disable(DesktopPluginManagement instance,string name) => Task.Run(() =>
                {
                    start.Wait();
                    try { instance.SetEnabled(name,false); return true; }
                    catch (InvalidDataException ex) when (ex.InnerException is IOException && ex.Message.Contains("ロック")) { return false; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Console.WriteLine($"FAIL: concurrent disable {i + 1}/20 ({name}), {ex.GetType().Name} HResult=0x{ex.HResult:X8}.");
                        throw;
                    }
                });
                var firstWrite=Disable(manager,id); var secondWrite=Disable(second,"OtherPlugin"); start.Set();
                var results=await Task.WhenAll(firstWrite,secondWrite);
                var remaining=File.ReadAllLines(manifest);
                Require(results.Any(applied=>applied) && remaining.Contains("Keep") &&
                    remaining.Contains(id)!=results[0] && remaining.Contains("OtherPlugin")!=results[1],"both writes applied or explicitly refused");
            }
            await File.WriteAllTextAsync(manifest,original);
            using (var otherProcess = new FileStream(Path.Combine(folder.FullName,".manager.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                try { second.SetEnabled("OtherPlugin",false); throw new Exception("Contended update unexpectedly succeeded."); }
                catch (InvalidDataException ex) when (ex.InnerException is IOException && ex.Message.Contains("ロック")) { }
                Require(File.ReadAllText(manifest)==original,"rejected write retains the original manifest");
                Require(second.List().Single(item => item.Name == "OtherPlugin").Enabled,"listing needs no write lease");
            }
            Console.WriteLine("PASS: 20 concurrent two-instance manifest updates and a held external lock; no successful update was lost.");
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
            var privateDir=Path.Combine(folder.FullName,id);
            var dllPath=Path.Combine(folder.FullName,id+".dll");
            // Re-create the destination after staging to exercise real OS rename conflicts on every host.
            try
            {
                manager.Remove(id,(from,to) =>
                {
                    Directory.CreateDirectory(privateDir);
                    File.WriteAllText(Path.Combine(privateDir,"concurrent.txt"),"keep newer");
                    Directory.CreateDirectory(to);
                    File.Move(from,to);
                });
                throw new Exception("Expected pre-commit rollback failure.");
            }
            catch (InvalidDataException ex)
            {
                var backup=Directory.EnumerateDirectories(folder.FullName,".remove-*").Single();
                Require(ex.InnerException is AggregateException { InnerExceptions.Count: 2 } && ex.Message.Contains("plugins/"+Path.GetFileName(backup)+"/"+id),"both causes and recovery folder");
                Require(File.ReadAllBytes(dllPath).SequenceEqual(dll) && File.ReadAllText(Path.Combine(backup,id,"docs","notice.txt"))=="notice" && File.ReadAllText(Path.Combine(privateDir,"concurrent.txt"))=="keep newer","all original and competing data retained");
                Directory.Move(privateDir,Path.Combine(folder.FullName,"concurrent"));
                Directory.Move(Path.Combine(backup,id),privateDir);
                Directory.Delete(backup,true);
            }
            try
            {
                manager.Remove(id,(from,to) => { Directory.CreateDirectory(to); File.Move(from,to); });
                throw new Exception("Expected pre-commit move failure.");
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            { Require(File.Exists(dllPath) && File.Exists(Path.Combine(privateDir,"docs","notice.txt")),"normal rollback preserves files"); }
            var notice = Path.Combine(folder.FullName,id,"docs","notice.txt");
            if (OperatingSystem.IsWindows()) File.SetAttributes(notice,FileAttributes.ReadOnly);
            else File.SetUnixFileMode(Path.GetDirectoryName(notice)!, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            var leftover=manager.Remove(id);
            Require(!manager.List().Any(p=>p.Name==id),"logical removal on cleanup failure");
            if (leftover is not null)
            {
                var kept = Path.Combine(folder.FullName,leftover,id,"docs","notice.txt");
                Require(File.Exists(kept),"recoverable residue");
                if (OperatingSystem.IsWindows()) File.SetAttributes(kept,FileAttributes.Normal);
                else File.SetUnixFileMode(Path.GetDirectoryName(kept)!,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
                Directory.Delete(Path.Combine(folder.FullName,leftover),true);
            }
            else if (OperatingSystem.IsWindows() || Environment.UserName!="root") throw new Exception("Expected cleanup notice for protected file.");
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
