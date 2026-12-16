---
title: "My packs are checked for newer drivers per hardware ID, only by drivers that run on the same Windows"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 1, tokens: 2679 }
id: l-f1807627
scope: repo
status: active
replaces: l-e0578862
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
---

## Decided
A pack is checked per hardware ID (per arch): the newest source INF wins only if it runs wherever the old one did (models-section minimum Windows not higher; catalog-signed OS a superset). Same versions are found by ID when SDIO renames packs. The record lives inside the pack (drvpack.txt), the user's choice.

## Tried and ruled out
- Newest by DriverVer alone: Windows 11-only drivers replaced Windows 10 ones on real SDIO.
- drvpack.txt compressed with the drivers: reading it from a solid .7z decompresses most of the pack. It is added afterwards (`7z a`), 0.12 s to read.

## Watch out
- SDIO keeps several versions, so even the pack's own source can show "새 버전".
- Rebuild uses newest-per-ID, not the PC lists the pack was picked with.

In the code: src/MyPacks.cs (CheckPack, ArchIds, CatOs, AddManifest), src/DriverPack.cs (BuildDriverPack builds <name>.building.<ext> then swaps).
