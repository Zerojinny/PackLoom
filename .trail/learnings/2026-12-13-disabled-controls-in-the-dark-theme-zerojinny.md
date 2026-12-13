---
title: "Disabled controls in the dark theme are painted over, and the pack list is never disabled"
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 4, tokens: 39053 }
id: l-a1919ad7
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/ListsForm.cs
  - src/MainForm.cs
  - src/PackForm.cs
  - src/Theme.cs
---

## Decided
- A disabled flat Button/CheckBox/RadioButton draws its text embossed in shades of its own background (unreadable on dark), ignoring ForeColor. Dark.Apply hooks Paint and, when disabled, paints the control over in Dark.Disabled (#7A838E). Disabled menu items get the same color through StripRenderer.OnRenderItemText.
- The pack window's driver list is not disabled while busy: a disabled ListView erases its background in the system button-face color (240,240,240) whatever BackColor is. Its click and key handlers return while UseWaitCursor (set by SetBusy) is on.
- The status-strip progress bar has its theme removed (SetWindowTheme "", ""), so it takes BackColor/ForeColor (dark track, accent bar).
## Watch out
- Any other ListView you disable will turn light the same way; keep it enabled and ignore input instead.
In the code: src/Theme.cs PaintDisabled, StripItem, StripRenderer; src/PackForm.cs SetBusy and the _list handlers.
