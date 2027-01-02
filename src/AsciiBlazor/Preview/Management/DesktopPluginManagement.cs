using System.Reflection;

namespace AsciiBlazor.Preview;

/// <summary>Windows 版の独立パッケージと次回起動時の有効一覧を管理します。</summary>
internal sealed class DesktopPluginManagement(string directory) : IPluginManagement
{
    private readonly Lock gate = new();
    private readonly HashSet<string> registered = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> failed = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,ILocalDiagramEditor> editors = new(StringComparer.OrdinalIgnoreCase);
    internal void AttachEditor(string id,ILocalDiagramEditor editor) { lock(gate) editors[id]=editor; }
    private string? EditorHint(string id)
    {
        try { return editors.GetValueOrDefault(id)?.AssetSetupHint; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or AccessViolationException)) { return "編集資産の状態を確認できません。"; }
    }
    private string Manifest => Path.Combine(directory, "enabled.txt");

    internal void Registered(string id) { lock (gate) { failed.Remove(id); registered.Add(id); } }
    internal void Failed(string id) { lock (gate) failed.Add(id); }

    internal static bool IsId(string id) => id.Length is > 0 and <= 100 && char.IsAsciiLetter(id[0]) &&
        !id.EndsWith('.') && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') && PluginPackage.ValidSegment(id);

    public IReadOnlyList<PluginEntry> List()
    {
        lock (gate)
        {
            CheckDirectory();
            CheckManifest();
            var enabled = ReadManifest().Select(s => s.Trim()).Where(IsId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(directory))
                ids.UnionWith(Directory.EnumerateFiles(directory,"*.dll").Select(f => Path.GetFileNameWithoutExtension(f)).Where(IsId));
            return ids.Order(StringComparer.OrdinalIgnoreCase).Select(id =>
            {
                bool loaded = registered.Contains(id);
                var file = Dll(id);
                AssemblyName? assembly = null;
                if (File.Exists(file) && !IsLink(file))
                {
                    try { assembly = AssemblyName.GetAssemblyName(file); }
                    catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException) { }
                }
                var usable = assembly?.Name == id;
                var next = enabled.Contains(id);
                string state = !usable ? "DLL がないか、形式が不正です。" :
                    loaded && !next ? "再起動後に無効" : failed.Contains(id) ? "読み込み失敗（依存ファイル・登録内容を確認）" :
                    loaded ? EditorHint(id) ?? "読み込み済み" : next ? "再起動後に読み込み" : "無効";
                return new PluginEntry(id, assembly?.Version?.ToString() ?? "版不明", next, loaded, state, !next && !loaded);
            }).ToArray();
        }
    }

    public async Task<string> InstallAsync(string fileName, Stream content)
    {
        CheckDirectory();
        Directory.CreateDirectory(directory);
        var stage = Directory.CreateDirectory(Path.Combine(directory, ".install-" + Guid.NewGuid().ToString("N")));
        try
        {
            var id = await PluginPackage.StageAsync(stage.FullName, fileName, content);
            lock (gate)
            {
                using var write = BeginUpdate();
                CheckManifest();
                var target = Dll(id);
                var dependencies = Path.Combine(directory,id);
                if (Exists(target) || Exists(dependencies))
                    throw new InvalidDataException("同名のプラグインまたは専用フォルダーが存在します。既存の内容を確認してください。");
                // Publish the root DLL last: the startup loader ignores a staged package.
                var sourceDependencies = Path.Combine(stage.FullName,id);
                var moved = Directory.Exists(sourceDependencies);
                if (moved) Directory.Move(sourceDependencies,dependencies);
                try { File.Move(Path.Combine(stage.FullName,id+".dll"),target); }
                catch (Exception failure) when (moved && failure is (IOException or UnauthorizedAccessException))
                {
                    try { Directory.Move(dependencies,sourceDependencies); }
                    catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                    {
                        throw new InvalidDataException("DLL の追加に失敗しました。追加途中の専用フォルダー「" + id + "」を確認してください。",new AggregateException(failure,rollback));
                    }
                    throw;
                }
            }
            return id;
        }
        finally { TryClean(stage.FullName); }
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (gate)
        {
            RequireId(id);
            using var write = BeginUpdate();
            CheckManifest();
            var lines = ReadManifest();
            if (enabled)
            {
                var file = Dll(id);
                if (!File.Exists(file) || IsLink(file)) throw new InvalidDataException("導入済みの DLL を選んでください。");
                PluginPackage.CheckModule(directory,id);
            }
            var matches = (string line) => line.Trim().Equals(id,StringComparison.OrdinalIgnoreCase);
            if (lines.Any(matches) == enabled) return;
            var next = enabled ? lines.Append(id) : lines.Where(s => !matches(s));
            var temporary = Path.Combine(directory, ".enabled-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllLines(temporary,next);
                File.Move(temporary,Manifest,true);
            }
            finally { File.Delete(temporary); }
        }
    }

    public string? Remove(string id) => Remove(id, File.Move);

    internal string? Remove(string id, Action<string,string> moveDll)
    {
        lock (gate)
        {
            RequireId(id);
            using var write = BeginUpdate();
            CheckManifest();
            if (registered.Contains(id) || ReadManifest().Any(s => s.Trim().Equals(id,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("無効化し、再起動してから削除してください。");
            var dll = Dll(id);
            var deps = Path.Combine(directory,id);
            if (!File.Exists(dll) || IsLink(dll) || IsLink(deps)) throw new InvalidDataException("削除するファイルを確認してください。");
            var holding = Path.Combine(directory,".remove-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(holding);
            var movedDeps=false;
            try
            {
                if (Directory.Exists(deps)) { Directory.Move(deps,Path.Combine(holding,id)); movedDeps=true; }
                moveDll(dll, Path.Combine(holding,id+".dll"));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                if (movedDeps)
                {
                    try { Directory.Move(Path.Combine(holding,id),deps); }
                    catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
                    {
                        // Keep the original payload and any concurrent replacement. Never clean the recovery copy.
                        var recovery = $"plugins/{Path.GetFileName(holding)}/{id}";
                        throw new InvalidDataException($"削除を中止しました。DLL は元の場所にあります。保存先を確認し、{recovery} から plugins/{id} に専用フォルダーを戻してください。",new AggregateException(failure,rollback));
                    }
                }
                TryClean(holding);
                throw;
            }
            // At this point the module cannot load. A locked residue is cleanup, not a failed uninstall.
            return TryClean(holding) ? null : Path.GetFileName(holding);
        }
    }

    private static bool TryClean(string directory)
    {
        try { Directory.Delete(directory,true); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    // Keeping the zero-byte lock file avoids deleting/recreating its identity while another process has it open.
    private FileStream BeginUpdate()
    {
        CheckDirectory();
        var path = Path.Combine(directory,".manager.lock");
        if (IsLink(path)) throw new InvalidDataException("プラグインの管理ロックがリンクです。");
        try { return new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); }
        catch (IOException ex)
        { throw new InvalidDataException("プラグインの保存先をロックできません。他のウィンドウでの変更終了後に再試行し、続く場合は保存先を確認してください。",ex); }
    }
    private string Dll(string id) => Path.Combine(directory,id+".dll");
    private static void RequireId(string id) { if (!IsId(id)) throw new InvalidDataException("プラグイン名が不正です。"); }
    private static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null ||
        ((Directory.Exists(path) || File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint));
    private static bool Exists(string path) => IsLink(path) || Directory.Exists(path) || File.Exists(path);
    private void CheckDirectory() { if (IsLink(directory)) throw new InvalidDataException("プラグインの保存先がリンクです。"); }
    private void CheckManifest() { if (IsLink(Manifest)) throw new InvalidDataException("プラグインの保存先がリンクです。"); }
    private string[] ReadManifest() => File.Exists(Manifest) ? File.ReadAllLines(Manifest) : [];
}
