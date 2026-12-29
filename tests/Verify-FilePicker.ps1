# Called from Verify-WindowsApp.ps1 after the app has opened in its isolated profile.
param([IntPtr]$AppHandle)

function Get-OwnedOpenDialog {
    $foreground = [AppSmokeInput]::GetForegroundWindow()
    if ($foreground -eq [IntPtr]::Zero -or $foreground -eq $AppHandle) { return }
    $owner = [AppSmokeInput]::GetWindow($foreground, 4) # GW_OWNER
    while ($owner -ne [IntPtr]::Zero -and $owner -ne $AppHandle) {
        $owner = [AppSmokeInput]::GetWindow($owner, 4)
    }
    if ($owner -ne $AppHandle) { return }
    [System.Windows.Automation.AutomationElement]::FromHandle($foreground)
}

function Find-DialogControl($Root, $Property, $Value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Use-FilePicker([string]$Fixture) {
    $button = Wait-Until -Description 'Open document button' -Condition { Find-VisibleName '文書を開く' }
    Click-VisibleButton $button
    $dialog = Wait-Until -Description 'Native picker owned by test app' -Condition { Get-OwnedOpenDialog }
    $id = [System.Windows.Automation.AutomationElement]::AutomationIdProperty
    $type = [System.Windows.Automation.AutomationElement]::ControlTypeProperty
    if ($Fixture) {
        # Only the edit control of the filename combo, never the Search edit.
        $field = Wait-Until -Description 'Native picker filename entry' -Condition {
            foreach ($identifier in @('FileNameControlHost', '1148')) {
                $container = Find-DialogControl $dialog $id $identifier
                if (!$container) { continue }
                if ($container.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit) { return $container }
                $edit = Find-DialogControl $container $type ([System.Windows.Automation.ControlType]::Edit)
                if ($edit) { return $edit }
            }
        }
        $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Fixture)
        $actionId = '1' # IDOK
    } else { $actionId = '2' } # IDCANCEL
    $action = Find-DialogControl $dialog $id $actionId
    if (!$action -or $action.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button) {
        throw "Owned file dialog button missing: $actionId"
    }
    $action.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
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
