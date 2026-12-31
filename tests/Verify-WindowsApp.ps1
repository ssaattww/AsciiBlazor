param([Parameter(Mandatory)][string]$ExePath, [switch]$CheckGitHubCredential, [string]$ExportEvidencePath, [switch]$PluginUnavailable, [switch]$PointerPreflight)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
if (-not ('AppSmokeInput' -as [type])) {
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class AppSmokeInput
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, bool repaint);
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out RECT rect);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr window, ref POINT point);
    [StructLayout(LayoutKind.Sequential)]
    public struct GUITHREADINFO {
        public uint cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    public static IntPtr ForegroundFocus() {
        var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
        return GetGUIThreadInfo(0, ref info) ? info.hwndFocus : IntPtr.Zero;
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] public static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr dialog, int controlId);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT point);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
    public static void ScrollMouseWheelDown() { mouse_event(0x0800, 0, 0, unchecked((uint)-120), UIntPtr.Zero); }
}
'@
}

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

function Get-AppRoots {
    $process.Refresh()
    if ($process.HasExited) { throw "Application exited: $($process.ExitCode)" }
    if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
        [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    }
    # The WebView2 accessibility document can belong to another native HWND.
    # Only consider processes belonging to this isolated test application's WebView2.
    $children = @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" |
        Where-Object { $_.CommandLine -like "*$userData*" })
    foreach ($child in $children) {
        $p = Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue
        if ($p -and $p.MainWindowHandle -ne [IntPtr]::Zero) {
            try { [System.Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle) }
            catch { Write-Verbose $_.Exception.Message }
        }
        $byPid = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, [int]$child.ProcessId)
        $roots = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children, $byPid)
        foreach ($root in $roots) { $root }
    }
}

function Find-VisibleName {
    param([string]$Name)
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::IsOffscreenProperty, $false))
    foreach ($root in @(Get-AppRoots)) {
        try {
            $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $condition)
            if ($found) { return $found }
        }
        catch { Write-Verbose $_.Exception.Message }
    }
}

function Click-VisibleButton {
    param([System.Windows.Automation.AutomationElement]$Button, [switch]$Pointer)
    $pattern = $null
    if (-not $Pointer -and $Button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        Write-Host "Invoking owned UIA button: $($Button.Current.Name)."
        $pattern.Invoke()
        return
    }
    # Read the actual bounds after the native foreground transition, before any input.
    $process.Refresh()
    $handle = $process.MainWindowHandle
    $null = Wait-Until -Description 'Test app in foreground before clicking' -Condition {
        if ($handle -eq [IntPtr]::Zero -or $process.MainWindowHandle -ne $handle) { throw 'Unexpected app window before clicking.' }
        if ([AppSmokeInput]::GetForegroundWindow() -ne $handle) { $null = [AppSmokeInput]::SetForegroundWindow($handle) }
        [AppSmokeInput]::GetForegroundWindow() -eq $handle
    }
    if ($Button.Current.IsOffscreen -or !$Button.Current.IsEnabled) { throw 'Pointer target is no longer visible and enabled.' }
    $rect = $Button.Current.BoundingRectangle
    if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) { throw 'Button has no visible bounds.' }
    $point = [AppSmokeInput+POINT]::new()
    $point.X = [int]($rect.Left + $rect.Width / 2)
    $point.Y = [int]($rect.Top + $rect.Height / 2)
    [uint32]$owner = 0
    $null = [AppSmokeInput]::GetWindowThreadProcessId([AppSmokeInput]::WindowFromPoint($point), [ref]$owner)
    $ownedPids = @($process.Id) + @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" |
        Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
    if ($owner -notin $ownedPids) { throw "Button click point is not owned by test app: PID=$owner" }
    if ([AppSmokeInput]::GetForegroundWindow() -ne $handle -or $Button.Current.IsOffscreen -or
        !$Button.Current.IsEnabled -or $Button.Current.BoundingRectangle -ne $rect) { throw 'Pointer target changed before clicking.' }
    if (-not [AppSmokeInput]::SetCursorPos($point.X, $point.Y)) { throw 'Cannot move mouse to the actual button.' }
    [AppSmokeInput]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
    [AppSmokeInput]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
    Write-Host "Clicked owned native button at $($point.X),$($point.Y)."
}

