---
title: "Folders are deleted with DeleteTree, because Directory.Delete fails on read-only files that 7-Zip restores"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 8, tokens: 60647 }
id: l-aaaeb7c3
scope: repo
status: active
src: agent
touches:
  - manual.ko.md
  - native/src/engine.cpp
  - src/DriverPack.cs
  - src/DriverService.cs
  - native/README.md
---

## Decided
In the C# code, always delete folders with DeleteTree, never with Directory.Delete(x, true). DeleteTree clears the read-only bit first and does not follow links. Every temp folder of a run sits under one %TEMP%\drvinst_run_* folder, which is cleaned the same way as the 7-Zip folder (a delete-on-close inuse file).

## Tried and ruled out
Blaming killed runs alone for the 511 piled-up drvinst_inf_* folders. The main cause was read-only files: 7-Zip restores the read-only bit from the pack, and .NET Directory.Delete then throws UnauthorizedAccessException. The catch hid that error, so even a normal run left one folder per read-only pack. The old build showed this.

## Watch out
- "설치 후 삭제" (DoneWith) used the same call and could fail silently in the same way.
- Old-format folders that sit straight in %TEMP% (inf, idx, pack, x, merge) are deleted only after a day, because an older version may still be running. Other drvinst_* names, such as the drvinst_<date> install folder, are never touched.

In the code: DeleteTree, ClearReadOnly, RunTempDir and DeleteStaleTempDirs in src/DriverService.cs; RunTempDir and DeleteStaleTempDirs in native/src/engine.cpp.
