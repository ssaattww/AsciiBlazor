# Dot-source from Verify-FilePicker so the original native test variables remain in scope.
param([ValidateSet("Structural","MixedTag")][string]$HistoryCase)

if ($HistoryCase -eq "Structural") {
    # Structural keys operate on the real rendered item, not an independent source strip.
    $structurePath=Join-Path $fixtures.FullName 'list-structure.adoc'
    $structureSource="= Lists`r`n`r`n* Parent`r`n** Child`n*** Grandchild`r`n* Sibling`r`n* Last"
    [IO.File]::WriteAllText($structurePath,$structureSource,$withBom)
    Use-FilePicker $structurePath
    $siblingLabel='項目本文 6 行目 1 番目'
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '* Sibling'
    $outerLeft=Get-ListEditorLeft $siblingLabel
    Send-OwnedMenuKey '{HOME}*{ESC}'
    $null=Wait-Until -Description 'Raw list marker redraws nested item without reopening its editor' -Condition {
        $left=Get-ListEditorLeft $siblingLabel
        $left -and $left -gt ($outerLeft+4) -and $null -eq (Read-ListEditor $siblingLabel)
    }
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '** Sibling'
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo restores the original raw marker and outer level' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '* Sibling' -and (Get-ListEditorLeft $siblingLabel) -lt ($outerLeft+4)
    }
    Send-OwnedMenuKey '{TAB}'
    $null=Wait-Until -Description 'Focus retained after indenting Sibling' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
    }
    Open-MenuCommand 'ファイル' '文書を保存'
    $indented=$structureSource.Replace('* Sibling','** Sibling')
    $null=Wait-Until -Description 'Tab changed the AsciiDoc marker and preserved source bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($structurePath)) -ceq
            [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($indented)))
    }
    Use-FilePicker $structurePath
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '** Sibling'
    $innerLeft=Get-ListEditorLeft $siblingLabel
    Send-OwnedMenuKey '+{TAB}'
    $null=Wait-Until -Description 'Focus retained after outdenting Sibling' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '* Sibling' -and (Get-ListEditorLeft $siblingLabel) -lt ($innerLeft-4)
    }
    Send-OwnedMenuKey '^z'
    try {
        $null=Wait-Until -Description 'Structural undo remounted Sibling editor' -Condition {
            (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
        }
    } catch {
        try {
            $focused=[System.Windows.Automation.AutomationElement]::FocusedElement
            $undoValue=Read-ListEditor $siblingLabel
            $undoLeft=Get-ListEditorLeft $siblingLabel
            Write-Host "Structural undo: value=[$undoValue] left=$undoLeft expectedLeftGreaterThan=$($outerLeft+4) focus=$($focused.Current.Name) type=$($focused.Current.ControlType.ProgrammaticName)"
        } catch { Write-Host "Structural undo diagnostic unavailable: $_" }
        try { $null=Assert-PreviewFillsWindow 'structural-undo-failure' '文書のプレビュー' }
        catch { Write-Host "Structural undo screenshot unavailable: $_" }
        throw
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Structural redo remounted Sibling editor' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '* Sibling' -and (Get-ListEditorLeft $siblingLabel) -lt ($innerLeft-4)
    }
    Send-OwnedMenuKey '{END}{ENTER}'
    $null=Wait-Until -Description 'Enter inserted a focused empty item before Last' -Condition {
        (Read-ListEditor '項目本文 7 行目 1 番目') -ceq '* {empty}'
    }
    Send-OwnedMenuKey 'Added'
    Open-MenuCommand 'ファイル' '文書を保存'
    $expectedStructure=$structureSource.Replace("* Sibling`r`n","* Sibling`r`n* Added`r`n")
    $null=Wait-Until -Description 'Outdent, undo/redo and sibling insertion saved exact bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($structurePath)) -ceq
            [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($expectedStructure)))
    }
    Use-FilePicker $structurePath
    Select-LiveLine '項目本文 7 行目 1 番目' 'Added' -RenderedText -Raw '* Added'
    $pendingPath=Join-Path $fixtures.FullName 'list-structure-pending.adoc'
    $expectedPending="* First`r`n`r`n** Child`r`n* Last"
    $expectedPendingBytes=[Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($expectedPending)))
    $pendingLabel='項目本文 3 行目 1 番目'
    $pendingStage='Open dedicated fixture'
    try {
        [IO.File]::WriteAllText($pendingPath,"* First`r`n* Last",$withBom)
        Use-FilePicker $pendingPath
        Select-LiveLine '項目 1 行目' '* First'
        $pendingStage='Plain list Enter'
        Send-OwnedMenuKey '{END}{ENTER}'
        $null=Wait-Until -Description 'Plain list Enter opened a caret-only item' -Condition {
            $field=Get-PickerItem '要素の AsciiDoc 構文' $true
            $field -and $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq '* '
        }
        $pendingStage='Tab and keyboard focus'
        Send-OwnedMenuKey '{TAB}'
        $null=Wait-Until -Description 'Tab indented the unsaved item and retained focus' -Condition {
            (Read-ListEditor $pendingLabel -RequireKeyboardFocus) -ceq '** {empty}'
        }
        $pendingStage='Child keyboard input'
        Send-OwnedMenuKey 'Child'
        $null=Wait-Until -Description 'Real keyboard input reached the nested list item' -Condition {
            (Read-ListEditor $pendingLabel -RequireKeyboardFocus) -ceq '** Child'
        }
        $pendingStage='Save exact bytes'
        Open-MenuCommand 'ファイル' '文書を保存'
        $null=Wait-Until -Description 'Unsaved Enter plus Tab persisted the nested marker' -Condition {
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($pendingPath)) -ceq $expectedPendingBytes
        }
        $pendingStage='Reopen exact document'
        Use-FilePicker $pendingPath
        Select-LiveLine $pendingLabel 'Child' -RenderedText -Raw '** Child'
    } catch {
        Write-Host "Pending list fixture failure stage: $pendingStage"
        Write-Host "Pending list fixture expected bytes (Base64): $expectedPendingBytes"
        try {
            if (Test-Path -LiteralPath $pendingPath) {
                Write-Host "Pending list fixture actual bytes (Base64): $([Convert]::ToBase64String([IO.File]::ReadAllBytes($pendingPath)))"
            } else { Write-Host 'Pending list fixture is missing.' }
        } catch { Write-Host "Pending list fixture bytes unavailable: $_" }
        try {
            $visibleValue=Read-ListEditor $pendingLabel
            $focusedValue=Read-ListEditor $pendingLabel -RequireKeyboardFocus
            Write-Host "Pending list fixture editor: visible=$($null -ne $visibleValue) value=[$visibleValue] keyboardFocused=$($null -ne $focusedValue) focusedValue=[$focusedValue]"
        } catch { Write-Host "Pending list fixture editor unavailable: $_" }
        throw
    }
    Write-Host 'PASS: real Windows list structure: Tab and Shift+Tab, structural undo/redo, Enter insert, exact save and reopen.'

}
else {
    if ($HistoryDiagnosticsCase) {
        $structureSource="= Lists`r`n`r`n* Parent`r`n** Child`n*** Grandchild`r`n* Sibling`r`n* Last"
        $siblingLabel='項目本文 6 行目 1 番目'
    }
    # Manual tag and text edits retain independent history, even with a distinct list elsewhere.
    $tagHistoryPath=Join-Path $fixtures.FullName 'mixed-tag-history.adoc'
    $tagHistorySource=$structureSource+"`r`n`r`n== Appendix`r`n`r`n- Separate bullet`r`n- Another bullet"
    [IO.File]::WriteAllText($tagHistoryPath,$tagHistorySource,$withBom)
    Use-FilePicker $tagHistoryPath
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '* Sibling'
    if ($HistoryDiagnosticsCase) { $outerLeft=Get-ListEditorLeft $siblingLabel }
    Send-OwnedMenuKey '{HOME}*{END}X{ESC}'
    $null=Wait-Until -Description 'Raw marker and body redraw in the nested position' -Condition {
        $left=Get-ListEditorLeft $siblingLabel
        $left -and $left -gt ($outerLeft+4) -and $null -eq (Read-ListEditor $siblingLabel)
    }
    Select-LiveLine $siblingLabel 'SiblingX' -RenderedText -Raw '** SiblingX'
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo body only retains nested position' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
    }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo marker returns outer position' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '* Sibling' -and (Get-ListEditorLeft $siblingLabel) -lt ($outerLeft+4)
    }
    Send-OwnedMenuKey '^y'
    try {
        $null=Wait-Until -Description 'Redo marker restores nested position' -Condition {
            (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
        }
    } catch {
        try {
            $focused=[System.Windows.Automation.AutomationElement]::FocusedElement
            $redoValue=Read-ListEditor $siblingLabel
            $redoLeft=Get-ListEditorLeft $siblingLabel
            Write-Host "Redo marker: value=[$redoValue] left=$redoLeft expectedLeftGreaterThan=$($outerLeft+4) focus=$($focused.Current.Name) type=$($focused.Current.ControlType.ProgrammaticName)"
        } catch { Write-Host "Redo marker diagnostic unavailable: $_" }
        try { $null=Assert-PreviewFillsWindow 'retag-redo-failure' '文書のプレビュー' }
        catch { Write-Host "Redo marker screenshot unavailable: $_" }
        throw
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Redo body keeps nested position and closes raw editor' -Condition {
        $left=Get-ListEditorLeft $siblingLabel
        $left -and $left -gt ($outerLeft+4) -and $null -eq (Read-ListEditor $siblingLabel)
    }
    Select-LiveLine $siblingLabel 'SiblingX' -RenderedText -Raw '** SiblingX'
    Send-OwnedMenuKey '{HOME}{DELETE}'
    Select-LiveLine '項目本文 7 行目 1 番目' 'Last' -RenderedText -Raw '* Last'
    $null=Wait-Until -Description 'Click transfers caret to Last while prior marker redraws' -Condition {
        (Read-ListEditor '項目本文 7 行目 1 番目') -ceq '* Last' -and (Get-ListEditorLeft $siblingLabel) -lt ($outerLeft+4)
    }
    Send-OwnedMenuKey '{END}Y{ESC}'
    Open-MenuCommand 'ファイル' '文書を保存'
    $tagExpected=$tagHistorySource.Replace('* Sibling','* SiblingX').Replace('* Last','* LastY')
    $null=Wait-Until -Description 'Raw history and caret transfer save exact bytes including unrelated list' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($tagHistoryPath)) -ceq
        [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($tagExpected)))
    }
    Use-FilePicker $tagHistoryPath
    Select-LiveLine $siblingLabel 'SiblingX' -RenderedText -Raw '* SiblingX'
    Select-LiveLine '項目本文 7 行目 1 番目' 'LastY' -RenderedText -Raw '* LastY'
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: mixed tag/body history, caret transfer and unrelated-list exact save/reopen.'

}
