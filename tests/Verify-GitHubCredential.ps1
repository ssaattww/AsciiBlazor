# Dot-sourced only in an ephemeral GitHub-hosted runner, before opening any document.
function Open-CredentialPanel {
    Open-MenuCommand "設定" "引用元の設定"
    $control = Wait-Until -Description 'GitHub settings button' -Condition { Find-VisibleName 'GitHub 認証設定' }
    Click-VisibleButton $control
}

function Set-TestToken {
    param([string]$Owner, [string]$Fixture)
    Write-Host 'Credential UI: enter owner.'
    $ownerField = Wait-Until -Description 'Owned Owner name edit' -Condition {
        $match = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, 'Owner'),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
        foreach ($root in @(Get-AppRoots)) {
            $item = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $match)
            if ($item -and !$item.Current.IsOffscreen) { return $item }
        }
    }
    $ownerValue = $ownerField.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $ownerValue.SetValue($Owner)
    $registered = $Owner.ToLowerInvariant() + ' を削除'
    Write-Host 'Credential UI: enter masked value.'
    $edit = Wait-Until -Description 'Owned password edit' -Condition {
        $match = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '新しいアクセストークン'),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
        foreach ($root in @(Get-AppRoots)) {
            $item = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $match)
            if ($item -and !$item.Current.IsOffscreen -and $item.Current.IsPassword -and $item.Current.IsEnabled) { return $item }
        }
    }
    $value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue($Fixture)
    Write-Host 'Credential UI: wait for save command.'
    $save = Wait-Until -Description 'Save enabled' -Condition {
        $b = Find-VisibleName 'トークンを保存'; if ($b -and $b.Current.IsEnabled) { return $b }
    }
    if (Find-VisibleName $Fixture) { throw 'Credential was exposed in the settings screen.' }
    Click-VisibleButton $save
    Write-Host 'Credential UI: wait for registered owner row.'
    $null = Wait-Until -Description 'Stored and input cleared' -Condition {
        $b = Find-VisibleName 'トークンを保存'
        $b -and !$b.Current.IsEnabled -and (Find-VisibleName $registered)
    }
    if (Find-VisibleName $Fixture) { throw 'Stored credential was exposed in the settings screen.' }
}

function Restart-TestApp {
    $null = $process.CloseMainWindow()
    if (!$process.WaitForExit(10000)) { throw 'Test app did not close cleanly.' }
    return [Diagnostics.Process]::Start($start)
}

Write-Host 'Credential UI: open settings on fresh fixture.'
Open-CredentialPanel
$null = Wait-Until -Description 'Fresh runner' -Condition { Find-VisibleName '未登録' }
$first = 'fixture_' + [guid]::NewGuid().ToString('N')
$second = 'fixture_' + [guid]::NewGuid().ToString('N')
$replacement = 'fixture_' + [guid]::NewGuid().ToString('N')
Set-TestToken 'Fixture-Alpha' $first
Set-TestToken 'Fixture-Beta' $second
Click-VisibleButton (Find-VisibleName 'fixture-alpha を変更')
Set-TestToken 'FIXTURE-ALPHA' $replacement
$process = Restart-TestApp
Open-CredentialPanel
$null = Wait-Until -Description 'Two distinct owners persisted across restart' -Condition {
    (Find-VisibleName 'fixture-alpha を削除') -and (Find-VisibleName 'fixture-beta を削除')
}
foreach ($fixture in @($first, $second, $replacement)) {
    if (Find-VisibleName $fixture) { throw 'Stored value appeared after restart.' }
}
$save = Find-VisibleName 'トークンを保存'
if (!$save -or $save.Current.IsEnabled) { throw 'Stored value must not refill the password input.' }
Click-VisibleButton (Find-VisibleName 'fixture-alpha を削除')
$null = Wait-Until -Description 'Only selected owner removed' -Condition {
    !(Find-VisibleName 'fixture-alpha を削除') -and (Find-VisibleName 'fixture-beta を削除')
}
$process = Restart-TestApp
Open-CredentialPanel
$null = Wait-Until -Description 'Deletion persisted, second owner retained' -Condition {
    !(Find-VisibleName 'fixture-alpha を削除') -and (Find-VisibleName 'fixture-beta を削除')
}
# Keep the unrelated dummy owner registered while Verify-FilePicker exercises real
# public pinned GitHub citations. The application must use anonymous access there.
$process = Restart-TestApp
Write-Host 'PASS: two dummy owners registered, replaced, masked, persisted; selective deletion survived restart.'
