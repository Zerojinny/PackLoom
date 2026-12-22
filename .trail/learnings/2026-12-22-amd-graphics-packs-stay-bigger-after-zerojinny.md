---
title: AMD graphics packs stay bigger after a rebuild because old INFs keep old GPUs no newer driver supports
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 696 }
id: l-d0e59c4a
scope: repo
status: active
src: agent
touches:
  - src/MyPacks.cs
---

## Decided
The user chose to keep this (2026-12-22): an old AMD INF stays in a rebuilt pack when even a few of its IDs have no newer driver. AMD INFs serve 400–1400 IDs each, so a few dozen old GPUs keep a folder of hundreds of MB. Dropping it would leave those GPUs without a driver. A pack picked with "장치별 최적 1개" is smaller because it lacks them. To make a smaller pack for known PCs, pick it with PC lists.

## Tried and ruled out
- Blaming the Windows build rule (the Intel cause): with the later-build rule the AMD INFs still stay. On real SDIO, 23.20.788.0 kept 39 of 860 IDs, FirePro 27.20.14540.4003 kept 55 of 554, and 27.20.15023.1003 kept 29 of 470, all with no newer driver at all.

## Watch out
A Windows 7 INF (26.20.15029.27017, NTamd64.6.1) also stays for IDs that only have Windows 10 drivers, as intended.

In the code: src/MyPacks.cs CheckPack (old INF kept in `equal` for IDs without a stand-in).
