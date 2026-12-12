---
title: Lab PCs upload one device list per hardware profile so identical models leave a single file
author: Zerojinny
date: 2026-12-12
branch: master
cost: { minutes: 4, tokens: 36017 }
id: l-57678ed5
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Program.cs
  - src/Collect.cs
  - build.cmd
---

## Decided
The lab collector is a separate small exe (drvcollect) built from the same service code: it saves the device list and puts it on FTP or a share, nothing else. Files are named by a hardware profile key, not the computer name, so lab PCs of one model leave one file and later runs skip it. The key hashes the collected devices' hardware IDs (order-free) plus Windows arch and major.minor; computer name, instance paths, driver versions and build are left out so identical PCs really collide. /byname keeps per-computer files for when that is wanted.
Uploads go to a temporary name and are renamed, so a half file is never seen and simultaneous PCs of one profile end with one file; three tries with a random 2-10 s wait because a deploy tool starts many PCs at once.

## Tried and ruled out
FTP SIZE for "already there": pyftpdlib (and some servers) answer 550 to SIZE before a binary TYPE, which FtpWebRequest does not send for it, so an existing file looked missing and the rename then failed. MDTM does not depend on the transfer type.
C# 6 exception filters (catch when): the project compiles with the .NET Framework csc (C# 5).

## Watch out
When the rename is refused and the file cannot be seen (write-only FTP accounts), the list stays under its .tmp name and the run reports success rather than losing it.
The FTP password in drvcollect.ini is readable on every PC and FTP is cleartext: use an upload-only account for that folder.

In the code: Collect.cs (CollectProgram: UploadFtp, FtpExists via GetDateTimestamp, CopyToFolder, Retry, drvcollect.ini Target/User/Password/Name); DriverPack.cs ProfileKey (16 hex chars of SHA-256); build.cmd third csc. Tested against a local pyftpdlib server in the scratchpad.
