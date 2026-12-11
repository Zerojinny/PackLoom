---
title: Driver pack list folds by device class like Device Manager and names INFs by their device description
author: Zerojinny
date: 2026-12-11
branch: master
cost: { minutes: 7, tokens: 154241 }
id: l-c8c81de0
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/PackForm.cs
---

## Decided
The driver pack list looks like Device Manager: one bold header per device class (folds open/closed, collapsed at first) and under it one line per INF named by its device description ("AMD PCI", "AMD PCI 외 2개" when the INF has more models). It stays a virtual ListView with header entries mixed into the display array, not a TreeView: 51k INFs, and the existing checks/filters/status all work on row indices. A header's box ticks its whole (filtered) class and shows a mixed box when only part is ticked.

Device descriptions are now part of every InfRecord model (Desc), so the own index format went from 2 to 3 (old caches and hand-built indexes are stale and rebuilt). SDIO's index already stores the resolved description (model struct offset 8).

## Watch out
[Strings] resolution is now a dictionary built once per INF: with per-model descriptions the old per-call scan of [Strings] would be O(models × strings) on big monitor/graphics INFs.
About 700 SDIO INFs have no models at all (library INFs like SMCLIB.INF); they show their file name.
First listing of all SDIO packs after the format change took 33 s (cache rebuild), then 7.6 s.

In the code: DriverService.cs InfModel.Desc, Strings()/Resolve, SaveIndex/LoadIndex "d picked feature desc fields"; DriverPack.cs InfSummary.Device; PackForm.cs _display/_heads/_open, BuildDisplay, Fold, RowsOf.
