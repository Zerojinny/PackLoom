---
title: A newer driver for a later Windows 10 build replaces the old INF in My packs; a Windows 11-only one never does
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 7, tokens: 3268 }
id: l-24ea06d4
scope: repo
status: active
replaces: l-f1807627
src: agent
touches:
  - manual.en.md
  - manual.ko.md
  - src/MyPacks.cs
---

## Decided
Per hardware ID, the newest INF replaces the old one if it runs on the same Windows version: build ignored, Windows 11 (build 22000+) kept apart. The user chose smaller packs over Windows 10 1709–1803 support. An old INF stays only for IDs no newer INF serves.

## Tried and ruled out
- Exact minimum build: kept old graphics INFs beside their replacements (+3.7 GB).
- Newest by date alone: Windows 11-only drivers replaced Windows 10 ones.

## Watch out
Selection import uses the same check (InfFinder.For).

In the code: src/MyPacks.cs OsFamily, InfFinder.For, CheckPack.
