Add-Type -AssemblyName System.Drawing
# Executed only in the isolated, extracted Windows CI test app.
$id='AsciiBlazor.GitHub'
$null=[AppSmokeInput]::ShowWindow($AppHandle,3)
Open-MenuCommand '設定' 'プラグイン管理'
function Press-ManagerButton([string]$Name) { Click-VisibleButton (Wait-PickerButton $Name) -Pointer }
function Expect-ManagerText([string]$Text) {
    $null=Wait-Until -Description $Text -Condition { $x=Find-VisibleName $Text; if($x){$x}else{Find-RevealedName $Text} }
}
function Capture-Manager([string]$Stage) {
    $null=[IO.Directory]::CreateDirectory($ManagerEvidence)
    $element=[System.Windows.Automation.AutomationElement]::FromHandle($AppHandle)
    if ($element.Current.ProcessId -ne $process.Id) { throw 'Unexpected window ownership.' }
    [AppSmokeInput+RECT]$r=[AppSmokeInput+RECT]::new()
    [AppSmokeInput+POINT]$p=[AppSmokeInput+POINT]::new()
    if (![AppSmokeInput]::GetClientRect($AppHandle,[ref]$r) -or ![AppSmokeInput]::ClientToScreen($AppHandle,[ref]$p)) { throw 'Cannot locate app client.' }
    $bmp=New-Object Drawing.Bitmap ($r.Right-$r.Left),($r.Bottom-$r.Top)
    try {
        $gfx=[Drawing.Graphics]::FromImage($bmp)
        try { $gfx.CopyFromScreen($p.X,$p.Y,0,0,$bmp.Size) } finally { $gfx.Dispose() }
        $bmp.Save((Join-Path $ManagerEvidence "plugin-manager-$Stage.png"),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $bmp.Dispose() }
}
switch ($PluginManagerCase) {
    'Disable' {
        Press-ManagerButton "$id を無効にする"
        Expect-ManagerText '再起動後に無効'
        Capture-Manager 'pending-disable'
    }
    'Reinstall' {
        Press-ManagerButton "$id を削除"
        Press-ManagerButton '削除を確定'
        Expect-ManagerText "$id を削除しました。"
        Press-ManagerButton 'プラグインを追加'
        Use-FilePicker '' -AlreadyRequested
        Expect-ManagerText '追加を取り消しました。'
        Press-ManagerButton 'プラグインを追加'
        Use-FilePicker $PluginArchive -AlreadyRequested
        Expect-ManagerText "$id を追加しました。次回起動時の設定を確認してください。"
        Press-ManagerButton "$id を有効にする"
        Expect-ManagerText '設定を保存しました。アプリを再起動すると反映されます。'
        Capture-Manager 'pending-enable'
    }
    'Active' {
        $null=Wait-PickerButton "$id を無効にする"
        $group=Wait-Until -Description "$id loaded" -Condition {
            foreach($root in @(Get-AppRoots)) {
                $name=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$id)
                foreach($entry in $root.FindAll([Windows.Automation.TreeScope]::Subtree,$name)) {
                    $loaded=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,'読み込み済み')
                    if($entry.FindFirst([Windows.Automation.TreeScope]::Descendants,$loaded)){ return $entry }
                }
            }
        }
        Capture-Manager 'active'
        Open-MenuCommand '設定' '引用元の設定'
        Expect-ManagerText 'GitHub 認証設定'
    }
}
Write-Host "PASS: native plugin manager $PluginManagerCase."
