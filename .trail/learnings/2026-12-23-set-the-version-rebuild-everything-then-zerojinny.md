---
title: "Set the version, rebuild everything, then zip the programs with the manuals and walkthrough for a release"
author: Zerojinny
date: 2026-12-23
branch: master
cost: { minutes: 1, tokens: 47269 }
id: l-530e2e6c
scope: repo
status: active
replaces: l-45c27fc2
src: agent
touches:
  - build.cmd
  - guide.ko.md
  - guide.en.md
  - native/build.cmd
  - src/Version.cs
  - native/src/version.h
---

## Decided
Before tagging, set the version in src\Version.cs and native\src\version.h. Then run build.cmd and native\build.cmd. The zip holds driverpack_creator and drvsetup (with their .exe.config), drvcollect, xp\x86 and xp\x64 drvsetupxp, LICENSE, both manuals, and the walkthrough (guide.ko.md, guide.en.md with docs\guide\*.png at the same relative path, so the pictures show). The user asked for the walkthrough in every release from now on (2026-12-23).

## Watch out
Never ship bin\*.ini (drvcollect.ini can hold an FTP password), bin\selections or bin\dev\drvinst.exe.

In the code: build.cmd, native/build.cmd, src/Version.cs, native/src/version.h, guide.ko.md, guide.en.md, docs/guide/.
