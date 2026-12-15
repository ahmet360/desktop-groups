# Puts every grouped icon back on the desktop and removes the group shortcuts.
# Reads manifest.json (written when the groups were first made) and added.tsv (items dragged in later).
# Right-click, "Run with PowerShell".
$root = $PSScriptRoot
$desktop = [Environment]::GetFolderPath('Desktop')

function Restore($from, $to, $copied) {
    if (-not $to -or -not (Test-Path -LiteralPath $to)) { return }
    if ($copied) {
        # Shared-desktop items were copied, not moved: restore to your own desktop if the original is gone.
        if (-not (Test-Path -LiteralPath $from)) { Move-Item -LiteralPath $to -Destination (Join-Path $desktop (Split-Path $to -Leaf)) }
        else { Remove-Item -LiteralPath $to -Recurse }
    } elseif (Test-Path -LiteralPath $from) {
        Write-Warning "Left in the group, because something with the same name is back at $from : $to"
    } else {
        Move-Item -LiteralPath $to -Destination $from
    }
}

# Items dragged in later, newest first.
$log = Join-Path $root 'added.tsv'
if (Test-Path -LiteralPath $log) {
    $rows = @(Get-Content -LiteralPath $log -Encoding UTF8 | Where-Object { $_ } | ForEach-Object { , ($_ -split "`t") })
    [array]::Reverse($rows)
    foreach ($r in $rows) { Restore $r[0] $r[1] ($r[2] -eq 'copy') }
    Remove-Item -LiteralPath $log
}

# Original groups. PowerShell sometimes wrapped part of the list as { value: [...], Count: n }; unwrap it.
$manifestPath = Join-Path $root 'manifest.json'
if (Test-Path -LiteralPath $manifestPath) {
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $entries = foreach ($m in $manifest) { if ($m.PSObject.Properties['value']) { $m.value } else { $m } }
    foreach ($m in $entries) {
        if ($m.shortcut) { continue }
        Restore $m.from $m.to $m.public
    }
}

# Every group shortcut on the desktop (they all point at GroupPopup.exe), including "New group".
$exe = Join-Path $root 'GroupPopup.exe'
$ws = New-Object -ComObject WScript.Shell
Get-ChildItem $desktop -Filter *.lnk | Where-Object { $ws.CreateShortcut($_.FullName).TargetPath -eq $exe } | Remove-Item
"Done. Icons are back on the desktop (Windows chooses their positions)."
