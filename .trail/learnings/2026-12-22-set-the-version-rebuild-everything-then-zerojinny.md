---
title: "Set the version, rebuild everything, then zip the programs for a release"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 533 }
id: l-45c27fc2
scope: repo
status: active
replaces: l-cd096bd3
src: agent
touches:
  - build.cmd
  - native/build.cmd
  - src/Version.cs
  - native/src/version.h
---

## Decided
Before tagging, set the version in src\Version.cs and native\src\version.h. Then run build.cmd and native\build.cmd. The zip holds driverpack_creator and drvsetup (with their .exe.config), drvcollect, xp\x86 and xp\x64 drvsetupxp, LICENSE and both manuals.

## Watch out
Never ship bin\*.ini (drvcollect.ini can hold an FTP password), bin\selections or bin\dev\drvinst.exe.

In the code: build.cmd, native/build.cmd, src/Version.cs, native/src/version.h.
