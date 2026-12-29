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

function Find-Name {
    param([System.Windows.Automation.AutomationElement]$Window, [string]$Name)
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name
    )
    $Window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

$path = (Resolve-Path -LiteralPath $ExePath).Path
# Request the WebView2 accessibility provider in the test process only.
$priorArguments = $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
try {
    $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = "$priorArguments --force-renderer-accessibility".Trim()
    $process = Start-Process -FilePath $path -WorkingDirectory (Split-Path -Parent $path) -PassThru
}
finally {
    $env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = $priorArguments
}
try {
    $window = Wait-Until -Description 'AsciiBlazor native window' -Condition {
        $process.Refresh()
        if ($process.HasExited) { throw "Application exited: $($process.ExitCode)" }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    }
    if ($window.Current.Name -ne 'AsciiBlazor') {
        throw "Unexpected window title: $($window.Current.Name)"
    }
    $button = Wait-Until -Description 'Blazor about button' -Condition {
        Find-Name $window 'AsciiBlazor について'
    }
    Write-Host 'PASS: Windows app started and Blazor control displayed.'
    if (Find-Name $window 'アプリケーション情報') {
        throw 'About content was initially present.'
    }
    $invoke = $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $invoke.Invoke()
    $null = Wait-Until -Description 'About content displayed' -Condition {
        Find-Name $window 'アプリケーション情報'
    }
    Write-Host 'PASS: Clicking About displayed application information.'
    $button = Find-Name $window 'AsciiBlazor について'
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-Until -Description 'About content hidden' -Condition {
        if (-not (Find-Name $window 'アプリケーション情報')) { $true }
    }
    Write-Host 'PASS: Clicking About again hid application information.'
}
catch {
    Write-Host "UI verification failed: $($_.Exception.Message)"
    try {
        $process.Refresh()
        if (-not $process.HasExited -and $process.MainWindowHandle -ne [IntPtr]::Zero) {
            $root = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            $elements = $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, [System.Windows.Automation.Condition]::TrueCondition)
            Write-Host "UI Automation elements: $($elements.Count)"
            foreach ($element in ($elements | Select-Object -First 100)) {
                Write-Host "$($element.Current.ControlType.ProgrammaticName) | $($element.Current.Name) | $($element.Current.ClassName) | offscreen=$($element.Current.IsOffscreen)"
            }
        }
        Get-Process AsciiBlazor,msedgewebview2 -ErrorAction SilentlyContinue | Select-Object ProcessName,Id,SessionId,MainWindowTitle | Format-Table -AutoSize | Out-String | Write-Host
    }
    catch { Write-Host "UI diagnostics: $($_.Exception.Message)" }
    throw
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { $process.Kill(); $process.WaitForExit() }
    }
}
