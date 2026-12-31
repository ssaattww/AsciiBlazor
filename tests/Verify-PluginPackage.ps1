param([Parameter(Mandatory)][string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$build = (Resolve-Path $BuildDirectory).Path
$artifactDirectory = Split-Path -Parent $build
$pluginName = 'AsciiBlazor.GitHub.dll'
if (Test-Path (Join-Path $build $pluginName)) { throw 'Host has a duplicate GitHub DLL at its root.' }
$source = Join-Path $build "plugins/$pluginName"
$archive = Join-Path $artifactDirectory 'AsciiBlazor.GitHub.zip'
Compress-Archive -LiteralPath $source -DestinationPath $archive
$hostZip = Join-Path $artifactDirectory 'AsciiBlazor-Windows.zip'
Compress-Archive -Path "$build/*" -DestinationPath $hostZip
# Exercise only the extracted bundle, leaving the CI artifacts immutable.
$testApp = Join-Path $env:RUNNER_TEMP "AsciiBlazor-install-$([Guid]::NewGuid())"
Expand-Archive -LiteralPath $hostZip -DestinationPath $testApp
$dir = Join-Path $testApp 'plugins'
$manifest = Join-Path $dir 'enabled.txt'
$installed = Join-Path $dir $pluginName
$exe = Join-Path $testApp 'AsciiBlazor.exe'
if (@(Get-Content $manifest) -notcontains 'AsciiBlazor.GitHub') { throw 'Bundled module is not enabled by default.' }
function Test-InstalledApp {
    param([switch]$Unavailable)
    $options = if ($Unavailable) { @('-PluginUnavailable') } else {
        @('-CheckGitHubCredential', '-ExportEvidencePath', (Join-Path $artifactDirectory 'verification/export.html'))
    }
    & powershell.exe -NoProfile -File "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe @options
    if ($LASTEXITCODE -ne 0) { throw "Installed app verification failed ($LASTEXITCODE)." }
}
try {
    [IO.File]::WriteAllText($manifest, '')
    Test-InstalledApp -Unavailable
    Remove-Item -LiteralPath $installed
    [IO.File]::WriteAllText($manifest, 'AsciiBlazor.GitHub')
    Test-InstalledApp -Unavailable
    Expand-Archive -LiteralPath $archive -DestinationPath $dir
    if ((Get-FileHash $installed).Hash -cne (Get-FileHash $source).Hash) { throw 'Independent plugin package differs from bundled plugin.' }
    Test-InstalledApp
    Write-Host 'PASS: identical host executable across disable, missing DLL, and reinstall from independent ZIP.'
} finally {
    Remove-Item -LiteralPath $testApp -Recurse -Force
}
