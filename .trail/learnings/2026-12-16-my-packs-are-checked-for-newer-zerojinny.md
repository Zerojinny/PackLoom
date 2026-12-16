---
title: "My packs are checked for newer drivers per hardware ID, only by drivers that run on the same Windows"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 31, tokens: 248551 }
id: l-e0578862
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - manual.ko.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/MainForm.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
  - src/ListsForm.cs
---

## Decided
"내 팩 관리" checks a pack made here against a source, per hardware ID (per architecture): the newest source INF that serves the ID wins, but only one that also runs wherever the old one did: its models section's minimum Windows (NTamd64.10.0...22000 = build 22000) may not be higher, and when both have signed catalogs the new one must be signed for every Windows the old one is. Same-version INFs are found by ID when SDIO renamed its packs. IDs with only older drivers or none are "소스에 없음" and a rebuild drops them. The user chose to keep the record inside the pack (drvpack.txt), over a file beside it or a central folder.

## Tried and ruled out
- Newest by DriverVer alone: on a real SDIO check a Windows 11-only AMS mailbox driver (11x64, build 22000 sections) replaced Windows 10 ones, and Windows 10 drivers replaced 8/8.1 ones. The two Windows guards cut "새 버전" against the pack's own source from 14 to 9 of 30.
- Putting drvpack.txt in the staged folder before compressing: the solid .7z (-mqs sorts by extension, .txt near the end) would need most of the pack decompressed to read it. It is added afterwards with `7z a`, which writes it as a block of its own: 0.12 s to read from a 24 MB pack.

## Watch out
- Checking against the very source the pack came from can still show "새 버전": SDIO keeps several versions of one driver, and a hand-ticked older one has newer siblings.
- A rebuild uses "newest per ID", not the PC lists the pack may have been picked with; re-running PickForPcs on the stored lists would be the next step.
- Packs are built as <name>.building.<ext> and swapped in, because PackFolder deletes the target first: a failed rebuild under the same name used to lose the old pack.
- MergePacks skips drvpack.txt: the source packs' records are not true of the merged one.

In the code: src/MyPacks.cs (ArchIds, CatOs, CheckPack, AddManifest, ReadManifest, TestMyPack), src/MyPacksForm.cs, src/DriverPack.cs (BuildDriverPack), src/PackForm.cs (Rebuild, Make).
