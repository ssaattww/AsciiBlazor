param([string]$ExportedHtml)
$ErrorActionPreference = 'Stop'
$edge = Join-Path ${env:ProgramFiles(x86)} 'Microsoft/Edge/Application/msedge.exe'

# The browser is launched in a unique profile and only its own DevTools port is used.
# Poll the actual output element rather than racing --dump-dom against module evaluation.
$fixtures = @('Verify-FilePreview.html', 'Verify-ElementCatalog.html', 'Verify-VisualEditing.html', 'Verify-ElementSyntax.html', 'Verify-ListTextHistory.html', 'Verify-HistoryFocus.html', 'Verify-TableEditing.html', 'Verify-LocalImages.html', 'Verify-Quotes.html','Verify-CodeColors.html','Verify-Diagrams.html','Verify-DrawioInsertion.html')
if ($ExportedHtml) { $fixtures += $ExportedHtml }
foreach ($fixture in $fixtures) {
    $profile = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString('N'))
    $null = [IO.Directory]::CreateDirectory($profile)
    $uri = if ($fixture -ceq $ExportedHtml -and $ExportedHtml) { [uri](Resolve-Path -LiteralPath $fixture).Path } else { [uri](Join-Path $PSScriptRoot $fixture) }
    $isExport = $fixture -ceq $ExportedHtml -and $ExportedHtml
    $expression = "document.querySelector('output')?.textContent"
    if ($isExport) {
        $expression = @'
(async () => {
  if (document.URL !== __EXPECTED_DOCUMENT_URL__ || document.readyState !== 'complete') return 'RUNNING';
  const expected = [['赤い印',30,10],['縦長の図',14,28],['共通のタイル',24,12],['写真',21,14]];
  const imgs = [...document.images], code = [...document.querySelectorAll('pre code')].map(c => c.textContent);
  if (document.querySelector('h1')?.textContent !== '書き出しの確認' || !document.body.textContent.includes('保存した本文。')) return 'FAIL: title or paragraph (h1=' + JSON.stringify(document.querySelector('h1')?.textContent) + ', charset=' + document.characterSet + ')';
  if (code.length !== 3 || code[0] !== '// SINGLE-TAG-VISIBLE' || code[1] !== '起動基盤の段階では、ホーム画面と「AsciiBlazor について」を表示できます。') return 'FAIL: source ranges';
  if (document.querySelector('pre code .code-mark .tok-comment')?.textContent !== '// SINGLE-TAG-VISIBLE') return 'FAIL: selected local excerpt has no line and lexical coloring';
  if (!code[2].includes('外部引用') || document.documentElement.outerHTML.includes('fixture_redaction_canary')) return 'FAIL: external diagnostic';
  if (imgs.length !== expected.length) return 'FAIL: image count';
  for (const [i,img] of imgs.entries()) {
    await img.decode();
    if (!img.src.startsWith('data:image/') || img.alt !== expected[i][0] || img.naturalWidth !== expected[i][1] || img.naturalHeight !== expected[i][2]) return 'FAIL: image ' + i;
  }
  if (getComputedStyle(document.body).color !== 'rgb(35, 51, 71)' || getComputedStyle(document.querySelector('pre')).backgroundColor !== 'rgb(241, 244, 248)') return 'FAIL: styles';
  if (!document.querySelector('meta[http-equiv]')?.content.includes("default-src 'none'") || document.querySelector('script,button,input,iframe,link,form')) return 'FAIL: document boundary';
  return 'PASS';
})()
'@
        $expression = $expression.Replace('__EXPECTED_DOCUMENT_URL__', (ConvertTo-Json -InputObject $uri.AbsoluteUri -Compress))
    }
    $browser = Start-Process -FilePath $edge -ArgumentList @(
        '--headless', '--disable-extensions', '--disable-background-networking', '--allow-file-access-from-files',
        "--user-data-dir=`"$profile`"", '--remote-debugging-port=0', "`"$($uri.AbsoluteUri)`"") -PassThru
    $socket = [System.Net.WebSockets.ClientWebSocket]::new()
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(40))
    try {
        $portFile = Join-Path $profile 'DevToolsActivePort'
        do {
            if ($browser.HasExited) { throw "Edge exited before $fixture completed." }
            $timeout.Token.ThrowIfCancellationRequested()
            Start-Sleep -Milliseconds 250
        } until (Test-Path -LiteralPath $portFile)
        $port = [int](Get-Content -LiteralPath $portFile)[0]
        do {
            $timeout.Token.ThrowIfCancellationRequested()
            $targets = Invoke-RestMethod "http://127.0.0.1:$port/json/list" -TimeoutSec 3
            $matches = @(foreach ($target in $targets) {
                if ($target.type -eq "page" -and $target.url -eq $uri.AbsoluteUri -and
                    $target.webSocketDebuggerUrl -is [string]) { $target }
            })
            if ($matches.Count -gt 1) { throw "Several DevTools pages match the isolated fixture." }
            $page = if ($matches.Count -eq 1) { $matches[0] } else { $null }
            if (!$page) { Start-Sleep -Milliseconds 250 }
        } until ($page)
        $ws = [uri]$page.webSocketDebuggerUrl
        if ($ws.Scheme -ne 'ws' -or $ws.Host -ne '127.0.0.1' -or $ws.Port -ne $port) { throw 'Unexpected DevTools endpoint.' }
        $socket.ConnectAsync($ws, $timeout.Token).GetAwaiter().GetResult()
        $requestId = 0
        $last = ''
        do {
            $timeout.Token.ThrowIfCancellationRequested()
            $requestId++
            $json = @{ id = $requestId; method = 'Runtime.evaluate'; params = @{
                expression = $expression; returnByValue = $true; awaitPromise = $true
            }} | ConvertTo-Json -Depth 5 -Compress
            $bytes = [Text.Encoding]::UTF8.GetBytes($json)
            $socket.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text,
                $true, $timeout.Token).GetAwaiter().GetResult()
            do {
                $buffer = [byte[]]::new(4096)
                $message = [IO.MemoryStream]::new()
                try {
                    do {
                        $part = $socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), $timeout.Token).GetAwaiter().GetResult()
                        $message.Write($buffer, 0, $part.Count)
                    } until ($part.EndOfMessage)
                    $reply = [Text.Encoding]::UTF8.GetString($message.ToArray()) | ConvertFrom-Json
                } finally { $message.Dispose() }
            } until ($reply.id -eq $requestId)
            if ($reply.error -or $reply.result.exceptionDetails) { throw "DOM evaluation failed: $($reply | ConvertTo-Json -Depth 6)" }
            $status = $reply.result.result.value
            if ($status -ne $last) { Write-Host "${fixture}: $status"; $last = $status }
            if ($status -like 'FAIL:*') { throw "${fixture}: $status" }
            if ($status -ne 'PASS') { Start-Sleep -Milliseconds 250 }
        } until ($status -eq 'PASS')
        Write-Host "PASS: ${fixture} completed every DOM assertion."
    } finally {
        $timeout.Dispose()
        $socket.Dispose()
        $browser.Refresh()
        if (!$browser.HasExited) { $browser.Kill($true); $browser.WaitForExit() }
        # Remove only the unique profile created by this iteration. The runner
        # also discards its temporary directory if a browser file is still locked.
        try { [IO.Directory]::Delete($profile, $true) }
        catch [IO.IOException] { Write-Warning "Temporary Edge profile remains locked." }
        catch [UnauthorizedAccessException] { Write-Warning "Temporary Edge profile remains inaccessible." }
    }
}
