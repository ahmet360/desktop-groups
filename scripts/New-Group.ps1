# Asks for a name and makes an empty group with its own desktop icon.
# Easier: drag icons onto the "New group" desktop icon to make a group from them.
Start-Process (Join-Path $PSScriptRoot 'GroupPopup.exe') -ArgumentList '--new'
