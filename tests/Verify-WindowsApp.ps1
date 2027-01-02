param([Parameter(Mandatory)][string]$ExePath, [switch]$CheckGitHubCredential, [string]$ExportEvidencePath, [switch]$PluginUnavailable, [string[]]$StartupArguments, [string[]]$StartupExpected, [switch]$StartupEdit, [string]$StartupWorkingDirectory, [switch]$StartupFailure, [ValidateSet("missing","save","new","tail","pending-tail","reopen-new","reopen-saved","disabled","uninstalled")][string]$DrawioMode, [string]$DrawioEvidence, [ValidateSet("Structural","MixedTag")][string]$HistoryDiagnosticsCase, [ValidateSet('Disable','Reinstall','Active')][string]$PluginManagerCase, [string]$PluginArchive, [string]$ManagerEvidence, [string]$TrialEvidence)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Windows.Forms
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
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT point);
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

function Get-OwnedWebViewProcesses {
    $all = @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'")
    if (!$TrialEvidence) {
        $all | Where-Object { $_.CommandLine -like "*$userData*" }
        return
    }
    # A normal launch has no test profile marker; follow only WebView2 descendants.
    $ids = @($process.Id)
    do {
        $children = @($all | Where-Object { $_.ParentProcessId -in $ids -and $_.ProcessId -notin $ids })
        $ids += @($children | ForEach-Object { $_.ProcessId })
        $children
    } while ($children.Count)
}

function Get-AppRoots {
    $process.Refresh()
    if ($process.HasExited) { throw "Application exited: $($process.ExitCode)" }
    if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
        [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    }
    # The WebView2 accessibility document can belong to another native HWND.
    # Only consider processes belonging to this isolated test application's WebView2.
    $children = @(Get-OwnedWebViewProcesses)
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
    param([string]$Name, [System.Windows.Automation.ControlType]$Type)
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::IsOffscreenProperty, $false))
    if ($Type) {
        $condition = [System.Windows.Automation.AndCondition]::new($condition,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $Type))
    }
    foreach ($root in @(Get-AppRoots)) {
        try {
            $found = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $condition)
            if ($found) { return $found }
        }
        catch { Write-Verbose $_.Exception.Message }
    }
}

function Find-RevealedName([string]$Name, [System.Windows.Automation.ControlType]$Type = [System.Windows.Automation.ControlType]::Text, [bool]$PreviewOnly = $false) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, $Type))
    $roots = if ($PreviewOnly) { @(Get-PreviewRoots) } else { @(Get-AppRoots) }
    foreach ($root in $roots) {
        foreach ($item in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, $condition)) {
            if (!$item.Current.IsEnabled) { continue }
            if (!$item.Current.IsOffscreen) { return $item }
            $scroll = $null
            if ($item.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scroll)) {
                $scroll.ScrollIntoView()
            } elseif ($item.Current.IsKeyboardFocusable) {
                $item.SetFocus()
            } else {
                # Chromium text nodes can expose only their owning document's text range.
                $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
                for ($p = $walker.GetParent($item); $p; $p = $walker.GetParent($p)) {
                    if ($p.Current.ProcessId -ne $item.Current.ProcessId) { break }
                    $pattern = $null
                    if ($p.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref]$pattern)) {
                        $range = $pattern.DocumentRange.FindText($Name, $false, $false)
                        if ($range) { $range.ScrollIntoView($true); break }
                    }
                }
            }
            # Reacquire after the UI change before acting on the element.
            foreach ($current in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, $condition)) {
                if ($current.Current.IsEnabled -and !$current.Current.IsOffscreen) { return $current }
            }
        }
    }
}

