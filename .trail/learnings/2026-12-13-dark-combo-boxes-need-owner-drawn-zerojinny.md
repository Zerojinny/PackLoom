---
title: "Dark combo boxes need owner-drawn items and the DarkMode_CFD theme, not FlatStyle.Flat"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 1, tokens: 10217 }
id: l-7c8941ae
scope: repo
status: active
src: agent
touches:
  - README.md
  - build.cmd
  - src/ListsForm.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Theme.cs
---

## Decided
- Combo boxes are owner-drawn (DrawMode.OwnerDrawFixed) for dark items in the drop-down, and themed with "DarkMode_CFD" with FlatStyle.Standard, which draws the box and its arrow dark.

## Tried and ruled out
- FlatStyle.Flat with a dark BackColor: the drop-down list stays light and the arrow button is painted light.

## Watch out
- Check a dropped list by PrintWindow of the list window from GetComboBoxInfo (hwndList); it is a separate popup, not part of the form's capture.

In the code: Dark.Combo (src/Theme.cs).
