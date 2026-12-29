# Dot-sourced only in an ephemeral GitHub-hosted runner, before opening any document.
function Open-CredentialPanel {
    Open-MenuCommand "設定" "引用元の設定"
    $control = Wait-Until -Description 'GitHub settings button' -Condition { Find-VisibleName 'GitHub 認証設定' }
    Click-VisibleButton $control
}

function Set-TestToken {
    param([string]$Fixture)
    $edit = Wait-Until -Description 'Owned password edit' -Condition {
        $match = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '新しいアクセストークン'),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Edit))
        foreach ($root in @(Get-AppRoots)) {
            $item = $root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $match)
            if ($item -and !$item.Current.IsOffscreen -and $item.Current.IsPassword) { return $item }
        }
    }
    $value = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
    $value.SetValue($Fixture)
    $save = Wait-Until -Description 'Save enabled' -Condition {
        $b = Find-VisibleName 'トークンを保存'; if ($b -and $b.Current.IsEnabled) { return $b }
    }
    if (Find-VisibleName $Fixture) { throw 'Credential was exposed in the settings screen.' }
    Click-VisibleButton $save
    $null = Wait-Until -Description 'Stored and input cleared' -Condition {
        $b = Find-VisibleName 'トークンを保存'
        $b -and !$b.Current.IsEnabled -and (Find-VisibleName '登録済み')
    }
    if (Find-VisibleName $Fixture) { throw 'Stored credential was exposed in the settings screen.' }
}

function Restart-TestApp {
    $null = $process.CloseMainWindow()
    if (!$process.WaitForExit(10000)) { throw 'Test app did not close cleanly.' }
    return [Diagnostics.Process]::Start($start)
}

Open-CredentialPanel
$null = Wait-Until -Description 'Fresh runner credential state' -Condition { Find-VisibleName '未登録' }
$first = 'fixture_' + [guid]::NewGuid().ToString('N')
$second = 'fixture_' + [guid]::NewGuid().ToString('N')
Set-TestToken $first
Set-TestToken $second
$process = Restart-TestApp
Open-CredentialPanel
$null = Wait-Until -Description 'Credential persisted across restart' -Condition { Find-VisibleName '登録済み' }
if ((Find-VisibleName $first) -or (Find-VisibleName $second)) { throw 'Stored value appeared after restart.' }
$save = Find-VisibleName 'トークンを保存'
if (!$save -or $save.Current.IsEnabled) { throw 'Stored value must not refill the password input.' }
Click-VisibleButton (Find-VisibleName 'トークンを削除')
$null = Wait-Until -Description 'Credential removed' -Condition { Find-VisibleName '未登録' }
$process = Restart-TestApp
Open-CredentialPanel
$null = Wait-Until -Description 'Deletion persisted across restart' -Condition { Find-VisibleName '未登録' }
# Start the remaining viewer acceptance steps with the original initial page layout.
$process = Restart-TestApp
Write-Host 'PASS: Dummy credential registered, replaced, persisted across restart, masked, removed and absent after restart.'