function Open-MenuCommand([string]$Menu, [string]$Command) {
    $menuButton = Wait-Until -Description "Menu: $Menu" -Condition { Find-VisibleName $Menu }
    Click-VisibleButton $menuButton
    $item = Wait-Until -Description "Menu item: $Command" -Condition {
        $candidate = Find-VisibleName $Command
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    # Activation hides the transient menu item and may open a native picker.
    # Deliver one physical click; never re-invoke an item whose UIA provider disappeared.
    Click-VisibleButton $item -Pointer
}

$path = (Resolve-Path -LiteralPath $ExePath).Path
$userData = Join-Path ([IO.Path]::GetTempPath()) ("AsciiBlazor-WebView2-" + [Guid]::NewGuid().ToString('N'))
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $path
$start.WorkingDirectory = Split-Path -Parent $path
$start.UseShellExecute = $false
$start.EnvironmentVariables['WEBVIEW2_USER_DATA_FOLDER'] = $userData
$start.EnvironmentVariables['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS'] = '--force-renderer-accessibility'
$observerOwned = $false
if (!$PluginUnavailable) {
    $reserve = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try { $reserve.Start(); $observerPort = $reserve.LocalEndpoint.Port } finally { $reserve.Stop() }
    $start.EnvironmentVariables['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS'] += " --remote-debugging-address=127.0.0.1 --remote-debugging-port=$observerPort"
}
Write-Host 'Launching the extracted application with an isolated WebView profile.'
$process = [Diagnostics.Process]::Start($start)
Write-Host "Application process started: PID=$($process.Id)."
$checkingCredentials = $false
try {
    if ($CheckGitHubCredential) {
        if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
            throw 'Credential checks require an ephemeral GitHub-hosted runner.'
        }
        # An ephemeral runner owns this profile; no existing user credential may be replaced.
        $checkingCredentials = $true
        . (Join-Path $PSScriptRoot "Verify-GitHubCredential.ps1")
        $checkingCredentials = $false
    }
    $window = Wait-Until -Description 'AsciiBlazor native window' -Condition {
        $process.Refresh()
        if ($process.HasExited) { throw "Application exited: $($process.ExitCode)" }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    }
    function Test-ObserverOwner($address,$browser,$profile) {
        [Net.IPAddress]::IsLoopback([Net.IPAddress]::Parse($address)) -and
            $browser.Name -eq 'msedgewebview2.exe' -and $browser.CommandLine -like "*$(Split-Path -Leaf $profile)*"
    }
    if ($observerPort) {
        if ($PointerPreflight) {
            # A live foreign listener must fail the same owner check before any connection.
            $foreign = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
            try {
                $foreign.Start()
                $other = Get-NetTCPConnection -State Listen -LocalPort $foreign.LocalEndpoint.Port
                $peer = Get-CimInstance Win32_Process -Filter "ProcessId = $($other.OwningProcess)"
                if (Test-ObserverOwner $other.LocalAddress $peer $userData) { throw 'Foreign listener was accepted.' }
                Write-Host 'PASS: rejected an occupied loopback port owned by a different process.'
            } finally { $foreign.Stop() }
        }
        $null = Wait-Until -Description 'Loopback debug listener belongs to this app and test profile' -Condition {
            $listeners = @(Get-NetTCPConnection -LocalPort $observerPort -State Listen -ErrorAction SilentlyContinue)
            if (!$listeners) { return $false }
            foreach ($l in $listeners) {
                $browser = Get-CimInstance Win32_Process -Filter "ProcessId = $($l.OwningProcess)"
                if (!(Test-ObserverOwner $l.LocalAddress $browser $userData)) {
                    throw "Endpoint is not owned by this isolated WebView: PID=$($l.OwningProcess)."
                }
                $explicit = $browser.CommandLine.Contains("--remote-debugging-port=$observerPort")
                Write-Host "Verified test-only WebView listener $($l.LocalAddress):$observerPort PID=$($l.OwningProcess), profile=$userData, explicit port argument=$explicit."
            }
            return $true
        }
        $observerOwned = $true
    }
    if ($window.Current.Name -ne 'AsciiBlazor') { throw "Unexpected window title: $($window.Current.Name)" }
    Write-Host 'PASS: native AsciiBlazor window opened.'
    foreach ($label in @('ファイル', '表示', '挿入', '設定', 'ヘルプ')) {
        $null = Wait-Until -Description "Visible menu: $label" -Condition { Find-VisibleName $label }
    }
    if ($PointerPreflight) {
        & node "$PSScriptRoot/Observe-ListPointer.mjs" $observerPort --preflight
        if ($LASTEXITCODE -ne 0) { throw 'Pointer preflight could not identify the real application page.' }
        return
    }
    if (Find-VisibleName 'GitHub 認証設定') { throw 'GitHub settings must be inside the menu.' }
    if (Find-VisibleName '文書を開く') { throw 'File command must be inside the menu.' }
    Write-Host 'PASS: five menu headings are visible, commands are contained in the menus.'
    if (Find-VisibleName 'アプリケーション情報') { throw 'About content was initially visible.' }
    Open-MenuCommand 'ヘルプ' 'AsciiBlazor について'
    $null = Wait-Until -Description 'About information visible' -Condition { Find-VisibleName 'アプリケーション情報' }
    Write-Host 'PASS: Clicking About displayed application information.'
    Open-MenuCommand 'ヘルプ' 'AsciiBlazor について'
    $null = Wait-Until -Description 'About information hidden' -Condition { -not (Find-VisibleName 'アプリケーション情報') }
    Write-Host 'PASS: Clicking About again hid application information.'

    if (Find-VisibleName "サンプルを表示") { throw "Development-only sample button is still visible." }
    & (Join-Path $PSScriptRoot "Verify-FilePicker.ps1") -AppHandle ([IntPtr]$window.Current.NativeWindowHandle) -ExportEvidencePath $ExportEvidencePath -PluginUnavailable:$PluginUnavailable
}
catch {
    if ($checkingCredentials) { throw 'GitHub credential UI check failed. UI dump suppressed.' }
    Write-Host "UI verification failed: $($_.Exception.Message)"
    $ownedRoots = @()
    try { $ownedRoots = @(Get-AppRoots) }
    catch { Write-Host "Could not inspect owned UI: $($_.Exception.Message)" }
    foreach ($root in $ownedRoots) {
        try {
            Write-Host "Owned UI root: PID=$($root.Current.ProcessId) Name=$($root.Current.Name) Class=$($root.Current.ClassName)"
            $elements = $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($element in ($elements | Select-Object -First 100)) {
                Write-Host "$($element.Current.ControlType.ProgrammaticName) | $($element.Current.Name) | $($element.Current.ClassName) | id=$($element.Current.AutomationId) hwnd=$($element.Current.NativeWindowHandle) | offscreen=$($element.Current.IsOffscreen)"
            }
        }
        catch { Write-Host "UI diagnostics: $($_.Exception.Message)" }
    }
    throw
}
finally {
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { $process.Kill(); $process.WaitForExit() }
    }
    if ($observerOwned) {
        $null = Wait-Until -Description 'Test-only WebView listener has closed' -Condition {
            @(Get-NetTCPConnection -LocalPort $observerPort -State Listen -ErrorAction SilentlyContinue).Count -eq 0
        }
        Write-Host 'PASS: isolated WebView endpoint closed after exiting the test app.'
    }
    if ([IO.Directory]::Exists($userData)) {
        $null = Wait-Until -Description 'Isolated test profile cleanup' -Condition {
            try { [IO.Directory]::Delete($userData,$true); return $true }
            catch [IO.IOException] { return $false }
            catch [UnauthorizedAccessException] { return $false }
        }
    }
}
