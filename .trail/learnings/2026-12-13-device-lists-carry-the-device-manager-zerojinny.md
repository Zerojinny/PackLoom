---
title: Device lists carry the Device Manager class; older lists get it guessed from the IDs
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 27, tokens: 194614 }
id: l-bc5f8654
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverService.cs
  - src/ListsForm.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - build.cmd
  - src/DriverPack.cs
---

## Decided
- Device lists now save each device's Device Manager class (ClassGuid, 9th field of the dev line). Lists collected before that are not re-collected; their classes are guessed from the IDs with a fixed prefix table.
- An empty class field means "collected, no class" (shown as 기타 장치); a missing field (null) means "older list" and triggers the guess. Keep the two apart.

## Tried and ruled out
- Guessing works for lab hardware (49 lists: only the Citrix virtual adapter, a ROOT\ device, stays unguessed) but only 20 of 32 on a dev PC full of ROOT\ / SWD\ virtual devices (VMware, Parsec, Tailscale) and APO components. IDs cannot tell those apart; re-collecting is the real fix.
- PCI\CC_0403 (HD Audio controller) is a system device in Device Manager, not sound; it must come before the PCI\CC_04 rule.

In the code: DriverService.DeviceClass / GuessClassGuid / ClassByIdPrefix (src/DriverPack.cs), DeviceInfo.ClassGuid and the WMI query (src/DriverService.cs), ListsForm.ShowDevices / Fold.
