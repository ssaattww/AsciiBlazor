using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static class ManifestReplacementProbe
{
    // FileSystem.Windows.GetImmediateLinkTarget uses this open on ordinary files, too.
    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle OpenForMetadata(string path, uint access, FileShare share,
        IntPtr security, FileMode disposition, uint flags, IntPtr template);

    internal static void Run(string directory)
    {
        if (!OperatingSystem.IsWindows()) return;
        var target = Path.Combine(directory,"probe-old");
        var source = Path.Combine(directory,"probe-new");
        File.WriteAllText(target,"old");
        File.WriteAllText(source,"new");
        try
        {
            using (var handle = OpenForMetadata(target,0,FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero,FileMode.Open,0x02000000 | 0x00200000,IntPtr.Zero))
            {
                if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                try { File.Move(source,target,true); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    Console.WriteLine($"PROBE: File.Move with a metadata reader: {ex.GetType().Name} HResult=0x{ex.HResult:X8}.");
                    if (File.ReadAllText(target)!="old" || File.ReadAllText(source)!="new") throw;
                }
            }
            if (File.Exists(source)) File.Move(source,target,true);
            else Console.WriteLine("PROBE: this Windows filesystem permitted replacing a target with an open metadata reader.");
            if (File.ReadAllText(target)!="new") throw new Exception("Replacement after reader release failed.");
        }
        finally { File.Delete(source); File.Delete(target); }
    }
}
