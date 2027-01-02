# Run inside the existing startup smoke test using only the owned foreground window.
function Save-DrawioWindow([string]$name) {
    $handle=$process.MainWindowHandle
    if ($handle -eq [IntPtr]::Zero -or [AppSmokeInput]::GetForegroundWindow() -ne $handle) { return }
    $rect=[System.Windows.Automation.AutomationElement]::FromHandle($handle).Current.BoundingRectangle
    if ($rect.IsEmpty -or $rect.Width -lt 1 -or $rect.Height -lt 1) { return }
    $bitmap=[Drawing.Bitmap]::new([int]$rect.Width,[int]$rect.Height)
    $graphics=[Drawing.Graphics]::FromImage($bitmap)
    try {
        $graphics.CopyFromScreen([int]$rect.Left,[int]$rect.Top,0,0,$bitmap.Size)
        if ([AppSmokeInput]::GetForegroundWindow() -eq $handle) { $bitmap.Save((Join-Path $DrawioEvidence ($name+'.png')),[Drawing.Imaging.ImageFormat]::Png) }
    } finally { $graphics.Dispose();$bitmap.Dispose() }
}
function Open-ExistingFigure {
    $handle=Wait-Until -Description 'Draw.io edit button in document' -Condition { Find-VisibleName '図を編集' }
    Click-VisibleButton $handle -Pointer
}
function Wait-DrawioLabelFocus {
    # The double-click creates a contenteditable in the embedded editor. Observe
    # its actual keyboard focus; a visible edit box alone is insufficient.
    $class = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'mxCellEditor geContentEditable notranslate')
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $previousReadyFocus = [IntPtr]::Zero
    do {
        $fg = [AppSmokeInput]::GetForegroundWindow()
        $focus = [AppSmokeInput]::ForegroundFocus()
        [uint32]$owner = 0
        $null = [AppSmokeInput]::GetWindowThreadProcessId($focus, [ref]$owner)
        $isChild = [AppSmokeInput]::IsChild($AppHandle, $focus)
        $owned = $owner -eq $process.Id
        if (!$owned -and $owner -ne 0) {
            $owned = $owner -in @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" |
                Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
        }
        $visible = $false
        $editing = $false
        if ($fg -eq $AppHandle -and $owned) {
            foreach ($root in @(Get-AppRoots)) {
                try {
                    foreach ($field in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, $class)) {
                        $current = $field.Current
                        if (!$current.IsOffscreen) {
                            $visible = $true
                            if ($current.IsEnabled -and $current.HasKeyboardFocus) { $editing = $true; break }
                        }
                    }
                } catch [System.Windows.Automation.ElementNotAvailableException] {
                    # The temporary editor was replaced mid-sample; observe again.
                    Write-Verbose $_.Exception.Message
                }
                if ($editing) { break }
            }
        }
        $lastFg = [AppSmokeInput]::GetForegroundWindow()
        $lastFocus = [AppSmokeInput]::ForegroundFocus()
        Write-Host "Draw.io input readiness: ms=$($clock.ElapsedMilliseconds) app=$AppHandle fg=$fg->$lastFg focus=$focus->$lastFocus pid=$owner owned=$owned isChild=$isChild editorVisible=$visible editorFocused=$editing"
        $ready = $editing -and $owned -and $focus -ne [IntPtr]::Zero -and ($focus -eq $AppHandle -or $isChild) -and
            $fg -eq $AppHandle -and $lastFg -eq $AppHandle -and $lastFocus -eq $focus
        if ($ready -and $previousReadyFocus -eq $focus) { return $focus }
        $previousReadyFocus = if ($ready) { $focus } else { [IntPtr]::Zero }
        Start-Sleep -Milliseconds 150
    } while ($clock.Elapsed.TotalSeconds -lt 10)
    throw 'Official Draw.io label editor did not acquire stable owned keyboard focus. No edit keys sent.'
}

