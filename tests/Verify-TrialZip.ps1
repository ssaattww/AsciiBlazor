# Verify the archived bytes on a fresh Windows runner rather than launching the original publish directory.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This check requires an ephemeral GitHub-hosted runner.'
}
$zip = Join-Path $env:RUNNER_TEMP 'trial.zip'
$evidence = [IO.Directory]::CreateDirectory((Join-Path $env:GITHUB_WORKSPACE 'artifacts/trial-verification')).FullName
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $zip).Hash.ToLowerInvariant()
$checkout = git rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $checkout -cne $env:GITHUB_SHA) { throw 'Checkout differs from the workflow target.' }
[ordered]@{
    sourceCommit = $env:SOURCE_SHA; checkoutCommit = $checkout; runId = $env:GITHUB_RUN_ID
    attempt = $env:GITHUB_RUN_ATTEMPT; artifactId = $env:ARTIFACT_ID
    expectedSha256 = $env:EXPECTED_DIGEST; downloadedSha256 = $hash
    windows = [Environment]::OSVersion.VersionString; installedSdks = @(dotnet --list-sdks)
    scope = 'Hosted Windows only; no SDK-free physical PC verified.'
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'archive.json') -Encoding UTF8
if ($hash -ne $env:EXPECTED_DIGEST) { throw 'Downloaded ZIP digest differs from the uploaded artifact digest.' }
$root = Join-Path $env:RUNNER_TEMP ("AsciiBlazor trial " + [Guid]::NewGuid().ToString('N'))
$app = Join-Path $root 'extracted'
$docs = Join-Path $root 'sample files'
$figures = [IO.Directory]::CreateDirectory((Join-Path $docs 'figures')).FullName
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $app)
$exe = (Resolve-Path -LiteralPath (Join-Path $app 'AsciiBlazor.exe')).Path
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures/local-images/first/figures/mark.svg') -Destination $figures
$doc = Join-Path $docs 'trial document.adoc'
$source = "= Startup title`r`n`r`nStartup body`r`n`r`nimage::figures/mark.svg[Trial red mark]`r`n"
$utf8 = [Text.UTF8Encoding]::new($true)
[IO.File]::WriteAllText($doc, $source, $utf8)
$ui = Join-Path $PSScriptRoot 'Verify-WindowsApp.ps1'
# CWD is the extraction, separate from the document and image directories.
& $ui -ExePath $exe -StartupArguments @($doc) -StartupExpected @('Startup title','Startup body') -StartupEdit -TrialEvidence (Join-Path $evidence 'opened')
$expected = [byte[]]($utf8.GetPreamble() + $utf8.GetBytes($source.Replace('Startup body','Saved body')))
if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($doc)) -cne [Convert]::ToBase64String($expected)) {
    throw 'The edited document did not retain exactly the expected bytes.'
}
& $ui -ExePath $exe -StartupArguments @($doc) -StartupExpected @('Startup title','Saved body') -TrialEvidence (Join-Path $evidence 'reopened')
Write-Host "PASS: trial ZIP $hash (artifact $env:ARTIFACT_ID); actual image, edit/save and fresh-process reopen."
