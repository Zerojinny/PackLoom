---
title: "Dark and light theme colors must never share a value, or switching themes paints panels black"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 1, tokens: 1199 }
id: l-1ff44dfb
scope: repo
status: active
src: agent
touches:
  - src/Theme.cs
---

## Decided
Every palette color differs from every other one in both modes and from every color of the other mode, because switching themes maps each old color to the new one by its value and a parent is recolored before its children. Otherwise a label that takes its parent's color reads the new light white, and when that white is also a dark entry (dark SegOnText was FFFFFF) it is mapped a second time, to that entry's light color: the labels on white panels came out near black.

## Watch out
Near-duplicates keep values apart (light Card FFFFFD, SegOn FEFFFF, OnAccent FFFFFE; dark SegOnText FDFEFF), because they look the same on screen. After adding colors, check that the light and dark lists share no value at all.

A check script calls Dark.Toggle() itself to see the other theme, because the window's theme button also writes Theme= to the exe's ini.

In the code: src/Theme.cs Use() (the two palettes) and Palette() (order used by Toggle).
