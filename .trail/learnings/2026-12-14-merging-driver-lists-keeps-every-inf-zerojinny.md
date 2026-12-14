---
title: Merging driver lists keeps every INF once and warns when the lists come from different sources
author: Zerojinny
date: 2026-12-14
branch: master
cost: { minutes: 10, tokens: 31854 }
id: l-3a5a6efc
scope: repo
status: active
src: agent
touches:
  - src/Program.cs
  - src/DriverService.cs
  - src/MainForm.cs
---

## Decided
User request: the driver pack window can merge several saved driver lists into one. It keeps every INF once (case-insensitive, first-seen order) and saves the result by name in the selections folder, the same way "save ticked INFs" does.
INF paths in a list are relative to its source. Lists from different sources therefore only fit together if those sources hold the same packs, for example the same SDIO copy on another drive. The merge doesn't refuse them: it shows the sources, asks, and saves under the first source.

## Watch out
Sources that differ only in letter case count as one source.

In the code: DriverService.MergeSelections (DriverPack.cs), PackForm.MergeSelections, menu item "여러 목록 병합..."; selftest merges a.drvsel and b.drvsel.