function Wait-DiagramReady {
    $button=Wait-Until -Description 'Official editor loaded its model' -Condition { $b=Find-VisibleName '図を保存';if ($b -and $b.Current.IsEnabled) { $b } }
    Write-Host 'PASS: official canvas ready and model loaded after dedicated InPrivate profile validation.'
    $button
}
try {
    if ($DrawioMode -in 'missing','save') {
        Open-MenuCommand '設定' 'プラグイン管理'
        $expected = if ($DrawioMode -eq 'missing') { 'Draw.io の編集資産を導入してください。手順は README の「図を編集する」にあります。' } else { '読み込み済み' }
        $null = Wait-Until -Description "Draw.io manager state: $DrawioMode" -Condition {
            foreach ($root in @(Get-AppRoots)) {
                $name=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,'AsciiBlazor.Drawio')
                foreach ($group in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree,$name)) {
                    $wanted=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$expected)
                    if ($group.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$wanted)) { return $true }
                }
            }
        }
        Save-DrawioWindow "plugin-manager-drawio-$DrawioMode"
        Click-VisibleButton (Wait-Until -Description 'Close manager' -Condition { Find-RevealedName 'パネルを閉じる' ([System.Windows.Automation.ControlType]::Button) }) -Pointer
    }
    switch ($DrawioMode) {
        'missing' {
            Open-ExistingFigure
            $null=Wait-Until -Description 'Local installation guidance' -Condition { Find-VisibleName 'Draw.io の編集資産を導入してください。手順は README の「図を編集する」にあります。' }
        }
        { $_ -in 'disabled','uninstalled' } {
            $null=Wait-Until -Description 'Diagram visible without DLL' -Condition { Find-VisibleName '温度の作図例' }
            Click-VisibleButton (Wait-Until -Description 'Insert menu' -Condition {Find-VisibleName '挿入'})
            $null=Wait-Until -Description 'Existing image command still visible' -Condition { Find-VisibleName '画像' }
            if (Find-VisibleName '図を作成') { throw 'A disabled plugin still owns the insert command.' }
            if ($DrawioMode -eq 'uninstalled') {
                Send-OwnedMenuKey '{ESC}'
                Open-MenuCommand 'ファイル' 'HTML として保存'
                $saveHtml=Wait-Until -Description 'HTML export without DLL' -Condition { Find-VisibleName 'この場所に HTML を保存' }
                Click-VisibleButton $saveHtml -Pointer
                $null=Wait-Until -Description 'HTML file saved without DLL' -Condition { Test-Path -LiteralPath ([IO.Path]::ChangeExtension($StartupArguments[0],'.html')) }
                Save-DrawioWindow 'drawio-windows-uninstalled'
            }
        }
        'save' {
            Open-ExistingFigure
            $save=Wait-DiagramReady
            $label=Wait-Until -Description 'Shape label in official canvas' -Condition { Find-VisibleName '温度の図' }
            Click-VisibleButton $label -Pointer -DoubleClick
            $editorFocus = Wait-DrawioLabelFocus
            Send-OwnedMenuKey '^a' -ExpectedFocus $editorFocus
            Send-OwnedMenuKey 'CI-Edited' -ExpectedFocus $editorFocus
            Send-OwnedMenuKey '{F2}' -ExpectedFocus $editorFocus
            $null=Wait-Until -Description 'Edited shape text in canvas' -Condition { Find-VisibleName 'CI-Edited' }
            Write-Host 'PASS: actual native canvas label edited.'
            Save-DrawioWindow 'drawio-windows-opened'
            Click-VisibleButton $save -Pointer
            $null=Wait-Until -Description 'Existing diagram saved' -Condition { Find-VisibleName '図を保存しました。' }
            Write-Host 'PASS: first native diagram save completed; opening again in the same process.'
            Open-ExistingFigure
            $null=Wait-DiagramReady
            $null=Wait-Until -Description 'Edited label reopened' -Condition { Find-VisibleName 'CI-Edited' }
            Click-VisibleButton (Find-VisibleName '取り消す') -Pointer
            $null=Wait-Until -Description 'Document resumed after cancel' -Condition { !(Find-VisibleName '図を保存') }
        }
        { $_ -in 'new','tail','pending-tail' } {
            $paragraph=Wait-Until -Description 'Caret destination for new diagram' -Condition {
                if ($DrawioMode -in 'tail','pending-tail') { Find-VisibleName '文書末尾の入力位置' }
                else { Find-VisibleName '編集を試すときは、この文書と assets を一緒にコピーしてください。' }
            }
            Click-VisibleButton $paragraph -Pointer
            Send-OwnedMenuKey '{END}'
            $field=Wait-Until -Description 'Paragraph source at caret' -Condition {Find-VisibleName '要素の AsciiDoc 構文'}
            if ($DrawioMode -eq 'pending-tail') {
                Send-OwnedMenuKey ':imagesdir: other'
                # Invoke without saving or remounting; the pending textarea is the only copy of this attribute.
                Open-MenuCommand '挿入' '図を作成'
            } else {
                Click-VisibleButton $field -Pointer -RightClick
                $null=Wait-Until -Description 'Caret context menu' -Condition {Find-VisibleName '要素の種類'}
                # The context menu is an expanded listbox. End selects the final insertion command (図を挿入).
                Send-OwnedMenuKey '{END}'
            }
            $save=Wait-DiagramReady
            Click-VisibleButton $save -Pointer
            $null=Wait-Until -Description 'Inserted diagram saved' -Condition { Find-VisibleName '図を保存しました。' }
            Open-MenuCommand 'ファイル' '文書を保存'
            $null=Wait-Until -Description 'Document saved with new image' -Condition { Find-VisibleName '文書を保存しました。' }
        }
        'reopen-saved' {
            Open-ExistingFigure
            $null=Wait-DiagramReady
            $null=Wait-Until -Description 'Edited label in fresh process' -Condition { Find-VisibleName 'CI-Edited' }
            Save-DrawioWindow 'drawio-windows-fresh-reopen'
            Click-VisibleButton (Find-VisibleName '取り消す') -Pointer
            Write-Host 'PASS: existing saved diagram reopened in a fresh process/profile.'
        }
        'reopen-new' {
            $handle=Wait-Until -Description 'Saved empty figure edit affordance after app restart' -Condition { Find-VisibleName '図を編集' }
            Save-DrawioWindow 'drawio-windows-empty-figure'
            Click-VisibleButton $handle -Pointer
            $null=Wait-DiagramReady
            Click-VisibleButton (Find-VisibleName '取り消す') -Pointer
            $null=Wait-Until -Description 'Document resumed after cancel' -Condition { !(Find-VisibleName '図を保存') }
            # A UIA SetFocus on a virtual WebView element is not native window
            # focus. Enter the known paragraph physically, then use the same
            # two Tab transitions as a keyboard user (image group, button).
            $paragraph=Wait-Until -Description 'Known paragraph before empty figure' -Condition { Find-VisibleName '本文' }
            Click-VisibleButton $paragraph -Pointer
            $null=Wait-Until -Description 'Paragraph source editing has focus' -Condition {
                $field=Find-VisibleName '要素の AsciiDoc 構文'
                $field -and $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq '本文'
            }
            Send-OwnedMenuKey '{ESC}'
            $null=Wait-Until -Description 'Paragraph source closed' -Condition { !(Find-VisibleName '要素の AsciiDoc 構文') }
            Send-OwnedMenuKey '{TAB}'
            Send-OwnedMenuKey '{TAB}'
            $handle=Wait-Until -Description 'Empty figure edit button reached by two Tabs' -Condition {
                $button=Find-VisibleName '図を編集'
                if ($button -and $button.Current.IsEnabled -and $button.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button) { $button }
            }
            # The native focus ownership is checked by Send-OwnedMenuKey.
            # UIA can expose keyboard focus through another provider root;
            # the resulting official editor opening proves the particular button.
            Write-Host "Empty diagram keyboard target: UIA HasKeyboardFocus=$($handle.Current.HasKeyboardFocus)."
            Save-DrawioWindow 'drawio-windows-empty-keyboard-focus'
            Send-OwnedMenuKey '{ENTER}'
            $null=Wait-DiagramReady
            Write-Host 'PASS: paragraph Escape, two Tabs and Enter opened the specific empty figure editor.'
            Click-VisibleButton (Find-VisibleName '取り消す') -Pointer
            $null=Wait-Until -Description 'Document resumed after keyboard reopen and cancel' -Condition { !(Find-VisibleName '図を保存') }
        }
    }
} catch {
    Save-DrawioWindow ('drawio-windows-failed-'+$DrawioMode)
    throw
}
