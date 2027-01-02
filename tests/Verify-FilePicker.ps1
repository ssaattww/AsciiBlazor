# Called from Verify-WindowsApp.ps1 after the app has opened in its isolated profile.
param([IntPtr]$AppHandle, [string]$ExportEvidencePath, [switch]$PluginUnavailable)

function Get-OwnedOpenDialog {
    $root = [System.Windows.Automation.AutomationElement]::FromHandle($AppHandle)
    if ($root.Current.ProcessId -ne $process.Id -or $root.Current.NativeWindowHandle -ne $AppHandle.ToInt64()) {
        throw 'Unexpected test application root.'
    }
    $class = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ClassNameProperty, '#32770')
    foreach ($dialog in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $class)) {
        $handle = [IntPtr]$dialog.Current.NativeWindowHandle
        if ($handle -eq [IntPtr]::Zero) { continue }
        [uint32]$pidOfDialog = 0
        $null = [AppSmokeInput]::GetWindowThreadProcessId($handle, [ref]$pidOfDialog)
        $owner = [AppSmokeInput]::GetWindow($handle, 4)
        $rootOwner = [AppSmokeInput]::GetAncestor($handle, 3)
        $child = [AppSmokeInput]::IsChild($AppHandle, $handle)
        $visible = [AppSmokeInput]::IsWindowVisible($handle)
        $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
        $directParent = $walker.GetParent($dialog)
        $parentHandle = if ($directParent) { $directParent.Current.NativeWindowHandle } else { 0 }
        $open = Find-DialogControl $dialog ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) '1'
        $cancel = Find-DialogControl $dialog ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) '2'
        Write-Host "Picker candidate: app=$AppHandle appPid=$($process.Id) hwnd=$handle nativePid=$pidOfDialog uiaPid=$($dialog.Current.ProcessId) uiaParent=$parentHandle owner=$owner rootOwner=$rootOwner child=$child visible=$visible offscreen=$($dialog.Current.IsOffscreen) control=$($dialog.Current.ControlType.ProgrammaticName) GetDlgItem1=$([AppSmokeInput]::GetDlgItem($handle, 1)) GetDlgItem2=$([AppSmokeInput]::GetDlgItem($handle, 2))"
        if ($pidOfDialog -eq 0 -or $dialog.Current.IsOffscreen -or -not $visible -or
            $dialog.Current.ControlType -ne [System.Windows.Automation.ControlType]::Window) { continue }
        # The four successful picker operations used OS broker processes with the app
        # as both UIA parent and native owner. Require native ownership as well as the scoped search.
        if ($owner -ne $AppHandle -and $rootOwner -ne $AppHandle -and -not $child) { continue }
        if (!$open -or !$cancel -or $open.Current.ClassName -ne 'Button' -or $cancel.Current.ClassName -ne 'Button') { continue }
        Write-Host 'Owned native picker and its Open/Cancel controls identified.'
        return $dialog
    }
}
function Find-DialogControl($Root, $Property, $Value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Find-FilenameControl($Root, [string]$ClassName) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty, $ClassName),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, "1148"))
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Assert-OwnedNativeControl([IntPtr]$Dialog, [IntPtr]$Control, [string]$ExpectedClass) {
    [uint32]$dialogPid = 0
    $null = [AppSmokeInput]::GetWindowThreadProcessId($Dialog, [ref]$dialogPid)
    [uint32]$controlPid = 0
    $null = [AppSmokeInput]::GetWindowThreadProcessId($Control, [ref]$controlPid)
    if ($Control -eq [IntPtr]::Zero -or $controlPid -ne $dialogPid -or
        -not [AppSmokeInput]::IsChild($Dialog, $Control) -or
        -not [AppSmokeInput]::IsWindowVisible($Control)) { throw 'Native control is not a visible child of the owned picker.' }
    $element = [System.Windows.Automation.AutomationElement]::FromHandle($Control)
    if ($element.Current.ClassName -ne $ExpectedClass) { throw "Unexpected native control class: $($element.Current.ClassName)" }
    return $element
}

