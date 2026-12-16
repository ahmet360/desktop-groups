# Desktop Groups

Phone-style folders for the Windows desktop. Each group is a single desktop icon showing a 2×2 preview
of what's inside. Click it and the group's contents pop up as a grid at the cursor. Click an item to launch it;
click anywhere else or press Esc to close.

![Group icons on the desktop, each showing a 2x2 preview of its contents, plus the New group drop target](docs/desktop-icons.png)

![An open group: the Roguelikes popup showing five game icons in a grid](docs/popup.png)

## Using it

| To do this | Do this |
| --- | --- |
| Add icons to a group | Drag them onto the group's desktop icon, or into the open popup |
| Make a new group | Drag one or more icons onto the **New group** desktop icon and name it (or double-click it for an empty group) |
| Take an icon out | Drag it out of the popup onto the desktop (or any folder), or right-click it → **Move back to desktop** |
| Open the group's real folder | Right-click inside the popup → **Open group folder** |

The preview icon updates whenever a group's contents change.

Icons on the shared Public desktop (apps installed for all users) need admin rights to move, so they are
copied into the group instead. The original stays on the desktop until you delete it.

## Install

Needs Windows 10/11. No other installs: it compiles with the .NET Framework compiler that ships with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

This builds `GroupPopup.exe` into `Documents\DesktopGroups`, copies the helper scripts next to it,
and creates the **New group** desktop icon. Each folder in `Documents\DesktopGroups` (except `_icons`) is a group.

## Files

| File | What it does |
| --- | --- |
| `GroupPopup.cs` | The whole app: popup, drag in and out, icon builder, new-group dialog |
| `Build.ps1` | Compile and install |
| `scripts/Refresh-GroupIcons.ps1` | Rebuild all group icons and shortcuts |
| `scripts/New-Group.ps1` | Make an empty group |
| `scripts/Undo-Groups.ps1` | Put every grouped icon back on the desktop and remove the group icons |
| `setup/` | One-time scripts that turned rows of desktop icons into groups by their on-screen position |

## Command line

```text
GroupPopup.exe "<group folder>"                    show the popup
GroupPopup.exe "<group folder>" <file> [<file>...] add files to the group, then show it
GroupPopup.exe --new [<file>...]                   name and create a new group from the files
GroupPopup.exe --refresh [<group name>]            rebuild icons and desktop shortcuts
```
