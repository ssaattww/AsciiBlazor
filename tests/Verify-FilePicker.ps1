# Called from Verify-WindowsApp.ps1 after the app has opened in its isolated profile.
param([IntPtr]$AppHandle)

function Get-OwnedOpenDialog {
    # A native picker was visible beneath the app root in CI even when it wasn't foreground.
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($AppHandle)
    $class = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
    foreach ($dialog in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $class)) {
        $handle = [IntPtr]$dialog.Current.NativeWindowHandle
        [uint32]$pidOfDialog = 0
        $null = [AppSmokeInput]::GetWindowThreadProcessId($handle, [ref]$pidOfDialog)
        if ($handle -eq [IntPtr]::Zero -or $pidOfDialog -ne $process.Id -or
            $dialog.Current.IsOffscreen -or -not [AppSmokeInput]::IsWindowVisible($handle)) { continue }
        $owner = [AppSmokeInput]::GetWindow($handle, 4)
        $rootOwner = [AppSmokeInput]::GetAncestor($handle, 3)
        if ($owner -ne $AppHandle -and $rootOwner -ne $AppHandle -and
            -not [AppSmokeInput]::IsChild($AppHandle, $handle)) { continue }
        if ([AppSmokeInput]::GetDlgItem($handle, 1) -eq [IntPtr]::Zero -or
            [AppSmokeInput]::GetDlgItem($handle, 2) -eq [IntPtr]::Zero) { continue }
        Write-Host "Owned picker found: HWND=$handle PID=$pidOfDialog owner=$owner rootOwner=$rootOwner foreground=$([AppSmokeInput]::GetForegroundWindow())"
        return $dialog
    }
}

function Find-DialogControl($Root, $Property, $Value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Assert-OwnedNativeControl([IntPtr]$Dialog, [IntPtr]$Control, [string]$ExpectedClass) {
    [uint32]$controlPid = 0
    $null = [AppSmokeInput]::GetWindowThreadProcessId($Control, [ref]$controlPid)
    if ($Control -eq [IntPtr]::Zero -or $controlPid -ne $process.Id -or
        -not [AppSmokeInput]::IsChild($Dialog, $Control) -or
        -not [AppSmokeInput]::IsWindowVisible($Control)) { throw 'Native control is not a visible child of the owned picker.' }
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($Control)
    if ($element.Current.ClassName -ne $ExpectedClass) { throw "Unexpected native control class: $($element.Current.ClassName)" }
    return $element
}

function Use-FilePicker([string]$Fixture) {
    $button = Wait-Until -Description 'Enabled Open document button' -Condition {
        $candidate = Find-VisibleName '文書を開く'
        if ($candidate -and $candidate.Current.IsEnabled) { $candidate }
    }
    Click-VisibleButton $button
    $dialog = Wait-Until -Description 'Native picker owned by test app' -Condition { Get-OwnedOpenDialog }
    $handle = [IntPtr]$dialog.Current.NativeWindowHandle
    $class = [System.Windows.Automation.AutomationElement]::ClassNameProperty
    if ($Fixture) {
        # Only the filename ComboBoxEx32 edit observed in CI, never the Search edit.
        $field = Wait-Until -Description 'Native picker filename entry' -Condition {
            $container = Find-DialogControl $dialog $class 'ComboBoxEx32'
            if ($container) { Find-DialogControl $container $class 'Edit' }
        }
        $fieldHandle = [IntPtr]$field.Current.NativeWindowHandle
        $field = Assert-OwnedNativeControl $handle $fieldHandle 'Edit'
        $pattern = $null
        if ($field.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) {
            $pattern.SetValue($Fixture)
        } else {
            # The built-in native edit can be exposed as Pane with no ValuePattern.
            [UIntPtr]$result = [UIntPtr]::Zero
            if ([AppSmokeInput]::SendMessageTimeout($fieldHandle, 0x000C, [UIntPtr]::Zero, $Fixture, 2, 3000, [ref]$result) -eq [IntPtr]::Zero -or
                $result -eq [UIntPtr]::Zero) { throw 'Native filename edit failed.' }
        }
        Write-Host "Entered dedicated fixture: $([IO.Path]::GetFileName($Fixture))"
        $actionId = 1 # IDOK
    } else { $actionId = 2 } # IDCANCEL
    $actionHandle = [AppSmokeInput]::GetDlgItem($handle, $actionId)
    $action = Assert-OwnedNativeControl $handle $actionHandle 'Button'
    $pattern = $null
    if ($action.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) {
        $pattern.Invoke()
    } else {
        [UIntPtr]$result = [UIntPtr]::Zero
        # Native Button activation; only the actual, validated IDOK/IDCANCEL child.
        if ([AppSmokeInput]::SendMessageTimeout($actionHandle, 0x00F5, [UIntPtr]::Zero, $null, 2, 3000, [ref]$result) -eq [IntPtr]::Zero) {
            throw "Native picker button activation failed: $actionId"
        }
    }
    Write-Host "Activated owned native picker button: $actionId"
}

$fixtures = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString())))
try {
    $first = Join-Path $fixtures.FullName 'first.adoc'
    $second = Join-Path $fixtures.FullName 'second.adoc'
    $invalid = Join-Path $fixtures.FullName 'invalid.adoc'
    [IO.File]::WriteAllText($first, "= 最初の文書`n`n== 一件目の見出し`n`n一件目の段落。`n`n++++`n<form><input type='hidden' value='除外対象'></form>`n++++")
    [IO.File]::WriteAllText($second, "= 次の文書`n`n二件目の段落。")
    [IO.File]::WriteAllBytes($invalid, [byte[]]@(0xc3, 0x28))

    Use-FilePicker $first
    foreach ($expected in @('first.adoc', '最初の文書', '一件目の見出し')) {
        $null = Wait-Until -Description "First selected document: $expected" -Condition { Find-VisibleName $expected }
    }
    if (Find-VisibleName "除外対象") { throw "Untrusted control appeared in the app." }
    Use-FilePicker $second
    foreach ($expected in @('second.adoc', '次の文書')) {
        $null = Wait-Until -Description "Replacement: $expected" -Condition { Find-VisibleName $expected }
    }
    if (Find-VisibleName '最初の文書') { throw 'First document still visible after switching.' }
    Use-FilePicker ''
    $null = Wait-Until -Description 'Cancellation reported' -Condition { Find-VisibleName '文書の選択を取り消しました。' }
    if (!(Find-VisibleName '次の文書')) { throw 'Cancel lost previous preview.' }
    Use-FilePicker $invalid
    $null = Wait-Until -Description 'Invalid UTF-8 reported' -Condition { Find-VisibleName '文書を UTF-8 で読み取れませんでした。' }
    if (!(Find-VisibleName '次の文書') -or !(Find-VisibleName 'second.adoc')) { throw 'Read error lost previous preview.' }
    Write-Host 'PASS: native picker opened two actual files, switched documents, and preserved preview on cancel and invalid input.'
}
finally {
    [IO.Directory]::Delete($fixtures.FullName, $true)
}
