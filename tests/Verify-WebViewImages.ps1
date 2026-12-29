# Only the WebView of the dedicated CI app profile is inspected; do not capture the desktop.
Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing @'
using System;
using System.Drawing;
public static class AppImageEvidence
{
    public static int[] CountColors(Bitmap bitmap, int[] colors)
    {
        int[] counts = new int[colors.Length];
        for (int y = 0; y < bitmap.Height; y++)
        for (int x = 0; x < bitmap.Width; x++)
        {
            Color p = bitmap.GetPixel(x, y);
            for (int i = 0; i < colors.Length; i++)
            {
                int c = colors[i];
                if (Math.Abs(p.R - ((c >> 16) & 255)) <= 5 &&
                    Math.Abs(p.G - ((c >> 8) & 255)) <= 5 &&
                    Math.Abs(p.B - (c & 255)) <= 5) counts[i]++;
            }
        }
        return counts;
    }
}
'@

function Invoke-ImageEvidenceCommand($Socket, $Token, [string]$Method, $Arguments) {
    $request = @{ id = 1; method = $Method; params = $Arguments } | ConvertTo-Json -Depth 5 -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($request)
    $Socket.SendAsync([ArraySegment[byte]]::new($bytes), [System.Net.WebSockets.WebSocketMessageType]::Text,
        $true, $Token).GetAwaiter().GetResult()
    do {
        $buffer = [byte[]]::new(16384)
        $message = [IO.MemoryStream]::new()
        try {
            do {
                $part = $Socket.ReceiveAsync([ArraySegment[byte]]::new($buffer), $Token).GetAwaiter().GetResult()
                if ($part.MessageType -eq [System.Net.WebSockets.WebSocketMessageType]::Close) { throw 'WebView inspector disconnected.' }
                $message.Write($buffer, 0, $part.Count)
            } until ($part.EndOfMessage)
            $reply = [Text.Encoding]::UTF8.GetString($message.ToArray()) | ConvertFrom-Json
        } finally { $message.Dispose() }
    } until ($reply.id -eq 1)
    if ($reply.error -or $reply.result.exceptionDetails) { throw "WebView inspection failed: $Method" }
    return $reply.result
}

function Assert-WebViewImageColors([string]$Stage, [int[]]$Present, [int[]]$Absent) {
    $portFile = Wait-Until -Description 'DevTools port in isolated app profile' -Condition {
        if (Test-Path -LiteralPath $userData) {
            $files = @(Get-ChildItem -LiteralPath $userData -Filter DevToolsActivePort -File -Recurse -ErrorAction SilentlyContinue)
            if ($files.Count -gt 1) { throw 'Several inspector port files in the test profile.' }
            if ($files.Count -eq 1) { $files[0] }
        }
    }
    $port = [int](Get-Content -LiteralPath $portFile.FullName)[0]
    $ownedPids = @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" |
        Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
    $listeners = @(Get-NetTCPConnection -LocalPort $port -State Listen)
    if (!$listeners -or @($listeners | Where-Object { $_.OwningProcess -notin $ownedPids -or $_.LocalAddress -notin @('127.0.0.1', '::1') }).Count -ne 0) {
        throw 'Inspector endpoint is outside the isolated app profile or not loopback-only.'
    }
    $pages = @(foreach ($target in (Invoke-RestMethod "http://127.0.0.1:$port/json/list" -TimeoutSec 3)) {
        if ($target.type -eq 'page' -and $target.title -eq 'AsciiBlazor') { $target }
    })
    if ($pages.Count -ne 1) { throw 'Expected one AsciiBlazor WebView page.' }
    $ws = [uri]$pages[0].webSocketDebuggerUrl
    if ($ws.Scheme -ne 'ws' -or $ws.Host -ne '127.0.0.1' -or $ws.Port -ne $port) { throw 'Invalid inspector endpoint.' }
    $socket = [System.Net.WebSockets.ClientWebSocket]::new()
    $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromSeconds(30))
    try {
        $socket.ConnectAsync($ws, $timeout.Token).GetAwaiter().GetResult()
        $page = Invoke-ImageEvidenceCommand $socket $timeout.Token 'Runtime.evaluate' @{
            expression = "document.querySelector('main.welcome h1')?.textContent === 'AsciiBlazor' && !!document.querySelector('iframe.document-frame[sandbox]')"
            returnByValue = $true
        }
        if ($page.result.value -ne $true) { throw 'Expected selected-document preview in the isolated app.' }
        $deadline = [DateTime]::UtcNow.AddSeconds(20)
        $colors = @($Present) + @($Absent)
        do {
            $shot = Invoke-ImageEvidenceCommand $socket $timeout.Token 'Page.captureScreenshot' @{ format = 'png'; fromSurface = $true }
            $stream = [IO.MemoryStream]::new([Convert]::FromBase64String($shot.data))
            try {
                $bitmap = [Drawing.Bitmap]::new($stream)
                try {
                    $size = "$($bitmap.Width)x$($bitmap.Height)"
                    $counts = [AppImageEvidence]::CountColors($bitmap, $colors)
                } finally { $bitmap.Dispose() }
            } finally { $stream.Dispose() }
            $good = $true
            for ($i = 0; $i -lt $colors.Count; $i++) {
                # At least 20 actual pixels of each distinct fixture color, or none of a previous image.
                if (($i -lt $Present.Count -and $counts[$i] -lt 20) -or
                    ($i -ge $Present.Count -and $counts[$i] -ne 0)) { $good = $false }
            }
            if (!$good) { Start-Sleep -Milliseconds 300 }
        } until ($good -or [DateTime]::UtcNow -ge $deadline)
        Write-Host "WebView pixels ($Stage, $size): $((0..($colors.Count-1) | ForEach-Object { '{0:X6}={1}' -f $colors[$_], $counts[$_] }) -join ', ')"
        if (!$good) { throw "Rendered image colors did not match $Stage." }
        # Contains only the isolated test app and synthetic documents.
        $evidence = Join-Path $env:RUNNER_TEMP "asciiblazor-image-evidence"
        $null = [IO.Directory]::CreateDirectory($evidence)
        [IO.File]::WriteAllBytes((Join-Path $evidence "$Stage.png"), [Convert]::FromBase64String($shot.data))
    } finally {
        $socket.Dispose()
        $timeout.Dispose()
    }
}
