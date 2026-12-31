param([Parameter(Mandatory)][string]$BuildDirectory)
$ErrorActionPreference = 'Stop'
$build = (Resolve-Path $BuildDirectory).Path
$artifactDirectory = Split-Path -Parent $build
$pluginName = 'AsciiBlazor.GitHub.dll'
if (Test-Path (Join-Path $build $pluginName)) { throw 'Host has a duplicate GitHub DLL at its root.' }
$source = Join-Path $build "plugins/$pluginName"
$archive = Join-Path $artifactDirectory 'AsciiBlazor.GitHub.zip'
Compress-Archive -LiteralPath $source -DestinationPath $archive
$color = 'AsciiBlazor.SyntaxHighlighting'
$colorSource = Join-Path $build "plugins/$color.dll"
if (Test-Path (Join-Path $build "$color.dll")) { throw 'Duplicate syntax DLL in the host root.' }
$colorArchive = Join-Path $artifactDirectory "$color.zip"
$colorDependencies = Join-Path $build "plugins/$color"
foreach ($required in @('TextMateSharp.dll','TextMateSharp.Grammars.dll','GregsEx.dll','THIRD-PARTY-NOTICES.txt')) {
    if (!(Test-Path (Join-Path $colorDependencies $required))) { throw "Missing syntax dependency $required." }
    if (Test-Path (Join-Path $build $required)) { throw "Syntax dependency leaked into the host root: $required." }
}
Compress-Archive -LiteralPath @($colorSource,$colorDependencies) -DestinationPath $colorArchive
$hostZip = Join-Path $artifactDirectory 'AsciiBlazor-Windows.zip'
Compress-Archive -Path "$build/*" -DestinationPath $hostZip
# Exercise only the extracted bundle, leaving the CI artifacts immutable.
$testApp = Join-Path $env:RUNNER_TEMP "AsciiBlazor-install-$([Guid]::NewGuid())"
Expand-Archive -LiteralPath $hostZip -DestinationPath $testApp
$dir = Join-Path $testApp 'plugins'
$manifest = Join-Path $dir 'enabled.txt'
$installed = Join-Path $dir $pluginName
$exe = Join-Path $testApp 'AsciiBlazor.exe'
$hostHash = (Get-FileHash $exe).Hash
if (@(Get-Content $manifest) -notcontains 'AsciiBlazor.GitHub') { throw 'Bundled module is not enabled by default.' }
function Test-InstalledApp {
    param([Parameter(Mandatory)][string]$Mode, [switch]$Unavailable)
    Write-Host "START: extracted Windows app ($Mode)."
    if ((Get-FileHash $exe).Hash -cne $hostHash) { throw 'Host executable changed during plugin installation.' }
    # Keep the existing successful UI-smoke invocation in the runner PowerShell.
    # Each call still opens a fresh application process and isolated WebView profile.
    if ($Unavailable) {
        & "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe -PluginUnavailable
    } else {
        & "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe -CheckGitHubCredential -ExportEvidencePath (Join-Path $artifactDirectory 'verification/export.html')
    }
    Write-Host "PASS: extracted Windows app ($Mode)."
}
try {
    [IO.File]::WriteAllText($manifest, '')
    Test-InstalledApp -Mode 'disabled' -Unavailable
    Remove-Item -LiteralPath (Join-Path $dir "$color.dll")
    Remove-Item -LiteralPath (Join-Path $dir $color) -Recurse
    Remove-Item -LiteralPath $installed
    [IO.File]::WriteAllLines($manifest, @('AsciiBlazor.GitHub', $color))
    Test-InstalledApp -Mode 'missing DLL' -Unavailable
    Expand-Archive -LiteralPath $archive -DestinationPath $dir
    Expand-Archive -LiteralPath $colorArchive -DestinationPath $dir
    foreach ($dependency in (Get-ChildItem -File $colorDependencies)) {
        if ((Get-FileHash $dependency.FullName).Hash -cne (Get-FileHash (Join-Path $dir "$color/$($dependency.Name)")).Hash) { throw 'Wrong syntax dependency after reinstall.' }
    }
    if ((Get-FileHash $colorSource).Hash -cne (Get-FileHash (Join-Path $dir "$color.dll")).Hash) { throw 'Wrong syntax plugin after reinstall.' }
    if ((Get-FileHash $installed).Hash -cne (Get-FileHash $source).Hash) { throw 'Independent plugin package differs from bundled plugin.' }
    Test-InstalledApp -Mode 'reinstalled DLL'
    Write-Host 'PASS: identical host executable across disable, missing DLL, and reinstall from independent ZIP.'
} finally {
    Remove-Item -LiteralPath $testApp -Recurse -Force
}
