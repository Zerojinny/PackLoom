---
title: "Driver packs are not bundled into one installer exe: over 1 GB it waits 17 s on antivirus, over 4 GB it will not run"
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 21, tokens: 38142 }
id: l-3763e5cb
scope: repo
status: active
src: agent
---

## Decided
Driver packs are not shipped as one exe with the installer inside (drvsetup + pack appended). The user dropped it: little to gain, and measured costs below. A pack stays a separate file (or folder) beside the installer.

## Tried and ruled out
A test exe that only prints "ok", with a real SDIO .7z pack appended, timed on this PC (Defender real-time on, C:\ not excluded; launched from PowerShell, not Explorer):
- up to 0.92 GB appended: first run under 0.5 s.
- 0.92 GB pack + 123 MB more (1.04 GB), 1.08 GB, 3.25 GB: first run about 17 s. It is the size, not the content: the same pack crossed 1 GB and jumped from 0.48 s to 17.7 s.
- 5.2 GB and 11.4 GB: Windows refuses to start it ("not a valid application for this OS platform"). An exe over 4 GB cannot run at all.
- Second runs are 0.03 s (Defender caches the verdict), so the delay hits each PC's first run.
- The same pack as a plain .7z file beside the exe opens in 0.01-0.33 s, even at 11 GB.

## Watch out
Measured with Defender only, one PC. Other antivirus programs may set the limit elsewhere. This PC excludes D:, E:, F:, G:, C:\temp and explorer.exe from scanning, so timing tests must run elsewhere on C:.

In the code: nothing was built; the test scripts were throwaway.
