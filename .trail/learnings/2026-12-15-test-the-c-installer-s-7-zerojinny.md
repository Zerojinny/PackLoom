---
title: "Test the C++ installer's 7-Zip only on packs the C# tools never read, because it reuses their index cache"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 8, tokens: 49202 }
id: l-8cd26066
scope: repo
status: active
src: agent
touches:
  - manual.ko.md
  - native/README.md
  - native/build.cmd
  - native/src/app.cpp
  - native/src/engine.cpp
  - third_party/7zip-x86/7z.dll
  - third_party/7zip-x86/7z.exe
  - third_party/7zip-x86/License.txt
  - native/src/engine.h
---

## Watch out
The C++ installer (native\) also reads the C# tools' index cache, %LOCALAPPDATA%\drvinst\indexes\<base>_<fnv>.drvidx. So once any C# command (drvinst list, the GUI) has read a pack at some path, the C++ build reads that pack without 7-Zip. A test that is meant to exercise 7-Zip then passes even when 7-Zip is missing or broken.

## Tried and ruled out
Checking the embedded 7-Zip by hiding the installed one (ProgramFiles and ProgramW6432 pointed elsewhere) and pointing TEMP at a folder that does not exist, on a pack the C# drvinst had just listed. The pack was still read, through the C# cache, so the test proved nothing.

## Decided
How to test any 7-Zip path in the C++ build:
1. Copy the pack to a new folder that no tool has read before.
2. Run drvsetupxp first, before any C# tool touches that path.
3. To prove the built-in 7-Zip is the one used, also make TEMP unwritable. The pack should then be skipped with "needs 7-Zip".
4. Check that no %TEMP%\drvinst_7z_* folder is left behind.

In the code: native/src/engine.cpp IndexCandidates (cache lookup), Embedded7z / Find7z.
