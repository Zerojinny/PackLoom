---
title: "Drivers are extracted under C:\\drivers unless the ini names another folder; an empty value no longer means the temp folder"
author: Zerojinny
date: 2026-12-14
branch: master
cost: { minutes: 4, tokens: 112312 }
id: l-6c56f0e2
scope: repo
status: active
src: agent
touches:
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
---

## Decided
User request: the default folder for extracting drivers to install is C:\drivers. An ExtractFolder value in the ini wins. The ini is drvinst.ini or drvsetup.ini beside the exe, whichever exists. drvsetup.exe looks at drvsetup.ini first; the other exes look at drvinst.ini first. If neither exists, drvinst.ini is created on first save.
An empty or missing ExtractFolder means C:\drivers, not the temp folder. Older ini files were saved with "ExtractFolder=" (empty), so treating empty as "temp" would have stopped the new default from ever applying to them.

## Watch out
You can no longer choose the temp folder by leaving the value empty. To use it, write its path explicitly.

In the code: DriverService.DefaultExtractFolder, FindSettingsFile, NewInstallDir; the MainForm guide label reads "비우면 C:\drivers".
