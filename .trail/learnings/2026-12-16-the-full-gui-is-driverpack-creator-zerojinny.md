---
title: "The full GUI is driverpack_creator.exe, starts on the pack window, and keeps its own ini"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 17, tokens: 62000 }
id: l-d5623882
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - manual.ko.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Program.cs
  - src/SetupProgram.cs
  - tools/gui-smoke.ps1
  - src/Theme.cs
---

## Decided
The full GUI is built as driverpack_creator.exe (was drvinst-gui.exe). Its first window is the driver pack window; a "드라이버 설치..." button opens the install window (MainForm) as an owned window, reusing an open one. drvsetup.exe still starts straight in the install window.
driverpack_creator.exe keeps its own driverpack_creator.ini. The user chose this over renaming the shared drvinst.ini: drvinst.exe, drvsetup.exe and the C++ drvsetupxp keep drvinst.ini / drvsetup.ini. So settings changed in the GUI (SDIO index place, extract folder, last source) no longer reach drvinst.exe.

## Watch out
- Which ini is used follows the running exe's file name (Environment.GetCommandLineArgs()[0]); renaming the exe changes the ini it reads.
- 관리자로 다시 실행 from the install window restarts the whole program with "/install" and closes the pack window (the owner). Closing only the install window would leave an unelevated pack window behind, and the new process would open on the pack window.
- In MainForm, Owner != null means it was opened from the pack window (driverpack_creator); drvsetup's install window has no owner.

In the code: build.cmd, src/MainForm.cs (GuiProgram.Start, Elevate, tools menu OpenPack), src/PackForm.cs (OpenInstall, _installBtn), src/DriverService.cs (FindSettingsFile).
