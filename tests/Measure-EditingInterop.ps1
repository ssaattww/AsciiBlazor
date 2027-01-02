param([string]$Output='artifacts/verification/editing-interop.json')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$outPath=[IO.Path]::GetFullPath((Join-Path $repo $Output))
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($outPath))
if(Test-Path $outPath){throw "Output already exists: $outPath"}
$tempRoot=if($env:RUNNER_TEMP){$env:RUNNER_TEMP}else{[IO.Path]::GetTempPath()}
$tempRoot=[IO.Path]::GetFullPath($tempRoot).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar)
$tempName="asciiblazor-interop-"+[guid]::NewGuid().ToString('N')
$temp=Join-Path $tempRoot $tempName
$null=[IO.Directory]::CreateDirectory($temp)
$baseline='942b580fe4c19b98cb343dbbd4c503efa33a53da'
$archive=Join-Path $temp 'source.zip'
$checkout=Join-Path $temp 'source'
$build=Join-Path $temp 'app'
$process=$null
$previousOutput=$env:ASCIIBLAZOR_PROBE_OUTPUT
try {
    git -C $repo archive --format=zip -o $archive $baseline
    if($LASTEXITCODE -ne 0){throw "Cannot archive the #54 baseline. Fetch commit $baseline to reproduce this measurement."}
    Expand-Archive -LiteralPath $archive -DestinationPath $checkout
    & (Join-Path $checkout 'tests/EditingInteropProbe/Patch.ps1') -Root $checkout
    dotnet publish (Join-Path $checkout 'src/AsciiBlazor/AsciiBlazor.csproj') -c Release -f net10.0-windows10.0.19041.0 -p:RuntimeIdentifierOverride=win-x64 -p:WindowsAppSDKSelfContained=true -p:SelfContained=true -p:WindowsPackageType=None -o $build
    if($LASTEXITCODE -ne 0){throw 'Probe publish failed.'}
    $env:ASCIIBLAZOR_PROBE_OUTPUT=$outPath
    $process=Start-Process (Join-Path $build 'AsciiBlazor.exe') -PassThru
    $end=[DateTime]::UtcNow.AddMinutes(8)
    do{
        if($process.HasExited){throw 'Probe app exited before measurement.'}
        if([DateTime]::UtcNow -gt $end){throw 'Probe measurement timed out.'}
        Start-Sleep -Milliseconds 250
    }until(Test-Path $outPath)
    $report=Get-Content $outPath -Raw | ConvertFrom-Json
    if($report.error){throw $report.error}
    if($report.iterations -ne 30 -or $report.result.Count -ne 5){throw 'Incomplete A/B report.'}
    foreach($case in $report.result){
        if($case.variants.Count -ne 2){throw "Missing variant: $($case.name)"}
        foreach($variant in $case.variants){
            if($variant.samples.Count -ne 30){throw "Missing sample: $($case.name)"}
            foreach($sample in $variant.samples){
                if(@($sample.calls).Count -ne [int]$variant.managed){throw "Unexpected interop count: $($case.name)"}
            }
        }
    }
    $report | Add-Member -NotePropertyName commit -NotePropertyValue $baseline
    $report | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $outPath -Encoding utf8
    Write-Host "PASS: actual MAUI WebView editing probe $outPath"
}finally{
    if($process -and !$process.HasExited){Stop-Process -Id $process.Id}
    if($null -eq $previousOutput){Remove-Item Env:ASCIIBLAZOR_PROBE_OUTPUT -ErrorAction SilentlyContinue}
    else{$env:ASCIIBLAZOR_PROBE_OUTPUT=$previousOutput}
    # Delete only this exact, non-reparse temporary build directly beneath the chosen root.
    $created=Get-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue
    if($created -and $created.PSIsContainer -and
       $created.Name -ceq $tempName -and
       [IO.Path]::GetFullPath($created.Parent.FullName).TrimEnd([IO.Path]::DirectorySeparatorChar,[IO.Path]::AltDirectorySeparatorChar) -ieq $tempRoot -and
       !($created.Attributes -band [IO.FileAttributes]::ReparsePoint)){
        Remove-Item -LiteralPath $created.FullName -Force -Recurse -ErrorAction SilentlyContinue
    }
}
