---
title: "Virtual list must clear its selection before its lines change, or WinForms reads stale indices"
author: Zerojinny
date: 2026-12-11
branch: master
cost: { minutes: 9, tokens: 29865 }
id: l-346a77cf
scope: repo
status: active
src: agent
touches:
  - src/PackForm.cs
  - README.md
  - src/DriverPack.cs
  - src/DriverService.cs
---

## Decided
In the driver pack window's virtual list, anything that changes what the lines mean (fold, filter, reload) clears the selection first, swaps the backing arrays together, then sets VirtualListSize; RetrieveVirtualItem answers an index past the new array with an empty line.

## Tried and ruled out
Swapping the arrays first and clearing the selection after: WinForms asks for the old selected/focused index inside SelectedIndices.Clear and while VirtualListSize shrinks, so it read past the new arrays (ArgumentOutOfRange on the class list, then IndexOutOfRange on the line array). The user hit both from the GUI.

## Watch out
GUI automation that sends keys to the window fails when the editor has focus; a hidden in-process form (Opacity 0, ShowInTaskbar off, ThrowException mode) driven through reflection reproduced the crash without touching the user's screen.

In the code: PackForm.cs BuildDisplay and RetrieveVirtualItem; scratchpad shrink.ps1 (expand all, select last line, collapse all, narrow).
