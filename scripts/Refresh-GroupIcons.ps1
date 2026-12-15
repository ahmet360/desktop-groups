# Rebuilds every group's preview icon from what is in its folder, makes a desktop shortcut for any
# group folder that does not have one yet, and puts the "New group" drop target on the desktop.
param([string]$Only)   # limit to one group name

$exe = Join-Path $PSScriptRoot 'GroupPopup.exe'
$argList = @('--refresh')
if ($Only) { $argList += "`"$Only`"" }
Start-Process $exe -ArgumentList $argList -Wait
