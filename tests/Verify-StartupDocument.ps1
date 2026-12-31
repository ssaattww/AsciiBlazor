# Run the native application through its public startup argument, not a test-only loader.
param([Parameter(Mandatory)][string]$ExePath)
$ErrorActionPreference='Stop'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("AsciiBlazor startup " + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $fixture
try {
    $doc = Join-Path $fixture 'sample document.adoc'
    $utf8 = [Text.UTF8Encoding]::new($true)
    $original = "= Startup title`r`n`r`nStartup body`r`n`r`n[source,csharp]`r`n----`r`ninclude::local.cs[lines=1]`r`n----`r`n"
    [IO.File]::WriteAllText($doc,$original,$utf8)
    [IO.File]::WriteAllText((Join-Path $fixture 'local.cs'),"// STARTUP-LOCAL`n// OUTSIDE-RANGE",$utf8)
    $runner=Join-Path $PSScriptRoot 'Verify-WindowsApp.ps1'
    & $runner -ExePath $ExePath -StartupArguments @($doc) -StartupExpected @('Startup title','Startup body','// STARTUP-LOCAL') -StartupEdit
    $expected=$original.Replace('Startup body','Saved body')
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($doc)) -cne
        [Convert]::ToBase64String([byte[]]($utf8.GetPreamble()+$utf8.GetBytes($expected)))) {
        throw 'Startup document editing did not save the expected bytes.'
    }
    & $runner -ExePath $ExePath -StartupArguments @('sample document.adoc') -StartupWorkingDirectory $fixture -StartupExpected @('Startup title','Saved body','// STARTUP-LOCAL')
    & $runner -ExePath $ExePath -StartupArguments @((Join-Path $fixture 'missing.adoc')) -StartupFailure -StartupExpected @('文書を開けませんでした。ファイルの場所と読み取り権限を確認してください。')
    & $runner -ExePath $ExePath -StartupArguments @((Join-Path $fixture 'sample.txt')) -StartupFailure -StartupExpected @('起動時には拡張子 .adoc の文書を指定してください。')
    & $runner -ExePath $ExePath -StartupArguments @($doc,$doc) -StartupFailure -StartupExpected @('起動時に指定できる文書は1つです。使用例: AsciiBlazor.exe "C:\docs\sample.adoc"')
    Write-Host 'PASS: startup arguments, space-containing path, local quote, actual edit/save/reopen and error cases.'
}
finally {
    # The uniquely named fixture belongs exclusively to this test.
    [IO.Directory]::Delete($fixture,$true)
}
