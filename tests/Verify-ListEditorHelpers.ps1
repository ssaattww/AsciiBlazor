# Shared native UI helpers; both the full suite and isolated history diagnostic use the same checks.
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

function Get-ListEditorLeft([string]$Label) {
    $g=Find-RevealedName $Label ([System.Windows.Automation.ControlType]::Group) $true
    if ($g) { return $g.Current.BoundingRectangle.Left }
}
