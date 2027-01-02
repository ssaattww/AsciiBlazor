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
$diagram = 'AsciiBlazor.Diagrams'
$diagramSource = Join-Path $build "plugins/$diagram.dll"
$diagramDependencies = Join-Path $build "plugins/$diagram"
foreach ($required in @('Mermaider.dll','Sugiyama.dll','Microsoft.Extensions.ObjectPool.dll','THIRD-PARTY-NOTICES.txt')) {
    if (!(Test-Path (Join-Path $diagramDependencies $required))) { throw "Missing diagram dependency $required." }
}
if ((Test-Path (Join-Path $build "$diagram.dll")) -or (Test-Path (Join-Path $build 'Mermaider.dll'))) { throw 'Diagram module leaked into the host root.' }
$diagramArchive = Join-Path $artifactDirectory "$diagram.zip"
Compress-Archive -LiteralPath @($diagramSource,$diagramDependencies) -DestinationPath $diagramArchive
$diagramDocument = (Resolve-Path (Join-Path $PSScriptRoot '../samples/element-catalog/diagrams.adoc')).Path
function Test-DiagramDocument {
    param([switch]$Unavailable)
    $expected = if ($Unavailable) {'作図プラグインを有効にしてください。'} else {'Mermaid フローチャート'}
    & "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe -StartupArguments @($diagramDocument) -StartupExpected @('テキスト作図',$expected)
}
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
    foreach ($case in @('Disable','Reinstall','Active')) {
        & "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe -PluginManagerCase $case -PluginArchive $archive -ManagerEvidence (Join-Path $artifactDirectory 'verification')
    }
    [IO.File]::WriteAllText($manifest, '')
    Test-DiagramDocument -Unavailable
    Test-InstalledApp -Mode 'disabled' -Unavailable
    Remove-Item -LiteralPath (Join-Path $dir "$diagram.dll")
    Remove-Item -LiteralPath (Join-Path $dir $diagram) -Recurse
    Remove-Item -LiteralPath (Join-Path $dir "$color.dll")
    Remove-Item -LiteralPath (Join-Path $dir $color) -Recurse
    Remove-Item -LiteralPath $installed
    [IO.File]::WriteAllLines($manifest, @('AsciiBlazor.GitHub', $color, $diagram))
    Test-DiagramDocument -Unavailable
    Test-InstalledApp -Mode 'missing DLL' -Unavailable
    Expand-Archive -LiteralPath $archive -DestinationPath $dir
    Expand-Archive -LiteralPath $colorArchive -DestinationPath $dir
    Expand-Archive -LiteralPath $diagramArchive -DestinationPath $dir
    foreach ($dependency in (Get-ChildItem -File $diagramDependencies)) {
        if ((Get-FileHash $dependency.FullName).Hash -cne (Get-FileHash (Join-Path $dir "$diagram/$($dependency.Name)")).Hash) { throw 'Wrong diagram dependency after reinstall.' }
    }
    Test-DiagramDocument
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
