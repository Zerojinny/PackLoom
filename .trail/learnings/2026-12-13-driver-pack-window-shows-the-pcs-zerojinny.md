---
title: "Driver pack window shows the PCs' devices by class and can hide absent classes, never ticked ones"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 4, tokens: 45145 }
id: l-8e5fe287
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/DriverService.cs
  - src/ListsForm.cs
  - src/PackForm.cs
---

## Decided
- The driver pack window shows the picked PCs' devices (distinct, accumulated over picks) in the same Device Manager tree as the device list window (one shared control). "Hide classes not in the PC lists" keeps the PC devices' classes plus the classes of every ticked INF.

## Tried and ruled out
- Hiding by the PC devices' classes alone hid 5 of 25 picked INFs on the lab lists: APO components, a keyboard filter, a touchpad driver and a LAN INF whose INF class differs from the device's (guessed) class. Ticked rows' classes must stay visible.

## Watch out
- Class names fetched from a PowerShell test script come out in English ("Network adapters") because PowerShell runs with an en-US UI culture; the same lookup in a plain exe on this Korean PC gives "네트워크 어댑터" on any thread. Not a Windows MUI quirk and not a GUI bug: test class names from a compiled exe, not PowerShell.

In the code: DeviceTree (src/ListsForm.cs), PackForm _pcTree / _hideAbsent / ApplyFilter, DriverService.DistinctDevices (now public).
