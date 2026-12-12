---
title: "Packs for many PCs are picked from small per-PC device lists matched with each PC's own Windows"
author: Zerojinny
date: 2026-12-12
branch: master
cost: { minutes: 25, tokens: 675819 }
id: l-5227acd7
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/PackForm.cs
  - src/DriverService.cs
  - src/Program.cs
  - src/MainForm.cs
  - build.cmd
---

## Decided
Packs for many PCs are built from device lists, not driver files: each PC saves only its devices that use a third-party driver (oem*.inf) or have none (not disabled), with hardware/compatible IDs, current driver and its Windows version, in a small UTF-8 tab-separated .drvlist. The pack window matches each list against the loaded source with that PC's own TargetOs (decorations and catalog OSAttr follow the target PC, not the PC running the tool) and ticks rows; three modes: best per device in the install order (same Score/Better as installing), the version installed now if the source has it, or every match.
In-box (Microsoft) driven devices are left out on purpose: the user asked for OEM drivers, and including them pulls in chipset/bridge drivers nobody needs in the pack.

## Watch out
Matching all 51,523 SDIO INFs for one 32-device PC takes well under a second (parallel Match); listing the source is the slow part.
Devices with no match are reported by name per PC; on the dev PC they were virtual devices (Tailscale, Parsec USB, Synology USB hub) SDIO has no driver for.

In the code: DriverPack.cs PcDevices, PickMode, CollectDevices, SaveDeviceList/LoadDeviceList ("drvlist 1 ..." header, dev/hw/cc lines), PickForPcs; Program.cs collect; MainForm.cs 도구 → 이 PC 장치 목록 저장; PackForm.cs PickForPcs button + mode combo.
