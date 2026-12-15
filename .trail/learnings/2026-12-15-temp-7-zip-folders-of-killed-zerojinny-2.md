---
title: "Temp 7-Zip folders of killed runs are cleaned by the next run, using a delete-on-close inuse file"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 1, tokens: 2418 }
id: l-9f06fdad
scope: repo
status: active
replaces: l-595aebc0
src: agent
touches:
  - manual.ko.md
  - native/README.md
  - native/src/engine.cpp
  - src/DriverService.cs
---

## Decided
Every run keeps an "inuse" file open in its %TEMP%\drvinst_7z_* folder, with no sharing and delete on close. Windows closes it even when the process is killed. Before the first extract, a run deletes every drvinst_7z_* folder that has no inuse file. This applies to both the C# tools and the C++ installer.

## Tried and ruled out
Deleting only at exit (ProcessExit, atexit). A killed process never runs it, for example a closed console or a PowerShell `| Select-Object -First N`.

## Watch out
- Check creation times before blaming one program for a leftover. The "C#" empty folder actually came from a killed C++ run.
- To test in PowerShell, pass [IO.FileOptions]::DeleteOnClose. A plain 'DeleteOnClose' string binds to the useAsync overload.

In the code: Embedded7z and DeleteStale7zDirs in src/DriverService.cs and native/src/engine.cpp.
