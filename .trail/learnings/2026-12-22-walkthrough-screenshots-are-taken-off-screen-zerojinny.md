---
title: "Walkthrough screenshots are taken off-screen by a reflection script, with share-safe lists only"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 1, tokens: 646 }
id: l-64348acc
scope: repo
status: active
replaces: l-42323992
src: agent
touches:
  - guide.ko.md
  - guide.en.md
---

## Decided
The SDIO walkthrough is its own file (guide.ko.md / guide.en.md), as the user chose, and it stresses sharing device lists and INF lists. The repo is public, so screenshots show only lists saved for sharing and plain paths, in the dark theme.

## Tried and ruled out
- Capturing without Refresh: the off-screen window showed old text.
- Off-screen drop-down menus: Windows keeps them on the visible screen, so menus are described in text.

## Watch out
English shots keep Korean device classes (lists from Korean Windows). Claude can't remove the C:\SDIO junctions; the user runs rmdir without /s.

In the code: load bin\driverpack_creator.exe by reflection, place the forms at (-20000, 0), drive them with a Timer step queue, and capture with PrintWindow(2) into docs/guide/<lang>-NN-*.png.