function Click-VisibleButton {
    param([System.Windows.Automation.AutomationElement]$Button, [switch]$Pointer, [switch]$DoubleClick, [switch]$RightClick)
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
    $ownedPids = @($process.Id) + @(Get-OwnedWebViewProcesses | ForEach-Object { $_.ProcessId })
    if ($owner -notin $ownedPids) { throw "Button click point is not owned by test app: PID=$owner" }
    if ([AppSmokeInput]::GetForegroundWindow() -ne $handle -or $Button.Current.IsOffscreen -or
        !$Button.Current.IsEnabled -or $Button.Current.BoundingRectangle -ne $rect) { throw 'Pointer target changed before clicking.' }
    if (-not [AppSmokeInput]::SetCursorPos($point.X, $point.Y)) { throw 'Cannot move mouse to the actual button.' }
    $down=if ($RightClick) {8} else {2}; $up=if ($RightClick) {16} else {4}
    $count=if ($DoubleClick) {2} else {1}
    for ($i=0;$i -lt $count;$i++) {
        if ([AppSmokeInput]::GetForegroundWindow() -ne $handle) { throw "Foreground changed before pointer action." }
        [AppSmokeInput]::mouse_event($down,0,0,0,[UIntPtr]::Zero)
        [AppSmokeInput]::mouse_event($up,0,0,0,[UIntPtr]::Zero)
    }
    Write-Host "Clicked owned native button at $($point.X),$($point.Y)."
}

