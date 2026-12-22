---
title: "In My packs' table bar the pack name gives way, so English filter labels don't push the INF count off"
author: Zerojinny
date: 2026-12-22
branch: master
cost: { minutes: 18, tokens: 19431 }
id: l-92d90e9c
scope: repo
status: active
src: agent
touches:
  - docs/guide/en-05-mypacks.png
  - src/MyPacksForm.cs
---

## Decided
The bar above the INF table is pack name, filter buttons, INF count. Only the pack name column takes the leftover width (Percent column, Dock Fill, AutoEllipsis), and the full name is in its tooltip. The filters and the count keep their width.

## Tried and ruled out
The old layout had every item AutoSize with an empty Percent column between them. In English the filter labels are longer, so with a long pack name "INFs: 26" at the end was cut.

## Watch out
Anchor set after Dock resets Dock: the title gets Dock, the others Anchor. When adding to this bar, check the English window off-screen; Korean hides the problem.

In the code: src/MyPacksForm.cs (the bar's ColumnStyles and barItems loop, _title in ShowPack).
