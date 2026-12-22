---
title: SDIO base update unpacks the next packs while the previous batch is written into the WIM
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 13, tokens: 109635 }
id: l-21d1525a
scope: repo
status: active
src: agent
touches:
  - src/WimBase.cs
  - src/BaseForm.cs
---

## Decided
- Updating the base with 35 new packs (12.3 GB of .7z, 94 GB unpacked) took 39 min. Unpacking ran at about 170 MB/s, so roughly 10 min of that was 7z and the rest was wimlib hashing, compressing (LZX) and writing. Because the two ran one after the other, a batch is now written in a background task while the next packs are unpacked.
- At most one batch is written and one is being unpacked: write() first waits for the previous write. Otherwise temp space would grow without bound.
- The status line shows both jobs ("압축 푸는 중 ... · WIM에 넣는 중 ... 42%"), and log calls go through a lock because both threads write to it.

## Tried and ruled out
- Switching the base to XPRESS to write faster: the existing base is LZX and an update keeps the WIM's compression, so it would need a full rebuild and a bigger file.

## Watch out
- A failed WIM write must not be counted as a failed pack. finish() sets `writing` and leaves it set when the write throws, so the per-pack catch rethrows it. The loop also stops early when the writer is faulted.
- The finally block waits for the writer before it deletes the temp folders. Otherwise wimlib would still be reading them.
- The gain was not measured on real data yet: 7z and wimlib share the CPU, so it may be less than the 10 min of unpacking. Temp needs up to about 10 GB more free space on the WIM's drive.

In the code: UpdateBase in src/WimBase.cs (writer, finish, write, show); BaseBatch = 10 GB; the self-test TestBase runs with BaseBatch = 1, so every write overlaps an unpack.
