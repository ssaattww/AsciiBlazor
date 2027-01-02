param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
if (-not ('TrialToken' -as [type])) {
    Add-Type @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class TrialToken {
    [DllImport("advapi32", SetLastError=true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32", SetLastError=true)] static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int returned);
    [DllImport("kernel32", SetLastError=true)] static extern bool CloseHandle(IntPtr handle);
    public static bool IsElevated(IntPtr process) {
        IntPtr token;
        if (!OpenProcessToken(process, 0x0008, out token)) throw new Win32Exception();
        try {
            int elevated, size;
            if (!GetTokenInformation(token, 20, out elevated, 4, out size)) throw new Win32Exception();
            return elevated != 0;
        } finally { CloseHandle(token); }
    }
}
'@
}
$process.Refresh()
$coreclr = $process.Modules | Where-Object { $_.ModuleName -ieq 'coreclr.dll' } | Select-Object -First 1
if (!$coreclr -or (Split-Path -Parent $coreclr.FileName) -ine (Split-Path -Parent $process.MainModule.FileName)) {
    throw 'The running process did not load CoreCLR from the extracted trial app.'
}
$edge = Get-OwnedWebViewProcesses | Where-Object { $_.ExecutablePath } | Select-Object -First 1
if (!$edge) { throw 'No owned WebView2 runtime was observed.' }
[ordered]@{
    processId = $process.Id; exe = $process.MainModule.FileName
    elevatedAppToken = [TrialToken]::IsElevated($process.Handle)
    coreClrPath = $coreclr.FileName; coreClrVersion = $coreclr.FileVersionInfo.FileVersion
    webView2Path = $edge.ExecutablePath
    webView2Version = [Diagnostics.FileVersionInfo]::GetVersionInfo($edge.ExecutablePath).FileVersion
} | ConvertTo-Json | Set-Content -LiteralPath "$Path.json" -Encoding UTF8

# Natural dimensions alone do not prove decoding. Sample the existing 30x10 fixture's solid fill.
$null = Wait-Until -Description 'Rendered document-relative red mark in foreground app' -Condition {
    if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) {
        $null = [AppSmokeInput]::SetForegroundWindow($AppHandle)
        return
    }
    $image = Find-RevealedName 'Trial red mark' ([System.Windows.Automation.ControlType]::Image)
    if (!$image) { return }
    $b = $image.Current.BoundingRectangle
    $scale = [AppSmokeInput]::GetDpiForWindow($AppHandle) / 96.0
    if ([Math]::Abs($b.Width - 30*$scale) -gt 2 -or [Math]::Abs($b.Height - 10*$scale) -gt 2) { return }
    $client = [AppSmokeInput+RECT]::new()
    $origin = [AppSmokeInput+POINT]::new()
    if (![AppSmokeInput]::GetClientRect($AppHandle,[ref]$client) -or ![AppSmokeInput]::ClientToScreen($AppHandle,[ref]$origin)) {
        throw 'Could not measure the test app client area.'
    }
    $bitmap = [Drawing.Bitmap]::new($client.Right-$client.Left,$client.Bottom-$client.Top)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { return }
        $graphics.CopyFromScreen($origin.X,$origin.Y,0,0,$bitmap.Size)
        if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { return }
        $bitmap.Save("$Path.png",[Drawing.Imaging.ImageFormat]::Png)
        foreach ($fraction in @(0.25,0.5,0.75)) {
            $pixel = $bitmap.GetPixel([int]($b.Left+$fraction*$b.Width-$origin.X),[int]($b.Top+$b.Height/2-$origin.Y))
            if ($pixel.R -ne 206 -or $pixel.G -ne 32 -or $pixel.B -ne 54) { return }
        }
        return $true
    } finally { $graphics.Dispose(); $bitmap.Dispose() }
}
