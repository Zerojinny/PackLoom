---
title: Merged PC device lists keep every PC name and give the same picks as the separate lists
author: Zerojinny
date: 2026-12-12
branch: master
cost: { minutes: 4, tokens: 81449 }
id: l-da260041
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/Collect.cs
  - src/DriverPack.cs
  - src/PackForm.cs
---

## Decided
- Merged device lists keep every PC name in the computer field (comma-separated), and picking counts PCs by distinct names, so a merged list logs the same "PC N대" as the original lists. Merging a merged list with new lists again is safe (same OS+model collapses).
- Merge key is OS (build included) + hardware model key; the devices are deduplicated by IDs + driver version, the same rule picking uses, so merged and unmerged picks are identical (checked on 49 lab lists: 2 files, Best 25 / Installed 26 / All 430 INFs, same either way).
- Merged files go to <folder>\merged, and the folder pick reads only the top level, so a re-pick of the folder does not count PCs twice.

## Watch out
- A bad or half-uploaded list is skipped with a log line instead of failing the whole pick or merge.

In the code: DriverService.DeviceListFiles / MergeDeviceLists / MergedListName (src/DriverPack.cs), PackForm.PickForPcs(files) / MergeLists / LoadLists (src/PackForm.cs).
