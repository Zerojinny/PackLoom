---
title: The pack window follows mock-up B (workbench) and every window can switch between dark and light
author: Zerojinny
date: 2026-12-16
branch: master
cost: { minutes: 18, tokens: 270168 }
id: l-68dd22cd
scope: repo
status: active
src: agent
touches:
  - src/Theme.cs
  - manual.ko.md
  - src/PackForm.cs
---

## Decided
User picked mock-up B (dark workbench) of the three new UI mock-ups (A step wizard, B workbench, C home dashboard) for the real driver pack window, with a dark/light switch. Pick mode is three segment buttons on the top bar (was a menu), filters show as chips (click = uncheck) next to "+ 조건" in the center bar, the log is closed by default and opens from "로그 ▸" in the bottom bar, the make button is "팩 만들기...". Accent is blue (dark #5B9BFF, light #2459D6), no longer amber. The theme is saved in the ini as Theme=dark|light and applies to every window.

## Watch out
Switching repaints open windows by mapping each color from the old palette to the same place in the new one (Dark.Toggle -> Recolor), because labels and buttons got explicit palette colors when built. So no two palette entries may share a value in either mode: light OnAccent is #FFFFFE, not #FFFFFF, only to differ from Panel. A new explicit color that is not a palette entry will not switch.
Check images (list ticks, DarkCheckedListBox) are bitmaps in the mode's colors: Use() drops their caches and Recolor swaps a ListView's StateImageList.
Native parts: DarkWindow takes the DarkMode_X theme name and uses X in light mode (CFD, Explorer, ItemsView); AppMode is ForceLight (3) or ForceDark (2), so it must run after LoadSettings.

In the code: src/Theme.cs Dark.Use / Toggle / Recolor / ColorButton / NativeTheme; src/PackForm.cs UpdateChips, UpdateThemeButton, SaveTheme; DriverService.LightTheme; GuiProgram.Start calls Dark.Use before AppMode. Mock-ups: claude.ai artifact "드라이버팩 만들기 새 UI 시안 3종".
