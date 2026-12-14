---
title: "Automatic restart happens only after an install that actually added a driver, and only in the command-line tool and the install-only window"
author: Zerojinny
date: 2026-12-14
branch: master
cost: { minutes: 6, tokens: 43602 }
id: l-a4ffd019
scope: repo
status: active
src: agent
touches:
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/PackForm.cs
---

## Decided
User choice: after an install, restart Windows N seconds later only if at least one driver was installed, meaning pnputil returned 0 or 3010. If there was nothing to install, or every install failed, there is no restart.
Only drvinst.exe and drvsetup.exe auto-install and restart. drvinst-gui.exe reads the same drvinst.ini but ignores AutoInstall and RebootAfter.
Settings: AutoInstall=1, RebootAfter=N (-1 = never), Source=<folder|pack> (another name for LastSource). The command-line options /auto and /reboot:N take precedence over the ini.
The restart is Windows' own countdown (shutdown /r /t N), which "shutdown /a" cancels. drvsetup's result box also offers Cancel.

## Tried and ruled out
- Restart only when pnputil says a restart is needed (3010): the user preferred restarting after any successful install.
- Restart every time: it would restart PCs where nothing changed.

## Watch out
pnputil can return 0 when it only added the package to the driver store without binding it to a device, and that still triggers the restart.
The command-line values for /auto and /reboot are kept in local variables, never in the static settings: SaveSettings would otherwise write them into the ini.

In the code: DriverService.AutoInstall/RebootAfter/InstalledInfs/TakeAutoArgs/Reboot/CancelReboot; Program.CmdInstall; MainForm.Start, Install(bool auto), ScheduleReboot; selftest checks the argument parsing.
