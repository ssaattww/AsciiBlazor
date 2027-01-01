param([Parameter(Mandatory)][string]$BuildDirectory,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$app=(Resolve-Path $BuildDirectory).Path
$evidence=[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($EvidenceDirectory)).FullName
$assets=Join-Path $app 'plugins/AsciiBlazor.Drawio/v33.0.9'
$installer=Join-Path $app 'tools/InstallDrawio.cs'
if ((Test-Path $assets) -or !(Test-Path $installer)) { throw 'The ZIP must contain the installer, not the official assets.' }
# Install into a disposable copy only. artifacts/windows remains suitable for normal distribution.
$temp=[IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("AB-drawio-"+[Guid]::NewGuid().ToString('N')))).FullName
try {
    $run=Join-Path $temp 'app'
    Copy-Item -LiteralPath $app -Destination $run -Recurse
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
    & $test -ExePath $exe -StartupArguments @($doc) -DrawioMode 'missing' -DrawioEvidence $evidence
    if ((Get-FileHash $sample).Hash -ne $imageHash) { throw 'Missing assets changed the original diagram.' }
    & dotnet run --file (Join-Path $run 'tools/InstallDrawio.cs') -- $run
    if ($LASTEXITCODE) { throw 'Failed to install the pinned upstream editor.' }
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
} finally { [IO.Directory]::Delete($temp,$true) }
