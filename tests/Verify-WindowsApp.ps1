param([Parameter(Mandatory)][string]$ExePath)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

function Wait-Until {
    param([scriptblock]$Condition, [string]$Description, [int]$Seconds = 40)
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        $result = & $Condition
        if ($result) { return $result }
        Start-Sleep -Milliseconds 300
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Timed out: $Description"
}

function Invoke-Cdp {
    param([string]$Method, [hashtable]$Parameters = @{})
    $script:messageId++
    $id = $script:messageId
    $request = @{ id = $id; method = $Method; params = $Parameters } | ConvertTo-Json -Depth 10 -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($request)
    $timeout = [Threading.CancellationTokenSource]::new(10000)
    try {
        $socket.SendAsync([ArraySegment[byte]]::new($bytes), [Net.WebSockets.WebSocketMessageType]::Text, $true, $timeout.Token).GetAwaiter().GetResult()
        do {
            $stream = [IO.MemoryStream]::new()
            try {
                do {
                    $buffer = [byte[]]::new(16384)
                    $frame = $socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), $timeout.Token).GetAwaiter().GetResult()
                    if ($frame.MessageType -eq [Net.WebSockets.WebSocketMessageType]::Close) { throw 'DevTools connection closed.' }
                    $stream.Write($buffer, 0, $frame.Count)
                } until ($frame.EndOfMessage)
                $reply = [Text.Encoding]::UTF8.GetString($stream.ToArray()) | ConvertFrom-Json
            }
            finally { $stream.Dispose() }
        } until ($reply.id -eq $id)
        if ($reply.error) { throw "$Method failed: $($reply.error.message)" }
        return $reply.result
    }
    finally { $timeout.Dispose() }
}

function Get-PageValue {
    param([string]$Expression)
    $result = Invoke-Cdp 'Runtime.evaluate' @{ expression = $Expression; returnByValue = $true }
    if ($result.exceptionDetails) { throw "Page evaluation failed: $($result.exceptionDetails.text)" }
    return $result.result.value
}

function Click-About {
    $rect = Get-PageValue "(() => { const b = [...document.querySelectorAll('button')].find(e => e.textContent.trim() === 'AsciiBlazor について'); if (!b || b.getClientRects().length === 0) return null; const r = b.getBoundingClientRect(); return {x:r.x+r.width/2,y:r.y+r.height/2}; })()"
    if (-not $rect) { throw 'Visible About button not found.' }
    $null = Invoke-Cdp 'Input.dispatchMouseEvent' @{ type = 'mousePressed'; x = $rect.x; y = $rect.y; button = 'left'; clickCount = 1 }
    $null = Invoke-Cdp 'Input.dispatchMouseEvent' @{ type = 'mouseReleased'; x = $rect.x; y = $rect.y; button = 'left'; clickCount = 1 }
}

