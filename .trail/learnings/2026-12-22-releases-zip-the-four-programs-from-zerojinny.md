---
title: "Releases zip the four programs from fresh builds, and the version number lives in two files"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 8, tokens: 62041 }
id: l-cd096bd3
scope: repo
status: active
src: agent
touches:
  - README.en.md
  - README.md
  - build.cmd
  - native/build.cmd
  - native/src/app.cpp
  - native/src/version.h
  - native/src/version.rc
  - src/Theme.cs
  - src/Version.cs
---

## Decided
The repo went public at v0.9.0 (2026-12-22, user's call). A release is a GitHub release whose zip holds driverpack_creator.exe and drvsetup.exe (each with its .exe.config), drvcollect.exe, xp\x86 and xp\x64 drvsetupxp.exe, LICENSE and both manuals. 7-Zip, wimlib and their licenses are inside the exes.
Rebuild both (build.cmd and native\build.cmd) right before packing: drvsetupxp had been built before its last source change.
The version is in src\Version.cs (assembly attributes; csc makes the exe's version info) and native\src\version.h (version.rc VERSIONINFO, APP_VERSION). Change both. The About windows show it.

## Tried and ruled out
Releasing first and adding the version afterwards meant moving the tag and replacing the zip. Put the version in before tagging.

## Watch out
Never ship the bin\*.ini files or bin\selections: drvcollect.ini can hold an FTP password. Leave out bin\dev\drvinst.exe (development only).

In the code: build.cmd, native/build.cmd, src/Version.cs, native/src/version.h, native/src/version.rc.
