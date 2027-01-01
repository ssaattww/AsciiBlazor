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
    $image=Wait-Until -Description 'Draw.io image in document' -Condition { Find-VisibleName '温度の作図例' }
    Click-VisibleButton $image -Pointer
}
function Write-DrawioDiagnostic {
    $condition=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'DrawioStartupDiagnostics')
    try {
        foreach ($root in @(Get-AppRoots)) {
            $element=$root.FindFirst([System.Windows.Automation.TreeScope]::Subtree,$condition)
            if ($element -and $element.Current.HelpText) { Write-Host ("Draw.io initialization: "+$element.Current.HelpText); return }
        }
        Write-Host 'Draw.io initialization diagnostic not available in UIA.'
    } catch { Write-Host ("Draw.io diagnostic read failed: "+$_.Exception.GetType().Name) }
}
function Wait-DiagramReady {
    try {
        $button=Wait-Until -Description 'Official editor loaded its model' -Condition { $b=Find-VisibleName '図を保存';if ($b -and $b.Current.IsEnabled) { $b } }
        Write-Host 'PASS: official canvas ready and model loaded.'
        $button
    } finally { Write-DrawioDiagnostic }
}
try {
    switch ($DrawioMode) {
        'missing' {
            Open-ExistingFigure
            $null=Wait-Until -Description 'Local installation guidance' -Condition { Find-VisibleName 'Draw.io の編集資産を導入してください。手順は README の「図を編集する」にあります。' }
        }
        'disabled' {
            $null=Wait-Until -Description 'Diagram visible without DLL' -Condition { Find-VisibleName '温度の作図例' }
            Click-VisibleButton (Wait-Until -Description 'Insert menu' -Condition {Find-VisibleName '挿入'})
            $null=Wait-Until -Description 'Existing image command still visible' -Condition { Find-VisibleName '画像' }
            if (Find-VisibleName '図を作成') { throw 'A disabled plugin still owns the insert command.' }
        }
        'save' {
            Open-ExistingFigure
            $save=Wait-DiagramReady
            $label=Wait-Until -Description 'Shape label in official canvas' -Condition { Find-VisibleName '温度の図' }
            Click-VisibleButton $label -Pointer -DoubleClick
            Send-OwnedMenuKey '^a'
            Send-OwnedMenuKey 'CI-Edited'
            Send-OwnedMenuKey '{F2}'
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
            $image=Wait-Until -Description 'Saved new figure rendered after app restart' -Condition { Find-VisibleName '図' }
            Click-VisibleButton $image -Pointer
            $null=Wait-DiagramReady
            Click-VisibleButton (Find-VisibleName '取り消す') -Pointer
            $null=Wait-Until -Description 'Document resumed after cancel' -Condition { !(Find-VisibleName '図を保存') }
        }
    }
} catch {
    Save-DrawioWindow ('drawio-windows-failed-'+$DrawioMode)
    throw
}
