---
title: "Temp 7-Zip folders of killed runs are cleaned by the next run, using a delete-on-close inuse file"
author: Zerojinny
date: 2026-12-15
branch: master
cost: { minutes: 8, tokens: 47255 }
id: l-595aebc0
scope: repo
status: active
src: agent
touches:
  - manual.ko.md
  - native/README.md
  - native/src/engine.cpp
  - src/DriverService.cs
  - native/build.cmd
  - native/src/app.cpp
  - third_party/7zip-x86/7z.dll
  - third_party/7zip-x86/7z.exe
  - third_party/7zip-x86/License.txt
---

## Decided
The built-in 7-Zip's temp folder (%TEMP%\drvinst_7z_*) is cleaned in two ways, in both the C# tools and the C++ installer:
- At exit, as before.
- On the next run, for folders a killed run left behind.

How the next run tells them apart:
- Every run keeps an "inuse" file open in its folder, with no sharing and delete on close. Windows closes handles even when a process is killed, so the file exists only while its run is alive.
- Before the first extract, a run deletes every drvinst_7z_* folder that has no inuse file. A live copy's folder is left alone.

## Tried and ruled out
- Deleting at exit only (C# ProcessExit, C++ atexit). It never runs when the process is killed: a console window closed, Task Manager, or a pipe closed early. PowerShell's `| Select-Object -First N` kills the native process and reproduces this every time. A kill during the delete leaves an empty folder.
- Blaming the C# tools for an empty leftover folder. Comparing its creation time with the test runs showed it came from a C++ run killed by Select-Object -First. Check the timestamps before naming which program left a temp file.

## Watch out
- Two copies starting in the same instant: one can delete the other's brand-new folder before its inuse file exists. C# then falls back to tar.exe, and C++ reports "needs 7-Zip". This is marked with a shortcut comment.
- When simulating a live owner in PowerShell, use [IO.FileStream]::new(path, mode, access, share, 1, [IO.FileOptions]::DeleteOnClose). New-Object with the string 'DeleteOnClose' binds to the useAsync bool overload, so the file is never deleted on close.
- The C# Find7z checks the hardcoded C:\Program Files\7-Zip path, so on a PC with 7-Zip installed, test Embedded7z through reflection in a child powershell process.

In the code: src/DriverService.cs Embedded7z / DeleteStale7zDirs; native/src/engine.cpp Embedded7z / DeleteStale7zDirs / DeleteEmbedded7z.
