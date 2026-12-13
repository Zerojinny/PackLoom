---
title: All GUI windows share the dark theme; owner-drawn lists and the strips need special handling
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 5, tokens: 46557 }
id: l-df6df8d5
scope: repo
status: active
replaces: l-4cf4b811
src: agent
touches:
  - README.md
  - src/PackForm.cs
  - build.cmd
  - src/MainForm.cs
---

## Decided
- Every GUI window (main, driver pack, device list manager, the index dialogs) uses the dark theme, now in its own file shared by all of them. Main-window status colors map to the dark palette (problem = Bad, will install = Info, no driver = Muted).

## Watch out
- Lists with CheckBoxes = true have no StateImageList: the owner-drawn row draws the theme's own check images from item.Checked, at the same left edge so the native click still toggles.
- The native header area past the last column stays white under any theme (DarkMode_ItemsView and painting past the clip both failed): the last column is stretched to fill the list instead.
- .NET Framework's professional renderer draws a status bar's top line in the system highlight (white); the theme's renderer skips that border.

In the code: src/Theme.cs (Dark), build.cmd (Theme.cs in the GUI build), MainForm/ListsForm constructors.
