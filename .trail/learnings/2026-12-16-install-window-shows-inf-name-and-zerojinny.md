---
title: Install window shows INF name and current → pack version as a second line under each device
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 28, tokens: 286533 }
id: l-168cf0c2
scope: repo
status: active
src: agent
touches:
  - src/MainForm.cs
  - src/Theme.cs
  - manual.ko.md
  - src/DriverService.cs
  - src/Program.cs
  - native/src/engine.cpp
  - src/DriverPack.cs
---

## Decided
The install window's device list shows a second, muted line under the device name: the chosen INF's file name, then "current version → pack version" (pack version only when the device has no driver now). It is one ListView row drawn two lines tall, not a separate column, so drvsetup's simple 장치/상태/판단 view still shows it. drvsetup and drvinst-gui share MainForm, so both get it.

## Watch out
- The list is owner-drawn by the theme; rows only get taller by attaching a SmallImageList whose image is 1 px wide and two text lines high. The theme splits a cell's text on '\n' and draws line 2 muted, so any list using the theme gets this if its text holds a newline.
- INF paths in a folder source look like "pack.7z|dir/x.inf"; Path.GetFileName throws on '|' in .NET Framework, so the name is cut after the last '/', '\' or '|'.
- The PowerShell screenshot test (load the exe by reflection, construct MainForm) writes drvinst.ini beside powershell.exe in System32 as soon as a preview runs (LastSource is saved). Delete it after every run.

In the code: src/MainForm.cs (constructor SmallImageList, FillDevices first column), src/Theme.cs (DrawHeader DrawSubItem).