$path = (Resolve-Path -LiteralPath $ExePath).Path
# Expose only the real test application's WebView2 on a temporary loopback port.
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
$listener.Start()
$port = $listener.LocalEndpoint.Port
$listener.Stop()
$userData = Join-Path ([IO.Path]::GetTempPath()) ("AsciiBlazor-WebView2-" + [Guid]::NewGuid().ToString('N'))
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $path
$start.WorkingDirectory = Split-Path -Parent $path
$start.UseShellExecute = $false
$start.EnvironmentVariables['WEBVIEW2_USER_DATA_FOLDER'] = $userData
$start.EnvironmentVariables['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS'] = "--remote-debugging-address=127.0.0.1 --remote-debugging-port=$port"
$process = [Diagnostics.Process]::Start($start)
$socket = [Net.WebSockets.ClientWebSocket]::new()
$script:messageId = 0
try {
    $window = Wait-Until -Description 'AsciiBlazor native window' -Condition {
        $process.Refresh()
        if ($process.HasExited) { throw "Application exited: $($process.ExitCode)" }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    }
    if ($window.Current.Name -ne 'AsciiBlazor') { throw "Unexpected window title: $($window.Current.Name)" }
    Write-Host 'PASS: native AsciiBlazor window opened.'
    $target = Wait-Until -Description 'AsciiBlazor WebView2 page' -Condition {
        try {
            @(Invoke-RestMethod -Uri "http://127.0.0.1:$port/json/list" -TimeoutSec 2) |
                Where-Object { $_.type -eq 'page' -and $_.webSocketDebuggerUrl } |
                Select-Object -First 1
        }
        catch { }
    }
    $uri = [Uri]$target.webSocketDebuggerUrl
    if (-not $uri.IsLoopback -or $uri.Port -ne $port) { throw 'Unexpected DevTools target.' }
    $connectTimeout = [Threading.CancellationTokenSource]::new(10000)
    try { $socket.ConnectAsync($uri, $connectTimeout.Token).GetAwaiter().GetResult() }
    finally { $connectTimeout.Dispose() }
    Write-Host "WebView2 page: $($target.title) | $($target.url)"
    $hasButton = "Array.from(document.querySelectorAll('button')).some(b => b.textContent.trim() === 'AsciiBlazor について' && b.getClientRects().length > 0)"
    $aboutVisible = "Array.from(document.querySelectorAll('h2')).some(h => h.textContent.trim() === 'アプリケーション情報' && h.getClientRects().length > 0)"
    $null = Wait-Until -Description 'Blazor About button rendered' -Condition { Get-PageValue $hasButton }
    Write-Host 'PASS: Blazor control rendered in the real WebView2.'
    if (Get-PageValue $aboutVisible) { throw 'About content was initially visible.' }
    Click-About
    $null = Wait-Until -Description 'About information visible' -Condition { Get-PageValue $aboutVisible }
    Write-Host 'PASS: Clicking About displayed application information.'
    Click-About
    $null = Wait-Until -Description 'About information hidden' -Condition { -not (Get-PageValue $aboutVisible) }
    Write-Host 'PASS: Clicking About again hid application information.'
}
catch {
    try {
        $owned = @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" | Where-Object { $_.CommandLine -like "*$userData*" })
        Write-Host "Isolated WebView2 processes: $($owned.Count)"
        foreach ($child in $owned) {
            Write-Host "WebView2 PID=$($child.ProcessId) parent=$($child.ParentProcessId) expected-port-argument=$($child.CommandLine -like "*--remote-debugging-port=$port*")"
        }
        $listeners = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue)
        foreach ($connection in $listeners) {
            Write-Host "DevTools listener: $($connection.LocalAddress):$($connection.LocalPort) PID=$($connection.OwningProcess)"
        }
        Write-Host "DevTools listeners: $($listeners.Count)"
    }
    catch { Write-Host "WebView2 process diagnostics: $($_.Exception.Message)" }
    try {
        $version = Invoke-RestMethod -Uri "http://127.0.0.1:$port/json/version" -TimeoutSec 3
        Write-Host "WebView2 DevTools version: $($version.Browser)"
    }
    catch { Write-Host "WebView2 version discovery error: $($_.Exception.Message)" }
    try {
        Write-Host "WebView2 targets: $((Invoke-RestMethod -Uri "http://127.0.0.1:$port/json/list" -TimeoutSec 3 | ConvertTo-Json -Depth 5 -Compress))"
    }
    catch { Write-Host "WebView2 target discovery error: $($_.Exception.Message)" }
    Get-ChildItem -LiteralPath (Split-Path -Parent $path) -Filter '*.staticwebassets*' | Select-Object Name,Length | Format-Table | Out-String | Write-Host
    $wwwroot = Join-Path (Split-Path -Parent $path) 'wwwroot'
    if (Test-Path -LiteralPath $wwwroot) {
        Get-ChildItem -LiteralPath $wwwroot -Recurse -File | Select-Object -First 30 FullName,Length | Format-Table | Out-String | Write-Host
    }
    else { Write-Host 'Published wwwroot folder missing.' }
    if ($socket.State -eq [Net.WebSockets.WebSocketState]::Open) {
        try { Write-Host "Page text: $(Get-PageValue 'document.body.innerText')" }
        catch { Write-Host "Page diagnostics: $($_.Exception.Message)" }
    }
    throw
}
finally {
    $socket.Dispose()
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { $process.Kill(); $process.WaitForExit() }
    }
}
