---
title: SDIO base update unpacks the next packs while the previous batch is written into the WIM
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 559 }
id: l-71d3c40b
scope: repo
status: active
replaces: l-21d1525a
src: agent
touches:
  - src/WimBase.cs
---

## Decided
- A 94 GB update took 39 min, about 10 of it unpacking, because unpacking and writing ran one after the other. Now a batch is written in the background while the next packs unpack, at most one of each, so temp space stays bounded.

## Watch out
- A failed write must stop the update, not count as a failed pack: `writing` stays set when finish() throws. Wait for the writer before deleting temp folders, because wimlib still reads them.

In the code: UpdateBase in src/WimBase.cs (writer, finish, write); BaseBatch = 10 GB; TestBase uses BaseBatch = 1 so every write overlaps an unpack.
