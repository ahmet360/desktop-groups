# Compiles GroupPopup.exe and installs it, with the helper scripts, into Documents\DesktopGroups.
# Then rebuilds every group icon and desktop shortcut. Needs only the .NET Framework that ships with Windows.
param([string]$InstallDir = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'DesktopGroups'))

$ErrorActionPreference = 'Stop'
$csc = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
New-Item -ItemType Directory -Force $InstallDir | Out-Null

# Close any open group popup so the exe can be replaced.
Get-Process GroupPopup -ErrorAction SilentlyContinue | Stop-Process -Force

& $csc /nologo /target:winexe /optimize+ /out:"$InstallDir\GroupPopup.exe" `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll "$PSScriptRoot\GroupPopup.cs"
if ($LASTEXITCODE -ne 0) { throw "compile failed" }

Copy-Item "$PSScriptRoot\scripts\*.ps1" $InstallDir -Force
Start-Process "$InstallDir\GroupPopup.exe" -ArgumentList '--refresh' -Wait
"Installed to $InstallDir"
