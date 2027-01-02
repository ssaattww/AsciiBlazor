param([Parameter(Mandatory)][string]$BuildDirectory,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$app=(Resolve-Path $BuildDirectory).Path
$evidence=[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($EvidenceDirectory)).FullName
$artifacts=Split-Path -Parent $app
$module='AsciiBlazor.Drawio'
$plugins=Join-Path $app 'plugins'
$setup=Join-Path $artifacts 'drawio-setup/InstallDrawio.exe'
$zip=Join-Path $artifacts "$module.zip"
if ((Test-Path (Join-Path $app "$module.dll")) -or (Test-Path (Join-Path $plugins "$module/v33.0.9")) -or (Test-Path (Join-Path $app 'tools/InstallDrawio.cs'))) { throw 'Unexpected Draw.io files in the host.' }
# Install into a disposable copy only. artifacts/windows remains suitable for normal distribution.
$temp=[IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("AB-drawio-"+[Guid]::NewGuid().ToString('N')))).FullName
try {
    # Package only our module, its bridge, and the native setup; never copy upstream editor assets.
    $package=[IO.Directory]::CreateDirectory((Join-Path $temp 'package')).FullName
    $payload=[IO.Directory]::CreateDirectory((Join-Path $package "$module/bridge")).FullName
    Copy-Item -LiteralPath (Join-Path $plugins "$module.dll") -Destination $package
    foreach ($bridge in @('index.html','surface.js','editor.csp')) {
        Copy-Item -LiteralPath (Join-Path $plugins "$module/bridge/$bridge") -Destination $payload
    }
    $moduleDir=Split-Path -Parent $payload
    Copy-Item -LiteralPath $setup -Destination $moduleDir
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../LICENSE') -Destination (Join-Path $moduleDir 'LICENSE.txt')
    # Native AOT links the .NET runtime into setup; carry the runtime's notices with that binary.
    $dotnetDir=Split-Path -Parent (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    Copy-Item -LiteralPath (Join-Path $dotnetDir 'LICENSE.txt') -Destination (Join-Path $moduleDir 'DOTNET-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $dotnetDir 'ThirdPartyNotices.txt') -Destination (Join-Path $moduleDir 'DOTNET-ThirdPartyNotices.txt')
    Compress-Archive -LiteralPath @((Join-Path $package "$module.dll"),(Join-Path $package $module)) -DestinationPath $zip

    # Start with an actual host but no Draw.io DLL/bridge. Restore both solely from the independent ZIP.
    $run=[IO.Directory]::CreateDirectory((Join-Path $temp 'app')).FullName
    Get-ChildItem -LiteralPath $app -Force | Where-Object Name -ne 'plugins' | Copy-Item -Destination $run -Recurse
    $runPlugins=[IO.Directory]::CreateDirectory((Join-Path $run 'plugins')).FullName
    Get-ChildItem -LiteralPath $plugins -Force | Where-Object { $_.Name -notin $module,"$module.dll" } | Copy-Item -Destination $runPlugins -Recurse
    $inputs=Join-Path $temp 'document';$null=New-Item -ItemType Directory -Path (Join-Path $inputs 'assets') -Force
    $catalog=Join-Path $PSScriptRoot '../samples/element-catalog'
    Copy-Item -LiteralPath (Join-Path $catalog 'drawio.adoc') -Destination $inputs
    Copy-Item -LiteralPath (Join-Path $catalog 'assets/drawio-pages.drawio.svg') -Destination (Join-Path $inputs 'assets')
    $doc=Join-Path $inputs 'drawio.adoc'
    $exe=Join-Path $run 'AsciiBlazor.exe'
    $base=(Get-FileHash $doc).Hash
    $sample=Join-Path $inputs 'assets/drawio-pages.drawio.svg'
    $imageHash=(Get-FileHash $sample).Hash
    $test=Join-Path $PSScriptRoot 'Verify-WindowsApp.ps1'
    if (Test-Path (Join-Path $runPlugins "$module.dll")) { throw 'Fixture unexpectedly contains a Draw.io DLL.' }
    if (@(Get-Content (Join-Path $runPlugins 'enabled.txt')) -notcontains $module) { throw 'Fixture must request the missing module.' }
    $fixture=Join-Path $inputs 'without-module.adoc'
    Copy-Item -LiteralPath (Join-Path $catalog 'assets/window.svg') -Destination (Join-Path $inputs 'assets')
    [IO.File]::WriteAllLines($fixture,@('= Without plugin','','Startup body','','image::assets/window.svg[普通の画像]','','image::assets/drawio-pages.drawio.svg[温度の作図例]'))
    & $test -ExePath $exe -StartupArguments @($fixture) -StartupExpected @('Startup body','普通の画像','温度の作図例') -StartupEdit
    & $test -ExePath $exe -StartupArguments @($fixture) -DrawioMode 'uninstalled' -DrawioEvidence $evidence
    $export=[IO.Path]::ChangeExtension($fixture,'.html')
    Copy-Item -LiteralPath $export -Destination (Join-Path $evidence 'drawio-without-plugin.html')
    $html=[IO.File]::ReadAllText($export)
    if (!$html.Contains('Saved body')) { throw 'Export omitted the saved paragraph.' }
    # The shared stylesheet also embeds five SVG icons. Inspect only the two document images.
    $images=@{}
    foreach ($tag in [regex]::Matches($html,'(?i)<img\b[^>]*>')) {
        $img=[Net.WebUtility]::HtmlDecode($tag.Value)
        $alt=[regex]::Match($img,'(?i)\balt="([^"]*)"')
        $src=[regex]::Match($img,'(?i)\bsrc="data:image/svg\+xml;base64,([A-Za-z0-9+/=]+)"')
        if (!$alt.Success -or !$src.Success) { throw 'Exported image has no alt text or embedded SVG.' }
        $images.Add($alt.Groups[1].Value,[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($src.Groups[1].Value)))
    }
    if ($images.Count -ne 2 -or $images['普通の画像'] -notmatch '#ffce69') { throw 'Ordinary SVG missing from the document images.' }
    if ($images['温度の作図例'] -notmatch '温度の図' -or $images['温度の作図例'] -match 'PRIVATE-PAGE-8730|mxfile|\scontent="') { throw 'Exported Draw.io SVG missing its visible diagram or exposing its private model.' }
    if ((Get-FileHash $sample).Hash -ne $imageHash) { throw 'Missing plugin changed the image.' }
    Expand-Archive -LiteralPath $zip -DestinationPath $runPlugins
    $installer=Join-Path $runPlugins "$module/InstallDrawio.exe"
    $assets=Join-Path $runPlugins "$module/v33.0.9"
    if ((Test-Path $assets) -or !(Test-Path $installer)) { throw 'Invalid standalone module ZIP.' }
    $badArchive=Join-Path $temp 'invalid.tar.gz'
    [IO.File]::WriteAllText($badArchive,'not the pinned version')
    & $installer $run --accept-upstream-terms $badArchive
    if ($LASTEXITCODE -ne 1 -or (Test-Path $assets) -or @(Get-ChildItem (Split-Path $assets) -Filter '.install-*' -Force).Count) { throw 'Unexpected result on archive hash mismatch.' }
    & $installer $run
    if ($LASTEXITCODE -ne 2 -or (Test-Path $assets)) { throw 'Installation requires explicit consent.' }
    & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'missing' -DrawioEvidence $evidence
    if ((Get-FileHash $sample).Hash -ne $imageHash) { throw 'Missing assets changed the original diagram.' }
    & $installer $run --accept-upstream-terms
    if ($LASTEXITCODE -ne 0) { throw 'Native installer failed.' }
    foreach ($notice in @('LICENSE','README.md')) {
        if (!(Test-Path -LiteralPath (Join-Path $assets "upstream/$notice"))) { throw "Missing upstream notice: $notice" }
    }
    try { & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'save' -DrawioEvidence $evidence }
    catch {
        $originalFailure=$_
        # Diagnose the already-observed same-process failure without turning it into a pass.
        [xml]$checkSaved=[IO.File]::ReadAllText($sample)
        if ($checkSaved.DocumentElement.InnerText.Contains('CI-Edited')) {
            Write-Host 'First save persisted the edited label; comparing a fresh app process/profile.'
            try { & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'reopen-saved' -DrawioEvidence $evidence }
            catch { Write-Host 'Fresh process comparison also failed.' }
        }
        throw $originalFailure
    }
    [xml]$saved=[IO.File]::ReadAllText($sample)
    [xml]$model=$saved.DocumentElement.GetAttribute('content')
    if (!$saved.DocumentElement.InnerText.Contains('CI-Edited') -or @($model.mxfile.diagram).Count -ne 2 -or (Get-FileHash $doc).Hash -ne $base) { throw 'Existing draw.io model or source document changed unexpectedly.' }
    & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'reopen-saved' -DrawioEvidence $evidence
    & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'new' -DrawioEvidence $evidence
    $updated=[IO.File]::ReadAllText($doc)
    $refs=[regex]::Matches($updated,'image::(figure-[0-9a-f]{32}\.drawio\.svg)\[図\]')
    if ($refs.Count -ne 1 -or !(Test-Path (Join-Path $inputs ("assets/"+$refs[0].Groups[1].Value)))) { throw 'New image reference and file must agree.' }
    $tailDoc=Join-Path $inputs 'tail.adoc'
    [IO.File]::WriteAllLines($tailDoc, @('= Tail','','本文','',':imagesdir: ./assets/'))
    & $test -ExePath $exe -StartupArguments @($tailDoc) -DrawioMode 'tail' -DrawioEvidence $evidence
    $tailRef=[regex]::Matches([IO.File]::ReadAllText($tailDoc),'image::(figure-[0-9a-f]{32}\.drawio\.svg)\[図\]')
    if ($tailRef.Count -ne 1 -or !(Test-Path (Join-Path $inputs ("assets/"+$tailRef[0].Groups[1].Value))) -or (Test-Path (Join-Path $inputs $tailRef[0].Groups[1].Value))) { throw 'Tail insertion did not respect the final imagesdir.' }
    & $test -ExePath $exe -StartupArguments @($tailDoc) -DrawioMode 'reopen-new' -DrawioEvidence $evidence
    Write-Host 'PASS: restored new image was opened in the official editor; the editor sends data only after observing the iframe policy and its local subresource request.'
    $pendingDoc=Join-Path $inputs 'pending.adoc'
    $null=New-Item -ItemType Directory -Path (Join-Path $inputs 'other') -Force
    [IO.File]::WriteAllLines($pendingDoc, @('= Pending',':imagesdir: assets','','本文'))
    & $test -ExePath $exe -StartupArguments @($pendingDoc) -DrawioMode 'pending-tail' -DrawioEvidence $evidence
    $pendingSource=[IO.File]::ReadAllText($pendingDoc)
    $pendingRef=[regex]::Matches($pendingSource,'image::(figure-[0-9a-f]{32}\.drawio\.svg)\[図\]')
    if ($pendingRef.Count -ne 1 -or !$pendingSource.Contains(':imagesdir: other') -or !(Test-Path (Join-Path $inputs ("other/"+$pendingRef[0].Groups[1].Value))) -or (Test-Path (Join-Path $inputs ("assets/"+$pendingRef[0].Groups[1].Value)))) { throw 'Pending imagesdir was not applied to the new diagram.' }
    & $test -ExePath $exe -StartupArguments @($pendingDoc) -DrawioMode 'reopen-new' -DrawioEvidence $evidence
    Write-Host 'PASS: pending direct-edit attribute selected the correct folder; application restart reopened that diagram.'
    $manifest=Join-Path $run 'plugins/enabled.txt'
    [IO.File]::WriteAllLines($manifest,@([IO.File]::ReadAllLines($manifest) | Where-Object { $_ -ne 'AsciiBlazor.Drawio' }))
    & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'disabled' -DrawioEvidence $evidence
    Write-Host 'PASS: isolated Windows app, missing/installed/disabled DLL, click reopen, save/reopen, create, source and file checks.'
    if ((Get-FileHash $exe).Hash -ne (Get-FileHash (Join-Path $app 'AsciiBlazor.exe')).Hash) { throw 'Installing or disabling changed the host executable.' }
} finally { [IO.Directory]::Delete($temp,$true) }
