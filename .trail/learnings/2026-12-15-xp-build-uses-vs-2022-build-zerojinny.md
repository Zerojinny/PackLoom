---
title: "XP build uses VS 2022 Build Tools v141 with paths set by hand, not vcvarsall"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 53, tokens: 709899 }
id: l-076cda15
scope: repo
status: active
src: agent
touches:
  - native/README.md
  - native/build.cmd
  - native/src/app.cpp
  - native/src/engine.cpp
  - native/src/engine.h
  - manual.ko.md
  - src/DriverService.cs
  - src/MainForm.cs
  - src/Program.cs
  - README.md
---

## Decided
The XP build of the C++ installer (native\) uses MSVC 14.16 (v141) from VS 2022 Build Tools, installed beside VS 2026. VS 2026's installer no longer offers "C++ Windows XP Support for VS 2017 (v141) tools". VS 2022 Build Tools still does: components Microsoft.VisualStudio.Component.VC.v141.x86.x64 and Microsoft.VisualStudio.Component.WinXP.

## Tried and ruled out
- `vcvarsall.bat <arch> -vcvars_ver=14.16` from the Build Tools install. It prints "Environment initialized" but sets no compiler: cl stays missing and VCToolsInstallDir is empty. The reason is that Common7\Tools\vsdevcmd\ext has no vcvars.bat, because only the v141 components were added. So build.cmd sets PATH, INCLUDE and LIB itself and does not call vcvarsall.
- `vswhere -latest`. It returns VS 2026, which has no 14.16. Search every instance with `vswhere -all`.

## Watch out
- The SDK folder is `C:\Program Files (x86)\Microsoft SDKs\Windows\v7.1A`, with a "v" at the front, not `7.1A`.
- MSVC 14.16 still needs the UCRT from a Windows 10 SDK. Use the oldest one present (10.0.10240.0, the one paired with v141_xp).
- After a build, check with dumpbin: the subsystem must be 5.01 (x86) or 5.02 (x64), and there must be no Vista+ imports such as InitializeCriticalSectionEx or Fls*.

In the code: native/build.cmd (the XP branch sets MSVC, KITS, UCRT and SDK71LIB, then jumps to the build step), native/README.md (Build section).
