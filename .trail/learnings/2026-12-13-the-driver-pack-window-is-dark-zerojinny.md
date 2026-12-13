---
title: The driver pack window is dark (design B) in plain WinForms; list views need their own colors and drawing
author: Zerojinny
date: 2026-12-13
branch: master
cost: { minutes: 34, tokens: 185590 }
id: l-4cf4b811
scope: repo
status: active
src: agent
touches:
  - README.md
  - src/DriverPack.cs
  - src/PackForm.cs
  - src/ListsForm.cs
---

## Decided
- The driver pack window uses design B (dark workbench), done in plain WinForms with no extra library: a small Dark helper colors controls, owner-draws ListView headers and rows, draws its own check images, and asks Windows for dark scrollbars (SetWindowTheme) and a dark title bar (DWMWA_USE_IMMERSIVE_DARK_MODE = 20). Only this window is dark; the main window and the device list window stay light.

## Watch out
- BackColor/ForeColor are ambient for panels and labels but NOT for ListView, ListBox, TextBox and ComboBox: set ForeColor on them, or their text stays black on the dark background.
- A read-only TextBox ignores ForeColor under the DarkMode_Explorer theme (text stays dark); give edit boxes "DarkMode_CFD" instead.
- With OwnerDraw rows the check box is drawn at the left edge where the native state image sits, so HitTest still reports StateImage for clicks on it (checked: x+3 and x+10 hit, x+26 is the label). Moving the drawn box breaks ticking by click.
- Check the look by PrintWindow(hwnd, dc, 2) of the form placed off-screen; DrawToBitmap does not render these native controls faithfully.

In the code: Dark class and PackForm constructor (src/PackForm.cs).
