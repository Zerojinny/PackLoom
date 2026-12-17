---
title: "Check GUI changes against the mock-up by capturing the built window, not by reading the code"
author: Zerojinny
date: 2026-12-17
branch: master
cost: { minutes: 1, tokens: 1207 }
id: l-bfa0e855
scope: repo
status: active
src: agent
---

## Decided
After a UI change, launch the built exe and capture its window with PrintWindow, then compare the picture with the mock-up, because reading the code missed what the user saw at once: empty progress tracks under every class looked like heavy separator lines, unpicked segment buttons had no outline and read as plain text, and four fold/tick buttons made the center bar wrap to two lines.

## Watch out
Wait about 20 s before capturing, because the full SDIO source takes that long to load and until then every control is disabled.
Check the saved Theme= in bin\driverpack_creator.ini first, otherwise you may compare the light window with the dark mock-up.

In the code: PowerShell Start-Process bin\driverpack_creator.exe -PassThru, then user32 GetWindowRect + PrintWindow(hwnd, hdc, 2) into a System.Drawing.Bitmap saved to the scratchpad; close only that process id.