function Send-OwnedMenuKey([string]$Key, [IntPtr]$ExpectedFocus = [IntPtr]::Zero) {
    $focus = [AppSmokeInput]::ForegroundFocus()
    $firstForeground = [AppSmokeInput]::GetForegroundWindow()
    if ($focus -eq [IntPtr]::Zero -or $firstForeground -ne $AppHandle -or
        ($ExpectedFocus -ne [IntPtr]::Zero -and $focus -ne $ExpectedFocus)) {
        throw "No keyboard focus inside the foreground test app (key=$Key app=$AppHandle fg=$firstForeground focus=$focus expected=$ExpectedFocus)."
    }
    [uint32]$owner = 0
    $null = [AppSmokeInput]::GetWindowThreadProcessId($focus, [ref]$owner)
    $owned = @($process.Id) + @(Get-OwnedWebViewProcesses | ForEach-Object { $_.ProcessId })
    $isChild = [AppSmokeInput]::IsChild($AppHandle, $focus)
    $lastForeground = [AppSmokeInput]::GetForegroundWindow()
    $lastFocus = [AppSmokeInput]::ForegroundFocus()
    if ($owner -notin $owned -or ($focus -ne $AppHandle -and -not $isChild) -or
        $lastForeground -ne $AppHandle -or $lastFocus -ne $focus) {
        throw "Keyboard target is outside the owned test window (key=$Key app=$AppHandle fg=$firstForeground->$lastForeground focus=$focus->$lastFocus pid=$owner owned=$($owner -in $owned) isChild=$isChild)."
    }
    [System.Windows.Forms.SendKeys]::SendWait($Key)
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
$start.WorkingDirectory = if ($StartupWorkingDirectory) { $StartupWorkingDirectory } else { Split-Path -Parent $path }
$start.UseShellExecute = $false
if ($StartupArguments) {
    # Every test argument is a file path without embedded quotation marks.
    $start.Arguments = ($StartupArguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
}
if ($TrialEvidence) {
    if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or !$StartupExpected) {
        throw 'Trial ZIP checks require the startup fixture on a fresh hosted runner.'
    }
    foreach ($name in @('WEBVIEW2_USER_DATA_FOLDER','WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS')) {
        if ($start.EnvironmentVariables.ContainsKey($name)) { throw "Normal launch requires $name to be unset." }
    }
} else {
    $start.EnvironmentVariables['WEBVIEW2_USER_DATA_FOLDER'] = $userData
    $start.EnvironmentVariables['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS'] = '--force-renderer-accessibility'
}
$historyTracePath=$null
if ($ExportEvidencePath -and $env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted') {
    $evidenceDir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
    $null=[IO.Directory]::CreateDirectory($evidenceDir)
    $historyTracePath=Join-Path $evidenceDir 'history-focus.jsonl'
    $start.EnvironmentVariables['ASCIIBLAZOR_HISTORY_TRACE']=$historyTracePath
    $start.EnvironmentVariables['ASCIIBLAZOR_IMAGE_INPUT_TRACE']=Join-Path $evidenceDir 'image-input.jsonl'
}
Write-Host "Launching $path (normal trial launch: $([bool]$TrialEvidence))."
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
    if ($window.Current.Name -ne 'AsciiBlazor') { throw "Unexpected window title: $($window.Current.Name)" }
    $AppHandle = [IntPtr]$window.Current.NativeWindowHandle
    Write-Host 'PASS: native AsciiBlazor window opened.'
    foreach ($label in @('ファイル', '表示', '挿入', '設定', 'ヘルプ')) {
        $null = Wait-Until -Description "Visible menu: $label" -Condition { Find-VisibleName $label }
    }
    if (Find-VisibleName 'GitHub 認証設定') { throw 'GitHub settings must be inside the menu.' }
    if (Find-VisibleName '文書を開く') { throw 'File command must be inside the menu.' }
    Write-Host 'PASS: five menu headings are visible, commands are contained in the menus.'
    if ($PluginManagerCase) {
        & (Join-Path $PSScriptRoot 'Verify-FilePicker.ps1') -AppHandle $AppHandle -PluginManagerCase $PluginManagerCase -PluginArchive $PluginArchive -ManagerEvidence $ManagerEvidence
        return
    }
    if ($HistoryDiagnosticsCase) {
        & (Join-Path $PSScriptRoot 'Verify-FilePicker.ps1') -AppHandle $AppHandle -ExportEvidencePath $ExportEvidencePath -HistoryDiagnosticsCase $HistoryDiagnosticsCase
        return
    }
    if ($DrawioMode) {
        . (Join-Path $PSScriptRoot "DrawioNativeSteps.ps1")
        Write-Host "PASS: native draw.io workflow ($DrawioMode)."
        return
    }
    if ($StartupExpected) {
        foreach ($expected in $StartupExpected) {
            $null = Wait-Until -Description "Startup: $expected" -Condition { Find-VisibleName $expected }
        }
        if ($StartupFailure -and (Find-VisibleName 'Startup title')) { throw 'Rejected startup arguments unexpectedly opened a document.' }
        if (Find-VisibleName '// OUTSIDE-RANGE') { throw 'Startup quotation included text outside the requested range.' }
        if ($TrialEvidence) {
            & (Join-Path $PSScriptRoot 'Save-TrialEvidence.ps1') -Path $TrialEvidence
        }
        if ($StartupEdit) {
            $paragraph=Wait-Until -Description 'Startup document rendered text' -Condition { Find-VisibleName 'Startup body' }
            Click-VisibleButton $paragraph -Pointer
            function Read-StartupParagraph {
                try {
                    $group=Find-VisibleName '段落 3 行目'
                    if (!$group) { return }
                    $condition=[System.Windows.Automation.AndCondition]::new(
                        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'要素の AsciiDoc 構文'),
                        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,[System.Windows.Automation.ControlType]::Edit))
                    $field=$group.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$condition)
                    if ($field -and !$field.Current.IsOffscreen) {
                        return $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
                    }
                }
                catch {
                    # Only reads can be retried: a replaced WebView provider has no writable lifetime.
                    if ($_.Exception.GetBaseException() -isnot [System.Windows.Automation.ElementNotAvailableException]) { throw }
                }
            }
            $null=Wait-Until -Description 'Startup paragraph displays its original editable text' -Condition {
                (Read-StartupParagraph) -ceq 'Startup body'
            }
            Send-OwnedMenuKey '^a'
            Send-OwnedMenuKey 'Saved body'
            $null=Wait-Until -Description 'Startup paragraph shows typed text before saving' -Condition {
                (Read-StartupParagraph) -ceq 'Saved body'
            }
            Open-MenuCommand 'ファイル' '文書を保存'
            $null=Wait-Until -Description 'Startup document saved' -Condition { Find-VisibleName '文書を保存しました。' }
        }
        Write-Host 'PASS: startup arguments and actual document display.'
        return
    }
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
    if ($historyTracePath) {
        $imageTrace=Join-Path ([IO.Path]::GetDirectoryName($historyTracePath)) 'image-input.jsonl'
        if (Test-Path -LiteralPath $imageTrace) { Get-Content -LiteralPath $imageTrace | ForEach-Object { Write-Host "Image input trace: $_" } }
        if (Test-Path -LiteralPath $historyTracePath) {
            Write-Host 'History focus diagnostic (last 100 stages):'
            Get-Content -LiteralPath $historyTracePath -Tail 100 | ForEach-Object { Write-Host $_ }
        } else { Write-Host 'History focus diagnostic file was not created.' }
    }
    $process.Refresh()
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(10000)) { $process.Kill(); $process.WaitForExit() }
    }
}
