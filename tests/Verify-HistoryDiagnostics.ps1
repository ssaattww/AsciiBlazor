param([Parameter(Mandatory)][string]$ExePath, [Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'History diagnostics require an isolated GitHub-hosted Windows runner.'
}
$exe=(Resolve-Path -LiteralPath $ExePath).Path
$results=@()
foreach ($round in 1..3) {
    foreach ($case in @('Structural','MixedTag')) {
        $evidence=Join-Path $EvidenceDirectory "$round-$case/export.html"
        Write-Host "START history diagnostic round=$round case=$case"
        try {
            & "$PSScriptRoot/Verify-WindowsApp.ps1" -ExePath $exe -ExportEvidencePath $evidence -HistoryDiagnosticsCase $case
            $results+=@{round=$round;case=$case;success=$true}
            Write-Host "PASS history diagnostic round=$round case=$case"
        } catch {
            $results+=@{round=$round;case=$case;success=$false;reason=$_.Exception.Message}
            Write-Host "FAIL history diagnostic round=$round case=$case : $($_.Exception.Message)"
        }
    }
}
$null=[IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($EvidenceDirectory))
$results | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $EvidenceDirectory 'results.json') -Encoding UTF8
if (@($results | Where-Object {!$_.success}).Count) { throw 'One or more isolated history diagnostics failed. Compare the recorded stages.' }
