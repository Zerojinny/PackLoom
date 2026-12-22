---
title: Rebuilt AMD graphics packs keep old INFs for old GPUs no newer driver supports
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 527 }
id: l-38ebb9ba
scope: repo
status: active
replaces: l-d0e59c4a
src: agent
touches:
  - src/MyPacks.cs
---

## Decided
The user chose this: an old AMD INF stays when some of its IDs have no newer driver. A few dozen old GPUs keep hundreds of MB, but dropping it would leave them without a driver. For a smaller pack, pick with PC lists.

## Tried and ruled out
Blaming the Windows build rule (Intel's cause): on real SDIO the AMD INFs kept IDs with no newer driver at all (e.g. 55 of 554).

In the code: src/MyPacks.cs CheckPack.
