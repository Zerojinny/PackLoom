---
title: "The SDIO walkthrough is a separate guide with screenshots taken off-screen by a reflection script, using only share-safe lists"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 41, tokens: 193881 }
id: l-42323992
scope: repo
status: active
src: agent
touches:
  - README.en.md
  - README.md
  - docs/guide/en-01-loaded.png
  - docs/guide/en-02-this-pc.png
  - docs/guide/en-03-pcs.png
  - docs/guide/en-04-bar.png
  - docs/guide/en-05-mypacks.png
  - docs/guide/en-06-base.png
  - docs/guide/ko-01-loaded.png
  - docs/guide/ko-02-this-pc.png
---

## Decided
The user chose a separate walkthrough (guide.ko.md / guide.en.md) over growing manual section 6. It covers this PC, many PCs, sharing, split packs, My packs after an SDIO update, and the SDIO base. It stresses that device lists and INF lists can be shared, so the person who makes a pack need not be the one who needs it (user's request).
Screenshots use the dark theme. They show only lists saved for sharing (ForSharing: random PC-xxxxxx names) and plain paths (C:\SDIO\drivers, C:\PackLoom\MyPacks), because the repo is public. English shots are a second run with Language=en.

## Tried and ruled out
- Capturing without repainting first: an off-screen window kept old text in the bottom bar (PCs: 1, One file). Call PerformLayout and Refresh before PrintWindow.
- Picking the class list item by ToString: its items are NavItem; match the Text field.
- Screenshots of drop-down menus: a menu is clamped to the visible screen, so it can't stay off-screen. Menus are described in text.

## Watch out
- Device class names in English shots stay Korean: they come from lists collected on Korean Windows.
- Junctions made for plain paths (C:\SDIO, C:\PackLoom\MyPacks) can't be removed by Claude's tools (they point at protected folders). The user removes them with rmdir, without /s.
- The first Load of a new source path reads all of SDIO again (about 4 minutes); later runs open the saved list.

In the code: a C# script loads bin\driverpack_creator.exe by reflection. It sets DriverService.Language and the folders, calls Dark.Use(false) and Dark.AppMode(), places PackForm, MyPacksForm and BaseForm at (-20000, 0), and drives them with a WinForms Timer step queue (LoadList(false, true), PickForPcs, ClearPcDevices, _split, CheckAll). It captures with PrintWindow(PW_RENDERFULLCONTENT), cropped to the DWM frame bounds. Images are in docs/guide/<lang>-NN-*.png.
