---
title: "My packs are checked for newer drivers per hardware ID; a driver for a later Windows 10 build replaces one for an earlier build, a Windows 11-only one never do…"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 27, tokens: 256746 }
id: l-ae119663
scope: repo
status: active
replaces: l-f1807627
src: agent
touches:
  - lang/en.txt
  - manual.en.md
  - manual.ko.md
  - src/DriverPack.cs
  - src/MyPacks.cs
  - src/MyPacksForm.cs
  - src/PackForm.cs
---

## Decided
A pack is checked per hardware ID (per arch). The newest source INF wins when it runs on the same Windows *version*: the models section's minimum Windows is compared without the build, with Windows 11 (10.0 build 22000 and up) kept apart from Windows 10. Catalog-signed OS must still be a superset. An old INF stays only for the IDs no newer INF serves.
The user asked for this (2026-12-22): a pack rebuilt by 다시 만들기 was 3.7 GB bigger than the same set made fresh with "장치별 최적 1개", because e.g. Intel Arc 31.0.101.4514 (NTamd64.10.0...16225) was kept next to Arc 32.0.101.8974 (10.0...17763). The user chose to drop the old INF; packs no longer cover Windows 10 1709–1803 when a newer driver needs 1809.

## Tried and ruled out
- Exact minimum build (old rule): kept every 1709-era graphics INF beside its replacement.
- Newest by DriverVer alone: Windows 11-only drivers replaced Windows 10 ones on real SDIO.

## Watch out
- SDIO keeps several versions, so even the pack's own source can show "새 버전".
- Rebuild uses newest-per-ID, not the PC lists the pack was picked with. The selection import (고른 INF, sources differ) uses the same InfFinder.For, so it follows the same rule.

In the code: src/MyPacks.cs OsFamily, InfFinder.For, CheckPack; self-test in the my-pack update test; manual.ko.md/manual.en.md INF lists section.
