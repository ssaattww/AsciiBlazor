using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace AsciiBlazor.Preview;

/// <summary>選択された ZIP/DLL の内容と参照を、コードを実行せずに確認します。</summary>
internal static class PluginPackage
{
    private const long Limit = 128L * 1024 * 1024;
    internal static bool ValidSegment(string s)
    {
        if (s.Length is 0 or > 200 || s is "." or ".." || s.EndsWith('.') || s.EndsWith(' ') ||
            s.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c))) return false;
        var stem=s.Split('.')[0].ToUpperInvariant();
        return stem is not ("CON" or "AUX" or "NUL" or "PRN" or "CONIN$" or "CONOUT$") &&
            !((stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem.Length==4 && "0123456789¹²³".Contains(stem[3]));
    }

    internal static async Task<string> StageAsync(string stage, string name, Stream input)
    {
        if (!ValidSegment(name)) throw new InvalidDataException("パッケージ名が不正です。");
        var zipped=Path.GetExtension(name).Equals(".zip",StringComparison.OrdinalIgnoreCase);
        if (!zipped && !Path.GetExtension(name).Equals(".dll",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ZIP または DLL を選んでください。");
        var copy=Path.Combine(stage,zipped ? ".package" : name);
        await using (var file = new FileStream(copy,FileMode.CreateNew,FileAccess.Write))
            await CopyBoundedAsync(input,file,Limit);
        string id;
        if (zipped)
        {
            using (var archive=ZipFile.OpenRead(copy))
            {
                if (archive.Entries.Count is 0 or > 4096) throw new InvalidDataException("ZIP の項目数が範囲外です。");
                var modules=archive.Entries.Where(e => !e.FullName.Contains('/') && !e.FullName.Contains('\\') &&
                    e.FullName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)).ToArray();
                if (modules.Length!=1) throw new InvalidDataException("直下にプラグイン DLL を一つ含む独立 ZIP を選んでください。");
                id=Path.GetFileNameWithoutExtension(modules[0].Name);
                if (!DesktopPluginManagement.IsId(id)) throw new InvalidDataException("DLL の名前が不正です。");
                long remaining=Limit;
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var entry in archive.Entries)
                {
                    var key=entry.FullName.Replace('\\','/');
                    bool directory=key.EndsWith('/');
                    string[] parts=(directory ? key[..^1] : key).Split('/');
                    if (!parts.All(ValidSegment) || !seen.Add(string.Join('/',parts)) ||
                        (entry!=modules[0] && (parts[0]!=id || (parts.Length==1 && !directory))) ||
                        ((entry.ExternalAttributes >> 16) & 0xF000)==0xA000 ||
                        ((FileAttributes)entry.ExternalAttributes).HasFlag(FileAttributes.ReparsePoint))
                        throw new InvalidDataException("選択したプラグインの配置形式と合わない項目があります。");
                    var dest=Path.Combine(stage,Path.Combine(parts));
                    if (directory) { Directory.CreateDirectory(dest); continue; }
                    if (entry.Length>remaining) throw new InvalidDataException("展開後のサイズが上限を超えています。");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    await using var source=entry.Open();
                    await using var target=new FileStream(dest,FileMode.CreateNew,FileAccess.Write);
                    remaining-=await CopyBoundedAsync(source,target,remaining);
                }
            }
            File.Delete(copy);
        }
        else id=Path.GetFileNameWithoutExtension(name);
        if (!DesktopPluginManagement.IsId(id)) throw new InvalidDataException("DLL の名前が不正です。");
        CheckModule(stage,id);
        return id;
    }

    private static async Task<long> CopyBoundedAsync(Stream source, Stream dest,long limit)
    {
        var buffer=new byte[81920]; long count=0; int read;
        while ((read=await source.ReadAsync(buffer.AsMemory()))!=0)
        {
            count+=read;
            if(count>limit) throw new InvalidDataException("パッケージのサイズが上限を超えています。");
            await dest.WriteAsync(buffer.AsMemory(0,read));
        }
        return count;
    }

    internal static void CheckModule(string root,string id)
    {
        var dll=Path.Combine(root,id+".dll");
        if (AssemblyName.GetAssemblyName(dll).Name!=id) throw new InvalidDataException("ファイル名と DLL の名前が一致しません。");
        var contract=typeof(IQuotePluginModule).Assembly.GetName();
        var shared=((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(Path.PathSeparator)
            .Where(p=>p.Length>0).Select(p=>Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visited=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deps=Path.Combine(root,id);
        Check(dll,true);
        InstalledQuotePlugins.CheckEntry(dll,deps);

        void Check(string file,bool entry)
        {
            if (!visited.Add(file)) return;
            using var stream=File.OpenRead(file);
            using var pe=new PEReader(stream);
            var reader=pe.GetMetadataReader();
            bool contractMatch=false;
            foreach (var handle in reader.AssemblyReferences)
            {
                var reference=reader.GetAssemblyReference(handle);
                var name=reader.GetString(reference.Name);
                if (!ValidSegment(name)) throw new InvalidDataException("依存 DLL 名が不正です。");
                if (name==contract.Name)
                {
                    if (reference.Version!=contract.Version) throw new InvalidDataException("プラグイン API の版が一致しません。");
                    contractMatch=true; continue;
                }
                var candidate=Path.Combine(deps,name+".dll");
                if (new DirectoryInfo(deps).LinkTarget is not null || new FileInfo(candidate).LinkTarget is not null)
                    throw new InvalidDataException("依存 DLL の配置にリンクがあります。");
                if (File.Exists(candidate))
                {
                    var info=AssemblyName.GetAssemblyName(candidate);
                    if(info.Name!=name || info.Version<reference.Version) throw new InvalidDataException("依存 DLL の版が一致しません。");
                    Check(candidate,false);
                }
                else if (!shared.Contains(name)) throw new InvalidDataException("必要な依存 DLL がありません。依存ファイルを含む独立 ZIP を選んでください。");
            }
            if (entry && !contractMatch) throw new InvalidDataException("AsciiBlazor のプラグイン API を参照する DLL を選んでください。");
        }
    }
}
