---
title: "The pack window's candidate buttons sit at the bottom of the right panel, not under the cards"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 9, tokens: 22193 }
id: l-65d0556c
scope: repo
status: active
src: agent
touches:
  - src/PackForm.cs
---

## Decided
The 이 후보로 바꾸기 and 폴더 열기 buttons are docked along the bottom of the right panel, and the panel above them scrolls, because that keeps them in view in both the PC device view and the INF view, with the log open too.

## Tried and ruled out
Right under the candidate cards: fine in the PC device view, but the INF view has no cards, so the buttons floated alone at the top of an empty panel (the user saw it at once). At the end of the panel's rows: opening the log shortened the panel and cut them off.

In the code: PackForm constructor, actions (FlowLayoutPanel, Dock Bottom) and right (TableLayoutPanel, AutoScroll) inside rightPanel; right.BringToFront() so the fill is laid out after the bottom bar.