# Keep the visibility assertion: reveal the exact node in this app, then re-query it.
function Get-PreviewRoots {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '文書のプレビュー'),
        [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document))
    foreach ($root in @(Get-AppRoots)) {
        foreach ($preview in $root.FindAll([System.Windows.Automation.TreeScope]::Subtree, $condition)) {
            $preview
        }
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

function Get-PickerItem([string]$Name, [bool]$Edit = $false) {
    Find-RevealedName $Name $(if ($Edit) { [System.Windows.Automation.ControlType]::Edit } else { [System.Windows.Automation.ControlType]::Button })
}

function Wait-PickerButton([string]$Name) {
    Wait-Until -Description $Name -Condition { Get-PickerItem $Name }
}

function Use-FilePicker([string]$Fixture, [switch]$AlreadyRequested, [switch]$Folder) {
    if (!$AlreadyRequested) {
        if (Get-OwnedOpenDialog) { throw "A picker was already open before initiating selection." }
        Open-MenuCommand 'ファイル' '文書を開く'
    }
    $dialog = Wait-Until -Description 'Native picker owned by test app' -Condition { Get-OwnedOpenDialog }
    $handle = [IntPtr]$dialog.Current.NativeWindowHandle
    if ($Fixture) {
        # The shell exposes the filename combo as ComboBoxEx32 or ComboBox in CI.
        # Both shapes use the same dedicated filename ID; the search box uses another ID.
        $field = Wait-Until -Description 'Native picker filename entry' -Condition {
            if ($Folder) {
                # Windows FolderPicker uses a separate native edit, adjacent to the Folder label.
                $label = Find-DialogControl $dialog ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) '1090'
                $candidate = Find-DialogControl $dialog ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) '1152'
                if ($label -and $label.Current.ClassName -eq 'Static' -and !$label.Current.IsOffscreen -and
                    $candidate -and $candidate.Current.ClassName -eq 'Edit' -and !$candidate.Current.IsOffscreen) { return $candidate }
                return
            }
            foreach ($class in @('ComboBoxEx32', 'ComboBox')) {
                $container = Find-FilenameControl $dialog $class
                if (!$container) { continue }
                $candidate = Find-FilenameControl $container 'Edit'
                if ($candidate -and !$candidate.Current.IsOffscreen) {
                    Write-Host "Found visible filename Edit under $class (id=1148)."
                    return $candidate
                }
            }
        }
        $fieldHandle = [IntPtr]$field.Current.NativeWindowHandle
        $field = Assert-OwnedNativeControl $handle $fieldHandle 'Edit'
        $expectedId = if ($Folder) { '1152' } else { '1148' }
        if ($field.Current.AutomationId -ne $expectedId) { throw "Unexpected filename input ID." }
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
    $actionElement = Find-DialogControl $dialog ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) ([string]$actionId)
    if (!$actionElement) { throw "Owned picker action disappeared: $actionId" }
    $actionHandle = [IntPtr]$actionElement.Current.NativeWindowHandle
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

    if ($PluginUnavailable) {
        Open-MenuCommand "設定" "引用元の設定"
        $close = Wait-Until -Description "Settings panel opened" -Condition { Find-VisibleName "パネルを閉じる" }
        $null = Wait-Until -Description "No installed plugin settings" -Condition { Find-VisibleName "設定を提供する引用プラグインがありません。" }
        if (Find-VisibleName "GitHub 認証設定") { throw "Disabled or unavailable DLL contributed settings." }
        Click-VisibleButton $close
        [IO.File]::WriteAllText((Join-Path $fixtures.FullName "local.cs"), "before`nLOCAL-EXCERPT`nafter")
        $source = "= 文書`n`n[source]`n----`ninclude::local.cs[lines=2]`n----`n`n[source]`n----`ninclude::https://raw.githubusercontent.com/a/b/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/c[lines=1]`n----`n"
        [IO.File]::WriteAllText($first, $source)
        Use-FilePicker $first
        $null = Wait-Until -Description "Local quote still renders" -Condition { Find-RevealedName "LOCAL-EXCERPT" }
        $null = Wait-Until -Description "Missing module diagnostic" -Condition { Find-RevealedName "［外部引用: この引用元に対応するプラグインを登録してください。］" }
        Open-MenuCommand "表示" "ソース表示"
        $field = Wait-Until -Description "Local document remains editable" -Condition { Get-PickerItem "AsciiDoc ソース" $true }
        $updated = $source.Replace("= 文書", "= 編集済みの文書")
        $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($updated)
        $null = Wait-Until -Description "Source input contains the intended edit" -Condition {
            $edit = Get-PickerItem "AsciiDoc ソース" $true
            $edit -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq $updated
        }
        Open-MenuCommand "ファイル" "文書を保存"
        $null = Wait-Until -Description "Local edit saved without module" -Condition { [IO.File]::ReadAllText($first) -ceq $updated }
        Use-FilePicker $second
        Use-FilePicker $first
        $null = Wait-Until -Description "Local edit reopened without module" -Condition { Find-RevealedName "編集済みの文書" }
        $null = Wait-Until -Description "Local quote reopened without module" -Condition { Find-RevealedName "LOCAL-EXCERPT" }
        Write-Host "PASS: no GitHub settings; local quote and source edit/save work with plugin unavailable."
        return
    }
    Use-FilePicker $first
    foreach ($expected in @('first.adoc', '最初の文書', '一件目の見出し')) {
        $null = Wait-Until -Description "First selected document: $expected" -Condition { Find-RevealedName $expected }
    }
    if (Find-VisibleName "除外対象") { throw "Untrusted control appeared in the app." }
    Use-FilePicker $second
    foreach ($expected in @('second.adoc', '次の文書')) {
        $null = Wait-Until -Description "Replacement: $expected" -Condition { Find-RevealedName $expected }
    }
    if (Find-VisibleName '最初の文書') { throw 'First document still visible after switching.' }
    Use-FilePicker ''
    $null = Wait-Until -Description 'Cancellation reported' -Condition { Find-RevealedName '文書の選択を取り消しました。' }
    $null = Wait-Until -Description 'Previous document preserved after cancel' -Condition { Find-RevealedName '次の文書' }
    Use-FilePicker $invalid
    $null = Wait-Until -Description 'Invalid UTF-8 reported' -Condition { Find-RevealedName '文書を UTF-8 で読み取れませんでした。' }
    foreach ($name in @('次の文書', 'second.adoc')) {
        $null = Wait-Until -Description "Read error preserved $name" -Condition { Find-RevealedName $name }
    }
    Write-Host 'PASS: native picker opened two actual files, switched documents, and preserved preview on cancel and invalid input.'

    # CI 52481932149 reported natural dimensions +1 in each UIA coordinate
    # (30x10 -> 31x11, 14x28 -> 15x29, 24x12 -> 25x13, 21x14 -> 22x15).
    # Check both dimensions with a two-pixel rounding allowance, not aspect ratio
    # or an accessible label alone. Edge checks decoded pixels separately.
    function Scroll-OwnedPreview([switch]$Up) {
        # Fallback for iframe images: Chromium's text range does not expose them.
        # Send a wheel notch only within the visible part of the application's preview.
        $frame = Find-VisibleName '文書のプレビュー'
        if (!$frame -or $frame.Current.ControlType -ne [System.Windows.Automation.ControlType]::Document) { return }
        $process.Refresh()
        if ($process.MainWindowHandle -ne $AppHandle) { throw 'Unexpected app window before scrolling.' }
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($AppHandle)
        $bounds = [System.Windows.Rect]::Intersect($frame.Current.BoundingRectangle, $root.Current.BoundingRectangle)
        if ($bounds.IsEmpty -or $bounds.Width -lt 16 -or $bounds.Height -lt 16) { return }
        $point = [AppSmokeInput+POINT]::new()
        $point.X = [int]($bounds.Left + $bounds.Width / 2)
        $point.Y = [int]($bounds.Top + $bounds.Height / 2)
        $null = [AppSmokeInput]::SetForegroundWindow($AppHandle)
        if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw 'Cannot foreground the owned preview.' }
        [uint32]$owner = 0
        $null = [AppSmokeInput]::GetWindowThreadProcessId([AppSmokeInput]::WindowFromPoint($point), [ref]$owner)
        $ownedPids = @($process.Id) + @(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" |
            Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
        if ($owner -notin $ownedPids) { throw 'Preview wheel point is outside the owned app.' }
        if (![AppSmokeInput]::SetCursorPos($point.X, $point.Y)) { throw 'Cannot position the cursor over the preview.' }
        if ($Up) { [AppSmokeInput]::mouse_event(0x0800,0,0,120,[UIntPtr]::Zero) } else { [AppSmokeInput]::ScrollMouseWheelDown() }
        Write-Host "Scrolled the owned preview at $($point.X),$($point.Y), PID=$owner."
    }
    function Assert-PaintedImage([string]$Name, [int]$Width, [int]$Height) {
        $dpi = [AppSmokeInput]::GetDpiForWindow($AppHandle)
        if ($dpi -eq 0) { throw 'Cannot determine the app window DPI.' }
        $scale = $dpi / 96.0
        $image = Wait-Until -Description "Decoded image: $Name ($Width x $Height at DPI $dpi)" -Condition {
            $item = Find-RevealedName $Name ([System.Windows.Automation.ControlType]::Image)
            if (!$item) {
                $condition = [System.Windows.Automation.AndCondition]::new(
                    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $Name),
                    [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Image))
                foreach ($root in @(Get-AppRoots)) {
                    if ($root.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $condition)) {
                        Scroll-OwnedPreview
                        break
                    }
                }
            }
            if ($item -and $item.Current.ControlType -eq [System.Windows.Automation.ControlType]::Image) {
                $bounds = $item.Current.BoundingRectangle
                Write-Host "Image: $Name UIA bounds x=$($bounds.X) y=$($bounds.Y) width=$($bounds.Width) height=$($bounds.Height). DPI=$dpi"
                if ($bounds.Width -gt 0 -and $bounds.Height -gt 0 -and
                    [Math]::Abs($bounds.Width - $Width * $scale) -le 2 -and
                    [Math]::Abs($bounds.Height - $Height * $scale) -le 2) { $item }
            }
        }
        Write-Host "PASS: $Name image dimensions match the fixture within the UIA rounding allowance."
    }
    $images = Join-Path $PSScriptRoot 'fixtures/local-images'
    Use-FilePicker (Join-Path $images 'first/images.adoc')
    Assert-PaintedImage '赤い印' 30 10
    Assert-PaintedImage '縦長の図' 14 28
    Assert-PaintedImage '共通のタイル' 24 12
    Assert-PaintedImage '写真' 21 14
    $null = Wait-Until -Description 'Missing image reported at its reference' -Condition {
        Find-RevealedName '［欠けた図（figures/missing.png）: 画像ファイルが見つかりません。］'
    }
    Use-FilePicker (Join-Path $images 'second/images.adoc')
    $null = Wait-Until -Description 'Second image document title' -Condition { Find-RevealedName '別のフォルダの文書' }
    Assert-PaintedImage '共通のタイル' 10 25
    if (Find-VisibleName '赤い印') { throw 'Previous document image still visible after switching.' }
    # Read the text the app actually exposes in the selected preview, including
    # lines scrolled out of the native window. Use only this app's UIA roots.
    function Get-ScopedRunText($Group, $TextCondition) {
        # Concatenate only the text leaves of a single live group. Nested
        # paragraphs, lists/table cells and other groups keep their boundaries.
        $structuralTypes = @(
            [System.Windows.Automation.ControlType]::Group,
            [System.Windows.Automation.ControlType]::Document,
            [System.Windows.Automation.ControlType]::Table,
            [System.Windows.Automation.ControlType]::List,
            [System.Windows.Automation.ControlType]::ListItem,
            [System.Windows.Automation.ControlType]::DataItem)
        $leaves = @($Group.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition))
        if (@($leaves | Where-Object { $_.Current.ControlType -in $structuralTypes }).Count) { return }
        $runs = @($Group.FindAll([System.Windows.Automation.TreeScope]::Descendants, $TextCondition))
        if ($runs.Count -lt 2) { return }
        $value = [Text.StringBuilder]::new()
        $previous = $null
        foreach ($run in $runs) {
            $bounds = $run.Current.BoundingRectangle
            # The provider includes literal line breaks in Text.Name. Also
            # retain a layout line boundary when separate glyph runs expose it.
            if (!$bounds.IsEmpty -and $bounds.Height -gt 0) {
                if ($null -ne $previous -and $bounds.Top -ge $previous.Bottom - 1 -and
                    $value.Length -gt 0 -and $value[$value.Length-1] -ne "`n") { $null = $value.Append("`n") }
                $previous = $bounds
            }
            $null = $value.Append($run.Current.Name)
        }
        return $value.ToString()
    }

    function Get-PreviewText([string[]]$Observe = @()) {
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $names = foreach ($root in @(Get-AppRoots)) {
            foreach ($text in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)) {
                $text.Current.Name
            }
        }
        $rawText = $names -join "`n"
        $innerDocumentCondition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'RootWebArea'))
        $liveGroupCondition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Group),
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'live-block'))
        $documentText = foreach ($preview in @(Get-PreviewRoots)) {
            # document-frame is the iframe host; its descendant RootWebArea
            # owns the Chromium text provider, including read-only quotations.
            foreach ($document in $preview.FindAll([System.Windows.Automation.TreeScope]::Descendants, $innerDocumentCondition)) {
                $pattern = $null
                if (!$document.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref]$pattern)) { continue }
                $whole = $pattern.DocumentRange
                $value = $whole.GetText(-1)
                foreach ($part in $Observe) {
                    if (!$rawText.Contains($part) -and $value.Contains($part)) {
                        $range = $whole.FindText($part, $false, $false)
                        if ($null -ne $range) {
                            if (@($range.GetBoundingRectangles()).Count -eq 0) { $range.ScrollIntoView($true) }
                            if ($range.GetText(-1) -ceq $part) { Write-Host 'Observed styled text through the inner document text range.' }
                        }
                    }
                }
                $value
            }
        }
        $semanticText = $rawText + "`n" + ($documentText -join "`n")
        # A complete inner document range is the authoritative text. The
        # group fallback is for providers/ranges missing required styled text.
        if ($documentText -and !@($Observe | Where-Object { !$semanticText.Contains($_) }).Count) { return $semanticText }
        $localGroups = foreach ($preview in @(Get-PreviewRoots)) {
            foreach ($group in $preview.FindAll([System.Windows.Automation.TreeScope]::Descendants, $liveGroupCondition)) {
                $value = Get-ScopedRunText $group $textCondition
                if (!$value) { continue }
                # If the provider cannot expose the complete text range, reveal
                # the actual matching live group and read its runs again.
                foreach ($part in $Observe) {
                    if (!$semanticText.Contains($part) -and $value.Contains($part)) {
                        if ($group.Current.IsOffscreen -and $group.Current.Name) {
                            $revealed = Find-RevealedName $group.Current.Name ([System.Windows.Automation.ControlType]::Group) $true
                            if (!$revealed) { $value = $null; break }
                            $value = Get-ScopedRunText $revealed $textCondition
                        }
                        if ($value -and $value.Contains($part)) { Write-Host 'Observed styled text inside one live group.' }
                    }
                }
                if ($value) { $value }
            }
        }
        $semanticText + "`n" + ($localGroups -join "`n")
    }
    function Assert-PreviewText([string[]]$Present, [string[]]$Absent) {
        $actual = Wait-Until -Description ("Actual preview: " + ($Present -join ', ')) -Condition {
            $value = Get-PreviewText -Observe $Present
            foreach ($part in $Present) { if (!$value.Contains($part)) { return } }
            return $value
        }
        foreach ($part in $Absent) {
            if ($actual.Contains($part)) { throw "Unexpected quoted content in the app: $part" }
        }
    }
    # Use the same file picker and safe renderer as an ordinary user document.
    Use-FilePicker (Join-Path $PSScriptRoot "fixtures/standard/sample.adoc")
    # Chromium exposes table cells as DataItem and list entries as ListItem,
    # not Text. Each exact accessible value must appear within the selected document.
    $expectedNodes = @(
        @{ Name = 'AsciiBlazor 表示確認'; Type = [System.Windows.Automation.ControlType]::Text },
        @{ Name = '閲覧テスト'; Type = [System.Windows.Automation.ControlType]::Text },
        @{ Name = '確認済み'; Type = [System.Windows.Automation.ControlType]::Text },
        @{ Name = '一件目'; Type = [System.Windows.Automation.ControlType]::ListItem },
        @{ Name = '二件目'; Type = [System.Windows.Automation.ControlType]::ListItem },
        @{ Name = '項目'; Type = [System.Windows.Automation.ControlType]::DataItem },
        @{ Name = '値'; Type = [System.Windows.Automation.ControlType]::DataItem },
        @{ Name = '件数'; Type = [System.Windows.Automation.ControlType]::DataItem },
        @{ Name = '2'; Type = [System.Windows.Automation.ControlType]::DataItem }
    )
    foreach ($node in $expectedNodes) {
        $null = Wait-Until -Description "Visible document element: $($node.Type.ProgrammaticName) $($node.Name)" -Condition {
            Find-RevealedName $node.Name $node.Type $true
        }
        Write-Host "PASS: document element $($node.Type.ProgrammaticName) $($node.Name)."
    }
    Assert-PreviewText @('var message = "<tag>";') @()
    Write-Host "PASS: standard AsciiDoc fixture opened through the production native file picker."

    $quotes = Join-Path $PSScriptRoot 'fixtures/quotes'
    Use-FilePicker (Join-Path $quotes 'a/docs/sample.adoc')
    Assert-PreviewText @('LINE-TWELVE','LINE-TWENTY-FIVE','SINGLE-TAG-VISIBLE','FIRST-TAG-VISIBLE','SECOND-TAG-VISIBLE') @('OMIT-', 'tag::', 'end::')
    Use-FilePicker (Join-Path $quotes 'b/docs/sample.adoc')
    Assert-PreviewText @('SECOND-FOLDER-VISIBLE') @('OMIT-', 'LINE-TWELVE', 'FIRST-TAG-VISIBLE')
    Use-FilePicker (Join-Path $quotes 'a/docs/errors.adoc')
    Assert-PreviewText @('Missing.cs: 引用元が見つかりません', 'Example.cs: 行範囲 999', 'Example.cs: タグ unknown が見つかりません') @('SECOND-FOLDER-VISIBLE')
    Write-Host 'PASS: actual picker rendered requested lines and tags, switched same-name documents, and showed three local quote diagnostics.'
    $githubDoc = Join-Path $fixtures.FullName 'github.adoc'
    $oldLine = '起動基盤の段階では、ホーム画面と「AsciiBlazor について」を表示できます。'
    # A historical PR commit has different README text at L20 than today's main.
    $historical = "https://raw.githubusercontent.com/ssaattww/AsciiBlazor/eb68b3b31680983680b207faf9056040ab1ec767/README.md"
    $initial = "= 公開コード引用の確認`n`n[source]`n----`ninclude::${historical}[lines=20]`n----`n"
    [IO.File]::WriteAllText($githubDoc, $initial)
    Use-FilePicker $githubDoc
    Assert-PreviewText @($oldLine) @('同梱の AsciiDoc をその場で変換')
    Open-MenuCommand "挿入" "コード引用"
    Click-VisibleButton (Wait-Until -Description 'Open GitHub source panel' -Condition { Get-PickerItem 'GitHub からコードを引用' })
    $edit = Wait-Until -Description 'GitHub URL field' -Condition { Get-PickerItem 'GitHub ファイル URL' $true }
    # Resolve the moving main branch using a stable quotation fixture, not a
    # production source line that can move when an unrelated feature changes.
    $link = 'https://github.com/ssaattww/AsciiBlazor/blob/main/tests/fixtures/quotes/b/src/Example.cs#L1'
    $branchLine = '// SECOND-FOLDER-VISIBLE'
    $outsideBranchRange = 'OMIT-OTHER'
    # The WebView2 edit has HWND=0 and appears in two UIA trees on Windows CI.
    # Activate/click only the scoped field using the same native ownership checks
    # as the other controls. WebView focus is asynchronous; verify it before Ctrl+V.
    Click-VisibleButton $edit
    function Test-OwnedUrlFocus {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if (!$focused -or [AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { return $false }
        if ([System.Windows.Automation.Automation]::Compare($edit, $focused)) { return $true }
        # Chromium can expose the same field through separate provider roots.
        return ($focused.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and
            $focused.Current.Name -ceq $edit.Current.Name -and
            $focused.Current.ProcessId -eq $edit.Current.ProcessId -and
            $focused.Current.BoundingRectangle -eq $edit.Current.BoundingRectangle -and
            $focused.Current.HasKeyboardFocus)
    }
    $focusedForPaste = $false
    try {
        $focusedForPaste = Wait-Until -Seconds 8 -Description 'Owned focused URL edit' -Condition { Test-OwnedUrlFocus }
    } catch {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        Write-Host "Clipboard focus unavailable: foreground=$([AppSmokeInput]::GetForegroundWindow()) expected=$AppHandle focused=$($focused.Current.Name) pid=$($focused.Current.ProcessId) targetPid=$($edit.Current.ProcessId)"
    }
    if ($focusedForPaste -and (Test-OwnedUrlFocus)) {
        [System.Windows.Forms.Clipboard]::SetText($link)
        if (!(Test-OwnedUrlFocus)) { throw 'URL field lost focus before paste.' }
        [System.Windows.Forms.SendKeys]::SendWait('^v')
        Write-Host 'Entered GitHub link via clipboard in the owned WebView2 edit.'
    } else {
        # UIA provider operation addresses only the original edit in the app.
        # It cannot type into another application when native focus is unavailable.
        $pattern = $null
        if (!$edit.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern) -or
            $pattern.Current.IsReadOnly) { throw 'Owned URL edit has no writable ValuePattern.' }
        $pattern.SetValue($link)
        Write-Host 'Entered GitHub link via scoped UIA ValuePattern.'
    }
    $null = Wait-Until -Description 'Entered URL present' -Condition {
        $p = $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
        $p.Current.Value -eq $link
    }
    Click-VisibleButton (Wait-PickerButton '引用をプレビュー')
    $save = Wait-Until -Description 'Pinned GitHub source ready for saving' -Condition { Get-PickerItem '文書末尾に引用を保存' }
    Assert-PreviewText @($branchLine) @($outsideBranchRange)
    if ([IO.File]::ReadAllText($githubDoc) -cne $initial) { throw 'Preview changed the document before explicit save.' }
    # An old quote preview is bound to the original source. Changing and saving the
    # document invalidates it; preview again before appending to the new revision.
    $heading = Wait-Until -Description 'Live title under the open quote panel' -Condition {
        Find-RevealedName '見出し 1 行目' ([System.Windows.Automation.ControlType]::Group) $true
    }
    Click-VisibleButton $heading -Pointer
    $rawTitle = Wait-Until -Description 'Title is editable during quote preview' -Condition { Get-PickerItem '要素の AsciiDoc 構文' $true }
    $actualTitle = $rawTitle.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($actualTitle -cne '= 公開コード引用の確認') { throw "Unexpected quote editor title: $actualTitle" }
    Click-VisibleButton $rawTitle -Pointer
    Send-OwnedMenuKey '{END}'
    Send-OwnedMenuKey 'x'
    $null = Wait-Until -Description 'Actual edited title before saving' -Condition {
        $field = Get-PickerItem '要素の AsciiDoc 構文' $true
        $field -and $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq '= 公開コード引用の確認x'
    }
    Write-Host 'PASS: typed new title while quote preview was open.'
    $null = Wait-Until -Description 'New title marks the document dirty' -Condition {
        foreach ($root in @(Get-AppRoots)) {
            $label = Find-DialogControl $root ([System.Windows.Automation.AutomationElement]::ClassNameProperty) 'document-name'
            if (!$label -or $label.Current.IsOffscreen) { continue }
            $name = Find-DialogControl $label ([System.Windows.Automation.AutomationElement]::NameProperty) 'github.adoc'
            $marker = Find-DialogControl $label ([System.Windows.Automation.AutomationElement]::NameProperty) ' *'
            if ($name -and $marker -and !$name.Current.IsOffscreen -and !$marker.Current.IsOffscreen) { return $true }
        }
    }
    Open-MenuCommand 'ファイル' '文書を保存'
    $initial = $initial.Replace('= 公開コード引用の確認', '= 公開コード引用の確認x')
    $null = Wait-Until -Description 'Actual new source saved' -Condition { [IO.File]::ReadAllText($githubDoc) -ceq $initial }
    $null = Wait-Until -Description 'Saving a new document revision discards stale quote preview' -Condition { !(Get-PickerItem '文書末尾に引用を保存') }
    $urlField = Get-PickerItem 'GitHub ファイル URL' $true
    if (!$urlField) {
        Click-VisibleButton (Wait-Until -Description 'Quote module after document save' -Condition { Get-PickerItem 'GitHub からコードを引用' })
        $urlField = Wait-Until -Description 'New quote URL field' -Condition { Get-PickerItem 'GitHub ファイル URL' $true }
    }
    $urlField.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($link)
    Click-VisibleButton (Wait-PickerButton '引用をプレビュー')
    $save = Wait-Until -Description 'Quoted source reviewed against the edited document' -Condition { Get-PickerItem '文書末尾に引用を保存' }
    Click-VisibleButton $save
    $null = Wait-Until -Description 'Quote appended' -Condition { Find-RevealedName '固定した引用を文書末尾に保存しました。' }
    $saved = [IO.File]::ReadAllText($githubDoc)
    $regex = 'include::https://raw\.githubusercontent\.com/ssaattww/AsciiBlazor/(?<sha>[0-9a-f]{40})/tests/fixtures/quotes/b/src/Example\.cs\[lines=1\]'
    Assert-PreviewText @('公開コード引用の確認x', $branchLine) @($outsideBranchRange)
    if (!$saved.StartsWith($initial) -or $saved -cnotmatch $regex) { throw 'Missing fixed SHA or incorrect saved range.' }
    Write-Host "Saved main at $($Matches['sha']), lines=1."
    Use-FilePicker $second
    Assert-PreviewText @('二件目の段落。') @('SECOND-FOLDER-VISIBLE')
    Use-FilePicker $githubDoc
    Assert-PreviewText @($branchLine, $oldLine) @($outsideBranchRange, '同梱の AsciiDoc をその場で変換')
    Write-Host 'PASS: actual app entered the main fixture #L1 link, previewed the exact line, saved a pinned SHA and reopened both fixed references.'

    # Address inputs and buttons only in this isolated app and its WebView roots.
    function Use-PickerItem([string]$Name) {
        $item = Wait-PickerButton $Name
        Click-VisibleButton $item
    }
    function Set-PickerInput([string]$Name, [string]$Value) {
        $item = Wait-Until -Description $Name -Condition { Get-PickerItem $Name $true }
        $vp = $null
        if (!$item.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$vp) -or $vp.Current.IsReadOnly) {
            throw "Owned editable field unavailable: $Name"
        }
        $vp.SetValue($Value)
        # Chromium's SetValue updates the DOM/accessibility tree asynchronously.
        # Reacquire the owned input after the Blazor oninput render; an immediate
        # read of the previous ValuePattern can still expose the old value.
        $null = Wait-Until -Description "Entered picker value: $Name" -Condition {
            $current = Get-PickerItem $Name $true
            if ($current) {
                $pattern = $current.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
                $pattern.Current.Value -ceq $Value
            }
        }
        Write-Host "Verified picker input: $Name"
    }
    $pickedDoc = Join-Path $fixtures.FullName 'picked.adoc'
    $baseText = "= 選択画面による引用`n"
    [IO.File]::WriteAllText($pickedDoc, $baseText)
    Use-FilePicker $pickedDoc
    Open-MenuCommand "挿入" "コード引用"
    Use-PickerItem 'GitHub からコードを引用'
    Use-PickerItem '一覧から引用元を選ぶ'
    Set-PickerInput '所有者または所有者/リポジトリ' 'ssaattww/AsciiBlazor'
    Use-PickerItem 'リポジトリを探す'
    Use-PickerItem 'リポジトリ: ssaattww/AsciiBlazor'
    # Pin a known revision so later main changes cannot silently invalidate this app smoke.
    $known = 'e0b2ff66696474ab4773873cd9e760625ff23d21'
    Set-PickerInput 'コミット SHA' $known
    Use-PickerItem 'SHA を選択'
    Use-PickerItem 'フォルダ: src'
    Use-PickerItem 'フォルダ: AsciiBlazor'
    # The pinned tree has six folders, so MainPage.xaml.cs may be on page two.
    $entry = Wait-Until -Description 'Loaded source listing' -Condition {
        $f = Get-PickerItem 'ファイル: MainPage.xaml.cs'
        if ($f) { return $f }
        Get-PickerItem '次のファイル一覧'
    }
    $nextPage = $entry.Current.Name -eq '次のファイル一覧'
    Click-VisibleButton $entry
    if ($nextPage) { Use-PickerItem 'ファイル: MainPage.xaml.cs' }
    Set-PickerInput '選択したファイルの範囲' 'lines=7'
    Use-PickerItem '選択した範囲をプレビュー'
    Assert-PreviewText @('public MainPage()') @()
    if ([IO.File]::ReadAllText($pickedDoc) -cne $baseText) { throw 'Selection preview changed the original document.' }
    Use-PickerItem '文書末尾に引用を保存'
    $fixed = "include::https://raw.githubusercontent.com/ssaattww/AsciiBlazor/$known/src/AsciiBlazor/MainPage.xaml.cs[lines=7]"
    # The app opens an exclusive append stream. Wait for its actual completion
    # notification before reading, so this test does not contend on that file.
    $result=Wait-Until -Description 'Picker append result' -Condition {
        if (Find-VisibleName '文書に追記できません。ファイルの場所と書き込み権限を確認してください。') { return 'failure' }
        if (Find-VisibleName '固定した引用を文書末尾に保存しました。') { return 'success' }
    }
    if ($result -ne 'success') { throw 'Picker append reported a file write failure.' }
    $expected=$baseText+[string]::Join([char]10,[string[]]@('','','[source]','----',$fixed,'----',''))
    if ([IO.File]::ReadAllText($pickedDoc) -cne $expected) { throw 'Picker saved the wrong source or fixed reference.' }
    Use-FilePicker $second
    Assert-PreviewText @('二件目の段落。') @('public MainPage()')
    Use-FilePicker $pickedDoc
    Assert-PreviewText @('public MainPage()') @()
    Write-Host 'PASS: selected repository, commit, nested file and range in registered GitHub UI, previewed, saved and reopened.'
    # Export the just-created and reopened GUI quote, not a substitute handwritten include.
    Open-MenuCommand "ファイル" "HTML として保存"
    $pickedHtml = [IO.Path]::ChangeExtension($pickedDoc,'.html')
    Set-PickerInput 'HTML の保存先' $pickedHtml
    Use-PickerItem 'この場所に HTML を保存'
    $null = Wait-Until -Description 'Export reopened GUI-selected GitHub quote' -Condition { Find-RevealedName 'プレビューを HTML に保存しました。' }
    if ([IO.File]::ReadAllText($pickedHtml) -notmatch '<span class="tok-keyword">public</span> MainPage\(\)') { throw 'Pinned GUI quote did not use C# highlighting.' }
    # Public, synthetic document: normal UI controls create the file that Edge opens.
    $exportDoc = Join-Path $fixtures.FullName 'export.adoc'
    Copy-Item (Join-Path $images 'first/figures') $fixtures.FullName -Recurse
    Copy-Item (Join-Path $quotes 'a/src/Example.cs') $fixtures.FullName
    $manifest = "= 書き出しの確認`n:imagesdir: figures`n`n保存した本文。`n`n"
    $manifest += "image:mark.svg[赤い印] image:plan.dio.svg[縦長の図] image:tile.png[共通のタイル] image:photo.jpg[写真]`n`n"
    $manifest += "[source,highlight=1]`n----`ninclude::Example.cs[tag=example]`n----`n`n[source]`n----`ninclude::${historical}[lines=20]`n----`n"
    $manifest += "`n[source]`n----`ninclude::${historical}?token=fixture_redaction_canary[lines=20]`n----`n"
    $manifest += ("`nスクロール確認の段落。`n" * 36) + "`nスクロール確認の末尾。`n"
    [IO.File]::WriteAllText($exportDoc, $manifest)
    $sourceHash = (Get-FileHash -LiteralPath $exportDoc).Hash
    $savedHtml = [IO.Path]::ChangeExtension($exportDoc, '.html')
    function Assert-PreviewFillsWindow([string]$Layout, [string]$FrameTitle = '文書のプレビュー', [switch]$WithFolderList) {
        $measured = Wait-Until -Description "Preview fills the client area: $Layout" -Condition {
            $process.Refresh()
            if ($process.MainWindowHandle -ne $AppHandle) { throw 'Unexpected app window before measuring.' }
            if ($ExportEvidencePath) {
                $foreground = [AppSmokeInput]::GetForegroundWindow()
                if ($foreground -ne $AppHandle) {
                    $requested = [AppSmokeInput]::SetForegroundWindow($AppHandle)
                    $foreground = [AppSmokeInput]::GetForegroundWindow()
                    Write-Host "$Layout evidence activation: expected=$AppHandle foreground=$foreground requested=$requested."
                    if ($foreground -ne $AppHandle) { return }
                }
            }
            $frame = Find-VisibleName $FrameTitle
            if (!$frame -or $frame.Current.ControlType -ne [System.Windows.Automation.ControlType]::Document) { return }
            $client = [AppSmokeInput+RECT]::new()
            $point = [AppSmokeInput+POINT]::new()
            if (![AppSmokeInput]::GetClientRect($AppHandle, [ref]$client) -or
                ![AppSmokeInput]::ClientToScreen($AppHandle, [ref]$point)) { throw 'Cannot measure owned client area.' }
            $width = $client.Right - $client.Left
            $height = $client.Bottom - $client.Top
            $bounds = $frame.Current.BoundingRectangle
            $scale = [AppSmokeInput]::GetDpiForWindow($AppHandle) / 96.0
            $left = $bounds.Left - $point.X; $right = $point.X + $width - $bounds.Right
            $top = $bounds.Top - $point.Y; $bottom = $point.Y + $height - $bounds.Bottom
            Write-Host "$Layout client=$width x $height, preview=$($bounds.Width) x $($bounds.Height), margins L=$left R=$right T=$top B=$bottom."
            $listWidth = 0
            if ($WithFolderList) {
                $list = Find-VisibleName 'フォルダ一覧'
                if (!$list -or $list.Current.BoundingRectangle.Width -le 0) { return }
                $listWidth = $list.Current.BoundingRectangle.Width
            }
            if ($bounds.Width -ge 0.97 * ($width - $listWidth) -and $bounds.Height -ge 0.75 * $height -and
                [Math]::Abs($left - $listWidth) -le 24 * $scale -and [Math]::Abs($right) -le 24 * $scale -and
                $top -ge -4 * $scale -and $top -le 140 * $scale -and [Math]::Abs($bottom) -le 24 * $scale) {
                if ($ExportEvidencePath -and [AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { return }
                [pscustomobject]@{ Width = $width; Height = $height; Left = $point.X; Top = $point.Y }
            }
        }
        if ($ExportEvidencePath) {
            # This fixture contains only public and synthetic content. Capture only the
            # owned app's client area once the expected dimensions have been observed.
            Add-Type -AssemblyName System.Drawing
            $dir = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
            $null = [IO.Directory]::CreateDirectory($dir)
            $bitmap = [Drawing.Bitmap]::new([int]$measured.Width, [int]$measured.Height)
            $graphics = [Drawing.Graphics]::FromImage($bitmap)
            try {
                if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw "${Layout}: evidence capture lost the app foreground before copying." }
                $graphics.CopyFromScreen([int]$measured.Left, [int]$measured.Top, 0, 0, $bitmap.Size)
                if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw "${Layout}: evidence capture lost the app foreground during copying." }
                $bitmap.Save((Join-Path $dir "$Layout.png"), [Drawing.Imaging.ImageFormat]::Png)
            } finally {
                $graphics.Dispose()
                $bitmap.Dispose()
            }
        }
        return $measured
    }
    $process.Refresh()
    if ($process.MainWindowHandle -ne $AppHandle) { throw 'Unexpected app window before resizing.' }
    $null = [AppSmokeInput]::ShowWindow($AppHandle, 9)
    $work = [System.Windows.Forms.Screen]::FromHandle($AppHandle).WorkingArea
    $narrowWidth = [int][Math]::Min(900, $work.Width * 0.75)
    $shortHeight = [int][Math]::Min(650, $work.Height * 0.75)
    if (![AppSmokeInput]::MoveWindow($AppHandle, $work.Left, $work.Top, $narrowWidth, $shortHeight, $true)) { throw 'Cannot resize owned app.' }
    Use-FilePicker $exportDoc
    Assert-PreviewText @('保存した本文。', 'SINGLE-TAG-VISIBLE', $oldLine) @('OMIT-', 'FIRST-TAG-VISIBLE')
    $normal = Assert-PreviewFillsWindow 'windowed'
    $beforeMenu = (Find-VisibleName "文書のプレビュー").Current.BoundingRectangle
    $fileMenu = Find-VisibleName "ファイル"
    Click-VisibleButton $fileMenu -Pointer
    $null = Wait-Until -Description "File dropdown displayed" -Condition { Find-VisibleName "文書を開く" }
    $null = Assert-PreviewFillsWindow "menu-open"
    $afterMenu = (Find-VisibleName "文書のプレビュー").Current.BoundingRectangle
    if ($beforeMenu -ne $afterMenu) { throw "Opening menu resized the document." }
    # Physical click focuses the heading. Tab enters its first command.
    Send-OwnedMenuKey "{TAB}"
    Send-OwnedMenuKey "{ESC}"
    $null = Wait-Until -Description "File dropdown closed" -Condition { -not (Find-VisibleName "文書を開く") }
    # Only a Space on the returned heading can reopen this particular menu.
    Send-OwnedMenuKey " "
    $null = Wait-Until -Description "Space reopens the focused file menu" -Condition { Find-VisibleName "文書を開く" }
    Send-OwnedMenuKey "{ESC}"
    $null = Wait-Until -Description "File menu closed after keyboard reopen" -Condition { -not (Find-VisibleName "文書を開く") }
    Assert-PreviewText @("保存した本文。", "SINGLE-TAG-VISIBLE", $oldLine) @("OMIT-")
    Write-Host "PASS: popup does not resize preview; Escape closes it and returns focus."
    # At a width close to a snapped Windows app, prove the full menu remains reachable.
    $compactWidth = [int][Math]::Min(440, $work.Width * 0.50)
    if (![AppSmokeInput]::MoveWindow($AppHandle, $work.Left, $work.Top, $compactWidth, $shortHeight, $true)) { throw 'Cannot resize owned app to compact width.' }
    $compact = Assert-PreviewFillsWindow 'compact'
    if ($compact.Width -ge $normal.Width - 80) { throw 'Compact and normal windows have the same effective size.' }
    Click-VisibleButton (Find-VisibleName '設定') -Pointer
    Send-OwnedMenuKey '{DOWN}'
    Send-OwnedMenuKey '{TAB}'
    function Save-CompactMenuEvidence([string]$Stage) {
        $foreground = [AppSmokeInput]::GetForegroundWindow()
        Write-Host "$($Stage): foreground=$foreground expected=$AppHandle nativeFocus=$([AppSmokeInput]::ForegroundFocus())"
        if ($foreground -ne $AppHandle) { Write-Host "$($Stage): app no longer foreground; screen capture skipped."; return }
        try {
            $item = Find-VisibleName '文書の表示設定'
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($item) { Write-Host "$($Stage): target=$($item.Current.Name) pid=$($item.Current.ProcessId) HasKeyboardFocus=$($item.Current.HasKeyboardFocus) bounds=$($item.Current.BoundingRectangle)" }
            else { Write-Host "$($Stage): target menu item not visible." }
            if ($focused) { Write-Host "$($Stage): focused=$($focused.Current.Name) pid=$($focused.Current.ProcessId) HasKeyboardFocus=$($focused.Current.HasKeyboardFocus)" }
            else { Write-Host "$($Stage): no UIA focused element." }
            if ($item -and $focused) { Write-Host "$($Stage): Automation.Compare=$([System.Windows.Automation.Automation]::Compare($item,$focused))" }
        } catch { Write-Host "$($Stage): UIA focus diagnostic unavailable: $($_.Exception.Message)" }
        if (!$ExportEvidencePath -or [AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { return }
        $dir = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
        $bitmap = [Drawing.Bitmap]::new([int]$compact.Width, [int]$compact.Height)
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try {
            if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw "$($Stage): evidence capture lost app foreground before copying." }
            $graphics.CopyFromScreen([int]$compact.Left, [int]$compact.Top, 0, 0, $bitmap.Size)
            if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw "$($Stage): evidence capture lost app foreground during copying." }
            $bitmap.Save((Join-Path $dir "$Stage.png"), [Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $bitmap.Dispose() }
    }
    Save-CompactMenuEvidence 'compact-settings-tab'
    $appearanceItem = Find-VisibleName '文書の表示設定'
    if (!$appearanceItem) { throw 'Appearance command missing after Tab.' }
    if ($appearanceItem.Current.BoundingRectangle.Left -lt $compact.Left -or $appearanceItem.Current.BoundingRectangle.Right -gt $compact.Left + $compact.Width) { throw 'Appearance command clipped horizontally.' }
    # The activated command proves keyboard focus; UIA may report a different provider root.
    try {
        Send-OwnedMenuKey '{ENTER}'
        $null = Wait-Until -Description 'Enter opened actual appearance settings after Tab' -Condition {
            Get-PickerItem '既定の CSS' $true
        }
    } finally { Save-CompactMenuEvidence 'compact-settings-enter' }
    $closeAppearance = Wait-Until -Description 'Appearance panel close button' -Condition { Get-PickerItem 'パネルを閉じる' }
    Click-VisibleButton $closeAppearance -Pointer
    $null = Wait-Until -Description 'Appearance settings closed' -Condition { !(Find-VisibleName '既定の CSS') }
    Click-VisibleButton (Find-VisibleName '設定') -Pointer
    Send-OwnedMenuKey '{DOWN}'
    Send-OwnedMenuKey '{TAB}'
    Send-OwnedMenuKey '{TAB}'
    $null = Wait-Until -Description 'Tab left settings and dismissed its commands' -Condition { !(Find-VisibleName '引用元の設定') }
    Send-OwnedMenuKey ' '
    $helpItem = Wait-Until -Description 'Tab reached next heading: Help' -Condition { Find-VisibleName 'AsciiBlazor について' }
    $itemBounds = $helpItem.Current.BoundingRectangle
    if ($itemBounds.Left -lt $compact.Left -or $itemBounds.Right -gt $compact.Left + $compact.Width) { throw 'Help command clipped horizontally.' }
    $null = Assert-PreviewFillsWindow 'compact-menu'
    Send-OwnedMenuKey '{LEFT}'
    $null = Wait-Until -Description 'Left switched directly from Help to Settings' -Condition { Find-VisibleName '引用元の設定' }
    Send-OwnedMenuKey '{DOWN}'
    Send-OwnedMenuKey '{ENTER}'
    $null = Wait-Until -Description 'Selected settings command opens the registered provider' -Condition { Find-VisibleName 'GitHub 認証設定' }
    Click-VisibleButton (Find-VisibleName 'パネルを閉じる')
    $barBounds = (Find-VisibleName 'ファイル').Current.BoundingRectangle
    $last = Wait-Until -Description 'Scroll to final paragraph inside the document' -Condition { Find-RevealedName 'スクロール確認の末尾。' -PreviewOnly $true }
    $frameBounds = (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    if ($last.Current.BoundingRectangle.Bottom -gt $frameBounds.Bottom + 2 -or $last.Current.BoundingRectangle.Top -lt $frameBounds.Top - 2) { throw 'Document tail is not within the visible frame.' }
    if ((Find-VisibleName 'ファイル').Current.BoundingRectangle -ne $barBounds) { throw 'Scrolling document moved its menu bar.' }
    $null = Wait-Until -Description 'Return to top of document' -Condition { Find-RevealedName '保存した本文。' -PreviewOnly $true }
    Write-Host 'PASS: compact menu stays in the client area, supports keyboard commands, and stays fixed when scrolling.'
    Click-VisibleButton (Find-VisibleName '挿入') -Pointer
    foreach ($name in @('表','画像','見出し','箇条書き','番号付きリスト','コードブロック','引用','コード引用')) {
        $item = Wait-Until -Description "Compact insertion command: $name" -Condition { Find-VisibleName $name }
        $bounds = $item.Current.BoundingRectangle
        if ($bounds.Left -lt $compact.Left -or $bounds.Right -gt $compact.Left + $compact.Width) { throw "Insertion command clipped: $name" }
    }
    $null = Assert-PreviewFillsWindow 'compact-insertions'
    Send-OwnedMenuKey '{ESC}'
    $null = Wait-Until -Description 'Insertion menu closed' -Condition { !(Find-VisibleName 'コード引用') }

    $null = [AppSmokeInput]::ShowWindow($AppHandle, 3)
    $null = Wait-Until -Description 'Owned app maximized' -Condition { [AppSmokeInput]::IsZoomed($AppHandle) }
    $maximized = Assert-PreviewFillsWindow 'maximized'
    if ($maximized.Width -lt $normal.Width + 100 -or $maximized.Height -lt $normal.Height + 60) { throw 'Layout checks did not exercise distinct window sizes.' }
    Assert-PaintedImage '赤い印' 30 10
    Open-MenuCommand "ファイル" "HTML として保存"
    if ((Get-PreviewText).Contains("非公開リポジトリのコードが含まれる可能性")) { throw "Anonymous public quote incorrectly flagged." }
    Use-PickerItem '保存を取り消す'
    $null = Wait-Until -Description 'HTML cancel visible' -Condition { Find-RevealedName 'HTML の保存を取り消しました。' }
    if (Test-Path -LiteralPath $savedHtml) { throw 'Cancel created an HTML file.' }
    Open-MenuCommand "ファイル" "HTML として保存"
    if ((Get-PreviewText).Contains("非公開リポジトリのコードが含まれる可能性")) { throw "Anonymous public quote incorrectly flagged." }
    Set-PickerInput 'HTML の保存先' $exportDoc
    Use-PickerItem 'この場所に HTML を保存'
    $null = Wait-Until -Description 'Rejected source path visible' -Condition { Find-RevealedName '保存先はローカルの絶対パスで、拡張子 .html を指定してください。' }
    if ((Get-FileHash -LiteralPath $exportDoc).Hash -ne $sourceHash) { throw 'Refusal modified the source.' }
    Set-PickerInput 'HTML の保存先' $savedHtml
    Use-PickerItem 'この場所に HTML を保存'
    $null = Wait-Until -Description 'HTML saved status visible' -Condition { Find-RevealedName 'プレビューを HTML に保存しました。' }
    if ((Get-FileHash -LiteralPath $exportDoc).Hash -ne $sourceHash) { throw 'Export changed the source.' }
    if ($ExportEvidencePath) {
        $evidence = [IO.Path]::GetFullPath($ExportEvidencePath)
        $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($evidence))
        [IO.File]::Copy($savedHtml, $evidence, $true)
    }
    Write-Host 'PASS: exported the displayed public document; cancel and refused source path preserved the original.'

    # Real source entry, preview, native save, external conflict and dirty navigation.
    # Exercise the native folder picker, then navigate by relative path in the real app.
    $workspace = Join-Path $fixtures.FullName 'workspace'
    Copy-Item -LiteralPath $images -Destination $workspace -Recurse
    $a = Join-Path $workspace 'first/images.adoc'
    $b = Join-Path $workspace 'second/images.adoc'
    $bad = Join-Path $workspace 'second/unavailable.adoc'
    [IO.File]::WriteAllText($bad, '= disposable fixture')
    [IO.File]::WriteAllBytes((Join-Path $workspace 'second/broken.png'), [Convert]::FromBase64String('iVBORw0KGgo='))
    [IO.File]::WriteAllBytes((Join-Path $workspace 'second/broken.jpg'), [Convert]::FromBase64String('/9j/'))
    $aStart = [IO.File]::ReadAllText($a)
    $aHash = (Get-FileHash -LiteralPath $a).Hash
    $bHash = (Get-FileHash -LiteralPath $b).Hash
    $sourceA = $aStart.Replace(("{0}{1}" -f [char]13,[char]10),[string][char]10)
    $editedA = $sourceA.Replace('画像を含む文書','編集したフォルダ文書')
    $sourceB = [IO.File]::ReadAllText($b).Replace(("{0}{1}" -f [char]13,[char]10),[string][char]10)
    function Assert-SourceBuffer([string]$Expected) {
        $null = Wait-Until -Description 'Active source and unsaved contents' -Condition {
            $field = Get-PickerItem 'AsciiDoc ソース' $true
            $field -and $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq $Expected
        }
    }

    Open-MenuCommand 'ファイル' 'フォルダを開く'
    Use-FilePicker $workspace -AlreadyRequested -Folder
    Use-PickerItem 'first'
    Use-PickerItem 'first/images.adoc'
    Assert-PreviewText @('画像を含む文書') @('別のフォルダの文書')
    Assert-PaintedImage '共通のタイル' 24 12
    $null = Assert-PreviewFillsWindow 'folder-workspace' -WithFolderList
    Use-PickerItem '一覧を折りたたむ'
    if (Get-PickerItem 'first/images.adoc') { throw 'Collapsed file list is still visible.' }
    Use-PickerItem '一覧を展開'
    Open-MenuCommand '表示' 'ソース表示'
    Set-PickerInput 'AsciiDoc ソース' $editedA

    Open-MenuCommand 'ファイル' 'フォルダを開く'
    Use-FilePicker '' -AlreadyRequested -Folder
    $null = Wait-Until -Description 'Folder selection canceled' -Condition { Find-RevealedName 'フォルダの選択を取り消しました。' }
    Assert-SourceBuffer $editedA
    Use-PickerItem '上の階層へ'
    Use-PickerItem 'second'
    Use-PickerItem 'second/images.adoc'
    Use-PickerItem '開くのを取り消す'
    Assert-SourceBuffer $editedA
    if ((Get-FileHash -LiteralPath $a).Hash -ne $aHash) { throw 'Folder navigation wrote unsaved A.' }

    foreach ($damagedImage in @('second/broken.png','second/broken.jpg')) {
        Use-PickerItem $damagedImage
        Use-PickerItem '変更を破棄して開く'
        $null = Wait-Until -Description 'Undecodable image reported before abandoning A' -Condition { Find-RevealedName '画像の内容を表示できません。' }
        Assert-SourceBuffer $editedA
        $null = Wait-Until -Description 'Original document remains dirty' -Condition {
            foreach ($root in @(Get-AppRoots)) {
                $label = Find-DialogControl $root ([System.Windows.Automation.AutomationElement]::ClassNameProperty) 'document-name'
                if (!$label -or $label.Current.IsOffscreen) { continue }
                $name = Find-DialogControl $label ([System.Windows.Automation.AutomationElement]::NameProperty) 'first/images.adoc'
                $marker = Find-DialogControl $label ([System.Windows.Automation.AutomationElement]::NameProperty) ' *'
                if ($name -and $marker -and !$name.Current.IsOffscreen -and !$marker.Current.IsOffscreen) { return $true }
            }
        }
        if ((Get-FileHash -LiteralPath $a).Hash -ne $aHash) { throw 'Failed image navigation changed the saved file.' }
    }
    # A stale list item is a real read failure; discarding here must keep the old buffer.
    [IO.File]::Delete($bad)
    Use-PickerItem 'second/unavailable.adoc'
    Use-PickerItem '変更を破棄して開く'
    $null = Wait-Until -Description 'Unreadable folder entry reported' -Condition { Find-RevealedName '文書を開けませんでした。ファイルの場所と読み取り権限を確認してください。' }
    Assert-SourceBuffer $editedA

    Use-PickerItem 'second/images.adoc'
    Use-PickerItem '保存して開く'
    Assert-PreviewText @('別のフォルダの文書') @('編集したフォルダ文書')
    Assert-PaintedImage '共通のタイル' 10 25
    if ([IO.File]::ReadAllText($a) -cne $aStart.Replace('画像を含む文書','編集したフォルダ文書') -or
        (Get-FileHash -LiteralPath $b).Hash -ne $bHash) { throw 'Save targeted the wrong folder document or changed unrelated text.' }
    Open-MenuCommand '表示' 'ソース表示'
    Assert-SourceBuffer $sourceB
    Set-PickerInput 'AsciiDoc ソース' ($sourceB + 'この下書きは破棄')
    Use-PickerItem '上の階層へ'
    Use-PickerItem 'first'
    Use-PickerItem 'first/images.adoc'
    Use-PickerItem '変更を破棄して開く'
    Assert-PreviewText @('編集したフォルダ文書') @('この下書きは破棄')
    Assert-PaintedImage '共通のタイル' 24 12
    Use-PickerItem 'first/figures'
    Use-PickerItem 'first/figures/tile.png'
    Assert-PaintedImage 'tile.png' 24 12
    Click-VisibleButton (Wait-PickerButton 'ファイル')
    $null = Wait-Until -Description 'Image cannot be saved as an edited document' -Condition {
        $button = Find-VisibleName '文書を保存'
        $button -and !$button.Current.IsEnabled
    }
    Click-VisibleButton (Wait-PickerButton 'ファイル')
    Use-PickerItem '上の階層へ'
    Use-PickerItem '上の階層へ'
    Use-PickerItem 'second'
    Use-PickerItem 'second/images.adoc'
    Assert-PreviewText @('別のフォルダの文書') @('編集したフォルダ文書','この下書きは破棄')
    if ((Get-FileHash -LiteralPath $b).Hash -ne $bHash) { throw 'Discard or image navigation changed B.' }
    Use-PickerItem '一覧を折りたたむ'
    Write-Host 'PASS: native folder picker, relative same-name document and image identity, canceled folder and dirty navigation, failed open, save/discard/reopen, read-only image and collapsible list.'

    $sourceDoc = Join-Path $fixtures.FullName 'editable.adoc'
    $originalSource = "= ソース編集の確認`r`n`r`n元の本文。`r`n"
    $withBom = [Text.UTF8Encoding]::new($true)
    [IO.File]::WriteAllText($sourceDoc, $originalSource, $withBom)
    $originalHash = (Get-FileHash -LiteralPath $sourceDoc).Hash
    Use-FilePicker $sourceDoc
    Open-MenuCommand '表示' 'ソース表示'
    $normalized = $originalSource.Replace("`r`n", "`n")
    $edited = $normalized.Replace('元の本文。', '編集した本文。')
    Set-PickerInput 'AsciiDoc ソース' $edited
    if ((Get-FileHash -LiteralPath $sourceDoc).Hash -ne $originalHash) { throw 'Input modified the file before save.' }
    Open-MenuCommand '表示' '文書のプレビュー'
    Assert-PreviewText @('編集した本文。') @('元の本文。')
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'Source saved' -Condition { Find-RevealedName '文書を保存しました。' }
    $expectedBytes = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes($edited.Replace("`n", "`r`n")))
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($sourceDoc)) -cne [Convert]::ToBase64String($expectedBytes)) { throw 'Saved source lost BOM or CRLF, or changed unexpected text.' }
    Use-FilePicker $second
    Use-FilePicker $sourceDoc
    Assert-PreviewText @('編集した本文。') @('元の本文。')
    Open-MenuCommand '表示' 'ソース表示'
    $dirty = $edited.Replace('編集した本文。', '未保存の本文。')
    Set-PickerInput 'AsciiDoc ソース' $dirty
    Open-MenuCommand 'ファイル' '文書を開く'
    Use-PickerItem '開くのを取り消す'
    $edit = Wait-Until -Description 'Unsaved source remains' -Condition { Get-PickerItem 'AsciiDoc ソース' $true }
    if ($edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $dirty) { throw 'Cancel lost source changes.' }
    Open-MenuCommand 'ファイル' '文書を開く'
    Use-PickerItem '変更を破棄して開く'
    Use-FilePicker '' -AlreadyRequested
    $edit = Wait-Until -Description 'Unsaved source remains after picker cancellation' -Condition { Get-PickerItem 'AsciiDoc ソース' $true }
    if ($edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $dirty) { throw 'Picker cancellation lost source changes.' }
    [IO.File]::WriteAllText($sourceDoc, '= 外部変更', $withBom)
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'External edit conflict' -Condition { Find-RevealedName '文書が外部で変更されました。編集内容を保持しています。別途内容を確認してください。' }
    if ([IO.File]::ReadAllText($sourceDoc) -cne '= 外部変更') { throw 'External edit overwritten.' }
    $edit = Wait-Until -Description 'Edited text remains after conflict' -Condition { Get-PickerItem 'AsciiDoc ソース' $true }
    if ($edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $dirty) { throw 'External conflict lost the editing buffer.' }
    $null = $process.CloseMainWindow()
    $returnToEdit = Wait-Until -Description 'Native unsaved-close confirmation' -Condition { Find-VisibleName '編集に戻る' }
    Click-VisibleButton $returnToEdit
    $edit = Wait-Until -Description 'Editing continued after closing cancellation' -Condition { Get-PickerItem 'AsciiDoc ソース' $true }
    if ($edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $dirty) { throw 'Closing cancellation lost the editing buffer.' }
    Open-MenuCommand 'ファイル' '文書を開く'
    Use-PickerItem '変更を破棄して開く'
    Use-FilePicker $second -AlreadyRequested
    Assert-PreviewText @('二件目の段落。') @('未保存の本文。')
    if ([IO.File]::ReadAllText($sourceDoc) -cne '= 外部変更') { throw 'Discard overwrote external source.' }
    Write-Host 'PASS: actual source editing, preview, BOM/CRLF-preserving save and reopen, canceled navigation/close, external conflict and discard.'

    # Drive the rendered heading and paragraph, not the separate source editor.
    function Edit-RenderedLine([string]$Name,[string]$Keys) {
        $item = Wait-Until -Description $Name -Condition { Get-PickerItem $Name $true }
        Click-VisibleButton $item -Pointer
        Send-OwnedMenuKey '^a'
        Send-OwnedMenuKey $Keys
    }
    # Open the file, click text in the document, and split at the caret without an edit/insert command.
    $syntaxPath = Join-Path $fixtures.FullName 'element-syntax.adoc'
    $syntaxOriginal = "= Heading`r`n`r`nLeftRight`n`nAfter"
    [IO.File]::WriteAllText($syntaxPath, $syntaxOriginal, $withBom)
    Use-FilePicker $syntaxPath
    Assert-PreviewText @('Heading','LeftRight') @()
    $detected=$false
    try { Assert-PreviewText @('Heading','LeftRight') @('LeftRight') }
    catch {
        if ($_.Exception.Message -ne 'Unexpected quoted content in the app: LeftRight') { throw }
        $detected=$true
    }
    if (!$detected) { throw 'The real contiguous LeftRight positive control was not rejected.' }
    # The Windows provider can mark partly clipped text visible. Compare the
    # full glyph box to the actual preview/client area before physical input.
    function Find-PaintedListText([string]$Label,[string]$Expected) {
        $frame = Find-VisibleName '文書のプレビュー'
        $group = Find-RevealedName $Label ([System.Windows.Automation.ControlType]::Group) $true
        if (!$frame -or !$group) { return }
        $textNode = Find-DialogControl $group ([System.Windows.Automation.AutomationElement]::NameProperty) $Expected
        if (!$textNode -or $textNode.Current.ControlType -ne [System.Windows.Automation.ControlType]::Text) { return }
        $client = [AppSmokeInput+RECT]::new()
        $origin = [AppSmokeInput+POINT]::new()
        if (![AppSmokeInput]::GetClientRect($AppHandle,[ref]$client) -or ![AppSmokeInput]::ClientToScreen($AppHandle,[ref]$origin)) {
            throw 'Could not measure the app client area.'
        }
        $area = [System.Windows.Rect]::new($origin.X,$origin.Y,$client.Right-$client.Left,$client.Bottom-$client.Top)
        $work = [Windows.Forms.Screen]::FromHandle($AppHandle).WorkingArea
        $workRect = [System.Windows.Rect]::new($work.Left,$work.Top,$work.Width,$work.Height)
        $area.Intersect($workRect)
        $area.Intersect($frame.Current.BoundingRectangle)
        $area.Inflate(-1,-1)
        $glyph = $textNode.Current.BoundingRectangle
        if ($area.IsEmpty -or $glyph.IsEmpty) { return }
        Write-Host "List $Label / $Expected : text=$glyph, visible preview=$area"
        if ($glyph.Bottom -gt $area.Bottom) { Scroll-OwnedPreview; return }
        if ($glyph.Top -lt $area.Top) { Scroll-OwnedPreview -Up; return }
        if (!$textNode.Current.IsOffscreen -and $area.Contains($glyph)) { return $textNode }
    }
    function Read-ListEditor([string]$Label,[switch]$RequireKeyboardFocus) {
        # The whole-entry textarea belongs to the app Razor host, not the iframe document.
        foreach ($root in @(Get-AppRoots)) {
            $entry=Find-DialogControl $root ([System.Windows.Automation.AutomationElement]::NameProperty) ("${Label}の AsciiDoc 構文")
            if ($entry -and !$entry.Current.IsOffscreen -and $entry.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and
                (!$RequireKeyboardFocus -or $entry.Current.HasKeyboardFocus)) {
                return $entry.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.Replace("`r`n","`n")
            }
        }
        foreach ($root in @(Get-PreviewRoots)) {
            $g=Find-DialogControl $root ([System.Windows.Automation.AutomationElement]::NameProperty) $Label
            if (!$g) { continue }
            $field=Find-DialogControl $g ([System.Windows.Automation.AutomationElement]::NameProperty) '要素の AsciiDoc 構文'
            if ($field -and !$field.Current.IsOffscreen -and $field.Current.ControlType -eq [System.Windows.Automation.ControlType]::Edit -and
                (!$RequireKeyboardFocus -or $field.Current.HasKeyboardFocus)) {
                return $field.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
            }
        }
    }
    function Select-LiveLine([string]$Label,[string]$Expected = '',[switch]$RenderedText,[string]$Raw=$Expected) {
        $item=Wait-Until -Description $Label -Condition {
            if ($RenderedText) { Find-PaintedListText $Label $Expected }
            else { Find-RevealedName $Label ([System.Windows.Automation.ControlType]::Group) $true }
        }
        Click-VisibleButton $item -Pointer
        $null=Wait-Until -Description "Inline source focused in $Label" -Condition {
            $value=Read-ListEditor $Label
            return $null -ne $value -and (!$Raw -or $value -ceq $Raw)
        }
    }
    Select-LiveLine '段落 3 行目'
    Send-OwnedMenuKey '{HOME}{RIGHT 4}{ENTER}'
    Send-OwnedMenuKey '^2'
    Send-OwnedMenuKey '{END}!'
    Select-LiveLine '見出し 1 行目'
    $raw = Get-PickerItem '要素の AsciiDoc 構文' $true
    if ($raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne '= Heading') { throw 'Live title lost its markup.' }
    $null=Assert-PreviewFillsWindow 'document-element-syntax' '文書のプレビュー'
    if ([IO.File]::ReadAllText($syntaxPath) -cne $syntaxOriginal) { throw 'Typing saved without a save command.' }
    Open-MenuCommand 'ファイル' '文書を保存'
    $expectedSyntax = "= Heading`r`n`r`nLeft`r`n`r`n== Right!`n`nAfter"
    $bytes = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes($expectedSyntax))
    $null = Wait-Until -Description 'Caret edits preserved unchanged bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($syntaxPath)) -ceq [Convert]::ToBase64String($bytes)
    }
    Use-FilePicker $syntaxPath
    Assert-PreviewText @('Heading','Left','Right!','After') @('LeftRight')
    Open-MenuCommand 'ファイル' 'HTML として保存'
    $syntaxHtml = Join-Path $fixtures.FullName 'element-syntax-export.html'
    Set-PickerInput 'HTML の保存先' $syntaxHtml
    Use-PickerItem 'この場所に HTML を保存'
    $null = Wait-Until -Description 'Reopened HTML contains a real heading and no live controls' -Condition {
        if (!(Test-Path -LiteralPath $syntaxHtml)) {return $false}
        $rendered=[IO.File]::ReadAllText($syntaxHtml)
        $rendered -match '<h2>Right!</h2>' -and $rendered -notmatch 'live-input|data-live|textarea'
    }
    # An auxiliary panel is not an editing mode: closing it must return directly to the document.
    Open-MenuCommand 'ファイル' 'HTML として保存'
    Use-PickerItem '保存を取り消す'
    Select-LiveLine '見出し 1 行目'
    Send-OwnedMenuKey '{END}a^s'
    $null = Wait-Until -Description 'Continued writing directly after canceled export' -Condition {
        [IO.File]::ReadAllText($syntaxPath).StartsWith('= Headinga')
    }
    Open-MenuCommand '挿入' 'コード引用'
    Use-PickerItem 'パネルを閉じる'
    Select-LiveLine '見出し 1 行目'
    Send-OwnedMenuKey '{END}b^s'
    $null = Wait-Until -Description 'Continued writing directly after canceled quote' -Condition {
        [IO.File]::ReadAllText($syntaxPath).StartsWith('= Headingab')
    }
    Write-Host 'PASS: on-open editing, caret split, heading shortcut, blur, unchanged neighbors, BOM, save, reopen and safe export.'

    # Click the actual rendered labels (including nested ones), then save/reopen with the production app.
    $listPath = Join-Path $fixtures.FullName 'list-inline.adoc'
    $sample = [IO.File]::ReadAllLines((Join-Path $PSScriptRoot '../samples/element-catalog/element-catalog.adoc'))
    $listLines = @($sample[54..79]) + @('', '//', '', '* Same', '** Same', '*** Same', '* Same', '** = Title-like', '** . Bullet-like')
    function Join-TestList($rows) {
        $buffer = [Text.StringBuilder]::new()
        for ($i=0; $i -lt $rows.Count; $i++) {
            if ($i) { [void]$buffer.Append($(if ($i % 2) { "`r`n" } else { "`n" })) }
            [void]$buffer.Append($rows[$i])
        }
        return $buffer.ToString()
    }
    [IO.File]::WriteAllText($listPath,(Join-TestList $listLines),$withBom)
    Use-FilePicker $listPath
    $cases = @(
        @(3,1,'観測開始'), @(4,1,'レンズを拭く'), @(5,1,'照度を確かめる'), @(6,1,'記録'),
        @(8,1,'電源を入れる'), @(11,1,'二回目'), @(13,1,'終了したこと'), @(14,1,'これからすること'),
        @(16,1,'温度'), @(16,2,'摂氏で記録します。'), @(18,2,'起床時に測ります。'),
        @(21,1,'いつ測りますか？'), @(21,2,'毎朝です。'), @(24,1,'継続付き項目'), @(26,1,'項目に属する二つ目の段落です。'),
        @(34,1,'= Title-like'), @(35,1,'. Bullet-like'), @(32,1,'Same')
    )
    foreach ($case in $cases) {
        $line,$part,$before = $case
        $label = "項目本文 $line 行目 $part 番目"
        $row=$listLines[$line-1]
        $delimiter=[regex]::Match($row,'(?::{2,4}|;;)(?=\s)').Value
        $raw=if($line -eq 26){"+`n"+$row}else{$row}
        $visible=if($row -match '^\* \[[xX*]\] '){'✓ '+$before}elseif($row -match '^\* \[ \] '){'❏ '+$before}else{$before}
        Select-LiveLine $label $visible -RenderedText -Raw $raw
        # Focus evidence is the result of real input inside this exact row/part,
        # even across duplicate provider roots. No programmatic value assignment.
        if($delimiter -and $part -eq 1){Send-OwnedMenuKey ('{HOME}{RIGHT '+$before.Length+'}X')}else{Send-OwnedMenuKey '{END}X'}
        $after=$raw.Replace($before,$before+'X')
        $null = Wait-Until -Description "Physical input reached $label" -Condition { (Read-ListEditor $label) -ceq $after }
        Write-Host "PASS: real click, focus and keyboard text in $label."
        if ($line -eq 32) {
            if ((Read-ListEditor '項目本文 33 行目 1 番目') -ceq '* SameX') { throw 'Wrong sibling accepted the focus check.' }
            Write-Host 'PASS: the same text in the other row fails the row-specific focus check.'
        }
        $listLines[$line-1] = $listLines[$line-1].Replace($before,${before}+'X')
        if ($delimiter -or $line -eq 26) {
            Send-OwnedMenuKey '{ESC}'
            $null=Wait-Until -Description "Return to preview from $label" -Condition { $null -eq (Read-ListEditor $label) }
        }
    }
    Send-OwnedMenuKey '^z'
    Select-LiveLine '項目本文 32 行目 1 番目' '*** Same'
    Send-OwnedMenuKey '^y'
    Open-MenuCommand 'ファイル' '文書を保存'
    $want = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes((Join-TestList $listLines)))
    $null = Wait-Until -Description 'Only selected list text changed; BOM and each newline survive' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($listPath)) -ceq [Convert]::ToBase64String($want)
    }
    Use-FilePicker $listPath
    Select-LiveLine '項目本文 32 行目 1 番目' 'SameX' -RenderedText -Raw '*** SameX'
    Select-LiveLine '項目本文 33 行目 1 番目' 'Same' -RenderedText -Raw '* Same'
    Write-Host 'PASS: catalog list nesting, numbered/checklist/description/continuation and duplicate labels, undo/redo, exact save and reopen.'

    # Structural keys operate on the real rendered item, not an independent source strip.
    $structurePath=Join-Path $fixtures.FullName 'list-structure.adoc'
    $structureSource="= Lists`r`n`r`n* Parent`r`n** Child`n*** Grandchild`r`n* Sibling`r`n* Last"
    [IO.File]::WriteAllText($structurePath,$structureSource,$withBom)
    Use-FilePicker $structurePath
    $siblingLabel='項目本文 6 行目 1 番目'
    function Get-ListEditorLeft([string]$Label) {
        $g=Find-RevealedName $Label ([System.Windows.Automation.ControlType]::Group) $true
        if ($g) { return $g.Current.BoundingRectangle.Left }
    }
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

    # Enter inserts after the complete attached paragraph.
    $attachedPath=Join-Path $fixtures.FullName 'list-attached.adoc'
    $attachedSource="* Start`r`n+`nKept`r`nsecond line`n* Neighbor"
    [IO.File]::WriteAllText($attachedPath,$attachedSource,$withBom)
    Use-FilePicker $attachedPath
    Select-LiveLine '項目本文 1 行目 1 番目' 'Start' -RenderedText -Raw '* Start'
    Send-OwnedMenuKey '{HOME}{RIGHT 4}{ENTER}'
    $null=Wait-Until -Description 'Split item opens a sibling after its attached paragraph' -Condition {
        (Read-ListEditor '項目本文 5 行目 1 番目') -ceq '* art'
    }
    Open-MenuCommand 'ファイル' '文書を保存'
    $expectedAttached="* St`r`n+`nKept`r`nsecond line`n* art`n* Neighbor"
    $null=Wait-Until -Description 'List continuation and neighboring lines retain exact bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($attachedPath)) -ceq
            [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($expectedAttached)))
    }
    Use-FilePicker $attachedPath
    Select-LiveLine '項目本文 5 行目 1 番目' 'art' -RenderedText -Raw '* art'

    # Two edits before a structural command remain two separate undo steps.
    $separatePath=Join-Path $fixtures.FullName 'list-history-separate.adoc'
    $separateSource="* A`r`n* B"
    [IO.File]::WriteAllText($separatePath,$separateSource,$withBom)
    Use-FilePicker $separatePath
    Select-LiveLine '項目 1 行目' '* A'
    Send-OwnedMenuKey '{END}1'
    Select-LiveLine '項目 2 行目' '* B'
    Send-OwnedMenuKey '{END}2{TAB}'
    $null=Wait-Until -Description 'Two edits before nesting' -Condition {
        (Read-ListEditor '項目本文 2 行目 1 番目') -ceq '** B2'
    }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo nesting retains both separate edits' -Condition {
        (Read-ListEditor '項目 2 行目') -ceq '* B2'
    }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo second text edit' -Condition {
        (Read-ListEditor '項目 2 行目') -ceq '* B'
    }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo first text edit' -Condition {
        (Read-ListEditor '項目 1 行目') -ceq '* A'
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Redo first text edit' -Condition {
        (Read-ListEditor '項目 1 行目') -ceq '* A1'
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Redo second text edit' -Condition {
        (Read-ListEditor '項目 2 行目') -ceq '* B2'
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Redo nesting after both edits' -Condition {
        (Read-ListEditor '項目本文 2 行目 1 番目') -ceq '** B2'
    }
    Open-MenuCommand 'ファイル' '文書を保存'
    $separateExpected="* A1`r`n** B2"
    $null=Wait-Until -Description 'Separate edits and nesting save exact bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($separatePath)) -ceq
            [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($separateExpected)))
    }
    Use-FilePicker $separatePath
    Select-LiveLine '項目本文 2 行目 1 番目' 'B2' -RenderedText -Raw '** B2'

    # Manual tag and text edits retain independent history, even with a distinct list elsewhere.
    $tagHistoryPath=Join-Path $fixtures.FullName 'mixed-tag-history.adoc'
    $tagHistorySource=$structureSource+"`r`n`r`n== Appendix`r`n`r`n- Separate bullet`r`n- Another bullet"
    [IO.File]::WriteAllText($tagHistoryPath,$tagHistorySource,$withBom)
    Use-FilePicker $tagHistoryPath
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '* Sibling'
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

    # A structural remount must hand the following character edit back to the editor.
    $mixedPath=Join-Path $fixtures.FullName 'mixed-list-history.adoc'
    [IO.File]::WriteAllText($mixedPath,$structureSource,$withBom)
    Use-FilePicker $mixedPath
    Select-LiveLine $siblingLabel 'Sibling' -RenderedText -Raw '* Sibling'
    Send-OwnedMenuKey '{TAB}'
    $null=Wait-Until -Description 'Mixed history: indent applied' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
    }
    Send-OwnedMenuKey '{END}X'
    $null=Wait-Until -Description 'Mixed history: local text applied' -Condition { (Read-ListEditor $siblingLabel) -ceq '** SiblingX' }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Mixed history: undo text only' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
    }
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Mixed history: undo indent' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '* Sibling' -and (Get-ListEditorLeft $siblingLabel) -lt ($outerLeft+4)
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Mixed history: redo indent only' -Condition {
        (Read-ListEditor $siblingLabel) -ceq '** Sibling' -and (Get-ListEditorLeft $siblingLabel) -gt ($outerLeft+4)
    }
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Mixed history: redo text in the same item' -Condition { (Read-ListEditor $siblingLabel) -ceq '** SiblingX' }
    Open-MenuCommand 'ファイル' '文書を保存'
    $mixedExpected=$indented.Replace('** Sibling','** SiblingX')
    $null=Wait-Until -Description 'Mixed history: save exactly matches both changes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($mixedPath)) -ceq
            [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($mixedExpected)))
    }
    Write-Host 'PASS: Windows text and structure undo/redo survive frame changes, exact saved bytes including mixed endings and BOM.'

    # Open a copy with a document-relative image, change the image in place, then insert a table at character 4.
    $catalogEdit = Join-Path $fixtures.FullName 'catalog-edit.adoc'
    $svgFixture = Join-Path $PSScriptRoot '../samples/element-catalog/assets/window.svg'
    Copy-Item -LiteralPath $svgFixture -Destination (Join-Path $fixtures.FullName 'catalog-window.svg')
    $catalogText = "= Catalog`r`n`r`nLeftRight`n`nimage::catalog-window.svg[Window,24,12]`r`n`r`nNeighbor"
    [IO.File]::WriteAllText($catalogEdit,$catalogText,$withBom)
    Use-FilePicker $catalogEdit
    Select-LiveLine '画像 5 行目' 'image::catalog-window.svg[Window,24,12]'
    $alt=Wait-Until -Description 'In-document image description field' -Condition {Get-PickerItem '代替テキスト' $true}
    Click-VisibleButton $alt -Pointer
    Send-OwnedMenuKey '^a'
    Send-OwnedMenuKey 'Revised'
    Select-LiveLine '段落 3 行目' 'LeftRight'
    Send-OwnedMenuKey '{HOME}{RIGHT 4}'
    Open-MenuCommand '挿入' '表'
    $insertTable=Wait-Until -Description 'Insert 2 by 2 table at previous caret' -Condition {Get-PickerItem '表を挿入'}
    Click-VisibleButton $insertTable -Pointer
    Open-MenuCommand 'ファイル' '文書を保存'
    $inserted="Left`r`n`r`n[cols=`"1,1`"]`r`n|===`r`n|セル1・1 |セル1・2`r`n|セル2・1 |セル2・2`r`n|===`r`n`r`nRight"
    $expected=$catalogText.Replace('LeftRight',$inserted).Replace('[Window,24,12]','[Revised,24,12]')
    $null=Wait-Until -Description 'Image macro and inserted table source, exact bytes' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($catalogEdit)) -ceq
        [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($expected)))
    }
    Use-FilePicker $catalogEdit
    Assert-PreviewText @('Catalog','Left','Right','Neighbor') @('LeftRight')
    foreach ($value in @('セル1・1','セル1・2','セル2・1','セル2・2')) {
        $null = Wait-Until -Description "Reopened table cell: $value" -Condition {
            Find-RevealedName $value ([System.Windows.Automation.ControlType]::DataItem) $true
        }
    }
    Assert-PaintedImage 'Revised' 24 12
    Write-Host 'PASS: Windows app edited local image, inserted table at a caret, saved exact source and opened it again.'

    # Exercise one small document in the native owner window (the Edge fixture
    # additionally covers first/middle/last boundaries, headers and complex tables).
    $gridPath=Join-Path $fixtures.FullName 'grid-edit.adoc'
    $gridBefore="= GRID`r`n`n[cols=`"1,1`",options=`"header`"]`r`n|===`n|Name|Value`r`n|Left|Right`n|===`r`n`nNeighbor"
    [IO.File]::WriteAllText($gridPath,$gridBefore,$withBom)
    Use-FilePicker $gridPath
    function Get-GridCell([string]$Value) {
        Wait-Until -Description "Visible cell $Value in owned preview" -Condition {
            Find-RevealedName $Value ([System.Windows.Automation.ControlType]::DataItem) $true
        }
    }
    function Assert-GridBytes([string]$Expected) {
        $bytes=[Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($Expected)))
        $null=Wait-Until -Description 'Only intended table bytes changed' -Condition {
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($gridPath)) -ceq $bytes
        }
    }
    function Move-GridPointer($point,$area,$ownedPids) {
        [uint32]$pidAtPoint=0
        $null=[AppSmokeInput]::GetWindowThreadProcessId([AppSmokeInput]::WindowFromPoint($point),[ref]$pidAtPoint)
        if ($pidAtPoint -notin $ownedPids -or [AppSmokeInput]::GetForegroundWindow() -ne $AppHandle -or
            !$area.Contains([System.Windows.Point]::new($point.X,$point.Y))) { throw 'Grid input is outside the owned visible preview.' }
        # Unlike simply moving the cursor position, inject an actual native mouse-move input.
        $virtual=[Windows.Forms.SystemInformation]::VirtualScreen
        $x=[uint32][Math]::Round(($point.X-$virtual.Left)*65535.0/($virtual.Width-1))
        $y=[uint32][Math]::Round(($point.Y-$virtual.Top)*65535.0/($virtual.Height-1))
        [AppSmokeInput]::mouse_event(0xC001,$x,$y,0,[UIntPtr]::Zero)
        Start-Sleep -Milliseconds 150
        $actual=[AppSmokeInput+POINT]::new()
        if (![AppSmokeInput]::GetCursorPos([ref]$actual) -or [Math]::Abs($actual.X-$point.X) -gt 1 -or [Math]::Abs($actual.Y-$point.Y) -gt 1) {
            throw "Injected mouse move did not reach the expected coordinate: $($point.X),$($point.Y) / $($actual.X),$($actual.Y)"
        }
        Write-Host "Native mouse move: requested=$($point.X),$($point.Y) actual=$($actual.X),$($actual.Y)"
    }
    function Capture-GridPreview($area,[string]$Name) {
        if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw 'Grid screenshot lost foreground.' }
        $bitmap=[Drawing.Bitmap]::new([int]$area.Width,[int]$area.Height)
        $graphics=[Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.CopyFromScreen([int]$area.Left,[int]$area.Top,0,0,$bitmap.Size)
            if ([AppSmokeInput]::GetForegroundWindow() -ne $AppHandle) { throw 'Grid screenshot lost foreground during capture.' }
            if ($ExportEvidencePath) {
                $dir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
                $null=[IO.Directory]::CreateDirectory($dir)
                $bitmap.Save((Join-Path $dir "$Name.png"),[Drawing.Imaging.ImageFormat]::Png)
            }
            return $bitmap
        } catch { $bitmap.Dispose();throw } finally {$graphics.Dispose()}
    }
    function Find-GridRasterButton($before,$after,$area,$edge,[double]$Scale) {
        # The CSS handle is a 1.35rem (21.6 CSS-pixel) circle with a light face,
        # dark border and dark plus glyph. Require a changed, centred, correctly
        # sized square around the exact edge; a text caret or unrelated repaint
        # is not a valid mouse target.
        $radius=[int][Math]::Ceiling(20*$Scale)
        $cx=[int]($edge.X-$area.Left);$cy=[int]($edge.Y-$area.Top)
        $minX=$after.Width;$minY=$after.Height;$maxX=-1;$maxY=-1;$count=0;$face=0;$darkCenter=0
        for($y=[Math]::Max(0,$cy-$radius);$y -le [Math]::Min($after.Height-1,$cy+$radius);$y++){
            for($x=[Math]::Max(0,$cx-$radius);$x -le [Math]::Min($after.Width-1,$cx+$radius);$x++){
                $old=$before.GetPixel($x,$y);$new=$after.GetPixel($x,$y)
                if($old.ToArgb() -eq $new.ToArgb()){continue}
                $count++;$minX=[Math]::Min($minX,$x);$maxX=[Math]::Max($maxX,$x);$minY=[Math]::Min($minY,$y);$maxY=[Math]::Max($maxY,$y)
                if([Math]::Abs([int]$new.R-[int]$new.G) -le 12 -and [Math]::Abs([int]$new.G-[int]$new.B) -le 12 -and
                    $new.R -ge 180 -and $new.R -le 250){$face++}
                if([Math]::Abs($x-$cx) -le 6*$Scale -and [Math]::Abs($y-$cy) -le 6*$Scale -and
                    $new.R -lt 100 -and $new.G -lt 100 -and $new.B -lt 100){$darkCenter++}
            }
        }
        $w=$maxX-$minX+1;$h=$maxY-$minY+1
        Write-Host "Boundary raster diff: changed=$count face=$face darkCentre=$darkCenter bounds=$minX,$minY,$w,$h centre=$cx,$cy"
        $localMatches=$count -ge 45*$Scale*$Scale -and $face -ge 20*$Scale*$Scale -and $darkCenter -ge 3 -and
            $w -ge 17*$Scale -and $w -le 27*$Scale -and $h -ge 17*$Scale -and $h -le 27*$Scale -and
            [Math]::Abs($w-$h) -le 4*$Scale -and [Math]::Abs(($minX+$maxX)/2-$cx) -le 5*$Scale -and
            [Math]::Abs(($minY+$maxY)/2-$cy) -le 5*$Scale
        # Sample the rest of the preview: a scroll, resize or broader repaint
        # invalidates the local raster comparison. Log its extent even when
        # no local handle was visible; the full images remain in the artifact.
        $outside=0;$ox=$after.Width;$oy=$after.Height;$ex=-1;$ey=-1
        for($y=0;$y -lt $after.Height;$y+=6){
            for($x=0;$x -lt $after.Width;$x+=6){
                if([Math]::Abs($x-$cx) -le $radius -and [Math]::Abs($y-$cy) -le $radius){continue}
                if($before.GetPixel($x,$y).ToArgb() -ne $after.GetPixel($x,$y).ToArgb()) {
                    $outside++;$ox=[Math]::Min($ox,$x);$oy=[Math]::Min($oy,$y);$ex=[Math]::Max($ex,$x);$ey=[Math]::Max($ey,$y)
                }
            }
        }
        Write-Host "Boundary sampled outside changes: count=$outside bounds=$ox,$oy,$ex,$ey"
        if(!$localMatches -or $outside -gt 0){return}
        $point=[AppSmokeInput+POINT]::new()
        $point.X=[int]($area.Left+($minX+$maxX)/2);$point.Y=[int]($area.Top+($minY+$maxY)/2)
        return $point
    }
    function Invoke-GridBoundary([string]$Cell,[string]$Neighbor,[string]$Label,[switch]$Top,[switch]$OuterRight) {
        Add-Type -AssemblyName System.Drawing
        $client=[AppSmokeInput+RECT]::new();$origin=[AppSmokeInput+POINT]::new()
        if (![AppSmokeInput]::GetClientRect($AppHandle,[ref]$client) -or ![AppSmokeInput]::ClientToScreen($AppHandle,[ref]$origin)) {throw 'Could not measure the app client area.'}
        $area=[System.Windows.Rect]::new($origin.X,$origin.Y,$client.Right-$client.Left,$client.Bottom-$client.Top)
        $work=[Windows.Forms.Screen]::FromHandle($AppHandle).WorkingArea
        $area.Intersect([System.Windows.Rect]::new($work.Left,$work.Top,$work.Width,$work.Height))
        $area.Intersect((Find-VisibleName '文書のプレビュー').Current.BoundingRectangle)
        $ownedPids=@($process.Id)+@(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" | Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
        $scale=[AppSmokeInput]::GetDpiForWindow($AppHandle)/96.0
        $cellItem=Get-GridCell $Cell;$otherItem=Get-GridCell $Neighbor
        $cellRect=$cellItem.Current.BoundingRectangle;$otherRect=$otherItem.Current.BoundingRectangle
        Write-Host "Grid boundary $Label : $Cell=$cellRect, $Neighbor=$otherRect, visible=$area scale=$scale"
        $axis=if($Top){'row'}else{'column'}
        $sides=if($OuterRight){@(0)}else{@(0,1)}
        foreach ($side in $sides) {
            $item=if ($side -eq 0) {$cellItem} else {$otherItem}
            $rect=$item.Current.BoundingRectangle
            if ($rect.IsEmpty -or !$area.Contains($rect) -or $item.Current.IsOffscreen) { throw 'Boundary cell is not fully visible.' }
            # For the outside edge, move directly from the cell centre to the gutter.
            $offsets=if($OuterRight){@([int][Math]::Max(2,[Math]::Round(3*$scale)))}else{@(1,2,3,4,5)}
            foreach ($offset in $offsets) {
                $center=[AppSmokeInput+POINT]::new()
                $center.X=[int]($rect.Left+$rect.Width/2);$center.Y=[int]($rect.Top+$rect.Height/2)
                $point=[AppSmokeInput+POINT]::new();$point.X=$center.X;$point.Y=$center.Y
                $edge=[AppSmokeInput+POINT]::new();$edge.X=$center.X;$edge.Y=$center.Y
                if ($Top) {
                    $edge.Y=if ($side -eq 0) {[int]$rect.Top} else {[int]$rect.Bottom}
                    $point.Y=$edge.Y+$(if($side -eq 0){$offset}else{-$offset})
                } else {
                    $edge.X=if ($side -eq 0) {[int]$rect.Right} else {[int]$rect.Left}
                    $point.X=$edge.X+$(if($OuterRight){$offset}elseif($side -eq 0){-$offset}else{$offset})
                }
                if($item.Current.BoundingRectangle -ne $rect){throw 'Boundary cell moved before native input.'}
                Move-GridPointer $center $area $ownedPids
                $before=Capture-GridPreview $area "grid-$axis-$side-$offset-centre"
                try{
                    Move-GridPointer $point $area $ownedPids
                    $hit=[System.Windows.Automation.AutomationElement]::FromPoint([System.Windows.Point]::new($point.X,$point.Y))
                    Write-Host "Hover $Label : point=$($point.X),$($point.Y) hit=$($hit.Current.Name)/$($hit.Current.ControlType.ProgrammaticName)"
                    $until=[DateTime]::UtcNow.AddMilliseconds(900);$button=$null
                    do{
                        $candidate=Find-VisibleName $Label
                        if($candidate -and $candidate.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                            $candidate.Current.IsEnabled -and $area.Contains($candidate.Current.BoundingRectangle)){$button=$candidate;break}
                        Start-Sleep -Milliseconds 100
                    }while([DateTime]::UtcNow -lt $until)
                    $after=Capture-GridPreview $area "grid-$axis-$side-$offset-hover"
                    try{
                        if($button){
                            Write-Host "Boundary button visible via UIA: $($button.Current.BoundingRectangle)"
                            Click-VisibleButton $button -Pointer;return
                        }
                        $target=Find-GridRasterButton $before $after $area $edge $scale
                        if($null -ne $target){
                            Write-Host "Boundary button visible in raster, absent from UIA: $($target.X),$($target.Y)"
                            Move-GridPointer $target $area $ownedPids
                            [AppSmokeInput]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
                            [AppSmokeInput]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
                            return
                        }
                    }finally{$after.Dispose()}
                }finally{$before.Dispose()}
            }
        }
        throw "Native hover exposed neither an accessible nor a visually proven $Label on either adjoining cell."
    }
    Invoke-GridBoundary 'Right' 'Right' '3 列目に空列を挿入' -OuterRight
    $null=Get-GridCell '空のセル (2 行 3 列)'
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo restored the two-column table source' -Condition {
        $raw=Get-PickerItem '要素の AsciiDoc 構文' $true
        $raw -and $raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.Contains('|Name|Value')
    }
    Send-OwnedMenuKey '{ESC}'
    Invoke-GridBoundary 'Left' 'Right' '2 列目に空列を挿入'
    $null=Get-GridCell '空のセル (2 行 2 列)'
    Invoke-GridBoundary 'Left' 'Name' '2 行目に空行を挿入' -Top
    $null=Get-GridCell '空のセル (2 行 1 列)'
    Open-MenuCommand 'ファイル' '文書を保存'
    $gridEmpty=$gridBefore.Replace('cols="1,1"','cols="1,1,1"').Replace('|Name|Value','|Name||Value').Replace('|Left|Right',"|||`r`n|Left||Right")
    Assert-GridBytes $gridEmpty
    Use-FilePicker $gridPath
    $emptyCell=Get-GridCell '空のセル (2 行 2 列)'
    Click-VisibleButton $emptyCell -Pointer
    $null=Wait-Until -Description 'Empty center opens its own editor, not the adjacent plus' -Condition {
        $edit=Get-PickerItem '2 行 2 列のセル' $true
        $edit -and $edit.Current.HasKeyboardFocus -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq ''
    }
    Send-OwnedMenuKey 'New'
    $null=Wait-Until -Description 'Real typing persisted in that empty cell' -Condition {
        $edit=Get-PickerItem '2 行 2 列のセル' $true
        $edit -and $edit.Current.HasKeyboardFocus -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'New'
    }
    # Distinct header/body text proves the exact cell still owns input after an empty column reopens.
    $item=Get-GridCell 'Right'
    Click-VisibleButton $item -Pointer
    $null=Wait-Until -Description 'Click opened the original neighboring cell' -Condition {
        $edit=Get-PickerItem '3 行 3 列のセル' $true
        $edit -and $edit.Current.HasKeyboardFocus -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'Right'
    }
    Send-OwnedMenuKey '{END}X'
    $null=Wait-Until -Description 'Real keyboard input reached row 3 column 3' -Condition {
        $edit=Get-PickerItem '3 行 3 列のセル' $true
        $edit -and $edit.Current.HasKeyboardFocus -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'RightX'
    }
    # Click the table's gutter beyond the 6 CSS px insertion zone to edit the whole table.
    $last=(Get-GridCell 'Value').Current.BoundingRectangle
    $point=[AppSmokeInput+POINT]::new();$scale=[AppSmokeInput]::GetDpiForWindow($AppHandle)/96.0
    $point.X=[int]($last.Right+10*$scale);$point.Y=[int]($last.Top+$last.Height/2)
    $area=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    $pids=@($process.Id)+@(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" | Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
    Move-GridPointer $point $area $pids
    [AppSmokeInput]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    [AppSmokeInput]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
    $raw=Wait-Until -Description 'Local source contains the selected table' -Condition {Get-PickerItem '要素の AsciiDoc 構文' $true}
    $rawValue=$raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($rawValue -notmatch [regex]::Escape('|Left||RightX') -or $rawValue.Contains('Neighbor')) { throw 'Raw action opened the wrong source extent.' }
    Open-MenuCommand 'ファイル' '文書を保存'
    Assert-GridBytes ($gridEmpty.Replace('Right','RightX').Replace('|||','||New|'))
    Use-FilePicker $gridPath
    $null=Get-GridCell 'RightX'
    Write-Host 'PASS: native table boundary +, empty-column save/reopen, direct cell input, outside and inside hover, direct local source and exact bytes.'

    # Real pointer and complete-file check for non-PSV and rich cells.
    $formatCases=@(
        @{ Name='tsv'; Body="[cols=`"1,1`",format=tsv,options=header]`n|===`nName`tValue`nLeft`tRight`n|==="; Before="Left`tRight"; After="Left`t`"`"`tRight" },
        @{ Name='dsv'; Body="[format=dsv,separator=`";`"]`n|===`nName;Value`nLeft;Right`n|==="; Before='Left;Right'; After='Left;;Right' },
        @{ Name='rich'; Body="[%header,cols=`"1,1`"]`n|===`n|Name |Value`n|Left a|`n* Right`n|==="; Before='|Left a|'; After='|Left | a|' }
    )
    foreach($case in $formatCases){
        $gridPath=Join-Path $fixtures.FullName ("format-"+$case.Name+".adoc")
        $source="= Formats`r`n`r`n"+$case.Body+"`n`nNeighbor`r`n"
        [IO.File]::WriteAllText($gridPath,$source,$withBom)
        Use-FilePicker $gridPath
        Invoke-GridBoundary 'Left' 'Right' '2 列目に空列を挿入'
        $null=Get-GridCell '空のセル (2 行 2 列)'
        $want=$source.Replace($case.Before,$case.After).Replace('cols="1,1"','cols="1,1,1"').Replace("Name`tValue","Name`t`"`"`tValue").Replace('Name;Value','Name;;Value').Replace('|Name |Value','|Name | |Value')
        Open-MenuCommand 'ファイル' '文書を保存'
        Assert-GridBytes $want
        Use-FilePicker $gridPath
        $null=Get-GridCell '空のセル (2 行 2 列)'
    }
    Write-Host 'PASS: TSV, DSV and rich table native boundary insert, save and reopen.'

    # Use a physical right click. The commands are rendered outside the document
    # frame by Razor; the final byte comparison also checks the source after both edits.
    function Open-SelectedCellMenu([string]$Value, [switch]$RightEdge) {
        $cell=Get-GridCell $Value
        $r=$cell.Current.BoundingRectangle
        $p=[AppSmokeInput+POINT]::new()
        $p.X=if ($RightEdge) { [int]($r.Right-2) } else { [int]($r.Left+$r.Width/2) }
        $p.Y=[int]($r.Top+$r.Height/2)
        $area=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
        $pids=@($process.Id)+@(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" | Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
        Move-GridPointer $p $area $pids
        [AppSmokeInput]::mouse_event(8,0,0,0,[UIntPtr]::Zero)
        [AppSmokeInput]::mouse_event(16,0,0,0,[UIntPtr]::Zero)
    }
    $gridPath=Join-Path $fixtures.FullName 'format-delete.adoc'
    $source="= Delete`r`n`r`n.Survey`n[format=csv,options=header,description='literal,cols=`"1,1`",end']`n|===`nName,Value`nLeft,Right`nNorth,South`n|===`n`nNeighbor`r`n"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    # Capture the same owned preview rectangle even while the modal makes its UIA document inert.
    $null=Get-GridCell 'Right'
    $deleteEvidenceArea=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    if ($ExportEvidencePath) { (Capture-GridPreview $deleteEvidenceArea 'csv-delete-before').Dispose() }
    Open-SelectedCellMenu 'Right'
    $item=Wait-Until -Description 'CSV selected column deletion exposed' -Condition { Find-VisibleName '2 列目を削除' }
    if ($ExportEvidencePath) { (Capture-GridPreview $deleteEvidenceArea 'csv-delete-menu').Dispose() }
    # Modal table commands must never move focus to the background preview.
    foreach($key in @('{TAB}','+{TAB}')) {
        for($step=0; $step -lt 6; $step++) {
            Send-OwnedMenuKey $key
            $focus=[System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focus -and $focus.Current.Name -in @('Delete','Neighbor','Survey','North','South','Name','Value','Left','Right','文書のプレビュー')) {
                throw "Table dialog moved focus to its background: $($focus.Current.Name)"
            }
        }
        if ($ExportEvidencePath) {
            $direction=if($key -eq '{TAB}'){'tab'}else{'shift-tab'}
            Write-Host "CSV dialog focus after ${direction}: $($focus.Current.Name)"
            (Capture-GridPreview $deleteEvidenceArea "csv-delete-$direction").Dispose()
        }
    }
    Send-OwnedMenuKey '{ESC}'
    $null=Wait-Until -Description 'CSV menu closes on Escape' -Condition { -not (Find-VisibleName '2 列目を削除') }
    Open-SelectedCellMenu 'Right'
    $item=Wait-Until -Description 'CSV menu reopened' -Condition { Find-VisibleName '2 列目を削除' }
    Click-VisibleButton $item -Pointer
    Assert-PreviewText @('Survey','Left','North','Neighbor') @('Right','South')
    if ($ExportEvidencePath) { (Capture-GridPreview $deleteEvidenceArea 'csv-delete-column').Dispose() }
    Open-SelectedCellMenu 'North'
    $item=Wait-Until -Description 'CSV selected row deletion exposed' -Condition { Find-VisibleName '3 行目を削除' }
    Click-VisibleButton $item -Pointer
    Assert-PreviewText @('Survey','Left','Neighbor') @('North','Right','South')
    if ($ExportEvidencePath) { (Capture-GridPreview $deleteEvidenceArea 'csv-delete-row').Dispose() }
    Open-MenuCommand 'ファイル' '文書を保存'
    Assert-GridBytes ($source.Replace('Name,Value','Name').Replace('Left,Right','Left').Replace("North,South`n",''))
    Use-FilePicker $gridPath
    $null=Get-GridCell 'Left'
    if ($ExportEvidencePath) { (Capture-GridPreview $deleteEvidenceArea 'csv-delete-reopened').Dispose() }
    Write-Host 'PASS: native CSV selection, row/column deletion and byte-exact save/reopen.'

    # Drag from a cell centre to another centre in the app's own WebView.
    $gridPath=Join-Path $fixtures.FullName 'span-edit.adoc'
    $source="= Span`r`n`r`n.Observations`n[cols=`"1,1,1`",role=custom]`r`n|===`n|Tokyo / East |AM |One`r`n|Osaka |PM |Two`n|Kyoto |Night |Three`r`n|===`n`nNeighbor`r`n"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    $from=(Get-GridCell 'Tokyo / East').Current.BoundingRectangle
    $to=(Get-GridCell 'PM').Current.BoundingRectangle
    $area=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    $owned=@($process.Id)+@(Get-CimInstance Win32_Process -Filter "Name = 'msedgewebview2.exe'" | Where-Object { $_.CommandLine -like "*$userData*" } | ForEach-Object { $_.ProcessId })
    $first=[AppSmokeInput+POINT]::new();$first.X=[int]($from.Left+$from.Width/2);$first.Y=[int]($from.Top+$from.Height/2)
    $last=[AppSmokeInput+POINT]::new();$last.X=[int]($to.Left+$to.Width/2);$last.Y=[int]($to.Top+$to.Height/2)
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-01-before').Dispose() }
    Move-GridPointer $first $area $owned
    [AppSmokeInput]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
    try { Move-GridPointer $last $area $owned } finally { [AppSmokeInput]::mouse_event(4,0,0,0,[UIntPtr]::Zero) }
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-02-selected').Dispose() }
    Open-SelectedCellMenu 'PM'
    $item=Wait-Until -Description 'Selected rectangle exposes merge' -Condition { Find-VisibleName 'セルを結合' }
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-03-menu').Dispose() }
    Click-VisibleButton $item -Pointer
    $joined='Tokyo / East / AM / Osaka / PM'
    $null=Get-GridCell $joined
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-04-merged').Dispose() }
    Open-MenuCommand 'ファイル' '文書を保存'
    $merged=$source.Replace('|Tokyo / East |AM |One',"2.2+|$joined |One").Replace('|Osaka |PM |Two','|Two')
    Assert-GridBytes $merged
    Use-FilePicker $gridPath
    Open-SelectedCellMenu $joined
    $item=Wait-Until -Description 'Spanned cell exposes split' -Condition { Find-VisibleName 'セルを分割' }
    Click-VisibleButton $item -Pointer
    $null=Get-GridCell '空のセル (1 行 2 列)'
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-05-split').Dispose() }
    Open-MenuCommand 'ファイル' '文書を保存'
    Assert-GridBytes ($merged.Replace("2.2+|$joined |One","|$joined | |One").Replace("`n|Two","`n| | |Two"))
    Use-FilePicker $gridPath
    $null=Get-GridCell $joined
    $null=Get-GridCell '空のセル (2 行 2 列)'
    if ($ExportEvidencePath) { (Capture-GridPreview $area 'span-06-reopened').Dispose() }
    Write-Host 'PASS: native pointer rectangle, join all four values, split, exact original document bytes and reopen.'

    # Exercise the shared boundary and both directions on the catalog’s actual table.
    $catalogStart=[Array]::IndexOf($sample,'.結合セル')
    if ($catalogStart -lt 0) { throw 'The catalog table is missing.' }
    $open=[Array]::IndexOf($sample,'|===',$catalogStart)
    $close=[Array]::IndexOf($sample,'|===',$open+1)
    $body=$sample[$catalogStart..$close] -join "`n"
    foreach ($op in @('左右に分割','上下に分割','セルを結合')) {
        $gridPath=Join-Path $fixtures.FullName ("catalog-span-"+$op+".adoc")
        $source="= Catalog`n`n"+$body+"`n`nNeighbor`n"
        [IO.File]::WriteAllText($gridPath,$source,$withBom)
        Use-FilePicker $gridPath
        $null=Get-GridCell '左'
        $area=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
        $edge=$op -eq 'セルを結合'
        Open-SelectedCellMenu '左' -RightEdge:$edge
        $button=Wait-Until -Description "Catalog menu: $op" -Condition { Find-VisibleName $op }
        if ($ExportEvidencePath) { (Capture-GridPreview $area ("catalog-span-menu-"+$op)).Dispose() }
        Click-VisibleButton $button -Pointer
        switch ($op) {
            '左右に分割' { $want=$source.Replace('cols="1,1"','cols="1,1,2"').Replace('2+|両方の列','3+|両方の列').Replace('|左 |右','|左 | |右'); $cell='空のセル (2 行 2 列)' }
            '上下に分割' { $want=$source.Replace('|左 |右',"|左 .2+|右`n|"); $cell='空のセル (3 行 1 列)' }
            'セルを結合' { $want=$source.Replace('|左 |右','2+|左 / 右 '); $cell='左 / 右' }
        }
        $null=Get-GridCell $cell
        Open-MenuCommand 'ファイル' '文書を保存'
        Assert-GridBytes $want
        Use-FilePicker $gridPath
        $null=Get-GridCell $cell
        $null=Get-GridCell '両方の列'
        if ($ExportEvidencePath) { (Capture-GridPreview $area ("catalog-span-reopened-"+$op)).Dispose() }
    }
    Write-Host 'PASS: catalog boundary merge and both ordinary-cell splits save and reopen with exact bytes.'

    # The special table is second in the document. While the preceding
    # paragraph owns focus, a native hover and click must commit it without
    # resetting the parser's document-wide caption numbering.
    $gridPath=Join-Path $fixtures.FullName 'format-active-caption.adoc'
    $source="= Formats`r`n`r`nBefore`n`n.最初の表`n|===`n|A |B`n|===`n`n.書式の違う表`n[format=csv,options=header]`n|===`nName,Value`nLeft,Right`n|===`n"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Assert-PreviewText @('Table 1. 最初の表','Table 2. 書式の違う表') @('Table 1. 書式の違う表')
    Select-LiveLine '段落 3 行目' 'Before'
    Send-OwnedMenuKey '{END}X'
    $null=Wait-Until -Description 'Paragraph still owns focus before hovering the formatted table' -Condition {
        $edit=Get-PickerItem '要素の AsciiDoc 構文' $true
        $edit -and $edit.Current.HasKeyboardFocus -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'BeforeX'
    }
    Invoke-GridBoundary 'Left' 'Right' '2 列目に空列を挿入'
    $null=Get-GridCell '空のセル (2 行 2 列)'
    Assert-PreviewText @('BeforeX','Table 1. 最初の表','Table 2. 書式の違う表') @('Table 1. 書式の違う表')
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Table undo restores the original CSV' -Condition {
        $raw=Get-PickerItem '要素の AsciiDoc 構文' $true
        $raw -and $raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.Contains('Left,Right')
    }
    Send-OwnedMenuKey '{ESC}'
    Assert-PreviewText @('BeforeX','Table 2. 書式の違う表') @('Table 1. 書式の違う表')
    Send-OwnedMenuKey '^y'
    $null=Wait-Until -Description 'Table redo restores the inserted empty column' -Condition {
        $raw=Get-PickerItem '要素の AsciiDoc 構文' $true
        $raw -and $raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.Contains('Left,"",Right')
    }
    Send-OwnedMenuKey '{ESC}'
    $null=Get-GridCell '空のセル (2 行 2 列)'
    Assert-PreviewText @('BeforeX','Table 2. 書式の違う表') @('Table 1. 書式の違う表')
    Open-MenuCommand 'ファイル' '文書を保存'
    Assert-GridBytes ($source.Replace('Before','BeforeX').Replace('Name,Value','Name,"",Value').Replace('Left,Right','Left,"",Right'))
    Use-FilePicker $gridPath
    Assert-PreviewText @('BeforeX','Table 2. 書式の違う表') @('Table 1. 書式の違う表')
    $null=Get-GridCell '空のセル (2 行 2 列)'
    Write-Host 'PASS: Native titled CSV insertion while paragraph is active, caption, undo/redo and exact save/reopen.'


    # The clicked block owns the local metadata. The raw editor is a Razor
    # control in the app, so query the app root, not just the WebView subdocument.
    function Select-ElementMetadata([string]$Label,[string]$Expected) {
        $group=Wait-Until -Description $Label -Condition {Find-RevealedName $Label ([System.Windows.Automation.ControlType]::Group) $true}
        Click-VisibleButton $group -Pointer
        $null=Wait-Until -Description "Metadata and body at $Label" -Condition {
            $e=Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true
            $e -and $e.Current.HasKeyboardFocus -and ($e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.Replace("`r`n","`n") -ceq $Expected)
        }
    }
    $attributeFile=Join-Path $fixtures.FullName 'context-attributes.adoc'
    $attributeOriginal="= Note`r`n`r`nBefore`n`n[source,csharp]`n----`r`nvar a = 6;`n----`r`n`r`n[source,csharp]`n----`nvar a = 6;`r`n----"
    [IO.File]::WriteAllText($attributeFile,$attributeOriginal,$withBom)
    Use-FilePicker $attributeFile
    Select-LiveLine '段落 3 行目' 'Before'
    if (Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true) {throw 'Metadata editor visible on an unrelated paragraph.'}
    $block="[source,csharp]`n----`nvar a = 6;`n----"
    Select-ElementMetadata 'コード 12 行目' $block
    Send-OwnedMenuKey '^{HOME}{END}{LEFT}{BACKSPACE 6}java{ESC}'
    Open-MenuCommand 'ファイル' '文書を保存'
    $attributeExpected=$attributeOriginal.Replace("[source,csharp]`n----`n","[source,java]`n----`n")
    try {
        $null=Wait-Until -Description 'Only the second attribute changed; original BOM and EOL' -Condition {
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($attributeFile)) -ceq [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($attributeExpected)))
        }
    } finally {
        if ($ExportEvidencePath) {
            $dir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
            $null=[IO.Directory]::CreateDirectory($dir)
            Copy-Item -LiteralPath $attributeFile -Destination (Join-Path $dir 'metadata-native-key-result.adoc')
            try {(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-native-key-result').Dispose()}
            catch {Write-Warning "Could not capture the owned metadata fixture preview: $_"}
        }
    }
    Use-FilePicker $attributeFile
    Select-ElementMetadata 'コード 12 行目' ($block.Replace('csharp','java'))
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: selected listing attributes and source, exact save and reopen.'

    $gridPath=Join-Path $fixtures.FullName 'element-metadata.adoc'
    $source="= Demo`r`n:toc: macro`n:station: North`r`n`r`ntoc::[]`n`n== Overview`n`n[discrete]`r`n=== Local heading`n`nNeighbor`r`n"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    $area=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    if ($ExportEvidencePath){(Capture-GridPreview $area 'metadata-01-reading').Dispose()}
    Select-ElementMetadata '見出し 10 行目' "[discrete]`n=== Local heading"
    if ($ExportEvidencePath){(Capture-GridPreview $area 'metadata-02-selected').Dispose()}
    Send-OwnedMenuKey '^{END}X'
    $null=Wait-Until -Description 'Uncommitted metadata draft' -Condition {
        $editor=Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true
        $editor -and $editor.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.EndsWith('Local headingX')
    }
    $null=$process.CloseMainWindow()
    $back=Wait-Until -Description 'Native close sees the uncommitted metadata draft' -Condition {Find-VisibleName '編集に戻る'}
    Click-VisibleButton $back
    $retained=Wait-Until -Description 'Draft retained after canceling native close' -Condition {
        $editor=Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true
        if ($editor -and $editor.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value.EndsWith('Local headingX')) {$editor}
    }
    if ($ExportEvidencePath){(Capture-GridPreview $area 'metadata-05-close-retained').Dispose()}
    Click-VisibleButton $retained -Pointer
    Send-OwnedMenuKey '^{END}{BACKSPACE}'
    Assert-GridBytes $source
    Send-OwnedMenuKey '^{HOME}+{END}+{RIGHT}{BACKSPACE}{ESC}'
    $null=Wait-Until -Description 'Floating title now included in TOC' -Condition {
        $txt=Get-PreviewText -Observe @('Local heading')
        $txt.Contains('Local heading［参照先の読み込みは後続対応］')
    }
    if ($ExportEvidencePath){(Capture-GridPreview $area 'metadata-03-toc').Dispose()}
    Send-OwnedMenuKey '^z'
    $null=Wait-Until -Description 'Undo excludes floating title from TOC' -Condition {
        $txt=Get-PreviewText -Observe @('Local heading')
        $txt.Contains('Local heading') -and !$txt.Contains('Local heading［参照先の読み込みは後続対応］')
    }
    Send-OwnedMenuKey '^y^s^s'
    try {
        Assert-GridBytes ($source.Replace("[discrete]`r`n",''))
    } finally {
        if ($ExportEvidencePath) {
            $dir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
            Copy-Item -LiteralPath $gridPath -Destination (Join-Path $dir 'metadata-redo-key-result.adoc')
            try {(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-redo-key-result').Dispose()}
            catch {Write-Warning "Could not capture the owned metadata history fixture: $_"}
        }
    }
    Use-FilePicker $gridPath
    $null=Wait-Until -Description 'Reopened heading in TOC' -Condition {
        $txt=Get-PreviewText -Observe @('Local heading')
        $txt.Contains('Local heading［参照先の読み込みは後続対応］')
    }
    if ($ExportEvidencePath){(Capture-GridPreview $area 'metadata-04-reopened').Dispose()}
    Write-Host 'PASS: pointer opens metadata and heading, TOC follows removal/undo/redo, exact bytes after save and reopen.'

    Open-MenuCommand 'ファイル' 'HTML として保存'
    $metadataHtml=Join-Path $fixtures.FullName 'element-metadata.html'
    Set-PickerInput 'HTML の保存先' $metadataHtml
    Use-PickerItem 'この場所に HTML を保存'
    $null=Wait-Until -Description 'Export contains only rendered content' -Condition {
        if (!(Test-Path $metadataHtml)) {return $false}
        $h=[IO.File]::ReadAllText($metadataHtml)
        $h.Contains('Local heading') -and !$h.Contains('data-metadata-line') -and !$h.Contains('ab-owner-') -and !$h.Contains('element-metadata-editor')
    }

    $gridPath=Join-Path $fixtures.FullName 'metadata-history-order.adoc'
    $source="= History`r`n`r`n[discrete]`n== First`r`n`r`n[discrete]`n== Second`r`n`r`nNeighbor"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 4 行目' "[discrete]`n== First"
    Send-OwnedMenuKey '^{END}X{ESC}'
    Select-ElementMetadata '見出し 7 行目' "[discrete]`n== Second"
    Send-OwnedMenuKey '^{END}X{ESC}'
    $null=Wait-Until -Description 'Second changed element is visible' -Condition {(Get-PreviewText -Observe @('SecondX')).Contains('SecondX')}
    Send-OwnedMenuKey '^z^s^s'
    try {
        Assert-GridBytes ($source.Replace('== First','== FirstX'))
    } finally {
        if ($ExportEvidencePath) {
            $dir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
            Copy-Item -LiteralPath $gridPath -Destination (Join-Path $dir 'metadata-undo-key-result.adoc')
            try {(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-undo-key-result').Dispose()}
            catch {Write-Warning "Could not capture the owned metadata undo fixture: $_"}
        }
    }
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 4 行目' "[discrete]`n== FirstX"
    Send-OwnedMenuKey '{ESC}'
    Select-ElementMetadata '見出し 7 行目' "[discrete]`n== Second"
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: keyboard undo immediately followed by repeated save retains only the first changed element.'

    $gridPath=Join-Path $fixtures.FullName 'same-heading-id.adoc'
    $m1='[[first]]'; $m2='[[second]]'; $key1='[.blue,note-x="both",project-note="A,B"]'; $key2=$key1.Replace('A,B','B,C')
    $source="= Test`r`n:station: North`n`n$m1`n$key1`r`n== Duplicate`r`n`r`nOne`n`n$m2`r`n$key2`n== Duplicate`r`n`r`nTwo`n"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 12 行目' "$m2`n$key2`n== Duplicate"
    Send-OwnedMenuKey '^{HOME}{DOWN}{END}{LEFT 2}{BACKSPACE 3}D,E{ESC}'
    Open-MenuCommand 'ファイル' '文書を保存'
    Assert-GridBytes ($source.Replace('B,C','D,E'))
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 6 行目' "$m1`n$key1`n== Duplicate"
    Send-OwnedMenuKey '{ESC}'
    Select-ElementMetadata '見出し 12 行目' ("$m2`n$key2`n== Duplicate".Replace('B,C','D,E'))
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: duplicate heading, custom quoted attribute, distinct ID, unchanged neighboring bytes and document attribute.'

    $gridPath=Join-Path $fixtures.FullName 'metadata-transition.adoc'
    $source="= Transition`r`n`n[[one]]`n[discrete]`r`n== Duplicate`n`n[[two]]`r`n[discrete]`n== Duplicate`r`n`nNeighbor"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 5 行目' "[[one]]`n[discrete]`n== Duplicate"
    Select-ElementMetadata '見出し 9 行目' "[[two]]`n[discrete]`n== Duplicate"
    Send-OwnedMenuKey '{ESC}'
    Select-ElementMetadata '見出し 5 行目' "[[one]]`n[discrete]`n== Duplicate"
    Send-OwnedMenuKey '^{HOME}{DOWN}{HOME}+{END}+{RIGHT}{BACKSPACE}'
    Select-ElementMetadata '見出し 9 行目' "[[two]]`n[discrete]`n== Duplicate"
    if ($ExportEvidencePath){(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-08-next-owner').Dispose()}
    Send-OwnedMenuKey '{ESC}'
    Send-OwnedMenuKey '^s'
    Assert-GridBytes ($source.Replace("[discrete]`r`n",''))
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 8 行目' "[[two]]`n[discrete]`n== Duplicate"
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: native consecutive attributed headings, distinct IDs, removed metadata line rebased, Escape and keyboard save exact bytes.'

    $gridPath=Join-Path $fixtures.FullName 'metadata-physical.adoc'
    $physical="[discrete]  `r`n// preserve comment`n[[scope]]`n  `n////`n[.ignored]`n////`r`n[custom=`"x`"]`n== Alpha"
    $source="= Context`r`n:station: North`n`n$physical`r`n`r`nNeighbor"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 12 行目' ($physical.Replace("`r`n","`n"))
    if ($ExportEvidencePath){(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-09-physical').Dispose()}
    Send-OwnedMenuKey '^{END}X{ESC}'
    Send-OwnedMenuKey '^s^s'
    try {
        Assert-GridBytes ($source.Replace('== Alpha','== AlphaX'))
    } finally {
        if ($ExportEvidencePath) {
            $dir=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($ExportEvidencePath))
            Copy-Item -LiteralPath $gridPath -Destination (Join-Path $dir 'metadata-physical-key-result.adoc')
            try {(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-physical-key-result').Dispose()}
            catch {Write-Warning "Could not capture the owned physical metadata fixture: $_"}
        }
    }
    Use-FilePicker $gridPath
    Select-ElementMetadata '見出し 12 行目' ($physical.Replace("`r`n","`n").Replace('== Alpha','== AlphaX'))
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: native attribute trailing spaces, whitespace-only line, line and block comments, ID, custom attribute and exact mixed line endings.'

    $gridPath=Join-Path $fixtures.FullName 'metadata-short-open.adoc'
    $physical="[.chosen]`n////`ncomment`n////`n[custom=`"one`"]`nUnique"
    $source="= Context`r`n`n[source]`n--`r`n////`n--`r`n`n$physical`r`n`nNeighbor"
    [IO.File]::WriteAllText($gridPath,$source,$withBom)
    Use-FilePicker $gridPath
    Select-ElementMetadata '段落 13 行目' $physical
    if ($ExportEvidencePath){(Capture-GridPreview (Find-VisibleName '文書のプレビュー').Current.BoundingRectangle 'metadata-10-short-opaque').Dispose()}
    Send-OwnedMenuKey '^{END}X^s'
    Assert-GridBytes ($source.Replace('Unique','UniqueX'))
    Use-FilePicker $gridPath
    Select-ElementMetadata '段落 13 行目' ($physical.Replace('Unique','UniqueX'))
    Send-OwnedMenuKey '{ESC}'
    Write-Host 'PASS: native short source block, next owner comment and both attributes, direct Ctrl+S, exact bytes and reopen.'

    $scrollFile=Join-Path $fixtures.FullName 'metadata-scroll.adoc'
    $scrollSource="= Scroll`n`n[discrete]`n=== Scroll owner`n`n== Next visible`n`n" + ((1..35 | ForEach-Object {"Scroll paragraph $_`n`n"}) -join '')
    [IO.File]::WriteAllText($scrollFile,$scrollSource,$withBom)
    Use-FilePicker $scrollFile
    Select-ElementMetadata '見出し 4 行目' "[discrete]`n=== Scroll owner"
    Send-OwnedMenuKey '^{END}X'
    Select-LiveLine '見出し 6 行目' '== Next visible'
    Send-OwnedMenuKey '{ESC}'
    Assert-PreviewText @('Scroll ownerX') @()
    Send-OwnedMenuKey '^z'
    Select-ElementMetadata '見出し 4 行目' "[discrete]`n=== Scroll owner"
    $scrollArea=(Find-VisibleName '文書のプレビュー').Current.BoundingRectangle
    if ($ExportEvidencePath){(Capture-GridPreview $scrollArea 'metadata-06-before-scroll').Dispose()}
    for($i=0;$i -lt 12 -and (Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true);$i++) {Scroll-OwnedPreview; Start-Sleep -Milliseconds 150}
    $null=Wait-Until -Description 'Metadata editor disappears when its owner scrolls outside the frame' -Condition {!(Get-PickerItem '属性を含む要素の AsciiDoc 構文' $true)}
    if ($ExportEvidencePath){(Capture-GridPreview $scrollArea 'metadata-07-after-scroll').Dispose()}
    Select-LiveLine '見出し 6 行目' '== Next visible'
    Send-OwnedMenuKey '{ESC}'
    if([IO.File]::ReadAllText($scrollFile) -cne $scrollSource){throw 'Scrolling modified original source.'}
    Write-Host 'PASS: scrolling exits the attribute editor and the next heading remains clickable.'

    # Inspect the changed excerpt in the live frame before saving or reopening.
    $liveQuoteFile = Join-Path $fixtures.FullName 'live-quote.adoc'
    $quoteAssets = Join-Path $fixtures.FullName 'quote-assets'
    $null=[IO.Directory]::CreateDirectory($quoteAssets)
    $quoteSource = Join-Path $quoteAssets 'LiveReading.cs'
    $quoteCode = "SKIP-FIRST`r`nSKIP-SECOND`nREAD-THREE`nREAD-FOUR`nREAD-FIVE`nSKIP-LAST`n"
    $directive = 'include::{imagesdir}/LiveReading.cs[lines=3..3]'
    $unsaved = "= Live quote`r`n:imagesdir: quote-assets`r`n`r`n[source,csharp]`n----`r`n$directive`n----`r`n`r`nNeighbor"
    [IO.File]::WriteAllText($quoteSource,$quoteCode,$withBom)
    [IO.File]::WriteAllText($liveQuoteFile,$unsaved,$withBom)
    Use-FilePicker $liveQuoteFile
    Assert-PreviewText @('READ-THREE') @('READ-FOUR','READ-FIVE')
    Select-LiveLine '原文 6 行目' $directive
    Assert-PreviewText @('READ-THREE','引用元と範囲') @('READ-FOUR','READ-FIVE')
    $null=Assert-PreviewFillsWindow 'live-quote-selected' '文書のプレビュー'
    $excerpt=Wait-Until -Description 'Selected quotation excerpt' -Condition { Find-RevealedName '引用内容（読み取り専用）' ([System.Windows.Automation.ControlType]::Group) $true }
    Click-VisibleButton $excerpt -Pointer
    Send-OwnedMenuKey '{ESC}'
    $null=Wait-Until -Description 'Selected quote closes after repeating the pointer click and Escape' -Condition {
        $shown=Get-PreviewText -Observe @('READ-THREE')
        !$shown.Contains('引用元と範囲') -and $shown.Contains('READ-THREE') -and !$shown.Contains('READ-FOUR') -and !$shown.Contains('READ-FIVE') -and $null -eq (Read-ListEditor '原文 6 行目')
    }
    $null=Assert-PreviewFillsWindow 'live-quote-reclick-escape' '文書のプレビュー'
    Select-LiveLine '原文 6 行目' $directive
    Send-OwnedMenuKey '{END}{LEFT}{BACKSPACE}5'
    Select-LiveLine '段落 9 行目' 'Neighbor'
    Assert-PreviewText @('READ-THREE','READ-FOUR','READ-FIVE') @('SKIP-SECOND','SKIP-LAST','引用元を取得できません')
    if ([IO.File]::ReadAllText($liveQuoteFile) -cne $unsaved) {throw 'Changing a live quote saved the document.'}
    $null=Assert-PreviewFillsWindow 'live-quote-before-save' '文書のプレビュー'
    Open-MenuCommand 'ファイル' '文書を保存'
    $expectedQuote = $unsaved.Replace('lines=3..3','lines=3..5')
    $null = Wait-Until -Description 'Only the citation range changed (BOM and mixed EOL)' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($liveQuoteFile)) -ceq [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($expectedQuote)))
    }
    Use-FilePicker $liveQuoteFile
    Assert-PreviewText @('READ-THREE','READ-FOUR','READ-FIVE','Neighbor') @('SKIP-FIRST','SKIP-LAST')
    if ([IO.File]::ReadAllText($quoteSource) -cne $quoteCode) {throw 'Quote source changed.'}
    Write-Host 'PASS: live quote with imagesdir refresh before save, mixed EOL, reopen, unchanged citation source.'

    # Four full-size sources share the 4 MiB limit. Removing a citation must
    # release its contribution before Save, and Undo must restore source order.
    $budgetPath = Join-Path $fixtures.FullName 'live-budget.adoc'
    $budgetLines = @('= Budget','')
    for ($i=0; $i -lt 5; $i++) {
        $prefix = "QUOTA-FILE-$i`n"
        [IO.File]::WriteAllText((Join-Path $quoteAssets "Q$i.cs"),$prefix+('x'*(1048576-$prefix.Length)),[Text.UTF8Encoding]::new($false))
        $budgetLines += @('[source]','----',"include::quote-assets/Q$i.cs[lines=1]",'----','')
    }
    $budgetLines += 'Neighbor'
    $budgetText = $budgetLines -join "`r`n"
    [IO.File]::WriteAllText($budgetPath,$budgetText,$withBom)
    Use-FilePicker $budgetPath
    function Assert-LiveQuota([bool]$Removed) {
        $wanted=@('QUOTA-FILE-1','QUOTA-FILE-2','QUOTA-FILE-3') + $(if($Removed){@('ordinary source','QUOTA-FILE-4')}else{@('QUOTA-FILE-0','合計4 MiB')})
        $unwanted=@('引用を取得中') + $(if($Removed){@('QUOTA-FILE-0','合計4 MiB')}else{@('QUOTA-FILE-4')})
        $null=Wait-Until -Description 'Current live quote quota and matching text' -Condition {
            $actual=Get-PreviewText -Observe $wanted
            if (@($wanted|Where-Object{!$actual.Contains($_)}).Count -or @($unwanted|Where-Object{$actual.Contains($_)}).Count) {return}
            return $true
        }
    }
    Assert-LiveQuota $false
    $firstDirective='include::quote-assets/Q0.cs[lines=1]'
    Select-LiveLine '原文 5 行目' $firstDirective
    Send-OwnedMenuKey '^a'
    [Windows.Forms.Clipboard]::SetText('ordinary source')
    Send-OwnedMenuKey '^v'
    Select-LiveLine '段落 28 行目' 'Neighbor' -RenderedText
    Assert-LiveQuota $true
    Send-OwnedMenuKey '^z'
    # Wait for all five citations to settle before measuring the next pointer target.
    # Restoring the quote changes its height as asynchronous results replace waiting text.
    Assert-LiveQuota $false
    Select-LiveLine '段落 28 行目' 'Neighbor' -RenderedText
    Assert-LiveQuota $false
    $null=Assert-PreviewFillsWindow 'live-budget-undo' '文書のプレビュー'
    Send-OwnedMenuKey '^y'
    Assert-LiveQuota $true
    Select-LiveLine '段落 28 行目' 'Neighbor' -RenderedText
    Assert-LiveQuota $true
    $null=Assert-PreviewFillsWindow 'live-budget-redo' '文書のプレビュー'
    if ([IO.File]::ReadAllText($budgetPath) -cne $budgetText) {throw 'Editing a live quote wrote the document.'}
    Open-MenuCommand 'ファイル' '文書を保存'
    $budgetExpected=$budgetText.Replace($firstDirective,'ordinary source')
    $null=Wait-Until -Description 'Removed quote saved as ordinary source' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($budgetPath)) -ceq [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($budgetExpected)))
    }
    Use-FilePicker $budgetPath
    Assert-LiveQuota $true
    Write-Host 'PASS: live quote quota release, undo, redo, exact save and reopen.'

    # A hidden attribute and duplicate comments are physical source in the same editor.
    $sourceEdit=Join-Path $fixtures.FullName 'catalog-local-source.adoc'
    $original="= Metadata`r`n:station: East`r`n`r`nLoc: {station}`n`n// Same`r`n`r`n// Same`r`n`r`nEnd"
    [IO.File]::WriteAllText($sourceEdit,$original,$withBom)
    Use-FilePicker $sourceEdit
    $documentSettings=Wait-Until -Description 'Document source disclosure' -Condition { Find-RevealedName '文書設定・非表示の原文' ([System.Windows.Automation.ControlType]::Button) $true }
    Click-VisibleButton $documentSettings -Pointer
    Select-LiveLine '原文 2 行目' ':station: East'
    Send-OwnedMenuKey '{END}{BACKSPACE 4}West'
    Select-LiveLine '原文 8 行目' '// Same'
    Send-OwnedMenuKey '{END}{BACKSPACE 4}Later'
    Open-MenuCommand 'ファイル' '文書を保存'
    $newSource=$original.Replace(':station: East',':station: West').Replace("// Same`r`n`r`nEnd","// Later`r`n`r`nEnd")
    $null=Wait-Until -Description 'Exact source regions, BOM and line endings' -Condition {
        [Convert]::ToBase64String([IO.File]::ReadAllBytes($sourceEdit)) -ceq
        [Convert]::ToBase64String([byte[]]($withBom.GetPreamble()+$withBom.GetBytes($newSource)))
    }
    Use-FilePicker $sourceEdit
    Open-MenuCommand '表示' '文書のプレビュー'
    Assert-PreviewText @('Loc: West','End') @('// Later',':station: West')
    Write-Host 'PASS: edited hidden metadata and one duplicate comment; reopened attribute resolved.'

    foreach ($kind in @('paragraph','list')) {
        $boundaryPath = Join-Path $fixtures.FullName "syntax-boundary-$kind.adoc"
        $boundaryOriginal = "= Title`r`n`r`n== Section`nBody"
        [IO.File]::WriteAllText($boundaryPath, $boundaryOriginal, $withBom)
        Use-FilePicker $boundaryPath
        Select-LiveLine '見出し 3 行目'
        Send-OwnedMenuKey '+{F10}'
        $choice = if ($kind -eq 'paragraph') { '段落' } else { '箇条書き' }
        $option = Wait-Until -Description "Inline $choice option" -Condition {
            Find-RevealedName $choice ([System.Windows.Automation.ControlType]::ListItem) $true
        }
        Click-VisibleButton $option -Pointer
        $replacement = if ($kind -eq 'paragraph') { 'Section' } else { '* Section' }
        $null = Wait-Until -Description "GUI replaced heading with $kind" -Condition {
            (Get-PickerItem '要素の AsciiDoc 構文' $true).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq $replacement
        }
        Select-LiveLine '段落 4 行目' 'Body'
        Send-OwnedMenuKey '{END}'
        Send-OwnedMenuKey '!'
        $null = Wait-Until -Description 'Adjacent Body edited without leaving the document' -Condition {
            $raw=Get-PickerItem '要素の AsciiDoc 構文' $true
            $raw -and $raw.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -ceq 'Body!'
        }
        if ([IO.File]::ReadAllText($boundaryPath) -cne $boundaryOriginal) { throw 'Boundary replacement wrote before Save.' }
        Open-MenuCommand 'ファイル' '文書を保存'
        $expectedBoundary = "= Title`r`n`r`n$replacement`n`r`nBody!"
        $boundaryBytes = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes($expectedBoundary))
        $null = Wait-Until -Description 'Boundary replacement preserves other bytes' -Condition {
            [Convert]::ToBase64String([IO.File]::ReadAllBytes($boundaryPath)) -ceq [Convert]::ToBase64String($boundaryBytes)
        }
        Use-FilePicker $boundaryPath
        Open-MenuCommand 'ファイル' 'HTML として保存'
        $boundaryHtml = Join-Path $fixtures.FullName "syntax-boundary-$kind.html"
        Set-PickerInput 'HTML の保存先' $boundaryHtml
        Use-PickerItem 'この場所に HTML を保存'
        $null = Wait-Until -Description "Reopened $kind and Body are separate blocks" -Condition {
            if (!(Test-Path -LiteralPath $boundaryHtml)) { return $false }
            $rendered = [IO.File]::ReadAllText($boundaryHtml)
            $rendered -match '<p>Body!</p>' -and $(if ($kind -eq 'list') {
                $rendered -match '(?s)<li>\s*<p>Section</p>\s*</li>'
            } else { $rendered -match '<p>Section</p>' })
        }
        Select-LiveLine '段落 5 行目' 'Body!'
        Send-OwnedMenuKey '{ESC}'
    }
    Write-Host 'PASS: GUI heading-to-paragraph/list changes preserve independent adjacent Body after saving and reopening.'

    $structuredPath = Join-Path $fixtures.FullName 'visual-table-quote.adoc'
    $structured = "= Direct edit`r`n`r`n[cols=`"1,1,1`"]`n|===`n| Same  | Same | Same`r`n|===`r`n`r`n[quote,Author]`n____`nOriginal quote`n____`r`n"
    [IO.File]::WriteAllText($structuredPath, $structured, $withBom)
    Use-FilePicker $structuredPath
    Open-MenuCommand '表示' '一行テキスト編集'
    Edit-RenderedLine '表のセル 5 行目 1 番目' 'Canceled cell'
    Send-OwnedMenuKey '{ESC}'
    Edit-RenderedLine '表のセル 5 行目 2 番目' 'Updated cell'
    Edit-RenderedLine '引用本文 10 行目' 'Canceled quote'
    Send-OwnedMenuKey '{ESC}'
    Edit-RenderedLine '引用本文 10 行目' 'Updated quote'
    Edit-RenderedLine '表のセル 5 行目 3 番目' '*format*'
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'Unsupported cell content keeps editor open' -Condition { Find-RevealedName '5 行目は一行の通常の文章を入力してください。記法や改行はソース表示で編集できます。' }
    if ([IO.File]::ReadAllText($structuredPath) -cne $structured) { throw 'Invalid cell content changed the file.' }
    Click-VisibleButton (Wait-Until -Description 'Return to invalid cell' -Condition { Get-PickerItem '表のセル 5 行目 3 番目' $true }) -Pointer
    Send-OwnedMenuKey '{ESC}'
    $null = Assert-PreviewFillsWindow 'document-table-quote-edit' '文書の直接編集'
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'Cell and quote saved' -Condition { Find-RevealedName '文書を保存しました。' }
    $expectedStructured = $structured.Replace('| Same  | Same | Same', '| Same  | Updated cell | Same').Replace('Original quote','Updated quote')
    $bytes = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes($expectedStructured))
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($structuredPath)) -cne [Convert]::ToBase64String($bytes)) { throw 'Table or quote changed untouched source bytes.' }
    Use-FilePicker $structuredPath
    # WebView2 exposes ordinary preview table cells as DataItem, not Text.
    # Read one table at a time so duplicate UIA roots cannot inflate the cell count.
    $tableCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Table)
    $cellCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::DataItem)
    $null = Wait-Until -Description 'Actual reopened table: Same, Updated cell, Same' -Condition {
        foreach ($root in @(Get-PreviewRoots)) {
            foreach ($table in $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $tableCondition)) {
                $names = @(foreach ($cell in $table.FindAll([System.Windows.Automation.TreeScope]::Descendants, $cellCondition)) {
                    if ($cell.Current.Name) { $cell.Current.Name }
                })
                if ($names.Count -eq 3 -and ($names -join '|') -ceq 'Same|Updated cell|Same') { return $true }
            }
        }
    }
    Assert-PreviewText @('Updated quote','— Author') @('Canceled cell','Canceled quote','*format*','Original quote')
    Write-Host 'PASS: direct cell and quoted paragraph, Escape, refused markup, untouched adjacent cells, byte-exact save and reopen.'
    $visualDoc = Join-Path $fixtures.FullName 'visual-edit.adoc'
    $original = "= Heading`r`n`r`nSame text`n`nSame text`r`n`r`n== Section`n`n[source]`n----`nSame text`n----`n"
    [IO.File]::WriteAllText($visualDoc,$original,$withBom)
    $before = (Get-FileHash -LiteralPath $visualDoc).Hash
    Use-FilePicker $visualDoc
    Open-MenuCommand '表示' '一行テキスト編集'
    Edit-RenderedLine '見出し 1 行目' 'New heading'
    # Request native close immediately, without first waiting for the dirty indicator.
    $null = $process.CloseMainWindow()
    $back = Wait-Until -Description 'Visual close checked live text' -Condition { Find-VisibleName '編集に戻る' }
    Click-VisibleButton $back
    Edit-RenderedLine '段落 3 行目' 'Canceled'
    Send-OwnedMenuKey '{ESC}'
    Edit-RenderedLine '段落 5 行目' 'New paragraph'
    $null = Assert-PreviewFillsWindow 'document-direct-edit' '文書の直接編集'
    if ((Get-FileHash -LiteralPath $visualDoc).Hash -ne $before) { throw 'Direct input changed the file before save.' }
    Open-MenuCommand '表示' 'ソース表示'
    $expected = $original.Replace('= Heading','= New heading').Replace("Same text`r`n`r`n== Section","New paragraph`r`n`r`n== Section")
    $source = Wait-Until -Description 'Immediate visual edit reached source' -Condition { Get-PickerItem 'AsciiDoc ソース' $true }
    if ($source.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -cne $expected.Replace("`r`n","`n")) { throw 'Heading, paragraph, canceled edit or untouched source did not round-trip.' }
    Open-MenuCommand '表示' '一行テキスト編集'
    Edit-RenderedLine '見出し 7 行目' 'Edited section'
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'Actual visual save' -Condition { Find-RevealedName '文書を保存しました。' }
    $expected = $expected.Replace('== Section','== Edited section')
    $bytes = [byte[]]($withBom.GetPreamble() + $withBom.GetBytes($expected))
    if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($visualDoc)) -cne [Convert]::ToBase64String($bytes)) { throw 'Visual save changed unexpected BOM, CRLF, LF, syntax or a repeated paragraph.' }
    Use-FilePicker $visualDoc
    Assert-PreviewText @('New heading','New paragraph','Edited section','Same text') @('Canceled')
    Open-MenuCommand '表示' '一行テキスト編集'
    Edit-RenderedLine '段落 3 行目' 'First draft'
    [IO.File]::WriteAllText($visualDoc,'= Changed externally',$withBom)
    Open-MenuCommand 'ファイル' '文書を保存'
    $null = Wait-Until -Description 'Visual conflict retained editor' -Condition { Find-RevealedName '文書が外部で変更されました。編集内容を保持しています。別途内容を確認してください。' }
    Edit-RenderedLine '段落 3 行目' 'After conflict'
    Open-MenuCommand 'ファイル' '文書を開く'
    Use-PickerItem '開くのを取り消す'
    Edit-RenderedLine '段落 3 行目' 'After cancel'
    Open-MenuCommand '表示' '文書のプレビュー'
    Assert-PreviewText @('After cancel','New paragraph') @('First draft','After conflict')
    if ([IO.File]::ReadAllText($visualDoc) -cne '= Changed externally') { throw 'Visual conflict overwrote external content.' }
    Write-Host 'PASS: rendered heading and repeated paragraph, native unsaved close/cancel, line undo, source switch, byte-exact save/reopen, resumed editing after conflict and canceled open.'

}
finally {
    [IO.Directory]::Delete($fixtures.FullName, $true)
}
