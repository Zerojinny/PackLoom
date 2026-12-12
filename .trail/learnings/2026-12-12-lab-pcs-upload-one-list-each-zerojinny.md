---
title: Lab PCs upload one list each and the builder merges them; the model key uses built-in hardware only
author: Zerojinny
date: 2026-12-12
branch: master
cost: { minutes: 7, tokens: 346626 }
id: l-a2662aaa
scope: repo
status: active
replaces: l-57678ed5
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/Collect.cs
---

## Decided
drvcollect uploads one list per computer (COMPUTERNAME.drvlist, replaced each run) with a hardware model key in its header; duplicates are handled in the pack builder, which groups PCs by Windows, matches each distinct device once and reports PCs, models and devices found. The model key hashes only built-in PCI and HD Audio hardware IDs (revision left out) over all present devices, plus Windows arch and major.minor.

## Tried and ruled out
Naming the file by a hash of the collected devices and skipping when it existed: one lab of 49 identical-looking PCs gave 19 files, and the 30 skipped PCs' differences were lost. The collected set depends on install state, not hardware: a device with Windows' in-box driver drops out (Realtek LAN, SATA 18/19), Samsung/Intel software components (SWC) come and go with installed apps and versions, two card reader models, a Citrix virtual adapter, a PS/2 keyboard from a BIOS setting.

## Watch out
Lists collected before the model key (header without field 9) are grouped as "사양 정보 없음"; they still merge fine.
Devices SDIO never has: software components (SWC), UEFI firmware, virtual adapters; they show under 없음.
The FTP password in drvcollect.ini is readable on every PC and FTP is cleartext: use an upload-only account.

In the code: DriverPack.cs HardwareProfile, CollectDevices (Profile from the full Scan), Save/LoadDeviceList header field 9, PickForPcs merge; Collect.cs UploadFtp/CopyToFolder (tmp, delete, rename), Retry.
