---
title: "Never hide a control in the pack window at start and show it later; check the window off-screen by script, never by clicking the desktop"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 16, tokens: 96162 }
id: l-2d3a71d5
scope: repo
status: active
src: agent
touches:
  - src/PackForm.cs
  - src/Theme.cs
---

## Decided
Controls that come and go (the candidate heading, the log) stay visible: the heading gets empty text and the log's row is 0 px high when closed, because a control hidden on the form and shown later lost its native window (IsWindow false) and its text stayed blank whatever was set.
To check the window, a script loads bin\driverpack_creator.exe by reflection, builds PackForm off-screen, calls PickWhenLoaded with a device list, selects a device and saves PrintWindow images, because clicking the real desktop sent a click to the user's browser when the test window was not in front.

## Watch out
A list must be drvinst's own format (drvcollect.exe <folder> writes this PC's), otherwise it is skipped with "drvinst 장치 목록이 아닙니다".

In the code: PackForm.FillCandidates (no Visible toggles), the log row in root (RowStyles[2], Absolute 0 or 150). Script steps: Assembly.LoadFrom, Activator.CreateInstance(PackForm, source), Location (-4000,0), DoEvents until _loadedSource is set and UseWaitCursor is false, then fields by BindingFlags NonPublic.
