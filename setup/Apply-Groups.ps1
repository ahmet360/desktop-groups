# Turns the rows of icons on the right side of the desktop into popup groups.
# Each group becomes a folder under Documents\DesktopGroups plus one desktop shortcut that opens GroupPopup.
# Items on the user's desktop are moved; items on the shared Public desktop are copied (removing those needs admin).
# Writes manifest.json so Undo-Groups.ps1 can put everything back.
param([switch]$WhatIf)

$here = $PSScriptRoot
$root = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'DesktopGroups'
$exe = Join-Path $root 'GroupPopup.exe'
$desktop = [Environment]::GetFolderPath('Desktop')
$public = Join-Path $env:PUBLIC 'Desktop'

# Row (y position) -> label. Rows are the user's own grouping; the row of real folders (y=786) is left alone.
$labels = [ordered]@{
    2 = 'Story'; 100 = 'Multiplayer'; 198 = 'Long plays'; 296 = 'Roguelikes'; 394 = 'Casual'; 492 = 'Game tools & VR'
    590 = 'Mods'; 688 = 'Launchers'; 884 = 'Peripherals'; 982 = 'Remote & utilities'; 1080 = 'AI & creative'; 1178 = 'System & dev'
}
$rightSideFromX = 3200   # everything left of this stays where it is

$layout = & "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'Get-DesktopLayout.ps1') | ConvertFrom-Json
$files = @(Get-ChildItem $desktop -Force) + @(Get-ChildItem $public -Force) | Where-Object { -not $_.PSIsContainer -and $_.Name -ne 'desktop.ini' }

$manifest = @()
foreach ($entry in $labels.GetEnumerator()) {
    # Enumerate pairs: indexing an ordered dictionary with a number picks by position, not by key.
    $y = $entry.Key; $label = $entry.Value
    $dir = Join-Path $root $label
    $members = $layout | Where-Object { $_.y -eq $y -and $_.x -ge $rightSideFromX } | Sort-Object x
    "[$label] $(@($members).Count) items"
    if (-not $WhatIf) { New-Item -ItemType Directory -Force $dir | Out-Null }
    foreach ($m in $members) {
        # Desktop shows shortcuts without their extension and .exe files with it.
        $file = $files | Where-Object { $_.Name -eq $m.name -or $_.BaseName -eq $m.name } | Select-Object -First 1
        if (-not $file) { "   NOT FOUND on disk: $($m.name)"; continue }
        $isPublic = $file.DirectoryName -eq $public
        $dest = Join-Path $dir $file.Name
        "   $(if ($isPublic) { 'copy' } else { 'move' })  $($file.Name)"
        if ($WhatIf) { continue }
        if ($isPublic) { Copy-Item -LiteralPath $file.FullName -Destination $dest -Force }
        else { Move-Item -LiteralPath $file.FullName -Destination $dest -Force }
        $manifest += [pscustomobject]@{ group = $label; from = $file.FullName; to = $dest; public = $isPublic; x = $m.x; y = $m.y }
    }
}
if ($WhatIf) { return }

# Group icons and desktop shortcuts
$icons = Join-Path $root '_icons'
New-Item -ItemType Directory -Force $icons | Out-Null
$ws = New-Object -ComObject WScript.Shell
foreach ($label in $labels.Values) {
    $dir = Join-Path $root $label
    $ico = Join-Path $icons "$label.ico"
    Start-Process $exe -ArgumentList "--makeicon `"$dir`" `"$ico`"" -Wait
    $lnk = Join-Path $desktop "$label.lnk"
    $s = $ws.CreateShortcut($lnk)
    $s.TargetPath = $exe
    $s.Arguments = "`"$dir`""
    $s.IconLocation = "$ico,0"
    $s.Description = "Group: $label"
    $s.Save()
    $manifest += [pscustomobject]@{ group = $label; shortcut = $lnk }
}
$manifest | ConvertTo-Json | Set-Content (Join-Path $root 'manifest.json') -Encoding utf8
"manifest: $(Join-Path $root 'manifest.json')"
